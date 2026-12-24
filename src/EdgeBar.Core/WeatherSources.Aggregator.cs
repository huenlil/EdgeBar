using System.Globalization;
using System.Text.Json;
using EdgeBar.Core;

namespace EdgeBar.Core;

public static class WeatherAggregator
{
    internal static readonly TimeSpan SourceTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan HistoryTimeout = TimeSpan.FromSeconds(25);

    public static Task<WeatherSnapshot> FetchAsync(City city, WeatherSettings settings, string sourceId, CancellationToken token, Action<WeatherSnapshot>? progress = null)
        => FetchAsync(city, settings, sourceId, token, progress, TimeProvider.System);

    internal static async Task<WeatherSnapshot> FetchAsync(City city, WeatherSettings settings, string sourceId, CancellationToken token, Action<WeatherSnapshot>? progress, TimeProvider clock)
    {
        string requested = sourceId;
        sourceId = OpenMeteoSource.Id;
        var owners = Enum.GetValues<WeatherDomain>().ToDictionary(domain => domain, domain => WeatherSources.Owner(domain, city, settings, sourceId));
        var parts = new Dictionary<string, WeatherPart>(StringComparer.Ordinal);

        await FetchRoundAsync(city, settings, owners, parts, deferred: false, token: token).ConfigureAwait(false);
        if (progress is not null && owners.Any(owner => owner.Value is not null && IsDeferred(owner.Key)))
            progress(Merge(city, requested, sourceId, owners, parts, clock.GetUtcNow()));
        await FetchRoundAsync(city, settings, owners, parts, deferred: true, token: token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return Merge(city, requested, sourceId, owners, parts, clock.GetUtcNow(), recordHours: true);
    }

    private static bool IsDeferred(WeatherDomain domain)
        => domain is WeatherDomain.History or WeatherDomain.Warning or WeatherDomain.Indices;

    public static async Task<(WeatherPart? Part, Dictionary<string, string> Sources)> FetchPartAsync(City city, WeatherSettings settings, string sourceId,
        IReadOnlyCollection<WeatherDomain> need, CancellationToken token)
    {
        string id = OpenMeteoSource.Id;
        var groups = need.Distinct()
            .Select(domain => (Domain: domain, Owner: WeatherSources.Owner(domain, city, settings, id)))
            .Where(pair => pair.Owner is not null)
            .GroupBy(pair => pair.Owner!, pair => pair.Domain).ToList();
        var results = await Task.WhenAll(groups.Select(async group => (Source: group.Key, Domains: group.ToList(), Part: await TryAsync(group.Key, city, settings, group.ToList(), token).ConfigureAwait(false)))).ConfigureAwait(false);
        WeatherPart? merged = null;
        var sources = new Dictionary<string, string>();
        foreach (var (source, domains, part) in results)
        {
            if (part is null) continue;
            merged ??= new WeatherPart();
            string Name(WeatherDomain domain) => part.Credits?.GetValueOrDefault(domain) ?? source.Info.Name;
            if (domains.Contains(WeatherDomain.Current) && part.Current is not null) { merged.Current ??= part.Current; sources[nameof(WeatherDomain.Current)] = Name(WeatherDomain.Current); }
            if (domains.Contains(WeatherDomain.Minutely) && part.Minutes is { Count: > 0 })
            {
                merged.Minutes ??= part.Minutes; merged.MinuteSummary ??= part.MinuteSummary;
                sources[nameof(WeatherDomain.Minutely)] = Name(WeatherDomain.Minutely);
            }
            if (domains.Contains(WeatherDomain.Warning) && part.Warnings is not null) { merged.Warnings ??= part.Warnings; sources[nameof(WeatherDomain.Warning)] = Name(WeatherDomain.Warning); }
            merged.TimeZone ??= part.TimeZone;
        }
        if (need.Contains(WeatherDomain.Current) && merged?.Current is null
            && groups.Any(g => g.Key.Info.Id == CwaSource.Id && g.Contains(WeatherDomain.Current))
            && WeatherSources.Find(OpenMeteoSource.Id) is { } fallbackSource)
        {
            var fb = await TryAsync(fallbackSource, city, settings, [WeatherDomain.Current], token).ConfigureAwait(false);
            if (fb?.Current is not null)
            {
                merged ??= new WeatherPart();
                merged.Current = fb.Current;
                merged.TimeZone ??= fb.TimeZone;
                sources[nameof(WeatherDomain.Current)] = fb.Credits?.GetValueOrDefault(WeatherDomain.Current) ?? fallbackSource.Info.Name;
            }
        }
        return (merged, sources);
    }

    private static async Task FetchRoundAsync(City city, WeatherSettings settings,
        IReadOnlyDictionary<WeatherDomain, IWeatherSource?> owners, Dictionary<string, WeatherPart> parts,
        bool deferred, CancellationToken token)
    {
        var groups = new Dictionary<(IWeatherSource Source, bool History, bool Air), List<WeatherDomain>>();
        foreach (var (domain, owner) in owners)
        {
            if (owner is null || IsDeferred(domain) != deferred) continue;
            if (domain == WeatherDomain.History && owner is OpenMeteoSource && parts.GetValueOrDefault(owner.Info.Id)?.Days is { Count: > 0 }) continue;
            var key = (owner, domain == WeatherDomain.History, domain == WeatherDomain.Air);
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = [];
            list.Add(domain);
        }
        if (deferred && owners.GetValueOrDefault(WeatherDomain.Hourly) is CwaSource
            && parts.GetValueOrDefault(CwaSource.Id)?.Hours is not { Count: > 0 }
            && WeatherSources.Find(OpenMeteoSource.Id) is { } openMeteo)
        {
            var key = (openMeteo, false, false);
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = [];
            if (!list.Contains(WeatherDomain.Hourly)) list.Add(WeatherDomain.Hourly);
        }
        if (groups.Count == 0) return;
        var results = await Task.WhenAll(groups.Select(async pair =>
            (Id: pair.Key.Source.Info.Id, Part: await TryAsync(pair.Key.Source, city, settings, pair.Value, token, pair.Key.History).ConfigureAwait(false)))).ConfigureAwait(false);
        foreach (var (id, part) in results)
        {
            if (part is null) continue;
            if (parts.TryGetValue(id, out var existing)) Absorb(existing, part);
            else parts[id] = part;
        }
    }

    private static void Absorb(WeatherPart target, WeatherPart extra)
    {
        target.TimeZone ??= extra.TimeZone;
        target.Current ??= extra.Current;
        target.Air ??= extra.Air;
        if (target.Hours is { Count: > 0 } first && extra.Hours is { Count: > 0 } more)
            target.Hours = [.. first.Concat(more.Where(hour => !first.Any(k => k.Time == hour.Time)))];
        else target.Hours ??= extra.Hours;
        target.Minutes ??= extra.Minutes;
        target.MinuteSummary ??= extra.MinuteSummary;
        target.Warnings ??= extra.Warnings;
        target.Indices ??= extra.Indices;
        if (extra.Days is not { Count: > 0 } incoming) return;
        if (target.Days is not { Count: > 0 }) { target.Days = incoming; return; }
        var known = target.Days.Select(day => day.Date).ToHashSet(StringComparer.Ordinal);
        var merged = new List<DayPoint>(target.Days);
        merged.AddRange(incoming.Where(day => known.Add(day.Date)));
        target.Days = merged;
    }

    private static async Task<WeatherPart?> TryAsync(IWeatherSource source, City city, WeatherSettings settings, IReadOnlyCollection<WeatherDomain> need, CancellationToken token, bool history = false)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(history ? HistoryTimeout : SourceTimeout);
        try { return await source.FetchAsync(city, settings, need, cts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { return null; }
    }

    private static WeatherSnapshot Merge(City city, string requested, string sourceId, IReadOnlyDictionary<WeatherDomain, IWeatherSource?> owners, Dictionary<string, WeatherPart> parts, DateTimeOffset anchor, bool recordHours = false)
    {
        string? zone = city.TimeZoneId ?? parts.Values.Select(part => part.TimeZone).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        var localStart = anchor.ToOffset(WeatherClock.Offset(zone, city, anchor));
        var today = localStart.Date;
        var dates = Enumerable.Range(-1, 15).Select(offset => today.AddDays(offset)).ToArray();
        var dayMap = dates.ToDictionary(WeatherClock.DateKey, _ => new DayPoint());
        foreach (var (date, point) in dayMap) point.Date = date;
        var hours = new SortedDictionary<string, HourPoint>(StringComparer.Ordinal);
        var current = new CurrentPart();
        AirPart? air = null;
        var minutes = new List<MinutePoint>();
        var warnings = new List<WarningItem>();
        var indices = new List<IndexItem>();
        string? minuteSummary = null, summary = null;
        var used = new Dictionary<WeatherDomain, List<string>>();
        WeatherPart? reading = null;
        void Use(WeatherDomain domain, IWeatherSource source)
        {
            if (!used.TryGetValue(domain, out var list)) used[domain] = list = [];
            string name = reading?.Credits?.GetValueOrDefault(domain) ?? source.Info.Name;
            if (!list.Contains(name)) list.Add(name);
        }

        foreach (var domain in Enum.GetValues<WeatherDomain>())
        {
            if (owners[domain] is not { } source) continue;
            bool primaryHas = parts.TryGetValue(source.Info.Id, out var part);
            reading = part;
            switch (domain)
            {
                case WeatherDomain.Current:
                    {
                        bool any = false;
                        if (primaryHas && part!.Current is { } c) { any = MergeCurrent(current, c); if (any) Use(domain, source); }
                        if (source.Info.Id == CwaSource.Id && WeatherSources.Find(OpenMeteoSource.Id) is { } fbSrc
                            && parts.TryGetValue(OpenMeteoSource.Id, out var fbPart) && fbPart.Current is { } fbCurr)
                        {
                            reading = fbPart;
                            if (MergeCurrent(current, fbCurr) && !any) Use(domain, fbSrc);
                        }
                        break;
                    }
                case WeatherDomain.Air:
                    if (primaryHas && part!.Air is { } a && a.HasData)
                    {
                        air ??= new AirPart();
                        bool any = false;
                        if (air.Aqi is null && a.Aqi is not null) { air.Aqi = a.Aqi; any = true; }
                        if (air.AqiGlobal is null && a.AqiGlobal is not null) { air.AqiGlobal = a.AqiGlobal; any = true; }
                        if (air.Pm25 is null && a.Pm25 is not null) { air.Pm25 = a.Pm25; any = true; }
                        if (air.Pm10 is null && a.Pm10 is not null) { air.Pm10 = a.Pm10; any = true; }
                        if (air.Level is null && a.Level is not null) { air.Level = a.Level; any = true; }
                        if (air.Text is null && a.Text is not null) { air.Text = a.Text; any = true; }
                        if (air.Standard is null && a.Standard is not null) { air.Standard = a.Standard; any = true; }
                        if (air.Primary is null && a.Primary is not null) { air.Primary = a.Primary; any = true; }
                        if (air.PrimaryName is null && a.PrimaryName is not null) { air.PrimaryName = a.PrimaryName; any = true; }
                        if (air.HealthEffect is null && a.HealthEffect is not null) { air.HealthEffect = a.HealthEffect; any = true; }
                        if (air.HealthGeneral is null && a.HealthGeneral is not null) { air.HealthGeneral = a.HealthGeneral; any = true; }
                        if (air.HealthSensitive is null && a.HealthSensitive is not null) { air.HealthSensitive = a.HealthSensitive; any = true; }
                        foreach (var (code, value) in a.Pollutants)
                        {
                            if (!air.Pollutants.TryAdd(code, value)) continue;
                            any = true;
                        }
                        if (air.HourAqi.Count == 0 && a.HourAqi.Count > 0)
                        {
                            air.HourAqi = a.HourAqi;
                            any = true;
                        }
                        if (any) Use(domain, source);
                    }
                    break;
                case WeatherDomain.Hourly:
                    if (primaryHas && part!.Hours is { Count: > 0 } hs) { bool any = false; foreach (var hour in hs) if (!hours.ContainsKey(hour.Time)) { hours[hour.Time] = hour; any = true; } if (any) Use(domain, source); }
                    if (primaryHas) summary ??= part!.Summary;
                    if (hours.Count == 0 && source.Info.Id == CwaSource.Id && WeatherSources.Find(OpenMeteoSource.Id) is { } fbHourSrc
                        && parts.TryGetValue(OpenMeteoSource.Id, out var fbHourPart) && fbHourPart.Hours is { Count: > 0 } fbHours)
                    {
                        reading = fbHourPart;
                        bool any = false;
                        foreach (var hour in fbHours) if (!hours.ContainsKey(hour.Time)) { hours[hour.Time] = hour; any = true; }
                        if (any) Use(domain, fbHourSrc);
                    }
                    break;
                case WeatherDomain.Minutely:
                    if (primaryHas && part!.Minutes is { Count: > 0 } mins && mins.Any(m => m.Precip is not null)) { minutes.AddRange(mins.Where(m => !minutes.Any(x => x.Time == m.Time))); Use(domain, source); }
                    if (primaryHas) minuteSummary ??= part!.MinuteSummary;
                    break;
                case WeatherDomain.Warning:
                    if (primaryHas && part!.Warnings is { } warns) { warnings.AddRange(warns); Use(domain, source); }
                    break;
                case WeatherDomain.Indices:
                    if (primaryHas && part!.Indices is { Count: > 0 } idxs) { indices.AddRange(idxs); Use(domain, source); }
                    break;
                case WeatherDomain.Daily:
                case WeatherDomain.History:
                    {
                        bool any = false;
                        string todayKey = WeatherClock.DateKey(today);
                        if (primaryHas && part!.Days is { Count: > 0 } ds)
                        {
                            foreach (var day in ds)
                            {
                                if ((string.CompareOrdinal(day.Date, todayKey) < 0) != (domain == WeatherDomain.History)) continue;
                                if (!dayMap.TryGetValue(day.Date, out var target)) continue;
                                if (MergeDay(target, day)) any = true;
                            }
                            if (any) Use(domain, source);
                        }
                        if (domain == WeatherDomain.Daily && source.Info.Id == CwaSource.Id
                            && WeatherSources.Find(OpenMeteoSource.Id) is { } fbDaySrc
                            && parts.TryGetValue(OpenMeteoSource.Id, out var fbDayPart) && fbDayPart.Days is { Count: > 0 } fbDays)
                        {
                            reading = fbDayPart;
                            bool fbAny = false;
                            foreach (var day in fbDays)
                            {
                                if (string.CompareOrdinal(day.Date, todayKey) < 0) continue;
                                if (!dayMap.TryGetValue(day.Date, out var target)) continue;
                                if (MergeDay(target, day)) fbAny = true;
                            }
                            if (fbAny && !any) Use(domain, fbDaySrc);
                        }
                        break;
                    }
            }
        }

        var cityKey = WeatherKeys.CacheKey(city, requested);
        var historyKey = WeatherHourHistory.Key(city, sourceId);
        string nowKey = HourKey(localStart);
        var currentOwner = owners.GetValueOrDefault(WeatherDomain.Current);
        bool sameOwner = currentOwner is not null && owners.GetValueOrDefault(WeatherDomain.Hourly) is { } hourlyOwner
            && currentOwner.Info.Id == hourlyOwner.Info.Id;
        if (sameOwner && currentOwner is not OpenMeteoSource && ObservedHour(current, zone, city, localStart) is { } observedPoint)
            WeatherHourHistory.Observe(historyKey, observedPoint, nowKey);
        var local = WeatherHourHistory.Read(historyKey);
        if (local.Count == 0) local = WeatherHourHistory.Read(cityKey);
        string todayStart = WeatherClock.DateKey(today);
        foreach (var (time, point) in local)
            if (!hours.TryGetValue(time, out var fresh) || !fresh.HasData()) hours[time] = point;
            else if (point.ObservedAt is not null && string.CompareOrdinal(time, todayStart) >= 0) hours[time] = WeatherHourHistory.Overlay(point, fresh);
        if ((!hours.TryGetValue(nowKey, out var thisHour) || !thisHour.HasData())
            && sameOwner && current.ObservedAt is { } observed && (anchor - observed).Duration() <= TimeSpan.FromHours(1)
            && FromCurrent(nowKey, current) is { } observedHour && observedHour.HasData())
            hours[nowKey] = observedHour;
        if (air is not null && air.HourAqi.Count > 0)
            foreach (var hour in hours.Values)
                if (air.HourAqi.TryGetValue(hour.Time, out var aqi)) hour.Aqi = aqi;
        if (recordHours && used.ContainsKey(WeatherDomain.Hourly))
            WeatherHourHistory.Record(historyKey, hours.Values, nowKey);
        var hourList = Enumerable.Range(0, 72).Select(offset =>
        {
            var instant = anchor.AddHours(offset);
            string time = HourKey(instant.ToOffset(WeatherClock.Offset(zone, city, instant)));
            return hours.GetValueOrDefault(time) ?? new HourPoint { Time = time };
        }).ToList();
        while (hourList.Count > 24 && !hourList[^1].HasData()) hourList.RemoveAt(hourList.Count - 1);
        string midnight = new DateTimeOffset(localStart.Year, localStart.Month, localStart.Day, 0, 0, 0, localStart.Offset).AddDays(-1).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
        var pastHours = hours.Values.Where(hour => string.CompareOrdinal(hour.Time, midnight) >= 0 && string.CompareOrdinal(hour.Time, hourList[0].Time) < 0 && hour.HasData())
            .OrderBy(hour => hour.Time, StringComparer.Ordinal).ToArray();
        foreach (var (date, point) in dayMap)
        {
            if (point.NightCode is not null) continue;
            bool HasNightCode(HourPoint hour) => hour.Time.StartsWith(date, StringComparison.Ordinal)
                && hour.Code.HasValue && int.TryParse(hour.Time.Length >= 13 ? hour.Time.Substring(11, 2) : "", out int hourOfDay) && hourOfDay >= 18;
            var night = hourList.FirstOrDefault(HasNightCode) ?? hours.Values.FirstOrDefault(HasNightCode);
            if (night?.Code is { } code) point.NightCode = code;
        }
        var localNow = localStart.DateTime;
        bool daylight = current.IsDay ?? WeatherPhenomenon.SolarIsDay(city.Latitude, city.Longitude, anchor);
        if (dayMap.TryGetValue(WeatherClock.DateKey(localNow), out var localDay)
            && DateTime.TryParse(localDay.Sunrise, out var sunrise) && DateTime.TryParse(localDay.Sunset, out var sunset)
            && sunrise.Date == localNow.Date && sunset.Date == localNow.Date && sunrise < sunset)
            daylight = localNow >= sunrise && localNow < sunset;
        current.IsDay = daylight;
        var snapshot = new WeatherSnapshot
        {
            Name = city.Name,
            CityKey = cityKey,
            Today = WeatherClock.DateKey(today),
            FetchedAt = anchor.ToLocalTime(),
            TimeZoneId = zone ?? "",
            UtcOffsetMinutes = (int)localStart.Offset.TotalMinutes,
            // 结构化对象直接赋值：来源层的 nullable 契约原样带进快照，不再拍平成哨兵数组。
            Current = current,
            Air = air,
            Hours = [.. hourList],
            Earlier = pastHours,
            Days = dates.Select(date => dayMap[WeatherClock.DateKey(date)]).ToArray(),
            Minutes = minutes.OrderBy(m => m.Time, StringComparer.Ordinal).ToArray(),
            MinuteSummary = minuteSummary ?? "",
            Summary = summary ?? "",
            Warnings = [.. warnings],
            Indices = [.. indices],
            Sources = used.ToDictionary(pair => pair.Key.ToString(), pair => string.Join(" + ", pair.Value))
        };
        return snapshot;
    }

    private static bool Set<T>(ref T? field, T? value) where T : struct
    {
        if (field is null && value is not null) { field = value; return true; }
        return false;
    }

    private static bool FillString(ref string? field, string? value)
    {
        if (field is not null || value is null) return false;
        field = value; return true;
    }

    private static bool MergeCurrent(CurrentPart target, CurrentPart source)
    {
        bool any = false;
        target.ObservedAt ??= source.ObservedAt;
        any |= Set(ref target.Temperature, source.Temperature);
        any |= Set(ref target.FeelsLike, source.FeelsLike);
        any |= Set(ref target.Humidity, source.Humidity);
        any |= Set(ref target.WindKmh, source.WindKmh);
        any |= Set(ref target.WindGustKmh, source.WindGustKmh);
        any |= Set(ref target.WindDirDeg, source.WindDirDeg);
        any |= Set(ref target.PressureHpa, source.PressureHpa);
        any |= Set(ref target.VisibilityKm, source.VisibilityKm);
        any |= Set(ref target.DewPointC, source.DewPointC);
        any |= Set(ref target.Uv, source.Uv);
        any |= Set(ref target.CloudPercent, source.CloudPercent);
        any |= Set(ref target.PrecipMm, source.PrecipMm);
        any |= Set(ref target.Code, source.Code);
        any |= Set(ref target.IsDay, source.IsDay);
        any |= Set<int>(ref target.WindScale, source.WindScale);
        any |= Set(ref target.PrecipRateMmH, source.PrecipRateMmH);
        any |= FillString(ref target.WindDir, source.WindDir);
        any |= FillString(ref target.PrecipType, source.PrecipType);
        any |= FillString(ref target.Condition, source.Condition);
        return any;
    }

    private static bool MergeDay(DayPoint target, DayPoint source)
    {
        bool any = false;
        any |= Set<int>(ref target.Code, source.Code) | FillString(ref target.Condition, source.Condition);
        any |= Set<double>(ref target.HighC, source.HighC) | Set<double>(ref target.FeelsHighC, source.FeelsHighC);
        any |= Set<double>(ref target.LowC, source.LowC) | Set<double>(ref target.FeelsLowC, source.FeelsLowC);
        any |= Set<int>(ref target.RainProb, source.RainProb) | Set<double>(ref target.PrecipMm, source.PrecipMm);
        any |= Set<double>(ref target.UvMax, source.UvMax);
        any |= Set<double>(ref target.WindMaxKmh, source.WindMaxKmh) | Set<double>(ref target.GustMaxKmh, source.GustMaxKmh)
            | Set<double>(ref target.WindDirDeg, source.WindDirDeg) | FillString(ref target.WindDir, source.WindDir);
        any |= Set<int>(ref target.Humidity, source.Humidity);
        any |= Set<double>(ref target.PressureHpa, source.PressureHpa);
        any |= FillString(ref target.Sunrise, source.Sunrise) | FillString(ref target.Sunset, source.Sunset);
        any |= FillString(ref target.SolarNoon, source.SolarNoon);
        any |= FillString(ref target.MoonTransit, source.MoonTransit);
        any |= FillString(ref target.Moonrise, source.Moonrise) | FillString(ref target.Moonset, source.Moonset)
            | FillString(ref target.MoonPhase, source.MoonPhase);
        any |= Set<double>(ref target.AvgTempC, source.AvgTempC);
        any |= Set<int>(ref target.Aqi, source.Aqi);
        any |= Set<double>(ref target.CloudPercent, source.CloudPercent);
        any |= Set<int>(ref target.NightCode, source.NightCode) | FillString(ref target.NightCondition, source.NightCondition);
        any |= Set<int>(ref target.NightHumidity, source.NightHumidity);
        any |= Set<double>(ref target.NightWindMaxKmh, source.NightWindMaxKmh) | Set<double>(ref target.NightGustMaxKmh, source.NightGustMaxKmh)
            | Set<double>(ref target.NightWindDirDeg, source.NightWindDirDeg) | FillString(ref target.NightWindDir, source.NightWindDir);
        any |= Set<double>(ref target.NightPrecipMm, source.NightPrecipMm) | Set<int>(ref target.NightRainProb, source.NightRainProb);
        any |= Set<double>(ref target.NightCloudPercent, source.NightCloudPercent);
        return any;
    }

    internal static HourPoint? ObservedHour(CurrentPart current, string? zone, City city, DateTimeOffset now)
    {
        if (current is not { ObservedAt: { } observed, Temperature: not null }) return null;
        var at = observed.ToOffset(WeatherClock.Offset(zone, city, observed));
        string nowKey = HourKey(now), nearest = HourKey(at.AddMinutes(30)), hour = string.CompareOrdinal(nearest, nowKey) <= 0 ? nearest : HourKey(at);
        if (string.CompareOrdinal(hour, nowKey) > 0) return null;
        var point = FromCurrent(hour, current);
        point.ObservedAt = at;
        return point;
    }

    private static HourPoint FromCurrent(string time, CurrentPart current) => new()
    {
        Time = time,
        Temperature = current.Temperature,
        FeelsLike = current.FeelsLike,
        Humidity = current.Humidity,
        Code = current.Code,
        PrecipMm = current.PrecipMm,
        WindKmh = current.WindKmh,
        WindGustKmh = current.WindGustKmh,
        WindDirDeg = current.WindDirDeg,
        PressureHpa = current.PressureHpa,
        Uv = current.Uv,
        DewPointC = current.DewPointC,
        CloudPercent = current.CloudPercent,
        VisibilityKm = current.VisibilityKm,
    };
    private static string HourKey(DateTimeOffset at)
        => new DateTimeOffset(at.Year, at.Month, at.Day, at.Hour, 0, 0, at.Offset).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
}
