using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EdgeBar.Core;
using EdgeBar.Core.Notices;

namespace EdgeBar;

internal static class NoticeLetter
{
    public static FrameworkElement Round(ImageSource picture, double size)
    {
        var brush = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        if (brush.CanFreeze) brush.Freeze();
        return new System.Windows.Shapes.Ellipse { Width = size, Height = size, Fill = brush };
    }

    public static bool ShowsPicture(Notice notice, AppSettings settings) => notice.Picture is not null;

    public static NoticeGlyph? GlyphOf(string? iconRef)
        => iconRef is { Length: > 6 } && iconRef.StartsWith("glyph:", StringComparison.Ordinal) && NoticeGlyphs.Kinds.TryGetValue(iconRef[6..].Split(':')[0], out var glyph) ? glyph : null;

    private const byte PlateTint = 40;
    private static readonly string[] PlateGroundKeys = ["fill", "fillSelected", "hover", "pressed"];
    private static int s_brushGeneration = -1;
    private static readonly Dictionary<(uint Accent, bool Large), (SolidColorBrush Bg, SolidColorBrush Border, SolidColorBrush Ink)> s_plateBrushes = [];

    internal static (SolidColorBrush Bg, SolidColorBrush Border) TintBrushes(Color accent)
    {
        var (bg, border, _) = PlateBrushes(accent, large: false);
        return (bg, border);
    }

    private static (SolidColorBrush Bg, SolidColorBrush Border, SolidColorBrush Ink) PlateBrushes(Color accent, bool large)
    {
        int gen = PanelTheme.Generation;
        if (s_brushGeneration != gen) { s_plateBrushes.Clear(); s_brushGeneration = gen; }
        uint rgb = ((uint)accent.R << 16) | ((uint)accent.G << 8) | accent.B;
        var key = (rgb, large);
        if (s_plateBrushes.TryGetValue(key, out var cached)) return cached;
        if (s_plateBrushes.Count >= 512) s_plateBrushes.Clear();

        var bg = new SolidColorBrush(Color.FromArgb(PlateTint, accent.R, accent.G, accent.B)); bg.Freeze();
        var border = new SolidColorBrush(Color.FromArgb(46, accent.R, accent.G, accent.B)); border.Freeze();

        var palette = PanelTheme.Current;
        var glow = new ThemeColor(NoticeGlow.Bright, accent.R, accent.G, accent.B);
        var tintColor = new ThemeColor(PlateTint, accent.R, accent.G, accent.B);
        var stops = palette.SurfaceStops;
        var plateOver = new List<ThemeColor>(stops.Count * 2 + PlateGroundKeys.Length);
        for (int i = 0; i < stops.Count; i++) plateOver.Add(tintColor.Over(stops[i]));
        for (int i = 0; i < PlateGroundKeys.Length; i++) plateOver.Add(tintColor.Over(palette[PlateGroundKeys[i]].Over(palette.Surface)));
        for (int i = 0; i < stops.Count; i++) plateOver.Add(tintColor.Over(glow.Over(stops[i])));
        var inkColor = new ThemeColor(255, accent.R, accent.G, accent.B).EnsureContrast(plateOver, large ? PanelThemes.GraphicContrast : PanelThemes.TextContrast);
        var ink = new SolidColorBrush(PanelTheme.ToColor(inkColor)); ink.Freeze();

        var entry = (bg, border, ink);
        s_plateBrushes[key] = entry;
        return entry;
    }

    public static FrameworkElement Plate(string? appName, double size, Color accent, bool bell = false, string? iconRef = null, PanelLook? look = null)
    {
        look ??= PanelTheme.Main;
        if (bell) return NoticeMarks.Mark(NoticeMarkKind.Bell, size, NoticeMarks.Bell(look), look);
        if (NoticeMarks.Of(iconRef, look) is var (marked, ring)) return NoticeMarks.Mark(marked, size, ring, look);
        var plate = new Grid { Width = size, Height = size };
        double fontSize = Math.Round(size * .45);
        var (bg, border, ink) = PlateBrushes(accent, fontSize >= 24);
        plate.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(Math.Round(size * .28)),
            Background = bg,
            BorderBrush = border,
            BorderThickness = new Thickness(size >= 40 ? 1 : 0)
        });
        if (GlyphOf(iconRef) is { } kind)
        {
            var glyph = NoticeBadges.Glyph(kind, Math.Round(size * .6), accent);
            glyph.HorizontalAlignment = HorizontalAlignment.Center; glyph.VerticalAlignment = VerticalAlignment.Center;
            plate.Children.Add(glyph);
            return plate;
        }
        var name = appName?.Trim() ?? "";
        string letter = name.Length == 0 ? "?" : char.IsSurrogate(name[0]) && name.Length > 1 ? name[..2] : name[..1].ToUpper(Loc.Culture);
        plate.Children.Add(new System.Windows.Shapes.Path { Data = Outline(letter, fontSize, size), Fill = ink, Width = size, Height = size, Stretch = Stretch.None });
        return plate;
    }

    private static readonly Dictionary<(string Letter, double FontSize, double Size, FontFamily Font, string Culture), Geometry> Outlines = [];
    private static Geometry Outline(string letter, double fontSize, double size)
    {
        var key = (letter, fontSize, size, UI.DisplayFont, Loc.Culture.Name);
        if (Outlines.TryGetValue(key, out var kept)) return kept;
        var text = new FormattedText(letter, Loc.Culture, FlowDirection.LeftToRight, new Typeface(UI.DisplayFont, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            fontSize, Brushes.Transparent, 1.0);
        var outline = text.BuildGeometry(new Point(0, 0));
        var bounds = outline.Bounds;
        if (!bounds.IsEmpty) outline.Transform = new TranslateTransform(size / 2 - (bounds.X + bounds.Width / 2), size / 2 - (bounds.Y + bounds.Height / 2));
        outline = StreamedGeometry.From(outline);
        if (Outlines.Count >= 1024) Outlines.Clear();
        Outlines[key] = outline;
        return outline;
    }
}
