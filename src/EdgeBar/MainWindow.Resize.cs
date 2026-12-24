using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

// pointer stops, and near a limit the drag meets growing resistance instead of a wall. The size is saved once the spring has come
public partial class MainWindow
{
    private ResizeGripLayer _grips = null!;
    private ResizeEdges _resizeEdge, _hoverEdge;
    private bool _resizeCompact, _resizeChanged, _resizeSettling, _springHooked;
    private bool _resizeByKey;
    private ResizeEdges _keyEdges;
    private Point _resizeStart;
    private (double Width, double Height) _resizeFrom;
    private Spring _springWidth, _springHeight;
    private CompactStyle _resizeStyle;
    private WeatherViewStyle _resizeWeatherStyle;
    private TimeSpan _springTime;
    private const double HintReach = 44, GripSlack = 36;
    private const int GripHold = 1500, ResizeLinger = 1200;
    private long _leftAt;

    private bool Dragging => _resizeEdge != ResizeEdges.None;
    private bool Resizing => Dragging || _resizeSettling;
    internal bool IsResizing => Resizing;
    private PanelPage _resizePage;
    private long _resizeRendered;
    private double PageMaxWidth => PanelPages.MaxWidthOn(WorkDip.Width, _scale);
    private (double MinWidth, double MaxWidth, double MinHeight, double MaxHeight) PageLimits => PageLimitsOf(_resizePage);
    private (double MinWidth, double MaxWidth, double MinHeight, double MaxHeight) PageLimitsOf(PanelPage page)
    {
        var (minWidth, _, minHeight, maxHeight) = PanelPages.Limits(Settings, page);
        return (minWidth, Math.Max(minWidth, PageMaxWidth), minHeight, maxHeight);
    }

    private void InitializeResize()
    {
        _grips = new ResizeGripLayer();
        Stage.Children.Add(_grips);
        _grips.MouseMove += GripMove;
        _grips.MouseLeftButtonDown += GripDown;
        _grips.MouseLeftButtonUp += (_, e) => { if (Lifting) { e.Handled = true; LiftReleased(); } else if (_movePressed) { e.Handled = true; EndMovePress(); } else if (Dragging) { e.Handled = true; EndResize(); } };
        _grips.LostMouseCapture += (_, _) => { if (Lifting) LiftReleased(); else if (_movePressed) EndMovePress(); else if (Dragging) EndResize(); };
        _grips.MouseEnter += (_, _) => { if (_expanded) PointerChanged(true); };
        _grips.MouseLeave += (_, _) =>
        {
            if (Dragging || Lifting) return;
            SetHoverEdge(ResizeEdges.None);
            if (_expanded && !Island.IsMouseOver) PointerChanged(InsideOpenPanel(WindowsHost.Cursor()));
        };
        Island.SizeChanged += (_, _) => UpdateGrips();
        Closed += (_, _) => StopSpring();
    }

    private bool PanelResizable => _expanded && !_preview && IsVisible && !IsSuppressed && !_poweringOff;
    private bool PanelGrips => PanelResizable && Settings.PanelHandles;
    private bool CompactResizable => !_expanded && !_preview && !IsIconHidden && IsVisible && !IsSuppressed && !_poweringOff && !IslandFromLine;

    private DipRect IslandBox()
    {
        if (PresentationSource.FromVisual(Island) is null || Island.ActualWidth <= 0) return default;
        var origin = Island.TranslatePoint(new Point(), Stage);
        return new DipRect(origin.X, origin.Y, Island.ActualWidth, Island.ActualHeight);
    }

    private double GripHeaderHeight => _header.Height * _scale;

