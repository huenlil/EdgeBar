using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdgeBar.Core;

public static class WeatherKeys
{
    public static string CacheKey(City city, string sourceId) => city.StorageKey() + "|" + sourceId;
}

public static class WeatherHourHistory
{
    private const int KeepHours = 48;
    private static string Root => Path.Combine(WeatherFiles.Root, "weather", "hour-history");
    private static readonly JsonSerializerOptions Json = new()
    {
        IncludeFields = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private static readonly object Lock = new();
    private static readonly Dictionary<string, Dictionary<string, HourPoint>> Cache = new(StringComparer.Ordinal);
    private static string _cachedRoot = "";
    private sealed class FileFormat { public string Key { get; set; } = ""; public List<HourPoint> Hours { get; set; } = []; }

    internal static void ReleaseMemory()
    {
        lock (Lock) Cache.Clear();
    }

    private static Dictionary<string, HourPoint> LoadLocked(string key)
    {
        string root = Root;
        if (!string.Equals(_cachedRoot, root, StringComparison.OrdinalIgnoreCase))
        {
            Cache.Clear();
            _cachedRoot = root;
        }
        if (Cache.TryGetValue(key, out var cached)) return cached;
        var result = new Dictionary<string, HourPoint>(StringComparer.Ordinal);
        try
        {
            var path = Path.Combine(root, WeatherFiles.Name(key, ".json"));
            if (File.Exists(path) && JsonSerializer.Deserialize<FileFormat>(File.ReadAllText(path), Json) is { } entry && entry.Key == key)
                foreach (var hour in entry.Hours ?? [])
                    if (!string.IsNullOrWhiteSpace(hour.Time)) result[hour.Time] = hour;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        if (Cache.Count >= 32) Cache.Clear();
        Cache[key] = result;
        return result;
    }

    internal static string Key(City city, string sourceId)
    {
        string site = !string.IsNullOrWhiteSpace(city.LocationId)
            ? Uri.EscapeDataString(city.LocationId)
            : FormattableString.Invariant($"{Uri.EscapeDataString(city.Name)}/{city.Latitude:F2}/{city.Longitude:F2}");
        return $"hourly/{site}/{sourceId}";
    }

    public static Dictionary<string, HourPoint> Read(string key)
    {
        lock (Lock) return new Dictionary<string, HourPoint>(LoadLocked(key), StringComparer.Ordinal);
    }

    internal static HourPoint? Find(string key, string hour)
    {
        lock (Lock) return LoadLocked(key).GetValueOrDefault(hour);
    }

    public static void Record(string key, IEnumerable<HourPoint> hours, string? now = null) => Merge(key, hours, now);

    public static void Observe(string key, HourPoint observed, string now)
    {
        lock (Lock)
        {
            var known = LoadLocked(key).GetValueOrDefault(observed.Time);
            if (known?.ObservedAt is not null && FromHour(known) <= FromHour(observed)) return;
            Record(key, [Overlay(observed, known)], now);
        }
    }

    private static TimeSpan FromHour(HourPoint hour) => (hour.ObservedAt!.Value.DateTime - ParseTime(hour.Time)).Duration();

    internal static HourPoint Overlay(HourPoint observed, HourPoint? forecast) => new()
    {
        Time = observed.Time,
        ObservedAt = observed.ObservedAt,
        Temperature = observed.Temperature ?? forecast?.Temperature,
        FeelsLike = observed.FeelsLike ?? forecast?.FeelsLike,
        Humidity = observed.Humidity ?? forecast?.Humidity,
        Code = observed.Code ?? forecast?.Code,
        RainProb = observed.RainProb ?? forecast?.RainProb,
        PrecipMm = observed.PrecipMm ?? forecast?.PrecipMm,
        WindKmh = observed.WindKmh ?? forecast?.WindKmh,
        WindGustKmh = observed.WindGustKmh ?? forecast?.WindGustKmh,
        WindDirDeg = observed.WindDirDeg ?? forecast?.WindDirDeg,
        PressureHpa = observed.PressureHpa ?? forecast?.PressureHpa,
        Uv = observed.Uv ?? forecast?.Uv,
        DewPointC = observed.DewPointC ?? forecast?.DewPointC,
        CloudPercent = observed.CloudPercent ?? forecast?.CloudPercent,
        VisibilityKm = observed.VisibilityKm ?? forecast?.VisibilityKm,
        Aqi = observed.Aqi ?? forecast?.Aqi,
    };

    private static bool Same(HourPoint a, HourPoint b)
        => a.Time == b.Time && a.Temperature == b.Temperature && a.FeelsLike == b.FeelsLike && a.Humidity == b.Humidity
            && a.Code == b.Code && a.RainProb == b.RainProb && a.PrecipMm == b.PrecipMm && a.WindKmh == b.WindKmh
            && a.WindGustKmh == b.WindGustKmh && a.WindDirDeg == b.WindDirDeg && a.PressureHpa == b.PressureHpa
            && a.Uv == b.Uv && a.DewPointC == b.DewPointC && a.CloudPercent == b.CloudPercent && a.VisibilityKm == b.VisibilityKm
            && a.Aqi == b.Aqi && a.ObservedAt == b.ObservedAt;

    private static void Merge(string key, IEnumerable<HourPoint> hours, string? now)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        lock (Lock)
        {
            var dict = LoadLocked(key);
            bool changed = false;
            foreach (var hour in hours)
            {
                if (string.IsNullOrWhiteSpace(hour.Time) || !hour.HasData()) continue;
                if (dict.TryGetValue(hour.Time, out var known) && Same(known, hour)) continue;
                dict[hour.Time] = hour;
                changed = true;
            }
            if (dict.Count == 0) return;
            var newest = now is not null && ParseTime(now) is var current && current != DateTime.MinValue
                ? current : dict.Keys.Select(ParseTime).DefaultIfEmpty(DateTime.MinValue).Max();
            string cutoff = newest.AddHours(-KeepHours).ToString("yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture);
            foreach (var old in dict.Keys.Where(t => string.CompareOrdinal(t, cutoff) < 0).ToList())
            {
                dict.Remove(old);
                changed = true;
            }
            if (!changed) return;
            try
            {
                WeatherFiles.WriteAtomic(Path.Combine(Root, WeatherFiles.Name(key, ".json")),
                    JsonSerializer.Serialize(new FileFormat { Key = key, Hours = [.. dict.Values.OrderBy(p => p.Time)] }, Json));
            }
            catch { }
        }
    }

    private static DateTime ParseTime(string t)
        => DateTime.TryParseExact(t, "yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var value) ? value : DateTime.MinValue;
}
