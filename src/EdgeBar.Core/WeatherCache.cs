using System.Collections.Concurrent;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace EdgeBar.Core;

public static class WeatherFiles
{
    private static string? s_root;
    public static string Root => s_root ?? DataHome.Root;
    public static string CacheRoot => Path.Combine(Root, "weather-cache");
    public static string Snapshots => Path.Combine(Root, "weather", "snapshot");
    public static void UseRoot(string root) => s_root = root;

    public static void Ensure(string folder) { try { Directory.CreateDirectory(folder); } catch { } }

    public static bool WriteAtomic(string path, string text)
    {
        string temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Ensure(Path.GetDirectoryName(path)!);
            File.WriteAllText(temp, text);
            File.Move(temp, path, true);
            return true;
        }
        catch { try { File.Delete(temp); } catch { } return false; }
    }

    public static string Name(string key, string extension)
    {
        var builder = new System.Text.StringBuilder(key.Length);
        foreach (char ch in key) builder.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-');
        string readable = builder.ToString().Trim('-');
        if (readable.Length == 0) readable = "entry";
        if (readable.Length > 48) readable = readable[..48];
        uint hash = 2166136261u;
        foreach (char ch in key) { hash ^= ch; hash *= 16777619u; }
        return $"{readable}-{hash:x8}{extension}";
    }
}

public static class WeatherCache
{
    private const int Schema = 2;
    private const int MemoryLimit = 400;
    private static readonly TimeSpan TouchEvery = TimeSpan.FromHours(12);

    private sealed class Entry
    {
        public object Value = null!;
        public DateTimeOffset At;
        public long TouchedUtcTicks;
    }

    private sealed class Envelope
    {
        public int V { get; set; }
        public string K { get; set; } = "";
        public DateTimeOffset At { get; set; }
        public JsonNode? Data { get; set; }
        public string? Value { get; set; }
    }

