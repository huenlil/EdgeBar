namespace EdgeBar.Core;

public enum PowerGauge { Pill, Round, Chamfer, Blocks }

public enum PowerCurve { Smooth, Wave, Sharp, Steps, Fine }

public sealed record PowerLook(PowerGauge Gauge, PowerCurve Curve, string Normal, string Charge, string Saver, string Draw)
{
    public static readonly IReadOnlyList<string> Roles = ["cpu", "efficiency", "memory", "gpu", "warning", "critical"];
    public static readonly IReadOnlyList<string> Tokens = ["accent", "liked", "equalizer", "clock", "textPrimary", "textTertiary"];
    public IEnumerable<string> References => new[] { Normal, Charge, Saver, Draw }.Distinct();
}

public static class PowerLooks
{
    public static readonly PowerLook Default = new(PowerGauge.Pill, PowerCurve.Smooth, "textPrimary", "accent", "accent", "cpu");

    public static readonly PowerLook HighContrast = new(PowerGauge.Pill, PowerCurve.Fine, "textPrimary", "textPrimary", "textPrimary", "textPrimary");

    private static readonly Dictionary<string, PowerLook> Table = new(StringComparer.OrdinalIgnoreCase)
    {
        [PanelThemes.Dark] = Default,
        [PanelThemes.Light] = Default,
        ["cyberpunk-edgerunners"] = new(PowerGauge.Chamfer, PowerCurve.Sharp, "accent", "textPrimary", "accent", "cpu"),
        [PanelThemes.IslandHoliday] = new(PowerGauge.Round, PowerCurve.Wave, "textPrimary", "equalizer", "equalizer", "cpu"),
        [PanelThemes.IslandHoliday2] = new(PowerGauge.Round, PowerCurve.Wave, "textPrimary", "equalizer", "equalizer", "cpu"),
        [PanelThemes.LiquidGlass] = new(PowerGauge.Round, PowerCurve.Wave, "textPrimary", "accent", "equalizer", "cpu"),
        [PanelThemes.PixelBlocks] = new(PowerGauge.Blocks, PowerCurve.Steps, "textPrimary", "equalizer", "equalizer", "cpu"),
    };

    public static IReadOnlyCollection<string> Ids => Table.Keys;

    public static PowerLook For(PanelPalette palette, bool highContrast = false)
    {
        if (highContrast) return HighContrast;
        string id = palette.Id;
        foreach (var suffix in new[] { "-night", "-dusk", "-day" })
            if (id.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { id = id[..^suffix.Length]; break; }
        if (Table.TryGetValue(id, out var known)) return known;
        if (palette.Effects.Pixel > 0) return Table[PanelThemes.PixelBlocks];
        if (palette.Effects.Glass > 0) return Table[PanelThemes.LiquidGlass];
        return Default;
    }
}
