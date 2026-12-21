using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using EdgeBar.Core;

namespace EdgeBar.Native;

internal sealed class CpuProvider
{
    private const string BusyPath = @"\Processor Information(*)\% Processor Time";
    private const string HypervisorBusyPath = @"\Hyper-V Hypervisor Logical Processor(*)\% Total Run Time";
    private const string HvPrefix = "Hv LP ";
    private const string PerformancePath = @"\Processor Information(*)\% Processor Performance";
    private const string BasePath = @"\Processor Information(*)\Processor Frequency";
    private readonly ICounterSource? _pdh;
    private readonly Func<(long Idle, long Kernel, long User)[]?> _kernelTimes;
    private readonly bool _checkHypervisor;
    private bool _busy, _hypervisor, _frequency, _attached;
    private bool _busyReads, _usingHypervisor, _sharesFromHypervisor;
    private readonly Dictionary<(int Group, int Number), CpuTopology.CoreKind> _kinds;
    private readonly List<(int Group, int Number)> _topologyKeys;
    private readonly Dictionary<int, double> _highest = [];
    private ProcessorShares _shares = new();
    private (long Idle, long Kernel, long User)[] _previousTimes = [];
    private Reading<CpuSample> _last = Reading<CpuSample>.Unavailable(Why.Waiting);
    private readonly Dictionary<int, double> _timeUsage = [];
    private readonly Dictionary<(int Group, int Number), double> _performance = [], _nominal = [], _rawBusy = [];
    private readonly List<(int Group, int Number)> _processors = [], _mapKeys = [];
    private readonly List<(int Index, double Value)> _hvParsed = [];
    private readonly Dictionary<int, int> _counters = [];

    public CpuProvider(ICounterSource? pdh, Func<(long Idle, long Kernel, long User)[]?>? kernelTimes = null,
        bool? hypervisor = null, Dictionary<(int Group, int Number), CpuTopology.CoreKind>? kinds = null)
    {
        _pdh = pdh;
        _kernelTimes = kernelTimes ?? KernelTimes;
        _checkHypervisor = hypervisor ?? (X86Base.IsSupported && (X86Base.CpuId(1, 0).Ecx & int.MinValue) != 0);
        _kinds = kinds ?? CpuTopology.Read();
        _topologyKeys = [.. _kinds.Keys.OrderBy(key => key)];
    }

    public bool Attached => _attached;

    public void Attach()
    {
        if (_attached) return;
        _attached = true;
        _hypervisor = _checkHypervisor && _pdh?.Add(HypervisorBusyPath) == true;
        _busy = _pdh?.Add(BusyPath) == true;
        _frequency = _pdh?.Add(PerformancePath) == true & _pdh?.Add(BasePath) == true;
        _pdh?.Collect();
    }

