namespace EdgeBar.Core;

public enum GpuKind { Unknown, Integrated, Discrete }

public sealed record GpuAdapter(ulong Luid, string Name, uint VendorId, uint DeviceId, uint SubSystemId, ulong DedicatedTotal, GpuKind Kind, bool Software = false)
{
    public string Key { get; init; } = "";
    public string? Location { get; init; }
    public string LegacyKey { get; init; } = "";
}

public sealed class GpuTotals
{
    public Dictionary<string, double> Engines { get; } = [];
    public double? Dedicated { get; set; }
    public double? Shared { get; set; }
    public double Usage
    {
        get
        {
            double most = 0;
            foreach (var value in Engines.Values) most = Math.Max(most, value);
            return most;
        }
    }
}

public sealed class GpuCounters
{
    private readonly HashSet<string> _types = [];
    private readonly Dictionary<(ulong Luid, int Physical, int Engine), (string Type, double Value)> _engines = [];
    private readonly Dictionary<(ulong Luid, int Physical, int Engine), int> _engineIndex = [];
    private readonly List<(int Pid, int Engine, double Value)> _processShares = [];

    public GpuProcessUsage? ProcessUsage { get; private set; }

    public void ForgetProcessUsage() => ProcessUsage = null;

    public Dictionary<ulong, GpuTotals> Sum(IReadOnlyList<(string Instance, double Value)> engines,
        IReadOnlyList<(string Instance, double Value)> dedicated, IReadOnlyList<(string Instance, double Value)> shared)
        => Sum(engines, dedicated, shared, includeProcesses: true);

    public Dictionary<ulong, GpuTotals> Sum(IReadOnlyList<(string Instance, double Value)> engines,
        IReadOnlyList<(string Instance, double Value)> dedicated, IReadOnlyList<(string Instance, double Value)> shared, bool includeProcesses)
    {
        var totals = new Dictionary<ulong, GpuTotals>();
        var types = _types.GetAlternateLookup<ReadOnlySpan<char>>();
        _engines.Clear();
        _engineIndex.Clear();
        _processShares.Clear();
        for (int i = 0; i < engines.Count; i++)
        {
            var (instance, value) = engines[i];
            if (GpuReadings.Luid(instance) is not { } luid) continue;
            int at = instance.IndexOf("engtype_", StringComparison.Ordinal);
            var span = at < 0 ? ReadOnlySpan<char>.Empty : instance.AsSpan(at + 8);
            if (!types.TryGetValue(span, out var type)) { type = span.ToString(); _types.Add(type); }
            int physical = Number(instance, "_phys_"), engine = Number(instance, "_eng_");
            var key = (luid, physical, engine);
            _engines[key] = (type, (_engines.TryGetValue(key, out var known) ? known.Value : 0) + value);
            if (includeProcesses && value > 0 && GpuReadings.Pid(instance) is { } pid)
            {
                if (!_engineIndex.TryGetValue(key, out int index)) _engineIndex[key] = index = _engineIndex.Count;
                _processShares.Add((pid, index, value));
            }
        }
        foreach (var ((luid, _, _), (type, value)) in _engines)
        {
            var adapter = Totals(totals, luid);
            adapter.Engines[type] = Math.Max(adapter.Engines.GetValueOrDefault(type), value);
        }
        ProcessUsage = !includeProcesses ? null : _processShares.Count == 0 ? GpuProcessUsage.None : new GpuProcessUsage(_processShares);
        for (int i = 0; i < dedicated.Count; i++)
            if (GpuReadings.Luid(dedicated[i].Instance) is { } luid && totals.TryGetValue(luid, out var adapter)) adapter.Dedicated = (adapter.Dedicated ?? 0) + dedicated[i].Value;
        for (int i = 0; i < shared.Count; i++)
            if (GpuReadings.Luid(shared[i].Instance) is { } luid && totals.TryGetValue(luid, out var adapter)) adapter.Shared = (adapter.Shared ?? 0) + shared[i].Value;
        return totals;
    }
    private static GpuTotals Totals(Dictionary<ulong, GpuTotals> totals, ulong luid)
    {
        if (!totals.TryGetValue(luid, out var adapter)) totals[luid] = adapter = new GpuTotals();
        return adapter;
    }
    private static int Number(string instance, string part)
    {
        int at = instance.IndexOf(part, StringComparison.Ordinal);
        if (at < 0) return -1;
        var rest = instance.AsSpan(at + part.Length);
        int end = rest.IndexOf('_');
        return int.TryParse(end < 0 ? rest : rest[..end], out int number) ? number : -1;
    }
}