    private void UpdateGrips()
    {
        if (_grips is null) return;
        if (_moveArmed) { ShowMoveGrips(); return; }
        var form = PanelGrips && !PanelIgnoresPointer ? ResizeGripLayer.Form.Panel
            : CompactResizable && !_islandCovered && !ClickThrough && Settings.GripDoubleClick != GripDoubleClick.Off || Resizing && _resizeCompact ? ResizeGripLayer.Form.Compact : ResizeGripLayer.Form.None;
        if (Resizing && !_resizeCompact) form = ResizeGripLayer.Form.Panel;
        _grips.Show(form, IslandBox(), GripHeaderHeight, PanelRadius, EffectiveStyle == CompactStyle.Line);
        if (form == ResizeGripLayer.Form.None && _hoverEdge != ResizeEdges.None && !Dragging && !Lifting) SetHoverEdge(ResizeEdges.None);
    }

    private ResizeEdges TrackGrips(Point screen)
    {
        long now = Environment.TickCount64;
        bool settledCompact = !_expanded && !Resizing && !_moveArmed && _grips.Shape == ResizeGripLayer.Form.Compact
            && now > _collapseEnds + 100 && now > _contentResizeEnds + 100
            && Island.ActualWidth == _grips.Rect.Width && Island.ActualHeight == _grips.Rect.Height;
        if (!settledCompact) UpdateGrips();
        if (_grips.Shape == ResizeGripLayer.Form.None || PresentationSource.FromVisual(Stage) is null) return ResizeEdges.None;
        var point = Stage.PointFromScreen(screen);
        var edge = _grips.EdgeAt(point);
        if (_grips.Shape == ResizeGripLayer.Form.Compact) { _grips.Arm(edge); return edge; }
        var r = _grips.Rect;
        double near = 0;
        if (point.Y >= r.Y + GripHeaderHeight && point.X >= r.X - ResizeGrips.PanelOuter && point.X <= r.Right + ResizeGrips.PanelOuter && point.Y <= r.Bottom + ResizeGrips.PanelOuter)
        {
            double distance = Math.Max(0, Math.Min(Math.Min(point.X - r.X, r.Right - point.X), r.Bottom - point.Y) - ResizeGrips.PanelInner);
            near = 1 - Math.Clamp(distance / HintReach, 0, 1);
        }
        double nearTop = 0;
        if (point.X >= r.X && point.X <= r.Right && point.Y >= r.Y && point.Y <= r.Y + GripHeaderHeight)
        {
            var top = ResizeGrips.PanelTop(r);
            double distance = Math.Max(Math.Max(0, Math.Abs(point.X - (top.X + top.Width / 2)) - top.Width / 2), Math.Max(0, point.Y - top.Bottom));
            nearTop = 1 - Math.Clamp(distance / HintReach, 0, 1);
        }
        _grips.Near(near, nearTop);
        if (!_grips.IsMouseOver) SetHoverEdge(edge);
        return edge;
    }

    private bool OnGrip(Point screen)
        => _grips is { Shape: not ResizeGripLayer.Form.None } grips && PresentationSource.FromVisual(Stage) is not null
            && grips.EdgeAt(Stage.PointFromScreen(screen)) != ResizeEdges.None;

    private bool NearGrips(Point screen)
    {
        if (!PanelGrips || PresentationSource.FromVisual(Stage) is null) return false;
        var area = ResizeGrips.PanelArea(IslandBox());
        var point = Stage.PointFromScreen(screen);
        return point.X >= area.X - GripSlack && point.X <= area.Right + GripSlack && point.Y >= area.Y + GripHeaderHeight && point.Y <= area.Bottom + GripSlack;
    }

    private void SetHoverEdge(ResizeEdges edge)
    {
        if (edge == _hoverEdge) return;
        _hoverEdge = edge;
        _grips.Cursor = EdgeCursor(edge);
        if (!Resizing) _grips.Light(edge, false, "");
    }

    private Cursor? EdgeCursor(ResizeEdges edge)
    {
        if (edge == ResizeEdges.Top) return Cursors.SizeAll;
        double fx = edge.HasFlag(ResizeEdges.Left) ? -1 : edge.HasFlag(ResizeEdges.Right) ? 1 : 0, fy = edge.HasFlag(ResizeEdges.Bottom) ? 1 : 0;
        if (fx == 0 && fy == 0) return null;
        var (x, y) = _frame.ToScreen(fx, fy);
        return x == 0 ? Cursors.SizeNS : y == 0 ? Cursors.SizeWE : x * y > 0 ? Cursors.SizeNWSE : Cursors.SizeNESW;
    }

