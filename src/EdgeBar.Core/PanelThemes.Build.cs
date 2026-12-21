using System.Runtime.CompilerServices;

namespace EdgeBar.Core;

public static partial class PanelThemes
{
    private static readonly Dictionary<(string, DaylightLook), PanelPalette> ResolvedBuiltIns = [];
    private static readonly ConditionalWeakTable<PanelThemeInfo, PanelPalette> ResolvedFiles = new(), ResolvedDusks = new(), ResolvedNights = new();
    public static PanelPalette Resolve(PanelThemeInfo theme) => Resolve(theme, DaylightLook.Day);
    public static PanelPalette Resolve(PanelThemeInfo theme, bool night) => Resolve(theme, night ? DaylightLook.Night : DaylightLook.Day);
    public static PanelPalette Resolve(PanelThemeInfo theme, DaylightLook look)
    {
        look = Available(theme.File, look);
        var files = look switch { DaylightLook.Night => ResolvedNights, DaylightLook.Dusk => ResolvedDusks, _ => ResolvedFiles };
        if (theme.BuiltIn ? ResolvedBuiltIns.TryGetValue((theme.Id, look), out var cached) : files.TryGetValue(theme, out cached)) return cached;
        var palette = Build(theme.Id, theme.File, look);
        if (theme.BuiltIn) ResolvedBuiltIns[(theme.Id, look)] = palette; else files.AddOrUpdate(theme, palette);
        return palette;
    }
    private static DaylightLook Available(PanelThemeFile file, DaylightLook look) => look switch
    {
        DaylightLook.Night when file.Night is not null => DaylightLook.Night,
        DaylightLook.Dusk when file.Dusk is not null && file.Night is not null => DaylightLook.Dusk,
        _ => DaylightLook.Day
    };

    public static PanelPalette Build(string id, PanelThemeFile file, bool night = false) => Build(id, file, night ? DaylightLook.Night : DaylightLook.Day);
    public static PanelPalette Build(string id, PanelThemeFile file, DaylightLook look)
    {
        var colors = new Dictionary<string, ThemeColor>(StringComparer.Ordinal);
        var apps = new Dictionary<string, ThemeColor>(StringComparer.Ordinal);
        var effects = new PanelThemeEffects();
        PanelThemeClock? clock = null;
        var chain = BaseChain(file);
        look = Available(file, look);
        if (look == DaylightLook.Night) chain.Add(file.Night!);
        else if (look == DaylightLook.Dusk) chain.Add(file.Dusk!);
        foreach (var layer in chain)
        {
            foreach (var (key, value) in layer.Colors ?? [])
                if (Tokens.FirstOrDefault(token => string.Equals(token.Key, key, StringComparison.OrdinalIgnoreCase)) is { } token && ThemeColor.TryParse(value, out var color)) colors[token.Key] = color;
            foreach (var (key, value) in layer.Apps ?? [])
                if (AppKeys.FirstOrDefault(app => string.Equals(app, key, StringComparison.OrdinalIgnoreCase)) is { } app && ThemeColor.TryParse(value, out var color)) apps[app] = color;
            if (layer.Clock is { } layerClock && ClockProblem(layerClock) is null) clock = MergeClock(clock, layerClock);
            if (layer.Effects is { } layerEffects) MergeEffects(effects, layerEffects);
        }
        foreach (var token in Tokens) if (!colors.ContainsKey(token.Key)) colors[token.Key] = token.Key == "surface" ? ThemeColor.Black : ThemeColor.White;
        var writtenColors = new Dictionary<string, ThemeColor>(colors, StringComparer.Ordinal);
        var writtenApps = new Dictionary<string, ThemeColor>(apps, StringComparer.Ordinal);
        var surface = colors["surface"] = colors["surface"].Over(ThemeColor.Black);
        colors["tooltip"] = colors["tooltip"].Over(surface);
        colors["bubble"] = colors["bubble"].Over(surface);
        var values = EffectValues(effects);
        List<ThemeColor> surfaces = [surface, .. values.SurfaceGradient.Select(stop => stop.Over(surface)), .. TextureStops(values, colors, surface), .. DecoratedStops(values, colors, surface)];

        var adjustments = new List<PanelThemeAdjustment>();
        var popup = colors["popup"].Over(surface);
        foreach (var token in Tokens.Where(token => token.Minimum > 0))
        {
            List<ThemeColor> against = token.Against switch
            {
                PanelThemeBackdrop.Surface => surfaces,
                PanelThemeBackdrop.SurfaceAndPopup => [.. surfaces, popup],
                PanelThemeBackdrop.Accent => [colors["accent"].Over(popup), colors["accent"].Over(surface)],
                PanelThemeBackdrop.Indicator => [colors["indicator"].Over(ThemeColor.Black)],
                _ => []
            };
            var needs = against.Select(background => new ContrastNeed(background, token.Minimum)).ToList();
            List<ThemeColor> fills = token.Key switch
            {
                "textPrimary" => [colors["fillSelected"].Over(surface), colors["pressed"].Over(surface), colors["input"].Over(popup), colors["rangeFill"].Over(popup),
                    colors["tooltip"], colors["bubble"]],
                "textSecondary" => [colors["fill"].Over(surface), colors["hover"].Over(surface), .. surfaces.Select(stop => colors["pressed"].Over(stop))],
                "textTertiary" => [.. surfaces.Select(stop => colors["fill"].Over(stop))],
                _ => []
            };
            needs.AddRange(fills.Select(fill => new ContrastNeed(fill, TextContrast)));
            Ensure(colors, token.Key, needs, adjustments);
        }
        var graphic = surfaces.Select(background => new ContrastNeed(background, GraphicContrast)).ToList();
        var text = surfaces.Select(background => new ContrastNeed(background, LevelContrast)).ToList();
        foreach (var key in apps.Keys.ToList())
        {
            apps[key] = apps[key].Over(surface);
            Ensure(apps, key, key is "warning" or "critical" ? text : graphic, adjustments);
        }
        var swatches = file.Swatches?.Select(value => ThemeColor.TryParse(value, out var color) ? color.Over(surface).EnsureContrast(graphic) : (ThemeColor?)null)
            .OfType<ThemeColor>().Take(12).ToList();
        return new PanelPalette(id, colors, apps, values, adjustments, clock, swatches, writtenColors, writtenApps) { Look = look, Motion = MotionValues(chain) };
    }

