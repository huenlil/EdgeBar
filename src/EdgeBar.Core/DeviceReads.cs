using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdgeBar.Core;

public sealed class DeviceReadEntry
{
    public string Device { get; set; } = "";
    public string? Way { get; set; }
    public string? Collection { get; set; }
    public DateTimeOffset? Found { get; set; }
    public List<string> Bad { get; set; } = [];
    public bool Stopped { get; set; }
}

public sealed class DeviceReadBook
{
    public const int ProbeRounds = 3, MissesBeforeRecheck = 20, HarmToStop = 2, MaximumEntries = 512, AgainLimit = 8;
    public const long AgainMs = 30 * 60_000;
    public static readonly long[] RetryMs = [5 * 60_000, 30 * 60_000];

    private sealed class Run { public int Rounds; public long Next; public int Misses; public bool Rechecked; public long Last; public int Again; }
    private readonly Dictionary<string, DeviceReadEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Run> _runs = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public bool Dirty { get; private set; }

    public enum Kind { None, Kept, Recheck, Probe }
    public readonly record struct Ask(Kind Kind, IReadOnlyList<string> Ways, string? Kept = null);

    public static DeviceReadBook Parse(string? json)
    {
        var book = new DeviceReadBook();
        if (string.IsNullOrWhiteSpace(json)) return book;
        try
        {
            var entries = JsonSerializer.Deserialize<List<DeviceReadEntry>>(json, Options) ?? [];
            foreach (var entry in entries.Where(entry => entry is not null && !string.IsNullOrWhiteSpace(entry.Device)).Take(MaximumEntries))
            {
                entry.Bad = [.. (entry.Bad ?? []).Where(way => !string.IsNullOrWhiteSpace(way)).Distinct()];
                book._entries[entry.Device] = entry;
            }
        }
        catch (JsonException) { }
        return book;
    }

    public string Serialize()
    {
        lock (_gate)
        {
            Dirty = false;
            return JsonSerializer.Serialize(_entries.Values.OrderBy(entry => entry.Device, StringComparer.OrdinalIgnoreCase).ToList(), Options);
        }
    }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public DeviceReadEntry? Entry(string device)
    {
        lock (_gate) return _entries.TryGetValue(device, out var entry)
            ? new DeviceReadEntry { Device = entry.Device, Way = entry.Way, Collection = entry.Collection, Found = entry.Found, Bad = [.. entry.Bad], Stopped = entry.Stopped }
            : null;
    }
    public string? KeptCollection(string device) { lock (_gate) return _entries.TryGetValue(device, out var entry) && entry.Way is not null ? entry.Collection : null; }
    public bool Stopped(string device) { lock (_gate) return _entries.TryGetValue(device, out var entry) && entry.Stopped; }

    public Ask Plan(string device, string collection, IReadOnlyList<string> ways, long now, bool keptPresent)
    {
        lock (_gate)
        {
            _entries.TryGetValue(device, out var entry);
            if (entry?.Stopped == true) return new(Kind.None, []);
            var usable = entry is null ? ways : [.. ways.Where(way => !entry.Bad.Contains(way))];
            if (usable.Count == 0) return new(Kind.None, []);
            var run = RunOf(device, collection);
            if (entry?.Way is { } way && keptPresent)
            {
                if (!string.Equals(entry.Collection, collection, StringComparison.OrdinalIgnoreCase)) return new(Kind.None, []);
                if (ways.Contains(way))
                {
                    if (run.Misses >= MissesBeforeRecheck && !run.Rechecked && usable.Count > 1)
                        return new(Kind.Recheck, [way, .. usable.Where(other => other != way)], way);
                    return new(Kind.Kept, [way], way);
                }
            }
            if (run.Rounds >= ProbeRounds || now < run.Next) return new(Kind.None, []);
            return new(Kind.Probe, usable);
        }
    }

    public void Answered(string device, string collection, string way, DateTimeOffset at)
    {
        lock (_gate)
        {
            var run = RunOf(device, collection);
            run.Misses = 0; run.Rounds = 0; run.Next = 0; run.Rechecked = false; run.Again = 0;
            var entry = EntryOf(device);
            if (entry.Way == way && string.Equals(entry.Collection, collection, StringComparison.OrdinalIgnoreCase)) return;
            entry.Way = way; entry.Collection = collection; entry.Found = at;
            Dirty = true;
        }
    }

