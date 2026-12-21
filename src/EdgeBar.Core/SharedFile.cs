using System.Text.Json;

namespace EdgeBar.Core;

public static class SharedFile
{
    public static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    public static JsonDocument Parse(string path)
    {
        using var stream = Open(path);
        return JsonDocument.Parse(stream);
    }
    public static JsonDocument? ReadJson(string path) => File.Exists(path) ? Parse(path) : null;
    public static byte[] ReadAllBytes(string path)
    {
        using var stream = Open(path);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