    internal static IEnumerable<ThemeColor> TextureStops(PanelThemeEffectValues values, IReadOnlyDictionary<string, ThemeColor> colors, ThemeColor surface)
    {
        if (values.Texture <= 0) yield break;
        var light = colors["textPrimary"]; var alpha = (byte)Math.Round(255 * values.Texture);
        yield return new ThemeColor(alpha, light.R, light.G, light.B).Over(surface);
        yield return new ThemeColor(alpha, 0, 0, 0).Over(surface);
    }

    internal static IEnumerable<ThemeColor> DecoratedStops(PanelThemeEffectValues values, IReadOnlyDictionary<string, ThemeColor> colors, ThemeColor surface)
    {
        foreach (var stop in DecorStops(values, surface))
        {
            yield return stop;
            foreach (var square in TextureStops(values, colors, stop)) yield return square;
        }
    }

    internal static IEnumerable<ThemeColor> DecorStops(PanelThemeEffectValues values, ThemeColor surface)
    {
        if (values.Decor is not { } decor) yield break;
        var surfaces = new List<ThemeColor> { surface };
        surfaces.AddRange(values.SurfaceGradient.Select(stop => stop.Over(surface)));
        var grounds = new List<ThemeColor>(surfaces);
        if (decor.Horizon is { } horizon)
            foreach (var ground in surfaces)
            {
                foreach (var water in new[] { horizon.Sea, horizon.Deep }) { var sea = water.Over(ground); grounds.Add(sea); yield return sea; }
                if (horizon.Line is { } line)
                    foreach (var lit in new[] { line.Over(ground), line.Over(horizon.Sea.Over(ground)) }) { grounds.Add(lit); yield return lit; }
            }
        if (decor.Caustics is { } caustics)
            foreach (var ground in grounds) yield return caustics.Over(ground);
        if (decor.Palm is { } palm)
            foreach (var ground in surfaces)
            {
                yield return palm.Over(ground);
                if (decor.Horizon is null && decor.Caustics is { } light) yield return palm.Over(light.Over(ground));
            }
    }

