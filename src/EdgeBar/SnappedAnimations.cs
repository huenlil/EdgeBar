using System.Windows;
using System.Windows.Media.Animation;
using EdgeBar.Core;

namespace EdgeBar;

public sealed class SnappedWidthAnimation : AnimationTimeline
{
    public double To { get; set; }
    public double Page { get; set; }
    public double Scale { get; set; } = 1;
    public IEasingFunction? EasingFunction { get; set; }
    public override Type TargetPropertyType => typeof(double);
    protected override Freezable CreateInstanceCore() => new SnappedWidthAnimation { To = To, Page = Page, Scale = Scale, EasingFunction = EasingFunction };
    public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock animationClock)
    {
        double p = animationClock.CurrentProgress ?? 0;
        return SurfaceSnap.Width((double)defaultOriginValue, To, EasingFunction?.Ease(p) ?? p, Scale, Page);
    }
}

public sealed class SnappedLeftAnimation : AnimationTimeline
{
    public double To { get; set; }
    public double FromWidth { get; set; }
    public double ToWidth { get; set; }
    public double Page { get; set; }
    public double Scale { get; set; } = 1;
    public IEasingFunction? EasingFunction { get; set; }
    public override Type TargetPropertyType => typeof(Thickness);
    protected override Freezable CreateInstanceCore() => new SnappedLeftAnimation { To = To, FromWidth = FromWidth, ToWidth = ToWidth, Page = Page, Scale = Scale, EasingFunction = EasingFunction };
    public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock animationClock)
    {
        double p = animationClock.CurrentProgress ?? 0;
        return new Thickness(SurfaceSnap.Left(((Thickness)defaultOriginValue).Left, To, FromWidth, ToWidth, EasingFunction?.Ease(p) ?? p, Scale, Page), 0, 0, 0);
    }
}
