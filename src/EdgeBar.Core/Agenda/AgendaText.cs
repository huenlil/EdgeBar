using System.Globalization;

namespace EdgeBar.Core.Agenda;

public static class AgendaText
{
    private static readonly string[] ChineseWeekdays = ["周日", "周一", "周二", "周三", "周四", "周五", "周六"];
    private static readonly string[] EnglishWeekdays = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
    private static readonly string[] EnglishMonths = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
    private static readonly string[] EnglishMonthNames = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    public static string Weekday(DayOfWeek day) => Loc.T(ChineseWeekdays[(int)day], EnglishWeekdays[(int)day]);

    public static string WorkWeek(DateOnly day) => $"WW{AgendaCalendar.WorkWeekOf(day):00}";

    public static string RowWorkWeek(DateOnly rowStart) => $"WW{AgendaCalendar.RowWorkWeek(rowStart):00}";

    public static string WorkWeekDay(DateOnly day)
    {
        int dow = day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek;
        return $"WW{AgendaCalendar.WorkWeekOf(day):00}.{dow}";
    }

    public static string Month(int year, int month) => Loc.T($"{year}年{month}月", $"{EnglishMonthNames[month - 1]} {year}");

    public static string Date(DateOnly day, int? yearOf = null) => Date(day, yearOf is { } shown && shown != day.Year);
    private static string Date(DateOnly day, bool year)
        => Loc.T(year ? $"{day.Year}年{day.Month}月{day.Day}日" : $"{day.Month}月{day.Day}日",
            year ? $"{EnglishMonths[day.Month - 1]} {day.Day}, {day.Year}" : $"{EnglishMonths[day.Month - 1]} {day.Day}");

    public static string DayTitle(DateOnly day, DateOnly today)
        => Loc.S("agendatext.text", Date(day, today.Year), Weekday(day.DayOfWeek));

    public static string? Relative(DateOnly day, DateOnly today)
    {
        int days = day.DayNumber - today.DayNumber;
        return days switch
        {
            0 => Loc.S("common.today"),
            1 => Loc.S("agendatext.tomorrow"),
            2 => Loc.S("agendatext.in_2_days"),
            -1 => Loc.S("agendatext.yesterday"),
            -2 => Loc.S("agendatext.2_days_ago"),
            > 2 and <= 30 => Loc.S("agendatext.in_days", days),
            < -2 and >= -30 => Loc.S("agendatext.days_ago", -days),
            _ => null
        };
    }

    public static string Clock(DateTime time, DateOnly day)
        => time == AgendaTime.Midnight(day.AddDays(1)) ? "24:00" : time.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    public static string Length(TimeSpan span)
    {
        long minutes = Math.Max(1, (long)Math.Ceiling(span.TotalMinutes - 1e-9));
        if (minutes < 60) return Loc.T($"{minutes} 分钟", Loc.Count(minutes, "minute", "minutes"));
        long hours = minutes / 60;
        return Loc.T($"{hours} 小时", Loc.Count(hours, "hour", "hours"));
    }

