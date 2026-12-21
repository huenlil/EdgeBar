using System.Globalization;

namespace EdgeBar.Core;

public enum PowerSource { SystemMeter, Battery, Components }

public enum PowerOrigin { Measured, Estimated }

public sealed record PowerPart(string Key, string Name, double Watts, string Source);

public sealed record PowerSample(double Watts, PowerOrigin Origin, PowerSource Source, IReadOnlyList<PowerPart> Parts)
{
    public IReadOnlyList<string> Missing { get; init; } = [];
    public string MissingCpuReason { get; init; } = "";
    public bool Estimated => Origin == PowerOrigin.Estimated;
}

public sealed record GpuPowerInput(string Name, Reading<double> Watts, string? Source = null);

public sealed record PowerInputs
{
    public Reading<double> SystemMeter { get; init; } = Reading<double>.Unavailable("");
    public Reading<double> BatteryDischarge { get; init; } = Reading<double>.Unavailable("");
    public Reading<double> Cpu { get; init; } = Reading<double>.Unavailable("");
    public int ProcessorPackages { get; init; } = 1;
    public Reading<double> Memory { get; init; } = Reading<double>.Unavailable("");
    public IReadOnlyList<GpuPowerInput> Gpus { get; init; } = [];
    public string NoSourceReason { get; init; } = "";
}

public static class PowerResolver
{
    public const double MeterFloor = 1, BatteryFloor = .5;
    public const double Ceiling = 2000;

    public static string GpuSource => Loc.S("gpudriverreadings.nvidia_driver");

    public const double RestartSeconds = 30;
    public static bool RestartDue(bool ended, double now, double startedAt) => ended && now - startedAt >= RestartSeconds;

    public static bool Plausible(double watts) => double.IsFinite(watts) && watts >= 0 && watts <= Ceiling;
    private static double? Value(Reading<double> reading) => reading.TryGet(out var watts) && Plausible(watts) ? watts : null;

    public static Reading<PowerSample> Resolve(PowerInputs inputs)
    {
        var parts = new List<PowerPart>();
        var missing = new List<string>();
        string missingCpu = "";
        if (Value(inputs.Cpu) is { } cpu) parts.Add(new PowerPart("cpu", "CPU", cpu, "RAPL"));
        else if (inputs.ProcessorPackages > 1)
            missingCpu = inputs.Cpu.Reason.Length > 0 ? inputs.Cpu.Reason : Loc.S("power.total_package_power_unavailable");
        if (Value(inputs.Memory) is { } memory && memory > 0) parts.Add(new PowerPart("memory", Loc.S("common.memory"), memory, "RAPL"));
        foreach (var gpu in inputs.Gpus)
        {
            string name = inputs.Gpus.Count > 1 && gpu.Name.Length > 0 ? gpu.Name : "GPU";
            if (Value(gpu.Watts) is { } watts) parts.Add(new PowerPart("gpu", name, watts, gpu.Source ?? GpuSource));
            else if (!gpu.Watts.HasValue && gpu.Watts.Reason.Length > 0) missing.Add(name + Loc.S("common.text") + gpu.Watts.Reason + Loc.S("common.text_3"));
        }
        PowerSample Make(double watts, PowerOrigin origin, PowerSource source) => new(watts, origin, source, parts) { Missing = missing, MissingCpuReason = missingCpu };

        if (Value(inputs.SystemMeter) is { } meter && meter >= MeterFloor)
        {
            double? cpuGpu = null;
            foreach (var part in parts) if (part.Key is "cpu" or "gpu") cpuGpu = (cpuGpu ?? 0) + part.Watts;
            if (cpuGpu is null || meter + MeterFloor >= cpuGpu) return Make(meter, PowerOrigin.Measured, PowerSource.SystemMeter);
        }
        if (Value(inputs.BatteryDischarge) is { } battery && battery >= BatteryFloor) return Make(battery, PowerOrigin.Measured, PowerSource.Battery);
        if (parts.Count > 0) return Make(parts.Sum(part => part.Watts), PowerOrigin.Estimated, PowerSource.Components);
        string reason = inputs.NoSourceReason.Length > 0 ? inputs.NoSourceReason
            : Loc.S("power.no_readable_power_source_meter_battery");
        return Reading<PowerSample>.Unavailable(missingCpu.Length > 0 ? reason + Loc.S("power.cpu") + missingCpu : reason);
    }

