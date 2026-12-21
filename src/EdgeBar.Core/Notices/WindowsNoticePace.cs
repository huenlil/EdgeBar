namespace EdgeBar.Core.Notices;

public static class WindowsNoticePace
{
    public static readonly TimeSpan QuietAfter = TimeSpan.FromMinutes(5);

    public static TimeSpan Unconfirmed(DateTimeOffset now, DateTimeOffset lastActivity, TimeSpan quietWait)
        => now - lastActivity < QuietAfter ? WindowsNoticeList.FirstUnknownWait : quietWait;

    public static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(2.5), LongestRetry = TimeSpan.FromSeconds(60);

    public static readonly TimeSpan WideFor = TimeSpan.FromMinutes(10);
    public const int WideIds = 3;

    public static IEnumerable<uint> ProbeIds(uint newest, DateTimeOffset now, DateTimeOffset wideUntil)
    {
        int count = now < wideUntil ? WideIds : 1;
        for (uint i = 1; i <= count && newest <= uint.MaxValue - i; i++) yield return newest + i;
    }

    public static readonly TimeSpan StuckAfter = TimeSpan.FromMinutes(5);
    public const int MostOutstanding = 2;
    public static readonly TimeSpan ForgetAfter = TimeSpan.FromMinutes(30);

    public static bool MayRead(IEnumerable<DateTimeOffset> outstanding, DateTimeOffset now)
    {
        var started = outstanding.Where(at => now - at < ForgetAfter).ToList();
        return started.Count == 0 || started.Count < MostOutstanding && started.All(at => now - at >= StuckAfter);
    }

    public static TimeSpan Retry(int failures)
        => failures <= 1 ? FirstRetry : TimeSpan.FromTicks(Math.Min(LongestRetry.Ticks, FirstRetry.Ticks << Math.Min(failures - 1, 16)));
}
