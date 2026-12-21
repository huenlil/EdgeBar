using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using EdgeBar.Core;

namespace EdgeBar;

internal static class PanelTheme
{
    public static string Folder => Path.Combine(Core.DataHome.Folder(Core.DataPart.Themes), "themes");
    private static int _generations;
    internal static int NextGeneration() => ++_generations;
    private static readonly List<WeakReference<PanelLook>> Looks = [];
    internal static void Register(PanelLook look) { Looks.RemoveAll(entry => !entry.TryGetTarget(out _)); Looks.Add(new(look)); }
    public static PanelLook Main { get; } = new(null);
    public static IReadOnlyList<PanelThemeInfo> UserThemes { get; private set; } = [];
    internal static bool Loaded { get; private set; }

    private static readonly Dictionary<string, PanelThemeDraft> _drafts = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, (PanelThemeFile File, int Version, PanelPalette Palette)> _draftPalettes = new(StringComparer.Ordinal);

    public static void Reload()
    {
        try { UserThemes = PanelThemes.LoadFolder(Folder); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { UserThemes = []; }
        Loaded = true;
    }

    public static PanelThemeInfo Find(string id) => PanelThemes.Find(id, PanelThemes.NormalizeId(id) == PanelThemes.SystemId && SettingsPalette.IsDark(SettingsTheme.System), UserThemes);

    public static void Outdate()
    {
        foreach (var entry in Looks) if (entry.TryGetTarget(out var look)) look.Outdate();
    }

    public static PanelPalette PaletteOf(PanelThemeInfo theme)
    {
        if (DraftOf(theme.Id) is not { } draft) return PanelThemes.Resolve(theme);
        if (_draftPalettes.TryGetValue(theme.Id, out var kept) && ReferenceEquals(kept.File, theme.File) && kept.Version == draft.Version) return kept.Palette;
        var palette = PanelThemes.Build(theme.Id, PanelThemes.ApplyDraft(theme.File, draft));
        _draftPalettes[theme.Id] = (theme.File, draft.Version, palette);
        return palette;
    }
    public static PanelThemeDraft? DraftOf(string id) => _drafts.TryGetValue(id, out var draft) && !draft.IsEmpty ? draft : null;
    public static void Edit(PanelThemeInfo theme, Action<PanelThemeDraft> edit)
    {
        if (!_drafts.TryGetValue(theme.Id, out var draft)) _drafts[theme.Id] = draft = new PanelThemeDraft(theme.Id);
        edit(draft);
        if (draft.IsEmpty) Discard(theme.Id);
    }
    public static void Discard(string id)
    {
        _drafts.Remove(id); _draftPalettes.Remove(id);
    }

    public static Color ToColor(ThemeColor color) => Color.FromArgb(color.A, color.R, color.G, color.B);

    public static void Text(FrameworkElement popup, DependencyObject? from)
    {
        TextClarity.Follow(popup, from);
        if (from is not null) PanelLook.Of(from).PublishTo(popup.Resources, onlyOwn: true);
    }

    public static bool Use(AppSettings settings, bool reload = false, bool systemChanged = false) => Main.Use(settings, reload, systemChanged);
    public static PanelPalette Current => Main.Current;
    public static PanelThemeInfo ShownTheme => Main.ShownTheme;
    public static bool KeptLastGood => Main.KeptLastGood;
    public static DaylightLook Look => Main.Look;
    public static bool FollowsWindowsMode(AppSettings settings) => Main.FollowsWindowsMode(settings);
    public static bool HighContrast => Main.HighContrast;
    public static DateTime? NextDaylightChange(AppSettings settings) => Main.NextDaylightChange(settings);
    public static int Generation => Main.Generation;
    public static bool Translucent => Main.Translucent;
    public static string Hex(string key) => Main.Hex(key);
    public static Color ColorOf(string key) => Main.ColorOf(key);
    public static string Readable(string color, double minimum = PanelThemes.GraphicContrast) => Main.Readable(color, minimum);
    public static Color Readable(Color color, double minimum = PanelThemes.GraphicContrast) => Main.Readable(color, minimum);
    public static string AppTheme(AppEntry entry) => Main.AppTheme(entry);
    public static string AppWarning(AppEntry entry) => Main.AppWarning(entry);
    public static string AppCritical(AppEntry entry) => Main.AppCritical(entry);
    public static string QuotaTheme(AppEntry entry) => Main.QuotaTheme(entry);
    public static string QuotaColor(AppEntry entry, double usedPercent) => Main.QuotaColor(entry, usedPercent);
    public static string DefaultAppColor(ProviderId id) => Main.DefaultAppColor(id);
    public static string AppDefault(ProviderId id) => Main.AppDefault(id);
    public static string WarningDefault => Main.WarningDefault;
    public static string CriticalDefault => Main.CriticalDefault;
    public static void Dress(IslandBorder island, PanelPalette? palette = null, double dpiScale = 1) => Main.Dress(island, palette, dpiScale);
    public static void Dress(DropShadowEffect shadow, PanelPalette? palette = null) => Main.Dress(shadow, palette);
    public static void Text(FrameworkElement root) => Main.Text(root);
    public static double Corner(double radius) => Main.Corner(radius);
    public static Brush? BevelBrush(PanelPalette? palette = null) => Main.BevelBrush(palette);
    public static Brush? SurfaceGradient(PanelPalette? palette = null) => Main.SurfaceGradient(palette);
    public static Brush? Scanlines(PanelPalette? palette = null, double dpiScale = 1) => Main.Scanlines(palette, dpiScale);
    public static Brush? Texture(PanelPalette? palette = null, double dpiScale = 1) => Main.Texture(palette, dpiScale);
    public static Brush RimBrush(PanelPalette? palette = null) => Main.RimBrush(palette);
    public static Color? MarqueeBackdrop => Main.MarqueeBackdrop;
    public static bool InkFade => Main.InkFade;
}

internal sealed class PanelLook
{
    public static readonly DependencyProperty LookProperty = DependencyProperty.RegisterAttached("Look", typeof(PanelLook), typeof(PanelLook),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));
    public static PanelLook Of(DependencyObject element) => element.GetValue(LookProperty) as PanelLook ?? PanelTheme.Main;
    public static void Set(DependencyObject element, PanelLook look) => element.SetValue(LookProperty, look);

