namespace EdgeBar.Core;

public static class RainLevels
{
    public sealed record Level(string Name, double From, bool Above);

    private static readonly (string Zh, string En, double Per10)[] China =
        [("小雨", "Light", 0), ("中雨", "Moderate", .5), ("大雨", "Heavy", 1), ("暴雨", "Rainstorm", 2), ("大暴雨", "Heavy rainstorm", 5), ("特大暴雨", "Severe rainstorm", 15)];
    private static readonly (string Zh, string En, double PerHour)[] Elsewhere =
        [("小雨", "Light", 0), ("中雨", "Moderate", 2.5), ("大雨", "Heavy", 7.6)];

    public static Level[] For(bool china, int spanMinutes) => china
        ? [.. China.Select((level, i) => new Level(Loc.T(level.Zh, level.En), level.Per10 * spanMinutes / 10, i == China.Length - 1))]
        : [.. Elsewhere.Select(level => new Level(Loc.T(level.Zh, level.En), level.PerHour * spanMinutes / 60, true))];

    public static int Of(Level[] levels, double amount)
    {
        int found = 0;
        for (int i = 1; i < levels.Length; i++)
            if (levels[i].Above ? amount > levels[i].From + 1e-9 : amount >= levels[i].From - 1e-9) found = i;
        return found;
    }
}
