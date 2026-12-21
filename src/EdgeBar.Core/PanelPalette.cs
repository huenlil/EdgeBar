using System.Globalization;

namespace EdgeBar.Core;

public sealed record PanelThemeAdjustment(string Key, string Before, string After, double Ratio, double Minimum, bool Reached = true)
{
    public string Describe()
    {
        var token = PanelThemes.Tokens.FirstOrDefault(token => token.Key == Key);
        string name = token is null ? Loc.S("panelpalette.app_color") : Loc.T(token.Chinese, token.English);
        string ratio = Ratio.ToString("0.0", CultureInfo.InvariantCulture), minimum = Minimum.ToString("0.#", CultureInfo.InvariantCulture);
        return Reached
            ? Loc.S("panelpalette.has_a_contrast_of_1_below_2", name, Key, ratio, minimum, Before, After)
            : Loc.S("panelpalette.has_a_contrast_of_1_below", name, Key, ratio, minimum, After);
    }
}

public sealed record PanelThemeEffectValues(IReadOnlyList<ThemeColor> SurfaceGradient, IReadOnlyList<ThemeColor> RimGradient, double RimWidth,
    double ShadowBlur, double ShadowDepth, double ShadowOpacity, double Scanlines, double Pixel = 0, double Texture = 0, PanelDecor? Decor = null, double Glass = 0);

public sealed record PanelDecor(PanelHorizon? Horizon, ThemeColor? Caustics, ThemeColor? Palm)
{
    public bool Any => Horizon is not null || Caustics is not null || Palm is not null;
}
public sealed record PanelHorizon(double At, ThemeColor Sea, ThemeColor? Line)
{
    public ThemeColor Deep => Sea with { R = (byte)(Sea.R * .9), G = (byte)(Sea.G * .92), B = (byte)(Sea.B * .95) };
}

public sealed class PanelPalette
{
    private readonly Dictionary<string, ThemeColor> _colors;
    private readonly Dictionary<string, ThemeColor> _apps;
    private readonly IReadOnlyList<ThemeColor>? _swatches;
    private IReadOnlyList<ThemeColor>? _derivedSwatches;
    private IReadOnlyList<PanelThemeGradient>? _clockGradients;

    internal PanelPalette(string id, Dictionary<string, ThemeColor> colors, Dictionary<string, ThemeColor> apps, PanelThemeEffectValues effects,
        IReadOnlyList<PanelThemeAdjustment> adjustments, PanelThemeClock? clock, IReadOnlyList<ThemeColor>? swatches,
        IReadOnlyDictionary<string, ThemeColor> writtenColors, IReadOnlyDictionary<string, ThemeColor> writtenApps)
    {
        Id = id; _colors = colors; _apps = apps; Effects = effects; Adjustments = adjustments; Clock = clock; _swatches = swatches;
        WrittenColors = writtenColors; WrittenApps = writtenApps;
        List<ThemeColor> plain = [Surface, .. effects.SurfaceGradient.Select(stop => stop.Over(Surface)), .. PanelThemes.TextureStops(effects, colors, Surface)];
        SurfaceStops = [.. plain, .. PanelThemes.DecoratedStops(effects, colors, Surface)];
        IsDark = plain.Average(stop => stop.Luminance) < .18;
    }

    public string Id { get; }

    public IReadOnlyDictionary<string, ThemeColor> Colors => _colors;
    public IReadOnlyDictionary<string, ThemeColor> Apps => _apps;
    public IReadOnlyDictionary<string, ThemeColor> WrittenColors { get; }
    public IReadOnlyDictionary<string, ThemeColor> WrittenApps { get; }
    public ThemeColor this[string key] => _colors[key];
    public ThemeColor Surface => _colors["surface"];
    public IReadOnlyList<ThemeColor> SurfaceStops { get; }
    public double ThumbRestOpacity => _thumbRest ??= PanelThemes.ThumbRestOpacity(this["scrollThumb"], SurfaceStops);
    private double? _thumbRest;
    public bool IsDark { get; }

    public PanelThemeEffectValues Effects { get; }
    public bool HasOverlay => Effects.SurfaceGradient.Count > 0 || Effects.Scanlines > 0 || Effects.Texture > 0 || Effects.Decor is not null || Effects.Glass > 0;
    public DaylightLook Look { get; init; }
    public bool IsNight => Look == DaylightLook.Night;
    public ThemeMotion Motion { get; init; } = ThemeMotion.Default;
    public IReadOnlyList<PanelThemeAdjustment> Adjustments { get; }

    public ThemeColor? AppDefault(ProviderId id) => _apps.TryGetValue(PanelThemes.AppKey(id), out var color) ? color : _apps.TryGetValue("other", out var other) ? other : null;
    public ThemeColor AppColor(ProviderId id) => Readable(AppDefault(id) ?? ThemeColor.Parse(AppPresets.ThemeColor(id)));
    public ThemeColor? WarningDefault => _apps.TryGetValue("warning", out var color) ? color : null;
    public ThemeColor? CriticalDefault => _apps.TryGetValue("critical", out var color) ? color : null;
    public ThemeColor WarningColor => Readable(WarningDefault ?? ThemeColor.Parse(AppPresets.WarningColor));

    public PanelThemeClock? Clock { get; }
    public ThemeColor ClockPreset(ClockColor color) => ClockColors.Swatches.Contains(color)
        ? Clock?.Palette?.TryGetValue(ClockColors.Key(color), out var hex) == true && ThemeColor.TryParse(hex, out var themed) ? themed : ThemeColor.Parse(ClockColors.Preset(color))
        : this["clock"];
    public IReadOnlyList<PanelThemeGradient> ClockGradients => _clockGradients ??= Clock?.Gradients is { Count: > 0 } own ? own
        : ClockColors.Gradients.Select(gradient => new PanelThemeGradient { Name = gradient.Name, Stops = [.. gradient.Stops] }).ToList();

    public IReadOnlyList<ThemeColor> Swatches => _swatches is { Count: > 0 } own ? own : _derivedSwatches ??= DeriveSwatches();
    public bool HasOwnSwatches => _swatches is { Count: > 0 };
    private static readonly string[] SwatchApps = ["claude", "codex", "antigravity", "commandcode", "opencode", "manual", "warning", "critical", "cursor"];
    private List<ThemeColor> DeriveSwatches()
    {
        var colors = SwatchApps.Select(key => _apps.TryGetValue(key, out var color) ? color : (ThemeColor?)null).OfType<ThemeColor>()
            .Concat(ClockColors.Swatches.Select(ClockPreset))
            .Concat(ClockGradients.SelectMany(gradient => gradient.Stops).Select(ThemeColor.Parse))
            .Concat(new[] { "accent", "liked", "equalizer", "textSecondary", "textPrimary" }.Select(key => this[key]))
            .Select(color => Readable(color.Over(Surface))).Distinct().Take(12).ToList();
        for (int i = 0; colors.Count < 12 && i < colors.Count * 2; i++)
        {
            var between = Readable(ThemeColor.Mix(colors[i % colors.Count], colors[(i + 1) % colors.Count], .5));
            if (!colors.Contains(between)) colors.Add(between);
        }
        return colors;
    }

    public ThemeColor Readable(ThemeColor color, double minimum = PanelThemes.GraphicContrast) => color.EnsureContrast(SurfaceStops, minimum);
}
