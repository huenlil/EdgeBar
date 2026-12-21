using System.Globalization;
using EdgeBar.Core.Notices;

namespace EdgeBar.Core.Agenda;

public sealed record AgendaReminder(AgendaEvent Event, DateTime At);

public static class AgendaReminders
{
    public const int Largest = 28 * 24 * 60;
    public const int DefaultTimed = 15, DefaultAllDay = -9 * 60;
    public static int Default(bool allDay) => allDay ? DefaultAllDay : DefaultTimed;
    public static readonly IReadOnlyList<int> SnoozeChoices = [5, 10, 15, 30];
    public const int DefaultSnooze = 5;
    public static int SnoozeMinutes(int minutes) => SnoozeChoices.Contains(minutes) ? minutes : DefaultSnooze;
    public static string SnoozeText(int minutes)
    {
        int shown = SnoozeMinutes(minutes);
        return Loc.S("agendareminders.remind_in_min", shown);
    }

    public static readonly IReadOnlyList<int> TimedChoices = [0, 5, 10, 15, 30, 60, 24 * 60];
    public static readonly IReadOnlyList<int> AllDayChoices = [-9 * 60, 24 * 60 - 9 * 60, 2 * 24 * 60 - 9 * 60, 7 * 24 * 60 - 9 * 60];
    public static IReadOnlyList<int> Choices(bool allDay) => allDay ? AllDayChoices : TimedChoices;

    public static int? Normalize(int? remind, bool allDay) => remind is { } minutes && minutes <= Largest && minutes >= (allDay ? -(24 * 60 - 1) : 0) ? minutes : null;

    public enum Unit { Minutes, Hours, Days }
    public static int? Custom(int amount, Unit unit, bool allDay)
    {
        if (amount < 0) return null;
        long minutes = allDay ? (long)amount * 24 * 60 - 9 * 60 : unit switch { Unit.Hours => amount * 60L, Unit.Days => amount * 24L * 60, _ => amount };
        return minutes > Largest ? null : Normalize((int)minutes, allDay);
    }

    public static (int Amount, Unit Unit)? Parts(int remind, bool allDay)
    {
        if (allDay) return (remind + 9 * 60) % (24 * 60) == 0 && remind >= -9 * 60 ? ((remind + 9 * 60) / (24 * 60), Unit.Days) : null;
        if (remind < 0) return null;
        if (remind > 0 && remind % (24 * 60) == 0) return (remind / (24 * 60), Unit.Days);
        if (remind > 0 && remind % 60 == 0) return (remind / 60, Unit.Hours);
        return (remind, Unit.Minutes);
    }

    public static int? Switched(int? remind, bool allDay) => remind is null ? null : Default(allDay);
    public static int? Switched(int? remind, bool allDay, AppSettings settings) => remind is null ? null : settings.AgendaRemind(allDay);

    public static string Text(int? remind, bool allDay)
    {
        if (remind is not { } minutes) return Loc.S("agendareminders.no_reminder");
        if (allDay)
        {
            int days = minutes <= 0 ? 0 : (minutes + 24 * 60 - 1) / (24 * 60);
            int ofDay = days * 24 * 60 - minutes;
            string clock = string.Create(CultureInfo.InvariantCulture, $"{ofDay / 60:00}:{ofDay % 60:00}");
            return days switch
            {
                0 => Loc.S("agendareminders.on_the_day_at", clock),
                1 => Loc.S("agendareminders.the_day_before_at", clock),
                7 => Loc.S("agendareminders.1_week_before_at", clock),
                _ => Loc.S("agendareminders.days_before_at", days, clock)
            };
        }
        if (minutes == 0) return Loc.S("agendareminders.at_start");
        var (amount, unit) = Parts(minutes, false)!.Value;
        return unit switch
        {
            Unit.Days => Loc.T($"提前 {amount} 天", $"{Loc.Count(amount, "day", "days")} before"),
            Unit.Hours => Loc.T($"提前 {amount} 小时", $"{Loc.Count(amount, "hour", "hours")} before"),
            _ => Loc.T($"提前 {amount} 分钟", $"{Loc.Count(amount, "minute", "minutes")} before")
        };
    }

    public static List<AgendaReminder> Due(IEnumerable<AgendaEvent> events, DateTime after, DateTime upTo)
    {
        var due = new List<AgendaReminder>();
        if (upTo <= after) return due;
        foreach (var item in events)
            if (item.Remind is { } minutes) due.AddRange(InRange(item, minutes, after, upTo));
        due.Sort((a, b) => a.At.CompareTo(b.At));
        return due;
    }

    public static DateTime? Next(IEnumerable<AgendaEvent> events, DateTime after)
    {
        DateTime? next = null;
        var limit = after.AddDays(Largest / (24 * 60) + 1);
        foreach (var item in events)
            if (item.Remind is { } minutes && InRange(item, minutes, after, next ?? limit).FirstOrDefault() is { } due) next = due.At;
        return next;
    }

