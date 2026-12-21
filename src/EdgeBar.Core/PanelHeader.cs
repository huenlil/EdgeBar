namespace EdgeBar.Core;

public sealed record PanelHeader(double Row, double Height, double Side, double SwitchHeight, double ButtonHeight, double SwitchTop,
    double RightMargin, double SettingsHeight)
{
    public double ContentSide { get; init; } = Side;

    public const double PanelRadius = 24;
    public const double SwitchRadius = 8, SwitchPadding = 2, ButtonRadius = SwitchRadius - SwitchPadding;
    public const double CornerClear = PanelRadius - SwitchRadius;
    public const double SettingsWidth = 28, SettingsRadius = 6, GearSize = 16, GearInset = (SettingsWidth - GearSize) / 2;

    public static PanelHeader For(double row, double side)
    {
        row = double.IsFinite(row) ? Math.Max(0, Math.Round(row)) : 0;
        side = double.IsFinite(side) ? Math.Round(side) : 0;
        double height = row - row % 2, inset = Math.Max(side, CornerClear);
        double switchHeight = height >= 36 ? 28 : 24;
        return new(row, height, inset, switchHeight, switchHeight - 2 * SwitchPadding, Math.Max(0, (height - switchHeight) / 2),
            inset - GearInset, height >= 32 ? 24 : 20);
    }

    public static PanelHeader Music(MusicMetrics metrics) => For(metrics.Toolbar + metrics.Top, metrics.Side);

    public static double ToolbarFor(double panelHeight) => panelHeight < 150 ? 28 : panelHeight >= 290 ? 40 : 36;
    public static PanelHeader ForPanel(double height) => For(ToolbarFor(height), height < 170 ? 14 : 20);

    public PanelHeader WithControlsOf(PanelHeader shared) => shared with { Row = Row, ContentSide = ContentSide };

    public static double CornerGap(double radius, double x, double y, double r)
    {
        double cx = x + r, cy = y + r;
        if (cx >= radius && cy >= radius) return Math.Min(x, y);
        if (cx >= radius) return y;
        if (cy >= radius) return x;
        return radius - Math.Sqrt((radius - cx) * (radius - cx) + (radius - cy) * (radius - cy)) - r;
    }
}
