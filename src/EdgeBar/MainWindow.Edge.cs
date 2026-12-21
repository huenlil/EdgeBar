using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private EdgeFrame _frame = EdgeFrame.For(ScreenEdge.Top, 1920, 1080, new DipRect(0, 0, 1920, 1032));
    private ScreenEdge? _framedEdge;

    private double FrameWidth
    {
        get => _frame.Across ? Height : Width;
        set { if (_frame.Across) Height = value; else Width = value; }
    }
    private double FrameHeight
    {
        get => _frame.Across ? Width : Height;
        set { if (_frame.Across) Width = value; else Height = value; }
    }

    private bool ColumnFor(CompactStyle style) => _frame.Across && style == CompactStyle.Notch;
    private bool CompactColumnMode => ColumnFor(Collapsed.Style);

    private bool ApplyFrame()
    {
        var edge = _frame.Edge;
        if (_framedEdge == edge) return false;
        bool changed = _framedEdge is not null;
        bool turned = _framedEdge is not { } before || (before is ScreenEdge.Left or ScreenEdge.Right) != _frame.Across;
        _framedEdge = edge;
        Stage.LayoutTransform = Turn(_frame.Matrix);
        IslandContent.LayoutTransform = Turn(_frame.Upright);
        FitMusicWash();
        if (_frame.Across) BindingOperations.ClearBinding(ExpandedContent, WidthProperty);
        else if (BindingOperations.GetBindingExpression(ExpandedContent, WidthProperty) is null)
            ExpandedContent.SetBinding(WidthProperty, new Binding(nameof(ActualWidth)) { Source = Island, Converter = _unscaled });
        (ExpandedContent.HorizontalAlignment, ExpandedContent.VerticalAlignment) = edge switch
        {
            ScreenEdge.Bottom => (HorizontalAlignment.Center, VerticalAlignment.Bottom),
            ScreenEdge.Left => (HorizontalAlignment.Left, VerticalAlignment.Center),
            ScreenEdge.Right => (HorizontalAlignment.Right, VerticalAlignment.Center),
            _ => (HorizontalAlignment.Center, VerticalAlignment.Top)
        };
        _grips.Upright = Turn(_frame.Upright);
        MusicIndicator.ClearValue(WidthProperty); MusicIndicator.ClearValue(HeightProperty);
        MusicIndicator.HorizontalAlignment = _frame.Across ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        MusicIndicator.VerticalAlignment = _frame.Across ? VerticalAlignment.Top : VerticalAlignment.Center;
        _compactRendered = null;
        if (turned) { _compactWanted = double.NaN; _compactColumn = double.NaN; }
        return changed;
    }

    private static Transform Turn((double M11, double M12, double M21, double M22) m)
    {
        if (m == (1, 0, 0, 1)) return Transform.Identity;
        var transform = new MatrixTransform(new Matrix(m.M11, m.M12, m.M21, m.M22, 0, 0));
        transform.Freeze();
        return transform;
    }

    private DipRect _screenMonitor = FallbackMonitor, _screenWork = FallbackWork;
    private (ScreenEdge Edge, bool OverTaskbar)? CapsuleBottomDock()
    {
        var surface = CapsuleFromLine ? PeekCapsule(null, ShapeAsks.Required).Surface : CollapsedGeometry.Resolve(Settings, CompactStyle.Capsule, _screenMonitor, _screenWork, _pixelsPerDip, null, 0, _scale).Surface;
        if (surface.Y - _screenWork.Y <= CollapsedHover.BridgeMaxGap) return null;
        if (surface.Bottom > _screenWork.Bottom + .5) return (ScreenEdge.Bottom, true);
        return _screenWork.Bottom - surface.Bottom <= CollapsedHover.BridgeMaxGap ? (ScreenEdge.Bottom, false) : null;
    }

    private (ScreenEdge Edge, bool OverTaskbar)? _framedDock;
    private bool _edgeClearing, _edgeCleared, _edgeArriving;
    private bool ClearBeforeMoving(bool animatePage)
    {
        if (_edgeClearing) return true;
        var (edge, overTaskbar) = Dock(EffectiveStyle);
        if (_framedDock is not { } framed || (edge, overTaskbar) == framed
            || EdgeFrame.For(edge, _screenMonitor.Width, _screenMonitor.Height, _screenWork, overTaskbar) == _frame || !IsVisible || IsSuppressed || _hiding || _moveOverlay is not null || !(HoverZone.Opacity > 0)) return false;
        _edgeClearing = true;
        SetImmediate(HoverZone, OpacityProperty, 0d);
        WaitBlankFrames(() => true, () =>
        {
            _edgeClearing = false; _edgeCleared = true;
            ApplySettings(animatePage);
        }, () => _edgeClearing = false);
        return true;
    }

    private void FadeInOnNewEdge(bool cleared)
    {
        if (_moveOverlay is not null) return;
        if (_bootWaiting || _bootDot || _poweringOff || !Animates || Settings.AnimationDuration <= 0) { if (cleared) SetImmediate(HoverZone, OpacityProperty, 1d); return; }
        SetImmediate(HoverZone, OpacityProperty, 0d);
        _edgeArriving = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _edgeArriving = false;
            if (!IsVisible || _hiding || _moveOverlay is not null) return;
            SetImmediate(HoverZone, OpacityProperty, 1d);
            HoverZone.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Math.Max(120, Settings.AnimationDuration * .6))) { EasingFunction = Soft.Out, FillBehavior = FillBehavior.Stop });
        });
    }
}