    private void GripMove(object sender, MouseEventArgs e)
    {
        if (Lifting) { e.Handled = true; LiftDrag(); return; }
        if (_moveArmed) { if (_movePressed) { e.Handled = true; MoveDrag(); } return; }
        if (!Dragging) { if (!_resizeSettling) SetHoverEdge(_grips.EdgeAt(e.GetPosition(_grips))); return; }
        e.Handled = true;
        if (ResizeOvertaken()) return;
        var cursor = WindowsHost.Cursor();
        double scale = _pixelsPerDip > 0 ? _pixelsPerDip : 1;
        var (dx, dy) = _frame.FromScreen((cursor.X - _resizeStart.X) / scale, (cursor.Y - _resizeStart.Y) / scale);
        if (!_resizeCompact) { dx /= _scale; dy /= _scale; }
        bool across = !_resizeCompact && _frame.Across;
        double along = (across ? _resizeFrom.Height : _resizeFrom.Width) + (_resizeEdge.HasFlag(ResizeEdges.Right) ? 2 * dx : _resizeEdge.HasFlag(ResizeEdges.Left) ? -2 * dx : 0);
        double away = (across ? _resizeFrom.Width : _resizeFrom.Height) + (_resizeEdge.HasFlag(ResizeEdges.Bottom) ? dy : 0);
        double width = across ? away : along;
        if (_resizeCompact)
        {
            var (min, max) = CompactWidthRange(EffectiveStyle);
            _springWidth.Target = Spring.Resist(width, min, max);
        }
        else
        {
            double height = across ? along : away;
            var (minWidth, maxWidth, minHeight, maxHeight) = PageLimits;
            _springWidth.Target = Spring.Resist(width, minWidth, maxWidth);
            _springHeight.Target = Spring.Resist(height, minHeight, maxHeight);
        }
        StartSpring();
    }

    private void GripDown(object sender, MouseButtonEventArgs e)
    {
        if (_grips.Shape == ResizeGripLayer.Form.Move)
        {
            if (_grips.OverMove(e.GetPosition(_grips))) { e.Handled = true; BeginMovePress(); }
            return;
        }
        var edge = _grips.EdgeAt(e.GetPosition(_grips));
        if (edge == ResizeEdges.None) return;
        e.Handled = true;
        if (edge == ResizeEdges.Top) { BeginLiftPress(); return; }
        bool compact = _grips.Shape == ResizeGripLayer.Form.Compact;
        var style = EffectiveStyle;
        bool second = SecondGripPress(e);
        if (compact && second && !_resizeSettling) { GripDoubleClicked(style); return; }
        BeginResize(compact);
        _resizeSettling = false; _resizeByKey = false;
        _resizeEdge = edge; _resizeStart = WindowsHost.Cursor();
        SetHoverEdge(edge);
        _grips.Light(edge, true, SizeLabel(_resizeFrom.Width, _resizeFrom.Height));
        _grips.CaptureMouse();
    }

    private long _gripPressAt = long.MinValue;
    private Point _gripPressPoint;
    private bool SecondGripPress(MouseButtonEventArgs e)
    {
        long now = Environment.TickCount64;
        var point = WindowsHost.Cursor();
        bool second = e.ClickCount >= 2 || now - _gripPressAt <= GetDoubleClickTime()
            && Math.Abs(point.X - _gripPressPoint.X) <= GetSystemMetrics(36) / 2.0 && Math.Abs(point.Y - _gripPressPoint.Y) <= GetSystemMetrics(37) / 2.0;
        _gripPressAt = second ? long.MinValue : now; _gripPressPoint = point;
        return second;
    }
    [System.Runtime.InteropServices.DllImport("user32")] private static extern uint GetDoubleClickTime();
    [System.Runtime.InteropServices.DllImport("user32")] private static extern int GetSystemMetrics(int index);

