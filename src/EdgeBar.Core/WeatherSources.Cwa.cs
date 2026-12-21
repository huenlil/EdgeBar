using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EdgeBar.Core;

public sealed class CwaSource : IWeatherSource
{
    public const string Id = "cwa";
    public static readonly Guid SecretId = new("4b8f19c2-7a3e-4d51-9c84-1f2e6a7b3c90");
    public const string ApiPortalUrl = "https://opendata.cwa.gov.tw/userLogin";
    private const string BaseUrl = "https://opendata.cwa.gov.tw/api/v1/rest/datastore/";
    private const string TaipeiZone = "Asia/Taipei";
    private static readonly TimeSpan CurrentLife = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan HourlyLife = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan DailyLife = TimeSpan.FromMinutes(60);
    private static readonly TimeSpan WarningLife = TimeSpan.FromMinutes(10);

    public static Func<string>? KeyProvider { get; set; }

    private static int _keyRevision;
    public static void NotifyKeyChanged()
    {
        Interlocked.Increment(ref _keyRevision);
        RequestGate.ResetCooldown(Id);
    }

    public static string ResolveApiKey(WeatherSettings? settings)
    {
        string direct = (settings?.CwaApiKey ?? "").Trim();
        if (direct.Length > 0) return direct;
        try { return (KeyProvider?.Invoke() ?? "").Trim(); }
        catch { return ""; }
    }

    public WeatherSourceInfo Info => new(
        Id,
        Loc.S("weathersources_cwa.cwa"),
        [WeatherDomain.Current, WeatherDomain.Hourly, WeatherDomain.Daily, WeatherDomain.Warning]);

    internal static Func<string, CancellationToken, Task<HttpResult>> Get =
        (url, token) => WeatherHttp.GetAsync(Id, url, token);

    private static readonly (string Name, double Lat, double Lon)[] CountyCentroids =
    [
        ("臺北市", 25.0330, 121.5654),
        ("新北市", 25.0120, 121.4657),
        ("基隆市", 25.1276, 121.7392),
        ("桃園市", 24.9936, 121.3010),
        ("新竹市", 24.8138, 120.9675),
        ("新竹縣", 24.8387, 121.0177),
        ("苗栗縣", 24.5602, 120.8214),
        ("臺中市", 24.1477, 120.6736),
        ("彰化縣", 24.0518, 120.5161),
        ("南投縣", 23.9610, 120.9719),
        ("雲林縣", 23.7092, 120.4313),
        ("嘉義市", 23.4801, 120.4491),
        ("嘉義縣", 23.4518, 120.2555),
        ("臺南市", 22.9999, 120.2269),
        ("高雄市", 22.6273, 120.3014),
        ("屏東縣", 22.5519, 120.5488),
        ("宜蘭縣", 24.7021, 121.7378),
        ("花蓮縣", 23.9872, 121.6016),
        ("臺東縣", 22.7583, 121.1444),
        ("澎湖縣", 23.5712, 119.5793),
        ("金門縣", 24.4493, 118.3767),
        ("連江縣", 26.1505, 119.9499)
    ];

    private static readonly (string Pattern, string County)[] CountyAliases =
    [
        ("新北市", "新北市"), ("新北", "新北市"), ("NEW TAIPEI", "新北市"),
        ("臺北市", "臺北市"), ("台北", "臺北市"), ("臺北", "臺北市"), ("TAIPEI", "臺北市"),
        ("基隆市", "基隆市"), ("基隆", "基隆市"), ("KEELUNG", "基隆市"),
        ("桃園市", "桃園市"), ("桃园", "桃園市"), ("桃園", "桃園市"), ("TAOYUAN", "桃園市"),
        ("新竹市", "新竹市"), ("HSINCHU CITY", "新竹市"),
        ("新竹縣", "新竹縣"), ("新竹县", "新竹縣"), ("新竹", "新竹市"), ("HSINCHU", "新竹市"),
        ("苗栗縣", "苗栗縣"), ("苗栗", "苗栗縣"), ("MIAOLI", "苗栗縣"),
        ("臺中市", "臺中市"), ("台中", "臺中市"), ("臺中", "臺中市"), ("TAICHUNG", "臺中市"),
        ("彰化縣", "彰化縣"), ("彰化", "彰化縣"), ("CHANGHUA", "彰化縣"),
        ("南投縣", "南投縣"), ("南投", "南投縣"), ("NANTOU", "南投縣"),
        ("雲林縣", "雲林縣"), ("云林", "雲林縣"), ("雲林", "雲林縣"), ("YUNLIN", "雲林縣"),
        ("嘉義縣", "嘉義縣"), ("嘉义县", "嘉義縣"), ("CHIAYI COUNTY", "嘉義縣"),
        ("嘉義市", "嘉義市"), ("嘉义", "嘉義市"), ("嘉義", "嘉義市"), ("CHIAYI", "嘉義市"),
        ("臺南市", "臺南市"), ("台南", "臺南市"), ("臺南", "臺南市"), ("TAINAN", "臺南市"),
        ("高雄市", "高雄市"), ("高雄", "高雄市"), ("KAOHSIUNG", "高雄市"),
        ("屏東縣", "屏東縣"), ("屏东", "屏東縣"), ("屏東", "屏東縣"), ("PINGTUNG", "屏東縣"),
        ("宜蘭縣", "宜蘭縣"), ("宜兰", "宜蘭縣"), ("宜蘭", "宜蘭縣"), ("YILAN", "宜蘭縣"),
        ("花蓮縣", "花蓮縣"), ("花莲", "花蓮縣"), ("花蓮", "花蓮縣"), ("HUALIEN", "花蓮縣"),
        ("臺東縣", "臺東縣"), ("台东", "臺東縣"), ("臺東", "臺東縣"), ("TAITUNG", "臺東縣"),
        ("澎湖縣", "澎湖縣"), ("澎湖", "澎湖縣"), ("PENGHU", "澎湖縣"),
        ("金門縣", "金門縣"), ("金门", "金門縣"), ("金門", "金門縣"), ("KINMEN", "金門縣"),
        ("連江縣", "連江縣"), ("连江", "連江縣"), ("連江", "連江縣"), ("馬祖", "連江縣"), ("马祖", "連江縣"),
        ("LIENCHIANG", "連江縣"), ("MATSU", "連江縣")
    ];

