namespace EdgeBar.Core;

[Flags] public enum ResizeEdges { None = 0, Left = 1, Right = 2, Bottom = 4, Top = 8 }

public static class ResizeGrips
{
    public const double PanelInner = 10, PanelOuter = 12, PanelCorner = 24;
    public const double CompactInner = 14, CompactOuter = 14;
    public const double Room = 14;

    public const double TopReach = 32, TopDepth = 12;

    public static ResizeEdges Panel(double x, double y, DipRect panel, double header)
    {
        if (panel.Width <= 0 || panel.Height <= 0) return ResizeEdges.None;
        if (Contains(PanelTop(panel), x, y)) return ResizeEdges.Top;
        if (y < panel.Y + header) return ResizeEdges.None;
        if (x < panel.X - PanelOuter || x > panel.Right + PanelOuter || y > panel.Bottom + PanelOuter) return ResizeEdges.None;
        double inner = Math.Min(PanelInner, panel.Width / 4), corner = Math.Min(PanelCorner, panel.Width / 3);
        bool left = x <= panel.X + inner, right = x >= panel.Right - inner, bottom = y >= panel.Bottom - inner;
        if (y >= panel.Bottom - corner)
        {
            if (x <= panel.X + corner && (left || bottom)) return ResizeEdges.Bottom | ResizeEdges.Left;
            if (x >= panel.Right - corner && (right || bottom)) return ResizeEdges.Bottom | ResizeEdges.Right;
        }
        var edges = ResizeEdges.None;
        if (left) edges |= ResizeEdges.Left; else if (right) edges |= ResizeEdges.Right;
        if (bottom) edges |= ResizeEdges.Bottom;
        return edges;
    }

    public static DipRect PanelTop(DipRect panel) => new(panel.X + panel.Width / 2 - TopReach, panel.Y, 2 * TopReach, TopDepth);

    private static bool Contains(DipRect r, double x, double y) => x >= r.X && x <= r.Right && y >= r.Y && y <= r.Bottom;

    public static IEnumerable<DipRect> PanelStrips(DipRect panel, double header)
    {
        double top = panel.Y + header, height = panel.Bottom + PanelOuter - top;
        if (height <= 0 || panel.Width <= 0) yield break;
        yield return PanelTop(panel);
        double inner = Math.Min(PanelInner, panel.Width / 4);
        yield return new DipRect(panel.X - PanelOuter, top, PanelOuter + inner, height);
        yield return new DipRect(panel.Right - inner, top, PanelOuter + inner, height);
        yield return new DipRect(panel.X - PanelOuter, panel.Bottom - inner, panel.Width + 2 * PanelOuter, PanelOuter + inner);
    }

    public static DipRect PanelArea(DipRect panel) => new(panel.X - PanelOuter, panel.Y, panel.Width + 2 * PanelOuter, panel.Height + PanelOuter);

    public static ResizeEdges Compact(double x, double y, DipRect surface, bool line)
    {
        if (surface.Width <= 0) return ResizeEdges.None;
        var zone = CompactZone(surface, line, ResizeEdges.Left);
        if (y < zone.Y || y > zone.Bottom) return ResizeEdges.None;
        if (x >= zone.X && x <= zone.Right) return ResizeEdges.Left;
        zone = CompactZone(surface, line, ResizeEdges.Right);
        return x >= zone.X && x <= zone.Right ? ResizeEdges.Right : ResizeEdges.None;
    }

    public static DipRect CompactZone(DipRect surface, bool line, ResizeEdges end)
    {
        double inner = Math.Min(CompactInner, surface.Width / 5);
        double top = surface.Y - (line ? 6 : 3), bottom = surface.Bottom + (line ? 10 : 5);
        double left = end == ResizeEdges.Left ? surface.X - CompactOuter : surface.Right - inner;
        return new DipRect(left, top, CompactOuter + inner, bottom - top);
    }
}