    private bool BeginResize(bool compact)
    {
        RestoreFullWindowSize();
        if (compact)
        {
            if (_noticeWindow?.Item is { } shown) { _noticeWindow.HandOver(); ShowAfterBoot(shown); }
            else if (NoticeCovering) _noticeWindow?.Abort();
        }
        bool settling = SettlingHere(compact);
        if (_resizeSettling && !settling) { StopSpring(); FinishResize(); }
        if (!compact) { _monitorView?.CloseCard(); _detailPopup?.Close(); }
        if (settling) _resizeFrom = (_springWidth.Target, _springHeight.Target);
        else
        {
            var (minWidth, maxWidth, minHeight, maxHeight) = PageLimitsOf(CurrentPage);
            var (width, height) = PanelPages.Size(Settings, CurrentPage);
            _resizeFrom = compact ? (Collapsed.Surface.Width, 0) : (Math.Clamp(width, minWidth, maxWidth), Math.Clamp(height, minHeight, maxHeight));
            _springWidth = new Spring(_resizeFrom.Width); _springHeight = new Spring(_resizeFrom.Height);
            _resizeChanged = false;
        }
        _resizeCompact = compact; _resizeStyle = EffectiveStyle; _resizePage = CurrentPage; _resizeWeatherStyle = Settings.Weather.Style; Island.SettledClip = false;
        return settling;
    }

    private bool SettlingHere(bool compact) => _resizeSettling && _resizeCompact == compact && (compact ? EffectiveStyle == _resizeStyle : CurrentPage == _resizePage && (CurrentPage != PanelPage.Weather || Settings.Weather.Style == _resizeWeatherStyle));

    private string SizeLabel(double width, double height) => _resizeCompact ? $"{width:0}" : $"{width:0} × {height:0}";

#if MEM_BENCH
    internal void BenchResize(int ms, Action<string> done)
    {
        if (!_expanded || Resizing) { done("not open"); return; }
        BeginResize(false);
        _resizeSettling = false; _resizeByKey = false; _resizeEdge = ResizeEdges.Right | ResizeEdges.Bottom;
        var from = _resizeFrom;
        var (minWidth, maxWidth, minHeight, maxHeight) = PageLimits;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var gaps = new List<double>(); double last = 0; var lastTime = TimeSpan.Zero;
        EventHandler frame = null!;
        frame = (_, e) =>
        {
            var time = ((RenderingEventArgs)e).RenderingTime;
            if (time == lastTime) return;
            lastTime = time;
            double now = watch.Elapsed.TotalMilliseconds;
            gaps.Add(now - last); last = now;
            if (now >= ms || !_expanded)
            {
                CompositionTarget.Rendering -= frame;
                _springWidth.Target = from.Width; _springHeight.Target = from.Height;
                _resizeEdge = ResizeEdges.None; _resizeSettling = true;
                StartSpring();
                gaps.RemoveAt(0);
                gaps.Sort();
                done(gaps.Count == 0 ? "no frames" : $"page {CurrentPage} frames {gaps.Count} in {now:0} ms mean {gaps.Average():0.0} p50 {gaps[gaps.Count / 2]:0.0} p95 {gaps[(int)(gaps.Count * .95)]:0.0} max {gaps[^1]:0.0} over25 {gaps.Count(g => g > 25)} over40 {gaps.Count(g => g > 40)}");
                return;
            }
            double swing = Math.Sin(now / 1200 * 2 * Math.PI);
            _springWidth.Target = Spring.Resist(from.Width + 110 * swing, minWidth, maxWidth);
            _springHeight.Target = Spring.Resist(from.Height + 60 * swing, minHeight, maxHeight);
            StartSpring();
        };
        CompositionTarget.Rendering += frame;
    }
#endif
    private void StartSpring()
    {
        if (_springHooked) return;
        _springHooked = true; _springTime = TimeSpan.Zero;
        CompositionTarget.Rendering += SpringFrame;
    }
    private void StopSpring()
    {
        if (!_springHooked) return;
        _springHooked = false;
        CompositionTarget.Rendering -= SpringFrame;
    }

