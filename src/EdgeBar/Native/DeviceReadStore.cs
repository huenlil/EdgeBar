using System.IO;
using System.Text;
using System.Text.Json;
using EdgeBar.Core;

namespace EdgeBar.Native;

internal static class DeviceReadStore
{
    private const string BookFile = "device-reads.json", ProbeFile = "device-probe.json";
    private static readonly object Gate = new();
    private static string? _folder;
    private static DeviceReadBook _book = new();
    private static bool _finished, _marked;

    public static DeviceReadBook Book { get { lock (Gate) return _book; } }

    public static void Start(string folder)
    {
        lock (Gate)
        {
            _folder = folder;
            _book = DeviceReadBook.Parse(Read(BookFile));
            if (Read(ProbeFile) is { Length: > 0 } left)
            {
                try
                {
                    var mark = JsonSerializer.Deserialize<Mark>(left);
                    if (mark is { Device.Length: > 0, Way.Length: > 0 }) _book.Harmed(mark.Device, mark.Way);
                }
                catch (JsonException) { }
                _marked = true; Clear();
            }
            if (_book.Dirty) SaveLocked();
        }
    }

    public static void Save() { lock (Gate) if (_book.Dirty) SaveLocked(); }

    public static void Finish()
    {
        lock (Gate)
        {
            _finished = true;
            Clear();
            if (_book.Dirty) SaveLocked();
        }
    }

    private sealed record Mark(string Device, string Way);

    public static T? Probe<T>(string device, string way, Func<T> ask)
    {
        lock (Gate)
        {
            if (_finished) return default;
            WriteThrough(ProbeFile, JsonSerializer.Serialize(new Mark(device, way)));
            _marked = true;
        }
        try { return ask(); }
        finally { lock (Gate) Clear(); }
    }

    private static void SaveLocked()
    {
        if (_folder is null) return;
        string text = _book.Serialize();
        try
        {
            Directory.CreateDirectory(_folder);
            var path = Path.Combine(_folder, BookFile);
            File.WriteAllText(path + ".tmp", text);
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static void Clear() { if (!_marked) return; WriteThrough(ProbeFile, ""); _marked = false; }

    private static string? Read(string name)
    {
        if (_folder is null) return null;
        try { var path = Path.Combine(_folder, name); return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }
    private static void WriteThrough(string name, string text)
    {
        if (_folder is null) return;
        try
        {
            Directory.CreateDirectory(_folder);
            using var stream = new FileStream(Path.Combine(_folder, name), FileMode.Create, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough);
            stream.Write(Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
