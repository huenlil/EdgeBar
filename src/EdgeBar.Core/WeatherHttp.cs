using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Encodings.Web;
using System.Text.Json;
using EdgeBar.Core;

namespace EdgeBar.Core;

public static class RequestGate
{
    private sealed class State
    {
        public int Failures;
        public DateTimeOffset Until;
        public DateOnly Day;
        public int Count;
        public int MonthCount;
        public int Generation;
    }

    private static readonly ConcurrentDictionary<string, State> States = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, int> DailyLimit = new(StringComparer.Ordinal)
    {
        ["openmeteo"] = 1200,
        [CwaSource.Id] = 800,
        [WeatherTerrainService.SourceId] = 200
    };
    private static readonly Dictionary<string, int> MonthlyLimit = new(StringComparer.Ordinal);
    private static readonly object Sync = new();
    private static bool _dirty;
    private static bool _restored;
    private static Timer? _flushTimer;
    private static int _flushFailures;

    public static bool TryEnter(string source, out int generation)
    {
        lock (Sync)
        {
            RestoreCore();
            var state = States.GetOrAdd(source, _ => new State());
            generation = state.Generation;
            var clock = DateTimeOffset.Now;
            var today = DateOnly.FromDateTime(clock.LocalDateTime);
            if (state.Day.Year != today.Year || state.Day.Month != today.Month) state.MonthCount = 0;
            if (state.Day != today) { state.Day = today; state.Count = 0; }
            if (state.Until > clock) return false;
            int daily = DailyLimit.GetValueOrDefault(source, 500);
            int monthly = MonthlyLimit.GetValueOrDefault(source, 0);
            if ((daily > 0 && state.Count >= daily) || (monthly > 0 && state.MonthCount >= monthly)) return false;
            state.Count++;
            state.MonthCount++;
            MarkDirty();
            return true;
        }
    }

    public static int Generation(string source)
    {
        lock (Sync) return States.TryGetValue(source, out var state) ? state.Generation : 0;
    }

    public static void ResetCooldown(string source)
    {
        lock (Sync)
        {
            if (!States.TryGetValue(source, out var state)) return;
            state.Failures = 0;
            state.Until = default;
            state.Generation++;
        }
    }

    public static void Report(string source, int status, int generation)
    {
        var state = States.GetOrAdd(source, _ => new State());
        lock (Sync)
        {
            if (state.Generation != generation) return;
            var now = DateTimeOffset.Now;
            if (status is >= 200 and < 300) { state.Failures = 0; state.Until = default; return; }
            MarkDirty();
            if (status is 401 or 402 or 403) { state.Generation++; state.Until = now + TimeSpan.FromMinutes(30); return; }
            if (status is 429)
            {
                state.Generation++;
                state.Failures++;
                state.Until = now + TimeSpan.FromMinutes(Math.Min(60, 5 * Math.Pow(2, Math.Max(0, state.Failures - 1))));
                return;
            }
            if (status is 400 or 404 or 422) return;
            if (status is 408 or -1)
            {
                state.Failures++;
                if (state.Failures >= 3) state.Until = now + TimeSpan.FromMinutes(1);
                return;
            }
            state.Failures++;
            state.Until = now + TimeSpan.FromMinutes(2);
        }
    }

    public static int Today(string source)
    {
        if (!States.TryGetValue(source, out var state)) return 0;
        lock (Sync) return state.Day == DateOnly.FromDateTime(DateTime.Now) ? state.Count : 0;
    }

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private sealed record Usage(DateOnly Day, int Count, int MonthCount);
    private static string UsagePath => Path.Combine(WeatherFiles.CacheRoot, "usage.json");

    public static int ThisMonth(string source)
    {
        lock (Sync)
        {
            var now = DateTime.Now;
            return States.TryGetValue(source, out var state) && state.Day.Year == now.Year && state.Day.Month == now.Month
                ? state.MonthCount : 0;
        }
    }

    public static void Restore()
    {
        lock (Sync) RestoreCore();
    }

    private static void RestoreCore()
    {
        if (_restored) return;
        _restored = true;
        try
        {
            if (!File.Exists(UsagePath)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(UsagePath));
            var today = DateOnly.FromDateTime(DateTime.Now);
            foreach (var entry in doc.RootElement.EnumerateObject())
            {
                var usage = entry.Value.Deserialize<Usage>(Json);
                if (usage is null) continue;
                var state = States.GetOrAdd(entry.Name, _ => new State());
                state.Day = usage.Day;
                if (usage.Day == today) state.Count += usage.Count;
                if (usage.Day.Year == today.Year && usage.Day.Month == today.Month) state.MonthCount += usage.MonthCount;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (JsonException) { }
    }

    public static void Flush()
    {
        lock (Sync)
        {
            _flushTimer?.Dispose();
            _flushTimer = null;
            FlushCore();
        }
    }

    private static void FlushCore()
    {
        if (!_dirty) return;
        var counts = States.ToDictionary(p => p.Key, p => new Usage(p.Value.Day, p.Value.Count, p.Value.MonthCount));
        if (WeatherFiles.WriteAtomic(UsagePath, JsonSerializer.Serialize(counts, Json))) { _dirty = false; _flushFailures = 0; }
        else _flushFailures++;
    }

    private static void MarkDirty()
    {
        _dirty = true;
        if (_flushTimer is null) ScheduleFlush(TimeSpan.FromSeconds(30));
    }

    private static void ScheduleFlush(TimeSpan delay)
    {
        _flushTimer = new Timer(_ =>
        {
            lock (Sync)
            {
                _flushTimer?.Dispose();
                _flushTimer = null;
                FlushCore();
                if (_dirty && _flushTimer is null)
                    ScheduleFlush(TimeSpan.FromSeconds(Math.Min(30 * (1 << Math.Min(_flushFailures, 4)), 300)));
            }
        }, null, delay, Timeout.InfiniteTimeSpan);
    }
}

public readonly record struct HttpResult(string? Body, int Status);

public static class WeatherHttp
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20) };

    static WeatherHttp()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36 EdgeBar/1.0");
        Client.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/plain, */*");
    }

    public static async Task<HttpResult> GetAsync(string source, string url, CancellationToken token, Action<HttpRequestMessage>? decorate = null, int seconds = 20)
    {
        token.ThrowIfCancellationRequested();
        if (!RequestGate.TryEnter(source, out int generation)) return new(null, 0);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            decorate?.Invoke(request);
            using var response = await Client.SendAsync(request, cts.Token).ConfigureAwait(false);
            int status = (int)response.StatusCode;
            RequestGate.Report(source, status, generation);
            if (!response.IsSuccessStatusCode) return new(null, status);
            return new(await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false), status);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { RequestGate.Report(source, 408, generation); return new(null, 408); }
        catch { RequestGate.Report(source, -1, generation); return new(null, -1); }
    }
}
