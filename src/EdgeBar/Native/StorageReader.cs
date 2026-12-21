using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using EdgeBar.Core;

namespace EdgeBar.Native;

internal sealed class StorageReader
{
    private const double Every = 10, TemperatureEvery = 30;
    private const int MaximumDrives = 64;
    private volatile IReadOnlyList<StorageDrive> _plain = [], _heated = [];
    private volatile SensorState _drives, _temperatures;
    private volatile int _count = -1;
    private double _readAt = double.NegativeInfinity;
    private double _temperaturesAt = double.NegativeInfinity;
    private Dictionary<int, DiskTemperature> _known = [];
    private long _heatedAt = BitConverter.DoubleToInt64Bits(double.NegativeInfinity);
    private int _running;
    private int _generation;
    private volatile Task _reading = Task.CompletedTask;

    public SensorState Drives => _drives;
    public int Count => _count;
    public SensorState Temperatures => _temperatures;
    public Task Pending => _reading;
    public IReadOnlyList<StorageDrive> Listed => _plain;

    public void Start(bool temperatures)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1) return;
        int generation = Volatile.Read(ref _generation);
        _reading = Task.Run(() =>
        {
            try { Read(temperatures, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency, generation); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { MonitorLog.Note("storage", ex); }
            finally { if (Volatile.Read(ref _generation) == generation) Volatile.Write(ref _running, 0); }
        });
    }

    public IReadOnlyList<StorageDrive> Sample(double now, bool temperatures)
    {
        bool fresh = now - BitConverter.Int64BitsToDouble(Interlocked.Read(ref _heatedAt)) <= 2 * TemperatureEvery;
        if (now - _readAt >= Every || temperatures && _drives != SensorState.Unknown && (_temperatures == SensorState.Unknown || !fresh && Volatile.Read(ref _running) == 0))
        {
            _readAt = now; Start(temperatures);
        }
        return temperatures && fresh ? _heated : _plain;
    }

    private void GiveUp(int generation)
    {
        if (Interlocked.CompareExchange(ref _generation, generation + 1, generation) == generation) Volatile.Write(ref _running, 0);
    }

    public void Rest() => _readAt = double.NegativeInfinity;

    private void Read(bool temperatures, double now, int generation)
    {
        var volumes = Volumes();
        var numbers = volumes.Select(item => item.Disk).OfType<int>().Distinct().ToList();
        var disks = new Dictionary<int, StorageDisk>();
        var solid = new HashSet<int>();
        var query = Marshal.AllocHGlobal(QuerySize);
        var output = Marshal.AllocHGlobal(OutputSize);
        try
        {
            foreach (int number in numbers)
            {
                var device = Open($@"\\.\PhysicalDrive{number}");
                if (device == InvalidHandle) continue;
                try
                {
                    if (Describe(device, query, output) is not { } disk) continue;
                    disks[number] = disk;
                    if (Core.Storage.Internal(disk) && SolidState(device, query, output)) solid.Add(number);
                }
                finally { CloseHandle(device); }
            }
            if (!temperatures) _known = [];
            else if (now - _temperaturesAt >= TemperatureEvery || _temperatures == SensorState.Unknown)
            {
                _temperaturesAt = now;
                var known = new Dictionary<int, DiskTemperature>();
                foreach (int number in solid.Where(number => Core.Storage.AsksTemperature(disks[number])))
                {
                    var disk = disks[number];
                    var guarded = new GuardedDevice(GuardedReading.DriveTemperature, disk.Model + " | " + disk.Bus, disk.Model.Length > 0 ? disk.Model : "SSD");
                    if (SensorGuard.Stopped(guarded.Reading, guarded.Device)) continue;
                    var device = Open($@"\\.\PhysicalDrive{number}");
                    if (device == InvalidHandle) continue;
                    try
                    {
                        var heat = SensorGuard.Ask(guarded, () => Temperature(device, query, output, disk), () => GiveUp(generation));
                        if (heat is not null) known[number] = heat with { Number = number };
                    }
                    finally { CloseHandle(device); }
                }
                _known = known;
                Interlocked.Exchange(ref _heatedAt, BitConverter.DoubleToInt64Bits(now));
                if (known.Count > 0) _temperatures = SensorState.Found; else if (_temperatures == SensorState.Unknown) _temperatures = SensorState.None;
            }
        }
        finally { Marshal.FreeHGlobal(query); Marshal.FreeHGlobal(output); }
        var described = volumes.Where(item => item.Disk is not { } number || disks.ContainsKey(number)).ToList();
        var plain = Core.Storage.Group(described, disks, solid: solid);
        _plain = plain;
        _heated = Core.Storage.Group(described, disks, _known, solid);
        _count = plain.Count;
        if (plain.Count > 0) _drives = SensorState.Found; else if (_drives == SensorState.Unknown) _drives = SensorState.None;
    }

    public static List<(StorageVolume Volume, int? Disk)> Volumes()
    {
        var volumes = new List<(StorageVolume, int?)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var extents = Marshal.AllocHGlobal(ExtentsSize);
        var text = new char[1024];
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                    string letter = drive.Name.TrimEnd('\\');
                    if (QueryDosDeviceW(letter, text, text.Length) > 0 && Text(text).StartsWith(@"\??\", StringComparison.Ordinal)) continue;
                    if (GetVolumeNameForVolumeMountPointW(letter + @"\", text, text.Length) && !seen.Add(Text(text))) continue;
                    if (Disk(letter, extents) is not { Readable: true } placed) continue;
                    string label = "";
                    try { label = drive.VolumeLabel; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                    var volume = new StorageVolume(letter, label, (ulong)Math.Max(0, drive.TotalSize), (ulong)Math.Max(0, drive.TotalFreeSpace));
                    volumes.Add((volume, placed.Disk));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MonitorLog.Note("storage", ex); }
            }
        }
        finally { Marshal.FreeHGlobal(extents); }
        return volumes;
    }

    private static (bool Readable, int? Disk) Disk(string letter, IntPtr extents)
    {
        var volume = Open($@"\\.\{letter}");
        if (volume == InvalidHandle) return (false, null);
        try
        {
            if (!DeviceIoControl(volume, VolumeDiskExtents, IntPtr.Zero, 0, extents, ExtentsSize, out int length, IntPtr.Zero) || length < 32) return (false, null);
            int count = Marshal.ReadInt32(extents);
            if (count < 1 || 8 + count * 24 > length) return (false, null);
            int first = Marshal.ReadInt32(extents, 8);
            for (int i = 1; i < count; i++) if (Marshal.ReadInt32(extents, 8 + i * 24) != first) return (true, null);
            return first is >= 0 and < MaximumDrives ? (true, first) : (false, null);
        }
        finally { CloseHandle(volume); }
    }
    private static string Text(char[] text)
    {
        int end = Array.IndexOf(text, '\0');
        return new string(text, 0, end >= 0 ? end : text.Length);
    }

    private static StorageDisk? Describe(IntPtr device, IntPtr query, IntPtr output)
    {
        if (!Property(device, query, output, DeviceProperty, out int length) || length < 32) return null;
        int productAt = Marshal.ReadInt32(output, 16);
        string model = productAt > 0 && productAt < length ? Marshal.PtrToStringAnsi(output + productAt)?.Trim() ?? "" : "";
        return new StorageDisk(model, Marshal.ReadInt32(output, 28), Marshal.ReadByte(output, 10) != 0);
    }

    private static bool SolidState(IntPtr device, IntPtr query, IntPtr output) =>
        Property(device, query, output, SeekPenaltyProperty, out int length) && length >= 9 && Marshal.ReadByte(output, 8) == 0;

    private static DiskTemperature? Temperature(IntPtr device, IntPtr query, IntPtr output, StorageDisk disk)
    {
        string name = disk.Model.Length > 0 ? disk.Model : "SSD";
        if (Property(device, query, output, TemperatureProperty, out int length) && length >= 40 && Marshal.ReadInt16(output, 12) >= 1
            && Core.Temperatures.Disk(name, Marshal.ReadInt16(output, 26), Marshal.ReadInt16(output, 10), Marshal.ReadInt16(output, 8)) is { } heat)
            return heat;
        return disk.Bus == Core.Storage.BusNvme && HealthLog(device, output) is { } celsius ? Core.Temperatures.Disk(name, celsius, double.NaN, double.NaN) : null;
    }

    private static double? HealthLog(IntPtr device, IntPtr output)
    {
        for (int i = 0; i < OutputSize; i += 4) Marshal.WriteInt32(output, i, 0);
        Marshal.WriteInt32(output, 0, ProtocolProperty);
        Marshal.WriteInt32(output, 8, 3); Marshal.WriteInt32(output, 12, 2); Marshal.WriteInt32(output, 16, 2);
        Marshal.WriteInt32(output, 24, 40); Marshal.WriteInt32(output, 28, 512);
        if (!DeviceIoControl(device, QueryProperty, output, OutputSize, output, OutputSize, out _, IntPtr.Zero)) return null;
        var reply = new byte[OutputSize];
        Marshal.Copy(output, reply, 0, OutputSize);
        return Core.Storage.HealthLogCelsius(reply);
    }

    internal static double? HealthLog(int number)
    {
        var device = Open($@"\\.\PhysicalDrive{number}");
        if (device == InvalidHandle) return null;
        var output = Marshal.AllocHGlobal(OutputSize);
        try { return HealthLog(device, output); }
        finally { Marshal.FreeHGlobal(output); CloseHandle(device); }
    }

    private static bool Property(IntPtr device, IntPtr query, IntPtr output, int property, out int length)
    {
        Marshal.WriteInt32(query, 0, property); Marshal.WriteInt32(query, 4, 0); Marshal.WriteInt32(query, 8, 0);
        return DeviceIoControl(device, QueryProperty, query, QuerySize, output, OutputSize, out length, IntPtr.Zero);
    }

    private static IntPtr Open(string path) => CreateFileW(path, 0, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);

    private const int QuerySize = 12, OutputSize = 1024, ExtentsSize = 8 + 24 * 32;
    private const int DeviceProperty = 0, SeekPenaltyProperty = 7, ProtocolProperty = 50, TemperatureProperty = 52;
    private const uint QueryProperty = 0x2D1400, VolumeDiskExtents = 0x560000, ShareReadWrite = 3, OpenExisting = 3;
    private static readonly IntPtr InvalidHandle = new(-1);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(IntPtr device, uint code, IntPtr input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern int QueryDosDeviceW(string device, char[] target, int size);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool GetVolumeNameForVolumeMountPointW(string mountPoint, char[] name, int size);
}
