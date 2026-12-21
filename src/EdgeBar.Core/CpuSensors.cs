using System.Globalization;
using System.Text;

namespace EdgeBar.Core;

public enum SensorStatus { Ok, NoDriver, NoModule, Unsupported, Failed }

public sealed record SensorReport(SensorStatus Status)
{
    public const int CurrentVersion = 1;
    public int Version { get; init; } = CurrentVersion;
    public string Processor { get; init; } = "";
    public double? Package { get; init; }
    public IReadOnlyList<double> Cores { get; init; } = [];
    public bool CoresAreCcds { get; init; }
    public double? PackageWatts { get; init; }
    public double? CoresWatts { get; init; }
    public double? GraphicsWatts { get; init; }
    public double? MemoryWatts { get; init; }
    public double? PlatformWatts { get; init; }

    public string Format()
    {
        var text = new StringBuilder();
        void Line(string key, string? value) { if (value is not null) text.Append(key).Append('=').Append(value).Append('\n'); }
        static string? Number(double? value) => value is { } number && double.IsFinite(number) ? number.ToString("0.###", CultureInfo.InvariantCulture) : null;
        Line("version", Version.ToString(CultureInfo.InvariantCulture));
        Line("status", Status.ToString());
        Line("processor", Processor.Replace('\n', ' '));
        Line("package", Number(Package));
        if (Cores.Count > 0) Line(CoresAreCcds ? "ccds" : "cores", string.Join(",", Cores.Select(core => Number(core))));
        Line("packageWatts", Number(PackageWatts));
        Line("coresWatts", Number(CoresWatts));
        Line("graphicsWatts", Number(GraphicsWatts));
        Line("memoryWatts", Number(MemoryWatts));
        Line("platformWatts", Number(PlatformWatts));
        return text.ToString();
    }

    public static SensorReport? Parse(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in text.Split('\n'))
            if (line.IndexOf('=') is var at and > 0) values[line[..at].Trim()] = line[(at + 1)..].Trim();
        if (!values.TryGetValue("status", out var statusText) || !Enum.TryParse<SensorStatus>(statusText, out var status)
            || !values.TryGetValue("version", out var versionText) || !int.TryParse(versionText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int version)) return null;
        double? Number(string key) => values.TryGetValue(key, out var value) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            && double.IsFinite(number) ? number : null;
        bool ccds = values.ContainsKey("ccds");
        var cores = values.TryGetValue(ccds ? "ccds" : "cores", out var list) && list.Length > 0
            ? list.Split(',').Select(item => double.TryParse(item, NumberStyles.Float, CultureInfo.InvariantCulture, out double celsius) ? celsius : double.NaN).Where(double.IsFinite).ToList()
            : [];
        return new SensorReport(status)
        {
            Version = version, Processor = values.GetValueOrDefault("processor") ?? "", Package = Number("package"), Cores = cores, CoresAreCcds = ccds,
            PackageWatts = Number("packageWatts"), CoresWatts = Number("coresWatts"), GraphicsWatts = Number("graphicsWatts"),
            MemoryWatts = Number("memoryWatts"), PlatformWatts = Number("platformWatts")
        };
    }
}

public static class CpuSensorMath
{
    public static double? IntelTjMax(ulong target) => (target >> 16 & 0xFF) is var tj and >= 50 and <= 150 ? tj : null;
    public static double? IntelTemperature(ulong status, double tjMax) =>
        (status & 0x80000000) == 0 ? null : tjMax - (status >> 16 & 0x7F);

    public static double EnergyUnit(ulong units) => 1.0 / (1UL << (int)(units >> 8 & 0x1F));

    public static double Joules(uint previous, uint current, double unit) => unchecked(current - previous) * unit;

    public const uint ZenTemperatureAddress = 0x00059800;
    public static double ZenTctl(uint register)
    {
        double celsius = (register >> 21) * 0.125;
        return (register & 0x80000) != 0 || (register & 0x30000) == 0x30000 ? celsius - 49 : celsius;
    }

    public static double TctlOffset(int family, string name)
    {
        if (family != 0x17) return 0;
        foreach (var (part, offset) in TctlOffsets) if (name.Contains(part, StringComparison.Ordinal)) return offset;
        return 0;
    }
    private static readonly (string Part, double Offset)[] TctlOffsets =
    [
        ("AMD Ryzen 5 1600X", 20), ("AMD Ryzen 7 1700X", 20), ("AMD Ryzen 7 1800X", 20), ("AMD Ryzen 7 2700X", 10),
        ("AMD Ryzen Threadripper 19", 27), ("AMD Ryzen Threadripper 29", 27)
    ];

    public static (uint Offset, int Count)? ZenCcds(int family, int model) => family switch
    {
        0x17 => model switch
        {
            0x1 or 0x8 or 0x11 or 0x18 => (0x154, 4),
            0x31 or 0x47 or 0x60 or 0x68 or 0x71 => (0x154, 8),
            >= 0xA0 and <= 0xAF => (0x300, 8),
            _ => null
        },
        0x19 => model switch
        {
            0x0 or 0x1 or 0x8 or 0x21 or (>= 0x50 and <= 0x5F) => (0x154, 8),
            >= 0x40 and <= 0x4F => (0x300, 8),
            >= 0x60 and <= 0x7F => (0x308, 8),
            (>= 0x10 and <= 0x1F) or (>= 0xA0 and <= 0xAF) => (0x300, 12),
            _ => null
        },
        0x1A => model switch
        {
            <= 0x1F => (0x1F0, 16),
            >= 0x40 and <= 0x4F => (0x308, 8),
            _ => null
        },
        _ => null
    };
    public static double? ZenCcd(uint register) =>
        register == uint.MaxValue || (register & 0x800) == 0 ? null : (register & 0x7FF) * 0.125 - 49;

    public static (int Family, int Model) FamilyModel(uint eax)
    {
        int family = (int)(eax >> 8 & 0xF), model = (int)(eax >> 4 & 0xF);
        if (family == 0xF) family += (int)(eax >> 20 & 0xFF);
        if (family >= 0x6) model |= (int)(eax >> 16 & 0xF) << 4;
        return (family, model);
    }
}

public sealed class EnergyMeter
{
    private uint _last;
    private double _lastAt = double.NaN;

    public double? Watts(uint counter, double unit, double now)
    {
        double? watts = double.IsNaN(_lastAt) || now <= _lastAt ? null : CpuSensorMath.Joules(_last, counter, unit) / (now - _lastAt);
        _last = counter; _lastAt = now;
        return watts is >= 0 and < 2000 ? watts : null;
    }
}
