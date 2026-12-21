namespace EdgeBar.Core;

public static class CompactColumn
{
    public const double MinimumWidth = 36, ReadingCap = 84;
    public const double RingGap = 6;

    public static double Width(double scale, IEnumerable<double> fixedParts, IEnumerable<double> readings)
    {
        double s = CompactMusicLayout.SafeScale(scale);
        double widest = Math.Max(MinimumWidth * s, fixedParts.Where(double.IsFinite).DefaultIfEmpty(0).Max());
        double reading = Math.Min(ReadingCap * s, readings.Where(double.IsFinite).DefaultIfEmpty(0).Max());
        return Math.Ceiling(Math.Max(widest, reading) - 1e-9);
    }

    public static IEnumerable<CompactReading> Readings(IReadOnlyList<CompactReading> readings)
    {
        var shown = CompactMonitor.Shown(readings);
        return readings.Where(reading => (shown & reading.Item) != 0);
    }

    public static (int PerLine, int Lines) Rings(int count, double size, double gap, double width)
    {
        if (count <= 0) return (0, 0);
        double step = Math.Max(1e-9, size + gap);
        int perLine = Math.Clamp((int)Math.Floor((Math.Max(0, width) + gap) / step + 1e-9), 1, count);
        return (perLine, (count + perLine - 1) / perLine);
    }

    public static (double[] Tops, double Length) Stack(IReadOnlyList<double> heights, double gap)
    {
        var tops = new double[heights.Count];
        double y = 0;
        for (int i = 0; i < heights.Count; i++)
        {
            if (i > 0) y += gap;
            tops[i] = y;
            y += double.IsFinite(heights[i]) ? Math.Max(0, heights[i]) : 0;
        }
        return (tops, y);
    }

    public static (double Top, double Travel) Place(double length, double room)
    {
        double l = double.IsFinite(length) ? Math.Max(0, length) : 0, r = double.IsFinite(room) ? Math.Max(0, room) : 0;
        return l <= r + 1e-9 ? ((r - l) / 2, 0) : (0, l - r);
    }
}
