using System.Text.Json;

namespace EdgeBar.Core;

public readonly record struct DeviceBatteryEstimate(TimeSpan? TimeLeft, TimeSpan? TimeToFull);

public sealed class DeviceBatteryPace
{
    public const int MaxSamples = 48;
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);
    public static readonly TimeSpan MinDischargeSpan = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan MinChargeSpan = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan Longest = TimeSpan.FromDays(60);
    public static readonly TimeSpan TickEvery = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MaxAway = TimeSpan.FromMinutes(2);
    public const double RateWeight = 0.25;
    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(1);
    public const int ReverseSlackPercent = 1;
    private const double SlowestCharge = 0.5, SlowestDischarge = 0.05;

    private sealed class SampleRow
    {
        public DateTimeOffset At { get; set; }
        public int Percent { get; set; }
        public bool Charging { get; set; }
    }
    private sealed class DeviceRow
    {
        public string Key { get; set; } = "";
        public double? DischargeRate { get; set; }
        public double? ChargeRate { get; set; }
        public List<SampleRow> Samples { get; set; } = [];
    }

    private readonly record struct Sample(DateTimeOffset At, int Percent, bool Charging);
    private readonly record struct Rates(double? Discharge, double? Charge)
    {
        public double? In(bool charging) => charging ? Charge : Discharge;
        public bool Any => Discharge is not null || Charge is not null;
    }
    private readonly record struct Edge(DateTimeOffset? At, int Percent, bool Charging);

    private readonly Dictionary<string, List<Sample>> _series = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Rates> _rates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _lastSeen = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Edge> _edges = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public bool Dirty { get; private set; }

    public void Clear()
    {
        lock (_gate)
        {
            _series.Clear();
            _rates.Clear();
            _lastSeen.Clear();
            _edges.Clear();
            Dirty = false;
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            _lastSeen.Clear();
            _edges.Clear();
        }
    }

    public void Load(string? json, DateTimeOffset now)
    {
        lock (_gate)
        {
            _series.Clear();
            _rates.Clear();
            _lastSeen.Clear();
            _edges.Clear();
            foreach (var (key, (list, rates)) in Parse(json, now))
            {
                if (list.Count > 0) _series[key] = list;
                if (rates.Any) _rates[key] = rates;
            }
            Dirty = false;
        }
    }

    public void Observe(IReadOnlyList<DeviceBattery> devices, DateTimeOffset now)
    {
        lock (_gate)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var device in devices)
            {
                if (!Eligible(device)) continue;
                string key = device.Key;
                seen.Add(key);
                int percent = Devices.Clamp(device.Lowest!.Value);
                bool charging = device.Charging;
                if (!_series.TryGetValue(key, out var list)) _series[key] = list = [];
                if (Trim(list, now)) Dirty = true;

                bool inView = _lastSeen.TryGetValue(key, out var lastSeen) && now >= lastSeen && now - lastSeen <= MaxAway;
                _lastSeen[key] = now;
                if (!inView || !_edges.TryGetValue(key, out var edge) || edge.Charging != charging)
                    _edges[key] = new Edge(null, percent, charging);
                else
                {
                    int ahead = charging ? percent - edge.Percent : edge.Percent - percent;
                    if (ahead > 0)
                    {
                        if (edge.At is { } from) Learn(key, now - from, ahead, charging);
                        _edges[key] = new Edge(now, percent, charging);
                    }
                    else if (-ahead > ReverseSlackPercent) _edges[key] = new Edge(null, percent, charging);
                }

                if (list.Count > 0)
                {
                    var last = list[^1];
                    if (last.Percent == percent && last.Charging == charging) continue;
                }
                list.Add(new Sample(now, percent, charging));
                if (list.Count > MaxSamples) list.RemoveRange(0, list.Count - MaxSamples);
                Dirty = true;
            }
            foreach (var key in _lastSeen.Keys.Where(key => !seen.Contains(key)).ToList())
            {
                _lastSeen.Remove(key);
                _edges.Remove(key);
            }
            foreach (var key in _series.Keys.Where(key => !seen.Contains(key)).ToList())
            {
                if (Trim(_series[key], now)) Dirty = true;
                if (_series[key].Count == 0) { _series.Remove(key); Dirty = true; }
            }
        }
    }

    private void Learn(string key, TimeSpan span, int moved, bool charging)
    {
        if (moved <= 0 || span < MinInterval) return;
        double perPercent = span.TotalHours / moved;
        var rates = _rates.TryGetValue(key, out var kept) ? kept : default;
        double learned = rates.In(charging) is { } old ? 1 / old + RateWeight * (perPercent - 1 / old) : perPercent;
        double next = 1 / learned;
        _rates[key] = charging ? rates with { Charge = next } : rates with { Discharge = next };
        Dirty = true;
    }

    public DeviceBatteryEstimate Of(DeviceBattery device, DateTimeOffset now) => Estimate(device, now).Estimate;

    private (DeviceBatteryEstimate Estimate, bool Collecting) Estimate(DeviceBattery device, DateTimeOffset now)
    {
        if (!Eligible(device)) return (default, false);
        bool charging = device.Charging;
        int percent = Devices.Clamp(device.Lowest!.Value);
        if (charging ? percent >= 100 : percent <= 0) return (default, false);
        lock (_gate)
        {
            bool learned = _rates.TryGetValue(device.Key, out var rates) && rates.Any;
            if (rates.In(charging) is { } rate) return (FromRate(rate, charging, percent), false);
            if (!_series.TryGetValue(device.Key, out var list)) return (default, !learned);
            Trim(list, now);
            if (list.Count == 0) return (default, !learned);
            var mode = new List<Sample>();
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].Charging != charging) break;
                mode.Add(list[i]);
            }
            mode.Reverse();
            var points = Session(mode, charging);
            var kind = TrySlope(points, charging, percent, out var estimate);
            if (kind == SlopeKind.Ready) return (estimate, false);
            if (kind == SlopeKind.Unusable) return (default, false);
            if (Holdover(mode, points.Count, charging, percent) is { } held) return (held, false);
            return (default, !learned && !HasUsableHistory(list));
        }
    }

    private static DeviceBatteryEstimate FromRate(double rate, bool charging, int percent)
    {
        if (charging) return rate < SlowestCharge ? default : new(null, Bounded(TimeSpan.FromHours((100 - percent) / rate)));
        return rate < SlowestDischarge ? default : new(Bounded(TimeSpan.FromHours(percent / rate)), null);
    }

    public string? Status(DeviceBattery device, DateTimeOffset now)
    {
        var (estimate, collecting) = Estimate(device, now);
        if (estimate.TimeToFull is { } full)
            return Loc.S("devicebatterypace.to_full", PowerFormat.UseHours(full));
        if (estimate.TimeLeft is { } left)
            return Loc.S("devicebatterypace.left", PowerFormat.UseHours(left));
        return collecting ? Loc.S("devicebatterypace.collecting_battery_data") : null;
    }

    public string Serialize()
    {
        lock (_gate)
        {
            Dirty = false;
            var rows = _series.Keys.Union(_rates.Keys).Distinct(StringComparer.Ordinal).OrderBy(key => key, StringComparer.Ordinal)
                .Select(key =>
                {
                    var rates = _rates.TryGetValue(key, out var kept) ? kept : default;
                    var samples = _series.TryGetValue(key, out var list) ? list : [];
                    return new DeviceRow
                    {
                        Key = key,
                        DischargeRate = rates.Discharge,
                        ChargeRate = rates.Charge,
                        Samples = [.. samples.Select(sample => new SampleRow { At = sample.At, Percent = sample.Percent, Charging = sample.Charging })]
                    };
                }).ToList();
            return JsonSerializer.Serialize(rows, Options);
        }
    }

    public static DeviceBatteryPace FromFile(string? json, DateTimeOffset now)
    {
        var pace = new DeviceBatteryPace();
        pace.Load(json, now);
        return pace;
    }

    private static Dictionary<string, (List<Sample> Samples, Rates Rates)> Parse(string? json, DateTimeOffset now)
    {
        var series = new Dictionary<string, (List<Sample>, Rates)>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json)) return series;
        try
        {
            var rows = JsonSerializer.Deserialize<List<DeviceRow>>(json, Options) ?? [];
            foreach (var row in rows.Where(row => row is { Key.Length: > 0 }).Take(256))
            {
                var list = new List<Sample>();
                foreach (var sample in (row.Samples ?? []).Where(sample => sample is { Percent: >= 0 and <= 100 }).Take(MaxSamples))
                    list.Add(new Sample(sample.At, sample.Percent, sample.Charging));
                list.Sort((a, b) => a.At.CompareTo(b.At));
                Trim(list, now);
                if (list.Count > MaxSamples) list.RemoveRange(0, list.Count - MaxSamples);
                var rates = new Rates(Valid(row.DischargeRate), Valid(row.ChargeRate));
                if (list.Count > 0 || rates.Any) series[row.Key] = (list, rates);
            }
        }
        catch (JsonException) { }
        return series;
    }

    private static double? Valid(double? rate) => rate is { } value && double.IsFinite(value) && value > 0 ? value : null;

    private enum SlopeKind { Incomplete, Ready, Unusable }

    private static SlopeKind TrySlope(List<Sample> points, bool charging, int percent, out DeviceBatteryEstimate estimate)
    {
        estimate = default;
        if (points.Count < 2) return SlopeKind.Incomplete;
        var last = points[^1];
        int first = -1;
        for (int i = 0; i < points.Count; i++)
        {
            if (points[i].Percent != last.Percent) { first = i; break; }
        }
        if (first < 0) return SlopeKind.Incomplete;
        var span = last.At - points[first].At;
        if (span < (charging ? MinChargeSpan : MinDischargeSpan)) return SlopeKind.Incomplete;
        int moved = charging ? last.Percent - points[first].Percent : points[first].Percent - last.Percent;
        if (moved <= 0) return SlopeKind.Incomplete;
        double rate = moved / span.TotalHours;
        var result = FromRate(rate, charging, percent);
        if (result.TimeLeft is null && result.TimeToFull is null) return SlopeKind.Unusable;
        estimate = result;
        return SlopeKind.Ready;
    }

    private static DeviceBatteryEstimate? Holdover(List<Sample> mode, int currentCount, bool charging, int percent)
    {
        int keep = mode.Count - currentCount;
        while (keep > 0)
        {
            var rest = mode.GetRange(0, keep);
            var session = Session(rest, charging);
            if (session.Count == 0) break;
            if (TrySlope(session, charging, percent, out var estimate) == SlopeKind.Ready) return estimate;
            if (session.Count >= keep) break;
            keep -= session.Count;
        }
        return null;
    }

    private static bool HasUsableHistory(List<Sample> list)
    {
        foreach (var charging in new[] { false, true })
        {
            var mode = new List<Sample>();
            foreach (var sample in list)
            {
                if (sample.Charging == charging) mode.Add(sample);
            }
            int keep = mode.Count;
            while (keep > 0)
            {
                var rest = mode.GetRange(0, keep);
                var session = Session(rest, charging);
                if (session.Count == 0) break;
                if (TrySlope(session, charging, session[^1].Percent, out _) == SlopeKind.Ready) return true;
                if (session.Count >= keep) break;
                keep -= session.Count;
            }
        }
        return false;
    }

    private static List<Sample> Session(List<Sample> mode, bool charging)
    {
        int start = mode.Count - 1;
        for (int i = mode.Count - 2; i >= 0; i--)
        {
            int delta = mode[i + 1].Percent - mode[i].Percent;
            if (charging ? delta < -ReverseSlackPercent : delta > ReverseSlackPercent) break;
            start = i;
        }
        return start < 0 ? [] : mode.GetRange(start, mode.Count - start);
    }

    private static bool Eligible(DeviceBattery device)
        => device.Lowest is not null && !device.Earlier && !device.Asleep && device.Accuracy != BatteryAccuracy.Steps;

    private static bool Trim(List<Sample> list, DateTimeOffset now)
    {
        var keep = now - KeepFor;
        int drop = 0;
        while (drop < list.Count && list[drop].At < keep) drop++;
        if (drop == 0) return false;
        list.RemoveRange(0, drop);
        return true;
    }

    private static TimeSpan? Bounded(TimeSpan time) => time > TimeSpan.Zero && time <= Longest ? time : null;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
}
