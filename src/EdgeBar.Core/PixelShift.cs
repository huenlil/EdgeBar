namespace EdgeBar.Core;

public readonly record struct ShiftRange(int Before, int After, int Toward, int Away)
{
    public int Columns => Before + After + 1;
    public int Rows => Toward + Away + 1;
    public int Places => Columns * Rows;
    public (int X, int Y) Clamp((int X, int Y) place) => (Math.Clamp(place.X, -Before, After), Math.Clamp(place.Y, -Toward, Away));
}

public static class PixelShift
{
    public static readonly TimeSpan StepEvery = TimeSpan.FromMinutes(2);
    public const double Reach = 2;

    public static ShiftRange Range(CompactStyle style, DipRect surface, double along, double depth, double pixelsPerDip, double overhang = 0, double past = 0)
    {
        double scale = double.IsFinite(pixelsPerDip) && pixelsPerDip > 0 ? pixelsPerDip : 1;
        int reach = Math.Max(1, Room(Reach, scale));
        int before = Math.Min(reach, Room(surface.X, scale)), after = Math.Min(reach, Room(along - surface.Right - past, scale));
        if (style == CompactStyle.Notch) return new(before, after, 0, 0);
        int near = Room(surface.Y, scale), far = Room(depth - surface.Bottom, scale);
        if (near == 0 || far == 0) return new(before, after, 0, 0);
        int across = style == CompactStyle.Line ? Math.Max(reach, Pixels(surface.Height * scale)) : reach;
        return new(before, after, Math.Min(across, Room(surface.Y - overhang, scale)), Math.Min(across, far));
    }

    public static DipRect HoverZone(DipRect zone, DipRect surface, double along, double shiftX, double shiftY)
    {
        double top = zone.Y < surface.Y ? zone.Y - shiftY : zone.Y;
        double left = surface.X < .5 ? Math.Min(zone.X, zone.X - shiftX) : zone.X;
        double right = surface.Right > along - .5 ? Math.Max(zone.Right, zone.Right - shiftX) : zone.Right;
        return new(left, top, right - left, zone.Bottom - top);
    }

    public static (int X, int Y) At(ShiftRange range, DateTimeOffset now)
    {
        int places = range.Places;
        if (places <= 1) return (0, 0);
        long turn = 2L * places - 2, step = now.UtcTicks / StepEvery.Ticks % turn;
        int index = (int)(step < places ? step : turn - step);
        int row = index / range.Columns, column = index % range.Columns;
        if (row % 2 == 1) column = range.Columns - 1 - column;
        return (column - range.Before, row - range.Toward);
    }

    public static TimeSpan NextIn(DateTimeOffset now) => TimeSpan.FromTicks(StepEvery.Ticks - now.UtcTicks % StepEvery.Ticks);

    private static int Room(double dip, double scale) => double.IsFinite(dip) ? (int)Math.Clamp(Math.Floor(dip * scale + 1e-6), 0, 100_000) : 0;
    private static int Pixels(double pixels) => double.IsFinite(pixels) ? (int)Math.Clamp(Math.Round(pixels, MidpointRounding.AwayFromZero), 0, 100_000) : 0;
}