    private static readonly ConcurrentDictionary<string, Entry> Memory = new(StringComparer.Ordinal);
    private sealed class PendingKey
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public int Users;
        public int Writes;
        public object? Latest;
    }
    private static readonly Dictionary<string, PendingKey> Pending = new(StringComparer.Ordinal);
    private static readonly AsyncLocal<int> Bypass = new();
    internal static Func<DateTimeOffset> Clock = () => DateTimeOffset.Now;
    private static readonly AsyncLocal<TimeSpan> Margin = new();
    public static IDisposable Ahead(TimeSpan margin)
    {
        var saved = Margin.Value;
        Margin.Value = margin;
        return new AheadScope(saved);
    }
    private sealed class AheadScope(TimeSpan saved) : IDisposable
    {
        public void Dispose() => Margin.Value = saved;
    }
    private static bool InDate(DateTimeOffset at, TimeSpan ttl) => Clock() - at < ttl - Margin.Value;
    public static IDisposable Fresh()
    {
        Bypass.Value++;
        return new FreshScope();
    }
    private sealed class FreshScope : IDisposable
    {
        public void Dispose() { if (Bypass.Value > 0) Bypass.Value--; }
    }
    public static IDisposable Cached()
    {
        int saved = Bypass.Value;
        Bypass.Value = 0;
        return new CachedScope(saved);
    }
    private sealed class CachedScope(int saved) : IDisposable
    {
        public void Dispose() => Bypass.Value = saved;
    }
    public sealed class Outcome
    {
        private int _fetched, _cached, _missed, _outdated;
        private long _outdatedAt;
        public int Fetched => _fetched;
        public int Cached => _cached;
        public int Outdated => _outdated;
        public DateTimeOffset? OutdatedAt => _outdated == 0 ? null : new DateTimeOffset(Interlocked.Read(ref _outdatedAt), TimeSpan.Zero);
        public bool Failed => _missed > 0 && _fetched == 0;
        internal void Hit() => Interlocked.Increment(ref _cached);
        internal void Got() => Interlocked.Increment(ref _fetched);
        internal void Missed() => Interlocked.Increment(ref _missed);
        internal void Fallback(DateTimeOffset at)
        {
            Interlocked.Increment(ref _outdated);
            long ticks = at.UtcTicks, seen;
            while ((seen = Interlocked.Read(ref _outdatedAt)) < ticks && Interlocked.CompareExchange(ref _outdatedAt, ticks, seen) != seen) { }
        }
    }
    private static readonly AsyncLocal<Outcome?> Watching = new();
    public static IDisposable Watch(out Outcome outcome)
    {
        var saved = Watching.Value;
        outcome = new Outcome();
        Watching.Value = outcome;
        return new WatchScope(saved);
    }
    private sealed class WatchScope(Outcome? saved) : IDisposable
    {
        public void Dispose() => Watching.Value = saved;
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        IncludeFields = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static async Task<T?> GetAsync<T>(string ns, string key, TimeSpan ttl, Func<CancellationToken, Task<T?>> fetch, CancellationToken token, bool allowStale = true) where T : class
    {
        string id = ns + "/" + key;
        bool freshOnly = Bypass.Value > 0;
        if (!freshOnly && TryLookup<T>(id, ns, key, out var value, out var at) && InDate(at, ttl)) { Watching.Value?.Hit(); return value; }
        PendingKey pending;
        int observed;
        lock (Pending)
        {
            if (!Pending.TryGetValue(id, out var existing)) Pending[id] = existing = new();
            pending = existing;
            pending.Users++;
            observed = pending.Writes;
        }
        bool entered = false;
        try
        {
            await pending.Gate.WaitAsync(token).ConfigureAwait(false);
            entered = true;
            if (freshOnly && observed != pending.Writes && pending.Latest is T shared) { Watching.Value?.Hit(); return shared; }
            if (!freshOnly && TryLookup<T>(id, ns, key, out value, out at) && InDate(at, ttl)) { Watching.Value?.Hit(); return value; }
            T? fresh;
            try { fresh = await fetch(token).ConfigureAwait(false); }
            catch (JsonException) { fresh = null; }
            if (fresh is not null)
            {
                Store(id, ns, key, fresh);
                lock (Pending) { pending.Latest = fresh; pending.Writes++; }
                Watching.Value?.Got();
                return fresh;
            }
            Watching.Value?.Missed();
            if (allowStale && TryLookup<T>(id, ns, key, out var stale, out var staleAt)) { Watching.Value?.Fallback(staleAt); return stale; }
            return null;
        }
        finally
        {
            if (entered) pending.Gate.Release();
            lock (Pending)
                if (--pending.Users == 0) { Pending.Remove(id); pending.Gate.Dispose(); }
        }
    }

    internal static T? PeekMemory<T>(string ns, string key, TimeSpan ttl, out bool fresh) where T : class
    {
        if (Memory.TryGetValue(ns + "/" + key, out var entry) && entry.Value is T hit)
        {
            TouchIfDue(entry, ns, key);
            fresh = InDate(entry.At, ttl);
            return hit;
        }
        fresh = false;
        return null;
    }

    private static bool TryLookup<T>(string id, string ns, string key, out T value, out DateTimeOffset at) where T : class
    {
        value = null!; at = default;
        if (Memory.TryGetValue(id, out var entry) && entry.Value is T hit) { TouchIfDue(entry, ns, key); value = hit; at = entry.At; return true; }
        string path = Path.Combine(WeatherFiles.CacheRoot, ns, WeatherFiles.Name(key, ".json"));
        try
        {
            if (!File.Exists(path)) return false;
            Envelope? envelope;
            using (var stream = File.OpenRead(path))
                envelope = JsonSerializer.Deserialize<Envelope>(stream, Json);
            if (envelope is null || envelope.V is not (1 or Schema) || envelope.K != key) { File.Delete(path); return false; }
            T? parsed = envelope.Data is { } node
                ? node.Deserialize<T>(Json)
                : envelope.Value is { Length: > 0 } legacy ? JsonSerializer.Deserialize<T>(legacy, Json) : null;
            if (parsed is null) { File.Delete(path); return false; }
            var disk = new Entry { Value = parsed, At = envelope.At, TouchedUtcTicks = DateTime.UtcNow.Ticks };
            while (true)
            {
                if (!Memory.TryGetValue(id, out var kept))
                {
                    if (Memory.TryAdd(id, disk)) break;
                }
                else if (kept.At >= disk.At)
                {
                    if (kept.Value is not T newer) return false;
                    value = newer; at = kept.At; return true;
                }
                else if (Memory.TryUpdate(id, disk, kept)) break;
            }
            Touch(ns, key);
            TrimMemory();
            value = parsed; at = envelope.At;
            return true;
        }
        catch { return false; }
    }

    private static void TouchIfDue(Entry entry, string ns, string key)
    {
        long now = DateTime.UtcNow.Ticks;
        long last = Interlocked.Read(ref entry.TouchedUtcTicks);
        if (now - last < TouchEvery.Ticks) return;
        if (Interlocked.CompareExchange(ref entry.TouchedUtcTicks, now, last) != last) return;
        Touch(ns, key);
    }

    private static void Touch(string ns, string key)
    {
        try { File.SetLastWriteTime(Path.Combine(WeatherFiles.CacheRoot, ns, WeatherFiles.Name(key, ".json")), DateTime.Now); } catch { }
    }

    private static void Store(string id, string ns, string key, object value)
    {
        var now = Clock();
        Remember(id, value, now);
        try
        {
            var envelope = new Envelope { V = Schema, K = key, At = now, Data = JsonSerializer.SerializeToNode(value, value.GetType(), Json) };
            WeatherFiles.WriteAtomic(Path.Combine(WeatherFiles.CacheRoot, ns, WeatherFiles.Name(key, ".json")), JsonSerializer.Serialize(envelope, Json));
        }
        catch { }
    }

    private static void Remember(string id, object value, DateTimeOffset at)
    {
        Memory[id] = new Entry { Value = value, At = at, TouchedUtcTicks = DateTime.UtcNow.Ticks };
        TrimMemory();
    }

    private static void TrimMemory()
    {
        if (Memory.Count <= MemoryLimit) return;
        foreach (var pair in Memory.OrderBy(pair => pair.Value.At).Take(Memory.Count - MemoryLimit).ToArray())
            Memory.TryRemove(pair);
    }

    private static int _pruned;
    public static void ReleaseMemory()
    {
        Memory.Clear();
        WeatherHourHistory.ReleaseMemory();
    }

    public static void Prune(TimeSpan age)
    {
        if (Interlocked.Exchange(ref _pruned, 1) == 1) return;
        _ = Task.Run(() =>
        {
            try
            {
                if (!Directory.Exists(WeatherFiles.CacheRoot)) return;
                var limit = DateTime.Now - age;
                foreach (var file in Directory.EnumerateFiles(WeatherFiles.CacheRoot, "*.json", SearchOption.AllDirectories))
                {
                    if (File.GetLastWriteTime(file) >= limit) continue;
                    if (File.GetLastWriteTime(file) >= limit) continue;
                    File.Delete(file);
                }
            }
            catch { }
        });
    }

    public static (int Count, long Bytes) Usage()
    {
        int count = 0; long bytes = 0;
        try
        {
            if (Directory.Exists(WeatherFiles.CacheRoot))
                foreach (var file in Directory.EnumerateFiles(WeatherFiles.CacheRoot, "*.json", SearchOption.AllDirectories))
                {
                    count++;
                    bytes += new FileInfo(file).Length;
                }
        }
        catch { }
        return (count, bytes);
    }
}
