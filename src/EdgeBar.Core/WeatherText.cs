using System.Globalization;

namespace EdgeBar.Core;

public enum WarningTone { Blue, Yellow, Orange, Red }

public enum WarningIconFamily { Generic, Wind, Rain, Thunder, Cold, Heat, FogDust }

public static class WeatherText
{

    public static string Condition(int? code, bool day = true)
        => code is { } value ? Condition(value, day) : Loc.S("mainwindow_shelfdetail.unknown");

    public static string Condition(int code, bool day = true) => code switch
    {
        0 => day ? Loc.S("weathertext.sunny") : Loc.S("weathertext.clear"),
        1 => Loc.S("weathertext.mainly_clear"),
        2 => Loc.S("weathertext.partly_cloudy"),
        3 => Loc.S("weathertext.cloudy"),
        5 => Loc.S("weathertext.haze"),
        6 => Loc.S("weathertext.dust"),
        7 => Loc.S("weathertext.blowing_sand"),
        9 => Loc.S("weathertext.sandstorm"),
        10 => Loc.S("weathertext.mist"),
        18 => Loc.S("weathertext.squalls"),
        34 => Loc.S("weathertext.severe_sandstorm"),
        38 => Loc.S("weathertext.blizzard"),
        45 => Loc.S("weathertext.fog"),
        47 => Loc.S("weathertext.dense_fog"),
        48 => Loc.S("weathertext.freezing_fog"),
        51 => Loc.S("weathertext.light_drizzle"),
        53 => Loc.S("weathertext.drizzle"),
        55 => Loc.S("weathertext.dense_drizzle"),
        56 or 57 or 66 or 67 => Loc.S("weathertext.freezing_rain"),
        61 => Loc.S("weathertext.light_rain"),
        63 => Loc.S("weathertext.rain"),
        65 => Loc.S("weathertext.heavy_rain"),
        68 or 69 => Loc.S("weathertext.sleet"),
        71 => Loc.S("weathertext.light_snow"),
        73 => Loc.S("weathertext.snow"),
        75 => Loc.S("weathertext.heavy_snow"),
        77 => Loc.S("weathertext.snow_grains"),
        80 or 81 => Loc.S("weathertext.showers"),
        82 => Loc.S("weathertext.heavy_showers"),
        85 or 86 => Loc.S("weathertext.snow_showers"),
        95 => Loc.S("weathertext.thunderstorm"),
        97 => Loc.S("weathertext.heavy_thunderstorm"),
        96 or 99 => Loc.S("weathertext.thunderstorm_with_hail"),
        _ => Loc.S("mainwindow_shelfdetail.unknown")
    };

    public static string Condition(WeatherSnapshot s)
    {
        if (s.Current.Condition is { Length: > 0 } raw)
        {
            string trimmed = raw.Trim();
            if (trimmed is "热" or "Hot") return Loc.S("weathertext.hot");
            if (trimmed is "冷" or "Cold") return Loc.S("weathertext.cold");
            if (trimmed.Length > 0 && s.Current.Code is null && (!Loc.IsEnglish || trimmed.All(ch => ch < 128))) return trimmed;
        }
        return Condition(s.Current.Code, s.IsDay);
    }

    public static string DayCondition(DayPoint day)
    {
        string? Words(string? text, int? code, bool daytime) => !string.IsNullOrWhiteSpace(text) ? text.Trim() : code is { } c ? Condition(c, daytime) : null;
        string? first = Words(day.Condition, day.Code, true), second = Words(day.NightCondition, day.NightCode, false);
        if (first is null) return second ?? "";
        if (second is null || second == first || second == Condition(0, false) && first == Condition(0, true)) return first;
        return Loc.T(first + "转" + second, first + " to " + Lower(second));
    }

    private static string Lower(string text) => text.Length > 0 && char.IsUpper(text[0]) && (text.Length == 1 || !char.IsUpper(text[1])) ? char.ToLowerInvariant(text[0]) + text[1..] : text;

