namespace EdgeBar.Core;

// of an app's processes into one entry follow ftop by Nongfsq (https://github.com/Nongfsq/ftop, MIT License; see

public readonly struct Reading<T>
{
    private readonly T _value;
    private readonly string? _reason;
    public bool HasValue { get; }
    public string Reason => HasValue ? "" : _reason ?? "not read yet";
    private Reading(T value, bool known, string? reason) { _value = value; HasValue = known; _reason = reason; }
    public static Reading<T> Of(T value) => new(value, true, null);
    public static Reading<T> Unavailable(string reason) => new(default!, false, reason);
    public bool TryGet(out T value) { value = _value; return HasValue; }
    public T? OrDefault => HasValue ? _value : default;
    public Reading<TResult> Map<TResult>(Func<T, TResult> map) => HasValue ? Reading<TResult>.Of(map(_value)) : Reading<TResult>.Unavailable(Reason);
    public static implicit operator Reading<T>(T value) => Of(value);
}

public enum CoreTier { Performance, Efficiency, Unknown }

public sealed record CoreSample(int Id, int Group, CoreTier Tier, int Number, double Usage, Reading<double> FrequencyMhz, double? MaxFrequencyMhz, int? Thread = null)
{
    public double? FrequencyFraction => FrequencyMhz.TryGet(out var mhz) && MaxFrequencyMhz is { } top && top > 0 ? Math.Clamp(mhz / top, 0, 1) : null;

    public string Describe()
    {
        string kind = Tier switch
        {
            CoreTier.Performance => Loc.S("systemmonitor.performance_core"),
            CoreTier.Efficiency => Loc.S("systemmonitor.efficiency_core"),
            _ => Loc.S("systemmonitor.logical_processor")
        };
        string thread = Thread is { } t ? Loc.S("systemmonitor.thread", t) : "";
        string frequency = FrequencyMhz.TryGet(out var mhz) ? " · " + MonitorFormat.Gigahertz(mhz) + " GHz" : "";
        return $"{kind} {Number}{thread} · {MonitorFormat.Percent(Usage)}%{frequency}";
    }
}

public enum CpuTemperatureSource { Zone, Processor, HwInfo, LibreHardwareMonitor }

public sealed record CpuSample(IReadOnlyList<CoreSample> Cores, Reading<double> FrequencyMhz)
{
    public double? Temperature { get; init; }
    public string? TemperatureZone { get; init; }
    public CpuTemperatureSource TemperatureSource { get; init; }
    public IReadOnlyList<double> CoreTemperatures { get; init; } = [];
    public bool CoreTemperaturesAreCcds { get; init; }
    public double Usage
    {
        get
        {
            if (Cores.Count == 0) return 0;
            double sum = 0;
            for (int i = 0; i < Cores.Count; i++) sum += Cores[i].Usage;
            return sum / Cores.Count;
        }
    }
    public int GroupCount
    {
        get
        {
            if (Cores.Count == 0) return 0;
            int most = int.MinValue;
            for (int i = 0; i < Cores.Count; i++) most = Math.Max(most, Cores[i].Group);
            return most + 1;
        }
    }
    public IReadOnlyList<IReadOnlyList<CoreSample>> Groups =>
        Enumerable.Range(0, GroupCount).Select(group => (IReadOnlyList<CoreSample>)Cores.Where(core => core.Group == group).ToList()).Where(list => list.Count > 0).ToList();
}

// from the commit charge, the memory promised to processes, against its limit (physical memory plus the page file).
public enum MemoryLevel { Normal, Elevated, Critical }

public sealed record MemorySample(ulong Total, ulong Used, ulong CommitUsed, ulong CommitLimit, ulong Cached = 0)
{
    // The levels' thresholds: the share of physical memory in use, or the commit charge against its limit.
    public const double ElevatedUsed = ReadingLevels.ElevatedShare, ElevatedCommit = .8, CriticalUsed = ReadingLevels.CriticalShare, CriticalCommit = .9;
    public double CachedFraction => Total > 0 ? Math.Clamp((double)Math.Min(Cached, Total - Math.Min(Used, Total)) / Total, 0, 1) : 0;
    public double UsedFraction => Total > 0 ? Math.Clamp((double)Used / Total, 0, 1) : 0;
    public ulong Free => Total - Math.Min(Used, Total);
    public double FreeFraction => Total > 0 ? 1 - UsedFraction : 0;
    public double Shown(bool free) => free ? FreeFraction : UsedFraction;
    public double CommitFraction => CommitLimit > 0 ? Math.Clamp((double)CommitUsed / CommitLimit, 0, 1) : 0;
    public MemoryLevel Level => UsedFraction >= CriticalUsed || CommitFraction >= CriticalCommit ? MemoryLevel.Critical
        : UsedFraction >= ElevatedUsed || CommitFraction >= ElevatedCommit ? MemoryLevel.Elevated : MemoryLevel.Normal;
}

