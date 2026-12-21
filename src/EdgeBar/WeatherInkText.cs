using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace EdgeBar;

internal sealed class WeatherInkText : FrameworkElement
{
    internal readonly record struct InkMetrics(double Top, double Bottom, double Height, double Left, double Baseline);
    private readonly record struct InkKey(string Content, string Font, double Size, int Weight, int Style, string Culture, double Dpi);

    private const int CacheLimit = 512;
    private static readonly object CacheLock = new();
    private static readonly Dictionary<InkKey, InkMetrics> InkCache = [];
    private static readonly Dictionary<InkKey, double> BaselineCache = [];

    public TextBlock Text { get; }
    private (InkKey Key, double Top, double Bottom, double Baseline)? _ink;
    private (InkKey Key, double Baseline)? _baseline;
    public double? InkTopAt { get; set; }
    public WeatherInkText? BaselineWith { get; set; }
    public string? InkOf { get; set; }

    public WeatherInkText(TextBlock text)
    {
        Text = text;
        text.UseLayoutRounding = false;
        text.TextWrapping = TextWrapping.NoWrap;
        AddVisualChild(text);
        AddLogicalChild(text);
        VerticalAlignment = VerticalAlignment.Stretch;
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => Text;
    protected override System.Collections.IEnumerator LogicalChildren => new object[] { Text }.GetEnumerator();

    protected override Size MeasureOverride(Size available)
    {
        Text.Measure(new Size(available.Width, double.PositiveInfinity));
        return new Size(Text.DesiredSize.Width, Math.Min(available.Height, Text.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        Text.Arrange(new Rect(0, Top(size.Height), size.Width, Text.DesiredSize.Height));
        return size;
    }

    private double Top(double height)
    {
        if (BaselineWith is { } other && !ReferenceEquals(other, this))
            return other.Top(height) + other.BaselineOnly() - BaselineOnly();
        var (top, bottom, _) = Measures();
        if (!double.IsFinite(top)) return (height - Text.DesiredSize.Height) / 2;
        return InkTopAt is { } at ? at - top : (height - top - bottom) / 2;
    }

    public (double Top, double Bottom) Ink() { var (top, bottom, _) = Measures(); return (top, bottom); }

    private static int StyleCode(FontStyle style) => style == FontStyles.Italic ? 1 : style == FontStyles.Oblique ? 2 : 0;

    internal static InkMetrics MeasureGeometry(string text, FontFamily font, double size, FontWeight weight, FontStyle style, CultureInfo culture, double dpi)
    {
        var key = new InkKey(text, font.Source, size, weight.ToOpenTypeWeight(), StyleCode(style), culture.Name, dpi);
        lock (CacheLock)
            if (InkCache.TryGetValue(key, out var cached)) return cached;
        var formatted = new FormattedText(text.Trim().Length == 0 ? "0" : text, culture, FlowDirection.LeftToRight,
            new Typeface(font, style, weight, FontStretches.Normal), size, Brushes.Black, dpi);
        var bounds = formatted.BuildGeometry(new Point()).Bounds;
        var metrics = text.Trim().Length == 0 || bounds.IsEmpty
            ? new InkMetrics(double.NaN, double.NaN, formatted.Height, 0, formatted.Baseline)
            : new InkMetrics(bounds.Top, bounds.Bottom, formatted.Height, bounds.Left, formatted.Baseline);
        lock (CacheLock)
        {
            if (InkCache.Count >= CacheLimit) InkCache.Clear();
            InkCache[key] = metrics;
        }
        return metrics;
    }

    private (string Content, CultureInfo Culture, double Dpi, InkKey Key, bool MixedRuns) ReadKey()
    {
        bool mixed = InkOf is null && Text.Inlines.Count > 1;
        string content = InkOf ?? (mixed ? string.Concat(Text.Inlines.OfType<Run>().Select(run => run.Text)) : Text.Text);
        CultureInfo culture;
        try { culture = Text.Language.GetSpecificCulture(); } catch (InvalidOperationException) { culture = CultureInfo.CurrentUICulture; }
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var key = new InkKey(content, Text.FontFamily.Source, Text.FontSize, Text.FontWeight.ToOpenTypeWeight(), StyleCode(Text.FontStyle), culture.Name, dpi);
        return (content, culture, dpi, key, mixed);
    }

    private double BaselineOnly()
    {
        var (content, culture, dpi, key, mixed) = ReadKey();
        if (_ink is { } known && known.Key == key) return known.Baseline;
        if (_baseline is { } baseKnown && baseKnown.Key == key) return baseKnown.Baseline;
        if (!mixed)
        {
            lock (CacheLock)
            {
                if (InkCache.TryGetValue(key, out var cached)) { _baseline = (key, cached.Baseline); return cached.Baseline; }
                if (BaselineCache.TryGetValue(key, out var b)) { _baseline = (key, b); return b; }
            }
        }
        var formatted = new FormattedText(content.Trim().Length == 0 ? "0" : content, culture, FlowDirection.LeftToRight,
            new Typeface(Text.FontFamily, Text.FontStyle, Text.FontWeight, FontStretches.Normal), Text.FontSize, Brushes.Black, dpi);
        double baseline = formatted.Baseline;
        if (!mixed)
        {
            lock (CacheLock)
            {
                if (BaselineCache.Count >= CacheLimit) BaselineCache.Clear();
                BaselineCache[key] = baseline;
            }
        }
        _baseline = (key, baseline);
        return baseline;
    }

    private (double Top, double Bottom, double Baseline) Measures()
    {
        var (content, culture, dpi, key, mixed) = ReadKey();
        if (_ink is { } known && known.Key == key) return (known.Top, known.Bottom, known.Baseline);
        if (!mixed)
        {
            var m = MeasureGeometry(content, Text.FontFamily, Text.FontSize, Text.FontWeight, Text.FontStyle, culture, dpi);
            _ink = (key, m.Top, m.Bottom, m.Baseline);
            return (m.Top, m.Bottom, m.Baseline);
        }
        var formatted = new FormattedText(content.Trim().Length == 0 ? "0" : content, culture, FlowDirection.LeftToRight,
            new Typeface(Text.FontFamily, Text.FontStyle, Text.FontWeight, FontStretches.Normal), Text.FontSize, Brushes.Black, dpi);
        int at = 0;
        foreach (var run in Text.Inlines.OfType<Run>())
        {
            int length = run.Text.Length;
            if (at + length > content.Length) break;
            if (run.FontWeight != Text.FontWeight && length > 0) formatted.SetFontWeight(run.FontWeight, at, length);
            at += length;
        }
        var bounds = formatted.BuildGeometry(new Point()).Bounds;
        var ink = content.Trim().Length == 0 || bounds.IsEmpty ? (double.NaN, double.NaN) : (bounds.Top, bounds.Bottom);
        _ink = (key, ink.Item1, ink.Item2, formatted.Baseline);
        return (ink.Item1, ink.Item2, formatted.Baseline);
    }

    public static WeatherInkText Of(string text, double size, string color, FontWeight? weight = null)
    {
        var block = new BrowserLabel { Text = text, FontFamily = UI.PanelFont, FontSize = size, Foreground = UI.Brush(color), FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        return new WeatherInkText(block);
    }
}
