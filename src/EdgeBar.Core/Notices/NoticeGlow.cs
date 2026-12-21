namespace EdgeBar.Core.Notices;

public static class NoticeGlow
{
    public const byte Bright = 48, Faint = 36;

    public const double LightDifference = .05, LightBlue = .012;

    // smoothly from no limit at all, so a surface of middle lightness gets no sudden step.
    private const double LimitFrom = .55, LimitFull = .85;

    public static readonly IReadOnlyList<(double Offset, double Share)> Stops = [(0, 1), (.55, .68), (.85, .26), (1, 0)];

    private static readonly string[] Inks = ["textTertiary", "textSecondary"];

    public static byte Center(ThemeColor color, PanelPalette palette)
    {
        color = color.WithAlpha(255);
        byte center = Faint;
        for (int alpha = Bright; alpha > Faint; alpha--)
        {
            var glow = color.WithAlpha((byte)alpha);
            var grounds = palette.SurfaceStops.Select(stop => glow.Over(stop)).ToList();
            if (Inks.All(ink => palette[ink].MinimumContrast(grounds) >= PanelThemes.TextContrast - .001)) { center = (byte)alpha; break; }
        }
        var surfaces = palette.SurfaceStops.Select(stop => stop.Over(ThemeColor.Black)).ToList();
        while (center > 0 && surfaces.Any(ground =>
        {
            var glow = color.WithAlpha(center).Over(ground);
            double share = Share(ground);
            return ThemeColor.Difference(glow, ground) * share > LightDifference || Bluer(glow, ground) * share > LightBlue;
        })) center--;
        return center;
    }

    public static double Bluer(ThemeColor color, ThemeColor than) => than.Oklab.B - color.Oklab.B;

    // How much of the light limits holds on this opaque surface: none on a dark one, all on a light one. A limit divided by it
    // is the limit there.
    public static double Share(ThemeColor surface)
    {
        double t = Math.Clamp((surface.Oklab.L - LimitFrom) / (LimitFull - LimitFrom), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