    public static Reading<double> PickGpu(IReadOnlyList<(string Name, double? Watts)> lines, string adapter, int ordinal)
    {
        var found = lines.Where(line => line.Name.Equals(adapter, StringComparison.OrdinalIgnoreCase) || adapter.Contains(line.Name, StringComparison.OrdinalIgnoreCase)
            || line.Name.Contains(adapter, StringComparison.OrdinalIgnoreCase)).ToList();
        if (found.Count == 0 && lines.Count == 1) found = [.. lines];
        if (found.Count == 0) return Reading<double>.Unavailable(Loc.S("power.not_listed"));
        if (ordinal < 0 || ordinal >= found.Count) return Reading<double>.Unavailable(Loc.S("power.the_driver_does_not_list_this"));
        var line = found[ordinal];
        return line.Watts is { } watts && Plausible(watts) ? watts : Reading<double>.Unavailable(Loc.S("power.no_power_data"));
    }

    public static double? PartWatts(PowerSample sample, string key)
    {
        double? sum = null;
        foreach (var part in sample.Parts)
            if (part.Key == key) sum = (sum ?? 0) + part.Watts;
        return sum;
    }

    public static (Reading<double> System, Reading<double> Cpu, Reading<double> Memory) FromCounters(
        IReadOnlyList<(string Instance, double MilliWatts)> energy, IReadOnlyList<(string Instance, double MilliWatts)> meter, int packages = 0)
    {
        double? package = null, dram = null, system = null;
        int packageMeters = 0;
        bool rapl = false;
        foreach (var (instance, milliwatts) in energy)
        {
            if (!double.IsFinite(milliwatts) || milliwatts < 0) continue;
            if (instance.Equals("_Total", StringComparison.OrdinalIgnoreCase)) continue;
            if (instance.EndsWith("_PSYS", StringComparison.OrdinalIgnoreCase)) system = (system ?? 0) + milliwatts / 1000;
            else if (instance.StartsWith("RAPL_", StringComparison.OrdinalIgnoreCase))
            {
                rapl = true;
                if (instance.EndsWith("_PKG", StringComparison.OrdinalIgnoreCase)) { package = (package ?? 0) + milliwatts / 1000; packageMeters++; }
                else if (instance.EndsWith("_DRAM", StringComparison.OrdinalIgnoreCase)) dram = (dram ?? 0) + milliwatts / 1000;
            }
            else system = (system ?? 0) + milliwatts / 1000;
        }
        double? meterSum = null;
        foreach (var (instance, milliwatts) in meter)
            if (double.IsFinite(milliwatts) && milliwatts >= 0 && !instance.Equals("_Total", StringComparison.OrdinalIgnoreCase)) meterSum = (meterSum ?? 0) + milliwatts / 1000;
        if (meterSum is { } acpi) system = acpi;
        bool incomplete = packages > 1 && packageMeters > 0 && packageMeters != packages;
        string none = Loc.S("power.no_such_meter");
        Reading<double> packageWatts = package is { } p && !incomplete
            ? p
            : Reading<double>.Unavailable(incomplete ? Loc.S("power.incomplete_package_power") : rapl ? Loc.S("power.no_package_power") : none);
        return (system is { } s ? s : Reading<double>.Unavailable(none), packageWatts,
            dram is { } d ? d : Reading<double>.Unavailable(none));
    }

