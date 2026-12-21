using System.Globalization;
using System.Text.RegularExpressions;
using EdgeBar.Protocol;

namespace EdgeBar.Core.Notices;

public enum NoticeTimeKind { None, Alarm, Stopwatch, Countdown, Mail, Event }

public sealed class NoticeTiming
{
    public NoticeTimeKind Kind { get; set; }
    public DateTimeOffset? StartsAt { get; set; }
    public DateTimeOffset? EndsAt { get; set; }
    public DateTimeOffset? RemindAt { get; set; }
    public bool Native { get; set; }
    public bool Stopped { get; set; }
    public int Stage { get; set; }
    public NoticeTiming Copy() => (NoticeTiming)MemberwiseClone();
}

public static class NoticeClock
{
    public static readonly TimeSpan MissedLimit = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan Snooze = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan StartWindow = TimeSpan.FromMinutes(1);

    public static bool IsLive(NoticeTiming? timing, DateTimeOffset now) => timing is { Stopped: false } t && t.Kind switch
    {
        NoticeTimeKind.Stopwatch => t.StartsAt is not null && t.EndsAt is null,
        NoticeTimeKind.Countdown => t.EndsAt is { } end && now < end,
        NoticeTimeKind.Event => t.StartsAt is { } start && now < (t.EndsAt ?? start + StartWindow),
        _ => false
    };

    public static DateTimeOffset? NextDue(NoticeTiming? timing)
    {
        if (timing is not { Native: true, Stopped: false } t) return null;
        return t.Kind switch
        {
            NoticeTimeKind.Countdown when t.Stage == 0 => t.EndsAt,
            NoticeTimeKind.Event when t.Stage == 0 && t.RemindAt is { } remind && t.StartsAt is { } start && remind < start => remind,
            NoticeTimeKind.Event when t.Stage < 2 => t.StartsAt,
            _ => null
        };
    }

    public static DateTimeOffset? Advance(NoticeTiming timing, DateTimeOffset now)
    {
        if (NextDue(timing) is not { } due || due > now) return null;
        if (timing.Kind == NoticeTimeKind.Countdown) { timing.Stage = 1; return due; }
        if (timing.StartsAt is { } start && now >= start) { timing.Stage = 2; return start; }
        timing.Stage = 1;
        return due;
    }

    // limit. Starting a timer and new mail are ordinary notices.
    public static bool Alerting(NoticeTiming? timing) => timing is { Stopped: false } t && t.Kind switch
    {
        NoticeTimeKind.Alarm => true,
        NoticeTimeKind.Countdown => t.Stage >= 1,
        NoticeTimeKind.Event => !t.Native || t.Stage >= 1,
        _ => false
    };

    // Suppress high-priority alert when a native event reminder is overdue past MissedLimit.
    public static bool Alerting(NoticeTiming? timing, DateTimeOffset now) => Alerting(timing)
        && !(timing is { Kind: NoticeTimeKind.Event, Native: true, Stage: 2, StartsAt: { } start } && now - start > MissedLimit);

    public static double? Fraction(NoticeTiming? timing, DateTimeOffset now)
    {
        if (timing is not { Kind: NoticeTimeKind.Countdown, StartsAt: { } start, EndsAt: { } end } || end <= start) return null;
        return Math.Clamp((now - start) / (end - start), 0, 1);
    }

    public static string? Live(NoticeTiming? timing, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (timing is null) return null;
        switch (timing.Kind)
        {
            case NoticeTimeKind.Countdown when timing.EndsAt is { } end:
                if (timing.Stopped) return Loc.S("noticetime.cancelled");
                if (now < end) return Loc.S("noticetime.text") + Clock(end - now) + Loc.S("noticetime.left");
                return now - end < TimeSpan.FromMinutes(1) ? Loc.S("noticetime.time_s_up") : Loc.S("noticetime.ended_at", At(end, now, zone));
            case NoticeTimeKind.Stopwatch when timing.StartsAt is { } start:
                if (timing.EndsAt is { } stopped) return Loc.S("mainwindow_noticesessions.took") + Clock(stopped - start);
                if (timing.Stopped) return Loc.S("common.stopped");
                return Loc.S("noticetime.running") + Clock(now - start);
            case NoticeTimeKind.Event when timing.StartsAt is { } begins:
                if (timing.Stopped) return Loc.S("noticetime.cancelled");
                var until = begins - now;
                if (until >= TimeSpan.FromHours(1)) return Loc.S("noticetime.starts", At(begins, now, zone));
                if (until >= TimeSpan.FromMinutes(1))
                {
                    int minutes = (int)Math.Ceiling(until.TotalMinutes);
                    return Loc.S("noticetime.starts_in_min", minutes);
                }
                if (until > TimeSpan.Zero) return Loc.S("noticetime.starting_now");
                if (timing.EndsAt is { } ends && now < ends) return Loc.S("noticetime.in_progress_ends", At(ends, now, zone));
                if (now - begins < StartWindow) return Loc.S("noticetime.started");
                return Loc.S("noticetime.started_at", At(begins, now, zone));
            default: return null;
        }
    }

