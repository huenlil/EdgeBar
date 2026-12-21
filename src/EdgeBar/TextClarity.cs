using System.Windows;
using System.Windows.Media;

namespace EdgeBar;

internal static class TextClarity
{
    public static readonly DependencyProperty ClearTypeProperty = DependencyProperty.RegisterAttached("ClearType", typeof(bool), typeof(TextClarity),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits, ClearTypeChanged));

    public static bool GetClearType(DependencyObject element) => (bool)element.GetValue(ClearTypeProperty);
    public static void SetClearType(DependencyObject element, bool value) => element.SetValue(ClearTypeProperty, value);

    private static void ClearTypeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element) return;
        if ((bool)e.NewValue) RenderOptions.SetClearTypeHint(element, ClearTypeHint.Enabled);
        else element.ClearValue(RenderOptions.ClearTypeHintProperty);
    }

    public static void Follow(FrameworkElement content, DependencyObject? from)
    {
        var mode = from is null ? TextRenderingMode.Auto : TextOptions.GetTextRenderingMode(from);
        if (mode is TextRenderingMode.Aliased or TextRenderingMode.Grayscale) TextOptions.SetTextRenderingMode(content, mode);
        else content.ClearValue(TextOptions.TextRenderingModeProperty);
        if (from is not null && GetClearType(from)) SetClearType(content, true);
        else content.ClearValue(ClearTypeProperty);
    }
}
