namespace EdgeBar.Core.Notices;

public enum NoticeSoundKind { Short, Loop }

public sealed record NoticeSoundInfo(string Id, NoticeSoundKind Kind, string Chinese, string English)
{
    public string Name => Loc.T(Chinese, English);
}

public static class NoticeSounds
{
    public const string None = "", FilePrefix = "file:";
    public const string DefaultShort = "drop", DefaultLoop = "marimba";
    public const string Folder = "sounds";
    public const long MaxFileBytes = 50L * 1024 * 1024;
    public static readonly IReadOnlyList<string> FileExtensions = [".wav", ".mp3", ".m4a", ".aac", ".flac", ".wma"];
    public static readonly TimeSpan OnceLimit = TimeSpan.FromSeconds(10);
    public const int DefaultVolume = 70;

    public static readonly IReadOnlyList<NoticeSoundInfo> BuiltIn =
    [
        new("drop", NoticeSoundKind.Short, "水滴", "Drop"),
        new("ding", NoticeSoundKind.Short, "叮", "Ding"),
        new("duo", NoticeSoundKind.Short, "双音", "Two notes"),
        new("arp", NoticeSoundKind.Short, "琶音", "Arpeggio"),
        new("knock", NoticeSoundKind.Short, "轻敲", "Knock"),
        new("chord", NoticeSoundKind.Short, "和弦", "Chord"),
        new("pluck", NoticeSoundKind.Short, "拨弦", "Pluck"),
        new("soft", NoticeSoundKind.Short, "柔和", "Soft"),
        new("glass", NoticeSoundKind.Short, "玻璃", "Glass"),
        new("blip", NoticeSoundKind.Short, "电子", "Digital"),
        new("bloom", NoticeSoundKind.Short, "绽放", "Bloom"),
        new("finish", NoticeSoundKind.Short, "完成", "Finished"),
        new("request", NoticeSoundKind.Short, "请求", "Request"),
        new("query", NoticeSoundKind.Short, "提问", "Query"),
        new("marimba", NoticeSoundKind.Loop, "木琴", "Marimba"),
        new("chimes", NoticeSoundKind.Loop, "钟琴", "Chimes"),
        new("morning", NoticeSoundKind.Loop, "晨曲", "Morning"),
        new("phone", NoticeSoundKind.Loop, "电话铃", "Phone"),
        new("beeps", NoticeSoundKind.Loop, "嘀嘀", "Beeps"),
        new("sonar", NoticeSoundKind.Loop, "声呐", "Sonar"),
        new("ask", NoticeSoundKind.Loop, "询问", "Ask"),
        new("door", NoticeSoundKind.Loop, "敲门", "Knocking"),
        new("pager", NoticeSoundKind.Loop, "电子铃", "Digital bell"),
        new("harp", NoticeSoundKind.Loop, "竖琴", "Harp"),
        new("waiting", NoticeSoundKind.Loop, "静候", "Waiting")
    ];

    public static NoticeSoundKind? KindOf(NoticeLevel level) => level switch
    {
        NoticeLevel.Glow or NoticeLevel.Lively => NoticeSoundKind.Short, NoticeLevel.Persistent => NoticeSoundKind.Loop, _ => null
    };

    public static string Default(NoticeSoundKind kind) => kind == NoticeSoundKind.Loop ? DefaultLoop : DefaultShort;

    public static string Group(NoticeSoundKind kind) => kind == NoticeSoundKind.Loop ? "stay" : "flash";
    public static string GroupFolder(string folder, NoticeSoundKind kind) => Path.Combine(folder, Group(kind));

    public static string Of(string? sound, NoticeLevel level)
    {
        if (KindOf(level) is not { } kind) return None;
        if (sound is null) return Default(kind);
        sound = sound.Trim();
        if (sound.Length == 0) return None;
        if (Imported(sound) is { } file) return file.Kind == kind ? sound : Default(kind);
        return BuiltIn.Any(known => known.Id == sound && known.Kind == kind) ? sound : Default(kind);
    }

    // the notice. A notice shown beyond the rate limit plays as a plain one, so it has none; a track change
    public static string For(AttentionItem item) => !item.IsNotice || item.Subdued ? None : Of(item.Style?.Sound, item.Level);

    public static (NoticeSoundKind Kind, string Name)? Imported(string sound)
    {
        if (!sound.StartsWith(FilePrefix, StringComparison.Ordinal)) return null;
        string rest = sound[FilePrefix.Length..];
        int slash = rest.IndexOf('/');
        if (slash < 0 || !SafeFileName(rest[(slash + 1)..])) return null;
        string group = rest[..slash];
        foreach (var kind in new[] { NoticeSoundKind.Short, NoticeSoundKind.Loop })
            if (group == Group(kind)) return (kind, rest[(slash + 1)..]);
        return null;
    }

    public static string ForFile(NoticeSoundKind kind, string name) => FilePrefix + Group(kind) + "/" + name;

    public static bool SafeFileName(string name)
        => name.Length is > 0 and <= 120 && name.IndexOfAny(['/', '\\', ':']) < 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
           && name[0] != '.' && name.Trim() == name && FileExtensions.Contains(Path.GetExtension(name).ToLowerInvariant());

    public static string ImportName(string source, IEnumerable<string> existing)
    {
        string extension = Path.GetExtension(source).ToLowerInvariant(), stem = Path.GetFileNameWithoutExtension(source).Trim().TrimStart('.');
        foreach (char bad in Path.GetInvalidFileNameChars().Concat(['/', '\\', ':'])) stem = stem.Replace(bad, '_');
        if (stem.Length == 0) stem = "sound";
        if (stem.Length > 80) stem = stem[..80].Trim();
        var taken = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
        string name = stem + extension;
        for (int number = 2; taken.Contains(name); number++) name = $"{stem} ({number}){extension}";
        return name;
    }

    public static IReadOnlyList<string> Files(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return [];
            return Directory.EnumerateFiles(folder).Select(Path.GetFileName).OfType<string>().Where(SafeFileName).OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    public static double Gain(int volume) { double part = Math.Clamp(volume, 0, 100) / 100.0; return part * part; }
}

public sealed class NoticeSoundPace
{
    public static readonly TimeSpan Spacing = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Remembered = TimeSpan.FromMinutes(1);
    private readonly Dictionary<string, DateTimeOffset> _played = new(StringComparer.Ordinal);
    private DateTimeOffset _last = DateTimeOffset.MinValue;

    public bool Admit(string key, bool looping, DateTimeOffset now)
    {
        foreach (var old in _played.Where(played => now - played.Value >= Remembered).Select(played => played.Key).ToList()) _played.Remove(old);
        if (looping || _played.ContainsKey(key) || now - _last < Spacing) return false;
        _played[key] = now; _last = now;
        return true;
    }
}
