using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using EdgeBar.Core;

namespace EdgeBar;

internal static class Feedback
{
    public static readonly DependencyProperty FadeProperty = DependencyProperty.RegisterAttached(
        "Fade", typeof(bool), typeof(Feedback), new PropertyMetadata(false, FadeChanged));
    public static bool GetFade(DependencyObject element) => (bool)element.GetValue(FadeProperty);
    public static void SetFade(DependencyObject element, bool value) => element.SetValue(FadeProperty, value);
    public static readonly DependencyProperty OwnHoverProperty = DependencyProperty.RegisterAttached("OwnHover", typeof(bool), typeof(Feedback));
    public static bool GetOwnHover(DependencyObject element) => (bool)element.GetValue(OwnHoverProperty);
    public static void SetOwnHover(DependencyObject element, bool value) => element.SetValue(OwnHoverProperty, value);

    private static readonly MouseButtonEventHandler ButtonHandler = (sender, e) => { Source(sender, e); Update(sender); };
    private static readonly DependencyProperty TouchedProperty = DependencyProperty.RegisterAttached("Touched", typeof(bool), typeof(Feedback));
    private static readonly MouseEventHandler PointerHandler = (sender, e) =>
    {
        if (e.RoutedEvent == UIElement.MouseEnterEvent && sender is DependencyObject button) button.SetValue(TouchedProperty, e.StylusDevice is not null);
        Update(sender);
    };
    private static readonly MouseEventHandler MoveHandler = (sender, e) =>
    {
        bool changed = Source(sender, e);
        if (changed || sender is UIElement { IsMouseCaptured: true }) Update(sender);
    };
    private static bool Source(object sender, MouseEventArgs e)
    {
        if (sender is not DependencyObject button) return false;
        bool touch = e.StylusDevice is not null;
        if ((bool)button.GetValue(TouchedProperty) == touch) return false;
        button.SetValue(TouchedProperty, touch);
        return true;
    }
    private static readonly DependencyPropertyChangedEventHandler EnabledHandler = (sender, _) => Update(sender);
    private static readonly KeyEventHandler KeyHandler = (sender, _) => Update(sender);
    private static readonly KeyboardFocusChangedEventHandler FocusHandler = (sender, _) => Update(sender);

    private static void FadeChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not ButtonBase button) return;
        button.MouseEnter -= PointerHandler; button.MouseLeave -= PointerHandler; button.MouseMove -= MoveHandler;
        button.LostMouseCapture -= PointerHandler; button.IsEnabledChanged -= EnabledHandler;
        button.RemoveHandler(UIElement.MouseLeftButtonDownEvent, ButtonHandler); button.RemoveHandler(UIElement.MouseLeftButtonUpEvent, ButtonHandler);
        button.RemoveHandler(UIElement.KeyDownEvent, KeyHandler); button.RemoveHandler(UIElement.KeyUpEvent, KeyHandler); button.LostKeyboardFocus -= FocusHandler;
        if (!(bool)e.NewValue) return;
        button.MouseEnter += PointerHandler; button.MouseLeave += PointerHandler; button.MouseMove += MoveHandler;
        button.LostMouseCapture += PointerHandler; button.IsEnabledChanged += EnabledHandler;
        button.AddHandler(UIElement.MouseLeftButtonDownEvent, ButtonHandler, true); button.AddHandler(UIElement.MouseLeftButtonUpEvent, ButtonHandler, true);
        button.AddHandler(UIElement.KeyDownEvent, KeyHandler, true); button.AddHandler(UIElement.KeyUpEvent, KeyHandler, true); button.LostKeyboardFocus += FocusHandler;
    }

    private static void Update(object sender)
    {
        if (sender is not ButtonBase { Template: { } template } button) return;
        bool enabled = button.IsEnabled, animate = Soft.At(button) && button.IsVisible;
        bool over = enabled && PressFeedback.Hovers(button.IsMouseOver, (bool)button.GetValue(TouchedProperty)), pressed = enabled && button.IsPressed;
        Show(template.FindName("HoverLayer", button) as UIElement, over ? 1 : 0, animate, over ? Soft.Hover : Soft.HoverOut);
        Show(template.FindName("PressLayer", button) as UIElement, pressed ? 1 : 0, animate, pressed ? Soft.PressFill : Soft.HoverOut);
        Show(template.FindName("Glyph", button) as UIElement, pressed ? GlyphPressed : over ? 1 : GlyphRest, animate, pressed ? Soft.PressFill : over ? Soft.Hover : Soft.HoverOut);
    }
    private const double GlyphRest = .78, GlyphPressed = .6;

    private static void Show(UIElement? layer, double target, bool animate, int milliseconds)
    {
        if (layer is null || Math.Abs(layer.Opacity - target) < .01 && !layer.HasAnimatedProperties) return;
        Soft.Glide(layer, UIElement.OpacityProperty, target, animate, milliseconds);
    }
}
