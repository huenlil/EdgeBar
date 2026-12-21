using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using EdgeBar.Core;

namespace EdgeBar;

internal static class Soft
{
    public static readonly IEasingFunction Out = Frozen(new BezierEase(.22, .8, .28, 1));
    public static readonly IEasingFunction InOut = Frozen(new BezierEase(.45, 0, .25, 1));
    public static readonly IEasingFunction Settle = Frozen(new BezierEase(.45, 0, .12, 1));
    public static readonly IEasingFunction Drawer = Frozen(new BezierEase(.32, .72, 0, 1));
    public static readonly IEasingFunction Follow = Frozen(new FollowEase());
    public static readonly IEasingFunction Bounce = Frozen(new BounceEase());

    public const int Quick = 160, Short = 240, Hover = (int)(Eased.Hover * 1000), HoverOut = (int)(Eased.HoverOut * 1000 + .5), Choose = (int)(Eased.Seconds * 750), Move = (int)(Eased.Seconds * 1000);
    public const int Press = PressFeedback.Down, PressFill = PressFeedback.Fill;
    public const double PressScale = PressFeedback.Scale;
    public const double Shrunk = .94;

    public static bool Enabled => For((Application.Current as App)?.Settings);
    public static bool For(AppSettings? settings) =>
        MotionConditions.Allowed(settings?.Animations != false, SystemParameters.HighContrast);
    public static bool At(DependencyObject? element) => PanelOf(element) is { } panel ? For(panel.PanelSettings) : Enabled;
    private static MainWindow? PanelOf(DependencyObject? element)
    {
        for (int step = 0; element is not null && step < 512; step++)
        {
            switch (element)
            {
                case MainWindow panel: return panel;
                case Window window: element = window.Owner; continue;
                case System.Windows.Controls.ContextMenu { PlacementTarget: { } target }: element = target; continue;
                case System.Windows.Controls.ToolTip { PlacementTarget: { } target }: element = target; continue;
                case System.Windows.Controls.Primitives.Popup { PlacementTarget: { } target }: element = target; continue;
            }
            element = LogicalTreeHelper.GetParent(element) ?? (element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : null);
        }
        return null;
    }
    public static bool Scrolls(AppSettings? settings) => MotionConditions.Scrolls(settings?.Animations != false);

    public static DoubleAnimation Fade(double from, double to, int milliseconds, IEasingFunction? easing = null) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = easing ?? Out };

    public static void Enter(UIElement? element, double drop = 6)
    {
        if (element is null || !At(element)) return;
        var start = Fade(0, 1, Short); start.FillBehavior = FillBehavior.Stop;
        element.BeginAnimation(UIElement.OpacityProperty, start);
        if (element.RenderTransform is not (null or MatrixTransform { Matrix.IsIdentity: true } or TranslateTransform { IsFrozen: false })) return;
        if (element.RenderTransform is not TranslateTransform shift) element.RenderTransform = shift = new TranslateTransform();
        var fall = Fade(-drop, 0, Short + 60); fall.FillBehavior = FillBehavior.Stop;
        shift.BeginAnimation(TranslateTransform.YProperty, fall);
    }

    public static void Enter(UIElement? element, double fromOpacity, double fromY)
    {
        if (element is null || !At(element)) return;
        int time = Math.Max(Quick / 2, (int)(Short * Math.Clamp(1 - fromOpacity, 0, 1)));
        var start = Fade(fromOpacity, 1, time); start.FillBehavior = FillBehavior.Stop;
        element.BeginAnimation(UIElement.OpacityProperty, start);
        if (element.RenderTransform is not (null or MatrixTransform { Matrix.IsIdentity: true } or TranslateTransform { IsFrozen: false })) return;
        if (element.RenderTransform is not TranslateTransform shift) element.RenderTransform = shift = new TranslateTransform();
        var fall = Fade(fromY, 0, time + 60); fall.FillBehavior = FillBehavior.Stop;
        shift.BeginAnimation(TranslateTransform.YProperty, fall);
    }

    public static void Leave(UIElement element, Action done, double rise = 4)
    {
        var fade = Fade(element.Opacity, 0, Quick);
        fade.Completed += (_, _) => done();
        element.BeginAnimation(UIElement.OpacityProperty, fade);
        if (element.RenderTransform is not (null or MatrixTransform { Matrix.IsIdentity: true } or TranslateTransform { IsFrozen: false })) return;
        if (element.RenderTransform is not TranslateTransform shift) element.RenderTransform = shift = new TranslateTransform();
        shift.BeginAnimation(TranslateTransform.YProperty, Fade(shift.Y, -rise, Quick));
    }

    public static void Pressed(ScaleTransform scale, bool down, bool animate)
    {
        Glide(scale, ScaleTransform.ScaleXProperty, down ? PressScale : 1, animate, PressFeedback.ScaleLength(down));
        Glide(scale, ScaleTransform.ScaleYProperty, down ? PressScale : 1, animate, PressFeedback.ScaleLength(down));
    }

    public static void Glide<T>(T target, DependencyProperty property, double to, bool animate, int milliseconds = Hover, double tolerance = 0)
        where T : DependencyObject, IAnimatable
    {
        double from = (double)target.GetValue(property);
        target.BeginAnimation(property, null);
        target.SetValue(property, to);
        if (!animate || !double.IsFinite(from) || Math.Abs(from - to) <= tolerance) return;
        target.BeginAnimation(property, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Follow, FillBehavior = FillBehavior.Stop });
    }

    public static void Glide(SolidColorBrush brush, Color to, bool animate, int milliseconds = Hover)
    {
        var from = brush.Color;
        brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        brush.Color = to;
        if (animate && from != to) brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Follow, FillBehavior = FillBehavior.Stop });
    }

    private static IEasingFunction Frozen(Freezable ease) { ease.Freeze(); return (IEasingFunction)ease; }
}

public sealed class BezierEase : EasingFunctionBase
{
    private readonly double _x1, _y1, _x2, _y2;
    public BezierEase(double x1, double y1, double x2, double y2) { _x1 = x1; _y1 = y1; _x2 = x2; _y2 = y2; EasingMode = EasingMode.EaseIn; }
    protected override Freezable CreateInstanceCore() => new BezierEase(_x1, _y1, _x2, _y2);
    protected override double EaseInCore(double normalizedTime) => Curves.Bezier(_x1, _y1, _x2, _y2, normalizedTime);
}

public sealed class FollowEase : EasingFunctionBase
{
    public FollowEase() { EasingMode = EasingMode.EaseIn; }
    protected override Freezable CreateInstanceCore() => new FollowEase();
    protected override double EaseInCore(double normalizedTime) => Curves.Follow(normalizedTime);
}

public sealed class BounceEase : EasingFunctionBase
{
    public BounceEase() { EasingMode = EasingMode.EaseIn; }
    protected override Freezable CreateInstanceCore() => new BounceEase();
    protected override double EaseInCore(double normalizedTime) => Curves.Bounce(normalizedTime);
}
