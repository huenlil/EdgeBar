using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace EdgeBar.Core;

public sealed partial class LyricsService
{
    public const string AppleSource = "Apple Music";
    private static readonly TimeSpan AppleCacheWindow = TimeSpan.FromSeconds(20);
    private const int AppleLyricsIdLimit = 1000;
    private readonly Func<IEnumerable<string>> _appleCacheRoots;
    private readonly string? _appleLyricsFile;
    private OrderedDictionary<string, string>? _appleLyricsIds;
    private OrderedDictionary<string, string> AppleLyricsIds => _appleLyricsIds ??= LoadAppleLyricsIds(_appleLyricsFile);
    private sealed record AppleCacheEntry(string LyricsId, Lyrics Lyrics, double? Length, double Offset);
    private sealed record CachedAppleFile(DateTime LastWriteUtc, long Length, string LyricsId, Lyrics Lyrics, double? Duration);
    private readonly Dictionary<string, CachedAppleFile> _appleFileCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FileSystemWatcher> _appleWatchers = new();
    public event Action? AppleLyricsWritten;

    private async Task<Lyrics> FindApple(MediaTrack track, CancellationToken token)
    {
        if (track.Duration <= TimeSpan.Zero) return Lyrics.Empty;
        var now = DateTimeOffset.UtcNow;
        var position = track.Position(now);
        var started = (now - position).UtcDateTime;
        var entries = new List<AppleCacheEntry>();
        WatchAppleCache();
        var files = AppleCacheFiles();
        var seen = new HashSet<string>(files.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            seen.Add(file.FullName);
            double offset = Math.Abs((file.CreationTimeUtc - started).TotalSeconds) <= Math.Abs((file.LastWriteTimeUtc - started).TotalSeconds)
                ? (file.CreationTimeUtc - started).TotalSeconds : (file.LastWriteTimeUtc - started).TotalSeconds;
            CachedAppleFile? cachedFile;
            lock (_cacheGate) _appleFileCache.TryGetValue(file.FullName, out cachedFile);
            if (cachedFile is not null && cachedFile.LastWriteUtc == file.LastWriteTimeUtc && cachedFile.Length == file.Length)
            {
                if (cachedFile.Lyrics.Lines.Count > 0) entries.Add(new(cachedFile.LyricsId, cachedFile.Lyrics, cachedFile.Duration, offset));
                continue;
            }
            try
            {
                if (await ReadAppleCacheFile(file.FullName, token) is not { } bytes) continue;
                using var json = JsonDocument.Parse(bytes);
                var root = json.RootElement;
                if (root.ValueKind != JsonValueKind.Object || Str(root, "status") != "success") continue;
                var (lyrics, length) = ReadAppleTtml(Str(root, "ttml"));
                string lyricsId = Str(root, "lyricsId");
                lock (_cacheGate)
                {
                    if (_appleFileCache.Count >= 256) _appleFileCache.Clear();
                    _appleFileCache[file.FullName] = new(file.LastWriteTimeUtc, file.Length, lyricsId, lyrics, length);
                }
                if (lyrics.Lines.Count > 0) entries.Add(new(lyricsId, lyrics, length, offset));
            }
            catch (Exception ex) when (ex is JsonException or XmlException) { }
        }
        lock (_cacheGate)
        {
            if (_appleFileCache.Count > seen.Count)
                foreach (var stale in _appleFileCache.Keys.Where(k => !seen.Contains(k)).ToArray()) _appleFileCache.Remove(stale);
        }
        double window = AppleCacheWindow.TotalSeconds;
        bool SameLength(AppleCacheEntry entry) => entry.Length is { } seconds && Math.Abs(seconds - track.Duration.TotalSeconds) <= 1;
        var found = (AppleLyricsIds.TryGetValue(track.SongKey, out var id) ? entries.Where(e => e.LyricsId == id && (e.Length is null || SameLength(e))).MinBy(e => Math.Abs(e.Offset)) : null)
            ?? entries.Where(e => e.Length is null ? e.Offset >= -3 : SameLength(e) && e.Offset >= -window).MinBy(e => Math.Abs(e.Offset));
        if (found is null && track.Position(track.PositionAt).TotalSeconds > window)
        {
            var earlier = entries.Where(e => SameLength(e) && e.Offset < -window && !AppleLyricsOfAnotherSong(e.LyricsId, track)).ToArray();
            if (earlier.Select(e => e.LyricsId).Distinct().Count() == 1) found = earlier.MinBy(e => Math.Abs(e.Offset));
        }
        if (found is null) return Lyrics.Empty;
        RememberAppleLyrics(track.SongKey, found.LyricsId);
        return found.Lyrics;
    }