    public static string? Status(AgendaSegment segment, DateTime now)
    {
        var parts = new List<string>();
        var today = DateOnly.FromDateTime(now);
        if (segment.Day == today && !segment.AllDay)
        {
            var item = segment.Event;
            parts.Add(AgendaQuery.Phase(item, now) switch
            {
                AgendaPhase.Past => Loc.S("agendatext.ended"),
                AgendaPhase.Ongoing when item.LastDay == today => Loc.S("agendatext.in_progress_left", Length(item.End - now)),
                AgendaPhase.Ongoing => Loc.S("common.in_progress"),
                _ => Loc.S("agendastrip.in", Length(item.Start - now))
            });
        }
        if (segment.MultiDay) parts.Add(Span(segment, today));
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    public static string Times(AgendaSegment segment) => $"{Clock(segment.Start, segment.Day)}–{Clock(segment.End, segment.Day)}";

    public static string? Left(AgendaSegment segment, DateTime now)
    {
        var item = segment.Event;
        var today = DateOnly.FromDateTime(now);
        if (segment.AllDay || segment.Day != today || item.LastDay != today || AgendaQuery.Phase(item, now) != AgendaPhase.Ongoing) return null;
        return Loc.S("agendastrip.left", Length(item.End - now));
    }

    public static string DayOf(AgendaSegment segment) => Loc.S("agendatext.day_of", segment.DayIndex, segment.DayCount);

    private static string Span(AgendaSegment segment, DateOnly today)
    {
        var item = segment.Event;
        bool isToday = segment.Day == today;
        if (!item.AllDay && segment.DayCount == 2 && !segment.AllDay)
        {
            if (segment.FromEarlier)
            {
                var from = Clock(item.Start, item.FirstDay);
                return isToday ? Loc.S("agendatext.started_yesterday_at", from) : Loc.S("agendatext.started_the_day_before_at", from);
            }
            var to = Clock(item.End, item.LastDay);
            return isToday ? Loc.S("agendatext.until_tomorrow_at", to) : Loc.S("agendatext.until_the_next_day_at", to);
        }
        return $"{DayOf(segment)} · {Range(item)}";
    }

    public static string Range(AgendaEvent item)
    {
        bool year = item.FirstDay.Year != item.LastDay.Year;
        if (item.AllDay) return $"{Date(item.FirstDay, year)} – {Date(item.LastDay, year)}";
        return $"{Date(item.FirstDay, year)} {Clock(item.Start, item.FirstDay)} – {Date(item.LastDay, year)} {Clock(item.End, item.LastDay)}";
    }

    public static string When(AgendaEvent time, DateOnly today)
    {
        string Day(DateOnly day) => day.DayNumber - today.DayNumber is 0 or 1 ? Relative(day, today)! : DayTitle(day, today);
        if (time.AllDay) return time.DayCount > 1 ? $"{Day(time.FirstDay)} – {Day(time.LastDay)}" : $"{Day(time.FirstDay)} {Loc.T("全天", "all day")}";
        var from = Clock(time.Start, time.FirstDay);
        if (time.DayCount == 1) return $"{Day(time.FirstDay)} {from}–{Clock(time.End, time.FirstDay)}";
        var endDay = DateOnly.FromDateTime(time.End);
        return $"{Day(time.FirstDay)} {from} – {Date(endDay, today.Year)} {Clock(time.End, endDay)}";
    }

    public static string Repeat(AgendaRepeat repeat, DateOnly first) => repeat switch
    {
        AgendaRepeat.Daily => Loc.S("agendatext.daily"),
        AgendaRepeat.Weekdays => Loc.S("agendatext.every_weekday"),
        AgendaRepeat.Weekly => Loc.S("agendatext.weekly_on", Weekday(first.DayOfWeek)),
        AgendaRepeat.Monthly => Loc.S("agendatext.monthly_on_day", first.Day),
        AgendaRepeat.Yearly => Loc.S("agendatext.yearly_on", Date(first, false)),
        _ => Loc.S("agendatext.does_not_repeat")
    };

    public static string? Repeat(AgendaEvent item) => item.Rule is { } rule ? Rule(rule, item.FirstDay) : item.Repeats ? Repeat(item.Repeat, item.FirstDay) : null;

    public static string Rule(AgendaRule rule, DateOnly first)
    {
        string custom = Loc.S("agendatext.custom_repeat");
        bool plainDays = rule.Days.All(each => each.Nth == 0);
        var days = rule.Days.Select(each => each.Day).Distinct().OrderBy(day => ((int)day + 6) % 7).ToList();
        switch (rule.Frequency)
        {
            case AgendaFrequency.Daily:
                if (rule.MonthDays.Count > 0 || rule.Months.Count > 0 || rule.Positions.Count > 0) return custom;
                if (days.Count == 0) return Every(rule.Interval, AgendaFrequency.Daily, null);
                return rule.Interval == 1 ? Loc.S("agendatext.weekly_on", Weekdays(days)) : custom;
            case AgendaFrequency.Weekly:
                if (rule.Months.Count > 0 || rule.Positions.Count > 0) return custom;
                return Every(rule.Interval, AgendaFrequency.Weekly, Weekdays(days.Count == 0 ? [first.DayOfWeek] : days));
            case AgendaFrequency.Monthly:
                if (rule.Months.Count > 0) return custom;
                return InMonth(rule, first, days, plainDays) is { } inMonth ? Every(rule.Interval, AgendaFrequency.Monthly, inMonth) : custom;
            default:
                if (rule.Months.Count == 0)
                    return rule.Days.Count == 0 && rule.MonthDays.Count == 0 && rule.Positions.Count == 0
                        ? Every(rule.Interval, AgendaFrequency.Yearly, Loc.T(" " + Date(first, false), Date(first, false))) : custom;
                var months = string.Join(Loc.S("common.text_4"), rule.Months.Order().Select(month => Loc.T($"{month}月", EnglishMonths[month - 1])));
                if (InMonth(rule, first, days, plainDays) is not { } day) return custom;
                return Every(rule.Interval, AgendaFrequency.Yearly, Loc.T(" " + months + day.Replace(" ", ""), $"{day} of {months}"));
        }
    }

    private static string? InMonth(AgendaRule rule, DateOnly first, List<DayOfWeek> days, bool plainDays)
    {
        bool workdays = days.Count == 5 && !days.Contains(DayOfWeek.Saturday) && !days.Contains(DayOfWeek.Sunday);
        if (rule.Positions.Count > 0)
        {
            if (rule.MonthDays.Count > 0 || !plainDays || rule.Positions.Count != 1 || !(workdays || days.Count == 1)) return null;
            return Ordinal(rule.Positions[0]) + (workdays ? Loc.S("agendatext.weekday") : Weekday(days[0]));
        }
        if (rule.MonthDays.Count > 0)
        {
            if (rule.Days.Count > 0) return null;
            var numbered = rule.MonthDays.Where(day => day > 0).Order().ToList();
            var fromEnd = rule.MonthDays.Where(day => day < 0).OrderDescending().Select(day => day == -1 ? Loc.S("agendatext.the_last_day") : Loc.S("agendatext.day_from_the_end", -day));
            var parts = new List<string>();
            if (numbered.Count > 0) parts.Add(Loc.T($" {string.Join("、", numbered)} 日", "day " + string.Join(", ", numbered)));
            parts.AddRange(fromEnd);
            return string.Join(Loc.S("common.text_4"), parts);
        }
        if (rule.Days.Count == 0) return Loc.S("agendatext.day", first.Day);
        if (plainDays) return Loc.S("agendatext.every", Weekdays(days));
        if (rule.Days.Any(each => each.Nth == 0)) return null;
        return string.Join(Loc.S("common.text_4"), rule.Days.Select(each => Ordinal(each.Nth) + Weekday(each.Day)));
    }

    private static string Every(int interval, AgendaFrequency unit, string? what)
    {
        string zh = interval == 1
            ? unit switch { AgendaFrequency.Daily => "每天", AgendaFrequency.Weekly => "每周", AgendaFrequency.Monthly => "每月", _ => "每年" }
            : "每" + (interval == 2 ? "两" : $" {interval} ") + unit switch { AgendaFrequency.Daily => "天", AgendaFrequency.Weekly => "周", AgendaFrequency.Monthly => "个月", _ => "年" };
        string en = interval == 1
            ? unit switch { AgendaFrequency.Daily => "Daily", AgendaFrequency.Weekly => "Weekly", AgendaFrequency.Monthly => "Monthly", _ => "Yearly" }
            : $"Every {interval} " + unit switch { AgendaFrequency.Daily => "days", AgendaFrequency.Weekly => "weeks", AgendaFrequency.Monthly => "months", _ => "years" };
        if (what is null) return Loc.T(zh, en);
        if (unit == AgendaFrequency.Weekly && interval == 1) return Loc.T("每" + what, en + " on " + what);
        return Loc.T(interval == 1 ? zh + what : zh + "的" + what, en + " on " + what);
    }

    private static string Weekdays(IReadOnlyList<DayOfWeek> days)
        => Loc.T(string.Join("、", days.Select((day, index) => index == 0 ? Weekday(day) : Weekday(day)[1..])), string.Join(", ", days.Select(Weekday)));

    private static string Ordinal(int nth)
    {
        string[] chinese = ["", "一", "二", "三", "四", "五"];
        string zh = nth switch
        {
            > 0 and <= 5 => $"第{chinese[nth]}个",
            > 5 => $"第 {nth} 个",
            -1 => "最后一个",
            >= -5 => $"倒数第{chinese[-nth]}个",
            _ => $"倒数第 {-nth} 个"
        };
        string en = nth switch
        {
            -1 => "the last ",
            < -1 => $"the {EnglishOrdinal(-nth)} to last ",
            _ => $"the {EnglishOrdinal(nth)} "
        };
        return Loc.T(zh, en);
    }

    private static string EnglishOrdinal(int n) => n + (n % 100 is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    public static string TodoDay(DateOnly? day, DateOnly today) => day switch
    {
        null => Loc.S("common.anytime"),
        { } d when d == today => Loc.S("common.today"),
        { } d when d == today.AddDays(1) => Loc.S("agendatext.tomorrow"),
        { } d => DayTitle(d, today)
    };

    public static string TodoDayFull(DateOnly? day, DateOnly today)
    {
        if (day is not { } d) return Loc.S("common.anytime");
        int days = d.DayNumber - today.DayNumber;
        return days is >= -1 and <= 2 ? DayTitle(d, today) + " · " + Relative(d, today) : DayTitle(d, today);
    }

    public static string Length(int minutes)
    {
        if (minutes < 60) return Loc.T($"{minutes} 分钟", Loc.Count(minutes, "minute", "minutes"));
        string hours = (minutes / 60.0).ToString("0.#", CultureInfo.InvariantCulture);
        return Loc.T($"{hours} 小时", minutes == 60 ? "1 hour" : hours + " hours");
    }

    public static string Source(AgendaSource source)
    {
        var app = source.AppName.Length > 0 ? source.AppName : Loc.S("common.notice");
        return source.Sender is { Length: > 0 } sender ? $"{app} · {sender}" : app;
    }
}
