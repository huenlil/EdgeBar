namespace EdgeBar.Core;

public static partial class PanelThemes
{
    private static ClockColor? ParseClockColor(string name) => name.Trim().ToLowerInvariant() switch
    {
        "default" or "white" => ClockColor.White, "amber" => ClockColor.Amber, "cyan" => ClockColor.Cyan, "pink" => ClockColor.Pink, "lime" => ClockColor.Lime,
        "custom" => ClockColor.Custom, "gradient" => ClockColor.Gradient, "cover" => ClockColor.Cover, _ => null
    };
    private static string ClockColorKey(ClockColor color) => color == ClockColor.White ? "default" : ClockColors.Key(color);

    public static void ApplyMatching(PanelPalette palette, AppSettings settings, PanelPalette? previous = null)
    {
        foreach (var app in settings.Apps) { app.ThemeColor = ""; app.WarningColor = ""; app.CriticalColor = ""; }
        if (previous is not null) CarryGradient(previous, palette, settings);
        ApplyClock(palette, settings);
    }

    public static bool CarryGradient(PanelPalette previous, PanelPalette next, AppSettings settings)
    {
        var current = settings.ClockGradient.Select(ThemeColor.Opaque).ToList();
        int preset = previous.ClockGradients.ToList().FindIndex(gradient => gradient.Stops.SequenceEqual(current, StringComparer.OrdinalIgnoreCase));
        if (preset < 0) return false;
        var stops = next.ClockGradients[Math.Min(preset, next.ClockGradients.Count - 1)].Stops;
        if (stops.SequenceEqual(current, StringComparer.OrdinalIgnoreCase)) return false;
        settings.ClockGradient = [.. stops];
        return true;
    }

    public static void ApplyClock(PanelPalette palette, AppSettings settings)
    {
        if (palette.Clock is not { } clock) return;
        if (ClockStyles.TryParse(clock.Style, out var style)) settings.ClockStyle = style;
        var chosen = ParseClockColor(clock.Color);
        if (chosen is { } color) settings.ClockColor = color;
        if (chosen == ClockColor.Custom && clock.Custom.Length > 0) settings.ClockCustomColor = clock.Custom;
        if (chosen == ClockColor.Gradient && clock.Gradient is { Count: 3 } stops) settings.ClockGradient = [.. stops];
    }
}