    private void SpringFrame(object? sender, EventArgs e)
    {
        if (ResizeOvertaken()) return;
        var time = e is RenderingEventArgs args ? args.RenderingTime : TimeSpan.Zero;
        if (_springTime != TimeSpan.Zero && time == _springTime) return;
        double dt = _springTime == TimeSpan.Zero ? 1 / 120.0 : (time - _springTime).TotalSeconds;
        _springTime = time;
        bool moving = _springWidth.Step(dt);
        if (!_resizeCompact) moving |= _springHeight.Step(dt);
        ApplyResize(Math.Round(_springWidth.Value), Math.Round(_springHeight.Value));
        if (moving) return;
        StopSpring();
        if (_resizeCompact && !_resizeSettling) CatchUpRow();
        if (_resizeSettling) FinishResize();
        else if (_weatherResizeStale && !_resizeCompact && _resizePage == PanelPage.Weather) ResizeWeather();
    }

    private bool ResizeOvertaken()
    {
        if (!Resizing || _resizeCompact != _expanded && (_resizeCompact ? EffectiveStyle == _resizeStyle : CurrentPage == _resizePage && (CurrentPage != PanelPage.Weather || Settings.Weather.Style == _resizeWeatherStyle))) return false;
        StopSpring();
        _resizeEdge = ResizeEdges.None; _resizeSettling = true;
        if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
        FinishResize();
        return true;
    }

    private (double Min, double Max) CompactWidthRange(CompactStyle style)
    {
        var (min, max) = CollapsedGeometry.WidthRange(style, MonitorBoundsDip, WorkDip, _scale);
        return (Math.Min(max, Math.Max(min, CollapsedGeometry.SurfaceWidth(style, Collapsed.Surface.Height, _compactRequired, _scale))), max);
    }

    private void ApplyResize(double width, double height)
    {
        if (_resizeCompact)
        {
            var style = EffectiveStyle;
            var (min, max) = CompactWidthRange(style);
            width = Math.Clamp(width, min, max);
            if (width == Collapsed.Surface.Width && !Settings.CompactAutoWidth(style)) return;
            _resizeChanged = true;
            Settings.SetCompactWidth(style, width / _scale); Settings.SetCompactAutoWidth(style, false);
            UpdateCollapsedGeometry();
            _rowWaits = true;
            try { SetExpanded(false, instant: true); } finally { _rowWaits = false; }
            _grips.Light(LitEdges, true, SizeLabel(Collapsed.Surface.Width, 0));
            return;
        }
        var (minWidth, maxWidth, minHeight, maxHeight) = PageLimits;
        width = Math.Clamp(width, minWidth, maxWidth);
        height = Math.Clamp(height, minHeight, maxHeight);
        if ((width, height) == PanelPages.Size(Settings, _resizePage)) return;
        bool firstFrame = !_resizeChanged;
        _resizeChanged = true;
        PanelPages.SetSize(Settings, _resizePage, width, height);
        _pageWidth = width;
        if (firstFrame) SetExpanded(true, instant: true);
        else if (!IsSuppressed && !_poweringOff)
        {
            UpdateMotion();
            LayoutExpansion(expanded: true, wasExpanded: true, instant: true, keyboard: false);
            PlaceClock(); PlacePageCapsule();
            if (IsMusicPage) UpdateMusicPosition();
            UpdateGrips();
        }
        bool stretched = _resizePage == PanelPage.Notices && NoticesContent.Visibility == Visibility.Visible && FitNoticeLayout();
        if (_resizePage == PanelPage.Monitor) RenderMonitor();
        else if (_resizePage == PanelPage.Devices) FitDevicesDuringResize();
        else if (_resizePage == PanelPage.Weather)
        {
            _weatherResizeStale = true;
            if (Environment.TickCount64 - _resizeRendered >= _weatherResizeWait) ResizeWeather();
        }
        else if (_resizePage == PanelPage.Clipboard) StretchShelf();
        else if (!stretched && Environment.TickCount64 - _resizeRendered >= 40)
        {
            _resizeRendered = Environment.TickCount64;
            if (_resizePage != PanelPage.Usage || !_details || !ModelDetailsFit())
                RenderUsage(resizingColumns: _resizePage == PanelPage.Usage && !_details);
        }
        _grips.Light(LitEdges, true, SizeLabel(width, height));
    }

