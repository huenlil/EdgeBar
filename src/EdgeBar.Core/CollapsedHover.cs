namespace EdgeBar.Core;

public readonly record struct DipRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

public static class CollapsedHover
{
    public const double BridgeMaxGap = 10;
    public const double LinePadX = 8, LinePadBelow = 2;

    public static bool HasBridge(CompactStyle style, DipRect surface, double workTop) => surface.Y - BridgeTop(style, surface, workTop) <= BridgeMaxGap || style != CompactStyle.Capsule;

    public static DipRect Zone(CompactStyle style, DipRect surface, double workTop)
    {
        double padX = style == CompactStyle.Line ? LinePadX : 0, padBelow = style == CompactStyle.Line ? LinePadBelow : 0;
        double top = HasBridge(style, surface, workTop) ? Math.Min(BridgeTop(style, surface, workTop), surface.Y) : surface.Y;
        return new(surface.X - padX, top, surface.Width + padX * 2, surface.Bottom + padBelow - top);
    }

    public static int PartAt(IReadOnlyList<(double Start, double End)> parts, double along)
    {
        for (int i = 0; i < parts.Count; i++)
            if (i + 1 == parts.Count || along < (parts[i].End + parts[i + 1].Start) / 2) return i;
        return -1;
    }

    private static double BridgeTop(CompactStyle style, DipRect surface, double workTop)
        => style == CompactStyle.Capsule && double.IsFinite(workTop) && !(surface.Y < workTop - .5) ? Math.Max(0, workTop) : 0;
}
