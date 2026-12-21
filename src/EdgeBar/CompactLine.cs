using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EdgeBar.Core;

namespace EdgeBar;

internal static class CompactLine
{
    private static double Scale(double dpi) => double.IsFinite(dpi) && dpi > 0 ? dpi : 1;
    public static double Snap(double value, double dpi) => double.IsFinite(value) ? Math.Round(value * Scale(dpi), MidpointRounding.AwayFromZero) / Scale(dpi) : 0;

    public static double Middle(double height, double dpi) => Snap(Math.Max(0, double.IsFinite(height) ? height : 0) / 2, dpi);

    public static double Top(double row, double height, double dpi) => Middle(row, dpi) - Middle(height, dpi);

    public static double Baseline(double height, double size, double dpi) => Above(Middle(height, dpi), size, dpi);

    public static double Above(double middle, double size, double dpi) => Snap(middle + Rise * size, dpi);

    public static double DigitHeight => 2 * Rise;

    private static double Rise
    {
        get
        {
            if (_riseFont == Fonts.Version) return _rise;
            const double size = 100;
            var text = new FormattedText("0123456789", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Fonts.Face(UiFontRole.Panel), size, Brushes.Black, 1);
            var ink = text.BuildGeometry(new Point()).Bounds;
            _rise = ink.IsEmpty || ink.Height <= 0 ? .35 : Math.Clamp((text.Baseline - (ink.Top + ink.Bottom) / 2) / size, .2, .5);
            _riseFont = Fonts.Version;
            return _rise;
        }
    }
    private static double _rise;
    private static int _riseFont = -1;

    public static void Place(TextBlock text, double baseline)
    {
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double own = OwnBaseline(text);
        text.VerticalAlignment = VerticalAlignment.Top; text.UseLayoutRounding = false;
        var margin = text.Margin;
        text.Margin = new Thickness(margin.Left, baseline - own, margin.Right, 0);
    }

    private static double OwnBaseline(TextBlock text) => double.IsFinite(text.BaselineOffset) ? text.BaselineOffset : text.FontFamily.Baseline * text.FontSize;

    public static void Centre(TextBlock text, double middle, double dpi) => Place(text, Snap(middle + DrawnRise(text, dpi), dpi));

    public static double DrawnRise(TextBlock text, double dpi)
    {
        dpi = Scale(dpi);
        var runs = text.Inlines.OfType<Run>().Where(run => !string.IsNullOrWhiteSpace(run.Text))
            .Select(run => (run.FontFamily, run.FontSize, run.FontWeight, Wide: Wide(run.Text))).ToList();
        if (runs.Count == 0) runs.Add((text.FontFamily, text.FontSize, text.FontWeight, Wide(text.Text ?? "")));
        string key = string.Join("|", runs.Select(run => $"{run.FontFamily.Source}/{run.FontSize:R}/{run.FontWeight}/{run.Wide}"))
            + $"|{text.FontFamily.Source}/{text.FontSize:R}/{text.FontWeight}|{dpi:R}|{Fonts.Version}";
        lock (Drawn)
            if (Drawn.TryGetValue(key, out double known)) return known;
        var sample = new TextBlock { FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight, Foreground = Brushes.Black, TextWrapping = TextWrapping.NoWrap };
        foreach (var run in runs)
            sample.Inlines.Add(new Run(run.Wide ? "国中永" : "0123456789") { FontFamily = run.FontFamily, FontSize = run.FontSize, FontWeight = run.FontWeight });
        double tallest = runs.Max(run => run.FontSize), baseline = Math.Round(2 * tallest * dpi) / dpi, height = 3 * tallest;
        sample.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        sample.VerticalAlignment = VerticalAlignment.Top; sample.UseLayoutRounding = false;
        sample.Margin = new Thickness(0, baseline - OwnBaseline(sample), 0, 0);
        var host = new Canvas { Width = Math.Ceiling(sample.DesiredSize.Width) + 2, Height = height };
        host.Children.Add(sample);
        host.Measure(new Size(host.Width, height)); host.Arrange(new Rect(0, 0, host.Width, height));
        int w = Math.Max(1, (int)Math.Ceiling(host.Width * dpi)), h = Math.Max(1, (int)Math.Ceiling(height * dpi));
        var picture = new RenderTargetBitmap(w, h, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
        picture.Render(host);
        var pixels = new byte[w * h * 4];
        picture.CopyPixels(pixels, w * 4, 0);
        var (first, last, firstAlpha, lastAlpha) = CompactText.AlphaSpan(pixels, w, h, 0);
        double rise = first < 0 ? Rise * text.FontSize : baseline - (first + 1 - firstAlpha + last + lastAlpha) / 2 / dpi;
        lock (Drawn)
        {
            if (Drawn.Count > 64) Drawn.Clear();
            Drawn[key] = rise;
        }
        return rise;
    }
    private static readonly Dictionary<string, double> Drawn = [];

    private static bool Wide(string text) => CompactText.Wide(text);
}

internal sealed class CompactMark : System.Windows.Controls.Decorator
{
    public CompactMark(UIElement child) { Child = child; UseLayoutRounding = false; }

    protected override Size MeasureOverride(Size available)
    {
        if (Child is null) return default;
        Child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return new(Child.DesiredSize.Width, double.IsFinite(Height) ? Height : Child.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (Child is null) return size;
        var own = Child.DesiredSize;
        double middle = CompactLine.Middle(size.Height, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        Child.Arrange(new Rect(0, middle - own.Height / 2, own.Width, own.Height));
        return size;
    }
}