    public static string Clock(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        long seconds = (long)span.TotalSeconds;
        if (seconds >= 86400) return Loc.S("mainwindow_noticesessions.d_h", seconds / 86400, seconds % 86400 / 3600);
        if (seconds >= 3600) return string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600}:{seconds % 3600 / 60:00}:{seconds % 60:00}");
        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 60:00}:{seconds % 60:00}");
    }

    public static string At(DateTimeOffset time, DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(time, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        string clock = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (local.Date == today) return clock;
        if (local.Date == today.AddDays(1)) return Loc.S("noticetime.tomorrow") + clock;
        if (local.Date == today.AddDays(-1)) return Loc.S("noticetime.yesterday") + clock;
        return local.ToString("MM-dd ", CultureInfo.InvariantCulture) + clock;
    }

    public static string Name(NoticeTimeKind kind) => kind switch
    {
        NoticeTimeKind.Alarm => Loc.S("noticeglyphs.alarm"), NoticeTimeKind.Stopwatch => Loc.S("noticetime.stopwatch"), NoticeTimeKind.Countdown => Loc.S("noticetime.timer"),
        NoticeTimeKind.Mail => Loc.S("noticeglyphs.mail"), NoticeTimeKind.Event => Loc.S("common.event"), _ => ""
    };

    public const string CancelAction = "edgebar:cancel", StopAction = "edgebar:stop", SnoozeAction = "edgebar:snooze";
    public static IReadOnlyList<NoticeAction> Actions(NoticeTiming? timing, DateTimeOffset now)
    {
        if (timing is not { Native: true, Stopped: false } t) return [];
        return t.Kind switch
        {
            NoticeTimeKind.Stopwatch when t.EndsAt is null => [new(StopAction, Loc.S("noticetime.stop"))],
            NoticeTimeKind.Countdown when t.Stage == 0 => [new(CancelAction, Loc.S("common.cancel"))],
            NoticeTimeKind.Countdown when t.EndsAt is { } end && now - end < TimeSpan.FromHours(1) => [new(SnoozeAction, Loc.S("noticetime.remind_in_5_min"))],
            NoticeTimeKind.Event when t.Stage < 2 => [new(CancelAction, Loc.S("common.cancel"))],
            _ => []
        };
    }
}

public static class NoticeTimeIntake
{
    public static NoticeTimeKind Kind(string? kind) => kind switch
    {
        NoticeTimes.Alarm => NoticeTimeKind.Alarm, NoticeTimes.Stopwatch => NoticeTimeKind.Stopwatch, NoticeTimes.Countdown => NoticeTimeKind.Countdown,
        NoticeTimes.Mail => NoticeTimeKind.Mail, NoticeTimes.Event => NoticeTimeKind.Event, _ => NoticeTimeKind.None
    };

    public static NoticeTiming? Resolve(NoticeMessage message, DateTimeOffset now, TimeZoneInfo zone)
    {
        var kind = Kind(message.Kind);
        if (kind == NoticeTimeKind.None || message.Stop == true) return null;
        var at = NoticeTimes.ParseTime(message.At, now, zone) ?? (message.InMs is { } ms ? now + TimeSpan.FromMilliseconds(ms) : null);
        switch (kind)
        {
            case NoticeTimeKind.Stopwatch: return new NoticeTiming { Kind = kind, StartsAt = now, Native = true };
            case NoticeTimeKind.Countdown when at is { } end: return new NoticeTiming { Kind = kind, StartsAt = now, EndsAt = end, Native = true };
            case NoticeTimeKind.Event when at is { } start:
            {
                var ends = NoticeTimes.ParseTime(message.Until, start, zone);
                var remind = start - TimeSpan.FromMilliseconds(Math.Max(0, message.LeadMs ?? 0));
                int stage = start <= now ? 2 : remind <= now ? 1 : 0;
                return new NoticeTiming { Kind = kind, StartsAt = start, EndsAt = ends > start ? ends : null, RemindAt = remind, Native = true, Stage = stage };
            }
            case NoticeTimeKind.Alarm: return new NoticeTiming { Kind = kind, EndsAt = now };
            case NoticeTimeKind.Mail: return new NoticeTiming { Kind = kind };
            default: return null;
        }
    }
}