    public static bool Precipitation(int? code) => code is 38 or (>= 51 and <= 69) or (>= 71 and <= 77) or (>= 80 and <= 86) or (>= 95 and <= 99);
    public static bool Snow(int? code) => code is 38 or (>= 71 and <= 77) or 85 or 86;
    public static bool Sleet(int? code) => code is 68 or 69;
    public static int Sky(int? code) => code switch { 0 or 1 => 0, 2 => 1, null => -1, _ when Precipitation(code) => -1, _ => 2 };

    public static double Temperature(double celsius, TemperatureUnit unit) => unit == TemperatureUnit.Fahrenheit ? celsius * 9 / 5 + 32 : celsius;

    public static string? Degree(double? celsius, TemperatureUnit unit) => Figure(celsius, unit) is { } figure ? figure + Unit(unit) : null;

    public static string? Exact(double? celsius, TemperatureUnit unit)
        => celsius is { } c && double.IsFinite(c) ? (Math.Round(Temperature(c, unit), 2, MidpointRounding.AwayFromZero) + 0.0).ToString("0.##", CultureInfo.InvariantCulture) + Unit(unit) : null;

    public static string? Figure(double? celsius, TemperatureUnit unit)
        => celsius is { } c && double.IsFinite(c) ? Whole(Temperature(c, unit)).ToString(CultureInfo.InvariantCulture) : null;

    public static string Unit(TemperatureUnit unit) => unit == TemperatureUnit.Fahrenheit ? "°F" : "°C";

    public static string? Range(double? lowC, double? highC, TemperatureUnit unit)
    {
        if (Figure(lowC, unit) is not { } low) return Degree(highC, unit);
        if (Figure(highC, unit) is not { } high) return Degree(lowC, unit);
        return low + Loc.S("weathertext.text") + high + Unit(unit);
    }

    public static int Whole(double value) { int whole = (int)Math.Round(value, MidpointRounding.AwayFromZero); return whole == 0 ? 0 : whole; }

    public static int Difference(double celsius, TemperatureUnit unit) => Whole(unit == TemperatureUnit.Fahrenheit ? celsius * 1.8 : celsius);

    public static string Percent(double value) => Whole(value).ToString(CultureInfo.InvariantCulture) + "%";

    public static string? Direction(string? text, double? degrees)
    {
        double angle = WeatherCodes.DegreesFromText(text);
        if (double.IsNaN(angle) && degrees is { } d && double.IsFinite(d)) angle = d;
        if (double.IsNaN(angle)) return null;
        string name = WeatherCodes.DegreeToCompass(angle);
        return name.Length == 0 ? null : name;
    }

    public static string? Wind(double? kmh, string? direction, double? degrees, int? scale, WindUnit unit, bool wind = false)
    {
        string? toward = Direction(direction, degrees);
        string? strength = WindStrength(kmh, scale, unit);
        if (strength is null) return toward is null ? null : wind ? Loc.T(toward + "风", toward) : toward;
        if (toward is null) return strength;
        return Loc.T((wind ? toward + "风" : toward) + " " + strength, toward + " " + strength);
    }

    public static string? WindStrength(double? kmh, int? scale, WindUnit unit)
    {
        if (unit == WindUnit.Scale)
        {
            int level = scale ?? (kmh is { } speed && double.IsFinite(speed) ? WeatherCodes.FromWindSpeed(speed) : -1);
            return level < 0 ? null : Loc.S("weathertext.force", level);
        }
        if (kmh is not { } value || !double.IsFinite(value)) return null;
        return unit switch
        {
            WindUnit.Ms => Whole(value / 3.6) + " m/s",
            WindUnit.Mph => Whole(value / 1.609344) + " mph",
            _ => Whole(value) + " km/h"
        };
    }

    public static string? Pressure(double? hpa, TemperatureUnit unit) => hpa is not { } value || !double.IsFinite(value) ? null
        : unit == TemperatureUnit.Fahrenheit ? (value * 0.0295299830714).ToString("0.00", CultureInfo.InvariantCulture) + " inHg"
        : Whole(value).ToString(CultureInfo.InvariantCulture) + " hPa";

