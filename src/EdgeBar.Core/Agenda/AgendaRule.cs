using System.Globalization;

namespace EdgeBar.Core.Agenda;

public enum AgendaFrequency { Daily, Weekly, Monthly, Yearly }

public sealed record AgendaRule
{
    public required string Text { get; init; }
    public required AgendaFrequency Frequency { get; init; }
    public int Interval { get; init; } = 1;
    public IReadOnlyList<(int Nth, DayOfWeek Day)> Days { get; init; } = [];
    public IReadOnlyList<int> MonthDays { get; init; } = [];
    public IReadOnlyList<int> Months { get; init; } = [];
    public IReadOnlyList<int> Positions { get; init; } = [];
    public DayOfWeek WeekStart { get; init; } = DayOfWeek.Monday;

    private static readonly string[] Codes = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];
    private static readonly string[] Allowed = ["FREQ", "INTERVAL", "COUNT", "UNTIL", "BYDAY", "BYMONTHDAY", "BYMONTH", "BYSETPOS", "WKST"];

    public static string Code(DayOfWeek day) => Codes[(int)day];

    public static (AgendaRule Rule, string? Until, int? Count)? Parse(string value)
    {
        var parts = new List<(string Key, string Value)>();
        foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) return null;
            var key = part[..eq].Trim().ToUpperInvariant();
            if (!Allowed.Contains(key) || parts.Any(each => each.Key == key)) return null;
            parts.Add((key, part[(eq + 1)..].Trim().ToUpperInvariant()));
        }
        string? Get(string key) => parts.Find(each => each.Key == key).Value;
        AgendaFrequency frequency;
        switch (Get("FREQ"))
        {
            case "DAILY": frequency = AgendaFrequency.Daily; break;
            case "WEEKLY": frequency = AgendaFrequency.Weekly; break;
            case "MONTHLY": frequency = AgendaFrequency.Monthly; break;
            case "YEARLY": frequency = AgendaFrequency.Yearly; break;
            default: return null;
        }
        int interval = 1;
        if (Get("INTERVAL") is { } intervalText && (!int.TryParse(intervalText, NumberStyles.None, CultureInfo.InvariantCulture, out interval) || interval < 1)) return null;
        int? count = null;
        if (Get("COUNT") is { } countText)
        {
            if (!int.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture, out var counted) || counted < 1) return null;
            count = counted;
        }
        var until = Get("UNTIL");
        if (until is not null && count is not null) return null;

        var days = new List<(int, DayOfWeek)>();
        foreach (var item in List(Get("BYDAY")))
        {
            int code = item.Length < 2 ? -1 : Array.IndexOf(Codes, item[^2..]);
            if (code < 0) return null;
            int nth = 0;
            if (item.Length > 2 && (!int.TryParse(item[..^2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out nth) || nth == 0 || Math.Abs(nth) > 53)) return null;
            if (nth != 0 && frequency is AgendaFrequency.Daily or AgendaFrequency.Weekly) return null;
            days.Add((nth, (DayOfWeek)code));
        }
        if (Numbers(Get("BYMONTHDAY"), 31, signed: true) is not { } monthDays || Numbers(Get("BYMONTH"), 12, signed: false) is not { } months
            || Numbers(Get("BYSETPOS"), 366, signed: true) is not { } positions) return null;
        if (monthDays.Count > 0 && frequency == AgendaFrequency.Weekly) return null;
        if (positions.Count > 0 && days.Count == 0 && monthDays.Count == 0 && months.Count == 0) return null;
        var weekStart = DayOfWeek.Monday;
        if (Get("WKST") is { } start)
        {
            int code = Array.IndexOf(Codes, start);
            if (code < 0) return null;
            weekStart = (DayOfWeek)code;
        }
        var text = string.Join(';', parts.Where(each => each.Key is not ("UNTIL" or "COUNT")).Select(each => each.Key + "=" + each.Value));
        var rule = new AgendaRule
        {
            Text = text, Frequency = frequency, Interval = interval, Days = days, MonthDays = monthDays, Months = months, Positions = positions, WeekStart = weekStart
        };
        return (rule, until, count);
    }

    private static string[] List(string? value) => value is null ? [] : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static List<int>? Numbers(string? value, int largest, bool signed)
    {
        var list = new List<int>();
        foreach (var item in List(value))
        {
            if (!int.TryParse(item, signed ? NumberStyles.AllowLeadingSign : NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || number == 0 || Math.Abs(number) > largest || !signed && number < 0) return null;
            list.Add(number);
        }
        return list;
    }

    public bool Matches(DateOnly first, DateOnly day)
    {
        if (day <= first) return day == first;
        if (!InStep(first, day)) return false;
        if (Positions.Count == 0) return InSet(first, day);
        var (from, to) = Period(day);
        var set = new List<DateOnly>();
        for (var each = from; each <= to; each = each.AddDays(1)) if (InSet(first, each)) set.Add(each);
        int index = set.IndexOf(day);
        if (index < 0) return false;
        return Positions.Any(position => position > 0 ? position == index + 1 : set.Count + position == index);
    }

    private bool InStep(DateOnly first, DateOnly day)
    {
        if (Interval == 1) return true;
        long steps = Frequency switch
        {
            AgendaFrequency.Daily => day.DayNumber - first.DayNumber,
            AgendaFrequency.Weekly => (WeekOf(day).DayNumber - WeekOf(first).DayNumber) / 7,
            AgendaFrequency.Monthly => day.Year * 12L + day.Month - (first.Year * 12L + first.Month),
            _ => day.Year - first.Year
        };
        return steps % Interval == 0;
    }

    private DateOnly WeekOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek - (int)WeekStart + 7) % 7));

    private (DateOnly From, DateOnly To) Period(DateOnly day) => Frequency switch
    {
        AgendaFrequency.Daily => (day, day),
        AgendaFrequency.Weekly => (WeekOf(day), WeekOf(day).AddDays(6)),
        AgendaFrequency.Monthly => (new DateOnly(day.Year, day.Month, 1), new DateOnly(day.Year, day.Month, DateTime.DaysInMonth(day.Year, day.Month))),
        _ => (new DateOnly(day.Year, 1, 1), new DateOnly(day.Year, 12, 31))
    };

    private bool InSet(DateOnly first, DateOnly day)
    {
        if (Months.Count > 0 && !Months.Contains(day.Month)) return false;
        switch (Frequency)
        {
            case AgendaFrequency.Daily:
                return (MonthDays.Count == 0 || IsMonthDay(day)) && (Days.Count == 0 || Days.Any(each => each.Day == day.DayOfWeek));
            case AgendaFrequency.Weekly:
                return Days.Count == 0 ? day.DayOfWeek == first.DayOfWeek : Days.Any(each => each.Day == day.DayOfWeek);
            case AgendaFrequency.Monthly:
                if (MonthDays.Count > 0) return IsMonthDay(day) && (Days.Count == 0 || IsWeekday(day, inYear: false));
                return Days.Count > 0 ? IsWeekday(day, inYear: false) : day.Day == first.Day;
            default:
                if (MonthDays.Count > 0) return IsMonthDay(day) && (Days.Count == 0 || IsWeekday(day, inYear: Months.Count == 0));
                if (Days.Count > 0) return IsWeekday(day, inYear: Months.Count == 0);
                return Months.Count > 0 ? day.Day == first.Day : day.Month == first.Month && day.Day == first.Day;
        }
    }

    private bool IsMonthDay(DateOnly day)
    {
        int length = DateTime.DaysInMonth(day.Year, day.Month);
        return MonthDays.Any(each => (each > 0 ? each : length + 1 + each) == day.Day);
    }

    private bool IsWeekday(DateOnly day, bool inYear)
    {
        int index, length;
        if (inYear) { index = day.DayOfYear; length = DateTime.IsLeapYear(day.Year) ? 366 : 365; }
        else { index = day.Day; length = DateTime.DaysInMonth(day.Year, day.Month); }
        int fromStart = (index - 1) / 7 + 1, fromEnd = (length - index) / 7 + 1;
        return Days.Any(each => each.Day == day.DayOfWeek && (each.Nth == 0 || (each.Nth > 0 ? each.Nth == fromStart : -each.Nth == fromEnd)));
    }

    public DateOnly? CountedUntil(DateOnly first, int count)
    {
        var last = first.AddYears(200);
        int seen = 0;
        for (var day = first; day <= last; day = day.AddDays(1))
            if (Matches(first, day) && ++seen == count) return day;
        return null;
    }
}
