using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace EdgeBar.Core;

public enum PlaceKind { City, County, Street, Town, Village, Abroad, Province }

public sealed record Place(string Name, string[] Above, string Country, PlaceKind Kind, double? Latitude, double? Longitude,
    string Code = "", string CountyCode = "", string CountyName = "", string? CountryCode = null, string? TimeZone = null)
{
    public bool InChina => PlaceSearch.InChina(Country);

    public string AboveLine => Above.Any(PlaceSearch.Chinese) ? string.Join(City.Separator, Above) : string.Join(", ", Above.Reverse());

    public City ToCity()
    {
        string name = City.Compose([Name, .. Above.Reverse(), Country]);
        if (!InChina) return new City(name, Latitude ?? 0, Longitude ?? 0) { CountryCode = CountryCode, TimeZoneId = TimeZone };
        string region = Above.FirstOrDefault() ?? "";
        var (code, zone) = region.StartsWith("香港", StringComparison.Ordinal) ? ("HK", "Asia/Hong_Kong")
            : region.StartsWith("澳门", StringComparison.Ordinal) ? ("MO", "Asia/Macau")
            : region.StartsWith("台湾", StringComparison.Ordinal) ? ("TW", "Asia/Taipei") : ("CN", (string?)null);
        return new City(name, Latitude ?? 0, Longitude ?? 0, Code.Length == 9 ? Code : CountyCode) { CountryCode = code, TimeZoneId = zone };
    }
}

public sealed record PlaceResults(List<Place> Places, List<Place> Below)
{
    public static readonly PlaceResults None = new([], []);
}

public sealed record PlaceAnswer(PlaceResults Results, bool Unavailable)
{
    public static readonly PlaceAnswer Failed = new(PlaceResults.None, true);
}

public static class PlaceSearch
{
    public const string OpenMeteoSource = "openmeteo-place", BigDataCloudSource = "bigdatacloud", IpSource = "place-ip";
    public static string OpenMeteoSearch(string name, bool chinese = false) =>
        $"https://geocoding-api.open-meteo.com/v1/search?count=10&format=json&language={(chinese ? "zh" : "en")}&name=" + Uri.EscapeDataString(name);
    public static string BigDataCloudReverse(double latitude, double longitude, bool english, bool traditional = false) => FormattableString.Invariant($"https://api.bigdatacloud.net/data/reverse-geocode-client?latitude={latitude:0.####}&longitude={longitude:0.####}&localityLanguage={(english ? "en" : traditional ? "zh-hant" : "zh")}");
    public const string WorldIp = "https://ipwho.is/?lang=en";

    public static bool Chinese(string text) => text.Any(ch => ch is >= '㐀' and <= '鿿');

    public static bool InChina(string country) => country is "中国" or "China";

    private static readonly string[] Suffixes = ["特别行政区", "自治州", "自治县", "自治旗", "街道", "地区", "苏木", "市", "区", "县", "旗", "盟", "镇", "乡", "村"];
    public static bool HasSuffix(string text) => Suffixes.Any(suffix => text.EndsWith(suffix, StringComparison.Ordinal));

