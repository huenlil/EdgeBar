using System.Diagnostics;
using System.IO;
using System.Text;
using EdgeBar.Core;
using Microsoft.Win32;

namespace EdgeBar.Native;

internal static class SensorGuard
{
    private const int WatchMilliseconds = 2000;
    private sealed class Asking(GuardedDevice device, bool marked, Action? stuck)
    {
        public GuardedDevice Device => device;
        public bool Marked => marked;
        public Action? OnStuck => stuck;
        public int Ticks;
        public volatile bool Stuck;
        public volatile bool Counting;
    }
    private static readonly object Gate = new();
    private static readonly List<Asking> Askings = [];
    private static readonly Dictionary<(GuardedReading, string), int> Counts = [];
    private static readonly Timer Watch = new(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
    private static List<SensorStop> _stops = [];
    private static string? _folder;
    private static bool _watching;

    public static event Action? Changed;

    public static IReadOnlyList<SensorStop> Stops { get { lock (Gate) return [.. _stops]; } }

    public static void Start(string folder)
    {
        (int Version, string Text)? pending = null;
        lock (Gate)
        {
            _folder = folder;
            var stops = SensorStops.Current(SensorStops.Parse(ReadText(SensorStops.StopsFile) ?? "[]"));
            var left = SensorStops.ParsePending(ReadText(SensorStops.PendingFile) ?? "[]", DateTimeOffset.Now);
            foreach (var stop in left) stops = SensorStops.With(stops, new GuardedDevice(stop.Reading, stop.Device, stop.Name), stop.Method, stop.At);
            _stops = SensorStops.Current(stops);
            if (left.Count > 0) { SaveStops(); pending = PendingText(); }
        }
        if (pending is { } write) WritePending(write);
    }

    public static bool Stopped(GuardedReading reading, string device)
    {
        lock (Gate) return _stops.Exists(stop => SensorStops.Applies(stop, reading, device));
    }

    public static T Ask<T>(GuardedDevice device, Func<T> read, Action? stuck = null)
    {
        var asking = Begin(device, stuck);
        try { return read(); }
        finally
        {
            End(asking);
            if (asking.Stuck) throw new ReadingAbandoned();
        }
    }

    public static void Resume(SensorStop stop)
    {
        lock (Gate)
        {
            if (_stops.RemoveAll(kept => kept.Reading == stop.Reading && kept.Device == stop.Device) == 0) return;
            SaveStops();
        }
        Changed?.Invoke();
    }

    public static void Finish()
    {
        (int Version, string Text) pending;
        lock (Gate) { Askings.Clear(); Watch.Change(Timeout.Infinite, Timeout.Infinite); _watching = false; pending = PendingText(); }
        WritePending(pending);
    }

    private static Asking Begin(GuardedDevice device, Action? stuck)
    {
        Asking asking;
        (int Version, string Text) pending = default;
        lock (Gate)
        {
            var key = (device.Reading, device.Device);
            int count = Counts.GetValueOrDefault(key);
            bool marked = _folder is not null && (SensorStops.AlwaysMarked(device.Reading) || count < SensorStops.MarkedReadings);
            if (count < SensorStops.MarkedReadings) Counts[key] = count + 1;
            asking = new Asking(device, marked, stuck);
            Askings.Add(asking);
            if (marked) pending = PendingText();
            if (!_watching) { _watching = true; Watch.Change(WatchMilliseconds, WatchMilliseconds); }
        }
        if (pending.Text is not null) WritePending(pending);
        asking.Counting = true;
        return asking;
    }

    private static void End(Asking asking)
    {
        (int Version, string Text) pending = default;
        lock (Gate)
        {
            if (!Askings.Remove(asking)) return;
            if (asking.Marked) pending = PendingText();
            if (Askings.Count == 0) { _watching = false; Watch.Change(Timeout.Infinite, Timeout.Infinite); }
        }
        if (pending.Text is not null) WritePending(pending);
    }

    private static void Tick()
    {
        var stuck = new List<Asking>();
        (int Version, string Text) pending;
        lock (Gate)
        {
            foreach (var asking in Askings)
                if (!asking.Stuck && asking.Counting && ++asking.Ticks * WatchMilliseconds >= SensorStops.StuckSeconds * 1000) { asking.Stuck = true; stuck.Add(asking); }
            if (stuck.Count == 0) return;
            foreach (var asking in stuck) _stops = SensorStops.With(_stops, asking.Device, SensorStops.Method(asking.Device.Reading), DateTimeOffset.Now);
            Askings.RemoveAll(stuck.Contains);
            SaveStops(); pending = PendingText();
            if (Askings.Count == 0) { _watching = false; Watch.Change(Timeout.Infinite, Timeout.Infinite); }
        }
        WritePending(pending);
        foreach (var asking in stuck)
        {
            MonitorLog.Note("sensor guard", "stuck " + asking.Device.Reading, $"{asking.Device.Reading} of {asking.Device.Name} did not answer");
            try { asking.OnStuck?.Invoke(); } catch (Exception ex) when (ex is not OutOfMemoryException) { MonitorLog.Note("sensor guard", ex); }
        }
        Changed?.Invoke();
    }

    private static (int Version, string Text) PendingText()
        => (++_pendingVersion, SensorStops.SerializePending(Askings.Where(asking => asking.Marked).Select(asking => asking.Device)));

    internal static Action? BeforeWrite { get; set; }
    private static readonly object Disk = new();
    private static int _pendingVersion, _written;
    private static void WritePending((int Version, string Text) pending)
    {
        string? folder;
        lock (Gate) folder = _folder;
        if (folder is null || pending.Text is null) return;
        lock (Disk)
        {
            if (pending.Version <= _written) return;
            BeforeWrite?.Invoke();
            try
            {
                Directory.CreateDirectory(folder);
                var bytes = Encoding.UTF8.GetBytes(pending.Text);
                using var stream = new FileStream(Path.Combine(folder, SensorStops.PendingFile), FileMode.Create, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough);
                stream.Write(bytes); stream.Flush(true);
                _written = pending.Version;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MonitorLog.Note("sensor guard", ex); }
        }
    }

    private static void SaveStops()
    {
        if (_folder is null) return;
        try
        {
            Directory.CreateDirectory(_folder);
            var path = Path.Combine(_folder, SensorStops.StopsFile);
            File.WriteAllText(path + ".tmp", SensorStops.Serialize(_stops));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MonitorLog.Note("sensor guard", ex); }
    }

    private static string? ReadText(string name)
    {
        if (_folder is null) return null;
        try { var path = Path.Combine(_folder, name); return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MonitorLog.Note("sensor guard", ex); return null; }
    }

    public static string Board { get; } = ReadBoard();
    private static string ReadBoard()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            var parts = new[] { "BaseBoardManufacturer", "BaseBoardProduct", "BIOSVersion" }.Select(name => (key?.GetValue(name) as string)?.Trim() ?? "");
            return string.Join(" | ", parts);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return ""; }
    }
}

internal sealed class ReadingAbandoned() : Exception("The reading was given up on.");
