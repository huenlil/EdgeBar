using System.Windows;

namespace EdgeBar;

internal static class LayoutRetry
{
    public static bool Laid(FrameworkElement element) =>
        element.IsVisible && element.IsMeasureValid && element.ActualWidth > 0 && PresentationSource.FromVisual(element) is not null;
    public static void WhenReady(UIElement host, Func<bool> ready, Action run)
    {
        EventHandler? retry = null;
        retry = (_, _) =>
        {
            if (!ready()) return;
            host.LayoutUpdated -= retry;
            run();
        };
        host.LayoutUpdated += retry;
    }
}
