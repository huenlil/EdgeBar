namespace EdgeBar.Core;

public sealed class IndicatorPeek
{
    public bool Active { get; private set; }
    public bool Resting { get; private set; }
    public bool Begin()
    {
        if (Active || Resting) return false;
        Active = true; return true;
    }
    public bool End()
    {
        if (!Active) return false;
        Active = false; Resting = true; return true;
    }
    public void Observe(bool overIndicator)
    {
        if (Resting && !overIndicator) Resting = false;
    }
    public void Reset() { Active = false; Resting = false; }
}

public static class IndicatorCapsule
{
    public static DipRect Place(DipRect line, ScreenEdge edge, double width, double height, double gap, DipRect work)
    {
        if (!(work.Width > 0) || !(work.Height > 0) || !double.IsFinite(work.X) || !double.IsFinite(work.Y)) return new(0, 0, 0, 0);
        double w = Math.Min(Size(width), work.Width), h = Math.Min(Size(height), work.Height);
        double g = double.IsFinite(gap) ? Math.Clamp(gap, 0, CollapsedHover.BridgeMaxGap) : 0;
        double cx = Finite(line.X + line.Width / 2, work.X + work.Width / 2), cy = Finite(line.Y + line.Height / 2, work.Y + work.Height / 2);
        return edge switch
        {
            ScreenEdge.Bottom => new(work.X + Along(cx - work.X, w, work.Width), Math.Max(work.Y, work.Bottom - g - h), w, h),
            ScreenEdge.Left => new(Math.Min(work.X + g, work.Right - w), work.Y + Along(cy - work.Y, h, work.Height), w, h),
            ScreenEdge.Right => new(Math.Max(work.X, work.Right - g - w), work.Y + Along(cy - work.Y, h, work.Height), w, h),
            _ => new(work.X + Along(cx - work.X, w, work.Width), Math.Min(work.Y + g, work.Bottom - h), w, h)
        };
    }

    public static double Along(double centre, double size, double span)
    {
        double free = double.IsFinite(span) && double.IsFinite(size) ? Math.Max(0, span - size) : 0;
        return double.IsFinite(centre) && double.IsFinite(size) ? Math.Clamp(centre - size / 2, 0, free) : free / 2;
    }

    public static DipRect LineReach(EdgeFrame frame, DipRect line) => frame.ToScreen(CollapsedHover.Zone(CompactStyle.Line, line, 0));

    public static DipRect Holds(DipRect line, DipRect capsule)
    {
        if (!(line.Width > 0) || !(line.Height > 0)) return capsule;
        double left = Math.Min(line.X, capsule.X), top = Math.Min(line.Y, capsule.Y);
        return new(left, top, Math.Max(line.Right, capsule.Right) - left, Math.Max(line.Bottom, capsule.Bottom) - top);
    }

    private static double Size(double value) => double.IsFinite(value) ? Math.Max(0, value) : 0;
    private static double Finite(double value, double fallback) => double.IsFinite(value) ? value : fallback;
}