public enum NoticeTimeRole
{
    Clock,
    Calendar,
    MailAndCalendar,
    Meetings,
    Reminders
}

public sealed record NoticeTimeSource(string Id, string Name, string NameEn, NoticeTimeRole Role, string? PackageFamily, IReadOnlyList<string> AppIds, string? Program = null)
{
    public string DisplayName => Loc.T(Name, NameEn);
    public IReadOnlyList<NoticeTimeKind> Kinds => Role switch
    {
        NoticeTimeRole.Clock or NoticeTimeRole.Reminders => [NoticeTimeKind.Alarm],
        NoticeTimeRole.Calendar or NoticeTimeRole.Meetings => [NoticeTimeKind.Event],
        _ => [NoticeTimeKind.Mail, NoticeTimeKind.Event]
    };
}

public static partial class NoticeTimeSources
{
    public static readonly IReadOnlyList<NoticeTimeSource> All =
    [
        new("clock", "Windows 时钟", "Windows Clock", NoticeTimeRole.Clock, "Microsoft.WindowsAlarms_8wekyb3d8bbwe", ["Microsoft.WindowsAlarms_8wekyb3d8bbwe!App"]),
        new("outlook", "Outlook（新）", "Outlook (new)", NoticeTimeRole.MailAndCalendar, "Microsoft.OutlookForWindows_8wekyb3d8bbwe", ["Microsoft.OutlookForWindows_8wekyb3d8bbwe!Microsoft.OutlookforWindows"]),
        new("outlook-classic", "Outlook（经典）", "Outlook (classic)", NoticeTimeRole.MailAndCalendar, null, ["Microsoft.Office.OUTLOOK.EXE.15", "Microsoft.Office.OUTLOOK.EXE.16"], "OUTLOOK.EXE"),
        new("m365-calendar", "Microsoft 365 日历", "Microsoft 365 Calendar", NoticeTimeRole.Calendar, "Microsoft.M365Companions_8wekyb3d8bbwe", ["Microsoft.M365Companions_8wekyb3d8bbwe!Calendar"]),
        new("todo", "Microsoft To Do", "Microsoft To Do", NoticeTimeRole.Reminders, "Microsoft.Todos_8wekyb3d8bbwe", ["Microsoft.Todos_8wekyb3d8bbwe!App"]),
        new("teams", "Microsoft Teams", "Microsoft Teams", NoticeTimeRole.Meetings, "MSTeams_8wekyb3d8bbwe", ["MSTeams_8wekyb3d8bbwe!MSTeams"]),
        new("windows-mail", "邮件和日历", "Mail and Calendar", NoticeTimeRole.MailAndCalendar, "microsoft.windowscommunicationsapps_8wekyb3d8bbwe",
            ["microsoft.windowscommunicationsapps_8wekyb3d8bbwe!microsoft.windowslive.mail", "microsoft.windowscommunicationsapps_8wekyb3d8bbwe!microsoft.windowslive.calendar"])
    ];

    private static readonly string[] MailNames = ["Thunderbird", "Foxmail", "网易邮箱大师", "MailMaster", "eM Client", "Mailbird", "Spark", "Betterbird"];

    public static NoticeTimeSource? ForApp(string appId) => All.FirstOrDefault(source => source.AppIds.Contains(appId, StringComparer.OrdinalIgnoreCase));