public sealed class GpuProcessUsage
{
    private readonly Dictionary<int, List<(int Engine, double Value)>> _byPid = [];

    public static GpuProcessUsage None { get; } = new([]);

    public GpuProcessUsage(IEnumerable<(int Pid, int Engine, double Value)> shares)
    {
        foreach (var (pid, engine, value) in shares)
        {
            if (!(value > 0)) continue;
            if (!_byPid.TryGetValue(pid, out var engines)) _byPid[pid] = engines = [];
            int at = engines.FindIndex(entry => entry.Engine == engine);
            if (at < 0) engines.Add((engine, value)); else engines[at] = (engine, engines[at].Value + value);
        }
    }

    public double Of(int pid)
    {
        double most = 0;
        if (_byPid.TryGetValue(pid, out var engines)) foreach (var (_, value) in engines) most = Math.Max(most, value);
        return most;
    }

    public double Of(IEnumerable<int> pids)
    {
        Dictionary<int, double>? sums = null;
        foreach (int pid in pids)
        {
            if (!_byPid.TryGetValue(pid, out var engines)) continue;
            sums ??= [];
            foreach (var (engine, value) in engines) sums[engine] = sums.GetValueOrDefault(engine) + value;
        }
        return sums is null ? 0 : sums.Values.Max();
    }
}

public static class GpuReadings
{
    public const ulong IntegratedBelow = 1UL << 30;

    public static int? Pid(ReadOnlySpan<char> instance)
    {
        if (!instance.StartsWith("pid_", StringComparison.Ordinal)) return null;
        var rest = instance[4..];
        int end = rest.IndexOf('_');
        return int.TryParse(end < 0 ? rest : rest[..end], out int pid) ? pid : null;
    }

    public static ulong? Luid(ReadOnlySpan<char> instance)
    {
        int at = instance.IndexOf("luid_0x", StringComparison.Ordinal);
        if (at < 0) return null;
        var rest = instance[(at + 7)..];
        int split = rest.IndexOf("_0x", StringComparison.Ordinal);
        if (split <= 0) return null;
        var lowText = rest[(split + 3)..];
        int end = lowText.IndexOf('_');
        if (end >= 0) lowText = lowText[..end];
        return uint.TryParse(rest[..split], System.Globalization.NumberStyles.AllowHexSpecifier, null, out uint high)
            && uint.TryParse(lowText, System.Globalization.NumberStyles.AllowHexSpecifier, null, out uint low) ? (ulong)high << 32 | low : null;
    }
    public static string LuidText(ulong luid) => $"luid_0x{(uint)(luid >> 32):X8}_0x{(uint)luid:X8}";

    public static GpuKind KindOf(bool? integrated, ulong dedicated) => integrated switch
    {
        true => GpuKind.Integrated, false => GpuKind.Discrete, _ => dedicated < IntegratedBelow ? GpuKind.Integrated : GpuKind.Discrete
    };

    public static IReadOnlyList<GpuAdapter> Keyed(IEnumerable<GpuAdapter> adapters)
    {
        var counts = new Dictionary<string, int>();
        var keyed = new List<GpuAdapter>();
        foreach (var adapter in adapters.OrderBy(adapter => adapter.Luid))
        {
            string identity = Identity(adapter);
            int count = counts[identity] = counts.GetValueOrDefault(identity) + 1;
            string legacy = count == 1 ? identity : identity + "#" + count;
            keyed.Add(adapter with { Key = adapter.Location is { Length: > 0 } location ? identity + "@" + location : legacy, LegacyKey = legacy });
        }
        return keyed;
    }
    private static string Identity(GpuAdapter adapter) => adapter.VendorId != 0 ? $"{adapter.VendorId:X4}:{adapter.DeviceId:X4}:{adapter.SubSystemId:X8}"
        : adapter.Name.Length > 0 ? adapter.Name : LuidText(adapter.Luid);
    public static string? Location(uint bus, uint device, uint function) =>
        bus > 0xFFFF || device > 31 || function > 7 ? null : $"{bus}:{device}.{function}";

