using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public partial class MainWindow
{
    private bool _iconHidden;
    private long _compactPressAt = long.MinValue;
    private Point _compactPressPoint;
    private DispatcherTimer? _compactClickTimer;
    private DispatcherTimer? _clockDoubleClickTimer;
    private bool _iconDragArmed;
    private Point _iconDragOrigin;

    internal bool IsIconHidden => _iconHidden && !_preview;

    private void InitializeIconHide()
    {
        HoverZone.MouseMove += IconHide_MouseMove;
        HoverZone.LostMouseCapture += (_, _) => CancelIconDrag();
        Closed += (_, _) => { _compactClickTimer?.Stop(); _clockDoubleClickTimer?.Stop(); };
    }

    private void CancelIconDrag()
    {
        _iconDragArmed = false;
        if (HoverZone.IsMouseCaptured) HoverZone.ReleaseMouseCapture();
    }

    private void ResetCompactDoubleClick() => _compactPressAt = long.MinValue;

    private bool SecondCompactPress(MouseButtonEventArgs e)
    {
        long now = Environment.TickCount64;
        var point = WindowsHost.Cursor();
        bool second = e.ClickCount >= 2 || now - _compactPressAt <= GetDoubleClickTime()
            && Math.Abs(point.X - _compactPressPoint.X) <= GetSystemMetrics(36) / 2.0
            && Math.Abs(point.Y - _compactPressPoint.Y) <= GetSystemMetrics(37) / 2.0;
        _compactPressAt = second ? long.MinValue : now;
        _compactPressPoint = point;
        return second;
    }

    private static int CompactDoubleClickWait() => Math.Clamp((int)GetDoubleClickTime(), 180, 260);

    internal void ToggleIconHidden() => SetIconHidden(!_iconHidden);

    internal void SetIconHidden(bool hidden)
    {
        if (_iconHidden == hidden || _poweringOff) return;
        _compactClickTimer?.Stop();
        _clockDoubleClickTimer?.Stop();
        CancelIconDrag();
        ResetCompactDoubleClick();
        if (_moveArmed) CancelMove();
        if (_liftPress) LiftReleased();
        _iconHidden = hidden;
        _hover.Stop();
        _leave.Stop();
        HideHoverFrame();
        CloseDockMenu();
        if (hidden)
        {
            _peek.Reset();
            _noticeWindow?.Vanish();
            _pointerInside = false;
            _cursorInCompact = false;
            if (_expanded)
            {
                if (_framedDock is { } framed && Dock(EffectiveStyle) != framed)
                {
                    SetExpanded(false, instant: true);
                    ApplySettings(true);
                }
                else SetExpanded(false);
            }
            else MorphShape();
        }
        else
        {
            _dragHold = true;
            _cursorInCompact = false;
            _pointerInside = false;
            _compactRendered = null;
            MorphShape();
        }
    }

    private void RenderCompactIcon()
    {
        _compactRendered = Collapsed;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double inner = Math.Min(Collapsed.ContentWidth, Collapsed.Surface.Height);
        double ratio = Collapsed.Style == CompactStyle.Notch ? 0.68 : 0.62;
        double iconSize = Snap(Math.Clamp(inner * ratio, 14, Collapsed.Style == CompactStyle.Notch ? 36 : 34), dpi);
        var source = EdgeBarIcon.Load((int)Math.Ceiling(iconSize * dpi));
        var image = new Image
        {
            Source = source,
            Width = iconSize,
            Height = iconSize,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        AutomationProperties.SetName(image, "EdgeBar");
        CompactRings.Children.Add(image);
    }

    private void HandleCompactLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_expanded || _preview || _moveArmed || IsSuppressed || _poweringOff) return;
        if (IsIconHidden)
        {
            e.Handled = true;
            if (SecondCompactPress(e)) { CancelIconDrag(); SetIconHidden(false); return; }
            _iconDragArmed = true;
            _iconDragOrigin = WindowsHost.Cursor();
            HoverZone.CaptureMouse();
            return;
        }
        if (PointerOnDock() && _compactDock is { IsVisible: true })
        {
            ResetCompactDoubleClick();
            _islandPressed = true;
            return;
        }
        _hover.Stop();
        if (SecondCompactPress(e))
        {
            _compactClickTimer?.Stop();
            _islandPressed = false;
            e.Handled = true;
            SetIconHidden(true);
            return;
        }
        _islandPressed = true;
    }

    private void HandleCompactLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsIconHidden) { CancelIconDrag(); _islandPressed = false; e.Handled = true; return; }
        bool pressed = _islandPressed;
        _islandPressed = false;
        if (pressed && !_expanded && !_preview && !_moveArmed && !IsSuppressed && PointerOnDock() && _compactDock is { IsVisible: true } dockAnchor)
        {
            e.Handled = true;
            _hover.Stop();
            _leave.Stop();
            if (_dockFan is { IsVisible: true }) CloseDockMenu();
            else OpenDockQuickMenu(dockAnchor, fromHotkey: false);
            return;
        }
        if (!pressed || _expanded || _preview || _moveArmed || IsSuppressed || !Settings.ClickToExpand && !IslandFromLine) return;
        e.Handled = true;
        _hover.Stop();
        _leave.Stop();
        _compactClickTimer ??= new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
        _compactClickTimer.Stop();
        _compactClickTimer.Interval = TimeSpan.FromMilliseconds(CompactDoubleClickWait());
        _compactClickTimer.Tick -= CompactClickTick;
        _compactClickTimer.Tick += CompactClickTick;
        _compactClickTimer.Start();
    }

    private void CompactClickTick(object? sender, EventArgs e)
    {
        _compactClickTimer?.Stop();
        if (!_expanded && !IsIconHidden && !_preview && !_moveArmed && !IsSuppressed) OpenAtPointer();
    }

    private void IconHide_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_iconDragArmed) return;
        if (!IsIconHidden || _expanded || _preview || _moveArmed || ClickThrough || IsSuppressed || _poweringOff || Mouse.LeftButton != MouseButtonState.Pressed)
        {
            CancelIconDrag();
            return;
        }
        var cursor = WindowsHost.Cursor();
        if (Math.Abs(cursor.X - _iconDragOrigin.X) < MoveThreshold && Math.Abs(cursor.Y - _iconDragOrigin.Y) < MoveThreshold) return;
        var origin = _iconDragOrigin;
        CancelIconDrag();
        ResetCompactDoubleClick();
        BeginDirectIconMove(origin, cursor);
    }

    private bool PointOnClockLabel(MouseButtonEventArgs e)
    {
        if (!ClockLabel.IsVisible || ClockLabel.ActualWidth <= 0) return false;
        var at = e.GetPosition(ClockLabel);
        const double room = 4;
        return at.X >= -room && at.Y >= -room && at.X <= ClockLabel.ActualWidth + room && at.Y <= ClockLabel.ActualHeight + room;
    }

    private void HandlePreviewLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!_expanded || _preview || IsSuppressed || _poweringOff || _moveArmed || Resizing) return;
        bool onClock = PointOnClockLabel(e);
        if (e.ClickCount == 3 && onClock)
        {
            _clockDoubleClickTimer?.Stop();
            ResetCompactDoubleClick();
            ShowMemoryMark(_app.ReleaseMemoryNow());
            return;
        }
        if (!IsBlankToolbarHit(e)) return;
        if (SecondCompactPress(e))
        {
            if (_liftPress) LiftReleased();
            if (onClock)
            {
                _clockDoubleClickTimer ??= new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
                _clockDoubleClickTimer.Stop();
                _clockDoubleClickTimer.Interval = TimeSpan.FromMilliseconds(CompactDoubleClickWait());
                _clockDoubleClickTimer.Tick -= ClockDoubleClickTick;
                _clockDoubleClickTimer.Tick += ClockDoubleClickTick;
                _clockDoubleClickTimer.Start();
            }
            else
            {
                e.Handled = true;
                SetIconHidden(true);
            }
        }
    }

    private void ClockDoubleClickTick(object? sender, EventArgs e)
    {
        _clockDoubleClickTimer?.Stop();
        if (_expanded && !IsIconHidden && !_preview && !IsSuppressed) SetIconHidden(true);
    }

    private bool IsBlankToolbarHit(MouseButtonEventArgs e)
    {
        if (!Toolbar.IsVisible || Toolbar.ActualWidth <= 0 || Toolbar.ActualHeight <= 0) return false;
        var at = e.GetPosition(Toolbar);
        if (at.X < 0 || at.X > Toolbar.ActualWidth || at.Y < -ExpandedContent.Margin.Top || at.Y > Toolbar.ActualHeight) return false;
        for (var node = e.OriginalSource as DependencyObject; node is not null && !ReferenceEquals(node, Toolbar);)
        {
            if (node is ButtonBase or TextBoxBase or PasswordBox or Selector or Slider or ScrollBar or MenuBase or Thumb
                || ReferenceEquals(node, PageSwitch))
                return false;
            node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }
        return true;
    }
}
