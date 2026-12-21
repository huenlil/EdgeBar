using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdgeBar.Core.Notices;

public interface INoticeProtector
{
    byte[] Protect(byte[] data);
    byte[] Unprotect(byte[] data);
    bool TryProtect(ReadOnlySpan<byte> data, Span<byte> destination, out int written)
    {
        written = 0;
        return false;
    }
}

public enum NoticeHistoryState { Empty, Loaded, Unreadable, Unavailable, Refused, Denied }

public sealed class NoticeHistory(string directory, INoticeProtector protector)
{
    private static readonly byte[] Magic = "BDN1"u8.ToArray();
    private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };
    public const long MaxFileSize = 32L * 1024 * 1024;
    private const string TemporaryPattern = ".notices.*.tmp";
    private readonly object _write = new();
    private const int KeepCapacity = 4 * 1024 * 1024;
    private MemoryStream? _json;
    private byte[]? _encrypted;
    private static int CapacityFor(int length) => length + Math.Clamp(length / 8, 4096, 256 * 1024);
    private long _issued, _written;
    public string DirectoryPath { get; } = directory;
    public string FilePath => Path.Combine(DirectoryPath, "notices.dat");

    private sealed class Contents
    {
        public int Version { get; set; } = 1;
        public List<Notice> Notices { get; set; } = [];
        public List<NoticeKnownApp> Apps { get; set; } = [];
        public List<EdgeBar.Core.Agents.AgentSession> Agents { get; set; } = [];
    }

    public NoticeHistoryState Load(out List<Notice> notices, out List<NoticeKnownApp> apps) => Load(out notices, out apps, out _);

    public NoticeHistoryState Load(out List<Notice> notices, out List<NoticeKnownApp> apps, out List<EdgeBar.Core.Agents.AgentSession> agents)
    {
        notices = []; apps = []; agents = [];
        try
        {
            if (Linked(DirectoryPath)) return NoticeHistoryState.Refused;
            FileAttributes attributes;
            try { attributes = File.GetAttributes(FilePath); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return Reachable(DirectoryPath) ? NoticeHistoryState.Empty : NoticeHistoryState.Unavailable;
            }
            if ((attributes & FileAttributes.ReparsePoint) != 0 && Linked(FilePath)) return NoticeHistoryState.Refused;
            byte[] data;
            int length;
            using (var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length > MaxFileSize) return NoticeHistoryState.Unreadable;
                length = (int)stream.Length;
                data = new byte[CapacityFor(length)];
                stream.ReadExactly(data.AsSpan(0, length));
            }
            if (length < Magic.Length || !data.AsSpan(0, Magic.Length).SequenceEqual(Magic)) return NoticeHistoryState.Unreadable;
            var json = protector.Unprotect(data[Magic.Length..length]);
            var contents = JsonSerializer.Deserialize<Contents>(json, Options);
            if (contents is null) return NoticeHistoryState.Unreadable;
            if (data.Length <= KeepCapacity)
            {
                lock (_write)
                {
                    _encrypted ??= data;
                    _json ??= new MemoryStream(data.Length);
                }
            }
            notices = contents.Notices ?? []; apps = contents.Apps ?? []; agents = contents.Agents ?? [];
            return NoticeHistoryState.Loaded;
        }
        catch (UnauthorizedAccessException)
        {
            return NoticeHistoryState.Denied;
        }
        catch (IOException)
        {
            return NoticeHistoryState.Unavailable;
        }
        catch (Exception ex) when (ex is JsonException or System.Security.Cryptography.CryptographicException or NotSupportedException)
        {
            return NoticeHistoryState.Unreadable;
        }
    }

    public static bool Linked(string path)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
        if ((attributes & FileAttributes.ReparsePoint) == 0) return false;
        try { return ((attributes & FileAttributes.Directory) != 0 ? (FileSystemInfo)new DirectoryInfo(path) : new FileInfo(path)).LinkTarget is not null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return true; }
    }

    public static int SpecificRights(int mask)
    {
        const int GenericAll = 0x10000000, GenericWrite = 0x40000000, FileAll = 0x001F01FF, FileWrite = 0x00120116;
        if ((mask & GenericAll) != 0) mask |= FileAll;
        if ((mask & GenericWrite) != 0) mask |= FileWrite;
        return mask;
    }

    public static bool OwnName(string name, bool inIcons)
        => inIcons
            ? name.Length == 28 && name.EndsWith(".png", StringComparison.Ordinal) && name[..24].All(Uri.IsHexDigit)
                || name.StartsWith(".icon.", StringComparison.Ordinal) && name.EndsWith(".tmp", StringComparison.Ordinal)
            : name is "notices.dat" or "notices.dat.tmp"
                || name.StartsWith(".notices.", StringComparison.Ordinal) && name.EndsWith(".tmp", StringComparison.Ordinal);

    public static bool Reachable(string directory)
    {
        if (Directory.Exists(directory)) return true;
        try { return Path.GetPathRoot(Path.GetFullPath(directory)) is { Length: > 0 } root && Directory.Exists(root); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException) { return false; }
    }

    public long NextOrder() => Interlocked.Increment(ref _issued);

    public bool Save(IEnumerable<Notice> notices, IEnumerable<NoticeKnownApp> apps, Func<bool>? wanted = null, long? order = null, IEnumerable<EdgeBar.Core.Agents.AgentSession>? agents = null)
    {
        long own = order ?? NextOrder();
        var contents = new Contents { Notices = notices.Where(notice => !notice.Transient).ToList(), Apps = apps.ToList(), Agents = agents?.ToList() ?? [] };
        lock (_write)
        {
            if (own < _written) return false;
            var protectedData = Encode(contents);
            if (wanted?.Invoke() == false || own < _written) return false;
            Directory.CreateDirectory(DirectoryPath);
            if (Linked(DirectoryPath)) return false;
            var temporary = Path.Combine(DirectoryPath, TemporaryPattern.Replace("*", Guid.NewGuid().ToString("N"), StringComparison.Ordinal));
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(Magic); stream.Write(protectedData.Span);
                    stream.Flush(true);
                }
                File.Move(temporary, FilePath, true);
            }
            catch
            {
                try { File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                throw;
            }
            _written = own;
            return true;
        }
    }

    private ReadOnlyMemory<byte> Encode(Contents contents)
    {
        var json = _json ??= new MemoryStream();
        try
        {
            JsonSerializer.Serialize(json, contents, Options);
            var bytes = json.GetBuffer().AsSpan(0, (int)json.Length);
            if (_encrypted is null || _encrypted.Length < bytes.Length + 1024)
                _encrypted = new byte[CapacityFor(bytes.Length)];
            if (protector.TryProtect(bytes, _encrypted, out int written))
                return _encrypted.AsMemory(0, written);
            return protector.Protect(bytes.ToArray());
        }
        finally
        {
            json.GetBuffer().AsSpan(0, (int)json.Length).Clear();
            json.SetLength(0);
            if (json.Capacity > KeepCapacity) _json = null;
            if (_encrypted?.Length > KeepCapacity) _encrypted = null;
        }
    }

    public void Delete()
    {
        lock (_write)
        {
            _json = null;
            _encrypted = null;
            if (Linked(DirectoryPath)) return;
            var paths = new List<string> { FilePath, FilePath + ".tmp" };
            try { if (Directory.Exists(DirectoryPath)) paths.AddRange(Directory.EnumerateFiles(DirectoryPath, TemporaryPattern)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            foreach (var path in paths)
                try { if (File.Exists(path)) File.Delete(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    internal sealed class PlainProtector : INoticeProtector
    {
        public byte[] Protect(byte[] data) => [.. "PLAIN"u8, .. data];
        public byte[] Unprotect(byte[] data) => data.AsSpan().StartsWith("PLAIN"u8) ? data[5..] : throw new System.Security.Cryptography.CryptographicException("Not plain data.");
    }

    public static string Describe(NoticeHistoryState state) => state switch
    {
        NoticeHistoryState.Unreadable => Loc.S("noticehistory.the_saved_notices_could_not_be"),
        NoticeHistoryState.Unavailable => Loc.S("noticehistory.the_saved_notices_cannot_be_reached"),
        NoticeHistoryState.Denied => Loc.S("noticehistory.this_account_may_not_read_the"),
        NoticeHistoryState.Refused => Loc.S("noticehistory.this_folder_or_the_notices_file"),
        _ => ""
    };
}

public enum NoticeHistoryStep
{
    DeleteOld,
    MoveOld,
    Load,
    Save
}

public static class NoticeHistoryPlan
{
    public static bool SameFolder(string a, string b)
    {
        static string Full(string path) { try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return path; } }
        return string.Equals(Full(a), Full(b), StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<NoticeHistoryStep> For(string? oldFolder, string newFolder, bool oldKeep, bool newKeep, bool? loaded)
    {
        if (oldFolder is null) return [];
        if (!newKeep) return [NoticeHistoryStep.DeleteOld];
        if (SameFolder(oldFolder, newFolder))
            return !oldKeep && loaded == true ? [NoticeHistoryStep.Save] : [];
        return loaded switch
        {
            true => [NoticeHistoryStep.Load, NoticeHistoryStep.Save, NoticeHistoryStep.DeleteOld],
            false => [NoticeHistoryStep.MoveOld, NoticeHistoryStep.Load],
            null => [NoticeHistoryStep.Load]
        };
    }
}