    private void WatchAppleCache()
    {
        foreach (string root in _appleCacheRoots())
        {
            lock (_cacheGate) if (_appleWatchers.ContainsKey(root)) continue;
            try
            {
                var watcher = new FileSystemWatcher(root, "ttmlLyrics*.json") { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
                watcher.Created += (_, _) => AppleLyricsWritten?.Invoke();
                watcher.Changed += (_, _) => AppleLyricsWritten?.Invoke();
                watcher.EnableRaisingEvents = true;
                lock (_cacheGate)
                {
                    if (_appleWatchers.ContainsKey(root)) watcher.Dispose();
                    else _appleWatchers[root] = watcher;
                }
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { }
        }
    }

    private void RememberAppleLyrics(string song, string lyricsId)
    {
        var ids = AppleLyricsIds;
        if (lyricsId.Length == 0 || ids.TryGetValue(song, out var known) && known == lyricsId) return;
        ids.Remove(song); ids.Add(song, lyricsId);
        while (ids.Count > AppleLyricsIdLimit) ids.RemoveAt(0);
        if (_appleLyricsFile is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_appleLyricsFile)!);
            File.WriteAllBytes(_appleLyricsFile + ".tmp", JsonSerializer.SerializeToUtf8Bytes(ids));
            File.Move(_appleLyricsFile + ".tmp", _appleLyricsFile, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    private static string AppleSongTitle(string song) => song.Split('\n')[0];
    private bool AppleLyricsOfAnotherSong(string lyricsId, MediaTrack track)
        => AppleLyricsIds.Any(pair => pair.Value == lyricsId && AppleSongTitle(pair.Key) != track.Title);
    private static OrderedDictionary<string, string> LoadAppleLyricsIds(string? path)
    {
        try
        {
            if (path is not null && File.Exists(path) && JsonSerializer.Deserialize<OrderedDictionary<string, string>>(File.ReadAllBytes(path)) is { } ids)
            {
                foreach (var song in ids.GroupBy(pair => pair.Value).Where(group => group.Select(pair => AppleSongTitle(pair.Key)).Distinct().Count() > 1)
                    .SelectMany(group => group.Select(pair => pair.Key)).ToArray())
                    ids.Remove(song);
                return ids;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    private static IEnumerable<string> AppleCacheRoots()
    {
        string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        if (!Directory.Exists(packages)) return [];
        return Directory.GetDirectories(packages, "AppleInc.AppleMusicWin_*")
            .Select(p => Path.Combine(p, "AC", "INetCache")).Where(Directory.Exists).ToArray();
    }

    private FileInfo[] AppleCacheFiles()
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        try { return _appleCacheRoots().SelectMany(root => new DirectoryInfo(root).EnumerateFiles("ttmlLyrics*.json", options)).ToArray(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }
    private static async Task<byte[]?> ReadAppleCacheFile(string path, CancellationToken token)
    {
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
            return await ReadLimitedAsync(stream, token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public static Lyrics ParseAppleTtml(string ttml) => ReadAppleTtml(ttml).Lyrics;
    private static (Lyrics Lyrics, double? Length) ReadAppleTtml(string ttml)
    {
        using var reader = XmlReader.Create(new StringReader(ttml), new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxResponseBytes });
        var xml = XDocument.Load(reader);
        XNamespace ns = "http://www.w3.org/ns/ttml";
        var body = xml.Root?.Element(ns + "body");
        if (body is null) return (Lyrics.Empty, null);
        var length = AppleTime((string?)body.Attribute("dur"));
        string Text(XElement row) => string.Concat(row.DescendantNodes().Select(n => n is XText t ? t.Value :
            n is XElement e && e.Name == ns + "br" ? "\n" : "")).Trim();
        var rows = body.Descendants(ns + "p").Where(row => Text(row).Length > 0).ToArray();
        if (rows.Length == 0) return (Lyrics.Empty, length);
        double? Start(XElement row) => AppleTime((string?)row.Attribute("begin")) ??
            row.Descendants(ns + "span").Select(e => AppleTime((string?)e.Attribute("begin"))).FirstOrDefault(t => t.HasValue);
        if (rows.Any(row => Start(row) is null))
            return (new(rows.Select(row => new LyricLine(0, Text(row))).ToArray(), false, AppleSource), length);
        var timed = rows.Select(row => (Start: Start(row)!.Value, End: AppleTime((string?)row.Attribute("end")), Text: Text(row)))
            .OrderBy(row => row.Start).ToArray();
        var lines = new List<LyricLine>();
        for (int i = 0; i < timed.Length; i++)
        {
            var row = timed[i]; lines.Add(new(row.Start, row.Text));
            if (row.End is { } end && end > row.Start && (i == timed.Length - 1 || timed[i + 1].Start - end >= Lyrics.Gap))
                lines.Add(new(end, ""));
        }
        return (new(lines, true, AppleSource), length);
    }

    private static double? AppleTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        double seconds = 0;
        if (value.EndsWith("ms", StringComparison.Ordinal))
        {
            if (!double.TryParse(value[..^2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out seconds)) return null;
            seconds /= 1000;
        }
        else
        {
            if (value.EndsWith('s')) value = value[..^1];
            var parts = value.Split(':');
            if (parts.Length > 3) return null;
            foreach (string part in parts)
            {
                if (!double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)) return null;
                seconds = seconds * 60 + number;
            }
        }
        return seconds;
    }
}
