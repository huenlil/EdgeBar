using System.Globalization;

namespace EdgeBar.Core;

public sealed record StorageVolume(string Letter, string Label, ulong Total, ulong Free)
{
    public ulong Used => Total - Math.Min(Free, Total);
    public double UsedFraction => Total > 0 ? Math.Clamp((double)Used / Total, 0, 1) : 0;
    public double FreeFraction => Total > 0 ? 1 - UsedFraction : 0;
}

public sealed record DiskActivity(double Busy, double ReadBytesPerSecond, double WriteBytesPerSecond);

public sealed record StorageDrive(int Number, string Model, IReadOnlyList<StorageVolume> Volumes)
{
    public DiskTemperature? Temperature { get; init; }
    public bool SolidState { get; init; }
    public DiskActivity? Activity { get; init; }
    public ulong Total => Volumes.Aggregate(0UL, (sum, volume) => sum + volume.Total);
    public ulong Used => Volumes.Aggregate(0UL, (sum, volume) => sum + volume.Used);
    public double UsedFraction => Total > 0 ? Math.Clamp((double)Used / Total, 0, 1) : 0;
    public string Letters => string.Join(" ", Volumes.Select(volume => volume.Letter));
}

public sealed record StorageDisk(string Model, int Bus, bool Removable);

public sealed record StorageRow(string Label, DiskActivity? Activity, IReadOnlyList<StorageDrive> Drives, bool Others)
{
    public ulong Total => Drives.Aggregate(0UL, (sum, drive) => sum + drive.Total);
    public ulong Used => Drives.Aggregate(0UL, (sum, drive) => sum + drive.Used);
    public double UsedFraction => Total > 0 ? Math.Clamp((double)Used / Total, 0, 1) : 0;
    public double ShownFraction(bool free) => Total > 0 ? free ? 1 - UsedFraction : UsedFraction : 0;
    public MemoryLevel Level => Total > 0 ? ReadingLevels.OfShare(UsedFraction) : MemoryLevel.Normal;
}

public static class DiskActivities
{
    public const string IdlePath = @"\PhysicalDisk(*)\% Idle Time", ReadPath = @"\PhysicalDisk(*)\Disk Read Bytes/sec", WritePath = @"\PhysicalDisk(*)\Disk Write Bytes/sec";

    public static int? Number(string instance)
    {
        int end = 0;
        while (end < instance.Length && char.IsAsciiDigit(instance[end])) end++;
        return end > 0 && (end == instance.Length || instance[end] == ' ') && int.TryParse(instance.AsSpan(0, end), NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : null;
    }

    public static Dictionary<int, DiskActivity> FromCounters(IReadOnlyList<(string Instance, double Value)> idle,
        IReadOnlyList<(string Instance, double Value)> read, IReadOnlyList<(string Instance, double Value)> write)
    {
        if (idle.Count == read.Count && idle.Count == write.Count)
        {
            var activity = new Dictionary<int, DiskActivity>(idle.Count);
            int i = 0;
            for (; i < idle.Count; i++)
            {
                var (instance, idlePercent) = idle[i];
                var (readInstance, bytesRead) = read[i];
                var (writeInstance, bytesWritten) = write[i];
                if (readInstance != instance || writeInstance != instance
                    || !double.IsFinite(idlePercent) || !double.IsFinite(bytesRead) || !double.IsFinite(bytesWritten)) break;
                if (Number(instance) is { } number)
                    activity[number] = new DiskActivity(1 - Math.Clamp(idlePercent / 100, 0, 1), Math.Max(0, bytesRead), Math.Max(0, bytesWritten));
            }
            if (i == idle.Count) return activity;
        }
        var counters = new Dictionary<int, (double Busy, double Read, double Write)>();
        foreach (var (instance, value) in idle)
            if (Number(instance) is { } number && double.IsFinite(value))
                counters[number] = (1 - Math.Clamp(value / 100, 0, 1), 0, 0);
        void Rates(IReadOnlyList<(string Instance, double Value)> values, bool reading)
        {
            foreach (var (instance, value) in values)
            {
                if (Number(instance) is not { } number || !counters.TryGetValue(number, out var counter) || !double.IsFinite(value)) continue;
                if (reading) counter.Read = Math.Max(0, value); else counter.Write = Math.Max(0, value);
                counters[number] = counter;
            }
        }
        Rates(read, true); Rates(write, false);
        return counters.ToDictionary(item => item.Key, item => new DiskActivity(item.Value.Busy, item.Value.Read, item.Value.Write));
    }

    public static IReadOnlyList<StorageDrive> With(IReadOnlyList<StorageDrive> drives, IReadOnlyDictionary<int, DiskActivity>? activity)
    {
        StorageDrive[]? updated = null;
        for (int i = 0; i < drives.Count; i++)
        {
            var drive = drives[i];
            var read = activity is not null && drive.Number >= 0 && activity.TryGetValue(drive.Number, out var found) ? found : null;
            if (read == drive.Activity) continue;
            updated ??= drives.ToArray();
            updated[i] = drive with { Activity = read };
        }
        return updated ?? drives;
    }

    public static DiskActivity? Combined(IEnumerable<StorageDrive> drives)
    {
        DiskActivity? sum = null;
        foreach (var activity in drives.Select(drive => drive.Activity).OfType<DiskActivity>())
            sum = sum is null ? activity : new DiskActivity(Math.Max(sum.Busy, activity.Busy), sum.ReadBytesPerSecond + activity.ReadBytesPerSecond, sum.WriteBytesPerSecond + activity.WriteBytesPerSecond);
        return sum;
    }
}

public static class Storage
{
    public const int BusUsb = 7, BusSd = 12, BusMmc = 13, BusVirtual = 14, BusFileBackedVirtual = 15;
    public const int BusRaid = 8;
    public const ulong SmallestVolume = 1UL << 30;
    public static string? WindowsLetter { get; } = Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\', '/') is { Length: > 0 } root ? root : null;

