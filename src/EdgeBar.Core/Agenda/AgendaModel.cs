using System.Globalization;
using System.Text.Json.Nodes;
using EdgeBar.Core.Notices;

namespace EdgeBar.Core.Agenda;

public enum AgendaView { Events, Todos, Note }

public sealed record AgendaReveal(DateOnly Day, AgendaView View, string? ItemId = null, object? From = null);

public sealed record AgendaSource
{
    public required string NoticeId { get; init; }
    public string AppKey { get; init; } = "";
    public string AppName { get; init; } = "";
    public string? Sender { get; init; }
    public string? Icon { get; init; }
    internal JsonObject? Extra { get; init; }

    public static AgendaSource From(Notice notice) => new()
    {
        NoticeId = notice.Id, AppKey = notice.AppKey, AppName = notice.AppName.Trim(),
        Sender = string.IsNullOrWhiteSpace(notice.Title) ? null : notice.Title.Trim(), Icon = notice.IconRef
    };
}

public enum AgendaRepeat { None, Daily, Weekdays, Weekly, Monthly, Yearly }

public sealed record AgendaEvent
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required DateTime Start { get; init; }
    public required DateTime End { get; init; }
    public bool AllDay { get; init; }
    public string? Detail { get; init; }
    public AgendaSource? Source { get; init; }
    public DateTime Created { get; init; }
    public AgendaRepeat Repeat { get; init; }
    public DateOnly? Until { get; init; }
    public IReadOnlyList<DateOnly> Skipped { get; init; } = [];
    public AgendaRule? Rule { get; init; }
    public IReadOnlyList<AgendaChange> Changes { get; init; } = [];
    public int? Remind { get; init; }
    internal JsonObject? Extra { get; init; }

    public DateTime? RemindAt => Remind is { } minutes ? Start.AddMinutes(-minutes) : null;

    public DateOnly FirstDay => DateOnly.FromDateTime(Start);
    public DateOnly LastDay => AllDay ? DateOnly.FromDateTime(End) : DateOnly.FromDateTime(End.TimeOfDay == TimeSpan.Zero ? End.AddDays(-1) : End);
    public int DayCount => LastDay.DayNumber - FirstDay.DayNumber + 1;
    public bool Covers(DateOnly day) => day >= FirstDay && day <= LastDay;

    public bool Repeats => Repeat != AgendaRepeat.None || Rule is not null;

    public bool Occurs(DateOnly day)
    {
        if (!Repeats) return day == FirstDay;
        if (day < FirstDay || Until is { } until && day > until || Skipped.Contains(day)) return false;
        if (day == FirstDay) return true;
        if (Rule is { } rule) return rule.Matches(FirstDay, day);
        return Repeat switch
        {
            AgendaRepeat.Daily => true,
            AgendaRepeat.Weekdays => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
            AgendaRepeat.Weekly => day.DayOfWeek == FirstDay.DayOfWeek,
            AgendaRepeat.Monthly => day.Day == FirstDay.Day,
            AgendaRepeat.Yearly => day.Month == FirstDay.Month && day.Day == FirstDay.Day,
            _ => false
        };
    }

    public AgendaEvent Occurrence(DateOnly day)
    {
        if (Changes.Count > 0 && Change(day) is { } change)
            return this with { Title = change.Title, Detail = change.Detail, Start = change.Start, End = change.End, AllDay = change.AllDay, Remind = change.Remind };
        int days = day.DayNumber - FirstDay.DayNumber;
        return days == 0 ? this : this with { Start = Start.AddDays(days), End = End.AddDays(days) };
    }

    private AgendaChange? Change(DateOnly day)
    {
        foreach (var change in Changes) if (change.Day == day) return change;
        return null;
    }

    public IEnumerable<AgendaEvent> Occurrences(DateOnly first, DateOnly last)
    {
        if (!Repeats)
        {
            if (FirstDay <= last && LastDay >= first) yield return this;
            yield break;
        }
        var from = first.AddDays(-(DayCount - 1));
        if (from < FirstDay) from = FirstDay;
        var to = Until is { } until && last > until ? until : last;
        if (Changes.Count == 0)
        {
            for (var day = from; day <= to; day = day.AddDays(1))
                if (Occurs(day)) yield return Occurrence(day);
            yield break;
        }
        var times = new List<AgendaEvent>();
        for (var day = from; day <= to; day = day.AddDays(1))
            if (Change(day) is null && Occurs(day)) times.Add(Occurrence(day));
        foreach (var change in Changes)
            if (Occurs(change.Day) && Occurrence(change.Day) is var time && time.FirstDay <= last && time.LastDay >= first) times.Add(time);
        foreach (var time in times.OrderBy(each => each.Start)) yield return time;
    }

    public DateOnly? DueDay(DateOnly day)
    {
        if (Occurs(day) && (Change(day) is not { } change || DateOnly.FromDateTime(change.Start) == day)) return day;
        foreach (var each in Changes) if (DateOnly.FromDateTime(each.Start) == day && Occurs(each.Day)) return each.Day;
        return null;
    }

    public bool OccursBefore(DateOnly day)
    {
        for (var at = FirstDay; at < day; at = at.AddDays(1)) if (Occurs(at)) return true;
        return false;
    }
}