    private static IEnumerable<AgendaReminder> InRange(AgendaEvent item, int minutes, DateTime after, DateTime upTo)
    {
        long at = item.Start.Ticks - (long)minutes * TimeSpan.TicksPerMinute;
        if (!item.Repeats)
        {
            if (at > after.Ticks && at <= upTo.Ticks) yield return new(item, new DateTime(at, item.Start.Kind));
            yield break;
        }
        if (item.Changes.Count > 0)
        {
            var changed = item.Changes.Where(change => item.Occurs(change.Day)).Select(change => item.Occurrence(change.Day))
                .Where(time => time.RemindAt is { } due && due > after && due <= upTo).Select(time => new AgendaReminder(time, time.RemindAt!.Value)).OrderBy(each => each.At).ToList();
            int next = 0;
            foreach (var due in InRange(item with { Changes = [] , Skipped = [.. item.Skipped, .. item.Changes.Select(change => change.Day)] }, minutes, after, upTo))
            {
                while (next < changed.Count && changed[next].At <= due.At) yield return changed[next++];
                yield return due with { Event = due.Event with { Skipped = item.Skipped, Changes = item.Changes } };
            }
            while (next < changed.Count) yield return changed[next++];
            yield break;
        }
        if (at > upTo.Ticks) yield break;

        int first = at > after.Ticks ? 0 : (int)((after.Ticks - at) / TimeSpan.TicksPerDay) + 1;
        var firstDay = item.FirstDay;
        int last = Math.Min((int)((upTo.Ticks - at) / TimeSpan.TicksPerDay), (item.Until ?? DateOnly.MaxValue).DayNumber - firstDay.DayNumber);
        for (int offset = first; offset <= last; offset++)
        {
            var day = firstDay.AddDays(offset);
            if (item.Occurs(day)) yield return new(item.Occurrence(day), new DateTime(at + offset * TimeSpan.TicksPerDay, item.Start.Kind));
        }
    }

    public static string AppKey { get; } = NoticeKeys.Internal("agenda");
    public const string OpenAction = "edgebar:agenda-open", SnoozeAction = "edgebar:agenda-snooze";
    public const string IconRef = "glyph:calendar";

    public static bool Owns(Notice notice) => notice.Origin == NoticeOrigin.Internal && notice.AppKey == AppKey;

    public static string InstanceKey(AgendaEvent time) => "agenda:" + time.Id + ":" + time.Start.ToString("yyyyMMdd'T'HHmm", CultureInfo.InvariantCulture);

    public static (string Id, DateTime Start)? Parse(string instanceKey)
    {
        if (!instanceKey.StartsWith("agenda:", StringComparison.Ordinal)) return null;
        int split = instanceKey.LastIndexOf(':');
        if (split <= 7) return null;
        if (!DateTime.TryParseExact(instanceKey[(split + 1)..], "yyyyMMdd'T'HHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)) return null;
        return (instanceKey[7..split], DateTime.SpecifyKind(start, DateTimeKind.Unspecified));
    }

    public static AgendaEvent? Find(AgendaEvent? item, DateTime start)
    {
        if (item is null) return null;
        var day = DateOnly.FromDateTime(start);
        foreach (var time in item.Occurrences(day, day)) if (time.Start == start) return time;
        return null;
    }

    public static NoticeInput Notice(AgendaEvent time, DateTime now, bool missed, TimeZoneInfo zone, int snoozeMinutes = DefaultSnooze)
    {
        string body = time.Detail ?? (time.Source is { } source ? AgendaText.Source(source) : "");
        return new NoticeInput
        {
            Origin = NoticeOrigin.Internal, AppKey = AppKey, AppName = Loc.S("common.planner"), IconRef = IconRef,
            InstanceKey = InstanceKey(time), Title = time.Title, Body = body, Context = AgendaText.When(time, DateOnly.FromDateTime(now)),
            CreatedAt = Offset(now, zone), Category = NoticeCategory.Message, Level = NoticeLevel.Persistent, Missed = missed,
            Timing = time.AllDay ? null : new NoticeTiming
            {
                Kind = NoticeTimeKind.Event, StartsAt = Offset(time.Start, zone), EndsAt = Offset(time.End, zone),
                RemindAt = time.RemindAt is { } at ? Offset(at, zone) : null
            },
            Actions = [new(OpenAction, Loc.S("agendareminders.view_event"), NoticeActionKind.Reply, Primary: true), new(SnoozeAction, SnoozeText(snoozeMinutes))]
        };
    }

    public static DateTimeOffset Offset(DateTime wall, TimeZoneInfo zone)
    {
        var time = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(time)) time = time.AddHours(1);
        return new DateTimeOffset(time, zone.GetUtcOffset(time));
    }
}
