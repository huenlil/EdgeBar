using System.Globalization;

namespace EdgeBar.Protocol;

public static class NoticeTimes
{
    public const string Alarm = "alarm", Stopwatch = "stopwatch", Countdown = "countdown", Mail = "mail", Event = "event";
    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>(StringComparer.Ordinal) { Alarm, Stopwatch, Countdown, Mail, Event };
    public const int MaxText = 40;
    public static readonly TimeSpan MinDuration = TimeSpan.FromSeconds(1), MaxDuration = TimeSpan.FromDays(31), MaxLead = TimeSpan.FromDays(7);
    public static readonly TimeSpan MaxPast = TimeSpan.FromDays(1), MaxAhead = TimeSpan.FromDays(366);

    private static readonly string[] LocalFormats =
    [
        "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy/MM/dd HH:mm", "yyyy/MM/dd HH:mm:ss"
    ];

    public static TimeSpan? ParseDuration(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxText) return null;
        var span = TimeSpan.Zero;
        int order = 0, index = 0, units = 0;
        text = text.Trim().ToLowerInvariant();
        while (index < text.Length)
        {
            if (text[index] == ' ') { index++; continue; }
            int start = index;
            while (index < text.Length && char.IsAsciiDigit(text[index])) index++;
            if (index == start || index - start > 6 || index >= text.Length) return null;
            long value = long.Parse(text.AsSpan(start, index - start), CultureInfo.InvariantCulture);
            int unit = text[index] switch { 'd' => 1, 'h' => 2, 'm' => 3, 's' => 4, _ => 0 };
            if (unit == 0 || unit <= order) return null;
            order = unit; index++; units++;
            span += unit switch { 1 => TimeSpan.FromDays(value), 2 => TimeSpan.FromHours(value), 3 => TimeSpan.FromMinutes(value), _ => TimeSpan.FromSeconds(value) };
        }
        return units > 0 ? span : null;
    }

    public static DateTimeOffset? ParseTime(string? text, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxText) return null;
        try { return ParseTimeUnchecked(text.Trim(), now, zone); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private static DateTimeOffset? ParseTimeUnchecked(string text, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (HasOffset(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var absolute)) return absolute;
        if (TimeOnly.TryParseExact(text, ["H:mm", "H:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var clock))
        {
            var today = TimeZoneInfo.ConvertTime(now, zone).Date;
            var candidate = FromLocal(today + clock.ToTimeSpan(), zone);
            return candidate > now ? candidate : FromLocal(today.AddDays(1) + clock.ToTimeSpan(), zone);
        }
        if (DateTime.TryParseExact(text, LocalFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)) return FromLocal(local, zone);
        return null;
    }

    private static bool HasOffset(string text)
    {
        if (text.EndsWith('Z') || text.EndsWith('z')) return true;
        int t = text.IndexOfAny(['T', ' ']);
        if (t < 0) return false;
        var tail = text.AsSpan(t + 1);
        return tail.IndexOfAny('+', '-') > 0;
    }

    public static DateTimeOffset? FromLocal(DateTime local, TimeZoneInfo zone)
    {
        try { return FromLocalUnchecked(local, zone); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private static DateTimeOffset FromLocalUnchecked(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            var probe = local;
            for (int i = 0; i < 24 * 60 && zone.IsInvalidTime(probe); i++) probe = probe.AddMinutes(1);
            return new DateTimeOffset(probe, zone.GetUtcOffset(probe));
        }
        if (zone.IsAmbiguousTime(local)) return new DateTimeOffset(local, zone.GetAmbiguousTimeOffsets(local).Max());
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    public static string? Check(NoticeMessage message, DateTimeOffset now, TimeZoneInfo zone)
    {
        bool anyTime = message.At is not null || message.InMs is not null || message.Until is not null || message.LeadMs is not null;
        if (message.Kind is null)
        {
            if (anyTime || message.Stop == true) return "no-kind";
            return null;
        }
        if (!Kinds.Contains(message.Kind)) return "bad-kind";
        if (message.InMs is { } inMs && (inMs < MinDuration.TotalMilliseconds || inMs > MaxDuration.TotalMilliseconds)) return "bad-duration";
        if (message.LeadMs is { } lead && (lead < 0 || lead > MaxLead.TotalMilliseconds)) return "bad-duration";
        if (message.At is not null && message.InMs is not null) return "time-twice";
        if (message.At is { } at && Within(ParseTime(at, now, zone), now) is null) return "bad-time";
        if (message.Until is { } until && Within(ParseTime(until, now, zone), now) is null) return "bad-time";
        if (message.Stop == true) return string.IsNullOrWhiteSpace(message.ReplaceId) && string.IsNullOrWhiteSpace(message.NoticeId) ? "no-key" : null;
        if (message.Kind is Countdown or Event && message.At is null && message.InMs is null) return "no-time";
        if (message.Kind == Countdown && message.At is { } end && ParseTime(end, now, zone) <= now) return "bad-time";
        return null;
    }

    private static DateTimeOffset? Within(DateTimeOffset? time, DateTimeOffset now)
        => time is { } value && value >= now - MaxPast && value <= now + MaxAhead ? value : null;
}
