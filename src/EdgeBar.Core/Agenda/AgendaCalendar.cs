namespace EdgeBar.Core.Agenda;

public enum AgendaLayout { Wide, Narrow, Short }

public static class AgendaCalendar
{
    public const double WorkWeekWidth = 34;
    public const double MonthWidth = 238 + WorkWeekWidth, CellHeight = 36, MinCellHeight = 30, MaxCellHeight = 50, WeekHeight = 46, MonthGap = 4, MonthHead = 24 + 4 + 18 + MonthGap;
    public const double WideHeight = MonthHead + 6 * MinCellHeight, NarrowHeight = 24 + 6 + WeekHeight + 6 + 40 + 34;
    public const double WideWidth = 540, FullWidth = 600, NarrowMonthWidth = 210 + WorkWeekWidth, Divider = 29, NarrowDivider = 21;

    public static AgendaLayout LayoutFor(double panelWidth, double height)
        => panelWidth >= WideWidth && height >= WideHeight ? AgendaLayout.Wide : height >= NarrowHeight ? AgendaLayout.Narrow : AgendaLayout.Short;

    public static (double Month, double Divider) WideColumns(double panelWidth)
    {
        double share = Math.Clamp((panelWidth - WideWidth) / (FullWidth - WideWidth), 0, 1);
        return (Math.Round(NarrowMonthWidth + share * (MonthWidth - NarrowMonthWidth)), Math.Round(NarrowDivider + share * (Divider - NarrowDivider)));
    }

    public static double CellHeightFor(double height) => Math.Clamp(Math.Floor((height - MonthHead) / 6), MinCellHeight, MaxCellHeight);

    public static DateOnly WeekStart(DateOnly day, AgendaWeekStart first = AgendaWeekStart.Monday)
        => day.AddDays(-(((int)day.DayOfWeek + (first == AgendaWeekStart.Sunday ? 0 : 6)) % 7));

    public static int WorkWeekOf(DateOnly day) => System.Globalization.ISOWeek.GetWeekOfYear(day.ToDateTime(TimeOnly.MinValue));

    public static int RowWorkWeek(DateOnly rowStart) => WorkWeekOf(rowStart.AddDays(3));

    public static IReadOnlyList<DayOfWeek> Weekdays(AgendaWeekStart first = AgendaWeekStart.Monday)
        => [.. Enumerable.Range(first == AgendaWeekStart.Sunday ? 0 : 1, 7).Select(day => (DayOfWeek)(day % 7))];

    public static DateOnly FirstShown(int year, int month, AgendaWeekStart first = AgendaWeekStart.Monday) => WeekStart(new DateOnly(year, month, 1), first);

    public static DateTime NewEventStart(DateOnly day, DateTime now)
    {
        var midnight = AgendaTime.Midnight(day);
        if (day != DateOnly.FromDateTime(now)) return midnight.AddHours(9);
        double minutes = Math.Ceiling(now.TimeOfDay.TotalMinutes / 30) * 30;
        return midnight.AddMinutes(Math.Min(minutes, 23 * 60));
    }

    public static readonly IReadOnlyList<int> EventLengths = [15, 30, 45, 60, 90, 120];
    public const int DefaultEventLength = 60;
    public static DateTime NewEventEnd(DateTime start, int minutes) => start.AddMinutes(EventLengths.Contains(minutes) ? minutes : DefaultEventLength);

    public const int DayStart = 8, DayHours = 10;
    public const double TimelineTop = 8, TimelineFoot = 18, MinHourHeight = 14, MaxHourHeight = 32;

    public static double HourHeightFor(double view)
        => view > 0 ? Math.Clamp(Math.Floor((view - TimelineTop - TimelineFoot) / DayHours), MinHourHeight, MaxHourHeight) : MaxHourHeight;

    public static double OpeningMinute(IEnumerable<AgendaSegment> segments)
    {
        var timed = segments.Where(segment => !segment.AllDay).ToList();
        var first = (timed.Where(segment => !segment.FromEarlier).Select(segment => (DateTime?)segment.Start).Min()) ?? timed.Select(segment => (DateTime?)segment.Start).Min();
        if (first is not { } start) return DayStart * 60;
        return Math.Clamp((start.Hour - 1) * 60, 0, (24 - DayHours) * 60);
    }
}