    public static string? Distance(double? km, TemperatureUnit unit)
    {
        if (km is not { } value || !double.IsFinite(value)) return null;
        double shown = unit == TemperatureUnit.Fahrenheit ? value / 1.609344 : value;
        string number = shown < 10 ? shown.ToString("0.#", CultureInfo.InvariantCulture) : Whole(shown).ToString(CultureInfo.InvariantCulture);
        return number + (unit == TemperatureUnit.Fahrenheit ? " mi" : " km");
    }

    public static string? Uv(double? index)
    {
        if (index is not { } value || !double.IsFinite(value)) return null;
        int whole = Math.Max(0, Whole(value));
        string level = whole switch
        {
            <= 2 => Loc.S("weathertext.low"), <= 5 => Loc.S("weathersources_tools.moderate"), <= 7 => Loc.S("weathertext.high"),
            <= 10 => Loc.S("weathertext.very_high"), _ => Loc.S("weathertext.extreme")
        };
        return whole + " " + level;
    }

    public static string AirLevel(int aqi) => WeatherCodes.AqiBand(aqi) switch
    {
        1 => Loc.S("weathersources_tools.good"), 2 => Loc.S("weathertext.moderate"), 3 => Loc.S("weathertext.sensitive"),
        4 => Loc.S("weathertext.unhealthy"), 5 => Loc.S("weathertext.very_unhealthy"), 6 => Loc.S("weathertext.hazardous"), _ => ""
    };

    public static readonly string[] AirColors = ["#6CC892", "#E2BD6E", "#EDA067", "#EC7B7B", "#A88DEE", "#9A5B6B"];

    public static string? AirStandard(string? standard) => standard switch
    {
        "us_aqi" => "US AQI",
        _ => null
    };

