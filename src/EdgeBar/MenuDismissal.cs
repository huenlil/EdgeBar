using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace EdgeBar;

internal static class MenuDismissal
{
    private static readonly List<ContextMenu> Open = [];
    private static MouseButton? _swallow;
    private static int _pressedAt;

    static MenuDismissal()
    {
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent,
            new RoutedEventHandler((sender, _) => { if (!Open.Contains((ContextMenu)sender)) Open.Add((ContextMenu)sender); }));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.ClosedEvent,
            new RoutedEventHandler((sender, _) => Open.Remove((ContextMenu)sender)));
        EventManager.RegisterClassHandler(typeof(ContextMenu), Mouse.PreviewMouseDownOutsideCapturedElementEvent,
            new MouseButtonEventHandler((_, e) => Dismissing(e)), true);
    }

    public static void Attach(Window window)
    {
        window.PreviewMouseDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && PresentationSource.FromDependencyObject(source) != PresentationSource.FromVisual(window)) return;
            if (_swallow == e.ChangedButton && _pressedAt == e.Timestamp) { e.Handled = true; return; }
            Open.RemoveAll(menu => !menu.IsOpen);
            if (Open.Count == 0) { _swallow = null; return; }
            foreach (var menu in Open.ToList()) menu.IsOpen = false;
            if (Dismissing(e)) e.Handled = true;
        };
        window.PreviewMouseUp += (_, e) =>
        {
            if (_swallow != e.ChangedButton) return;
            _swallow = null;
            e.Handled = true;
        };
    }

    private static bool Dismissing(MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Right) return false;
        _swallow = e.ChangedButton; _pressedAt = e.Timestamp;
        return true;
    }
}
