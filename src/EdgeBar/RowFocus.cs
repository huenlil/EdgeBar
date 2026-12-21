using System.Windows;
using System.Windows.Input;

namespace EdgeBar;

internal static class RowFocus
{
    public static bool Orphaned(UIElement row, IInputElement? focused) =>
        focused is UIElement element && !element.IsVisible && row.IsAncestorOf(element);

    public static void Keep(UIElement row, UIElement handle)
    {
        if (Orphaned(row, Keyboard.FocusedElement)) handle.Focus();
    }
}
