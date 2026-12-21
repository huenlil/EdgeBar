namespace EdgeBar.Core;

public sealed class StripPresence
{
    private readonly Dictionary<CompactMonitorItems, Eased> _items = [];
    private CompactMonitorItems _chosen = CompactMonitorItems.None, _arriving = CompactMonitorItems.None;

    public void Arrive(CompactMonitorItems items) => _arriving |= items;

    public bool Set(CompactMonitorItems chosen, CompactMonitorItems fitting, bool motion = true)
    {
        var arriving = _arriving & chosen;
        bool settled = motion && (chosen & ~arriving) == (_chosen & ~arriving) && _items.Count > 0, moving = false;
        _arriving = CompactMonitorItems.None;
        _chosen = chosen;
        foreach (var item in CompactMonitor.Order)
        {
            if ((chosen & item) == 0) { _items.Remove(item); continue; }
            bool fits = (fitting & item) != 0, arrives = (arriving & item) != 0 && !_items.ContainsKey(item);
            var eased = _items.TryGetValue(item, out var known) ? known : new Eased(fits && !(arrives && motion) ? 1 : 0, Eased.Seconds * .8);
            moving |= eased.Set(fits ? 1 : 0, settled || arrives && motion);
            _items[item] = eased;
        }
        return moving;
    }

    public double At(CompactMonitorItems item, double now) => _items.TryGetValue(item, out var eased) ? Math.Clamp(eased.At(now), 0, 1) : 0;
    public bool Moving(double now)
    {
        foreach (var eased in _items.Values) if (eased.Moving(now)) return true;
        return false;
    }
}

public sealed class StripAdmission
{
    public const CompactMonitorItems Later = CompactMonitorItems.Storage | CompactMonitorItems.Power | CompactMonitorItems.Charge | CompactMonitorItems.Frames;
    public const string Heat = "°", Rates = "↕", Busy = "%";
    public const string VideoMemory = "vram";
    private readonly HashSet<(CompactMonitorItems Item, string Part)> _seen = [], _showing = [];
    private readonly Dictionary<string, int> _drives = new(StringComparer.OrdinalIgnoreCase);
    private bool _powerSeen, _chargeSeen, _framesSeen;
    public CompactMonitorItems Hidden { get; private set; } = Later;
    public string Layout { get; private set; } = "";

    private static IEnumerable<(CompactMonitorItems Item, string Part, bool Missing)> Wanted(IEnumerable<CompactReading> readings, MonitorSnapshot? latest, SensorStates states)
    {
        foreach (var reading in readings)
        {
            if (!CompactFigures.Has(reading.Item)) continue;
            bool heat = CompactFigures.Shows(reading, CompactFigures.Temperature);
            if (reading.Item == CompactMonitorItems.Storage)
            {
                bool rates = CompactFigures.Shows(reading, CompactFigures.Speed) || CompactFigures.Shows(reading, CompactFigures.Activity);
                var gauge = reading.Gauge ?? DriveGauge.Space;
                var letters = CompactSources.Of(reading);
                foreach (var letter in letters)
                {
                    yield return (reading.Item, Box(letter, gauge), CompactSources.GaugeMissing(letter, latest, states, gauge));
                    if (rates) yield return (reading.Item, letter + Rates, CompactSources.ActivityMissing(letter, letters, latest, states));
                    if (heat) yield return (reading.Item, letter + Heat, CompactSources.HeatMissing(letter, letters, latest, states));
                }
            }
            else
            {
                if (heat && reading.ShowValue)
                    yield return (reading.Item, Heat, (reading.Item == CompactMonitorItems.Cpu ? states.Cpu : states.Gpu) == SensorState.None);
                if (reading.ShowValue && reading.Item == CompactMonitorItems.Gpu && CompactFigures.Shows(reading, CompactFigures.Vram))
                    yield return (reading.Item, VideoMemory, CompactFigures.MemoryMissing(latest));
            }
        }
    }
    public static string Box(string letter, DriveGauge gauge) => gauge == DriveGauge.Activity ? letter + Busy : letter;
    private static bool Seen(CompactMonitorItems item, string part, MonitorSnapshot? latest, SensorStates states) => item == CompactMonitorItems.Storage
        ? part.EndsWith(Heat, StringComparison.Ordinal) ? CompactSources.Heat(part[..^Heat.Length], latest) is not null
            : part.EndsWith(Rates, StringComparison.Ordinal) ? CompactSources.Activity(part[..^Rates.Length], latest) is not null
            : part.EndsWith(Busy, StringComparison.Ordinal) ? CompactSources.Activity(part[..^Busy.Length], latest) is not null
            : CompactSources.Share(part, latest) is not null
        : part == VideoMemory ? CompactFigures.Memory(item, latest) is not null : CompactFigures.Heat(item, latest) is not null;

