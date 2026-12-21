namespace EdgeBar.Core.Notices;

public enum WindowsNoticeTrigger
{
    Polling,
    EventLog
}

public static class WindowsNoticeTriggers
{
    public const string Channel = "Microsoft-Windows-PushNotification-Platform/Operational";
    public const int Delivered = 3052, Submitted = 3053, Cleared = 3055;
    public static readonly TimeSpan Coalesce = TimeSpan.FromMilliseconds(100);
    public const int MostFailures = 3;

    public static string Query(string? userSid)
    {
        string user = userSid is not null && IsSid(userSid) ? $" and Security[@UserID='{userSid}']" : "";
        return $"*[System[(EventID={Delivered} or EventID={Cleared}){user}] or (System[EventID={Submitted}{user}] and EventData[Data[@Name='NotificationType']='toast'])]";
    }

    public static bool Relevant(int eventId, string? notificationType)
        => eventId is Delivered or Cleared || eventId == Submitted && string.Equals(notificationType, "toast", StringComparison.OrdinalIgnoreCase);

    public static WindowsNoticeLogEvent Parse(int eventId, string? notificationType, string? appUserModelId, object? trackingId)
    {
        if (eventId == Cleared) return WindowsNoticeLogEvent.Reconcile;
        if (eventId != Delivered && !(eventId == Submitted && string.Equals(notificationType, "toast", StringComparison.OrdinalIgnoreCase)))
            return WindowsNoticeLogEvent.Ignored;

        if (!TryTrackingId(trackingId, out uint id) || string.IsNullOrWhiteSpace(appUserModelId))
            return WindowsNoticeLogEvent.Fallback;
        return new(WindowsNoticeLogEventKind.Notification, id, appUserModelId.Trim(), false);
    }

    private static bool TryTrackingId(object? value, out uint id)
    {
        if (value is uint number) { id = number; return id > 0; }
        if (value is int signed) { id = unchecked((uint)signed); return id > 0; }
        var text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
        return uint.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out id) && id > 0;
    }

    public static WindowsNoticeTrigger Choose(bool logEnabled, bool mayTry)
        => logEnabled && mayTry ? WindowsNoticeTrigger.EventLog : WindowsNoticeTrigger.Polling;

    public static TimeSpan Interval(WindowsNoticeTrigger trigger, bool quiet, TimeSpan quietInterval, TimeSpan safetyInterval, TimeSpan pollingInterval)
        => quiet ? quietInterval : trigger == WindowsNoticeTrigger.Polling ? pollingInterval : safetyInterval;

    private static bool IsSid(string sid)
        => sid.Length is > 4 and <= 184 && sid.StartsWith("S-1-", StringComparison.Ordinal) && sid.Skip(1).All(c => c == '-' || char.IsAsciiDigit(c));
}

public sealed class WindowsNoticeLogRetry
{
    public static readonly TimeSpan LastsFor = TimeSpan.FromMinutes(10), MostWait = TimeSpan.FromMinutes(30);
    private DateTimeOffset _started = DateTimeOffset.MaxValue;
    public int Failures { get; private set; }
    public DateTimeOffset NextTry { get; private set; } = DateTimeOffset.MinValue;

    public bool MayTry(DateTimeOffset now) => Failures < WindowsNoticeTriggers.MostFailures || now >= NextTry;
    public void Started(DateTimeOffset now) => _started = now;

    public void Failed(DateTimeOffset now)
    {
        if (_started != DateTimeOffset.MaxValue && now - _started >= LastsFor) Failures = 0;
        _started = DateTimeOffset.MaxValue;
        Failures++;
        NextTry = now + RetryAfter(Failures);
    }

    public static TimeSpan RetryAfter(int failures)
        => failures < WindowsNoticeTriggers.MostFailures ? TimeSpan.Zero
            : TimeSpan.FromMinutes(Math.Min(MostWait.TotalMinutes, Math.Pow(2, Math.Min(failures - WindowsNoticeTriggers.MostFailures, 10))));
}

public sealed class WindowsNoticeCoalescer
{
    private int _pending;

    public bool Arrive() => Interlocked.Exchange(ref _pending, 1) == 0;

    public void Fired() => Volatile.Write(ref _pending, 0);
}