    public static (Reading<double> Cpu, Reading<double> Memory) PackagePower(Reading<double> cpu, Reading<double> memory, int packages,
        double? sensorWatts, double? sensorMemory)
    {
        if (packages > 1) return (cpu, memory);
        if (sensorWatts is { } watts) cpu = watts;
        if (!memory.HasValue && sensorMemory is { } dram) memory = dram;
        return (cpu, memory);
    }
}

public sealed class PowerStats(int length)
{
    private readonly Queue<(double At, double Watts)> _readings = new(length);
    private double? _dropped;
    public int Count => _readings.Count;
    public double Peak => _readings.Count == 0 ? 0 : _readings.Max(reading => reading.Watts);
    public double Average => _readings.Count == 0 ? 0 : _readings.Average(reading => reading.Watts);
    public double Started => _dropped ?? (_readings.Count == 0 ? 0 : _readings.Peek().At);
    public void Add(double watts, double now = 0)
    {
        if (!PowerResolver.Plausible(watts)) return;
        if (_readings.Count == length) _dropped = _readings.Dequeue().At;
        _readings.Enqueue((now, watts));
    }
    public void Reset() { _readings.Clear(); _dropped = null; }
    public PowerSummary? Summary(double now) => Count == 0 ? null : new PowerSummary(Peak, Average, Count, now - Started);
}

public enum PowerView { Whole, Cpu, Gpu }

public sealed record PowerTrack(IReadOnlyList<double> History, PowerSummary? Summary)
{
    public static readonly PowerTrack None = new([], null);
}

public sealed class PowerTrail(int length)
{
    private readonly Queue<double> _history = new(length);
    private readonly PowerStats _stats = new(length);
    public void Add(double watts, double now)
    {
        if (!PowerResolver.Plausible(watts)) return;
        if (_history.Count == length) _history.Dequeue();
        _history.Enqueue(watts); _stats.Add(watts, now);
    }
    public void Clear() { _history.Clear(); _stats.Reset(); }
    public PowerTrack Track(double now) => _history.Count == 0 ? PowerTrack.None : new([.. _history], _stats.Summary(now));
}

public static class PowerFormat
{
    public static string Watts(double watts)
    {
        double value = double.IsFinite(watts) ? Math.Max(0, watts) : 0;
        return value < 99.95 ? value.ToString("0.0", CultureInfo.InvariantCulture) : ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
    }
    public static string Compact(double watts, int most = 999)
    {
        double value = double.IsFinite(watts) ? Math.Max(0, watts) : 0;
        return value < 9.95 ? value.ToString("0.0", CultureInfo.InvariantCulture) : ((int)Math.Round(Math.Min(value, most))).ToString(CultureInfo.InvariantCulture);
    }

    public static string Clock(TimeSpan time)
    {
        int minutes = Math.Max(1, (int)Math.Round(time.TotalMinutes));
        return (minutes / 60).ToString(CultureInfo.InvariantCulture) + ":" + (minutes % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    public static string Span(double seconds)
    {
        int whole = Math.Max(1, (int)Math.Round(double.IsFinite(seconds) ? seconds : 0));
        return whole < 60 ? Loc.S("power.s", whole) : Duration(TimeSpan.FromMinutes(Math.Round(whole / 60.0, MidpointRounding.AwayFromZero)));
    }

    public static string Duration(TimeSpan time)
    {
        int minutes = (int)Math.Round(time.TotalMinutes);
        if (minutes < 1) return Loc.S("mainwindow_noticesessions.under_a_minute");
        if (minutes < 60) return Loc.S("mainwindow_noticesessions.min", minutes);
        int hours = minutes / 60, rest = minutes % 60;
        return rest == 0 ? Loc.S("power.h", hours) : Loc.S("noticetext.h_min", hours, rest);
    }

    public static string UseHours(TimeSpan time)
    {
        if (time < TimeSpan.FromDays(1)) return Duration(time);
        int hours = (int)Math.Round(time.TotalHours, MidpointRounding.AwayFromZero);
        return Loc.S("power.h", hours);
    }
}