public sealed record NetworkSample(double DownBytesPerSecond, double UpBytesPerSecond)
{
    public double? DownTotalBytes { get; init; }
    public double? UpTotalBytes { get; init; }
    public TrafficPeriod TotalPeriod { get; init; }
}

// memory in use) against ElevatedShare and CriticalShare, memory also by its commit charge (MemorySample.Level), and a rate
public static class ReadingLevels
{
    public const double ElevatedShare = .8, CriticalShare = .92;
    public const double ElevatedRate = 10_000_000, CriticalRate = 50_000_000;

    public static MemoryLevel OfShare(double share) => share >= CriticalShare ? MemoryLevel.Critical : share >= ElevatedShare ? MemoryLevel.Elevated : MemoryLevel.Normal;
    public static MemoryLevel OfRate(double bytesPerSecond) =>
        bytesPerSecond >= CriticalRate ? MemoryLevel.Critical : bytesPerSecond >= ElevatedRate ? MemoryLevel.Elevated : MemoryLevel.Normal;

    public static MemoryLevel Of(CompactMonitorItems item, MonitorSnapshot? snapshot) => item switch
    {
        CompactMonitorItems.Columns => snapshot?.Cpu.OrDefault is { Cores.Count: > 0 } cores ? OfShare(Busiest(cores.Cores)) : MemoryLevel.Normal,
        CompactMonitorItems.Cpu => snapshot?.Cpu.OrDefault is { } cpu ? OfShare(cpu.Usage) : MemoryLevel.Normal,
        CompactMonitorItems.Memory => snapshot?.Memory.OrDefault?.Level ?? MemoryLevel.Normal,
        CompactMonitorItems.Gpu => snapshot?.Gpu.OrDefault is { } gpu ? OfShare(gpu.Usage) : MemoryLevel.Normal,
        CompactMonitorItems.Download => snapshot?.Network.OrDefault is { } down ? OfRate(down.DownBytesPerSecond) : MemoryLevel.Normal,
        CompactMonitorItems.Upload => snapshot?.Network.OrDefault is { } up ? OfRate(up.UpBytesPerSecond) : MemoryLevel.Normal,
        CompactMonitorItems.Storage => snapshot is not null && Core.Storage.System(snapshot.Storage, Core.Storage.WindowsLetter) is { } drive ? OfShare(drive.UsedFraction) : MemoryLevel.Normal,
        _ => MemoryLevel.Normal
    };

    private static double Busiest(IReadOnlyList<CoreSample> cores)
    {
        double most = double.NaN;
        for (int i = 0; i < cores.Count; i++) if (double.IsNaN(most) || cores[i].Usage > most) most = cores[i].Usage;
        return most;
    }
}

public sealed record GpuEngine(string Kind, double Usage);

public sealed record GpuSample(double Usage, Reading<ulong> DedicatedBytes)
{
    public double EngineUsage { get; init; }
    public string? UsageSource { get; init; }
    public double? DriverWatts { get; init; }
    public double? DriverTemperature { get; init; }
    public uint VendorId { get; init; }
    public string? Location { get; init; }
    public double? Temperature { get; init; }
    public string? TemperatureFrom { get; init; }
    public string? TemperatureKind { get; init; }
    public IReadOnlyList<GpuEngine> Engines { get; init; } = [];
    public Reading<ulong> SharedBytes { get; init; } = Reading<ulong>.Unavailable("");
    public string? Name { get; init; }
    public ulong? DedicatedTotal { get; init; }
    public ulong Luid { get; init; }
    public string Key { get; init; } = "";
    public string LegacyKey { get; init; } = "";
    public GpuKind Kind { get; init; }
    public bool NoReadings { get; init; }
    public IReadOnlyList<double> History { get; init; } = [];
    public double? DedicatedFraction => DedicatedBytes.TryGet(out var used) && DedicatedTotal is { } total && total > 0 ? Math.Clamp((double)used / total, 0, 1) : null;
}

