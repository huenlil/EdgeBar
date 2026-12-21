using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EdgeBar;

internal sealed class StepLine : Panel
{
    private readonly FrameworkElement _mark;
    private readonly TextBlock? _number;
    private readonly TextBlock _text;
    private readonly double _gap;
    private readonly double _size;
    private double _top;

    public StepLine(FrameworkElement mark, TextBlock text, double gap, TextBlock? number = null)
    {
        _mark = mark; _number = number; _text = text; _gap = gap; _size = mark.Height;
        if (mark is Border border && number is not null)
        {
            border.Child = number;
            number.VerticalAlignment = VerticalAlignment.Top; number.HorizontalAlignment = HorizontalAlignment.Center;
        }
        mark.VerticalAlignment = VerticalAlignment.Top; mark.UseLayoutRounding = false;
        Children.Add(mark); Children.Add(text);
    }

    protected override Size MeasureOverride(Size available)
    {
        Place();
        _mark.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double left = MarkWidth();
        _text.Measure(new Size(Math.Max(0, available.Width - left), double.PositiveInfinity));
        return new Size(left + _text.DesiredSize.Width, Math.Max(_top + _mark.DesiredSize.Height, _text.DesiredSize.Height));
    }

    private void Place()
    {
        double pixels = UI.PixelsPerDip(this);
        if (_text.Text.Length == 0 || double.IsNaN(_size)) { _top = 0; return; }
        var (first, last) = Ink(_text, pixels);
        double padding = _text.Padding.Top;
        if (_number is not null)
        {
            _top = Math.Max(0, padding + (first + last) / 2.0 / pixels - _size / 2);
            return;
        }
        int ink = last - first, size = (int)Math.Round(_size * pixels);
        if ((ink - size) % 2 != 0) size += _size * pixels >= size ? 1 : -1;
        size = Math.Max(1, size);
        if (Math.Abs(_mark.Width - size / pixels) > 1e-6) { _mark.Width = size / pixels; _mark.Height = size / pixels; }
        _top = Math.Max(0, padding + (first + (ink - size) / 2) / pixels);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double left = MarkWidth();
        _text.Arrange(new Rect(left, 0, Math.Max(0, final.Width - left), _text.DesiredSize.Height));
        if (_number is not null)
        {
            double pixels = UI.PixelsPerDip(this);
            var (top, bottom) = Ink(_number, pixels);
            var margin = new Thickness(0, Math.Max(0, _mark.DesiredSize.Height / 2 - (top + bottom) / 2.0 / pixels), 0, 0);
            if (_number.Margin != margin) _number.Margin = margin;
        }
        _mark.Arrange(new Rect(0, _top, _mark.DesiredSize.Width, _mark.DesiredSize.Height));
        return final;
    }

    internal (double Top, double Height) MarkSpan => (_top, _mark.DesiredSize.Height);

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => InvalidateMeasure();

    private double MarkWidth() => _mark.Visibility == Visibility.Collapsed ? 0 : _mark.DesiredSize.Width + _gap;

    private static readonly Dictionary<(string Text, string Font, double Size, int Weight, FontStyle Style, TextFormattingMode Mode, double Line, double Pixels, Color Color), (int First, int Last)> Spans = [];

    internal static double Middle(TextBlock text, double pixels)
    {
        var (first, last) = Ink(text, pixels);
        return text.Padding.Top + (first + last) / (2 * pixels);
    }

    private static (int First, int Last) Ink(TextBlock text, double pixels)
    {
        var mode = TextOptions.GetTextFormattingMode(text);
        double line = text.LineStackingStrategy == LineStackingStrategy.BlockLineHeight && double.IsFinite(text.LineHeight) ? text.LineHeight : double.NaN;
        var color = (text.Foreground as SolidColorBrush)?.Color ?? Colors.Black;
        var key = (text.Text, text.FontFamily.Source, text.FontSize, text.FontWeight.ToOpenTypeWeight(), text.FontStyle, mode, line, pixels, color);
        if (Spans.TryGetValue(key, out var span)) return span;
        static double Light(byte r, byte g, byte b) => (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255;
        double ink = Light(color.R, color.G, color.B), back = ink < 0.5 ? 1 : 0;
        var probe = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight, FontStyle = text.FontStyle,
            Foreground = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B)) };
        if (double.IsFinite(line)) { probe.LineHeight = line; probe.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; }
        probe.UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(probe, mode);
        VisualTreeHelper.SetRootDpi(probe, new DpiScale(pixels, pixels));
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        probe.Arrange(new Rect(probe.DesiredSize));
        int width = Math.Max(1, (int)Math.Round(probe.ActualWidth * pixels)), height = Math.Max(1, (int)Math.Round(probe.ActualHeight * pixels));
        var bitmap = new RenderTargetBitmap(width, height, 96 * pixels, 96 * pixels, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(back > 0 ? Brushes.White : Brushes.Black, null, new Rect(0, 0, width / pixels, height / pixels));
            if (VisualTreeHelper.GetDrawing(probe) is { } drawing)
                GlyphPaint.Copy(dc, drawing, new PixelGrid(pixels, pixels, 0, 0), new Point(), back > 0 ? Colors.White : Colors.Black, false);
        }
        bitmap.Render(visual);
        var bytes = new byte[width * height * 4];
        bitmap.CopyPixels(bytes, width * 4, 0);
        double reach = Math.Abs(back - ink) / 2;
        int first = -1, last = -1;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                if (Math.Abs(Light(bytes[i + 2], bytes[i + 1], bytes[i]) - back) >= reach) { if (first < 0) first = y; last = y; break; }
            }
        span = first < 0 ? (height / 2, height / 2) : (first, last + 1);
        if (Spans.Count >= 256) Spans.Clear();
        Spans[key] = span;
        return span;
    }
}