    private bool _weatherResizeStale;
    private long _weatherResizeWait = 40;
    private void ResizeWeather()
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        RenderWeather();
        WeatherContent.UpdateLayout();
        double took = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        _weatherResizeWait = (long)Math.Clamp(took * 3, 40, 300);
        _resizeRendered = Environment.TickCount64;
        _weatherResizeStale = false;
    }

    private ResizeEdges LitEdges => _resizeEdge != ResizeEdges.None ? _resizeEdge : _resizeByKey ? _keyEdges : _hoverEdge;

    internal void ResizeFromKeyboard(KeyboardResize.Direction direction)
    {
        bool compact = !_expanded;
        bool horizontal = KeyboardResize.Horizontal(direction) != (compact && _frame.Across);
        if (Dragging || (compact ? !CompactResizable || !horizontal : !PanelResizable)) return;
        bool settling = SettlingHere(compact);
        var limits = PageLimitsOf(CurrentPage);
        var (min, max) = !horizontal ? (limits.MinHeight, limits.MaxHeight)
            : compact ? CollapsedGeometry.WidthRange(EffectiveStyle, MonitorBoundsDip, WorkDip, _scale) : (limits.MinWidth, limits.MaxWidth);
        double current = settling ? horizontal ? _springWidth.Target : _springHeight.Target
            : Math.Clamp(compact ? Collapsed.Surface.Width : horizontal ? PanelPages.Size(Settings, CurrentPage).Width : PanelPages.Size(Settings, CurrentPage).Height, min, max);
        double next = KeyboardResize.Next(current, direction, min, max);
        // At a limit nothing moves and nothing is saved: a key held there costs nothing, and a collapsed surface that widens to
        if (next == current) return;
        if (!BeginResize(compact)) { _resizeByKey = true; _keyEdges = ResizeEdges.None; }
        _resizeSettling = true;
        _keyEdges |= horizontal ? ResizeEdges.Left | ResizeEdges.Right : ResizeEdges.Bottom;
        if (horizontal) _springWidth.Target = next; else _springHeight.Target = next;
        StartSpring();
    }

    private void EndResize()
    {
        var edge = _resizeEdge;
        _resizeEdge = ResizeEdges.None; _resizeSettling = true;
        if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
        _grips.Light(edge, true, "");
        if (_springHooked) return;
        FinishResize();
    }

    private void FinishResize()
    {
        bool compact = _resizeCompact, byKey = _resizeByKey;
        _resizeSettling = false; _resizeCompact = false; _resizeByKey = false; _keyEdges = ResizeEdges.None; _weatherResizeStale = false;
        _noticeResizeSaved = !compact && _resizePage == PanelPage.Notices;
        try { if (_resizeChanged) _app.UpdateSettingsFor(Profile, Settings.Copy()); else ApplySettings(); }
        finally { _noticeResizeSaved = false; }
        if (compact) SettleCompactFlow();
        _resizeChanged = false;
        _hoverEdge = ResizeEdges.None;
        UpdateGrips();
        var cursor = WindowsHost.Cursor();
        SetHoverEdge(TrackGrips(cursor));
        _grips.Light(_hoverEdge, false, "");
        if (compact || !_expanded) return;
        if (Island.IsMouseOver || InsideOpenPanel(cursor)) { PointerChanged(true); return; }
        if (byKey) { PointerChanged(false); return; }
        _pointerInside = false; _hover.Stop();
        _leave.Stop(); _leave.Interval = TimeSpan.FromMilliseconds(ResizeLinger); _leave.Start();
    }
}
