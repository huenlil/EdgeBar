using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private bool _booting, _poweringOff, _bootWaiting, _bootDot;
    private long _bootEnds;
    private bool BootHoldsPointer => _bootWaiting || Environment.TickCount64 < _bootEnds;
    private const double BootSwell = 1.0, PowerOffShrink = PanelMotion.CloseFactor;
    internal static int PowerOffLength(int duration) => (int)(duration * PowerOffShrink + DotMotion.PowerOffLength);

    private double DotLeft(CollapsedShape shape) => shape.Surface.X + (shape.Surface.Width - DotMotion.Size) / 2 - _windowOffset;
    private static double DotTop(CollapsedShape shape) => Math.Max(DotMotion.Headroom, shape.Surface.Y + Math.Max(0, shape.Surface.Height - DotMotion.Size));

    private ScaleTransform? _dotSquash;
    private TranslateTransform? _dotLift;
    private void ResetDotPose()
    {
        if (_dotSquash is null || _dotLift is null) return;
        SetImmediate(_dotSquash, ScaleTransform.ScaleXProperty, 1d); SetImmediate(_dotSquash, ScaleTransform.ScaleYProperty, 1d);
        SetImmediate(_dotLift, TranslateTransform.YProperty, 0d);
    }
    private void PoseDot(Func<double, DotPose> pose, double length, double delay = 0, Action? completed = null)
    {
        if (_dotSquash is null || _dotLift is null)
        {
            _dotSquash = new ScaleTransform(); _dotLift = new TranslateTransform();
            Island.RenderTransformOrigin = new Point(.5, 1);
            Island.RenderTransform = new TransformGroup { Children = { _dotSquash, _dotLift } };
        }
        PoseAnimation Part(Func<DotPose, double> part) => new(t => part(pose(t)), length) { BeginTime = TimeSpan.FromMilliseconds(delay) };
        var lift = Part(p => -p.Lift);
        if (completed is not null) lift.Completed += (_, _) => completed();
        _dotLift.BeginAnimation(TranslateTransform.YProperty, lift, HandoffBehavior.SnapshotAndReplace);
        _dotSquash.BeginAnimation(ScaleTransform.ScaleXProperty, Part(p => p.ScaleX), HandoffBehavior.SnapshotAndReplace);
        _dotSquash.BeginAnimation(ScaleTransform.ScaleYProperty, Part(p => p.ScaleY), HandoffBehavior.SnapshotAndReplace);
        HoverZone.BeginAnimation(OpacityProperty, Part(p => p.Opacity), HandoffBehavior.SnapshotAndReplace);
    }

    private bool HasRoomToBounce(double width, double height, double left, double gap)
    {
        double give = Curves.BounceOvershoot;
        double grow = Math.Max(0, width - Island.Width) * give, rise = Math.Max(0, height - Island.Height) * give;
        return double.IsFinite(grow) && double.IsFinite(rise) && left - grow / 2 >= 0 && left + width + grow / 2 <= FrameWidth && gap + height + rise <= FrameHeight;
    }

    private bool CanAnimateLifecycle => IsVisible && Animates && Settings.AnimationDuration > 0 && !_preview;

    private void Boot()
    {
        if (_poweringOff || _app.Exiting || _retiring) return;
        if (_expanded || IsSuppressed || !CanAnimateLifecycle) { SetImmediate(HoverZone, OpacityProperty, 1d); return; }
        SetImmediate(HoverZone, OpacityProperty, 0d);
        _bootWaiting = true;
        FollowPixelShift();
        _app.PixelShiftSoon();
        int boot = ++_boot;
        var wait = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromMilliseconds(BootWait) };
        void Start() { wait.Stop(); if (boot == _boot) BeginBoot(); }
        wait.Tick += (_, _) => Start();
        wait.Start();
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, Start);
    }
    private int _boot;
    private const int BootWait = 700;

    private void BeginBoot()
    {
        int boot = ++_boot; _bootWaiting = false;
        if (_poweringOff || _app.Exiting || _retiring) return;
        if (_expanded || IsSuppressed || !CanAnimateLifecycle) { SetImmediate(HoverZone, OpacityProperty, 1d); return; }
        var shape = Collapsed = CollapsedNow();
        PlaceDot(shape);
        _bootDot = true; Island.SettledClip = false;
        SetImmediate(ShadowHost, OpacityProperty, 0d);
        if (Compact.Visibility == Visibility.Visible)
        {
            SetImmediate(Compact, OpacityProperty, 0d);
            SetImmediate(CompactScale, ScaleTransform.ScaleXProperty, Soft.Shrunk); SetImmediate(CompactScale, ScaleTransform.ScaleYProperty, Soft.Shrunk);
        }
        const double swell = DotMotion.SwellStart;
        _bootEnds = Environment.TickCount64 + (long)(swell + Settings.AnimationDuration * BootSwell);
        SetImmediate(HoverZone, OpacityProperty, 0d);
        PoseDot(DotMotion.Boot, swell, completed: () =>
        {
            if (boot != _boot || _poweringOff || _app.Exiting || _retiring) return;
            _bootDot = false;
            ResetDotPose();
            SetImmediate(HoverZone, OpacityProperty, 1d);
            if (_expanded) return;
            _booting = true;
            SetExpanded(false);
        });
    }

    private void EndBoot()
    {
        if (!BootHoldsPointer) return;
        ++_boot; _bootWaiting = false; _bootEnds = 0; _bootDot = false;
        ResetDotPose();
        SetImmediate(HoverZone, OpacityProperty, 1d);
    }

    private bool KeepBootDot(CollapsedShape shape)
    {
        if (!_bootDot) return false;
        double dot = DotMotion.Size;
        SetImmediate(HoverZone, MarginProperty, new Thickness(DotLeft(shape), 0, 0, 0));
        SetImmediate(Island, WidthProperty, dot);
        SetImmediate(Island, HeightProperty, dot);
        SetImmediate(Island, MarginProperty, new Thickness(0, DotTop(shape), 0, 0));
        SetImmediate(Island, Border.CornerRadiusProperty, new CornerRadius(dot / 2));
        SetImmediate(Island, IslandBorder.ShoulderRadiusProperty, 0d);
        SetImmediate(Island, IslandBorder.TopRimOpacityProperty, 1d);
        SetImmediate(Compact, OpacityProperty, 0d);
        SetImmediate(MusicIndicator, OpacityProperty, 0d);
        SetImmediate(ShadowHost, OpacityProperty, 0d);
        return true;
    }

    private void PlaceDot(CollapsedShape shape)
    {
        double dot = DotMotion.Size;
        SetImmediate(HoverZone, MarginProperty, new Thickness(DotLeft(shape), 0, 0, 0));
        SetImmediate(Island, WidthProperty, dot); SetImmediate(Island, HeightProperty, dot);
        SetImmediate(Island, MarginProperty, new Thickness(0, DotTop(shape), 0, 0));
        SetImmediate(Island, Border.CornerRadiusProperty, new CornerRadius(dot / 2));
        SetImmediate(Island, IslandBorder.ShoulderRadiusProperty, 0d);
        SetImmediate(Island, IslandBorder.MaterialOpacityProperty, 1d);
        SetImmediate(Island, IslandBorder.TopRimOpacityProperty, 1d);
        SetImmediate(Island, OpacityProperty, 1d);
        SetImmediate(_surface, SolidColorBrush.ColorProperty, Look.ColorOf("surface"));
        SetImmediate(MusicIndicator, OpacityProperty, 0d);
        ResetDotPose();
    }

    internal void PowerOff(Action gone)
    {
        if (_poweringOff) { _whenGone += gone; return; }
        if (!CanAnimateLifecycle) { gone(); return; }
        int boot = ++_boot; _bootWaiting = false; _bootEnds = 0; _bootDot = false;
        _noticeWindow?.Vanish();
        if (_expanded) SetExpanded(false, instant: true);
        CancelCompactFade(restoreContent: true);
        _hover.Stop(); _leave.Stop(); _pointerInside = false; _cursorInCompact = false;
        _poweringOff = true; _whenGone = gone; Island.SettledClip = false;
        FollowPixelShift();
        UpdateGrips();
        ResetDotPose();
        var shape = Collapsed;
        double dot = DotMotion.Size;
        int shrink = (int)(Settings.AnimationDuration * PowerOffShrink);
        Track compact = new(0, .35), surface = new(.1, 1), corners = new(.1, .55), shadow = new(0, .45), tone = new(0, .5);
        Animate(Compact, OpacityProperty, 0, shrink, compact, Soft.Out);
        Animate(MusicIndicator, OpacityProperty, 0, shrink, compact, Soft.Out);
        Animate(CompactScale, ScaleTransform.ScaleXProperty, Soft.Shrunk, shrink, compact, Soft.Out);
        Animate(CompactScale, ScaleTransform.ScaleYProperty, Soft.Shrunk, shrink, compact, Soft.Out);
        Animate(ShadowHost, OpacityProperty, 0, shrink, shadow, Soft.Out);
        Animate(Island, IslandBorder.MaterialOpacityProperty, 1, shrink, tone, Soft.Out);
        Animate(Island, IslandBorder.TopRimOpacityProperty, 1, shrink, corners, Soft.Out);
        _surface.BeginAnimation(SolidColorBrush.ColorProperty, Timed(new ColorAnimation { To = Look.ColorOf("surface"), EasingFunction = Soft.InOut }, shrink, tone), HandoffBehavior.SnapshotAndReplace);
        Animate(Island, IslandBorder.ShoulderRadiusProperty, 0, shrink, corners, Soft.InOut);
        Island.BeginAnimation(Border.CornerRadiusProperty, Timed(new CornerRadiusAnimation { To = new CornerRadius(dot / 2), EasingFunction = Soft.Out }, shrink, corners), HandoffBehavior.SnapshotAndReplace);
        Island.BeginAnimation(MarginProperty, Timed(new ThicknessAnimation { To = new Thickness(0, DotTop(shape), 0, 0), EasingFunction = Soft.Settle }, shrink, surface), HandoffBehavior.SnapshotAndReplace);
        HoverZone.BeginAnimation(MarginProperty, Timed(new ThicknessAnimation { To = new Thickness(DotLeft(shape), 0, 0, 0), EasingFunction = Soft.Settle }, shrink, surface), HandoffBehavior.SnapshotAndReplace);
        Animate(Island, HeightProperty, dot, shrink, surface, Soft.Settle);
        Animate(Island, WidthProperty, dot, shrink, surface, Soft.Settle);
        Sink(shape, boot, shrink);
    }
    private Action? _whenGone;
    private DropMerge? _merge;

    private void Sink(CollapsedShape shape, int boot, int after)
    {
        PoseDot(DotMotion.PowerOff, DotMotion.Touchdown, after, () =>
        {
            if (boot != _boot || !_poweringOff) return;
            MergeIntoWater(shape, boot);
        });
    }

    private void MergeIntoWater(CollapsedShape shape, int boot)
    {
        ResetDotPose();
        SetImmediate(Island, OpacityProperty, 0d);
        SetImmediate(HoverZone, OpacityProperty, 1d);
        if (_merge is null) { _merge = new DropMerge { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top }; Stage.Children.Add(_merge); }
        double width = DotMotion.Size * 4, height = DotMotion.Size * 2 + DropMerge.WaterBelow, floor = DotTop(shape) + DotMotion.Size;
        _merge.Width = width; _merge.Height = height;
        _merge.Margin = new Thickness(DotLeft(shape) + DotMotion.Size / 2 - width / 2, floor - (height - DropMerge.WaterBelow), 0, 0);
        var fill = _surface.Color; fill.A = (byte)Math.Round(fill.A * Island.SurfaceOpacity);
        _merge.Fill = fill;
        _merge.Visibility = Visibility.Visible;
        SetImmediate(_merge, DropMerge.ProgressProperty, 0d);
        var progress = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(DotMotion.SinkLength)) { EasingFunction = null };
        progress.Completed += (_, _) =>
        {
            if (boot != _boot || !_poweringOff) return;
            HideMerge();
            _poweringOff = false;
            var whenGone = _whenGone; _whenGone = null;
            whenGone?.Invoke();
        };
        _merge.BeginAnimation(DropMerge.ProgressProperty, progress);
    }

    private void HideMerge()
    {
        if (_merge is null) return;
        SetImmediate(_merge, DropMerge.ProgressProperty, 0d);
        _merge.Visibility = Visibility.Collapsed;
    }

    private bool _morphingShape;
    internal void MorphShape()
    {
        _morphingShape = !_expanded && !_poweringOff && IsVisible && Animates && Settings.AnimationDuration > 0 && !_bootWaiting;
        ApplySettings(true);
        _morphingShape = false;
    }
}

internal sealed class PoseAnimation : DoubleAnimationBase
{
    private readonly Func<double, double> _at;
    public PoseAnimation(Func<double, double> at, double length) { _at = at; Duration = TimeSpan.FromMilliseconds(Math.Max(1, length)); }
    protected override Freezable CreateInstanceCore() => new PoseAnimation(_at, 1);
    protected override double GetCurrentValueCore(double defaultOriginValue, double defaultDestinationValue, AnimationClock animationClock)
        => _at((animationClock.CurrentTime ?? TimeSpan.Zero).TotalMilliseconds);
}
