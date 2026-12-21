namespace EdgeBar.Core;

public readonly record struct SensorStates(SensorState Cpu, SensorState Gpu, SensorState Storage, SensorState DiskTemperatures)
{
    public SensorState Power { get; init; }
    public SensorState Charge { get; init; }
    public SensorState Frames { get; init; }
    public SensorState DiskActivity { get; init; }
    public static SensorStates Unknown => default;
}

public static class CompactFigures
{
    public const string Usage = "Usage", Temperature = "Temperature", Vram = "VRAM", Speed = "Speed", Space = "Space", Activity = "Activity";
    public static bool Has(CompactMonitorItems item) => item is CompactMonitorItems.Cpu or CompactMonitorItems.Gpu or CompactMonitorItems.Storage;

    public static IReadOnlyList<string> Of(CompactReading reading) => reading.Figures is { Count: > 0 } figures ? figures : Default(reading.Item);
    public static IReadOnlyList<string> Default(CompactMonitorItems item) => item == CompactMonitorItems.Storage ? [Speed] : [Usage];
    public static bool Shows(CompactReading reading, string figure) => Of(reading).Contains(figure);

    public static IReadOnlyList<string> Offered(CompactMonitorItems item) => item switch
    {
        CompactMonitorItems.Gpu => [Usage, Vram, Temperature],
        CompactMonitorItems.Storage => [Speed, Space, Activity, Temperature],
        _ => [Usage, Temperature]
    };

    public static int Values(IReadOnlyList<string> figures) => figures.Count + (figures.Contains(Speed) ? 1 : 0);

    public static List<string>? Normalize(CompactMonitorItems item, IEnumerable<string?>? figures)
    {
        if (!Has(item) || figures is null) return null;
        var kept = Offered(item).Where(figure => figures.Any(chosen => string.Equals(chosen?.Trim(), figure, StringComparison.OrdinalIgnoreCase))).ToList();
        return kept.Count > 0 ? kept : null;
    }

    public static (double Share, MemoryLevel Level)? Memory(CompactMonitorItems item, MonitorSnapshot? snapshot) =>
        item == CompactMonitorItems.Gpu && snapshot?.Gpu.OrDefault is { NoReadings: false } gpu && gpu.DedicatedFraction is { } share ? (share, ReadingLevels.OfShare(share)) : null;

    public static bool MemoryMissing(MonitorSnapshot? snapshot) => snapshot?.Gpu.OrDefault is { DedicatedTotal: null or 0 };

    public static (double Celsius, MemoryLevel Level)? Heat(CompactMonitorItems item, MonitorSnapshot? snapshot) => item switch
    {
        CompactMonitorItems.Cpu when snapshot?.Cpu.OrDefault?.Temperature is { } cpu => (cpu, Temperatures.OfCpu(cpu)),
        CompactMonitorItems.Gpu when snapshot?.Gpu.OrDefault?.Temperature is { } gpu => (gpu, Temperatures.OfGpu(gpu)),
        _ => null
    };
}

public static class CompactTraffic
{
    public static double? Of(CompactMonitorItems item, MonitorSnapshot? snapshot) => item switch
    {
        CompactMonitorItems.DownloadTotal => snapshot?.Network.OrDefault?.DownTotalBytes,
        CompactMonitorItems.UploadTotal => snapshot?.Network.OrDefault?.UpTotalBytes,
        _ => null
    };
}

public static class CompactFrames
{
    public const string Icon = "Icon";
    public static IReadOnlyList<string> Of(CompactReading reading) => reading.Figures ?? [Icon];
    public static bool Shows(CompactReading reading, string part) => Of(reading).Contains(part);

    public static List<string>? Normalize(IEnumerable<string?>? parts) =>
        parts is null ? null : [.. new[] { Icon }.Where(part => parts.Any(chosen => string.Equals(chosen?.Trim(), part, StringComparison.OrdinalIgnoreCase)))];
}

public static class CompactSources
{
    public static IReadOnlyList<string> Default => [Storage.WindowsLetter?.ToUpperInvariant() ?? "C:"];
    public static IReadOnlyList<string> Of(CompactReading reading) => reading.Sources is { Count: > 0 } sources ? sources : Default;