    public static NoticeInput Classify(NoticeInput input, TimeZoneInfo zone)
    {
        if (input.Origin != NoticeOrigin.Windows || input.Timing is not null) return input;
        var created = input.CreatedAt ?? DateTimeOffset.UtcNow;
        var source = ForApp(input.AppId);
        if (source is null && WindowsNoticeApps.SiteOf(input.AppKey, input.AppId) is { } site)
        {
            string said = input.Title + "\n" + input.Body;
            if (WindowsNoticeApps.IsCalendarSite(site) || WindowsNoticeApps.IsMailSite(site) && ReadsAsReminder(said))
                return input with { Timing = new NoticeTiming { Kind = NoticeTimeKind.Event, StartsAt = Start(said, created, zone) } };
            return WindowsNoticeApps.IsMailSite(site) ? input with { Timing = new NoticeTiming { Kind = NoticeTimeKind.Mail } } : input;
        }
        if (source is null)
            return MailNames.Any(name => input.AppName.Contains(name, StringComparison.OrdinalIgnoreCase)) ? input with { Timing = new NoticeTiming { Kind = NoticeTimeKind.Mail } } : input;
        string text = input.Title + "\n" + input.Body;
        bool calendarApp = source.Role == NoticeTimeRole.Calendar || input.AppId.EndsWith("windowslive.calendar", StringComparison.OrdinalIgnoreCase);
        switch (source.Role)
        {
            case NoticeTimeRole.Clock or NoticeTimeRole.Reminders:
                return input with { Timing = new NoticeTiming { Kind = NoticeTimeKind.Alarm, EndsAt = created } };
            case NoticeTimeRole.Meetings when !ReadsAsMeeting(text):
                return input;
            case NoticeTimeRole.MailAndCalendar when !calendarApp && !ReadsAsReminder(text):
                return input with { Timing = new NoticeTiming { Kind = NoticeTimeKind.Mail } };
            default:
                return input with { Timing = new NoticeTiming { Kind = NoticeTimeKind.Event, StartsAt = Start(text, created, zone) } };
        }
    }

    public static bool ReadsAsReminder(string text)
        => text.Split('\n').Any(line => RelativeLine().IsMatch(line.Trim()) || RangeStart().IsMatch(line.Trim()));

    public static bool ReadsAsMeeting(string text) => ReadsAsReminder(text) || MeetingWords().IsMatch(text);

    public static DateTimeOffset? Start(string text, DateTimeOffset created, TimeZoneInfo zone)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            var relative = RelativeLine().Match(line);
            if (relative.Success)
            {
                if (relative.Groups["n"].Success && int.TryParse(relative.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n))
                    return created + (relative.Groups["hours"].Success ? TimeSpan.FromHours(n) : TimeSpan.FromMinutes(n));
                return created;
            }
        }
        foreach (var raw in text.Split('\n'))
        {
            var range = RangeStart().Match(raw.Trim());
            if (!range.Success) continue;
            int hour = int.Parse(range.Groups["h"].Value, CultureInfo.InvariantCulture), minute = int.Parse(range.Groups["m"].Value, CultureInfo.InvariantCulture);
            string half = (range.Groups["pre"].Value + range.Groups["post"].Value).Replace(".", "", StringComparison.Ordinal).ToUpperInvariant();
            bool pm = half.Contains("PM", StringComparison.Ordinal) || half.Contains("下午", StringComparison.Ordinal) || half.Contains("晚上", StringComparison.Ordinal);
            bool am = half.Contains("AM", StringComparison.Ordinal) || half.Contains("上午", StringComparison.Ordinal) || half.Contains("早上", StringComparison.Ordinal);
            if (pm || am) { if (hour > 12) return null; hour = hour % 12 + (pm ? 12 : 0); }
            if (hour > 23 || minute > 59) return null;
            var day = TimeZoneInfo.ConvertTime(created, zone).Date;
            var start = NoticeTimes.FromLocal(day + new TimeSpan(hour, minute, 0), zone);
            return start < created - TimeSpan.FromHours(12) ? NoticeTimes.FromLocal(day.AddDays(1) + new TimeSpan(hour, minute, 0), zone) : start;
        }
        return null;
    }

    [GeneratedRegex(@"^(?:(?<n>\d{1,3})\s*(?:(?<hours>小时)|分钟)后(?:开始)?|in\s+(?<n>\d{1,3})\s+(?:(?<hours>hours?)|min(?:ute)?s?)|now|starting now|starts now|现在|即将开始|正在进行|已开始)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RelativeLine();

    [GeneratedRegex(@"^(?<pre>上午|下午|早上|晚上)?\s*(?<h>\d{1,2}):(?<m>\d{2})\s*(?<post>[AaPp]\.?[Mm]\.?)?\s*[-–—~至到]\s*(?:上午|下午|早上|晚上)?\s*\d{1,2}:\d{2}", RegexOptions.CultureInvariant)]
    private static partial Regex RangeStart();

    [GeneratedRegex(@"会议已开始|会议即将开始|会议开始了|meeting (?:has )?started|meeting is starting|meeting starts|started a meeting|发起了会议", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MeetingWords();
}