    public bool Shows(CompactMonitorItems item, string part) => _showing.Contains((item, part));
    public IReadOnlyList<string> Letters(CompactReading drives)
    {
        return [.. LetterGroups(drives).SelectMany(group => group)];
    }

    public IEnumerable<string[]> LetterGroups(CompactReading drives)
    {
        var gauge = drives.Gauge ?? DriveGauge.Space;
        var shown = CompactSources.Of(drives).Where(letter => Shows(CompactMonitorItems.Storage, Box(letter, gauge)));
        return shown.GroupBy(letter => DriveOf(letter) is { } drive ? "#" + drive : letter).Select(group => group.ToArray());
    }
    public int? DriveOf(string letter) => _drives.TryGetValue(letter, out int drive) ? drive : null;

    public bool Awaits(IReadOnlyList<CompactReading> readings, MonitorSnapshot? latest, SensorStates states)
    {
        var pending = CompactMonitor.Shown(readings) & Hidden;
        if ((pending & CompactMonitorItems.Power) != 0 && states.Power != SensorState.None) return true;
        if ((pending & CompactMonitorItems.Charge) != 0 && states.Charge != SensorState.None) return true;
        if ((pending & CompactMonitorItems.Frames) != 0 && states.Frames != SensorState.None) return true;
        if ((pending & CompactMonitorItems.Storage) == 0) return false;
        return Wanted(readings.Where(reading => reading.Item == CompactMonitorItems.Storage), latest, states).Any(part => !part.Missing);
    }

    public (CompactMonitorItems Hidden, CompactMonitorItems Arriving) Update(MonitorSnapshot? latest, IReadOnlyList<CompactReading> readings, SensorStates states)
    {
        _showing.Clear();
        var hidden = Later;
        var layout = new System.Text.StringBuilder();
        foreach (var (item, part, missing) in Wanted(readings, latest, states))
        {
            if (Seen(item, part, latest, states)) _seen.Add((item, part));
            if (missing || !_seen.Contains((item, part))) continue;
            _showing.Add((item, part));
            hidden &= ~item;
            layout.Append((int)item).Append(part).Append(' ');
        }
        if (latest?.Power.HasValue == true || states.Power == SensorState.Found) _powerSeen = true; else if (states.Power == SensorState.None) _powerSeen = false;
        if (latest?.Battery.HasValue == true || states.Charge == SensorState.Found) _chargeSeen = true; else if (states.Charge == SensorState.None) _chargeSeen = false;
        if (latest?.Frames.HasValue == true) _framesSeen = true; else if (states.Frames == SensorState.None) _framesSeen = false;
        var chosen = CompactMonitor.Shown(readings);
        if (_powerSeen && (chosen & CompactMonitorItems.Power) != 0) { hidden &= ~CompactMonitorItems.Power; layout.Append((int)CompactMonitorItems.Power).Append(' '); }
        if (_chargeSeen && (chosen & CompactMonitorItems.Charge) != 0) { hidden &= ~CompactMonitorItems.Charge; layout.Append((int)CompactMonitorItems.Charge).Append(' '); }
        if (_framesSeen && (chosen & CompactMonitorItems.Frames) != 0) { hidden &= ~CompactMonitorItems.Frames; layout.Append((int)CompactMonitorItems.Frames).Append(' '); }
        foreach (var letter in readings.Where(reading => reading.Item == CompactMonitorItems.Storage).SelectMany(CompactSources.Of))
        {
            if (CompactSources.DriveOf(letter, latest) is { } drive) _drives[letter] = drive;
            else if (latest is { Storage.Count: > 0 } || states.Storage == SensorState.None) _drives.Remove(letter);
        }
        foreach (var (letter, drive) in _drives.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)) layout.Append(letter).Append('#').Append(drive).Append(' ');
        var arriving = Hidden & ~hidden;
        Hidden = hidden;
        Layout = layout.ToString();
        return (hidden, arriving);
    }
}