    public Reading<CpuSample> Sample(bool pdhCollected)
    {
        var times = _busyReads ? null : _kernelTimes();
        _timeUsage.Clear();
        if (times is not null)
        {
            if (_previousTimes.Length == times.Length)
                for (int i = 0; i < times.Length; i++) if (MonitorMetrics.Usage(_previousTimes[i], times[i]) is { } usage) _timeUsage[i] = usage;
            _previousTimes = times;
        }
        IReadOnlyList<(string, double)> performanceValues = pdhCollected && _frequency ? _pdh!.Read(PerformancePath) : [];
        IReadOnlyList<(string, double)> nominalValues = pdhCollected && _frequency ? _pdh!.Read(BasePath) : [];
        Processors(performanceValues, _performance);
        Processors(nominalValues, _nominal);

        _rawBusy.Clear();
        if (pdhCollected && _hypervisor)
        {
            IReadOnlyList<(int Group, int Number)> mapKeys;
            if (_nominal.Count > 0)
            {
                _mapKeys.Clear();
                foreach (var key in _nominal.Keys) _mapKeys.Add(key);
                _mapKeys.Sort();
                mapKeys = _mapKeys;
            }
            else mapKeys = _topologyKeys;
            HypervisorProcessors(_pdh!.Read(HypervisorBusyPath), mapKeys, _hvParsed, _rawBusy);
        }
        bool fromHypervisor = _rawBusy.Count > 0;
        if (fromHypervisor) _usingHypervisor = true;
        else if (pdhCollected && _busy)
        {
            if (_usingHypervisor) _usingHypervisor = false;
            else Processors(_pdh!.Read(BusyPath), _rawBusy);
        }
        if (_rawBusy.Count > 0 && fromHypervisor != _sharesFromHypervisor)
        {
            _shares = new ProcessorShares();
            _sharesFromHypervisor = fromHypervisor;
        }
        var busy = _shares.Fill(_rawBusy);
        _busyReads = busy.Count > 0;
        if (_busyReads) _previousTimes = [];

        _processors.Clear();
        if (busy.Count > 0)
        {
            foreach (var key in busy.Keys) _processors.Add(key);
            _processors.Sort();
        }
        else if (times is not null)
        {
            for (int index = 0; index < times.Length; index++) _processors.Add((0, index));
        }
        if (_processors.Count == 0 || busy.Count == 0 && _timeUsage.Count == 0) return _last;
        _counters.Clear();
        var cores = new List<CoreSample>(_processors.Count);
        for (int logical = 0; logical < _processors.Count; logical++)
        {
            var key = _processors[logical];
            int group, number;
            CoreTier tier;
            int? thread;
            if (_kinds.TryGetValue(key, out var kind))
            {
                (group, tier, number, thread) = (kind.Group, kind.Tier, kind.Number, kind.Thread);
            }
            else
            {
                group = 0;
                tier = CoreTier.Unknown;
                number = _counters[0] = _counters.GetValueOrDefault(0) + 1;
                thread = null;
            }
            double usage = busy.TryGetValue(key, out var percent) ? Math.Clamp(percent / 100, 0, 1)
                : _timeUsage.TryGetValue(key.Number, out var kernelBusy) && key.Group == 0 ? kernelBusy : 0;
            Reading<double> frequency = Reading<double>.Unavailable(Missing);
            double? top = null;
            if (_performance.TryGetValue(key, out var share) && _nominal.TryGetValue(key, out var baseMhz) && baseMhz > 0)
            {
                double mhz = baseMhz * share / 100;
                frequency = mhz;
                _highest[group] = Math.Max(_highest.GetValueOrDefault(group, baseMhz), mhz);
                top = _highest[group];
            }
            cores.Add(new CoreSample(logical, group, tier, number, usage, frequency, top, thread));
        }
        cores.Sort((a, b) => a.Group != b.Group ? a.Group.CompareTo(b.Group) : a.Id.CompareTo(b.Id));
        var overall = Total(performanceValues) is { } p && Total(nominalValues) is { } n && n > 0 ? Reading<double>.Of(n * p / 100) : Reading<double>.Unavailable(Missing);
        return _last = new CpuSample(cores, overall);
    }

    private string Missing => _frequency ? Why.NoFrequency : _attached ? Why.NoCounters : Why.Waiting;

    public void Forget() => _last = Reading<CpuSample>.Unavailable(Why.Waiting);

    public void Prime(bool pdhCollected)
    {
        _previousTimes = [];
        _busyReads = false;
        _usingHypervisor = false;
        _sharesFromHypervisor = false;
        Forget();
        Sample(pdhCollected);
        _shares = new ProcessorShares();
        _usingHypervisor = false;
        _sharesFromHypervisor = false;
        Forget();
    }

    private static void Processors(IReadOnlyList<(string Instance, double Value)> values, Dictionary<(int Group, int Number), double> result)
    {
        result.Clear();
        for (int i = 0; i < values.Count; i++)
        {
            var (instance, value) = values[i];
            int comma = instance.IndexOf(',');
            if (comma > 0 && int.TryParse(instance.AsSpan(0, comma), out int group) && int.TryParse(instance.AsSpan(comma + 1), out int number))
                result[(group, number)] = value;
        }
    }

    private static void HypervisorProcessors(
        IReadOnlyList<(string Instance, double Value)> values, IReadOnlyList<(int Group, int Number)> orderedKeys,
        List<(int Index, double Value)> parsed, Dictionary<(int Group, int Number), double> result)
    {
        parsed.Clear();
        result.Clear();
        for (int i = 0; i < values.Count; i++)
        {
            var (instance, value) = values[i];
            if (instance.StartsWith(HvPrefix, StringComparison.Ordinal) && int.TryParse(instance.AsSpan(HvPrefix.Length), out int index) && index >= 0)
                parsed.Add((index, value));
        }
        if (parsed.Count == 0) return;
        bool useKeys = orderedKeys.Count > 0 && (orderedKeys.Count == parsed.Count || orderedKeys[^1].Group > 0);
        for (int i = 0; i < parsed.Count; i++)
        {
            var (index, value) = parsed[i];
            var key = useKeys && index < orderedKeys.Count ? orderedKeys[index] : (index / 64, index % 64);
            result[key] = value;
        }
    }

