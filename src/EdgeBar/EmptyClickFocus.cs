using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace EdgeBar;

internal static class EmptyClickFocus
{
    public static void Attach(Window window, Func<UIElement> holder)
    {
        window.AddHandler(UIElement.MouseDownEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (Keyboard.FocusedElement is not Visual focused || ReferenceEquals(focused, holder()) || !window.IsAncestorOf(focused)) return;
            for (var node = e.OriginalSource as DependencyObject; node is not null && !ReferenceEquals(node, window);
                 node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
                if (node is Control { Focusable: true, IsEnabled: true } || FieldBox.Owns(node)) return;
            Keyboard.Focus(holder());
        }), true);
    }
}