    public static bool InTaiwan(City city)
    {
        if (city.CountryCode is { Length: > 0 } code)
            return code.Equals("TW", StringComparison.OrdinalIgnoreCase);

        string name = city.Name ?? "";
        if (name.Length > 0)
        {
            var levels = City.SplitLevels(name);
            string last = levels.LastOrDefault()?.Trim() ?? "";
            if (last is "台灣" or "臺灣" or "台湾"
                || last.Equals("Taiwan", StringComparison.OrdinalIgnoreCase)
                || last.Equals("TW", StringComparison.OrdinalIgnoreCase))
                return true;

            if (Geo.IsChina(city)) return false;

            foreach (var level in levels)
            {
                string trimmed = level.Trim();
                if (trimmed is "台灣" or "臺灣" or "台湾"
                    || trimmed.Equals("Taiwan", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (MatchCountyName(trimmed) is not null)
                    return true;
            }
        }

        if (Geo.IsChina(city)) return false;
        return city.Latitude is >= 21.8 and <= 26.5 && city.Longitude is >= 118.0 and <= 122.2;
    }

    public static string? ResolveCounty(City city)
    {
        if (!InTaiwan(city)) return null;

        foreach (var level in City.SplitLevels(city.Name ?? ""))
        {
            if (MatchCountyName(level.Trim()) is { } matched)
                return matched;
        }

        string? best = null;
        double bestDist = double.MaxValue;
        foreach (var (name, lat, lon) in CountyCentroids)
        {
            double dist = Geo.DistanceKm(city.Latitude, city.Longitude, lat, lon);
            if (dist < bestDist) { bestDist = dist; best = name; }
        }
        return bestDist <= 160 ? best : null;
    }

    private static string? MatchCountyName(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string upper = text.Trim().Replace('台', '臺').ToUpperInvariant();
        foreach (var (pattern, county) in CountyAliases)
        {
            if (upper.Equals(pattern.Replace('台', '臺').ToUpperInvariant(), StringComparison.Ordinal))
                return county;
        }
        foreach (var (pattern, county) in CountyAliases)
        {
            string norm = pattern.Replace('台', '臺').ToUpperInvariant();
            if (norm.Length >= 2 && upper.Contains(norm, StringComparison.Ordinal))
                return county;
        }
        return null;
    }

    public bool CanServe(City city, WeatherSettings settings)
        => InTaiwan(city) && ResolveApiKey(settings).Length > 0;

    public async Task<WeatherPart?> FetchAsync(City city, WeatherSettings settings, IReadOnlyCollection<WeatherDomain> need, CancellationToken token)
    {
        string apiKey = ResolveApiKey(settings);
        if (apiKey.Length == 0 || !InTaiwan(city)) return null;
        string? county = ResolveCounty(city);
        if (county is null) return null;

        bool Want(WeatherDomain d) => need.Contains(d);
        int rev = Volatile.Read(ref _keyRevision);
        string escKey = Json.Esc(apiKey);
        string escCounty = Json.Esc(county);

        Task<CurrentPart?> currentTask = Want(WeatherDomain.Current)
            ? FetchCurrentAsync(escKey, rev, city, county, token)
            : Task.FromResult<CurrentPart?>(null);
        Task<(List<HourPoint> Hours, string? Summary)?> hourlyTask = Want(WeatherDomain.Hourly)
            ? FetchHourlyAsync(escKey, rev, city, county, escCounty, token)
            : Task.FromResult<(List<HourPoint>, string?)?>(null);
        Task<List<DayPoint>?> dailyTask = Want(WeatherDomain.Daily)
            ? FetchDailyAsync(escKey, rev, city, county, escCounty, token)
            : Task.FromResult<List<DayPoint>?>(null);
        Task<List<WarningItem>?> warningTask = Want(WeatherDomain.Warning)
            ? FetchWarningsAsync(escKey, rev, county, token)
            : Task.FromResult<List<WarningItem>?>(null);

        await Task.WhenAll(currentTask, hourlyTask, dailyTask, warningTask).ConfigureAwait(false);

        var part = new WeatherPart { TimeZone = TaipeiZone };
        part.Current = currentTask.Result;
        if (hourlyTask.Result is { } hr)
        {
            part.Hours = hr.Hours;
            if (!Loc.IsEnglish && hr.Summary is { Length: > 0 })
                part.Summary = hr.Summary;
        }
        part.Days = dailyTask.Result;
        part.Warnings = warningTask.Result;

        return part.Current is null && part.Hours is not { Count: > 0 } && part.Days is not { Count: > 0 } && part.Warnings is null
            ? null
            : part;
    }

    private static async Task<CurrentPart?> FetchCurrentAsync(string escKey, int rev, City city, string county, CancellationToken token)
    {
        string? body = await WeatherCache.GetAsync<string>(Id, $"v1|r{rev}|raw|O-A0003-001", CurrentLife, async ct =>
        {
            var result = await Get($"{BaseUrl}O-A0003-001?Authorization={escKey}&format=JSON", ct).ConfigureAwait(false);
            return result.Body is { Length: > 0 } b && IsSuccess(b) ? b : null;
        }, token).ConfigureAwait(false);
        return body is null ? null : ParseCurrent(body, city, county);
    }

    private static async Task<(List<HourPoint> Hours, string? Summary)?> FetchHourlyAsync(string escKey, int rev, City city, string county, string escCounty, CancellationToken token)
    {
        string? body = await WeatherCache.GetAsync<string>(Id, $"v1|r{rev}|raw|F-D0047-089|{county}", HourlyLife, async ct =>
        {
            var result = await Get($"{BaseUrl}F-D0047-089?Authorization={escKey}&format=JSON&LocationName={escCounty}", ct).ConfigureAwait(false);
            return result.Body is { Length: > 0 } b && IsSuccess(b) ? b : null;
        }, token).ConfigureAwait(false);
        return body is null ? null : ParseHourly(body, city, county);
    }

    private static async Task<List<DayPoint>?> FetchDailyAsync(string escKey, int rev, City city, string county, string escCounty, CancellationToken token)
    {
        string? body = await WeatherCache.GetAsync<string>(Id, $"v1|r{rev}|raw|F-D0047-091|{county}", DailyLife, async ct =>
        {
            var result = await Get($"{BaseUrl}F-D0047-091?Authorization={escKey}&format=JSON&LocationName={escCounty}", ct).ConfigureAwait(false);
            return result.Body is { Length: > 0 } b && IsSuccess(b) ? b : null;
        }, token).ConfigureAwait(false);
        return body is null ? null : ParseDaily(body, city, county);
    }

    private static async Task<List<WarningItem>?> FetchWarningsAsync(string escKey, int rev, string county, CancellationToken token)
    {
        string? body = await WeatherCache.GetAsync<string>(Id, $"v1|r{rev}|raw|W-C0033-001", WarningLife, async ct =>
        {
            var result = await Get($"{BaseUrl}W-C0033-001?Authorization={escKey}&format=JSON", ct).ConfigureAwait(false);
            return result.Body is { Length: > 0 } b && IsSuccess(b) ? b : null;
        }, token).ConfigureAwait(false);
        return body is null ? null : ParseWarnings(body, county);
    }

    public static async Task<(bool Ok, int Status, string? StationName)> TestKeyAsync(string apiKey, CancellationToken token)
    {
        string key = (apiKey ?? "").Trim();
        if (key.Length == 0) return (false, 0, null);
        RequestGate.ResetCooldown(Id);
        var result = await Get($"{BaseUrl}O-A0003-001?Authorization={Json.Esc(key)}&format=JSON&limit=1", token).ConfigureAwait(false);
        if (result.Body is not { Length: > 0 } body) return (false, result.Status, null);
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!IsSuccess(doc.RootElement)) return (false, result.Status, null);
            string? station = null;
            if (GetCI(doc.RootElement, "records") is { } records
                && GetCI(records, "Station", "station") is { ValueKind: JsonValueKind.Array } arr
                && arr.GetArrayLength() > 0)
            {
                station = TextCI(arr[0], "StationName", "stationName");
            }
            return (true, result.Status, station);
        }
        catch (JsonException)
        {
            return (false, result.Status, null);
        }
    }