    public void Silent(string device, string collection, Kind kind, long now)
    {
        lock (_gate)
        {
            var run = RunOf(device, collection);
            switch (kind)
            {
                case Kind.Kept: run.Misses++; break;
                case Kind.Recheck: run.Misses = 0; run.Rechecked = true; break;
                case Kind.Probe:
                    run.Rounds++;
                    run.Next = run.Rounds <= RetryMs.Length ? now + RetryMs[run.Rounds - 1] : long.MaxValue;
                    run.Last = now;
                    break;
            }
        }
    }

    // nothing about which device was used (another mouse moved, a pause in typing), so it gives a search another try AgainLimit
    public void Again(long now, bool woke)
    {
        lock (_gate)
            foreach (var run in _runs.Values)
            {
                if (run.Rounds < ProbeRounds) continue;
                if (!woke)
                {
                    if (run.Again >= AgainLimit || run.Again > 0 && now - run.Last < AgainMs) continue;
                    run.Again++;
                }
                run.Rounds = ProbeRounds - 1; run.Next = 0;
            }
    }

    public void Arrived(string device)
    {
        lock (_gate) foreach (var key in _runs.Keys.Where(key => key.StartsWith(device + "|", StringComparison.OrdinalIgnoreCase)).ToList()) _runs.Remove(key);
    }

    public bool Harmed(string device, string way)
    {
        lock (_gate)
        {
            var entry = EntryOf(device);
            if (!entry.Bad.Contains(way)) entry.Bad.Add(way);
            if (entry.Way == way) { entry.Way = null; entry.Collection = null; entry.Found = null; }
            if (entry.Bad.Count >= HarmToStop) entry.Stopped = true;
            Dirty = true;
            return entry.Stopped;
        }
    }

    public void Resume(string device)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(device, out var entry) && (entry.Stopped || entry.Bad.Count > 0)) { entry.Stopped = false; entry.Bad.Clear(); Dirty = true; }
        }
        Arrived(device);
    }

    private Run RunOf(string device, string collection)
    {
        string key = device + "|" + collection;
        if (!_runs.TryGetValue(key, out var run)) _runs[key] = run = new Run();
        return run;
    }
    private DeviceReadEntry EntryOf(string device)
    {
        if (!_entries.TryGetValue(device, out var entry))
        {
            if (_entries.Count >= MaximumEntries)
                foreach (var old in _entries.Values.Where(e => !e.Stopped && e.Bad.Count == 0).OrderBy(e => e.Found ?? DateTimeOffset.MinValue).Take(_entries.Count - MaximumEntries + 1).ToList())
                    _entries.Remove(old.Device);
            _entries[device] = entry = new DeviceReadEntry { Device = device };
        }
        return entry;
    }
}

public static class DeviceReadSwitches
{
    public sealed record Known(string Key, string Name, DeviceKind Kind, string Hardware, bool Read);
    private sealed record State(IReadOnlySet<string> Off, IReadOnlyList<Known> Devices);
    private static volatile State _state = new(new HashSet<string>(StringComparer.OrdinalIgnoreCase), []);
    public static IReadOnlySet<string> Off => _state.Off;
    public static IReadOnlyList<Known> Devices => _state.Devices;
    public static bool IsOff(string hardware) => _state.Off.Contains(hardware);
    public static void Use(IEnumerable<DeviceChoice> choices)
    {
        var known = choices.Where(choice => !string.IsNullOrWhiteSpace(choice.Hardware))
            .Select(choice => new Known(choice.Key, choice.Name.Length > 0 ? choice.Name : choice.Hardware!, choice.Kind, choice.Hardware!, choice.Read)).ToList();
        var off = known.Where(device => !device.Read).Select(device => device.Hardware).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var was = _state.Off;
        _state = new(was.Count == off.Count && was.SetEquals(off) ? was : off, known);
    }
    public static Known? Remembered(string hardware)
    {
        Known? any = null;
        foreach (var device in _state.Devices)
        {
            if (!string.Equals(device.Hardware, hardware, StringComparison.OrdinalIgnoreCase)) continue;
            if (!device.Key.StartsWith("hid:", StringComparison.Ordinal)) return device;
            any ??= device;
        }
        return any;
    }
}
