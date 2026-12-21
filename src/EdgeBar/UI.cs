using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using EdgeBar.Core;

namespace EdgeBar;

internal static class UI
{
    public static readonly DependencyProperty ScaleProperty = DependencyProperty.RegisterAttached("Scale", typeof(double), typeof(UI),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
    public static double GetScale(DependencyObject element) => (double)element.GetValue(ScaleProperty);
    public static void SetScale(DependencyObject element, double scale) => element.SetValue(ScaleProperty, scale);
    public static double PixelsPerDip(Visual visual) => VisualTreeHelper.GetDpi(visual).PixelsPerDip * GetScale(visual);
    public static void Scale(FrameworkElement element, double scale)
    {
        element.LayoutTransform = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
        SetScale(element, scale);
    }
    public static FontFamily TextFont => Fonts.Text;
    public static FontFamily PanelFont => Fonts.Panel;
    public static FontFamily DisplayFont => Fonts.Display;
    public static string Accent => PanelTheme.Hex("accent");
    public static string Reminder => PanelTheme.Hex("reminder");
    public static string Primary => PanelTheme.Hex("textPrimary");
    public static string Secondary => PanelTheme.Hex("textSecondary");
    public static string Tertiary => PanelTheme.Hex("textTertiary");
    public static string Hairline => PanelTheme.Hex("hairline");
    public static string Track => PanelTheme.Hex("track");
    public static string Fill => PanelTheme.Hex("fill");
    public static string FillSelected => PanelTheme.Hex("fillSelected");
    public static string Outline => PanelTheme.Hex("outline");
    private const int BrushCacheLimit = 512;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Brush> Brushes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Color, SolidColorBrush> ColorBrushes = new();
    public static Brush Brush(string color)
    {
        if (Brushes.TryGetValue(color, out var known)) return known;
        if (Brushes.Count >= BrushCacheLimit) Brushes.Clear();
        return Brushes.GetOrAdd(color, static text =>
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(text)); brush.Freeze(); return brush;
        });
    }
    internal static SolidColorBrush Brush(Color color)
    {
        if (ColorBrushes.TryGetValue(color, out var known)) return known;
        if (ColorBrushes.Count >= BrushCacheLimit) ColorBrushes.Clear();
        return ColorBrushes.GetOrAdd(color, static c =>
        {
            var brush = new SolidColorBrush(c); brush.Freeze(); return brush;
        });
    }
    internal static void ClearStaticCaches() { Brushes.Clear(); ColorBrushes.Clear(); }
    public static string ColorFor(ProviderId id) => PanelTheme.DefaultAppColor(id);
    public static TextBlock Text(string text, double size = 13, string color = "#E6E8EF", FontWeight? weight = null)
        => new BrowserLabel() { Text = text, FontFamily = TextFont, FontSize = size, Foreground = Brush(color), FontWeight = weight ?? FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
    public static TextBlock Line(string text, double size = 13, string color = "#E6E6E9", FontWeight? weight = null)
        => new BrowserLabel() { Text = text, FontFamily = TextFont, FontSize = size, Foreground = Brush(color), FontWeight = weight ?? FontWeights.Normal, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
    public static TextBlock Centered(string text, double size, string color, FontWeight? weight = null, FontFamily? font = null)
    {
        var block = Line(text, size, color, weight);
        block.FontFamily = font ?? PanelFont;
        block.VerticalAlignment = VerticalAlignment.Center;
        Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        return block;
    }
    public static double LineBox(double size) => PanelFont.LineSpacing * size;
    public static double Baseline(double size) => PanelFont.Baseline * size;
    public static double CapHeight(double size) => Fonts.Face(UiFontRole.Panel).CapsHeight * size;
    public static Path CenteredSymbol(string text, double size, string color, FontWeight? weight = null)
    {
        var brush = Brush(color);
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(PanelFont, FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal), size, brush, 1);
        var geometry = formatted.BuildGeometry(new Point());
        var bounds = geometry.Bounds;
        geometry.Transform = new TranslateTransform(0, -bounds.Top);
        return new Path { Data = geometry, Fill = brush, Width = formatted.WidthIncludingTrailingWhitespace,
            Height = bounds.Height, Stretch = Stretch.None, VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = false };
    }
    private const double ToolTipGap = 4;
    private static readonly CustomPopupPlacementCallback Leftward = (popup, target, _) =>
        [new CustomPopupPlacement(new Point(target.Width - popup.Width, target.Height + ToolTipGap), PopupPrimaryAxis.Horizontal)];
    public static ToolTip LeftwardToolTip(object content) => new() { Content = content, Placement = PlacementMode.Custom, CustomPopupPlacementCallback = Leftward };
    public static TextBlock Fixed(string text, double size, double lineHeight, string color, FontWeight? weight = null, FontFamily? font = null)
    {
        var block = Centered(text, size, color, weight, font);
        block.LineHeight = lineHeight; block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        block.Height = lineHeight;
        return block;
    }
    public static TextBlock InkCentered(string text, double size, double height, string color, FontWeight? weight = null)
    {
        var block = Line(text, size, color, weight);
        block.FontFamily = PanelFont;
        block.VerticalAlignment = VerticalAlignment.Top;
        var ink = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(PanelFont, FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal), size, System.Windows.Media.Brushes.Black, 1).BuildGeometry(new Point()).Bounds;
        block.Margin = new Thickness(0, ink.IsEmpty ? 0 : (height - ink.Height) / 2 - ink.Top, 0, 0);
        return block;
    }
    public static bool IsCut(TextBlock block)
    {
        double shown = block.ActualWidth;
        block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        bool cut = block.DesiredSize.Width > shown + .5;
        block.InvalidateMeasure();
        return cut;
    }
    public static Grid Ring(double percent, string color, double size, double thickness, string? track = null, PanelLook? look = null)
    {
        var ring = new Grid { Width = size, Height = size };
        var center = new Point(size / 2, size / 2);
        double radius = Math.Max(0, size / 2 - thickness / 2);
        var full = StreamedGeometry.Circle(center, radius);
        ring.Children.Add(new Path { Data = full, Stroke = Brush(track ?? (look ?? PanelTheme.Main).Hex("ringTrack")), StrokeThickness = thickness });
        double fraction = Math.Clamp(percent / 100, 0, 1);
        if (fraction >= .999) ring.Children.Add(new Path { Data = full, Stroke = Brush(color), StrokeThickness = thickness });
        else if (fraction > 0)
            ring.Children.Add(new Path { Data = ShareArc(fraction, center, radius), Stroke = Brush(color), StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        return ring;
    }
    public static Grid NestedRings(IReadOnlyList<double?> shares, string color, double size, double thickness, double gap, PanelLook? look = null)
    {
        var ring = new Grid { Width = size, Height = size };
        var center = new Point(size / 2, size / 2);
        Brush track = Brush((look ?? PanelTheme.Main).Hex("ringTrack")), fill = Brush(color);
        double radius = size / 2 - thickness / 2;
        foreach (var share in shares)
        {
            if (radius <= 0) break;
            if (share is { } left && double.IsNaN(left)) { radius -= thickness + gap; continue; }
            ring.Children.Add(new Path { Data = StreamedGeometry.Circle(center, radius), Stroke = track, StrokeThickness = thickness });
            double fraction = Math.Clamp((share ?? 0) / 100, 0, 1);
            if (fraction > 0) ring.Children.Add(new Path { Data = ShareArc(fraction, center, radius), Stroke = fill, StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            radius -= thickness + gap;
        }
        return ring;
    }
    private static readonly Dictionary<(double Cx, double Cy, double Radius, int Step), Geometry> ShareArcs = [];
    internal static Geometry ShareArc(double fraction, Point center, double radius)
    {
        if (radius <= 0) return Geometry.Empty;
        if (fraction >= .999) return StreamedGeometry.Circle(center, radius);
        int step = Math.Clamp((int)Math.Round(fraction * 1000), 1, 999);
        var key = (center.X, center.Y, radius, step);
        if (ShareArcs.TryGetValue(key, out var cached)) return cached;
        double f = step / 1000.0;
        double angle = f * Math.PI * 2;
        var stream = new StreamGeometry();
        using (var ctx = stream.Open())
        {
            ctx.BeginFigure(new Point(center.X, center.Y - radius), isFilled: false, isClosed: false);
            ctx.ArcTo(new Point(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle)),
                new Size(radius, radius), 0, f > .5, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
        }
        stream.Freeze();
        if (ShareArcs.Count > 512) ShareArcs.Clear();
        return ShareArcs[key] = stream;
    }
    public static string Number(long number) => number switch
    { >= 1_000_000_000 => (number / 1_000_000_000d).ToString("0.##", CultureInfo.InvariantCulture) + "B", >= 1_000_000 => (number / 1_000_000d).ToString("0.##", CultureInfo.InvariantCulture) + "M", >= 1000 => (number / 1000d).ToString("0.#", CultureInfo.InvariantCulture) + "K", _ => number.ToString("N0") };
    public static string Cost(IEnumerable<TokenEntry> entries, Pricing pricing) => Cost(pricing.Summarize(entries));
    public static string Cost(CostSummary cost) => Amount(cost) + (cost.Unpriced > 0 ? " +" : "");
    public static string Amount(CostSummary cost) => "$" + cost.Amount.ToString("N2", CultureInfo.InvariantCulture);
    public static string? CostNote(IEnumerable<TokenEntry> entries, Pricing pricing) => CostNote(pricing.Summarize(entries), pricing);
    public static string? CostNote(CostSummary cost, Pricing pricing)
    {
        if (!cost.HasValue && cost.Unpriced == 0) return Loc.S("ui.no_usage_records");
        if (!cost.HasValue && cost.Unpriced > 0) return pricing.LastError ?? Loc.S("ui.prices_could_not_be_matched_for");
        var lines = new List<string>();
        if (cost.IsEstimate && pricing.UpdatedAt is { } time)
            lines.Add(Loc.S("ui.prices_updated", time.LocalDateTime) +
                (pricing.IsStale || pricing.LastError is not null ? Loc.S("ui.cached") : ""));
        if (cost.Fitted > 0) lines.Add(Loc.T($"{cost.Fitted} 条记录的费用按每周已用金额分摊", Loc.Count(cost.Fitted, "record shares", "records share") + " the weekly amount used"));
        if (cost.Unpriced > 0) lines.Add(Loc.T($"{cost.Unpriced} 条记录未计价", Loc.Count(cost.Unpriced, "record has", "records have") + " no price"));
        return lines.Count == 0 ? null : string.Join("\n", lines);
    }
    public static string Reset(DateTimeOffset? date)
    {
        if (date is null) return Loc.S("ui.reset_time_unknown");
        var remaining = date.Value - DateTimeOffset.Now;
        if (remaining <= TimeSpan.Zero) return Loc.S("ui.reset_time_reached_waiting_for_an");
        if (remaining.TotalDays >= 1) return Loc.S("ui.resets_in_d_h", (int)remaining.TotalDays, remaining.Hours);
        if (remaining.TotalHours >= 1) return Loc.S("ui.resets_in_h_min", remaining.Hours, remaining.Minutes);
        int minutes = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
        return Loc.S("ui.resets_in_min", minutes);
    }
    public static string ShortReset(DateTimeOffset? date)
    {
        if (date is null) return "";
        var remaining = date.Value - DateTimeOffset.Now;
        if (remaining <= TimeSpan.Zero) return Loc.S("quotaring.reset_due");
        if (remaining.TotalDays >= 1) return Loc.S("ui.in_d_h", (int)remaining.TotalDays, remaining.Hours);
        if (remaining.TotalHours >= 1) return Loc.S("ui.in_h_m", remaining.Hours, remaining.Minutes);
        int minutes = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
        return Loc.S("ui.in_m", minutes);
    }
    public static string QuotaGroup(Quota quota) => quota.Label.Contains('·') ? quota.Label.Split('·')[0].Trim() : "";
    public static string QuotaLabel(Quota quota)
    {
        var period = (quota.Label.Contains('·') ? quota.Label.Split('·')[^1] : quota.Label).Replace("额度", "", StringComparison.Ordinal).Trim();
        var group = QuotaGroup(quota);
        if (group.Length == 0) return Loc.Label(period);
        return period == "每周" ? Loc.Label(group + " 每周") : group + " " + Loc.Label(period);
    }
    public static string DisplayPlan(string plan) => plan.Trim().ToLowerInvariant() switch
    { "prolite" => "Pro Lite", "pro" or "google ai pro" => "Pro", "google ai ultra" => "Ultra", "plus" => "Plus", "free" => "Free", "max" => "Max", "team" => "Team", "business" => "Business", "ent26" or "enterprise" => "Enterprise", _ => plan.Trim() };
    public static void OpenUrl(string url) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
}

internal sealed class JustifiedText(string text, double size, string color, double width) : RasterTextElement
{
    private static FormattedText Format(string text, double size, Brush brush, double pixelsPerDip) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(UI.PanelFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, brush, pixelsPerDip);
    public static double NaturalWidth(string text, double size) => Format(text, size, Brushes.White, 1).WidthIncludingTrailingWhitespace;

    protected override Size MeasureOverride(Size availableSize) => new(width, Format(text, size, Brushes.White, 1).Height);

    private readonly DrawingGroup _ink = new();
    private PixelGrid _grid;
    private bool _stale, _waiting;
    protected override void OnRender(DrawingContext drawing)
    {
        drawing.DrawDrawing(_ink);
        _stale = true;
        if (!_waiting) { _waiting = true; LayoutUpdated += AfterLayout; }
    }
    private void AfterLayout(object? sender, EventArgs e) { LayoutUpdated -= AfterLayout; _waiting = false; Paint(); }

    private void Paint()
    {
        if (VisualTreeHelper.GetParent(this) == null) return;
        if (PixelGrid.Animating(this))
        {
            WaitForRest();
            if (_ink.Children.Count > 0) return;
        }
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var grid = PixelGrid.Of(this, pixelsPerDip);
        if (!_stale && grid == _grid) return;
        _stale = false; _grid = grid;
        var brush = UI.Brush(color);
        var whole = Format(text, size, brush, pixelsPerDip);
        double extra = text.Length > 1 ? (width - whole.WidthIncludingTrailingWhitespace) / (text.Length - 1) : 0;
        var ground = TextSurface.Behind(this);
        using var drawing = _ink.Open();
        if (extra <= 0) { GlyphPaint.Draw(drawing, whole, new Point(), grid, ground); return; }
        for (int i = 0; i < text.Length; i++)
        {
            double x = (i == 0 ? 0 : Format(text[..i], size, brush, pixelsPerDip).WidthIncludingTrailingWhitespace) + i * extra;
            GlyphPaint.Draw(drawing, Format(text[i].ToString(), size, brush, pixelsPerDip), new Point(x, 0), grid, ground);
        }
    }

    private System.Windows.Threading.DispatcherTimer? _motion;
    private int _waits;
    private void WaitForRest()
    {
        if (_motion == null)
        {
            _motion = new(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
            _motion.Tick += (_, _) =>
            {
                if (PixelGrid.Animating(this) && ++_waits < 25) return;
                _motion.Stop();
                if (_waits < 25) Paint();
            };
        }
        if (!_motion.IsEnabled) { _waits = 0; _motion.Start(); }
    }
}
