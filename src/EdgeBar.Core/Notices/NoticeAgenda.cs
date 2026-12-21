using EdgeBar.Core.Agenda;

namespace EdgeBar.Core.Notices;

public enum NoticeAgendaKind { None, Times, Code, Text }

public sealed record NoticeAgendaTime(NoticeMoment Moment, bool FromReminder)
{
    public string Detail => FromReminder ? Loc.S("noticeagenda.from_the_reminder") : NoticeMoments.Detail(Moment);

    public string DetailFor(int eventMinutes)
    {
        if (FromReminder || Moment.AllDay || Moment.End is not null) return Detail;
        string where = Moment.InTitle ? Loc.S("noticeagenda.from_the_title") : Loc.S("noticeagenda.from_the_body");
        string length = AgendaText.Length(AgendaCalendar.EventLengths.Contains(eventMinutes) ? eventMinutes : AgendaCalendar.DefaultEventLength);
        return where + Loc.S("noticeagenda.assumed", length);
    }
}

public sealed record NoticeAgendaRead(NoticeAgendaKind Kind, IReadOnlyList<NoticeAgendaTime> Times)
{
    public static readonly NoticeAgendaRead None = new(NoticeAgendaKind.None, []);
}

public sealed record NoticeEventText(string Title, string? Body, bool Confirm);

public static class NoticeAgenda
{
    public const int TitleUnits = 80;
    private static readonly TimeSpan StartGrace = TimeSpan.FromMinutes(10);

    public static NoticeAgendaRead Read(Notice notice, TimeZoneInfo zone, bool findTimes = true)
    {
        if (notice.Call) return NoticeAgendaRead.None;
        if (notice.Timing is { } timing && (timing.Native || timing.Kind is NoticeTimeKind.Alarm or NoticeTimeKind.Stopwatch or NoticeTimeKind.Countdown)) return NoticeAgendaRead.None;
        if (VerificationCode.Find(notice.Title, notice.Body) is not null) return new(NoticeAgendaKind.Code, []);
        if (!findTimes) return TodoText(notice).Length > 0 ? new(NoticeAgendaKind.Text, []) : NoticeAgendaRead.None;
        var times = new List<NoticeAgendaTime>();
        if (Reminder(notice.Timing, zone) is { } reminded) times.Add(new(reminded, true));
        foreach (var moment in NoticeMoments.Find(notice.Title, notice.Body, notice.CreatedAt == default ? notice.ReceivedAt : notice.CreatedAt, zone))
        {
            if (times.Count >= NoticeMoments.MaxCount) break;
            if (!times.Any(time => Same(time.Moment, moment))) times.Add(new(moment, false));
        }
        if (times.Count > 0) return new(NoticeAgendaKind.Times, times);
        return TodoText(notice).Length > 0 ? new(NoticeAgendaKind.Text, []) : NoticeAgendaRead.None;
    }

    public static NoticeAgendaRead Open(NoticeAgendaRead read, DateTime now)
    {
        if (read.Kind != NoticeAgendaKind.Times) return read;
        var open = read.Times.Where(time => !Over(time.Moment, now)).ToList();
        if (open.Count == read.Times.Count) return read;
        return open.Count > 0 ? new(NoticeAgendaKind.Times, open) : new(NoticeAgendaKind.Text, []);
    }

    public static bool Over(NoticeMoment moment, DateTime now)
    {
        if (moment.AllDay) return (moment.End ?? moment.Start).Date < now.Date;
        return (moment.End ?? moment.Start + StartGrace) <= now;
    }

    public static IReadOnlyList<NoticeAgendaTime> NotAdded(IReadOnlyList<NoticeAgendaTime> times, AgendaFromNotice added)
    {
        if (added.Events.Count + added.Todos.Count >= times.Count) return [];
        return times.Where(time => Added(time.Moment, added) is null).ToList();
    }

    public static AgendaEvent? Added(NoticeMoment moment, AgendaFromNotice added)
        => added.Events.FirstOrDefault(item => item.AllDay == moment.AllDay && item.Start == AgendaTime.Minute(moment.Start));

    public static (AgendaEvent? Event, AgendaTodo? Todo) Latest(AgendaFromNotice added)
    {
        var item = added.Events.LastOrDefault(); var todo = added.Todos.LastOrDefault();
        if (item is not null && (todo is null || item.Created >= todo.Created)) return (item, null);
        return (null, todo);
    }