    public static bool Internal(StorageDisk disk) => !disk.Removable && disk.Bus is not (BusUsb or BusSd or BusMmc or BusVirtual);

    public static bool AsksTemperature(StorageDisk disk) => disk.Bus != BusRaid;

    public const int BusNvme = 17;

    public static double? HealthLogCelsius(ReadOnlySpan<byte> reply)
    {
        const int Descriptor = 48, SpecificData = 40, Log = 512;
        if (reply.Length < Descriptor || BitConverter.ToInt32(reply) != Descriptor || BitConverter.ToInt32(reply[4..]) != Descriptor) return null;
        int offset = BitConverter.ToInt32(reply[24..]), length = BitConverter.ToInt32(reply[28..]);
        if (offset < SpecificData || length < Log || 8L + offset + Log > reply.Length) return null;
        int kelvin = reply[8 + offset + 1] | reply[8 + offset + 2] << 8;
        return kelvin == 0 ? null : Temperatures.Plausible(kelvin - 273);
    }

    public static List<StorageDrive> Group(IEnumerable<(StorageVolume Volume, int? Disk)> volumes, IReadOnlyDictionary<int, StorageDisk> disks,
        IReadOnlyDictionary<int, DiskTemperature>? temperatures = null, IReadOnlySet<int>? solid = null)
    {
        var kept = volumes.Where(item => item.Volume.Total >= SmallestVolume
            && (item.Disk is not { } number || disks.TryGetValue(number, out var disk) && Internal(disk))).ToList();
        var drives = kept.Where(item => item.Disk is not null).GroupBy(item => item.Disk!.Value)
            .Select(group => new StorageDrive(group.Key, disks[group.Key].Model, group.Select(item => item.Volume).OrderBy(Letter).ToList())
            {
                Temperature = temperatures is not null && temperatures.TryGetValue(group.Key, out var heat) ? heat : null,
                SolidState = solid?.Contains(group.Key) == true
            })
            .Concat(kept.Where(item => item.Disk is null).Select(item => new StorageDrive(-1, "", [item.Volume])))
            .OrderBy(drive => Letter(drive.Volumes[0])).ToList();
        return drives;
        static string Letter(StorageVolume volume) => volume.Letter.ToUpperInvariant();
    }

    public static List<StorageRow> Rows(IReadOnlyList<StorageDrive> drives, int room)
    {
        room = Math.Max(1, room);
        var rows = new List<StorageRow>();
        bool fold = drives.Count > room;
        foreach (var drive in fold ? drives.Take(room - 1) : drives) rows.Add(new StorageRow(drive.Letters, drive.Activity, [drive], false));
        if (fold)
        {
            string others = "+" + (drives.Count - room + (room == 1 ? 0 : 1)).ToString(CultureInfo.InvariantCulture);
            var rest = drives.Skip(room - 1).ToList();
            rows.Add(new StorageRow(room == 1 ? drives[0].Letters + " " + others : others, DiskActivities.Combined(rest), rest, true));
        }
        return rows;
    }

    public static StorageDrive? System(IReadOnlyList<StorageDrive> drives, string? windowsLetter) =>
        drives.FirstOrDefault(drive => windowsLetter is not null && drive.Volumes.Any(volume => volume.Letter.Equals(windowsLetter, StringComparison.OrdinalIgnoreCase)))
        ?? drives.FirstOrDefault();

    public static (StorageDrive Drive, StorageVolume Volume)? Find(IReadOnlyList<StorageDrive> drives, string letter)
    {
        for (int i = 0; i < drives.Count; i++)
        {
            var volumes = drives[i].Volumes;
            for (int j = 0; j < volumes.Count; j++)
                if (volumes[j].Letter.Equals(letter, StringComparison.OrdinalIgnoreCase)) return (drives[i], volumes[j]);
        }
        return null;
    }

    public static (string Used, string Total, string Unit) Sizes(ulong used, ulong total)
    {
        double scale = total / 1_073_741_824d >= 999.5 ? 1_099_511_627_776d : 1_073_741_824d;
        string unit = scale > 1_073_741_824d ? "TB" : "GB";
        string Figure(ulong bytes)
        {
            double value = bytes / scale;
            return unit == "TB" || value < 9.95 ? value.ToString("0.0", CultureInfo.InvariantCulture) : ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
        }
        return (Figure(used), Figure(total), unit);
    }
}