    private static double? Total(IReadOnlyList<(string Instance, double Value)> values)
    {
        for (int i = 0; i < values.Count; i++) if (values[i].Instance == "_Total") return values[i].Value;
        return null;
    }

    private static (long Idle, long Kernel, long User)[]? KernelTimes()
    {
        int count = Math.Min(Environment.ProcessorCount, 64);
        const int Entry = 48;
        var buffer = Marshal.AllocHGlobal(count * Entry);
        try
        {
            if (NtQuerySystemInformation(8, buffer, count * Entry, out int length) != 0) return null;
            var times = new (long, long, long)[Math.Min(count, length / Entry)];
            for (int i = 0; i < times.Length; i++)
                times[i] = (Marshal.ReadInt64(buffer, i * Entry), Marshal.ReadInt64(buffer, i * Entry + 8), Marshal.ReadInt64(buffer, i * Entry + 16));
            return times;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int informationClass, IntPtr buffer, int length, out int returnLength);
}

internal static class CpuTopology
{
    internal readonly record struct CoreKind(int Group, CoreTier Tier, int Number, int? Thread);

    public static Dictionary<(int Group, int Number), CoreKind> Read()
    {
        var cpus = new Dictionary<(int Group, int Number), (int Core, int Efficiency)>();
        try
        {
            GetSystemCpuSetInformation(IntPtr.Zero, 0, out uint length, IntPtr.Zero, 0);
            if (length == 0) return [];
            var buffer = Marshal.AllocHGlobal((int)length);
            try
            {
                if (!GetSystemCpuSetInformation(buffer, length, out length, IntPtr.Zero, 0)) return [];
                for (int offset = 0; offset + 20 <= length;)
                {
                    int size = Marshal.ReadInt32(buffer, offset);
                    if (size <= 0) break;
                    if (Marshal.ReadInt32(buffer, offset + 4) == 0)
                        cpus[(Marshal.ReadInt16(buffer, offset + 12), Marshal.ReadByte(buffer, offset + 14))] =
                            (Marshal.ReadByte(buffer, offset + 15), Marshal.ReadByte(buffer, offset + 18));
                    offset += size;
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { MonitorLog.Note("cpu topology", ex); return []; }
        return Classify(cpus);
    }

    public static Dictionary<(int Group, int Number), CoreKind> Classify(IReadOnlyDictionary<(int Group, int Number), (int Core, int Efficiency)> cpus)
    {
        if (cpus.Count == 0) return [];
        var ranks = cpus.Values.Select(value => value.Efficiency).Distinct().OrderByDescending(value => value).ToList();
        var ordered = cpus.OrderBy(pair => pair.Key).ToList();
        var siblings = new Dictionary<(int TierGroup, int ProcGroup, int Core), int>();
        foreach (var (key, (core, efficiency)) in ordered)
        {
            int group = ranks.IndexOf(efficiency);
            var coreKey = (group, key.Group, core);
            siblings[coreKey] = siblings.GetValueOrDefault(coreKey) + 1;
        }
        var result = new Dictionary<(int Group, int Number), CoreKind>(ordered.Count);
        var logicalCounters = new Dictionary<int, int>();
        var coreCounters = new Dictionary<int, int>();
        var coreNumbers = new Dictionary<(int TierGroup, int ProcGroup, int Core), int>();
        var threadCounters = new Dictionary<(int TierGroup, int ProcGroup, int Core), int>();
        foreach (var (key, (core, efficiency)) in ordered)
        {
            int group = ranks.IndexOf(efficiency);
            var tier = ranks.Count < 2 ? CoreTier.Unknown : group == 0 ? CoreTier.Performance : group == ranks.Count - 1 ? CoreTier.Efficiency : CoreTier.Unknown;
            if (tier == CoreTier.Unknown)
            {
                int number = logicalCounters[group] = logicalCounters.GetValueOrDefault(group) + 1;
                result[key] = new(group, tier, number, null);
            }
            else
            {
                var coreKey = (group, key.Group, core);
                if (!coreNumbers.TryGetValue(coreKey, out int coreNum))
                    coreNumbers[coreKey] = coreNum = coreCounters[group] = coreCounters.GetValueOrDefault(group) + 1;
                int threadIndex = threadCounters[coreKey] = threadCounters.GetValueOrDefault(coreKey) + 1;
                int? thread = siblings[coreKey] > 1 ? threadIndex : null;
                result[key] = new(group, tier, coreNum, thread);
            }
        }
        return result;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetSystemCpuSetInformation(IntPtr information, uint bufferLength, out uint returnedLength, IntPtr process, uint flags);
}