    public static List<GpuSample> Samples(Dictionary<ulong, GpuTotals> totals, IReadOnlyDictionary<ulong, GpuAdapter> adapters, bool described, string noMemory)
    {
        var samples = new List<GpuSample>(totals.Count);
        foreach (var (luid, total) in totals)
        {
            GpuAdapter? adapter = adapters.TryGetValue(luid, out var known) ? known : null;
            if (described && adapter is null || adapter?.Software == true) continue;
            var engines = new List<GpuEngine>(total.Engines.Count);
            foreach (var (type, value) in total.Engines) if (type.Length > 0) engines.Add(new GpuEngine(type, value / 100));
            double usage = Math.Clamp(total.Usage / 100, 0, 1);
            samples.Add(new GpuSample(usage, Bytes(total.Dedicated, noMemory))
            {
                EngineUsage = usage, VendorId = adapter?.VendorId ?? 0, Location = adapter?.Location,
                Engines = GpuEngines.Order(engines), SharedBytes = Bytes(total.Shared, noMemory),
                Name = adapter?.Name is { Length: > 0 } name ? name : null, DedicatedTotal = adapter?.DedicatedTotal is > 0 and var size ? size : null,
                Luid = luid, Key = adapter?.Key is { Length: > 0 } key ? key : LuidText(luid), LegacyKey = adapter?.LegacyKey ?? "", Kind = adapter?.Kind ?? GpuKind.Unknown
            });
        }
        if (described)
            foreach (var (luid, adapter) in adapters)
                if (!adapter.Software && !totals.ContainsKey(luid))
                    samples.Add(new GpuSample(0, Reading<ulong>.Unavailable(noMemory))
                    {
                        NoReadings = true, VendorId = adapter.VendorId, Location = adapter.Location,
                        SharedBytes = Reading<ulong>.Unavailable(noMemory), Name = adapter.Name.Length > 0 ? adapter.Name : null,
                        DedicatedTotal = adapter.DedicatedTotal > 0 ? adapter.DedicatedTotal : null, Luid = luid, Key = adapter.Key.Length > 0 ? adapter.Key : LuidText(luid),
                        LegacyKey = adapter.LegacyKey, Kind = adapter.Kind
                    });
        samples.Sort(static (a, b) => Rank(a.Kind) != Rank(b.Kind) ? Rank(a.Kind).CompareTo(Rank(b.Kind))
            : string.CompareOrdinal(a.Name ?? "", b.Name ?? "") is var byName and not 0 ? byName : a.Luid.CompareTo(b.Luid));
        return samples;
    }
    public static int Rank(GpuKind kind) => kind switch { GpuKind.Discrete => 0, GpuKind.Integrated => 1, _ => 2 };
    private static Reading<ulong> Bytes(double? bytes, string reason) => bytes is { } used ? (ulong)Math.Max(0, used) : Reading<ulong>.Unavailable(reason);
}

public static class GpuChoice
{
    public static GpuSample? Auto(IReadOnlyList<GpuSample> gpus, ulong previous)
    {
        GpuSample? discrete = null, before = null, busiest = null;
        foreach (var gpu in gpus)
        {
            if (gpu.NoReadings) continue;
            if (gpu.Kind == GpuKind.Discrete && (discrete is null || (gpu.DedicatedTotal ?? 0) > (discrete.DedicatedTotal ?? 0))) discrete = gpu;
            if (gpu.Luid == previous && previous != 0) before = gpu;
            if (busiest is null || gpu.Usage > busiest.Usage) busiest = gpu;
        }
        return discrete ?? before ?? busiest ?? (gpus.Count > 0 ? gpus[0] : null);
    }

    public static GpuSample? Saved(IReadOnlyList<GpuSample> gpus, string key, string? name) =>
        Find(gpus, gpu => (gpu.Key, gpu.LegacyKey, gpu.Name, gpu.Luid), key, name) is var at and >= 0 ? gpus[at] : null;

    public static int Find<T>(IReadOnlyList<T> items, Func<T, (string Key, string LegacyKey, string? Name, ulong Luid)> of, string key, string? name)
    {
        for (int i = 0; i < items.Count; i++) if (of(items[i]).Key == key) return i;
        if (key.IndexOf('@') is var at and > 0)
        {
            string identity = key[..at];
            return Named(items, of, name) is var named and >= 0 && of(items[named]).Key.Split('@')[0] != identity ? named : -1;
        }
        for (int i = 0; i < items.Count; i++) if (of(items[i]).LegacyKey is { Length: > 0 } legacy && legacy == key) return i;
        for (int i = 0; i < items.Count; i++) if (of(items[i]).Luid != 0 && GpuReadings.LuidText(of(items[i]).Luid) == key) return i;
        return Named(items, of, name);
    }
    private static int Named<T>(IReadOnlyList<T> items, Func<T, (string Key, string LegacyKey, string? Name, ulong Luid)> of, string? name)
    {
        if (name is not { Length: > 0 }) return -1;
        int named = -1, count = 0;
        for (int i = 0; i < items.Count; i++) if (of(items[i]).Name == name) { named = i; count++; }
        return count == 1 ? named : -1;
    }

