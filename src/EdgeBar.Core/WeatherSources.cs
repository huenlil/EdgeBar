using EdgeBar.Core;

namespace EdgeBar.Core;

public sealed record WeatherSourceInfo(string Id, string Name, WeatherDomain[] Domains);

public interface IWeatherSource
{
    WeatherSourceInfo Info { get; }
    bool CanServe(City city, WeatherSettings settings);
    Task<WeatherPart?> FetchAsync(City city, WeatherSettings settings, IReadOnlyCollection<WeatherDomain> need, CancellationToken token);
}

public static class WeatherSources
{
    public static readonly IWeatherSource[] All =
    [
        new OpenMeteoSource()
    ];
    public static readonly IWeatherSource Nws = new NwsSource();
    public static readonly IWeatherSource Cwa = new CwaSource();
    public static readonly IWeatherSource Auto = new AutoSource();
    public static IWeatherSource? Find(string id)
        => All.FirstOrDefault(s => s.Info.Id == id)
            ?? (id == Nws.Info.Id ? Nws : id == Cwa.Info.Id ? Cwa : id == Auto.Info.Id ? Auto : null);
    public static string Name(string id) => Find(id)?.Info.Name ?? id;

    public static IWeatherSource? Owner(WeatherDomain domain, City city, WeatherSettings settings, string sourceId)
    {
        var chosen = Find(sourceId == WeatherSettings.AutoSource ? OpenMeteoSource.Id : sourceId);
        bool serves = chosen is not null && chosen.Info.Domains.Contains(domain) && chosen.CanServe(city, settings);
        if (Cwa.Info.Domains.Contains(domain) && Cwa.CanServe(city, settings))
            return Cwa;
        if (domain == WeatherDomain.Warning && NwsSource.InUnitedStates(city) is { } us)
            return us ? Nws : serves ? chosen : null;
        if (domain == WeatherDomain.Warning && !serves)
            return Nws.CanServe(city, settings) ? Nws : null;
        return serves ? chosen : null;
    }
}

public sealed class AutoSource : IWeatherSource
{
    public WeatherSourceInfo Info => new(WeatherSettings.AutoSource, Loc.S("weathersources.automatic"), Enum.GetValues<WeatherDomain>());
    public bool CanServe(City city, WeatherSettings settings) => true;
    public async Task<WeatherPart?> FetchAsync(City city, WeatherSettings settings, IReadOnlyCollection<WeatherDomain> need, CancellationToken token)
        => (await WeatherAggregator.FetchPartAsync(city, settings, Info.Id, need, token)).Part;
}