    public static string MoonPhase(DateOnly date)
    {
        double age = WeatherDotSky.MoonAge(new DateTimeOffset(date.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc)));
        int phase = (int)Math.Floor(age * 8.0 + 0.5) % 8;
        return phase switch
        {
            0 => Loc.S("weathertext.new_moon"), 1 => Loc.S("weathertext.waxing_crescent"), 2 => Loc.S("weathertext.first_quarter"),
            3 => Loc.S("weathertext.waxing_gibbous"), 4 => Loc.S("weathertext.full_moon"), 5 => Loc.S("weathertext.waning_gibbous"),
            6 => Loc.S("weathertext.last_quarter"), _ => Loc.S("weathertext.waning_crescent")
        };
    }

    public static string Clock(DateTime time) => Loc.IsEnglish ? time.ToString("h:mm tt", CultureInfo.InvariantCulture) : time.ToString("HH:mm", CultureInfo.InvariantCulture);
    public static string Hour(int hour) => Loc.IsEnglish ? (hour % 12 == 0 ? 12 : hour % 12) + (hour < 12 ? " AM" : " PM") : hour + (Loc.IsTraditional ? "時" : "时");
    public static string Weekday(DayOfWeek day) => Loc.IsEnglish ? CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedDayName(day) : (Loc.IsTraditional ? "週" : "周") + "日一二三四五六"[(int)day];

    public static DateTime? Local(string? text)
        => text is { Length: >= 10 } && DateTime.TryParse(text.Length > 16 ? text[..16] : text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

    public static WarningTone Tone(WarningItem warning) => (warning.Level ?? "").Trim().ToLowerInvariant() switch
    {
        "yellow" or "amber" or "moderate" => WarningTone.Yellow,
        "orange" or "severe" => WarningTone.Orange,
        "red" or "purple" or "black" or "extreme" => WarningTone.Red,
        _ => WarningTone.Blue
    };

    public static WarningIconFamily WarningIcon(WarningItem warning)
    {
        string text = ((warning.Type ?? "") + " " + (warning.Title ?? "")).ToLowerInvariant();
        if (ContainsAny(text, "雷", "冰雹", "thunder", "lightning", "hail")) return WarningIconFamily.Thunder;
        if (ContainsAny(text, "大风", "台风", "飓风", "龙卷", "阵风", "飑", "gale", "wind", "typhoon", "hurricane", "tornado", "squall", "tropical storm")) return WarningIconFamily.Wind;
        if (ContainsAny(text, "暴雨", "降雨", "洪水", "内涝", "山洪", "地质", "泥石流", "积水", "rain", "flood", "tsunami", "surf", "rip current")) return WarningIconFamily.Rain;
        if (ContainsAny(text, "寒潮", "暴雪", "降雪", "大雪", "结冰", "冰冻", "冻雨", "霜冻", "低温", "冷", "cold", "snow", "blizzard", "freeze", "frost", "ice", "winter", "avalanche")) return WarningIconFamily.Cold;
        if (ContainsAny(text, "高温", "干旱", "热浪", "火险", "森林火", "草原火", "heat", "drought", "fire", "red flag")) return WarningIconFamily.Heat;
        if (ContainsAny(text, "雾", "霾", "沙尘", "扬沙", "浮尘", "空气", "fog", "haze", "dust", "smoke", "air quality")) return WarningIconFamily.FogDust;
        return WarningIconFamily.Generic;
    }

    private static bool ContainsAny(string haystack, params string[] needles)
    {
        foreach (var n in needles)
            if (haystack.Contains(n, StringComparison.Ordinal)) return true;
        return false;
    }

    private static readonly string[] Kinds = ["Warning", "Watch", "Advisory", "Statement", "Emergency", "Alert", "Outlook", "Message"];
    public static string WarningName(WarningItem warning)
    {
        string type = (warning.Type ?? "").Trim();
        if (type.Length == 0) return (warning.Title ?? "").Trim();
        if (warning.Id.StartsWith("cwa:", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(warning.Title) ? type : warning.Title.Trim();
        if (WeatherAlerted.FromNws(warning) || Kinds.Any(kind => type.EndsWith(" " + kind, StringComparison.OrdinalIgnoreCase))) return type;
        if (type.EndsWith("预警", StringComparison.Ordinal)) type = type[..^2];
        string raw = (warning.Level ?? "").Trim().ToLowerInvariant();
        return raw switch
        {
            "black" => Loc.S("weathertext.black_warning", type),
            "white" => Loc.S("weathertext.white_warning", type),
            "red" or "purple" or "extreme" => Loc.S("weathertext.red_warning", type),
            "orange" or "severe" => Loc.S("weathertext.orange_warning", type),
            "yellow" or "amber" or "moderate" => Loc.S("weathertext.yellow_warning", type),
            "blue" or "minor" => Loc.S("weathertext.blue_warning", type),
            _ => Loc.S("weathertext.warning", type)
        };
    }

    public static string WarningStatusText(WarningItem warning, DateTimeOffset now)
    {
        if (warning.EffectiveAt is { } eff && eff > now)
        {
            var wait = eff - now;
            if (wait.TotalMinutes < 60)
            {
                int mins = Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes));
                return Loc.S("weathertext.starts_in_m", mins);
            }
            int hrs = Math.Max(1, (int)Math.Round(wait.TotalHours));
            return Loc.S("weathertext.starts_in_h", hrs);
        }
        if (warning.ExpireTime is { } exp && exp > now)
        {
            var left = exp - now;
            if (left <= TimeSpan.FromMinutes(30))
            {
                int mins = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));
                return Loc.S("weathertext.ends_in_m", mins);
            }
            var local = exp.ToOffset(now.Offset).DateTime;
            string when = local.Date == now.DateTime.Date ? Clock(local) : local.ToString("M/d ", CultureInfo.InvariantCulture) + Clock(local);
            return Loc.S("weathertext.until", when);
        }
        return "";
    }

    private static readonly (WeatherDomain Domain, string Chinese, string English)[] Parts =
    [
        (WeatherDomain.Current, "实况", "Now"), (WeatherDomain.Minutely, "两小时降水", "Next two hours"), (WeatherDomain.Hourly, "逐小时", "Hourly"),
        (WeatherDomain.Daily, "逐日", "Daily"), (WeatherDomain.History, "昨天", "Yesterday"), (WeatherDomain.Air, "空气质量", "Air quality"),
        (WeatherDomain.Indices, "生活指数", "Indices"), (WeatherDomain.Warning, "预警", "Warnings")
    ];
    public static string? SourceList(IReadOnlyDictionary<string, string> sources)
    {
        var given = Parts.Select(part => (Name: Loc.T(part.Chinese, part.English), Source: sources.GetValueOrDefault(part.Domain.ToString())?.Trim() ?? ""))
            .Where(part => part.Source.Length > 0).ToList();
        var services = given.SelectMany(part => part.Source.Split(" + ", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)).Distinct(StringComparer.Ordinal);
        if (services.Count() <= 1) return null;
        return string.Join("\n", given.GroupBy(part => part.Source, StringComparer.Ordinal)
            .Select(group => string.Join(Loc.S("common.text_4"), group.Select(part => part.Name)) + Loc.S("common.text_7") + group.Key));
    }

    public static string WarningCount(int count) => count <= 1 ? "" : Loc.T($" 等 {count} 条", $" +{count - 1}");

    public static List<string> Paragraphs(string? text)
    {
        var paragraphs = new List<string>();
        string all = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (var block in System.Text.RegularExpressions.Regex.Split(all, @"\n[ \t]*\n"))
        {
            string joined = string.Join(" ", block.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));
            if (joined.Length > 0) paragraphs.Add(joined);
        }
        return paragraphs;
    }

    public static WarningItem[] Active(IEnumerable<WarningItem> warnings, DateTimeOffset now)
        => Active(warnings, now, fetchedAt: null);

    public static WarningItem[] Active(IEnumerable<WarningItem> warnings, DateTimeOffset now, DateTimeOffset? fetchedAt)
    {
        var live = new List<WarningItem>();
        foreach (var warning in warnings)
        {
            if (warning.ExpireTime is { } expiry && expiry <= now) continue;
            if (warning.ExpireTime is null && fetchedAt is { } fetched && now - fetched > TimeSpan.FromHours(12)) continue;
            live.Add(warning);
        }
        if (live.Count == 0) return [];
        var superseded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var w in live)
            if (w.SupersedesIds is { Length: > 0 } ids)
                foreach (var id in ids)
                    if (!string.IsNullOrWhiteSpace(id)) superseded.Add(id.Trim());
        if (superseded.Count > 0)
            live.RemoveAll(w => !string.IsNullOrWhiteSpace(w.Id) && superseded.Contains(w.Id.Trim()));

        var deduped = new List<WarningItem>(live.Count);
        var byKey = new Dictionary<(string Type, WarningTone Tone, string Sender, DateTimeOffset? EffectiveAt, DateTimeOffset? ExpireTime), int>();
        foreach (var w in live)
        {
            string t = (w.Type ?? "").Trim();
            if (t.Length == 0) { deduped.Add(w); continue; }
            var key = (t.ToLowerInvariant(), Tone(w), (w.Sender ?? "").Trim().ToLowerInvariant(), w.EffectiveAt, w.ExpireTime);
            if (!byKey.TryGetValue(key, out int idx))
            {
                byKey[key] = deduped.Count;
                deduped.Add(w);
            }
            else
            {
                var prev = deduped[idx];
                bool newer = (w.IssuedAt ?? DateTimeOffset.MinValue) > (prev.IssuedAt ?? DateTimeOffset.MinValue);
                if (newer) deduped[idx] = w;
            }
        }

        return deduped
            .OrderByDescending(Tone)
            .ThenBy(w => w.EffectiveAt is { } eff && eff > now ? 1 : 0)
            .ThenByDescending(w => w.IssuedAt ?? DateTimeOffset.MinValue)
            .ToArray();
    }
}