public static class GpuEngines
{
    private static readonly string[] Known = ["3D", "Compute", "Copy", "VideoDecode", "VideoEncode", "VideoProcessing"];
    public static string Kind(string engineType)
    {
        int cut = engineType.LastIndexOf('_');
        return cut > 0 && int.TryParse(engineType.AsSpan(cut + 1), out _) ? engineType[..cut] : engineType;
    }
    public static IReadOnlyList<GpuEngine> Order(IEnumerable<GpuEngine> engines) => engines
        .GroupBy(engine => Kind(engine.Kind), StringComparer.OrdinalIgnoreCase).Select(group => new GpuEngine(group.Key, Math.Clamp(group.Max(e => e.Usage), 0, 1)))
        .OrderBy(engine => Array.FindIndex(Known, known => known.Equals(engine.Kind, StringComparison.OrdinalIgnoreCase)) is var i and >= 0 ? i : Known.Length)
        .ThenBy(engine => engine.Kind, StringComparer.OrdinalIgnoreCase).ToList();
    public static string Label(string kind) => kind switch
    {
        "3D" => "3D", "Compute" => Loc.S("systemmonitor.compute"), "Copy" => Loc.S("common.copy"), "VideoDecode" => Loc.S("systemmonitor.video_decode"),
        "VideoEncode" => Loc.S("systemmonitor.video_encode"), "VideoProcessing" => Loc.S("systemmonitor.video_processing"), _ => kind
    };
    public static string Short(string kind) => kind switch
    { "3D" => "3D", "Compute" => "CMP", "Copy" => "CPY", "VideoDecode" => "DEC", "VideoEncode" => "ENC", "VideoProcessing" => "VP", _ => kind.Length <= 3 ? kind : kind[..3].ToUpperInvariant() };
}

public sealed record ProcessMember(string Name, double CpuPercent, ulong MemoryBytes, double? GpuPercent = null);

public enum ProcessSort { Cpu, Memory, Gpu }

public sealed record ProcessSample(int Pid, string Name, double CpuPercent, ulong MemoryBytes, string? AppKey = null, string? Path = null)
{
    public double? GpuPercent { get; init; }
    public IReadOnlyList<ProcessMember> Members { get; init; } = [];
    public string Id => AppKey ?? "pid " + Pid;

    public static IReadOnlyList<ProcessSample> Folded(IEnumerable<ProcessSample> list, ProcessSort sort, GpuProcessUsage? gpu = null)
        => Rank(Groups(list, gpu), sort);

    public static ProcessList FoldedRanks(IEnumerable<ProcessSample> list, GpuProcessUsage? gpu)
    {
        var groups = Groups(list, gpu);
        return new(Rank(groups, ProcessSort.Cpu), Rank(groups, ProcessSort.Memory), Rank(groups, ProcessSort.Gpu));
    }

    private readonly record struct Group(ProcessSample First, ProcessSample[]? Processes, double Cpu, ulong Memory, double? Gpu);

    private static List<Group> Groups(IEnumerable<ProcessSample> list, GpuProcessUsage? gpu)
    {
        var groups = new List<Group>();
        foreach (var app in list.GroupBy(sample => sample.Id, StringComparer.OrdinalIgnoreCase))
        {
            var first = app.First();
            if (app.Count() == 1) groups.Add(new(first, null, 0, 0, null));
            else groups.Add(new(first, app.ToArray(), app.Sum(p => p.CpuPercent), (ulong)app.Sum(p => (decimal)p.MemoryBytes),
                gpu?.Of(app.Select(p => p.Pid))));
        }
        return groups;
    }

    private static List<ProcessSample> Rank(List<Group> groups, ProcessSort sort)
    {
        int Heavier(ProcessSample first, ProcessSample second) => sort switch
        {
            ProcessSort.Cpu when first.CpuPercent != second.CpuPercent => second.CpuPercent.CompareTo(first.CpuPercent),
            ProcessSort.Gpu when (first.GpuPercent ?? 0) != (second.GpuPercent ?? 0) => (second.GpuPercent ?? 0).CompareTo(first.GpuPercent ?? 0),
            ProcessSort.Memory when first.MemoryBytes != second.MemoryBytes => second.MemoryBytes.CompareTo(first.MemoryBytes),
            ProcessSort.Cpu => second.MemoryBytes.CompareTo(first.MemoryBytes),
            ProcessSort.Gpu => second.CpuPercent.CompareTo(first.CpuPercent),
            _ => second.CpuPercent.CompareTo(first.CpuPercent)
        };
        Comparison<ProcessSample> compare = Heavier;
        var entries = new List<ProcessSample>(groups.Count);
        foreach (var group in groups)
        {
            if (group.Processes is not { } processes) { entries.Add(group.First); continue; }
            var ranked = (ProcessSample[])processes.Clone();
            Array.Sort(ranked, compare);
            var head = ranked[0];
            entries.Add(head.AppKey is null ? head : head with
            {
                CpuPercent = group.Cpu, MemoryBytes = group.Memory, GpuPercent = group.Gpu,
                Members = Array.ConvertAll(ranked, sample => new ProcessMember(sample.Name, sample.CpuPercent, sample.MemoryBytes, sample.GpuPercent))
            });
        }
        entries.Sort(compare);
        return entries;
    }
}

