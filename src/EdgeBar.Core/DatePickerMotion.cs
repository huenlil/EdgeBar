namespace EdgeBar.Core;

public readonly record struct DatePickerTiming(int Glide, int Band, int Leave, int Arrive, int Message, int Enable, int Dissolve)
{
    private const int Short = 240;

    public static readonly DatePickerTiming Fixed = new(Glide: (int)(Eased.Seconds * 750), Band: Short, Leave: 144, Arrive: (int)(Eased.Seconds * 1000),
        Message: Short, Enable: (int)(Eased.Hover * 1000), Dissolve: Short);

    public int ArriveDelay => (int)Math.Round(Leave * DatePickerMotion.HandOver);
    public int MonthLength => ArriveDelay + Arrive;
}

public enum MarkerMove
{
    Stay,
    Glide,
    Appear,
    Hide
}

public enum BandPart { None, Full, Leading, Trailing }

public readonly record struct MonthSlideFrame(double OutX, double OutOpacity, double InX, double InOpacity, bool Done);

public static class DatePickerMotion
{
    public const int Columns = 7, Rows = 6, Cells = Columns * Rows;
    public const double Travel = 16;
    public const double HandOver = .75;

    public static DateTime FirstShown(DateTime month)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        return first.AddDays(-(((int)first.DayOfWeek + 6) % 7));
    }

    public static int CellOf(DateTime month, DateTime day)
    {
        double offset = (day.Date - FirstShown(month)).TotalDays;
        return offset is >= 0 and < Cells ? (int)offset : -1;
    }

    public static int Column(int cell) => cell % Columns;
    public static int Row(int cell) => cell / Columns;

    public static int Direction(DateTime from, DateTime to) => Math.Sign(to.Year * 12 + to.Month - (from.Year * 12 + from.Month));

    public static MarkerMove Plan(int from, int to, bool sameMonth)
    {
        if (to < 0) return MarkerMove.Hide;
        if (from < 0 || !sameMonth) return MarkerMove.Appear;
        return from == to ? MarkerMove.Stay : MarkerMove.Glide;
    }

    public static BandPart Band(DateTime day, DateTime start, DateTime end)
    {
        day = day.Date; start = start.Date; end = end.Date;
        if (start >= end || day < start || day > end) return BandPart.None;
        return day == start ? BandPart.Leading : day == end ? BandPart.Trailing : BandPart.Full;
    }

    public static bool ShowsError(DateTime start, DateTime end) => start.Date > end.Date;

    public static MonthSlideFrame Slide(double elapsed, int direction, DatePickerTiming timing)
    {
        double sign = direction < 0 ? -1 : 1;
        double leaving = Curves.Follow(elapsed / Math.Max(1, timing.Leave));
        double arriving = Curves.Follow((elapsed - timing.ArriveDelay) / Math.Max(1, timing.Arrive));
        return new(-sign * Travel * leaving, 1 - leaving, sign * Travel * (1 - arriving), arriving, elapsed >= timing.MonthLength);
    }
}
