using System.IO;
using EdgeBar.Core;

namespace EdgeBar.Native;

internal static class DeviceBatteryPaceStore
{
    private const string FileName = "device-battery-pace.json";
    private static readonly object Gate = new();
    private static string? _folder;

    public static void Start(string folder) { lock (Gate) _folder = folder; }

    public static string? Read()
    {
        lock (Gate)
        {
            if (_folder is null) return null;
            try
            {
                var path = Path.Combine(_folder, FileName);
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    public static void Save(DeviceBatteryPace pace)
    {
        lock (Gate)
        {
            if (_folder is null || !pace.Dirty) return;
            string text = pace.Serialize();
            try
            {
                Directory.CreateDirectory(_folder);
                var path = Path.Combine(_folder, FileName);
                File.WriteAllText(path + ".tmp", text);
                File.Move(path + ".tmp", path, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    public static void Erase()
    {
        lock (Gate)
        {
            if (_folder is null) return;
            var path = Path.Combine(_folder, FileName);
            foreach (var file in new[] { path, path + ".tmp" })
            {
                try { if (File.Exists(file)) File.Delete(file); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    public static void Finish(DeviceBatteryPace pace) { lock (Gate) Save(pace); }
}
