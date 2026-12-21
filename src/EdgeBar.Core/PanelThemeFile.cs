namespace EdgeBar.Core;

public sealed class PanelThemeFile
{
    public int FormatVersion { get; set; } = 1;
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string Description { get; set; } = "";
    public string DescriptionEn { get; set; } = "";
    public string Author { get; set; } = "";
    public string License { get; set; } = "";
    public string Homepage { get; set; } = "";
    public string Base { get; set; } = "";
    public Dictionary<string, string>? Colors { get; set; }
    public Dictionary<string, string>? Apps { get; set; }
    public PanelThemeEffects? Effects { get; set; }
    public PanelThemeClock? Clock { get; set; }
    public PanelThemeMotion? Motion { get; set; }
    public List<string>? Swatches { get; set; }
    public PanelThemeFile? Night { get; set; }
    public PanelThemeFile? Dusk { get; set; }
    public PanelThemeDaylight? Daylight { get; set; }
}

public sealed class PanelThemeDaylight
{
    public string Mode { get; set; } = "";
    public string Day { get; set; } = "";
    public string Night { get; set; } = "";
    public int? DuskMinutes { get; set; }
}

public sealed class PanelThemeClock
{
    public string Style { get; set; } = "";
    public string Color { get; set; } = "";
    public string Custom { get; set; } = "";
    public List<string>? Gradient { get; set; }
    public Dictionary<string, string>? Palette { get; set; }
    public List<PanelThemeGradient>? Gradients { get; set; }
}

public sealed class PanelThemeGradient
{
    public string Name { get; set; } = "";
    public string NameEn { get; set; } = "";
    public List<string> Stops { get; set; } = [];
    public string DisplayName => Loc.IsEnglish && NameEn.Length > 0 ? NameEn : Loc.ToChinese(Name);
}

public sealed class PanelThemeEffects
{
    public List<string>? SurfaceGradient { get; set; }
    public List<string>? RimGradient { get; set; }
    public double? RimWidth { get; set; }
    public double? ShadowBlur { get; set; }
    public double? ShadowDepth { get; set; }
    public double? ShadowOpacity { get; set; }
    public double? Scanlines { get; set; }
    public double? Pixel { get; set; }
    public double? Texture { get; set; }
    public double? Glass { get; set; }
    public PanelThemeDecor? Decor { get; set; }
}

public sealed class PanelThemeDecor
{
    public PanelThemeHorizon? Horizon { get; set; }
    public PanelThemeMotif? Caustics { get; set; }
    public PanelThemeMotif? Palm { get; set; }
}

public sealed class PanelThemeHorizon
{
    public double? At { get; set; }
    public string? Sea { get; set; }
    public string? Line { get; set; }
}

public sealed class PanelThemeMotif
{
    public string? Color { get; set; }
}