    public static GpuSample? Resolve(IReadOnlyList<GpuSample> gpus, string? key, string? name, ulong previousAuto, out bool automatic, out string? upgrade)
    {
        var saved = key is null ? null : Saved(gpus, key, name);
        automatic = saved is null;
        upgrade = saved is not null && saved.Key != key && saved.Key.Length > 0 ? saved.Key : null;
        return saved ?? Auto(gpus, previousAuto);
    }
    public static GpuSample? Resolve(IReadOnlyList<GpuSample> gpus, string? key, string? name, ulong previousAuto, out bool automatic)
        => Resolve(gpus, key, name, previousAuto, out automatic, out _);

    public static GpuSample? Next(IReadOnlyList<GpuSample> gpus, GpuSample current)
    {
        for (int i = 0; i < gpus.Count; i++) if (gpus[i].Luid == current.Luid) return gpus[(i + 1) % gpus.Count];
        return gpus.Count > 0 ? gpus[0] : null;
    }

    public static string KindName(GpuKind kind) => kind switch
    {
        GpuKind.Discrete => Loc.S("gpuadapters.discrete"), GpuKind.Integrated => Loc.S("gpuadapters.integrated"), _ => ""
    };
    public static string Describe(string? name, GpuKind kind)
    {
        string shown = name is { Length: > 0 } ? name : "GPU", word = KindName(kind);
        return word.Length == 0 ? shown : Loc.S("gpuadapters.text", shown, word);
    }
}

public sealed class GpuDescriptions
{
    public const double FirstPause = 5, LongestPause = 600;
    private readonly Func<(IReadOnlyDictionary<ulong, GpuAdapter> Adapters, bool Described, bool Complete)> _read;
    private IReadOnlyDictionary<ulong, GpuAdapter> _adapters = new Dictionary<ulong, GpuAdapter>();
    private readonly Dictionary<ulong, (double At, double Pause)> _waiting = [];
    private double _retryAt = double.NegativeInfinity, _pause;

    public GpuDescriptions(Func<(IReadOnlyDictionary<ulong, GpuAdapter> Adapters, bool Described, bool Complete)> read, double now)
    {
        _read = read;
        Read([], now);
    }

    public bool Described { get; private set; }
    public int Reads { get; private set; }
    public IReadOnlyDictionary<ulong, GpuAdapter> Adapters => _adapters;

    public IReadOnlyDictionary<ulong, GpuAdapter> For(IReadOnlyCollection<ulong> luids, double now)
    {
        bool due = !Described && now >= _retryAt;
        foreach (var luid in luids)
            if (!_adapters.ContainsKey(luid) && (!_waiting.TryGetValue(luid, out var wait) || now >= wait.At)) due = true;
        if (due) Read(luids, now);
        if (_waiting.Count > 0) foreach (var luid in _waiting.Keys.Where(luid => !luids.Contains(luid)).ToList()) _waiting.Remove(luid);
        return _adapters;
    }

    private void Read(IReadOnlyCollection<ulong> luids, double now)
    {
        Reads++;
        var (adapters, described, complete) = _read();
        if (described)
        {
            if (!complete && _adapters.Count > 0)
            {
                var merged = new Dictionary<ulong, GpuAdapter>(adapters);
                foreach (var (luid, adapter) in _adapters) merged.TryAdd(luid, adapter);
                adapters = merged;
            }
            _adapters = adapters; Described = true; _pause = 0;
        }
        else if (!Described) { _pause = Math.Clamp(_pause * 2, FirstPause, LongestPause); _retryAt = now + _pause; }
        foreach (var luid in luids)
        {
            if (_adapters.ContainsKey(luid)) { _waiting.Remove(luid); continue; }
            var pause = Math.Clamp((_waiting.TryGetValue(luid, out var wait) ? wait.Pause : 0) * 2, FirstPause, LongestPause);
            _waiting[luid] = (now + pause, pause);
        }
    }
}