    private static List<PanelThemeFile> BaseChain(PanelThemeFile file)
    {
        var chain = new List<PanelThemeFile> { file };
        var baseId = NormalizeId(file.Base);
        while (chain.Count <= 8)
        {
            if (baseId.Length == 0) baseId = Dark;
            if (BuiltIn(baseId) is not { } parent || chain.Contains(parent.File)) break;
            chain.Add(parent.File);
            if (baseId == Dark) break;
            baseId = NormalizeId(parent.File.Base);
        }
        chain.Reverse();
        return chain;
    }

    private static PanelThemeClock MergeClock(PanelThemeClock? inherited, PanelThemeClock layer) => new()
    {
        Style = layer.Style.Length > 0 ? layer.Style : inherited?.Style ?? "",
        Color = layer.Color.Length > 0 ? layer.Color : inherited?.Color ?? "",
        Custom = layer.Custom.Length > 0 ? ThemeColor.Opaque(layer.Custom) : inherited?.Custom ?? "",
        Gradient = layer.Gradient is { } own ? [.. own.Select(ThemeColor.Opaque)] : inherited?.Gradient,
        Palette = layer.Palette is null ? inherited?.Palette : new Dictionary<string, string>((inherited?.Palette ?? []).Concat(layer.Palette.Select(pair => KeyValuePair.Create(pair.Key, ThemeColor.Opaque(pair.Value))))
            .GroupBy(pair => pair.Key).Select(group => group.Last()), StringComparer.OrdinalIgnoreCase),
        Gradients = layer.Gradients?.Select(g => new PanelThemeGradient { Name = g.Name, NameEn = g.NameEn, Stops = [.. g.Stops.Select(ThemeColor.Opaque)] }).ToList() ?? inherited?.Gradients
    };

    private static void MergeEffects(PanelThemeEffects merged, PanelThemeEffects layer)
    {
        if (layer.SurfaceGradient is not null) merged.SurfaceGradient = layer.SurfaceGradient;
        if (layer.RimGradient is not null) merged.RimGradient = layer.RimGradient;
        merged.RimWidth = layer.RimWidth ?? merged.RimWidth;
        merged.ShadowBlur = layer.ShadowBlur ?? merged.ShadowBlur;
        merged.ShadowDepth = layer.ShadowDepth ?? merged.ShadowDepth;
        merged.ShadowOpacity = layer.ShadowOpacity ?? merged.ShadowOpacity;
        merged.Scanlines = layer.Scanlines ?? merged.Scanlines;
        merged.Pixel = layer.Pixel ?? merged.Pixel;
        merged.Texture = layer.Texture ?? merged.Texture;
        merged.Glass = layer.Glass ?? merged.Glass;
        if (layer.Decor is { } decor)
        {
            var below = merged.Decor;
            merged.Decor = new PanelThemeDecor
            {
                Horizon = decor.Horizon is { } h ? new PanelThemeHorizon { At = h.At ?? below?.Horizon?.At, Sea = h.Sea ?? below?.Horizon?.Sea, Line = h.Line ?? below?.Horizon?.Line } : below?.Horizon,
                Caustics = decor.Caustics is { } c ? new PanelThemeMotif { Color = c.Color ?? below?.Caustics?.Color } : below?.Caustics,
                Palm = decor.Palm is { } p ? new PanelThemeMotif { Color = p.Color ?? below?.Palm?.Color } : below?.Palm
            };
        }
    }

    private static PanelThemeEffectValues EffectValues(PanelThemeEffects effects)
    {
        var surfaceGradient = Stops(effects.SurfaceGradient);
        var rimGradient = Stops(effects.RimGradient);
        double Value(string key) { var (min, max, fallback) = EffectRange(key); return Fit(Effect(effects, key), min, max, fallback); }
        double pixel = Math.Round(Value("pixel"), MidpointRounding.AwayFromZero);
        return new(surfaceGradient.Count >= 2 ? surfaceGradient : [], rimGradient.Count >= 2 ? rimGradient : [],
            Value("rimWidth"), Value("shadowBlur"), Value("shadowDepth"), Value("shadowOpacity"), Value("scanlines"), pixel, pixel > 0 ? Value("texture") : 0,
            DecorValues(effects.Decor), Value("glass"));
    }