public sealed record ProcessList(IReadOnlyList<ProcessSample> Top, IReadOnlyList<ProcessSample> ByMemory, IReadOnlyList<ProcessSample> ByGpu)
{
    public bool GpuReadable { get; init; } = true;

    public ProcessSort Shown(ProcessSort sort) => sort == ProcessSort.Gpu && !GpuReadable ? ProcessSort.Cpu : sort;

    public IReadOnlyList<ProcessSample> Ranked(ProcessSort sort) => sort switch
    {
        ProcessSort.Memory => ByMemory,
        ProcessSort.Gpu => ByGpu,
        _ => Top
    };

    public ProcessSample? For(string id, ProcessSort sort)
    {
        if (Ranked(sort).FirstOrDefault(sample => sample.Id == id) is { } ranked) return ranked;
        return (sort == ProcessSort.Cpu ? null : Top.FirstOrDefault(sample => sample.Id == id))
            ?? (sort == ProcessSort.Memory ? null : ByMemory.FirstOrDefault(sample => sample.Id == id))
            ?? (sort == ProcessSort.Gpu ? null : ByGpu.FirstOrDefault(sample => sample.Id == id));
    }
}

public sealed record FrameSample(double PerSecond, string Program)
{
    public string? Path { get; init; }
    public double? Refresh { get; init; }
    public IReadOnlyList<double> History { get; init; } = [];
}

public sealed record MonitorSnapshot(DateTimeOffset Time, int LogicalProcessors, Reading<CpuSample> Cpu, Reading<MemorySample> Memory,
    Reading<NetworkSample> Network, Reading<GpuSample> Gpu, Reading<ProcessList> Processes)
{
    public IReadOnlyList<GpuSample> Gpus { get; init; } = [];
    public IReadOnlyList<double> DownHistory { get; init; } = [];
    public IReadOnlyList<double> UpHistory { get; init; } = [];
    public IReadOnlyList<double> CpuHistory { get; init; } = [];
    public IReadOnlyList<double> GpuHistory { get; init; } = [];
    public IReadOnlyList<StorageDrive> Storage { get; init; } = [];
    public Reading<PowerSample> Power { get; init; } = Reading<PowerSample>.Unavailable(Loc.S("monitorpanel.reading"));
    public Reading<BatterySample> Battery { get; init; } = Reading<BatterySample>.Unavailable(Loc.S("monitorpanel.reading"));
    public IReadOnlyList<double> PowerHistory { get; init; } = [];
    public PowerSummary? PowerSummary { get; init; }
    public PowerTrack CpuPower { get; init; } = PowerTrack.None;
    public PowerTrack GpuPower { get; init; } = PowerTrack.None;
    public Reading<FrameSample> Frames { get; init; } = Reading<FrameSample>.Unavailable(Loc.S("monitorpanel.reading"));
    public static MonitorSnapshot Empty(int logicalProcessors, string reason) => new(DateTimeOffset.Now, logicalProcessors,
        Reading<CpuSample>.Unavailable(reason), Reading<MemorySample>.Unavailable(reason), Reading<NetworkSample>.Unavailable(reason),
        Reading<GpuSample>.Unavailable(reason), Reading<ProcessList>.Unavailable(reason));
}

public sealed record PowerSummary(double Peak, double Average, int Count, double Seconds = 0);

public static class MonitorMetrics
{
    public static double? Usage((long Idle, long Kernel, long User) previous, (long Idle, long Kernel, long User) current)
    {
        long idle = current.Idle - previous.Idle, total = current.Kernel - previous.Kernel + current.User - previous.User;
        if (idle < 0 || total <= 0 || idle > total * 1.05) return null;
        return Math.Clamp(1 - (double)idle / total, 0, 1);
    }
    public static double? Rate(ulong previous, ulong current, double seconds)
        => seconds > 0 && current >= previous ? (current - previous) / seconds : null;
    public static double? CpuPercent(long previous, long current, double seconds)
        => seconds > 0 && current >= previous ? (current - previous) / (seconds * 10_000_000) * 100 : null;
}

public sealed class ProcessorShares
{
    private readonly Dictionary<(int Group, int Number), double> _last = [];

    public IReadOnlyDictionary<(int Group, int Number), double> Fill(IReadOnlyDictionary<(int Group, int Number), double> read)
    {
        if (read.Count == 0) return read;
        foreach (var (key, value) in read) _last[key] = value;
        return _last;
    }
}