    public static NoticeEventText EventText(Notice notice, NoticeAgendaTime? time)
    {
        string title = notice.Title ?? "", body = notice.Body ?? "";
        if (IsMail(notice))
        {
            int line = body.IndexOf('\n');
            string subject = Line(line < 0 ? body : body[..line]), rest = line < 0 ? "" : body[(line + 1)..].Trim();
            if (subject.Length > 0) return new(AgendaStrip.Clip(subject, TitleUnits), rest.Length > 0 ? rest : null, false);
        }
        bool chat = NoticeGlyphs.App(notice.AppKey, notice.AppName, notice.Origin) == NoticeGlyph.Chat;
        if (!chat && Line(title).Length > 0) return new(AgendaStrip.Clip(Line(title), TitleUnits), body.Trim().Length > 0 ? body.Trim() : null, false);
        if (body.Trim().Length == 0) return new(Line(title).Length > 0 ? AgendaStrip.Clip(Line(title), TitleUnits) : Line(notice.AppName), null, false);
        if (time is { FromReminder: false, Moment: { InTitle: false, Length: > 0 } moment } && moment.Index + moment.Length <= body.Length)
            return Sentence(body, moment.Index, moment.Length);
        return Untitled(body);
    }

    public static NoticeEventText Untitled(string text)
    {
        string whole = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (AgendaStrip.Units(whole) <= TitleUnits) return new(whole, null, false);
        return new(AgendaStrip.Clip(whole, TitleUnits), text.Trim(), true);
    }

    public static NoticeEventText Sentence(string text, int index, int length)
    {
        int start = index;
        while (start > 0 && !EndsSentence(text, start - 1)) start--;
        int end = index + length;
        while (end < text.Length && !EndsSentence(text, end)) end++;
        if (end < text.Length && text[end] != '\n') end++;
        string sentence = text[start..end];
        int from = index - start, to = from + length;
        int clauseStart = from;
        while (clauseStart > 0 && !PartsClause(sentence[clauseStart - 1])) clauseStart--;
        int clauseEnd = to;
        while (clauseEnd < sentence.Length && !PartsClause(sentence[clauseEnd])) clauseEnd++;
        if (clauseEnd < sentence.Length) clauseEnd++;
        string rest = sentence[..clauseStart] + sentence[clauseEnd..];
        bool alone = Bare(sentence[clauseStart..clauseEnd]) == Bare(sentence[from..to]) && Bare(rest).Length > 0;
        string title = (alone ? rest : sentence).Trim().Trim('，', ',', '；', ';', '：', ':', ' ').TrimEnd('。', '.').Trim();
        title = string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        string before = text[..start].TrimEnd(), after = text[end..].TrimStart();
        string between = text[before.Length..start] + text[end..(text.Length - after.Length)];
        string gap = before.Length == 0 || after.Length == 0 ? "" : between.Contains('\n') ? "\n" : AgendaStrip.Units(before[^1].ToString()) == 2 ? "" : " ";
        string body = (before + gap + after).Trim();
        return new(title, body.Length > 0 ? body : null, AgendaStrip.Units(title) > TitleUnits);
    }

    private static bool EndsSentence(string text, int at) => text[at] switch
    {
        '\n' or '。' or '！' or '？' or '!' or '?' or '｡' => true,
        '.' => at + 1 >= text.Length || char.IsWhiteSpace(text[at + 1]),
        _ => false
    };

    private static bool PartsClause(char c) => c is '，' or ',' or '；' or ';' or '：' or ':';

    private static string Bare(string text) => new(text.Where(char.IsLetterOrDigit).ToArray());

    public static string TodoText(Notice notice)
    {
        string body = Line(notice.Body);
        if (IsMail(notice) && body.Length > 0) return body;
        bool chat = NoticeGlyphs.App(notice.AppKey, notice.AppName, notice.Origin) == NoticeGlyph.Chat;
        string title = Line(notice.Title);
        if (!chat && title.Length > 0) return title;
        return body.Length > 0 ? body : title;
    }

    private static bool IsMail(Notice notice) => notice.Origin == NoticeOrigin.Internal && notice.Timing?.Kind == NoticeTimeKind.Mail;

    private static NoticeMoment? Reminder(NoticeTiming? timing, TimeZoneInfo zone)
    {
        if (timing is not { Kind: NoticeTimeKind.Event, StartsAt: { } starts }) return null;
        var start = AgendaTime.Minute(TimeZoneInfo.ConvertTime(starts, zone).DateTime);
        DateTime? end = timing.EndsAt is { } ends && AgendaTime.Minute(TimeZoneInfo.ConvertTime(ends, zone).DateTime) is var local && local > start ? local : null;
        if (start.TimeOfDay == TimeSpan.Zero && end is { } last && last.TimeOfDay == TimeSpan.Zero)
            return new NoticeMoment(start, last.AddDays(-1) is var final && final > start ? final : null, true, false, 0, 0, "");
        return new NoticeMoment(start, end, false, false, 0, 0, "");
    }

    private static bool Same(NoticeMoment a, NoticeMoment b) => a.AllDay == b.AllDay && AgendaTime.Minute(a.Start) == AgendaTime.Minute(b.Start);

    private static string Line(string? text) => NoticeText.Summary(text ?? "");
}
