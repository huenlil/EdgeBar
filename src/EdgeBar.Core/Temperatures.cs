using System.Globalization;

namespace EdgeBar.Core;

public sealed record DiskTemperature(string Name, double Celsius, double? Warning = null, double? Critical = null)
{
    public int Number { get; init; } = -1;
}

public static class Temperatures
{
    public const double Lowest = 1, Highest = 125;
    public const double CpuWarning = 85, CpuCritical = 95, GpuWarning = 80, GpuCritical = 90, DiskWarning = 60, DiskCritical = 70;

    public static double? Plausible(double celsius) => double.IsFinite(celsius) && celsius >= Lowest && celsius <= Highest ? celsius : null;
    public static double? FromKelvin(double kelvin) => Plausible(kelvin - 273.15);
    public static double? FromDeciKelvin(double deciKelvin) => Plausible(deciKelvin / 10 - 273.15);
    public static double? FromDeciCelsius(uint deciCelsius) => deciCelsius == 0 ? null : Plausible(deciCelsius / 10.0);

    public static (double Celsius, string Zone)? Cpu(IEnumerable<(string Instance, double Value)> precise, IEnumerable<(string Instance, double Value)> whole)
        => Pick(Zones(precise, whole));

    public static Dictionary<string, double> Zones(IEnumerable<(string Instance, double Value)> precise, IEnumerable<(string Instance, double Value)> whole)
    {
        var zones = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (zone, value) in whole) if (FromKelvin(value) is { } celsius) zones[zone] = celsius;
        foreach (var (zone, value) in precise) if (FromDeciKelvin(value) is { } celsius) zones[zone] = celsius;
        return zones;
    }

    public static (double Celsius, string Zone)? Pick(IEnumerable<KeyValuePair<string, double>> zones)
    {
        static bool Processor(string zone) => zone.Contains("CPU", StringComparison.OrdinalIgnoreCase) || zone.Contains("PROC", StringComparison.OrdinalIgnoreCase);
        return zones.OrderByDescending(pair => Processor(pair.Key)).ThenByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => ((double Celsius, string Zone)?)(pair.Value, pair.Key)).FirstOrDefault();
    }

    public static DiskTemperature? Disk(string name, double celsius, double warning, double critical)
    {
        if (Plausible(celsius) is not { } value) return null;
        double? own(double threshold) => Plausible(threshold);
        var (w, c) = (own(warning), own(critical));
        if (w is { } low && c is { } high && high < low) (w, c) = (null, null);
        return new DiskTemperature(name.Trim(), value, w, c);
    }

    public static MemoryLevel Level(double celsius, double warning, double critical) => celsius >= critical ? MemoryLevel.Critical : celsius >= warning ? MemoryLevel.Elevated : MemoryLevel.Normal;
    public static MemoryLevel OfCpu(double celsius) => Level(celsius, CpuWarning, CpuCritical);
    public static MemoryLevel OfGpu(double celsius) => Level(celsius, GpuWarning, GpuCritical);
    public static MemoryLevel OfDisk(DiskTemperature disk)
    {
        double warning = disk.Warning ?? (disk.Critical is { } c ? c - 5 : DiskWarning);
        double critical = disk.Critical ?? (disk.Warning is { } w ? w + 10 : DiskCritical);
        return Level(disk.Celsius, warning, critical);
    }

    public static string Detail(double? celsius) => celsius is { } value ? Format(value) + "°C" : "";

    public static string AdapterKind(ulong dedicated) => dedicated >= 512UL << 20 ? Loc.S("temperatures.dgpu") : Loc.S("temperatures.igpu");

    public static string Format(double celsius) => ((int)Math.Round(celsius, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture);
}

public enum SensorState { Unknown, Found, None }

public sealed class SteadyZones
{
    public const double SteadySeconds = 600;
    private readonly Dictionary<string, (double Value, double Since, bool Moved)> _zones = new(StringComparer.OrdinalIgnoreCase);

    public (double Celsius, string Zone)? Choose(IReadOnlyDictionary<string, double> zones, double now)
    {
        foreach (var zone in _zones.Keys.Where(zone => !zones.ContainsKey(zone)).ToList()) _zones.Remove(zone);
        var moving = new List<KeyValuePair<string, double>>(zones.Count);
        foreach (var pair in zones)
        {
            if (!_zones.TryGetValue(pair.Key, out var known)) _zones[pair.Key] = known = (pair.Value, now, false);
            else if (known.Value != pair.Value) _zones[pair.Key] = known = (pair.Value, now, true);
            if (known.Moved && now - known.Since < SteadySeconds) moving.Add(pair);
        }
        return Temperatures.Pick(moving);
    }
}

public static class AdapterLuid
{
    public static (uint Low, int High)? Parse(string? key)
    {
        if (key is null || !key.StartsWith("luid_0x", StringComparison.OrdinalIgnoreCase)) return null;
        var parts = key.Split('_');
        if (parts.Length < 3 || !Hex(parts[1], out uint high) || !Hex(parts[2], out uint low)) return null;
        return (low, unchecked((int)high));
    }
    private static bool Hex(string text, out uint value)
    {
        value = 0;
        return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && text.Length > 2
            && uint.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }
}
