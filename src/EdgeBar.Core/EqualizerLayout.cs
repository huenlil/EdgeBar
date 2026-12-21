namespace EdgeBar.Core;

public static class EqualizerLayout
{
    public static (double Left, double Top, double Width, double Height) Bar(int index, int count, double level, double width, double height, double barWidth, double pixelsPerDip, double middle = double.NaN)
    {
        double step = pixelsPerDip > 0 && double.IsFinite(pixelsPerDip) ? 2 * pixelsPerDip : 2;
        double Snap(double value) => double.IsFinite(value) ? Math.Round(value * step, MidpointRounding.AwayFromZero) / step : 0;
        double bar = Math.Max(0, barWidth), box = Math.Max(0, height);
        level = double.IsFinite(level) ? Math.Clamp(level, 0, 1) : 0;
        double tall = Snap(Math.Clamp(bar + level * Math.Max(0, box - bar), bar, Math.Max(bar, box)));
        double left = Snap(index * Math.Max(0, width - bar) / Math.Max(1, count - 1));
        return (left, double.IsFinite(middle) ? middle - tall / 2 : Snap(box / 2 - tall / 2), bar, tall);
    }
}