    private readonly ResourceDictionary? _target;
    public PanelLook(ResourceDictionary? target) { _target = target; Generation = PanelTheme.NextGeneration(); PanelTheme.Register(this); _hex = Hexes(Current); }
    public bool IsMain => ReferenceEquals(this, PanelTheme.Main);

    public PanelPalette Current { get; private set; } = PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);
    public PanelThemeInfo ShownTheme { get; private set; } = PanelThemes.BuiltIn(PanelThemes.Dark)!;
    public bool KeptLastGood { get; private set; }
    public DaylightLook Look { get; private set; }
    public bool HighContrast { get; private set; }
    public DateTime? NextDaylightChange(AppSettings settings) => PanelThemes.NextDaylightChange(ShownTheme.File, DateTime.Now, settings.ThemeDaylight);
    public bool FollowsWindowsMode(AppSettings settings)
        => ShownTheme.File.Night is not null && PanelThemes.DaylightModeOf(ShownTheme.File, settings.ThemeDaylight) == DaylightMode.System;
    private static DaylightLook LookOf(PanelThemeFile file, AppSettings settings)
    {
        bool appsLight = file.Night is null || PanelThemes.DaylightModeOf(file, settings.ThemeDaylight) != DaylightMode.System || !SettingsPalette.IsDark(SettingsTheme.System);
        return PanelThemes.LookAt(file, DateTime.Now, appsLight, settings.ThemeDaylight);
    }
    public int Generation { get; private set; }
    public bool Translucent { get; private set; }
    public double SurfaceOpacity { get; private set; } = 1;
    public string Glass(string key)
    {
        if (SurfaceOpacity >= 1) return Hex(key);
        var color = ColorOf(key);
        color.A = (byte)Math.Round(color.A * SurfaceOpacity);
        return $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
    }
    public void GlassText(FrameworkElement root)
    {
        bool clear = SurfaceOpacity < 1;
        if (clear) root.ClearValue(TextClarity.ClearTypeProperty); else TextClarity.SetClearType(root, true);
        if (Current.Effects.Pixel > 0) return;
        if (clear) TextOptions.SetTextRenderingMode(root, TextRenderingMode.Grayscale);
        else root.ClearValue(TextOptions.TextRenderingModeProperty);
    }
    internal void Outdate() => Generation = PanelTheme.NextGeneration();
    public event Action<bool>? Changing;

    private string _signature = "";
    private string? _chosen;
    private Dictionary<string, string> _hex;
    private readonly Dictionary<ProviderId, string> _appColors = [];
    private string? _warningColor, _criticalColor;
    private readonly Dictionary<(string, double), string> _readable = [];
    private readonly Dictionary<(Color, double), Color> _readableColors = [];

    public bool Use(AppSettings settings, bool reload = false, bool systemChanged = false)
    {
        var chosen = PanelThemes.NormalizeId(settings.PanelTheme);
        bool high = SystemParameters.HighContrast;
        var previewTheme = reload || !PanelTheme.Loaded ? null : PanelTheme.Find(chosen);
        var previewPalette = high ? SystemPalette() : PanelThemes.Resolve(previewTheme ?? ShownTheme, LookOf((previewTheme ?? ShownTheme).File, settings));
        int effectiveExpanded = EffectiveGlassTransparency(settings.ExpandedSurfaceTransparency, previewPalette, high, expanded: true);
        bool translucent = settings.SeeThrough || (!high && previewPalette.Effects.Glass > 0);
        if (translucent != Translucent) { Translucent = translucent; Outdate(); }
        double opacity = 1 - Math.Clamp(effectiveExpanded, 0, AppSettings.MaxGlassTransparency) / 100d;
        if (opacity != SurfaceOpacity)
        {
            SurfaceOpacity = opacity;
            if (_published is not null)
            {
                _published = null;
                if (IsMain) PublishTo(Application.Current?.Resources); else if (_target is not null) PublishTo(_target);
            }
        }
        if (!reload && !systemChanged && PanelTheme.Loaded && _signature.Length > 0 && chosen == _chosen && LookOf(ShownTheme.File, settings) == Look && high == HighContrast) return false;
        if (reload || !PanelTheme.Loaded) PanelTheme.Reload();
        _chosen = chosen;
        var theme = PanelTheme.Find(chosen);
        bool keepLastGood = theme.Id != chosen && !ShownTheme.BuiltIn && ShownTheme.Id == chosen
            && PanelTheme.UserThemes.Any(t => !t.Usable && string.Equals(t.Path, ShownTheme.Path, StringComparison.OrdinalIgnoreCase));
        KeptLastGood = keepLastGood;
        if (keepLastGood) return false;
        var look = LookOf(theme.File, settings);
        if (!reload && !high && !HighContrast && ReferenceEquals(theme, ShownTheme) && look == Look && _signature.Length > 0) return false;
        ShownTheme = theme; Look = look; HighContrast = high;
        var palette = high ? SystemPalette() : PanelThemes.Resolve(theme, look);
        var signature = Signature(theme, palette);
        if (signature == _signature) return false;
        bool nextTranslucent = settings.SeeThrough || (!high && palette.Effects.Glass > 0);
        if (nextTranslucent != Translucent) { Translucent = nextTranslucent; Outdate(); }
        SurfaceOpacity = 1 - Math.Clamp(EffectiveGlassTransparency(settings.ExpandedSurfaceTransparency, palette, high, expanded: true), 0, AppSettings.MaxGlassTransparency) / 100d;
        Changing?.Invoke(Current.Id == palette.Id && Current.Look != palette.Look);
        _signature = signature; Current = palette; Generation = PanelTheme.NextGeneration();
        _hex = Hexes(palette); _appColors.Clear(); _warningColor = _criticalColor = null;
        _readable.Clear(); _readableColors.Clear();
        _published = null;
        if (IsMain) PublishTo(Application.Current?.Resources); else if (_target is not null) PublishTo(_target);
        return true;
    }

    private static PanelPalette SystemPalette()
    {
        static ThemeColor C(Color color) => new(color.A, color.R, color.G, color.B);
        return PanelThemes.HighContrast(C(SystemColors.WindowColor), C(SystemColors.WindowTextColor), C(SystemColors.GrayTextColor),
            C(SystemColors.HighlightColor), C(SystemColors.HighlightTextColor));
    }

    internal static int EffectiveGlassTransparency(int configured, PanelPalette palette, bool highContrast, bool expanded)
        => configured == 0 && !highContrast && palette.Effects.Glass > 0
            ? (int)Math.Round((expanded ? 22 : 26) * palette.Effects.Glass)
            : configured;

    internal static string Signature(PanelThemeInfo theme, PanelPalette palette)
    {
        var e = palette.Effects;
        var clock = palette.Clock;
        return string.Join("|", theme.Id, palette.Look, string.Join(",", palette.Colors.Values), string.Join(",", palette.Apps.Select(pair => pair.Key + pair.Value)),
            string.Join(",", e.SurfaceGradient), string.Join(",", e.RimGradient), FormattableString.Invariant($"{e.RimWidth}/{e.ShadowBlur}/{e.ShadowDepth}/{e.ShadowOpacity}/{e.Scanlines}/{e.Pixel}/{e.Texture}/{e.Glass}") + DecorKey(e.Decor),
            $"{clock?.Style}/{clock?.Color}/{clock?.Custom}/{string.Join(",", clock?.Gradient ?? [])}",
            string.Join(",", ClockColors.Swatches.Select(palette.ClockPreset)), string.Join(";", palette.ClockGradients.Select(g => g.Name + g.NameEn + string.Join(",", g.Stops))),
            string.Join(",", palette.Swatches), MotionKey(palette.Motion));
    }
    private static string MotionKey(ThemeMotion m) => FormattableString.Invariant($"{m.Hover}/{m.HoverStrength}/{m.Pace}/{m.Color}/{m.Secondary}");
    private static string DecorKey(PanelDecor? decor) => decor is null ? "" : FormattableString.Invariant(
        $"/{decor.Horizon?.At}/{decor.Horizon?.Sea}/{decor.Horizon?.Line}/{decor.Caustics}/{decor.Palm}");
    private static Dictionary<string, string> Hexes(PanelPalette palette) => palette.Colors.ToDictionary(pair => pair.Key, pair => pair.Value.ToString());

    public string Hex(string key) => _hex[key];
    public Color ColorOf(string key) => PanelTheme.ToColor(Current[key]);
    public string Accent => Hex("accent");
    public string Reminder => Hex("reminder");
    public string Primary => Hex("textPrimary");
    public string Secondary => Hex("textSecondary");
    public string Tertiary => Hex("textTertiary");
    public string Hairline => Hex("hairline");
    public string Track => Hex("track");
    public string Fill => Hex("fill");
    public string FillSelected => Hex("fillSelected");
    public string Outline => Hex("outline");

    private static readonly (string Resource, string Token)[] Resources =
    [
        ("PanelSurface", "surface"), ("PanelPrimary", "textPrimary"), ("PanelSecondary", "textSecondary"), ("PanelTertiary", "textTertiary"),
        ("PanelAccent", "accent"), ("PanelTrack", "track"), ("PanelRingTrack", "ringTrack"), ("PanelFill", "fill"), ("PanelFillSelected", "fillSelected"),
        ("PanelHover", "hover"), ("PanelPressed", "pressed"), ("PanelPopup", "popup"), ("PanelPopupBorder", "popupBorder"), ("PanelScrollThumb", "scrollThumb"),
        ("PanelSwitchFill", "switchFill"), ("PanelSeekRail", "seekRail"), ("PanelToolTip", "tooltip"), ("PanelToolTipBorder", "tooltipBorder"),
        ("PanelBubble", "bubble"), ("PanelBubbleBorder", "bubbleBorder")
    ];
    private ResourceDictionary? _published;
    internal void PublishTo(ResourceDictionary? resources, bool onlyOwn = false)
    {
        if (resources is null) return;
        var merged = resources.MergedDictionaries;
        if (onlyOwn && IsMain)
        {
            for (int i = merged.Count - 1; i >= 0; i--) if (merged[i].Contains("PanelSurface")) merged.RemoveAt(i);
            return;
        }
        var next = _published ?? Build();
        int at = -1;
        for (int i = 0; i < merged.Count && at < 0; i++) if (merged[i].Contains("PanelSurface")) at = i;
        if (at >= 0) { if (!ReferenceEquals(merged[at], next)) merged[at] = next; }
        else if (onlyOwn) merged.Add(next); else merged.Insert(0, next);
        if (!onlyOwn) _published = next;
    }
    internal static void Unpublish(ResourceDictionary resources)
    {
        var merged = resources.MergedDictionaries;
        for (int i = merged.Count - 1; i >= 0; i--) if (merged[i].Contains("PanelSurface")) merged.RemoveAt(i);
    }
    private ResourceDictionary Build()
    {
        var next = new ResourceDictionary();
        foreach (var (resource, token) in Resources) next[resource] = UI.Brush(Hex(token));
        next["PanelPopup"] = UI.Brush(Glass("popup"));
        next["PanelToolTip"] = UI.Brush(Glass("tooltip"));
        next["PanelScrollThumbRest"] = Current.ThumbRestOpacity;
        for (int r = 1; r <= 16; r++) next["PanelR" + r] = new CornerRadius(Corner(r));
        next["SegmentCorner"] = new CornerRadius(Corner(5));
        return next;
    }

    public string Readable(string color, double minimum = PanelThemes.GraphicContrast)
    {
        if (_readable.TryGetValue((color, minimum), out var known)) return known;
        if (_readable.Count > 256) _readable.Clear();
        return _readable[(color, minimum)] = ThemeColor.TryParse(color, out var parsed) ? Current.Readable(parsed, minimum).ToString() : color;
    }
    public Color Readable(Color color, double minimum = PanelThemes.GraphicContrast)
    {
        if (_readableColors.TryGetValue((color, minimum), out var known)) return known;
        if (_readableColors.Count > 256) _readableColors.Clear();
        return _readableColors[(color, minimum)] = PanelTheme.ToColor(Current.Readable(new ThemeColor(color.A, color.R, color.G, color.B), minimum));
    }

    public string AppTheme(AppEntry entry) => entry.ThemeColor.Length > 0 && !HighContrast ? Readable(entry.ThemeColor) : DefaultAppColor(entry.QuotaSource);
    public string AppWarning(AppEntry entry) => entry.WarningColor.Length > 0 && !HighContrast ? Readable(entry.WarningColor, PanelThemes.LevelContrast) : _warningColor ??= Readable(WarningDefault, PanelThemes.LevelContrast);
    public string AppCritical(AppEntry entry) => entry.CriticalColor.Length > 0 && !HighContrast ? Readable(entry.CriticalColor, PanelThemes.LevelContrast) : _criticalColor ??= Readable(CriticalDefault, PanelThemes.LevelContrast);
    public string QuotaTheme(AppEntry entry) => entry.OffPeakColor.Length > 0 && !HighContrast && entry.IsOffPeak(DateTime.Now) ? Readable(entry.OffPeakColor) : AppTheme(entry);
    public string QuotaColor(AppEntry entry, double usedPercent)
    {
        if (usedPercent < AppPresets.WarningPercent) return QuotaTheme(entry);
        bool critical = usedPercent >= AppPresets.CriticalPercent;
        string offPeak = critical ? entry.OffPeakCriticalColor : entry.OffPeakWarningColor;
        if (offPeak.Length > 0 && !HighContrast && entry.IsOffPeak(DateTime.Now)) return Readable(offPeak, PanelThemes.LevelContrast);
        return critical ? AppCritical(entry) : AppWarning(entry);
    }
    public string DefaultAppColor(ProviderId id) => _appColors.TryGetValue(id, out var color) ? color : _appColors[id] = Current.AppColor(id).ToString();
    public string AppDefault(ProviderId id) => Current.AppDefault(id)?.ToString() ?? AppPresets.ThemeColor(id);
    public string WarningDefault => Current.WarningDefault?.ToString() ?? AppPresets.WarningColor;
    public string CriticalDefault => Current.CriticalDefault?.ToString() ?? AppPresets.CriticalColor;

    public void Dress(IslandBorder island, PanelPalette? palette = null, double dpiScale = 1)
    {
        palette ??= Current;
        island.Gradient = SurfaceGradient(palette); island.Pattern = Texture(palette, dpiScale) ?? Scanlines(palette, dpiScale);
        island.Decor = IslandDecor.For(palette);
        island.RimBrush = RimBrush(palette); island.RimWidth = palette.Effects.RimWidth;
        island.Pixel = palette.Effects.Pixel; island.BevelBrush = BevelBrush(palette);
        island.Glass = palette.Effects.Glass; island.GlassDark = palette.IsDark;
        if (palette.Effects.Glass <= 0) { island.GlassBackdrop = null; island.GlassLight = new Point(0, 0); }
    }

    public void Text(FrameworkElement root)
    {
        if (Current.Effects.Pixel > 0) TextOptions.SetTextRenderingMode(root, TextRenderingMode.Aliased);
        else root.ClearValue(TextOptions.TextRenderingModeProperty);
    }

    public double Corner(double radius) => Current.Effects.Pixel > 0 ? 0 : radius;

    public Brush? BevelBrush(PanelPalette? palette = null)
    {
        var effects = (palette ?? Current).Effects;
        if (effects.Pixel <= 0 || effects.RimGradient.Count < 2) return null;
        var brush = new SolidColorBrush(PanelTheme.ToColor(effects.RimGradient[^1]));
        brush.Freeze();
        return brush;
    }
    public void Dress(DropShadowEffect shadow, PanelPalette? palette = null)
    {
        palette ??= Current;
        var effects = palette.Effects;
        shadow.Color = PanelTheme.ToColor(palette["shadow"]); shadow.BlurRadius = effects.ShadowBlur; shadow.ShadowDepth = effects.ShadowDepth; shadow.Opacity = effects.ShadowOpacity;
    }

    public Brush? SurfaceGradient(PanelPalette? palette = null)
    {
        var stops = (palette ?? Current).Effects.SurfaceGradient;
        if (stops.Count < 2) return null;
        var brush = Spread(stops, new Point(0, 1));
        brush.Freeze();
        return brush;
    }
    public Brush? Scanlines(PanelPalette? palette = null, double dpiScale = 1)
    {
        palette ??= Current;
        double opacity = palette.Effects.Scanlines;
        if (opacity <= 0) return null;
        if (!(dpiScale > 0) || !double.IsFinite(dpiScale)) dpiScale = 1;
        double pitch = Math.Max(2, Math.Round(3 * dpiScale)) / dpiScale, thickness = Math.Max(1, Math.Round(dpiScale)) / dpiScale;
        var line = PanelTheme.ToColor(palette["textPrimary"]); line.A = (byte)Math.Round(255 * opacity);
        var tile = new DrawingGroup();
        tile.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, pitch, pitch))));
        tile.Children.Add(new GeometryDrawing(new SolidColorBrush(line), null, new RectangleGeometry(new Rect(0, 0, pitch, thickness))));
        var brush = new DrawingBrush(tile) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, pitch, pitch), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        RenderOptions.SetCachingHint(brush, CachingHint.Cache);
        brush.Freeze();
        return brush;
    }
    public Brush? Texture(PanelPalette? palette = null, double dpiScale = 1)
    {
        palette ??= Current;
        var effects = palette.Effects;
        if (effects.Texture <= 0 || effects.Pixel <= 0) return null;
        double cell = PixelStairs.Step(effects.Pixel, dpiScale), size = 8 * cell;
        var light = PanelTheme.ToColor(palette["textPrimary"]);
        var tile = new DrawingGroup();
        tile.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, size, size))));
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                uint h = (uint)(x * 73856093 ^ y * 19349663) * 2654435761u;
                int kind = (int)(h >> 29);
                if (kind < 3) continue;
                byte alpha = (byte)Math.Round(255 * effects.Texture * ((h >> 20 & 3) + 1) / 4);
                var color = kind < 6 ? Color.FromArgb(alpha, light.R, light.G, light.B) : Color.FromArgb(alpha, 0, 0, 0);
                tile.Children.Add(new GeometryDrawing(new SolidColorBrush(color), null, new RectangleGeometry(new Rect(x * cell, y * cell, cell, cell))));
            }
        var brush = new DrawingBrush(tile) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, size, size), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        RenderOptions.SetCachingHint(brush, CachingHint.Cache);
        brush.Freeze();
        return brush;
    }
    public Brush RimBrush(PanelPalette? palette = null)
    {
        palette ??= Current;
        var effects = palette.Effects;
        Brush brush = effects.Pixel > 0 && effects.RimGradient.Count >= 2 ? new SolidColorBrush(PanelTheme.ToColor(effects.RimGradient[0]))
            : effects.RimGradient.Count >= 2 ? Spread(effects.RimGradient, new Point(1, 0)) : new SolidColorBrush(PanelTheme.ToColor(palette["rim"]));
        brush.Freeze();
        return brush;
    }
    private static LinearGradientBrush Spread(IReadOnlyList<ThemeColor> stops, Point end)
        => new(new GradientStopCollection(stops.Select((stop, i) => new GradientStop(PanelTheme.ToColor(stop), (double)i / (stops.Count - 1)))), new Point(0, 0), end);
    public Color? MarqueeBackdrop => InkFade ? null : ColorOf("surface");
    public bool InkFade => Current.HasOverlay || Translucent;
}
