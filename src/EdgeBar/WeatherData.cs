using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using EdgeBar.Core;
namespace EdgeBar;
internal static class WeatherData
{
    internal sealed class State
    {
        private readonly Func<AppSettings> _settings;
        internal State(Func<AppSettings> settings) { _settings = settings; }
        public List<City> Cities { get => _settings().WeatherCities; set => _settings().WeatherCities = value; }
        public int Selected { get => _settings().WeatherSelected; set => _settings().WeatherSelected = value; }
        public WeatherSettings Schedule { get => _settings().Weather; set => _settings().Weather = value; }
        public bool TrySnapshot(string key, out WeatherSnapshot snapshot) => TryReadSnapshot(key, out snapshot);

        public string AutoKey { get => _autoKey.EndsWith("|" + Schedule.SourceFor(null), StringComparison.Ordinal) ? _autoKey : ""; }
        public City? LocatedCity { get; set; }
        public string DisplayAutoKey => LocatedCity is { } city ? CacheKey(city, Schedule.SourceFor(null)) : AutoKey;
        public string KeyFor(City city) => CacheKey(city, Schedule.SourceFor(city));
    }
    private sealed class SnapshotFile { public string Key {get;set;}=""; public WeatherSnapshot? Value {get;set;} }
    // CurrentPart/DayPoint use public fields for ref merges; IncludeFields is required for persistence.
    private static readonly JsonSerializerOptions WeatherJson=new() {WriteIndented=true,IncludeFields=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,DefaultIgnoreCondition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull};
    private static readonly object SnapLock=new();
    private static readonly object WriteLock=new();
    private static Task _diskWrites=Task.CompletedTask;
    private static readonly Dictionary<string,DateTimeOffset> Written=new(StringComparer.Ordinal);
    private static readonly Dictionary<string, WeatherSnapshot> Snapshots = new(StringComparer.Ordinal);
    private static string _autoKey = "";
    private static int _started;
    private static void Start()
    {
        if(Interlocked.Exchange(ref _started,1)==1)return;
        WeatherFiles.Ensure(WeatherFiles.Snapshots);
        WeatherCache.Prune(TimeSpan.FromDays(14));
        RequestGate.Restore();
        try
        {
            string pointer=Path.Combine(WeatherFiles.Root,"weather","auto.json");
            if(File.Exists(pointer)&&JsonSerializer.Deserialize<SnapshotFile>(File.ReadAllText(pointer),WeatherJson) is { Key.Length:>0 } entry)_autoKey=entry.Key;
        }
        catch { }
    }
    internal static State Load(Func<AppSettings> settings)
    {
        Start();
        return new State(settings);
    }
    internal static bool TryReadSnapshot(string key, out WeatherSnapshot snapshot)
    {
        lock (SnapLock)
        {
            if (Snapshots.TryGetValue(key, out snapshot!)) return true;
            if (key.Length == 0) return false;
            try
            {
                var path = Path.Combine(WeatherFiles.Snapshots, WeatherFiles.Name(key, ".json"));
                if (!File.Exists(path)) return false;
                var entry = JsonSerializer.Deserialize<SnapshotFile>(File.ReadAllText(path), WeatherJson);
                if (entry?.Key != key || entry.Value is null) return false;
                snapshot = entry.Value;
                snapshot.CityKey = key;
                Snapshots[key] = snapshot;
                Written[key] = snapshot.FetchedAt;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return false; }
        }
    }

    internal static void ReleaseCachedSnapshots(string? keepKey = null)
    {
        lock (SnapLock)
        {
            if (keepKey is { Length: > 0 } && Snapshots.TryGetValue(keepKey, out var kept))
            {
                Written.TryGetValue(keepKey, out var writtenAt);
                Snapshots.Clear();
                Written.Clear();
                Snapshots[keepKey] = kept;
                if (writtenAt != default) Written[keepKey] = writtenAt;
                return;
            }
            Snapshots.Clear();
            Written.Clear();
        }
    }

