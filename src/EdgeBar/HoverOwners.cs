using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace EdgeBar;

internal static class HoverOwners
{
    private static readonly string[] Parts = ["Hover", "HoverLayer"];
    private static readonly ConditionalWeakTable<object, StrongBox<bool>> Known = new();

    public static bool DrawsOwn(FrameworkElement control)
    {
        if (Feedback.GetFade(control) || Feedback.GetOwnHover(control) || control is MusicControlButton) return true;
        if (control is Control { Template: { } template } owner && (Parts.Any(part => template.FindName(part, owner) is not null) || Reacts(template))) return true;
        for (var style = control.Style; style is not null; style = style.BasedOn)
            if (Reacts(style)) return true;
        return false;
    }

    private static bool Reacts(Style style) => Known.GetValue(style, s => new(Reacts(((Style)s).Triggers))).Value;
    private static bool Reacts(FrameworkTemplate template) => Known.GetValue(template, t => new(t is ControlTemplate control && Reacts(control.Triggers))).Value;

    private static bool Reacts(TriggerCollection triggers) => triggers.Any(trigger => trigger switch
    {
        Trigger one => one.Property == UIElement.IsMouseOverProperty,
        MultiTrigger many => many.Conditions.Any(condition => condition.Property == UIElement.IsMouseOverProperty),
        DataTrigger data => OnMouseOver(data.Binding),
        MultiDataTrigger data => data.Conditions.Any(condition => OnMouseOver(condition.Binding)),
        EventTrigger entered => entered.RoutedEvent == UIElement.MouseEnterEvent,
        _ => false
    });
    private static bool OnMouseOver(BindingBase? binding) => binding is Binding { Path.Path: nameof(UIElement.IsMouseOver), RelativeSource.Mode: RelativeSourceMode.Self or RelativeSourceMode.TemplatedParent };
}
