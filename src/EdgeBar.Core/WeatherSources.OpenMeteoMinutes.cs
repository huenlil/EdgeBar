using System.Globalization;
using System.Text.Json;

namespace EdgeBar.Core;

public static class OpenMeteoMinutes
{
    public const int Span = 15, Points = 8;
    public static readonly string[] Models = ["icon_d2", "meteofrance_arome_france_hd", "ncep_rrfs_north_america"];
    public const string NoModel = "none";
    private const string Namespace = "openmeteo";
    private static readonly TimeSpan ModelLife = TimeSpan.FromDays(60);
    private static readonly TimeSpan BodyLife = TimeSpan.FromMinutes(15);

    internal static Func<string, CancellationToken, Task<HttpResult>> Get = (url, token) => WeatherHttp.GetAsync(Namespace, url, token);

    public static async Task<List<MinutePoint>?> FetchAsync(City city, Func<DateTimeOffset> now, CancellationToken token)
    {
        string site = Site(city);
        string? model = await ModelAsync(city, site, renew: false, token).ConfigureAwait(false);
        if (model is null or NoModel) return null;
        var (points, status) = await PointsAsync(city, site, model, token).ConfigureAwait(false);
        if (status == 400)
        {
            model = await ModelAsync(city, site, renew: true, token).ConfigureAwait(false);
            if (model is null or NoModel) return null;
            (points, _) = await PointsAsync(city, site, model, token).ConfigureAwait(false);
        }
        return points is null ? null : Slice(points, now());
    }

    internal static string Site(City city) => FormattableString.Invariant($"{city.Latitude:0.00},{city.Longitude:0.00}");
    private static string Location(City city)
        => FormattableString.Invariant($"latitude={city.Latitude:0.####}&longitude={city.Longitude:0.####}&timezone=auto");

    private static async Task<string?> ModelAsync(City city, string site, bool renew, CancellationToken token)
    {
        using var scope = renew ? WeatherCache.Fresh() : WeatherCache.Cached();
        return await WeatherCache.GetAsync<string>(Namespace, "model15|" + site, ModelLife, async ct =>
        {
            var result = await Get($"https://api.open-meteo.com/v1/forecast?{Location(city)}&minutely_15=precipitation&forecast_minutely_15={Points}&models={string.Join(',', Models)},best_match", ct).ConfigureAwait(false);
            if (result.Status == 400) return NoModel;
            return result.Body is null ? null : PickModel(result.Body);
        }, token, allowStale: !renew).ConfigureAwait(false);
    }

    internal static string? PickModel(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (Json.Get(doc.RootElement, "minutely_15") is not { ValueKind: JsonValueKind.Object } minutes) return NoModel;
            foreach (string model in Models)
                if (Json.Get(minutes, "precipitation_" + model) is { ValueKind: JsonValueKind.Array } values
                    && values.EnumerateArray().Any(value => value.ValueKind == JsonValueKind.Number))
                    return model;
            return NoModel;
        }
        catch (JsonException) { return null; }
    }

    private static async Task<(List<MinutePoint>? Points, int Status)> PointsAsync(City city, string site, string model, CancellationToken token)
    {
        int status = 0;
        var points = await WeatherCache.GetAsync<List<MinutePoint>>(Namespace, $"v2|minute15|{model}|{site}", BodyLife, async ct =>
        {
            var result = await Get($"https://api.open-meteo.com/v1/forecast?{Location(city)}&minutely_15=precipitation&forecast_minutely_15={Points + 2}&models={model}", ct).ConfigureAwait(false);
            status = result.Status;
            return result.Body is not null ? Parse(result.Body, "precipitation", null, limit: Points + 2) : null;
        }, token).ConfigureAwait(false);
        return (points, status);
    }

    private static List<MinutePoint>? Slice(List<MinutePoint> all, DateTimeOffset now)
    {
        var points = new List<MinutePoint>(Points);
        foreach (var point in all)
        {
            if (points.Count >= Points) break;
            if (!DateTimeOffset.TryParse(point.Time, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)) continue;
            if (start.AddMinutes(point.SpanMinutes > 0 ? point.SpanMinutes : Span) <= now) continue;
            points.Add(point);
        }
        return points.Any(point => point.Precip is not null) ? points : null;
    }

    internal static List<MinutePoint>? Parse(string body, string field, DateTimeOffset? now, int limit = Points)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (Json.Get(root, "minutely_15") is not { ValueKind: JsonValueKind.Object } minutes
                || Json.Get(minutes, "time") is not { ValueKind: JsonValueKind.Array } times
                || Json.Get(minutes, field) is not { ValueKind: JsonValueKind.Array } values) return null;
            var offset = TimeSpan.FromSeconds(Json.Integer(root, "utc_offset_seconds") ?? 0);
            var points = new List<MinutePoint>();
            for (int i = 0; i < times.GetArrayLength() && points.Count < limit; i++)
            {
                if (times[i].ValueKind != JsonValueKind.String
                    || !DateTime.TryParse(times[i].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)) continue;
                var end = new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), offset);
                if (now is { } at && end <= at) continue;
                points.Add(new MinutePoint
                {
                    Time = end.AddMinutes(-Span).ToString("yyyy-MM-ddTHH:mmzzz", CultureInfo.InvariantCulture),
                    Precip = i < values.GetArrayLength() && values[i].ValueKind == JsonValueKind.Number ? values[i].GetDouble() : null,
                    SpanMinutes = Span
                });
            }
            return points.Any(point => point.Precip is not null) ? points : null;
        }
        catch (JsonException) { return null; }
    }
}
