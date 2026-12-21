using System.Globalization;
using System.Text.Json;
using EdgeBar.Core;

namespace EdgeBar.Core;

public static class Geo
{
    public static bool IsChina(City city) => city.CountryCode is { Length: > 0 } country
        ? country.Equals("CN", StringComparison.OrdinalIgnoreCase)
        : City.SplitLevels(city.Name).LastOrDefault()?.Trim().ToUpperInvariant() is "中国" or "中國" or "CHINA" or "CN";
    public static (string City, string Province) Parts(City city) => City.GeoPartsOf(city.Name);
    public static double UtcOffsetHours(City city, DateTimeOffset? at = null) => city.TimeZoneId is { Length: > 0 } id && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone.GetUtcOffset(at ?? DateTimeOffset.UtcNow).TotalHours : IsChina(city) ? 8 : (int)Math.Round(city.Longitude / 15.0);

    public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double radius = 6371.0;
        double dLat = (lat2 - lat1) * Math.PI / 180.0, dLon = (lon2 - lon1) * Math.PI / 180.0;
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                 + Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return radius * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }
}

public static class WeatherClock
{
    public static string DateKey(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string MonthKey(DateTime date) => date.ToString("yyyyMM", CultureInfo.InvariantCulture);

    public static TimeSpan Offset(string? zone, City city, DateTimeOffset instant)
        => !string.IsNullOrWhiteSpace(zone) && TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var info)
            ? info.GetUtcOffset(instant) : TimeSpan.FromHours(Geo.UtcOffsetHours(city, instant));

    public static DateTimeOffset Now(WeatherSnapshot s)
    {
        if (!string.IsNullOrWhiteSpace(s.TimeZoneId)
            && TimeZoneInfo.TryFindSystemTimeZoneById(s.TimeZoneId, out var zone))
            return TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone);
        if (s.UtcOffsetMinutes is > -1440 and < 1440)
        {
            try { return DateTimeOffset.Now.ToOffset(TimeSpan.FromMinutes(s.UtcOffsetMinutes)); } catch { }
        }
        return DateTimeOffset.Now;
    }

    public static DateTimeOffset? MinuteAt(WeatherSnapshot s, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        bool explicitOffset = text.EndsWith('Z') || (text.Length >= 6 && text[^6] is '+' or '-' && text[^3] == ':');
        if (explicitOffset)
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamped) ? stamped : null;
        if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)) return null;
        try { return new DateTimeOffset(local, s.TimeZoneId is { Length: > 0 } id && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone.GetUtcOffset(local) : Now(s).Offset); } catch { return null; }
    }

}

public static class WeatherCodes
{
    private static readonly double[] WindUpper = [0.2, 1.5, 3.3, 5.4, 7.9, 10.7, 13.8, 17.1, 20.7, 24.4, 28.4, 32.6, 36.9];

    public static int FromWindSpeed(double? kmh)
    {
        if (kmh is not { } speed || double.IsNaN(speed)) return -1;
        double ms = speed / 3.6;
        for (int i = 0; i < WindUpper.Length; i++) if (ms <= WindUpper[i]) return i;
        return 12;
    }

    public static double Compass8Angle(double deg)
    {
        if (double.IsNaN(deg)) return double.NaN;
        double d = (deg % 360 + 360) % 360;
        return Math.Round(d / 45, MidpointRounding.AwayFromZero) * 45 % 360;
    }

    public static double Wind8Angle(string? text, double deg)
    {
        double fromText = DegreesFromText(text);
        return double.IsNaN(fromText) ? Compass8Angle(deg) : Compass8Angle(fromText);
    }

    public static string DegreeToCompass(double deg)
    {
        string[] names = [Loc.S("weathersources_tools.n"), Loc.S("weathersources_tools.ne"), Loc.S("weathersources_tools.e"), Loc.S("weathersources_tools.se"),
                          Loc.S("weathersources_tools.s"), Loc.S("weathersources_tools.sw"), Loc.S("weathersources_tools.w"), Loc.S("weathersources_tools.nw")];
        double angle = Compass8Angle(deg);
        if (double.IsNaN(angle)) return "";
        return names[((int)angle / 45) % 8];
    }

    public static int AqiBand(int aqi) => aqi switch
    {
        < 0 => 0, <= 50 => 1, <= 100 => 2, <= 150 => 3, <= 200 => 4, <= 300 => 5, _ => 6
    };

    public static string UsAqiText(int aqi) => aqi switch
    {
        < 0 => "",
        <= 50 => Loc.S("weathersources_tools.good"),
        <= 100 => Loc.S("weathersources_tools.moderate"),
        <= 150 => Loc.S("weathersources_tools.unhealthy_for_sensitive_groups"),
        <= 200 => Loc.S("weathersources_tools.unhealthy"),
        <= 300 => Loc.S("weathersources_tools.very_unhealthy"),
        _ => Loc.S("weathersources_tools.hazardous")
    };

    public static double DegreesFromText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return double.NaN;
        string lower = text.ToLowerInvariant();
        if (text.Contains("东北") || text.Contains("東北") || lower.Contains("ne")) return 45;
        if (text.Contains("东南") || text.Contains("東南") || lower.Contains("se")) return 135;
        if (text.Contains("西南") || lower.Contains("sw")) return 225;
        if (text.Contains("西北") || lower.Contains("nw")) return 315;
        if (text.Contains('北') || lower is "n" or "north") return 0;
        if (text.Contains('东') || text.Contains('東') || lower is "e" or "east") return 90;
        if (text.Contains('南') || lower is "s" or "south") return 180;
        if (text.Contains('西') || lower is "w" or "west") return 270;
        return double.NaN;
    }
}

public static class Json
{
    public static JsonElement? Get(JsonElement root, string name) => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) ? value : null;
    public static string? Text(JsonElement root, string name) => Get(root, name) is { } value && value.ValueKind switch { JsonValueKind.String => true, JsonValueKind.Number => true, _ => false } ? value.ToString() : null;
    public static double? Number(JsonElement root, string name)
    {
        if (Get(root, name) is not { } value) return null;
        if (value.ValueKind == JsonValueKind.Number) return value.GetDouble();
        return double.TryParse(value.ValueKind == JsonValueKind.String ? value.GetString() : null, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }
    public static int? Integer(JsonElement root, string name) => Number(root, name) is { } value ? (int)Math.Round(value) : null;
    public static string Esc(string text) => Uri.EscapeDataString(text);
}