    internal static string ActiveCityKey(AppSettings settings)
    {
        Start();
        var city = settings.WeatherCities.ElementAtOrDefault(settings.WeatherSelected);
        if (city is not null) return CacheKey(city, settings.Weather.SourceFor(city));
        if (!settings.Weather.UseLocation) return "";
        string suffix = "|" + settings.Weather.SourceFor(null);
        return _autoKey.EndsWith(suffix, StringComparison.Ordinal) ? _autoKey : "";
    }

    internal static bool TryReadActiveSnapshot(AppSettings settings, out WeatherSnapshot snapshot)
    {
        string key = ActiveCityKey(settings);
        if (key.Length > 0 && TryReadSnapshot(key, out snapshot)) return true;
        snapshot = null!;
        return false;
    }

    internal static void PrewarmSnapshotAsync(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        lock (SnapLock) { if (Snapshots.ContainsKey(key)) return; }
        ThreadPool.QueueUserWorkItem(_ => { TryReadSnapshot(key, out WeatherSnapshot _); });
    }
    internal static void SaveSnapshot(string key,WeatherSnapshot snapshot,string? autoKey=null)
    {
        bool writeSnapshot;
        lock(SnapLock)
        {
            TryReadSnapshot(key, out var previous);
            if (previous is not null && previous.FetchedAt > snapshot.FetchedAt) return;
            Snapshots[key] = snapshot;
            writeSnapshot = !Written.TryGetValue(key, out var at) || at != snapshot.FetchedAt || !ReferenceEquals(previous, snapshot);
            if (writeSnapshot) Written[key] = snapshot.FetchedAt;
            if (autoKey is { Length: > 0 }) _autoKey = autoKey;
        }
        if (!writeSnapshot && autoKey is not { Length: > 0 }) return;
        string snapRoot = WeatherFiles.Snapshots, dataRoot = WeatherFiles.Root;
        lock (WriteLock)
        {
            _diskWrites = _diskWrites.ContinueWith(_ =>
            {
                if (writeSnapshot)
                {
                    if (!WeatherFiles.WriteAtomic(Path.Combine(snapRoot, WeatherFiles.Name(key, ".json")),
                        JsonSerializer.Serialize(new SnapshotFile { Key = key, Value = snapshot }, WeatherJson)))
                    {
                        lock (SnapLock)
                        {
                            if (Written.TryGetValue(key, out var cur) && cur == snapshot.FetchedAt) Written.Remove(key);
                        }
                    }
                }
                if (autoKey is { Length: > 0 })
                    WeatherFiles.WriteAtomic(Path.Combine(dataRoot, "weather", "auto.json"),
                        JsonSerializer.Serialize(new SnapshotFile { Key = autoKey }, WeatherJson));
                RequestGate.Flush();
            }, TaskScheduler.Default);
        }
    }
    internal static bool LocatedByWindows { get; private set; }
    internal static bool Offline { get; set; }
    internal static bool Located { get; private set; }
    internal static async Task<City?> LocateAsync(WeatherSettings settings, CancellationToken token)
    {
        WindowsLocation.Fix? fix = null;
        try { fix = await WindowsLocation.PositionAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { }
        City? city;
        if (fix is { } at)
        {
            City? named = null;
            try { named = await NameAtAsync(at.Latitude, at.Longitude, at.District, token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch { }
            city = (named ?? new City("当前位置", 0, 0)) with { Latitude = at.Latitude, Longitude = at.Longitude };
        }
        else city = await ByAddressAsync(token).ConfigureAwait(false);
        if (city is not null)
        {
            LocatedByWindows = fix is { } used && used.Source != Windows.Devices.Geolocation.PositionSource.IPAddress;
            Located = true;
        }
        return city;
    }

    internal static async Task<City?> NameAtAsync(double latitude, double longitude, bool precise, CancellationToken token)
    {
        string key = (precise ? FormattableString.Invariant($"{latitude:0.000},{longitude:0.000}|street") : FormattableString.Invariant($"{latitude:0.00},{longitude:0.00}|city"))
            + "|" + Loc.Language + "|2";
        async Task<Named?> Fetch(CancellationToken ct)
        {
            var answer = await WeatherHttp.GetAsync(PlaceSearch.BigDataCloudSource, PlaceSearch.BigDataCloudReverse(latitude, longitude, Loc.IsEnglish, Loc.IsTraditional), ct, null, 8).ConfigureAwait(false);
            var located = PlaceSearch.ParseBigDataCloud(answer.Body, Loc.IsTraditional);
            if (located is null) return null;
            if (located.CountryCode == "CN")
                return new Named(new City(City.Compose([.. PlaceSearch.MainlandNames(located, precise), Loc.ToChinese("中国")]), latitude, longitude) { CountryCode = "CN" }, true, DateTimeOffset.Now);
            return new Named(new City(PlaceSearch.AbroadName(located), latitude, longitude) { CountryCode = located.CountryCode }, true, DateTimeOffset.Now);
        }
        var named = await WeatherCache.GetAsync<Named>("place", key, TimeSpan.FromDays(1), Fetch, token).ConfigureAwait(false);
        return named?.City;
    }

    private sealed record Named(City? City, bool Whole, DateTimeOffset At);

    private static async Task<City?> ByAddressAsync(CancellationToken token)
    {
        try
        {
            var world = await WeatherHttp.GetAsync(PlaceSearch.IpSource, PlaceSearch.WorldIp, token, null, 8).ConfigureAwait(false);
            if (world.Body is not { Length: > 0 } body) return null;
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (Json.Number(root, "latitude") is not { } lat || Json.Number(root, "longitude") is not { } lon) return null;
            string? zone = Json.Get(root, "timezone") is { } tz ? Json.Text(tz, "id") : null, code = Json.Text(root, "country_code");
            City? named = null;
            try { named = await NameAtAsync(lat, lon, false, token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch { }
            if (named is not null) return named with { TimeZoneId = zone };
            string name = City.Compose(Json.Text(root, "city"), Json.Text(root, "region"), Json.Text(root, "country"));
            return new City(name.Length > 0 ? name : "当前位置", lat, lon) { CountryCode = code, TimeZoneId = zone };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { return null; }
    }
    internal static string CacheKey(City city, string sourceId) => WeatherKeys.CacheKey(city, sourceId);
    internal static async Task<(WeatherSnapshot Snapshot, bool Fresh)> CurrentAsync(City city, WeatherSettings schedule, string sourceId, CancellationToken token, Action<WeatherSnapshot>? progress = null)
    {
        WeatherSnapshot snapshot;
        WeatherCache.Outcome outcome;
        using (WeatherCache.Watch(out outcome))
            snapshot = await WeatherAggregator.FetchAsync(city, schedule, sourceId, token, progress is null ? null : partial =>
            {
                token.ThrowIfCancellationRequested();
                WeatherLive.FromDetails(city, sourceId, partial);
                progress(partial);
            });
        token.ThrowIfCancellationRequested();
        if (System.Windows.Application.Current is App app) WeatherNotices.Check(app, city, snapshot);
        bool fresh = HasWeather(snapshot) && !outcome.Failed;
        if (HasWeather(snapshot))
        {
            if (!fresh) snapshot.FetchedAt = outcome.OutdatedAt?.ToLocalTime() ?? (TryReadSnapshot(CacheKey(city, sourceId), out var before) ? before.FetchedAt : snapshot.FetchedAt);
            if (fresh) WeatherLive.FromDetails(city, sourceId, snapshot);
            return (snapshot, fresh);
        }
        if (TryReadSnapshot(CacheKey(city, sourceId), out var cached))
        {
            if (snapshot.Sources.ContainsKey("Warning") || snapshot.Sources.ContainsKey("Indices"))
            {
                cached = cached.ShallowCopy();
                if (snapshot.Sources.ContainsKey("Warning")) cached.Warnings = [.. snapshot.Warnings];
                if (snapshot.Sources.ContainsKey("Indices")) cached.Indices = [.. snapshot.Indices];
                cached.Sources = new Dictionary<string, string>(cached.Sources, StringComparer.Ordinal);
                foreach (var (domain, source) in snapshot.Sources) cached.Sources[domain] = source;
            }
            return (cached, false);
        }
        return (snapshot, false);
    }

    internal static bool HasWeather(WeatherSnapshot snapshot)
        => snapshot.Temperature is { } t && double.IsFinite(t) || snapshot.Sources.Keys.Any(domain =>
            domain is "Current" or "Hourly" or "Daily" or "Air" or "History" or "Minutely");
}