    private static bool IsSuccess(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return IsSuccess(doc.RootElement);
        }
        catch (JsonException) { return false; }
    }

    private static bool IsSuccess(JsonElement root)
    {
        if (GetCI(root, "success") is not { } s) return false;
        return s.ValueKind == JsonValueKind.True
            || (s.ValueKind == JsonValueKind.String && string.Equals(s.GetString(), "true", StringComparison.OrdinalIgnoreCase));
    }

    internal static CurrentPart? ParseCurrent(string body, City city, string? county = null)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!IsSuccess(doc.RootElement)) return null;
            if (GetCI(doc.RootElement, "records") is not { } records) return null;
            if (GetCI(records, "Station", "station") is not { ValueKind: JsonValueKind.Array } stations) return null;

            string normCounty = (county ?? "").Replace('台', '臺');
            JsonElement? bestStation = null;
            double bestScore = double.MaxValue;
            double bestDist = double.MaxValue;

            foreach (var st in stations.EnumerateArray())
            {
                if (GetCI(st, "GeoInfo", "geoInfo") is not { } geo) continue;
                if (GetCI(st, "WeatherElement", "weatherElement") is not { } elem) continue;
                if (!TryValidNumber(elem, -40, 60, out _, "AirTemperature", "airTemperature")) continue;
                if (!TryExtractStationCoords(geo, out double lat, out double lon)) continue;

                double dist = Geo.DistanceKm(city.Latitude, city.Longitude, lat, lon);
                if (dist > 100) continue;

                string stCounty = (TextCI(geo, "CountyName", "countyName") ?? "").Replace('台', '臺');
                bool sameCounty = normCounty.Length > 0 && stCounty == normCounty;
                double score = sameCounty ? Math.Max(0, dist - 5.0) : dist;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestDist = dist;
                    bestStation = st;
                }
            }

            if (bestStation is not { } chosen || bestDist > 100) return null;
            var we = GetCI(chosen, "WeatherElement", "weatherElement")!.Value;

            var current = new CurrentPart
            {
                ObservedAt = GetCI(chosen, "ObsTime", "obsTime") is { } obs ? ParseTime(TextCI(obs, "DateTime", "dateTime")) : null
            };
            if (TryValidNumber(we, -40, 60, out double temp, "AirTemperature", "airTemperature"))
                current.Temperature = temp;
            if (TryValidNumber(we, 0, 100, out double rh, "RelativeHumidity", "relativeHumidity"))
                current.Humidity = (int)Math.Round(rh);
            if (TryValidNumber(we, 500, 1200, out double pres, "AirPressure", "airPressure"))
                current.PressureHpa = pres;
            if (TryValidNumber(we, 0, 150, out double ws, "WindSpeed", "windSpeed"))
                current.WindKmh = Math.Round(ws * 3.6, 1);
            if (TryValidNumber(we, 0, 360, out double wd, "WindDirection", "windDirection"))
                current.WindDirDeg = wd;
            if (TryValidNumber(we, 0, 100, out double uv, "UVIndex", "uvIndex"))
                current.Uv = uv;

            if (GetCI(we, "GustInfo", "gustInfo") is { ValueKind: JsonValueKind.Object } gustInfo
                && TryValidNumber(gustInfo, 0, 200, out double g1, "PeakGustSpeed", "peakGustSpeed"))
                current.WindGustKmh = Math.Round(g1 * 3.6, 1);
            else if (GetCI(we, "PeakGustSpeed", "peakGustSpeed") is { ValueKind: JsonValueKind.Object } peakGust
                && TryValidNumber(peakGust, 0, 200, out double g2, "WindSpeed", "windSpeed"))
                current.WindGustKmh = Math.Round(g2 * 3.6, 1);

            if (GetCI(we, "Now", "now") is { ValueKind: JsonValueKind.Object } nowObj
                && TryValidNumber(nowObj, 0, 2000, out double pNow, "Precipitation", "precipitation"))
                current.PrecipMm = pNow;
            else if (TryValidNumber(we, 0, 2000, out double pFlat, "Precipitation", "precipitation"))
                current.PrecipMm = pFlat;

            if (TextCI(we, "VisibilityDescription", "visibilityDescription") is { Length: > 0 } visText)
                current.VisibilityKm = ParseVisibilityKm(visText);

            if (TextCI(we, "Weather", "weather") is { Length: > 0 } weatherText && !IsSentinel(weatherText))
            {
                string trimmed = weatherText.Trim();
                current.Condition = trimmed;
                current.Code = MapConditionTextToWmo(trimmed);
            }

            return current.Temperature is not null ? current : null;
        }
        catch (JsonException) { return null; }
    }

    private static bool TryExtractStationCoords(JsonElement geo, out double lat, out double lon)
    {
        lat = lon = double.NaN;
        if (GetCI(geo, "Coordinates", "coordinates") is { ValueKind: JsonValueKind.Array } coords)
        {
            JsonElement? fallback = null;
            foreach (var c in coords.EnumerateArray())
            {
                string? name = TextCI(c, "CoordinateName", "coordinateName");
                if (string.Equals(name, "WGS84", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryValidNumber(c, -90, 90, out lat, "StationLatitude", "stationLatitude")
                        && TryValidNumber(c, -180, 180, out lon, "StationLongitude", "stationLongitude"))
                        return true;
                }
                fallback ??= c;
            }
            if (fallback is { } fb
                && TryValidNumber(fb, -90, 90, out lat, "StationLatitude", "stationLatitude")
                && TryValidNumber(fb, -180, 180, out lon, "StationLongitude", "stationLongitude"))
                return true;
        }
        return TryValidNumber(geo, -90, 90, out lat, "StationLatitude", "stationLatitude")
            && TryValidNumber(geo, -180, 180, out lon, "StationLongitude", "stationLongitude");
    }

    private static double? ParseVisibilityKm(string text)
    {
        if (IsSentinel(text)) return null;
        var matches = Regex.Matches(text, @"\d+(?:\.\d+)?");
        if (matches.Count == 0) return null;
        if (matches.Count >= 2
            && double.TryParse(matches[0].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double a)
            && double.TryParse(matches[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double b))
            return Math.Round((a + b) * 0.5, 1);
        return double.TryParse(matches[0].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
    }

    internal static (List<HourPoint> Hours, string? Summary)? ParseHourly(string body, City city, string? county = null)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!IsSuccess(doc.RootElement)) return null;
            if (FindForecastLocation(doc.RootElement, city, county) is not { } location) return null;
            if (GetCI(location, "WeatherElement", "weatherElement") is not { ValueKind: JsonValueKind.Array } elements) return null;

            var byTime = new SortedDictionary<DateTimeOffset, HourPoint>();
            string? summary = null;
            HourPoint Slot(DateTimeOffset at)
            {
                var key = new DateTimeOffset(at.Year, at.Month, at.Day, at.Hour, 0, 0, TimeSpan.FromHours(8));
                if (!byTime.TryGetValue(key, out var hp))
                    byTime[key] = hp = new HourPoint { Time = key.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture) };
                return hp;
            }

            foreach (var el in elements.EnumerateArray())
            {
                string elemName = (TextCI(el, "ElementName", "elementName") ?? "").Trim();
                if (GetCI(el, "Time", "time") is not { ValueKind: JsonValueKind.Array } times) continue;

                foreach (var t in times.EnumerateArray())
                {
                    if (ParseTime(TextCI(t, "DataTime", "dataTime", "StartTime", "startTime")) is not { } start) continue;
                    var end = ParseTime(TextCI(t, "EndTime", "endTime"));
                    if (GetCI(t, "ElementValue", "elementValue") is not { ValueKind: JsonValueKind.Array } evArr || evArr.GetArrayLength() == 0)
                        continue;
                    var ev = evArr[0];
                    var slot = Slot(start.ToOffset(TimeSpan.FromHours(8)));

                    switch (elemName)
                    {
                        case "溫度" or "T":
                            if (TryReadElemNumber(ev, -40, 60, out double temp, "Temperature", "value")) slot.Temperature = temp;
                            break;
                        case "體感溫度" or "AT":
                            if (TryReadElemNumber(ev, -50, 70, out double at, "ApparentTemperature", "value")) slot.FeelsLike = at;
                            break;
                        case "相對濕度" or "RH":
                            if (TryReadElemNumber(ev, 0, 100, out double rh, "RelativeHumidity", "value")) slot.Humidity = (int)Math.Round(rh);
                            break;
                        case "露點溫度" or "Td":
                            if (TryReadElemNumber(ev, -50, 50, out double td, "DewPoint", "value")) slot.DewPointC = td;
                            break;
                        case "3小時降雨機率" or "6小時降雨機率" or "PoP3h" or "PoP6h":
                            if (TryReadElemNumber(ev, 0, 100, out double pop, "ProbabilityOfPrecipitation", "value"))
                                FillInterval(start, end, atTime => Slot(atTime).RainProb ??= (int)Math.Round(pop));
                            break;
                        case "天氣現象" or "Wx":
                            {
                                string? codeStr = TextCI(ev, "WeatherCode", "value");
                                string? wxText = TextCI(ev, "Weather", "value");
                                int? wmo = ParseCwaOrTextWmo(codeStr, wxText);
                                if (wmo is not null)
                                    FillInterval(start, end, atTime => Slot(atTime).Code ??= wmo);
                                break;
                            }
                        case "風速" or "WS":
                            if (TryReadElemNumber(ev, 0, 150, out double ws, "WindSpeed", "value"))
                                slot.WindKmh = Math.Round(ws * 3.6, 1);
                            break;
                        case "風向" or "WD":
                            {
                                string? wdText = TextCI(ev, "WindDirection", "value");
                                double deg = WeatherCodes.DegreesFromText(wdText);
                                if (!double.IsNaN(deg)) slot.WindDirDeg = deg;
                                break;
                            }
                        case "天氣預報綜合描述" or "WeatherDescription":
                            if (summary is null && TextCI(ev, "WeatherDescription", "value") is { Length: > 0 } desc && !IsSentinel(desc))
                                summary = desc.Trim();
                            break;
                    }
                }
            }

            if (byTime.Count == 0) return null;
            var expanded = ExpandToHourly(byTime);
            return expanded.Count > 0 ? (expanded, summary) : null;
        }
        catch (JsonException) { return null; }
    }

    private static void FillInterval(DateTimeOffset start, DateTimeOffset? end, Action<DateTimeOffset> apply)
    {
        var s = start.ToOffset(TimeSpan.FromHours(8));
        apply(s);
        if (end is not { } e) return;
        var endLocal = e.ToOffset(TimeSpan.FromHours(8));
        int span = (int)Math.Round((endLocal - s).TotalHours);
        if (span is < 2 or > 6) return;
        for (int h = 1; h < span; h++) apply(s.AddHours(h));
    }

    private static List<HourPoint> ExpandToHourly(SortedDictionary<DateTimeOffset, HourPoint> anchors)
    {
        var ordered = anchors.ToList();
        var filled = new SortedDictionary<DateTimeOffset, HourPoint>(anchors);

        InterpolateSeries(ordered, filled, p => p.Temperature, (p, v) => p.Temperature = Math.Round(v, 1));
        InterpolateSeries(ordered, filled, p => p.FeelsLike, (p, v) => p.FeelsLike = Math.Round(v, 1));
        InterpolateSeries(ordered, filled, p => p.DewPointC, (p, v) => p.DewPointC = Math.Round(v, 1));
        InterpolateSeries(ordered, filled, p => p.WindKmh, (p, v) => p.WindKmh = Math.Round(v, 1));
        InterpolateSeries(ordered, filled, p => p.Humidity, (p, v) => p.Humidity = (int)Math.Round(v));

        for (int i = 0; i + 1 < ordered.Count; i++)
        {
            var (t0, p0) = ordered[i];
            var (t1, _) = ordered[i + 1];
            int gap = (int)Math.Round((t1 - t0).TotalHours);
            if (gap is < 2 or > 3) continue;
            for (int h = 1; h < gap; h++)
            {
                var at = t0.AddHours(h);
                if (!filled.TryGetValue(at, out var hp))
                    filled[at] = hp = new HourPoint { Time = at.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture) };
                hp.Code ??= p0.Code;
                hp.RainProb ??= p0.RainProb;
                hp.WindDirDeg ??= p0.WindDirDeg;
            }
        }
        return [.. filled.Values.Where(h => h.HasData())];
    }

    private static void InterpolateSeries(
        List<KeyValuePair<DateTimeOffset, HourPoint>> ordered,
        SortedDictionary<DateTimeOffset, HourPoint> filled,
        Func<HourPoint, double?> getter,
        Action<HourPoint, double> setter)
    {
        KeyValuePair<DateTimeOffset, HourPoint>? prev = null;
        foreach (var entry in ordered)
        {
            if (getter(entry.Value) is not { } curVal) continue;
            if (prev is { } p && getter(p.Value) is { } prevVal)
            {
                int gap = (int)Math.Round((entry.Key - p.Key).TotalHours);
                if (gap is >= 2 and <= 3)
                {
                    for (int h = 1; h < gap; h++)
                    {
                        var at = p.Key.AddHours(h);
                        if (!filled.TryGetValue(at, out var hp))
                            filled[at] = hp = new HourPoint { Time = at.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture) };
                        if (getter(hp) is null)
                            setter(hp, prevVal + (curVal - prevVal) * ((double)h / gap));
                    }
                }
            }
            prev = entry;
        }
    }

    internal static List<DayPoint>? ParseDaily(string body, City city, string? county = null)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!IsSuccess(doc.RootElement)) return null;
            if (FindForecastLocation(doc.RootElement, city, county) is not { } location) return null;
            if (GetCI(location, "WeatherElement", "weatherElement") is not { ValueKind: JsonValueKind.Array } elements) return null;

            var days = new SortedDictionary<string, DayPoint>(StringComparer.Ordinal);
            DayPoint DayOf(string dateKey)
            {
                if (!days.TryGetValue(dateKey, out var dp))
                    days[dateKey] = dp = new DayPoint { Date = dateKey };
                return dp;
            }

            foreach (var el in elements.EnumerateArray())
            {
                string elemName = (TextCI(el, "ElementName", "elementName") ?? "").Trim();
                if (GetCI(el, "Time", "time") is not { ValueKind: JsonValueKind.Array } times) continue;

                foreach (var t in times.EnumerateArray())
                {
                    if (ParseTime(TextCI(t, "StartTime", "startTime", "DataTime", "dataTime")) is not { } start) continue;
                    var local = start.ToOffset(TimeSpan.FromHours(8));
                    bool isNight = local.Hour >= 18 || local.Hour < 6;
                    string dateKey = WeatherClock.DateKey(local.Date);
                    if (GetCI(t, "ElementValue", "elementValue") is not { ValueKind: JsonValueKind.Array } evArr || evArr.GetArrayLength() == 0)
                        continue;
                    var ev = evArr[0];
                    var dp = DayOf(dateKey);

                    switch (elemName)
                    {
                        case "最高溫度" or "MaxT":
                            if (TryReadElemNumber(ev, -40, 60, out double hi, "MaxTemperature", "value"))
                                dp.HighC = dp.HighC is { } curHi ? Math.Max(curHi, hi) : hi;
                            break;
                        case "最低溫度" or "MinT":
                            if (TryReadElemNumber(ev, -40, 60, out double lo, "MinTemperature", "value"))
                                dp.LowC = dp.LowC is { } curLo ? Math.Min(curLo, lo) : lo;
                            break;
                        case "平均溫度" or "T":
                            if (TryReadElemNumber(ev, -40, 60, out double avg, "Temperature", "value"))
                                dp.AvgTempC = dp.AvgTempC is { } curAvg ? Math.Round((curAvg + avg) * 0.5, 1) : avg;
                            break;
                        case "最高體感溫度" or "MaxAT":
                            if (TryReadElemNumber(ev, -50, 70, out double fhi, "MaxApparentTemperature", "value"))
                                dp.FeelsHighC = dp.FeelsHighC is { } curFhi ? Math.Max(curFhi, fhi) : fhi;
                            break;
                        case "最低體感溫度" or "MinAT":
                            if (TryReadElemNumber(ev, -50, 70, out double flo, "MinApparentTemperature", "value"))
                                dp.FeelsLowC = dp.FeelsLowC is { } curFlo ? Math.Min(curFlo, flo) : flo;
                            break;
                        case "12小時降雨機率" or "PoP12h":
                            if (TryReadElemNumber(ev, 0, 100, out double pop, "ProbabilityOfPrecipitation", "value"))
                            {
                                int p = (int)Math.Round(pop);
                                if (isNight) dp.NightRainProb ??= p;
                                else dp.RainProb ??= p;
                            }
                            break;
                        case "天氣現象" or "Wx":
                            {
                                string? codeStr = TextCI(ev, "WeatherCode", "value");
                                string? wxText = TextCI(ev, "Weather", "value");
                                int? wmo = ParseCwaOrTextWmo(codeStr, wxText);
                                string? cond = !string.IsNullOrWhiteSpace(wxText) && !IsSentinel(wxText) ? wxText.Trim() : null;
                                if (isNight)
                                {
                                    dp.NightCode ??= wmo;
                                    dp.NightCondition ??= cond;
                                }
                                else
                                {
                                    dp.Code ??= wmo;
                                    dp.Condition ??= cond;
                                }
                                break;
                            }
                        case "平均相對濕度" or "RH":
                            if (TryReadElemNumber(ev, 0, 100, out double rh, "RelativeHumidity", "value"))
                            {
                                int r = (int)Math.Round(rh);
                                if (isNight) dp.NightHumidity ??= r;
                                else dp.Humidity ??= r;
                            }
                            break;
                        case "紫外線指數" or "UVI":
                            if (TryReadElemNumber(ev, 0, 100, out double uvi, "UVIndex", "value"))
                                dp.UvMax = dp.UvMax is { } curUv ? Math.Max(curUv, uvi) : uvi;
                            break;
                        case "風速" or "WS":
                            if (TryReadElemNumber(ev, 0, 150, out double ws, "WindSpeed", "value"))
                            {
                                double kmh = Math.Round(ws * 3.6, 1);
                                if (isNight) dp.NightWindMaxKmh = dp.NightWindMaxKmh is { } nw ? Math.Max(nw, kmh) : kmh;
                                else dp.WindMaxKmh = dp.WindMaxKmh is { } dw ? Math.Max(dw, kmh) : kmh;
                            }
                            break;
                        case "風向" or "WD":
                            if (TextCI(ev, "WindDirection", "value") is { Length: > 0 } wd && !IsSentinel(wd))
                            {
                                double deg = WeatherCodes.DegreesFromText(wd);
                                if (isNight)
                                {
                                    dp.NightWindDir ??= wd.Trim();
                                    if (!double.IsNaN(deg)) dp.NightWindDirDeg ??= deg;
                                }
                                else
                                {
                                    dp.WindDir ??= wd.Trim();
                                    if (!double.IsNaN(deg)) dp.WindDirDeg ??= deg;
                                }
                            }
                            break;
                    }
                }
            }

            return days.Count > 0 ? [.. days.Values] : null;
        }
        catch (JsonException) { return null; }
    }

    internal static List<WarningItem>? ParseWarnings(string body, string county)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!IsSuccess(doc.RootElement)) return null;
            if (GetCI(doc.RootElement, "records") is not { } records) return null;

            JsonElement locations;
            if (GetCI(records, "location", "Location") is { ValueKind: JsonValueKind.Array } direct)
                locations = direct;
            else if (GetCI(records, "dataset", "Dataset") is { ValueKind: JsonValueKind.Object } ds
                && GetCI(ds, "location", "Location") is { ValueKind: JsonValueKind.Array } nested)
                locations = nested;
            else
                return null;

            string target = county.Replace('台', '臺');
            var result = new List<WarningItem>();

            foreach (var loc in locations.EnumerateArray())
            {
                string locName = (TextCI(loc, "locationName", "LocationName") ?? "").Trim().Replace('台', '臺');
                if (locName != target) continue;

                if (GetCI(loc, "hazardConditions", "HazardConditions") is not { ValueKind: JsonValueKind.Object } hc)
                    continue;
                if (GetCI(hc, "hazards", "Hazards") is not { } hz)
                    continue;

                if (hz.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in hz.EnumerateArray())
                        AddHazard(item, target, result);
                }
                else if (hz.ValueKind == JsonValueKind.Object)
                {
                    AddHazard(hz, target, result);
                }
            }

            return result;
        }
        catch (JsonException) { return null; }
    }

    private static void AddHazard(JsonElement hazard, string county, List<WarningItem> output)
    {
        if (GetCI(hazard, "info", "Info") is not { ValueKind: JsonValueKind.Object } info) return;
        string phenomena = (TextCI(info, "phenomena", "Phenomena") ?? "").Trim();
        string significance = (TextCI(info, "significance", "Significance") ?? "").Trim();
        if (phenomena.Length == 0 && significance.Length == 0) return;

        string title = phenomena + significance;
        var validTime = GetCI(hazard, "validTime", "ValidTime");
        string? startStr = validTime is { } vt ? TextCI(vt, "startTime", "StartTime") : null;
        string? endStr = validTime is { } vt2 ? TextCI(vt2, "endTime", "EndTime") : null;
        var effective = ParseTime(startStr);
        var expires = ParseTime(endStr);

        output.Add(new WarningItem
        {
            Id = $"cwa:{county}:{phenomena}:{significance}:{startStr ?? ""}",
            Title = title,
            Type = phenomena,
            Level = MapHazardLevel(phenomena, significance),
            Text = $"{county}目前發布{title}。",
            Sender = Loc.S("weathersources_cwa.central_weather_administration"),
            IssuedAt = effective,
            EffectiveAt = effective,
            ExpireTime = expires
        });
    }

    private static string MapHazardLevel(string phenomena, string significance)
    {
        string combined = phenomena + significance;
        if (combined.Contains("超大豪雨", StringComparison.Ordinal)
            || combined.Contains("大豪雨", StringComparison.Ordinal)
            || combined.Contains("陸上颱風", StringComparison.Ordinal)
            || combined.Contains("紅色", StringComparison.Ordinal))
            return "red";
        if (combined.Contains("豪雨", StringComparison.Ordinal)
            || combined.Contains("颱風", StringComparison.Ordinal)
            || combined.Contains("橙色", StringComparison.Ordinal)
            || combined.Contains("橘色", StringComparison.Ordinal))
            return "orange";
        return "yellow";
    }

    private static JsonElement? FindForecastLocation(JsonElement root, City city, string? county)
    {
        if (GetCI(root, "records") is not { } records) return null;
        if (GetCI(records, "Locations", "locations") is not { ValueKind: JsonValueKind.Array } groups) return null;

        string target = (county ?? "").Replace('台', '臺');
        JsonElement? nearest = null;
        double bestDist = double.MaxValue;

        foreach (var group in groups.EnumerateArray())
        {
            if (GetCI(group, "Location", "location") is not { ValueKind: JsonValueKind.Array } list) continue;
            foreach (var loc in list.EnumerateArray())
            {
                string locName = (TextCI(loc, "LocationName", "locationName") ?? "").Trim().Replace('台', '臺');
                if (target.Length > 0 && locName == target) return loc;

                if (TryValidNumber(loc, -90, 90, out double lat, "Latitude", "latitude")
                    && TryValidNumber(loc, -180, 180, out double lon, "Longitude", "longitude"))
                {
                    double dist = Geo.DistanceKm(city.Latitude, city.Longitude, lat, lon);
                    if (dist < bestDist) { bestDist = dist; nearest = loc; }
                }
            }
        }
        return nearest;
    }

    internal static int? ParseCwaOrTextWmo(string? codeStr, string? text)
    {
        if (!string.IsNullOrWhiteSpace(codeStr) && int.TryParse(codeStr.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int cwaCode))
        {
            if (MapCwaCodeToWmo(cwaCode) is { } mapped) return mapped;
        }
        return !string.IsNullOrWhiteSpace(text) && !IsSentinel(text) ? MapConditionTextToWmo(text.Trim()) : null;
    }

    internal static int? MapCwaCodeToWmo(int code) => code switch
    {
        1 => 0,
        2 or 3 => 1,
        4 => 2,
        5 or 6 or 7 => 3,
        8 or 9 or 10 or 11 or 12 or 13 or 14 or 19 or 20 or 29 or 30 or 31 or 32 or 38 or 39 => 80,
        15 or 16 or 17 or 18 or 21 or 22 or 33 or 34 or 35 or 36 or 41 => 95,
        23 or 37 => 68,
        24 or 25 or 26 or 27 or 28 => 45,
        42 => 73,
        _ => null
    };

    internal static int? MapConditionTextToWmo(string text)
    {
        if (text.Contains("雷", StringComparison.Ordinal)) return 95;
        if (text.Contains("雪", StringComparison.Ordinal)) return text.Contains("雨", StringComparison.Ordinal) ? 68 : 73;
        if (text.Contains("豪雨", StringComparison.Ordinal) || text.Contains("大雨", StringComparison.Ordinal)) return 65;
        if (text.Contains("陣雨", StringComparison.Ordinal)) return 80;
        if (text.Contains("雨", StringComparison.Ordinal)) return 61;
        if (text.Contains("霧", StringComparison.Ordinal)) return 45;
        if (text.Contains("霾", StringComparison.Ordinal)) return 5;
        if (text.Contains("陰", StringComparison.Ordinal)) return 3;
        if (text.Contains("多雲", StringComparison.Ordinal)) return text.Contains("晴", StringComparison.Ordinal) ? 1 : 2;
        if (text.Contains("晴", StringComparison.Ordinal)) return 0;
        return null;
    }

    private static bool IsSentinel(string text)
    {
        string t = text.Trim();
        return t.Length == 0 || t is "-99" or "-99.0" or "-999" or "-999.0" or "X" or "x" or "T" or "--" or "-";
    }

    private static bool TryValidNumber(JsonElement obj, double min, double max, out double value, params string[] names)
    {
        value = double.NaN;
        if (GetCI(obj, names) is not { } el) return false;
        return TryParseValidNumber(el, min, max, out value);
    }

    private static bool TryReadElemNumber(JsonElement obj, double min, double max, out double value, params string[] names)
    {
        value = double.NaN;
        if (GetCI(obj, names) is not { } el) return false;
        return TryParseValidNumber(el, min, max, out value);
    }

    private static bool TryParseValidNumber(JsonElement el, double min, double max, out double value)
    {
        value = double.NaN;
        if (el.ValueKind == JsonValueKind.Number)
        {
            value = el.GetDouble();
        }
        else if (el.ValueKind == JsonValueKind.String)
        {
            string? s = el.GetString();
            if (s is null || IsSentinel(s)) return false;
            if (!double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                return false;
        }
        else
        {
            return false;
        }
        return double.IsFinite(value) && value >= min && value <= max;
    }

    private static JsonElement? GetCI(JsonElement obj, params string[] names)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        foreach (string name in names)
            if (obj.TryGetProperty(name, out var exact)) return exact;
        foreach (var prop in obj.EnumerateObject())
            foreach (string name in names)
                if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                    return prop.Value;
        return null;
    }

    private static string? TextCI(JsonElement obj, params string[] names)
    {
        if (GetCI(obj, names) is not { } el) return null;
        return el.ValueKind switch
        {
            JsonValueKind.String => el.GetString(),
            JsonValueKind.Number => el.ToString(),
            _ => null
        };
    }

    private static DateTimeOffset? ParseTime(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return DateTimeOffset.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed
            : null;
    }
}
