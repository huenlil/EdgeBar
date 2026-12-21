using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EdgeBar;

internal sealed class CapDot : FrameworkElement
{
    private static readonly Dictionary<(string Font, double Size, int Weight, double Pixels), double> Centers = [];
    private readonly TextBlock _text;
    private readonly Brush _fill;
    private readonly double _diameter, _indent;
    private double? _textTop;

    public CapDot(TextBlock text, Brush fill, double diameter, double indent)
    {
        _text = text; _fill = fill; _diameter = diameter; _indent = indent;
        AddVisualChild(text);
        AddLogicalChild(text);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _text;
    protected override IEnumerator LogicalChildren => new object[] { _text }.GetEnumerator();

    protected override Size MeasureOverride(Size available)
    {
        _text.Measure(new Size(Math.Max(0, available.Width - _indent), available.Height));
        return new Size(_text.DesiredSize.Width + _indent, Math.Max(_text.DesiredSize.Height, _diameter));
    }

    protected override Size ArrangeOverride(Size size)
    {
        _text.Arrange(new Rect(_indent, 0, Math.Max(0, size.Width - _indent), size.Height));
        var top = VisualTreeHelper.GetOffset(_text).Y;
        if (_textTop != top) { _textTop = top; InvalidateVisual(); }
        return size;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var center = VisualTreeHelper.GetOffset(_text).Y + CapCenter(_text, UI.PixelsPerDip(this));
        drawing.DrawEllipse(_fill, null, new Point(_diameter / 2, center), _diameter / 2, _diameter / 2);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => InvalidateVisual();

    private static double CapCenter(TextBlock text, double pixels)
    {
        var key = (text.FontFamily.Source, text.FontSize, text.FontWeight.ToOpenTypeWeight(), pixels);
        if (Centers.TryGetValue(key, out var center)) return center;
        var probe = new BrowserLabel { Text = "H", FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight, Foreground = Brushes.White, UseLayoutRounding = true };
        VisualTreeHelper.SetRootDpi(probe, new DpiScale(pixels, pixels));
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        probe.Arrange(new Rect(probe.DesiredSize));
        int width = Math.Max(1, (int)Math.Ceiling(probe.ActualWidth * pixels)), height = Math.Max(1, (int)Math.Ceiling(probe.ActualHeight * pixels));
        var bitmap = new RenderTargetBitmap(width, height, 96 * pixels, 96 * pixels, PixelFormats.Pbgra32);
        bitmap.Render(probe);
        var bytes = new byte[width * height * 4];
        bitmap.CopyPixels(bytes, width * 4, 0);
        double top = -1, bottom = -1;
        for (int y = 0; y < height; y++)
        {
            int cover = 0;
            for (int x = 0; x < width; x++) cover = Math.Max(cover, bytes[(y * width + x) * 4 + 3]);
            if (cover == 0) continue;
            if (top < 0) top = y + 1 - cover / 255.0;
            bottom = y + cover / 255.0;
        }
        center = top < 0 ? UI.Baseline(text.FontSize) - UI.CapHeight(text.FontSize) / 2 : (top + bottom) / 2 / pixels;
        Centers[key] = center;
        return center;
    }
}
