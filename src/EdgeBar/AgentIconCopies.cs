using System.IO;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;
using EdgeBar.Core.Notices;

namespace EdgeBar;

internal static class AgentIconCopies
{
    public const string Prefix = "agent-icon:";
    public const int Side = 128;
    private static readonly TimeSpan Young = TimeSpan.FromMinutes(1);
    private const int NameLength = 24;

    private static string? s_folder;
    public static string Folder
    {
        get => s_folder ??= Path.Combine(Core.DataHome.Root, "agent-icons");
        set => s_folder = value;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Length, DateTime Written, string Ref)> s_made = new(StringComparer.OrdinalIgnoreCase);

    public static string? Make(string path)
    {
        if (!NoticeIntake.IsLocalWindowsPath(path)) return null;
        FileInfo file;
        try
        {
            file = new FileInfo(path);
            if (!file.Exists) return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
        if (s_made.TryGetValue(path, out var made) && made.Length == file.Length && made.Written == file.LastWriteTimeUtc && Touch(made.Ref)) return made.Ref;
        if (NoticeIcons.ReadLocal(path) is not { } bytes || Encode(bytes) is not { } encoded) return null;
        var png = Smaller(bytes, encoded);
        string name = Convert.ToHexString(SHA256.HashData(png))[..NameLength];
        if (!Write(Path.Combine(Folder, name + ".png"), png)) return null;
        string reference = Prefix + name;
        s_made[path] = (file.Length, file.LastWriteTimeUtc, reference);
        return reference;
    }

    internal static byte[]? Encode(byte[] bytes)
    {
        try
        {
            if (NoticeIcons.Decode(bytes) is not { } image) return null;
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or InvalidOperationException or FormatException
                                   or System.Runtime.InteropServices.COMException or OverflowException) { return null; }
    }

    internal static byte[] Smaller(byte[] file, byte[] encoded)
    {
        if (file.Length > encoded.Length || file is not [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, _, _, _, _, (byte)'I', (byte)'H', (byte)'D', (byte)'R', ..] || file.Length < 24)
            return encoded;
        uint width = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(16)), height = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(20));
        return width is > 0 and <= Side && height is > 0 and <= Side ? file : encoded;
    }

    public static byte[]? Read(string reference)
    {
        if (File(reference) is not { } path) return null;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0 || info.Length > 2_000_000 || (info.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            return System.IO.File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public static bool IsCopy(string? reference) => File(reference) is not null;

    private static string? File(string? reference)
    {
        if (reference is null || !reference.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        string name = reference[Prefix.Length..];
        return name.Length == NameLength && name.All(char.IsAsciiHexDigitUpper) ? Path.Combine(Folder, name + ".png") : null;
    }

    private static bool Touch(string reference)
    {
        try
        {
            var info = new FileInfo(File(reference)!);
            if (!info.Exists) return false;
            info.LastWriteTimeUtc = DateTime.UtcNow;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool Write(string path, byte[] png)
    {
        string? temporary = null;
        try
        {
            var folder = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(folder);
            if (NoticeHistory.Linked(folder)) return false;
            var existing = new FileInfo(path);
            if (existing.Exists && (existing.Attributes & FileAttributes.ReparsePoint) == 0 && existing.Length == png.Length)
            {
                existing.LastWriteTimeUtc = DateTime.UtcNow;
                return true;
            }
            temporary = Path.Combine(folder, ".icon." + Guid.NewGuid().ToString("N") + ".tmp");
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) stream.Write(png);
            System.IO.File.Move(temporary, path, overwrite: true);
            temporary = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            if (temporary is not null) try { System.IO.File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public static void Clean(IReadOnlySet<string> keep)
    {
        try
        {
            var folder = new DirectoryInfo(Folder);
            if (!folder.Exists || NoticeHistory.Linked(folder.FullName)) return;
            var old = DateTime.UtcNow - Young;
            foreach (var file in folder.EnumerateFiles())
            {
                if (file.LastWriteTimeUtc > old) continue;
                if (file.Name.StartsWith(".icon.", StringComparison.Ordinal) && file.Extension == ".tmp") { file.Delete(); continue; }
                string reference = Prefix + Path.GetFileNameWithoutExtension(file.Name);
                if (file.Extension == ".png" && IsCopy(reference) && !keep.Contains(reference)) file.Delete();
            }
            foreach (var (path, made) in s_made)
                if (!keep.Contains(made.Ref)) s_made.TryRemove(path, out _);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
