namespace EdgeBar.Core;

public enum TrafficPeriod { Today, Day, Week, Month }

public static class TrafficPeriods
{
    public static DateTimeOffset Start(TrafficPeriod period, DateTimeOffset now, TimeZoneInfo? zone = null) => period switch
    {
        TrafficPeriod.Day => now.AddDays(-1),
        TrafficPeriod.Week => now.AddDays(-7),
        TrafficPeriod.Month => now.AddDays(-30),
        _ => Midnight(now, zone ?? TimeZoneInfo.Local)
    };

    private static DateTimeOffset Midnight(DateTimeOffset now, TimeZoneInfo zone)
    {
        var date = TimeZoneInfo.ConvertTime(now, zone).Date;
        return new DateTimeOffset(date, zone.GetUtcOffset(date));
    }

    public static string Name(TrafficPeriod period) => period switch
    {
        TrafficPeriod.Day => Loc.S("settingsshelf.1_day"),
        TrafficPeriod.Week => Loc.S("settingsshelf.7_days"),
        TrafficPeriod.Month => Loc.S("settingsshelf.30_days"),
        _ => Loc.S("trafficperiod.today")
    };
}
