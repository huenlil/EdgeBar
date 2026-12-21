using System.Globalization;
using System.Text.Json;

namespace EdgeBar.Core;

public sealed class NwsSource : IWeatherSource
{
    public const string Id = "nws";
    private static readonly TimeSpan AlertLife = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan PlaceLife = TimeSpan.FromDays(60);
    private const string Inside = "us", Outside = "outside";
    public WeatherSourceInfo Info { get; } = new(Id, "NWS", [WeatherDomain.Warning]);

    internal static Func<string, CancellationToken, Task<HttpResult>> Get = (url, token) => WeatherHttp.GetAsync(Id, url, token, request =>
    {
        request.Headers.UserAgent.Clear();
        request.Headers.UserAgent.ParseAdd("EdgeBar/" + ApplicationVersion.Current);
        request.Headers.Accept.Clear();
        request.Headers.Accept.ParseAdd("application/geo+json");
    });

    public static bool? InUnitedStates(City city)
    {
        if (city.CountryCode is { Length: > 0 } code) return code.Equals("US", StringComparison.OrdinalIgnoreCase);
        string country = City.SplitLevels(city.Name).LastOrDefault() ?? "";
        if (country is "美国" or "美國" || country.Equals("United States", StringComparison.OrdinalIgnoreCase)
            || country.Equals("United States of America", StringComparison.OrdinalIgnoreCase) || country.Equals("USA", StringComparison.OrdinalIgnoreCase)) return true;
        if (Geo.IsChina(city)) return false;
        return NearUnitedStates(city.Latitude, city.Longitude) ? null : false;
    }

    internal static bool NearUnitedStates(double latitude, double longitude)
        => (latitude is >= 24 and <= 50 && longitude is >= -125.5 and <= -66.5)
        || (latitude is >= 51 and <= 72 && (longitude is >= -180 and <= -129.5 || longitude is >= 172 and <= 180))
        || (latitude is >= 18.5 and <= 22.5 && longitude is >= -161 and <= -154.5);

    public bool CanServe(City city, WeatherSettings settings) => InUnitedStates(city) != false;

    public async Task<WeatherPart?> FetchAsync(City city, WeatherSettings settings, IReadOnlyCollection<WeatherDomain> need, CancellationToken token)
    {
        if (!need.Contains(WeatherDomain.Warning) || !CanServe(city, settings)) return null;
        string point = FormattableString.Invariant($"{city.Latitude:0.####},{city.Longitude:0.####}");
        string url = "https://api.weather.gov/alerts/active?point=" + point;
        if (InUnitedStates(city) is null && await PlaceAsync(city, url, token).ConfigureAwait(false) != Inside) return null;
        var warnings = await WeatherCache.GetAsync<List<WarningItem>>(Id, "v3|alerts|" + Site(city), AlertLife, async ct =>
        {
            var result = await Get(url, ct).ConfigureAwait(false);
            return result.Body is not null ? Parse(result.Body) : null;
        }, token).ConfigureAwait(false);
        return warnings is not null ? new WeatherPart { Warnings = warnings } : null;
    }

    private static string Site(City city) => FormattableString.Invariant($"{city.Latitude:0.00},{city.Longitude:0.00}");

    private static async Task<string?> PlaceAsync(City city, string url, CancellationToken token)
    {
        using var scope = WeatherCache.Cached();
        return await WeatherCache.GetAsync<string>(Id, "place|" + Site(city), PlaceLife, async ct =>
        {
            var result = await Get(url, ct).ConfigureAwait(false);
            return result.Status == 400 ? Outside : result.Body is not null && Parse(result.Body) is not null ? Inside : null;
        }, token).ConfigureAwait(false);
    }

    internal static List<WarningItem>? Parse(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (Json.Get(doc.RootElement, "features") is not { ValueKind: JsonValueKind.Array } features) return null;
            var result = new List<WarningItem>();
            foreach (var feature in features.EnumerateArray())
            {
                if (Json.Get(feature, "properties") is not { ValueKind: JsonValueKind.Object } item) continue;
                if (Json.Text(item, "status") is { } status && !status.Equals("Actual", StringComparison.OrdinalIgnoreCase)) continue;
                if (Json.Text(item, "messageType") is { } kind && kind.Equals("Cancel", StringComparison.OrdinalIgnoreCase)) continue;
                if (Json.Text(item, "urgency") is { Length: > 0 } urgency && urgency.Equals("Past", StringComparison.OrdinalIgnoreCase)) continue;
                string severity = (Json.Text(item, "severity") ?? "").ToLowerInvariant();
                string evt = Json.Text(item, "event") ?? "";
                result.Add(new WarningItem
                {
                    Id = Json.Text(item, "id") ?? "",
                    Title = evt,
                    Type = evt,
                    Text = Json.Text(item, "description") ?? "",
                    Level = severity is "extreme" or "severe" or "moderate" or "minor" ? severity : "minor",
                    Instruction = Json.Text(item, "instruction") ?? "",
                    Sender = Json.Text(item, "senderName") ?? "",
                    IssuedAt = Time(item, "sent"),
                    EffectiveAt = Time(item, "onset") ?? Time(item, "effective"),
                    ExpireTime = Time(item, "ends") ?? Time(item, "expires")
                });
            }
            return result;
        }
        catch (JsonException) { return null; }
    }

    private static DateTimeOffset? Time(JsonElement item, string name)
        => Json.Text(item, name) is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;
}