    public static string Province(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || !Chinese(name) || name.EndsWith('省') || name.EndsWith("自治区", StringComparison.Ordinal) || name.EndsWith("行政区", StringComparison.Ordinal) || name.EndsWith('市')) return name;
        return name switch
        {
            "北京" or "天津" or "上海" or "重庆" => name + "市",
            "内蒙古" => "内蒙古自治区", "广西" => "广西壮族自治区", "西藏" => "西藏自治区", "宁夏" => "宁夏回族自治区", "新疆" => "新疆维吾尔自治区",
            "香港" or "澳门" => name + "特别行政区",
            _ => name + "省"
        };
    }

    public static List<Place> ParseOpenMeteo(string? json)
    {
        var places = new List<(Place Place, bool Small)>();
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (Json.Get(doc.RootElement, "results") is not { ValueKind: JsonValueKind.Array } results) return [];
            foreach (var item in results.EnumerateArray())
            {
                string name = Json.Text(item, "name")?.Trim() ?? "", code = Json.Text(item, "country_code") ?? "";
                double? latitude = Json.Number(item, "latitude"), longitude = Json.Number(item, "longitude");
                if (name.Length == 0 || latitude is null || longitude is null) continue;
                string state = Json.Text(item, "admin1")?.Trim() ?? "", feature = Json.Text(item, "feature_code") ?? "";
                bool seat = feature is "PPLC" or "PPLG" || feature.StartsWith("PPLA", StringComparison.Ordinal) || feature.StartsWith("ADM", StringComparison.Ordinal);
                bool small = !seat && (Json.Number(item, "population") ?? 0) < SmallPlace;
                string[] above = state.Length == 0 || string.Equals(state, name, StringComparison.OrdinalIgnoreCase) ? [] : [state];
                places.Add((new Place(name, above, Json.Text(item, "country") ?? code, PlaceKind.Abroad, latitude, longitude, CountryCode: code, TimeZone: Json.Text(item, "timezone")), small));
            }
        }
        catch (JsonException) { return []; }
        bool large = places.Any(place => !place.Small);
        return [.. places.Where(place => !large || !place.Small).Select(place => place.Place)];
    }
    public const long SmallPlace = 10_000;

    public sealed record Located(string City, string Subdivision, string Country, string CountryCode, Dictionary<int, string> Levels);
    public static Located? ParseBigDataCloud(string? json, bool traditional = false)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        string Format(string s) => traditional ? Loc.ToTraditional(s) : Simplified(s);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string city = Json.Text(root, "city") is { Length: > 0 } c ? c : Json.Text(root, "locality") ?? "";
            string country = Json.Text(root, "countryName") ?? "", code = Json.Text(root, "countryCode") ?? "";
            if (code.Length == 0) return null;
            var levels = new Dictionary<int, string>();
            if (Json.Get(root, "localityInfo") is { } info && Json.Get(info, "administrative") is { ValueKind: JsonValueKind.Array } list)
                foreach (var level in list.EnumerateArray())
                    if (Json.Number(level, "adminLevel") is { } number && Json.Text(level, "name") is { Length: > 0 } name) levels.TryAdd((int)number, Format(name));
            return new Located(Format(city), Format(Json.Text(root, "principalSubdivision") ?? ""), Format(country), code, levels);
        }
        catch (JsonException) { return null; }
    }

    public static string AbroadName(Located place)
    {
        string city = place.City, state = place.Subdivision;
        bool same = state.Length == 0 || city.Length == 0 || city.StartsWith(state, StringComparison.OrdinalIgnoreCase) || state.StartsWith(city, StringComparison.OrdinalIgnoreCase);
        return City.Compose(city, same ? "" : state, place.Country);
    }

    public static string[] MainlandNames(Located located, bool precise)
    {
        var names = new List<string>();
        if (precise && located.Levels.TryGetValue(8, out var street) && (street.EndsWith("街道", StringComparison.Ordinal) || street.EndsWith('镇') || street.EndsWith('乡'))) names.Add(street);
        foreach (int level in precise ? new[] { 6, 5, 4 } : [5, 4])
            if (located.Levels.TryGetValue(level, out var name) && name.Length > 0) names.Add(name);
        return [.. names.Distinct()];
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int LCMapStringEx(string locale, uint flags, string source, int sourceLength, [Out] char[] destination, int destinationLength, IntPtr version, IntPtr reserved, IntPtr sortHandle);
    private const uint SimplifiedChinese = 0x02000000;
    public static string Simplified(string text)
    {
        if (!Chinese(text)) return text;
        var result = new char[text.Length * 2 + 1];
        try { return LCMapStringEx("zh-CN", SimplifiedChinese, text, text.Length, result, result.Length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) is > 0 and var length ? new string(result, 0, length) : text; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return text; }
    }

    public static bool Answers(Place place, string typed)
        => string.Equals(place.Name, typed, StringComparison.OrdinalIgnoreCase)
            || place.Name.StartsWith(typed, StringComparison.Ordinal) && Suffixes.Contains(place.Name[typed.Length..]);

    private static int Rank(Place place) => place.Name.EndsWith('村') ? 3 : place.Kind switch { PlaceKind.County => 1, PlaceKind.Street or PlaceKind.Town => 2, PlaceKind.Village => 3, _ => 0 };

    public static PlaceResults Merge(string typed, IReadOnlyList<Place> places)
    {
        typed = typed.Trim();
        var all = new List<Place>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var positions = new HashSet<(double, double)>();
        foreach (var place in places)
        {
            if (!names.Add(place.Name + "|" + place.AboveLine + "|" + place.Country)) continue;
            if (place.Latitude is { } latitude && place.Longitude is { } longitude && !positions.Add((latitude, longitude))) continue;
            all.Add(place);
        }
        if (all.Count == 0 || typed.Length == 0) return PlaceResults.None;
        var answering = all.Where(place => Answers(place, typed)).ToList();
        if (answering.Count == 0) answering = [.. all.Where(place => place.Name.Contains(typed, StringComparison.OrdinalIgnoreCase))];
        var shown = answering.Select((place, index) => (Place: place, Index: index)).OrderBy(item => Rank(item.Place)).ThenBy(item => item.Index).Select(item => item.Place).ToList();
        if (shown.Count == 0) return PlaceResults.None;
        return new PlaceResults(shown, []);
    }
}

public sealed class PlaceFinder(PlaceFinder.Fetch fetch, Func<DateTimeOffset>? clock = null)
{
    public delegate Task<HttpResult> Fetch(string source, string url, Action<HttpRequestMessage>? decorate, CancellationToken token);

    public static readonly PlaceFinder Shared = new((source, url, decorate, token) => WeatherHttp.GetAsync(source, url, token, decorate, 8));

    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(10);
    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly Dictionary<string, (DateTimeOffset At, object Value)> _kept = new(StringComparer.Ordinal);

    private bool TryKept<T>(string key, out T value) where T : class
    {
        lock (_kept)
        {
            if (_kept.TryGetValue(key, out var entry) && _clock() - entry.At < Keep && entry.Value is T kept) { value = kept; return true; }
            _kept.Remove(key);
        }
        value = null!;
        return false;
    }
    private void Store(string key, object value) { lock (_kept) { if (_kept.Count > 200) _kept.Clear(); _kept[key] = (_clock(), value); } }

    public void ReleaseMemory()
    {
        lock (_kept) { _kept.Clear(); }
    }

    public async Task<PlaceAnswer> SearchAsync(string words, CancellationToken token)
    {
        string typed = words.Trim();
        if (typed.Length == 0) return new(PlaceResults.None, false);
        if (TryKept<PlaceAnswer>("search|" + typed, out var kept)) return kept;
        var result = await fetch(PlaceSearch.OpenMeteoSource, PlaceSearch.OpenMeteoSearch(typed, PlaceSearch.Chinese(typed)), null, token).ConfigureAwait(false);
        if (result.Status is < 200 or >= 300) return PlaceAnswer.Failed;
        var places = PlaceSearch.ParseOpenMeteo(result.Body);
        var answer = new PlaceAnswer(PlaceSearch.Merge(typed, places), false);
        Store("search|" + typed, answer);
        return answer;
    }
}
