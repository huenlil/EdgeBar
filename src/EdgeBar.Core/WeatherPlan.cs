namespace EdgeBar.Core;

public static class WeatherPlan
{
    public static TimeSpan Interval(MemoryMode mode, string source) => TimeSpan.FromMinutes(mode == MemoryMode.Saver ? 30 : 15);

    public static readonly TimeSpan Ahead = TimeSpan.FromMinutes(1);

    public static TimeSpan LocateEvery(MemoryMode mode) => TimeSpan.FromHours(mode == MemoryMode.Saver ? 2 : 1);

    public const double SamePlaceKm = 2;
    public static bool SamePlace(City? first, City? second) =>
        first is not null && second is not null &&
        (first == second || Geo.DistanceKm(first.Latitude, first.Longitude, second.Latitude, second.Longitude) <= SamePlaceKm);

    public static TimeSpan Retry(int failures, TimeSpan interval)
    {
        double minutes = 2 * Math.Pow(2, Math.Clamp(failures - 1, 0, 10));
        return TimeSpan.FromMinutes(Math.Min(minutes, interval.TotalMinutes));
    }

    public static readonly TimeSpan LocateLimit = TimeSpan.FromSeconds(30);
}