    public static List<string>? Normalize(CompactMonitorItems item, IEnumerable<string?>? sources)
    {
        if (item != CompactMonitorItems.Storage || sources is null) return null;
        var kept = sources.Select(source => source?.Trim().ToUpperInvariant())
            .Where(text => text is { Length: 2 } && text[0] is >= 'A' and <= 'Z' && text[1] == ':').OfType<string>().Distinct().OrderBy(Rank).ToList();
        return kept.Count > 0 ? kept : null;
    }
    public static int Rank(string letter) => letter[0];
    public static string Tag(string letter) => letter[..1];

    public static (double Share, MemoryLevel Level)? Share(string letter, MonitorSnapshot? snapshot, bool free = false) =>
        snapshot is not null && Storage.Find(snapshot.Storage, letter) is { } found
            ? (free ? found.Volume.FreeFraction : found.Volume.UsedFraction, ReadingLevels.OfShare(found.Volume.UsedFraction)) : null;

    public static (double Share, MemoryLevel Level)? Gauge(string letter, MonitorSnapshot? snapshot, DriveGauge gauge, bool free = false) =>
        gauge == DriveGauge.Activity
            ? Activity(letter, snapshot) is { } activity ? (activity.Busy, ReadingLevels.OfShare(activity.Busy)) : null
            : Share(letter, snapshot, free);

    public static bool Missing(string letter, MonitorSnapshot? snapshot, SensorStates states)
    {
        if (states.Storage == SensorState.None) return true;
        return states.Storage == SensorState.Found && snapshot is { Storage.Count: > 0 } && Storage.Find(snapshot.Storage, letter) is null;
    }
    public static bool GaugeMissing(string letter, MonitorSnapshot? snapshot, SensorStates states, DriveGauge gauge)
    {
        if (Missing(letter, snapshot, states)) return true;
        if (gauge == DriveGauge.Space) return false;
        return states.DiskActivity == SensorState.None || snapshot is { Storage.Count: > 0 } && Storage.Find(snapshot.Storage, letter) is { Drive.Number: < 0 };
    }

    public static int? DriveOf(string letter, MonitorSnapshot? snapshot) =>
        snapshot is not null && Storage.Find(snapshot.Storage, letter) is { } found && found.Drive.Number >= 0 ? found.Drive.Number : null;

    public static DiskActivity? Activity(string letter, MonitorSnapshot? snapshot) =>
        snapshot is not null ? Storage.Find(snapshot.Storage, letter)?.Drive.Activity : null;

    public static bool ActivityMissing(string letter, IReadOnlyList<string> letters, MonitorSnapshot? snapshot, SensorStates states)
    {
        if (Missing(letter, snapshot, states) || states.DiskActivity == SensorState.None) return true;
        if (snapshot is not { Storage.Count: > 0 } || Storage.Find(snapshot.Storage, letter) is not { } found) return false;
        if (found.Drive.Number < 0) return true;
        foreach (var earlier in letters)
        {
            if (string.Equals(earlier, letter, StringComparison.OrdinalIgnoreCase)) break;
            if (Storage.Find(snapshot.Storage, earlier)?.Drive.Number == found.Drive.Number) return true;
        }
        return false;
    }

    public static (double Celsius, MemoryLevel Level)? Heat(string letter, MonitorSnapshot? snapshot) =>
        snapshot is not null && Storage.Find(snapshot.Storage, letter)?.Drive.Temperature is { } disk ? (disk.Celsius, Temperatures.OfDisk(disk)) : null;

    public static bool HeatMissing(string letter, IReadOnlyList<string> letters, MonitorSnapshot? snapshot, SensorStates states)
    {
        if (Missing(letter, snapshot, states) || states.DiskTemperatures == SensorState.None) return true;
        if (snapshot is not { Storage.Count: > 0 } || Storage.Find(snapshot.Storage, letter) is not { } found) return false;
        if (found.Drive.Number < 0 || !found.Drive.SolidState) return true;
        foreach (var earlier in letters)
        {
            if (string.Equals(earlier, letter, StringComparison.OrdinalIgnoreCase)) break;
            if (Storage.Find(snapshot.Storage, earlier)?.Drive.Number == found.Drive.Number) return true;
        }
        return false;
    }
}