    private static PanelDecor? DecorValues(PanelThemeDecor? decor)
    {
        if (decor is null) return null;
        static ThemeColor? Color(string? text, double maxAlpha = 1)
        {
            if (text is null || !ThemeColor.TryParse(text, out var color) || color.A == 0) return null;
            return color with { A = (byte)Math.Min(color.A, Math.Round(255 * maxAlpha)) };
        }
        var horizon = decor.Horizon is { Sea: var seaText } h && Color(seaText) is { } sea ? new PanelHorizon(Fit(h.At, .3, .9, .62), sea, Color(h.Line)) : null;
        var values = new PanelDecor(horizon, Color(decor.Caustics?.Color, .2), Color(decor.Palm?.Color, .12));
        return values.Any ? values : null;
    }

    public static readonly IReadOnlyList<string> EffectKeys = ["rimWidth", "shadowBlur", "shadowDepth", "shadowOpacity", "scanlines", "pixel", "texture", "glass"];
    public static (double Min, double Max, double Fallback) EffectRange(string key) => key switch
    {
        "rimWidth" => (0, 3, 1), "shadowBlur" => (0, 40, 14), "shadowDepth" => (0, 12, 4), "shadowOpacity" => (0, 1, .28), "scanlines" => (0, .12, 0),
        "pixel" => (0, 4, 0), "texture" => (0, .12, 0), "glass" => (0, 1, 0),
        _ => throw new ArgumentException("Unknown effect: " + key, nameof(key))
    };
    public static double? Effect(PanelThemeEffects? effects, string key) => key switch
    {
        "rimWidth" => effects?.RimWidth, "shadowBlur" => effects?.ShadowBlur, "shadowDepth" => effects?.ShadowDepth,
        "shadowOpacity" => effects?.ShadowOpacity, "scanlines" => effects?.Scanlines, "pixel" => effects?.Pixel, "texture" => effects?.Texture, "glass" => effects?.Glass, _ => throw new ArgumentException("Unknown effect: " + key, nameof(key))
    };
    public static double Effect(PanelThemeEffectValues values, string key) => key switch
    {
        "rimWidth" => values.RimWidth, "shadowBlur" => values.ShadowBlur, "shadowDepth" => values.ShadowDepth,
        "shadowOpacity" => values.ShadowOpacity, "scanlines" => values.Scanlines, "pixel" => values.Pixel, "texture" => values.Texture, "glass" => values.Glass, _ => throw new ArgumentException("Unknown effect: " + key, nameof(key))
    };
    private static void SetEffect(PanelThemeEffects effects, string key, double value)
    {
        switch (key)
        {
            case "rimWidth": effects.RimWidth = value; break;
            case "shadowBlur": effects.ShadowBlur = value; break;
            case "shadowDepth": effects.ShadowDepth = value; break;
            case "shadowOpacity": effects.ShadowOpacity = value; break;
            case "scanlines": effects.Scanlines = value; break;
            case "pixel": effects.Pixel = value; break;
            case "texture": effects.Texture = value; break;
            case "glass": effects.Glass = value; break;
            default: throw new ArgumentException("Unknown effect: " + key, nameof(key));
        }
    }
    private static List<ThemeColor> Stops(List<string>? values) => values is null ? [] : values.Select(value => ThemeColor.TryParse(value, out var c) ? c : (ThemeColor?)null).OfType<ThemeColor>().Take(8).ToList();
    private static double Fit(double? value, double min, double max, double fallback) => value is { } v && double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;

    private static void Ensure(Dictionary<string, ThemeColor> colors, string key, List<ContrastNeed> needs, List<PanelThemeAdjustment> adjustments)
    {
        var before = colors[key];
        var after = before.EnsureContrast(needs);
        if (after == before) return;
        var worst = needs.MinBy(need => ThemeColor.Contrast(before, need.Background) / need.Minimum);
        adjustments.Add(new(key, before.ToString(), after.ToString(), ThemeColor.Contrast(before, worst.Background), worst.Minimum, after.ContrastScore(needs) >= 1));
        colors[key] = after;
    }
}
