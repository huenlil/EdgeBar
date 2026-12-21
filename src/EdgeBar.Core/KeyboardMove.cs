namespace EdgeBar.Core;

public static class KeyboardMove
{
    public const double Step = 24;

    public static (double Along, double Down) Delta(int arrow, CompactStyle style, ScreenEdge edge)
    {
        double x = arrow switch { 0 => -Step, 1 => Step, _ => 0 }, y = arrow switch { 2 => -Step, 3 => Step, _ => 0 };
        if (style == CompactStyle.Capsule) return (x, y);
        return edge is ScreenEdge.Left or ScreenEdge.Right ? (y, 0) : (x, 0);
    }

    // The value one step on from where it is, kept within its limits and in whole DIPs. A value already past a limit (a smaller
    public static double Next(double current, double delta, double min, double max)
    {
        max = Math.Max(min, max);
        double from = double.IsFinite(current) ? Math.Clamp(current, min, max) : (min + max) / 2;
        return Math.Round(Math.Clamp(from + delta, min, max));
    }
}