public sealed record AgendaChange
{
    public required DateOnly Day { get; init; }
    public required string Title { get; init; }
    public string? Detail { get; init; }
    public required DateTime Start { get; init; }
    public required DateTime End { get; init; }
    public bool AllDay { get; init; }
    public int? Remind { get; init; }
}

public sealed record AgendaTodo
{
    public required string Id { get; init; }
    public required string Text { get; init; }
    public DateOnly? Day { get; init; }
    public bool Done { get; init; }
    public DateTime? DoneAt { get; init; }
    public AgendaSource? Source { get; init; }
    public DateTime Created { get; init; }
    internal JsonObject? Extra { get; init; }

    public DateOnly? DoneDay => Done && DoneAt is { } at ? DateOnly.FromDateTime(at) : null;
}

public sealed record AgendaPicture(string Key, string Type, int Length, int? Line = null, double? Width = null, int? Column = null)
{
    public static string KeyOf(ReadOnlySpan<byte> bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..32].ToLowerInvariant();
    public static AgendaPicture Of(string type, byte[] bytes) => new(KeyOf(bytes), type, bytes.Length);
}

public sealed record AgendaNote(string Text, IReadOnlyList<AgendaPicture> Pictures)
{
    public bool Blank => string.IsNullOrWhiteSpace(Text) && Pictures.Count == 0;
    public static bool Same(AgendaNote? a, AgendaNote? b)
        => a is null || b is null ? a is null && b is null : a.Text == b.Text && a.Pictures.SequenceEqual(b.Pictures);
}

public sealed class AgendaData
{
    public List<AgendaEvent> Events { get; init; } = [];
    public List<AgendaTodo> Todos { get; init; } = [];
    public Dictionary<DateOnly, string> Notes { get; init; } = [];
    public Dictionary<DateOnly, IReadOnlyList<AgendaPicture>> NotePictures { get; init; } = [];
    public Dictionary<string, byte[]> PictureBytes { get; init; } = new(StringComparer.Ordinal);

    public AgendaNote? Note(DateOnly day)
    {
        var text = Notes.GetValueOrDefault(day) ?? "";
        var pictures = NotePictures.GetValueOrDefault(day) ?? [];
        return string.IsNullOrWhiteSpace(text) && pictures.Count == 0 ? null : new AgendaNote(text, pictures);
    }

    public bool HasNote(DateOnly day) => Notes.ContainsKey(day) || NotePictures.ContainsKey(day);
    public DateTime? RemindedTo { get; init; }
    internal JsonObject? Extra { get; init; }
}

public static class AgendaTime
{
    public const string MinuteFormat = "yyyy-MM-dd'T'HH:mm", SecondFormat = "yyyy-MM-dd'T'HH:mm:ss", DayFormat = "yyyy-MM-dd";
    public static DateTime Minute(DateTime time) => new(time.Year, time.Month, time.Day, time.Hour, time.Minute, 0, DateTimeKind.Unspecified);
    public static DateTime Second(DateTime time) => new(time.Year, time.Month, time.Day, time.Hour, time.Minute, time.Second, DateTimeKind.Unspecified);
    public static DateTime Midnight(DateOnly day) => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
    public static string Text(DateTime time) => time.ToString(time.Second == 0 ? MinuteFormat : SecondFormat, CultureInfo.InvariantCulture);
    public static string Text(DateOnly day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);
    public static DateTime? Parse(string? text)
    {
        if (text is null) return null;
        if (DateTime.TryParseExact(text, [MinuteFormat, SecondFormat, DayFormat], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            return DateTime.SpecifyKind(time, DateTimeKind.Unspecified);
        return null;
    }
    public static DateOnly? ParseDay(string? text)
        => text is not null && DateOnly.TryParseExact(text, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
}
