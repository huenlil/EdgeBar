using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public partial class MainWindow
{
    private bool _moveArmed, _movePressed;
    private CompactStyle _moveStyle;
    private Point _movePress;
    private long _moveAway;
    private MoveOverlay? _moveOverlay;
    private MoveStart? _moveStart;
    private PointerPressObserver? _movePresses;
    private (double Width, double Height, double Shoulder, CornerRadius Corners, Geometry Outline)? _moveOutline;
    private const double MoveThreshold = 4, MoveSlack = 24;
    private const int MoveIdle = 3000;

    private static bool Movable(CompactStyle style) => Enum.IsDefined(style);

    private bool _liftPress, _lifting, _liftReleased;
    private long _liftSince;
    private System.Windows.Threading.DispatcherTimer? _liftWait;
    private bool Lifting => _liftPress || _lifting;
    private const int LiftWaitMost = 2000;

    private void BeginLiftPress()
    {
        _liftPress = true; _liftReleased = false; _movePress = WindowsHost.Cursor();
        SetHoverEdge(ResizeEdges.Top);
        _grips.Light(ResizeEdges.Top, true, "");
        _grips.CaptureMouse();
    }

    private void LiftDrag()
    {
        if (!_liftPress) return;
        var cursor = WindowsHost.Cursor();
        if (Math.Abs(cursor.X - _movePress.X) < MoveThreshold && Math.Abs(cursor.Y - _movePress.Y) < MoveThreshold) return;
        _liftPress = false; _lifting = true; _liftSince = Environment.TickCount64;
        ResetCompactDoubleClick();
        _hover.Stop(); _leave.Stop(); _pointerInside = false;
        SetExpanded(false, keyboard: true);
        WaitForLift();
    }

    private void WaitForLift()
    {
        long left = Math.Max(_collapseEnds, _contentResizeEnds) - Environment.TickCount64;
        _liftWait ??= new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal, Dispatcher);
        _liftWait.Stop();
        _liftWait.Interval = TimeSpan.FromMilliseconds(Math.Max(16, left));
        _liftWait.Tick -= LiftWaited; _liftWait.Tick += LiftWaited;
        _liftWait.Start();
    }

    private void LiftWaited(object? sender, EventArgs e)
    {
        _liftWait?.Stop();
        if (!_lifting) return;
        long now = Environment.TickCount64;
        if ((now < Math.Max(_collapseEnds, _contentResizeEnds) || IslandFromLine) && now - _liftSince < LiftWaitMost) { WaitForLift(); return; }
        _lifting = false;
        bool released = _liftReleased;
        _liftReleased = false;
        _hoverEdge = ResizeEdges.None; _grips.Light(ResizeEdges.None, false, "");
        if (_expanded || _preview || ClickThrough || IsSuppressed || !IsVisible || _poweringOff || Resizing)
        {
            if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
            _grips.Cursor = null;
            return;
        }
        EnterMoveMode();
        _movePressed = true; _movePress = WindowsHost.Cursor();
        if (!released && !_grips.IsMouseCaptured) _grips.CaptureMouse();
        StartMoveOverlay(grabCentre: true);
        _moveOverlay?.Pointer(OnMonitor(_movePress));
        if (released) EndMovePress();
    }

    private void LiftReleased()
    {
        if (_liftPress)
        {
            _liftPress = false;
            if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
            _grips.Light(ResizeEdges.None, false, "");
            SetHoverEdge(_grips.EdgeAt(Mouse.GetPosition(_grips)));
            return;
        }
        _liftReleased = true;
        if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
    }

    private (ScreenEdge Edge, bool OverTaskbar)? _dockOverride;
    private (ScreenEdge Edge, bool OverTaskbar) Dock(CompactStyle style)
    {
        if (_dockOverride is { } dragged && _moveOverlay is not null && style == _moveStyle) return dragged;
        if (style == CompactStyle.Notch && NotchFromLine) return Settings.Dock(CompactStyle.Line);
        return style == CompactStyle.Capsule && CapsuleBottomDock() is { } bottom ? bottom : Settings.Dock(style);
    }
    private void ReportMoveShape()
    {
        if (_moveOverlay is { } overlay && _dockOverride is { } dock && _frame.Edge == dock.Edge && Collapsed.Style == _moveStyle)
            overlay.Shape(dock.Edge, dock.OverTaskbar, Collapsed.Surface.Width, Collapsed.Surface.Height);
    }

    internal bool TaskbarOn(ScreenEdge edge)
    {
        var (bounds, work, scale) = WindowsHost.MonitorScreen(MonitorHandle) ?? WindowsHost.PrimaryScreen();
        if (!(scale > 0) || !double.IsFinite(scale)) scale = 1;
        var screenWork = new DipRect((work.Left - bounds.Left) / scale, (work.Top - bounds.Top) / scale, work.Width / scale, work.Height / scale);
        return CollapsedMove.HasTaskbar(edge, bounds.Width / scale, bounds.Height / scale, screenWork);
    }

    private void EnterMoveMode()
    {
        RestoreFullWindowSize();
        ResetCompactDoubleClick();
        _moveArmed = true; RowLayer.Check(this); _movePressed = false; _moveAway = 0; _moveStyle = EffectiveStyle;
        if (_noticeWindow?.Item is { } shown) { _noticeWindow.HandOver(); ShowAfterBoot(shown); }
        else if (NoticeCovering) _noticeWindow?.Abort();
        FollowPixelShift();
        _hover.Stop(); _pointerInside = false;
        SetHoverEdge(ResizeEdges.None);
        _grips.Cursor = Cursors.SizeAll;
        _movePresses ??= new PointerPressObserver(Dispatcher, MovePressed);
        _escapeDismissal?.SetEnabled(true);
        UpdateGrips();
    }

    private void EndMoveMode()
    {
        if (!_moveArmed) return;
        _moveArmed = false; _movePressed = false; _moveAway = 0;
        _movePresses?.Dispose(); _movePresses = null;
        _escapeDismissal?.SetEnabled(HoldsEscape);
        if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
        _grips.Cursor = null;
        _dragHold = true; _cursorInCompact = false;
        UpdateGrips();
        if (IsVisible && !_poweringOff) _host.Poll();
    }

    private void CancelMove()
    {
        var overlay = _moveOverlay;
        _moveOverlay = null;
        overlay?.Close();
        if (_dockOverride is not null) { _dockOverride = null; if (overlay is not null) ApplySettings(); }
        EndMoveMode();
        if (overlay is not null) ShowAfterMove();
    }

    private void ShowAfterMove()
    {
        if (IsVisible && !IsSuppressed && !_hiding && !_edgeArriving && !_edgeClearing) SetImmediate(HoverZone, OpacityProperty, 1d);
    }

    private bool MoveOvertaken => _expanded || _preview || ClickThrough || IsSuppressed || !IsVisible || _poweringOff || EffectiveStyle != _moveStyle;
    private void CheckMoveOvertaken() { if (_moveArmed && MoveOvertaken) CancelMove(); }

    private Geometry MoveOutline(DipRect box)
    {
        var key = (box.Width, box.Height, Island.ShoulderRadius, Island.CornerRadius);
        if (_moveOutline is { } cached && (cached.Width, cached.Height, cached.Shoulder, cached.Corners) == key) return cached.Outline;
        var outline = IslandBorder.BuildOutline(box.Width, box.Height, Island.ShoulderRadius, Island.CornerRadius, 0);
        _moveOutline = (box.Width, box.Height, Island.ShoulderRadius, Island.CornerRadius, outline);
        return outline;
    }

    private void ShowMoveGrips()
    {
        if (_moveOverlay is not null) { _grips.Show(ResizeGripLayer.Form.None, default, 0, 0, false); return; }
        var box = IslandBox();
        _grips.ShowMove(box, MoveOutline(box), Collapsed.Style == CompactStyle.Notch, Collapsed.Style == CompactStyle.Line);
    }

    private void TrackMove(Point cursor)
    {
        _pointerTrack.Interval = TimeSpan.FromMilliseconds(TrackNear);
        UpdateGrips();
        if (_movePressed) { _moveAway = 0; return; }
        if (NearMoveSurface(cursor, MoveSlack)) { _moveAway = 0; return; }
        if (_moveAway == 0) _moveAway = Environment.TickCount64;
        else if (Environment.TickCount64 - _moveAway >= MoveIdle) EndMoveMode();
    }

    private bool NearMoveSurface(Point screen, double slack)
    {
        var box = ScreenBounds(Island);
        if (box.IsEmpty) return false;
        box.Inflate(slack * _pixelsPerDip, slack * _pixelsPerDip);
        return box.Contains(screen);
    }

    private void MovePressed(Point screen)
    {
        if (!_moveArmed || _movePressed || _moveOverlay is not null || NearMoveSurface(screen, 6)) return;
        EndMoveMode();
    }

    private void BeginDirectIconMove(Point origin, Point cursor)
    {
        EnterMoveMode();
        _movePressed = true; _movePress = origin;
        if (!_grips.IsMouseCaptured) _grips.CaptureMouse();
        StartMoveOverlay();
        _moveOverlay?.Pointer(OnMonitor(cursor));
    }

    private void BeginMovePress()
    {
        _movePressed = true; _movePress = WindowsHost.Cursor();
        _grips.CaptureMouse();
    }

    private void MoveDrag()
    {
        var cursor = WindowsHost.Cursor();
        if (_moveOverlay is null)
        {
            if (Math.Abs(cursor.X - _movePress.X) < MoveThreshold && Math.Abs(cursor.Y - _movePress.Y) < MoveThreshold) return;
            if (MoveOvertaken) { CancelMove(); return; }
            StartMoveOverlay();
        }
        _moveOverlay?.Pointer(OnMonitor(cursor));
    }

    private void EndMovePress()
    {
        if (!_movePressed) return;
        _movePressed = false;
        if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
        _moveOverlay?.Release();
    }

    private (Rect Bounds, double Scale) _moveMonitor;
    private Point OnMonitor(Point screen)
    {
        var (bounds, scale) = _moveMonitor;
        return new Point((screen.X - bounds.Left) / scale, (screen.Y - bounds.Top) / scale);
    }

    private void StartMoveOverlay(bool grabCentre = false)
    {
        var (bounds, work, scale) = WindowsHost.MonitorScreen(MonitorHandle) ?? WindowsHost.PrimaryScreen();
        if (!(scale > 0) || !double.IsFinite(scale)) scale = 1;
        _moveMonitor = (bounds, scale);
        var screenWork = new DipRect((work.Left - bounds.Left) / scale, (work.Top - bounds.Top) / scale, work.Width / scale, work.Height / scale);
        var surface = Collapsed.Surface;
        var shown = _frame.ToScreen(surface);
        var grab = grabCentre ? new Point(shown.X + shown.Width / 2, shown.Y + shown.Height / 2) : OnMonitor(_movePress);
        double otherDepth = Collapsed.Style == CompactStyle.Line ? surface.Height : CollapsedGeometry.SurfaceHeight(CompactStyle.Notch, Settings.NotchHeight, MonitorBoundsDip, WorkDip, _scale);
        var start = new MoveStart(Collapsed.Style, bounds.Width / scale, bounds.Height / scale, screenWork, shown, _frame.Edge,
            Settings.Dock(Collapsed.Style).OverTaskbar, Collapsed.Style == CompactStyle.Line ? Settings.LineAnchor : Settings.NotchAnchor, surface.Width, surface.Height, otherDepth, Collapsed.Shoulder, Collapsed.BottomRadius,
            Collapsed.Style == CompactStyle.Line ? surface.Y : 0, grab);
        var overlay = new MoveOverlay(bounds, scale, start);
        PanelLook.Set(overlay, Look);
        _moveStart = start; _moveOverlay = overlay;
        overlay.Settled += place => FinishMove(overlay, place);
        overlay.DockChanged += (edge, over) =>
        {
            if (!ReferenceEquals(_moveOverlay, overlay)) return;
            _dockOverride = (edge, over);
            ApplySettings();
        };
        overlay.ContentRendered += (_, _) =>
        {
            if (!ReferenceEquals(_moveOverlay, overlay)) return;
            SetImmediate(HoverZone, OpacityProperty, 0d);
            UpdateGrips();
        };
        overlay.Show();
    }

    private void FinishMove(MoveOverlay overlay, MovePlacement place)
    {
        if (!ReferenceEquals(_moveOverlay, overlay) || _moveStart is not { } start) { overlay.Close(); return; }
        _moveOverlay = null; _dockOverride = null;
        var moved = Settings.Copy();
        if (start.Style == CompactStyle.Capsule) (moved.CapsuleOffsetX, moved.CapsuleTop) = CollapsedMove.CapsulePlace(place.X, place.Y, start.Surface.Width, start.Work);
        else if (start.Style == CompactStyle.Line)
        {
            moved.LineEdge = place.Edge; moved.LineOffsetX = place.Offset;
            if (place.Anchor is { } anchor) moved.LineAnchor = anchor;
        }
        else
        {
            moved.NotchEdge = place.Edge; moved.NotchOffsetX = place.Offset;
            if (place.Anchor is { } anchor) moved.NotchAnchor = anchor;
        }
        _app.UpdateSettingsFor(Profile, moved);
        EndMoveMode();
        ShowAfterMove();
        overlay.FadeOut(Animates);
    }

    internal void MoveFromKeyboard(int arrow)
    {
        if (_expanded || _preview || !IsVisible || IsSuppressed || _poweringOff || Resizing || _moveOverlay is not null || IslandFromLine) return;
        var style = EffectiveStyle;
        var (along, down) = KeyboardMove.Delta(arrow, style, _frame.Edge);
        double height = style switch { CompactStyle.Capsule => Settings.CapsuleHeight, CompactStyle.Line => Settings.LineThickness, _ => Settings.NotchHeight };
        var ranges = CurrentCollapsedRanges(style, Collapsed.Surface.Width / _scale, height);
        var moved = Settings.Copy();
        bool changed = false;
        double Step(double current, double delta, double min, double max)
        {
            if (delta == 0) return current;
            double next = KeyboardMove.Next(current, delta, min, max);
            if (next != Math.Clamp(current, min, Math.Max(min, max))) changed = true;
            return next;
        }
        switch (style)
        {
            case CompactStyle.Capsule:
                moved.CapsuleOffsetX = Step(Settings.CapsuleOffsetX, along, ranges.OffsetMin, ranges.OffsetMax);
                moved.CapsuleTop = Step(Settings.CapsuleTop, down, ranges.TopMin, ranges.TopMax);
                break;
            case CompactStyle.Line: moved.LineOffsetX = Step(Settings.LineOffsetX, along, ranges.OffsetMin, ranges.OffsetMax); break;
            default: moved.NotchOffsetX = Step(Settings.NotchOffsetX, along, ranges.OffsetMin, ranges.OffsetMax); break;
        }
        // At a limit nothing moves and nothing is saved, so a key held there costs nothing.
        if (changed) _app.UpdateSettingsFor(Profile, moved);
    }

    private void GripDoubleClicked(CompactStyle style)
    {
        if (Settings.GripDoubleClick == GripDoubleClick.Move && Movable(style)) { EnterMoveMode(); return; }
        var fitted = Settings.Copy();
        if (style == CompactStyle.Line) fitted.LineLength = CollapsedLimits.LineLengthDefault;
        else if (fitted.CompactAutoWidth(style)) { fitted.SetCompactWidth(style, Collapsed.Surface.Width / _scale); fitted.SetCompactAutoWidth(style, false); }
        else fitted.SetCompactAutoWidth(style, true);
        _app.UpdateSettingsFor(Profile, fitted);
    }
}
