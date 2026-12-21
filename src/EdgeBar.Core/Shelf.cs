using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace EdgeBar.Core;

public enum ClipKind { Text, Link, Code, Color, Image }

public sealed class ClipEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public ClipKind Kind { get; set; }
    public string Text { get; set; } = "";
    [JsonPropertyName("Html"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? SavedHtml { get; set; }
    [JsonPropertyName("Rtf"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? SavedRtf { get; set; }
    public int PixelWidth { get; set; }
    public int PixelHeight { get; set; }
    public DateTimeOffset Copied { get; set; }
    public string Source { get; set; } = "";
    public List<Guid> Categories { get; set; } = [];
    [JsonPropertyName("Category")] public Guid? LegacyCategory { get => Shelf.First(Categories); set => Shelf.AddLegacy(Categories, value); }
    public bool Manual { get; set; }
    [JsonIgnore] public string Note { get; set; } = "";
    [JsonPropertyName("Note"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? SavedNote { get => Note.Length > 0 ? Note : null; set => Note = Shelf.CleanNote(value); }
}

public sealed class TransferFile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Path { get; set; } = "";
    public DateTimeOffset Added { get; set; }
    public List<Guid> Categories { get; set; } = [];
    [JsonPropertyName("Category")] public Guid? LegacyCategory { get => Shelf.First(Categories); set => Shelf.AddLegacy(Categories, value); }
    [JsonIgnore] public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : Path;
}

public sealed class ShelfCategory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#9CB9FF";
    [JsonPropertyName("Keep")] public bool? KeepChosen { get; set; }
    [JsonIgnore] public bool Keep { get => KeepChosen ?? true; set => KeepChosen = value; }
    public ShelfRule? Rule { get; set; }
}

public enum ShelfSide { Clipboard, Files }

public sealed class ShelfData
{
    public static readonly Guid Favorites = new("5f1c2b7e-0c4a-4f2e-9a61-3d2f8e1b6c01");
    public static readonly Guid EmojiPage = new("a3d9e0b4-6f21-4c8e-b7a5-1e2f3c4d5e61");
    public static readonly Guid SymbolPage = new("a3d9e0b4-6f21-4c8e-b7a5-1e2f3c4d5e62");
    public static PickerPage? PickerPageOf(Guid? tab) => tab == EmojiPage ? PickerPage.Emoji : tab == SymbolPage ? PickerPage.Symbols : null;

    public List<ClipEntry> Clips { get; set; } = [];
    public List<string> RecentEmoji { get; set; } = [];
    public List<string> RecentSymbols { get; set; } = [];
    public List<string> Recent(PickerPage page) => page == PickerPage.Emoji ? RecentEmoji : RecentSymbols;
    public void SetRecent(PickerPage page, List<string> list) { if (page == PickerPage.Emoji) RecentEmoji = list; else RecentSymbols = list; }
    public List<TransferFile> Files { get; set; } = [];
    public List<ShelfCategory> ClipCategories { get; set; } = [new ShelfCategory { Id = Favorites, Name = "常用" }];
    public List<ShelfCategory> FileCategories { get; set; } = [];

    public List<ShelfCategory> Categories(ShelfSide side) => side == ShelfSide.Clipboard ? ClipCategories : FileCategories;
    public IEnumerable<ShelfCategory> OwnCategories(ShelfSide side) => Categories(side).Where(category => category.Id != Favorites);

    public bool Kept(ClipEntry clip) => clip.Manual || clip.Categories.Any(id => id == Favorites || ClipCategories.FirstOrDefault(c => c.Id == id)?.Keep == true);

    private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };
    public byte[] Serialize() => JsonSerializer.SerializeToUtf8Bytes(this, Options);
    public void SerializeTo(Stream stream) => JsonSerializer.Serialize(stream, this, Options);

    public ShelfData SnapshotForSave() => new()
    {
        Clips = Clips.ConvertAll(clip => new ClipEntry
        {
            Id = clip.Id,
            Kind = clip.Kind,
            Text = clip.Text,
            SavedHtml = clip.SavedHtml,
            SavedRtf = clip.SavedRtf,
            PixelWidth = clip.PixelWidth,
            PixelHeight = clip.PixelHeight,
            Copied = clip.Copied,
            Source = clip.Source,
            Categories = clip.Categories.Count > 0 ? [.. clip.Categories] : [],
            Manual = clip.Manual,
            Note = clip.Note,
        }),
        RecentEmoji = [.. RecentEmoji],
        RecentSymbols = [.. RecentSymbols],
        Files = Files.ConvertAll(file => new TransferFile
        {
            Id = file.Id,
            Path = file.Path,
            Added = file.Added,
            Categories = file.Categories.Count > 0 ? [.. file.Categories] : [],
        }),
        ClipCategories = ClipCategories.ConvertAll(CloneCategory),
        FileCategories = FileCategories.ConvertAll(CloneCategory),
    };

    private static ShelfCategory CloneCategory(ShelfCategory category) => new()
    {
        Id = category.Id,
        Name = category.Name,
        Color = category.Color,
        KeepChosen = category.KeepChosen,
        Rule = category.Rule is { } rule
            ? new ShelfRule
            {
                Match = rule.Match,
                Conditions = rule.Conditions.ConvertAll(c => new RuleCondition
                {
                    Field = c.Field,
                    Test = c.Test,
                    Values = c.Values.Count > 0 ? [.. c.Values] : [],
                    Value = c.Value,
                }),
            }
            : null,
    };
    public static ShelfData Deserialize(byte[] bytes)
    {
        var data = JsonSerializer.Deserialize<ShelfData>(bytes, Options) ?? new();
        data.Clips = [.. (data.Clips ?? []).Where(clip => clip is not null && (clip.Kind == ClipKind.Image || clip.Text.Length > 0))];
        data.Files = [.. (data.Files ?? []).Where(file => file is not null && file.Path.Length > 0)];
        data.ClipCategories = [.. (data.ClipCategories ?? []).Where(category => category is not null)];
        data.FileCategories = [.. (data.FileCategories ?? []).Where(category => category is not null && category.Id != Favorites)];
        data.RecentEmoji = [.. (data.RecentEmoji ?? []).Where(text => !string.IsNullOrEmpty(text)).Distinct().Take(PickerCatalog.RecentKept)];
        data.RecentSymbols = [.. (data.RecentSymbols ?? []).Where(text => !string.IsNullOrEmpty(text)).Distinct().Take(PickerCatalog.RecentKept)];
        foreach (var category in data.ClipCategories.Concat(data.FileCategories))
            if (category.Rule is { } rule) rule.Conditions = [.. (rule.Conditions ?? []).Where(condition => condition is not null)];
        data.ClipCategories.RemoveAll(category => category.Id == Favorites);
        data.ClipCategories.Insert(0, new ShelfCategory { Id = Favorites, Name = "常用" });
        var clips = data.ClipCategories.Select(category => category.Id).ToHashSet();
        foreach (var clip in data.Clips) clip.Categories = [.. (clip.Categories ?? []).Where(clips.Contains).Distinct()];
        foreach (var clip in data.Clips) if (clip.Manual && clip.Categories.Count == 0) clip.Categories.Add(Favorites);
        var files = data.FileCategories.Select(category => category.Id).ToHashSet();
        foreach (var file in data.Files) file.Categories = [.. (file.Categories ?? []).Where(files.Contains).Distinct()];
        return data;
    }
}

public enum TransferDragOut { Copy, Move }

public enum HistoryLength { Day, Week, Month }

public static class Shelf
{
    public const int MaxText = 1_000_000;

    public static ClipKind Classify(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return ClipKind.Text;
        if (!trimmed.Contains('\n') && trimmed.Length <= 2048 && IsLink(trimmed)) return ClipKind.Link;
        if (!trimmed.Contains('\n') && TryColor(trimmed, out _)) return ClipKind.Color;
        return LooksLikeCode(trimmed) ? ClipKind.Code : ClipKind.Text;
    }

    public static bool IsLink(string text)
        => !text.Any(char.IsWhiteSpace) && Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.Host.Length > 0;

    public static (string Host, string Path) SplitLink(string text)
    {
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri)) return (text, "");
        string host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        if (!uri.IsDefaultPort) host += ":" + uri.Port;
        string rest = uri.PathAndQuery == "/" ? "" : uri.PathAndQuery;
        return (host, rest + uri.Fragment);
    }

    private static readonly Regex CodeLine = new(@"^\s*(using |import |from \S+ import|def |class |public |private |internal |static |function |const |let |var |return |if\s*\(|for\s*\(|while\s*\(|#include|package |fn |func |<\w+[ >/]|\}|\{|//|/\*|#!)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    public static bool LooksLikeCode(string text)
    {
        try
        {
            var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Trim().Length > 0).Take(200).ToList();
            if (lines.Count == 0) return false;
            int coded = lines.Count(line => CodeLine.IsMatch(line) || line.TrimEnd().EndsWith(';') || line.TrimEnd().EndsWith('{') || line.TrimEnd().EndsWith('}'));
            if (lines.Count >= 2) return coded * 2 >= lines.Count;
            string one = lines[0].Trim();
            return one.Length > 8 && one.EndsWith(';') && (one.Contains('(') || one.Contains('=')) || CodeLine.IsMatch(one) && (one.Contains('(') || one.Contains('{') || one.Contains('='));
        }
        catch (RegexMatchTimeoutException) { return false; }
    }

    private static readonly Regex Hex = new(@"^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.CultureInvariant);
    private static readonly Regex Rgb = new(@"^rgba?\(\s*(\d{1,3})\s*[, ]\s*(\d{1,3})\s*[, ]\s*(\d{1,3})\s*(?:[,/]\s*[\d.]+%?\s*)?\)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    public static bool TryColor(string text, out (byte R, byte G, byte B) color)
    {
        color = default;
        text = text.Trim();
        if (Hex.Match(text) is { Success: true } hex)
        {
            string digits = hex.Groups[1].Value;
            if (digits.Length == 3) digits = string.Concat(digits.Select(c => $"{c}{c}"));
            if (digits.Length == 8) digits = digits[2..];
            color = (Convert.ToByte(digits[..2], 16), Convert.ToByte(digits[2..4], 16), Convert.ToByte(digits[4..], 16));
            return true;
        }
        if (Rgb.Match(text) is { Success: true } rgb)
        {
            var parts = new[] { 1, 2, 3 }.Select(i => int.Parse(rgb.Groups[i].Value, CultureInfo.InvariantCulture)).ToArray();
            if (parts.Any(part => part > 255)) return false;
            color = ((byte)parts[0], (byte)parts[1], (byte)parts[2]);
            return true;
        }
        return false;
    }

    public static (string Hex, string Rgb, string Hsl) ColorForms((byte R, byte G, byte B) c)
    {
        double r = c.R / 255d, g = c.G / 255d, b = c.B / 255d, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, h = 0, s = 0;
        if (max != min)
        {
            double d = max - min;
            s = l > .5 ? d / (2 - max - min) : d / (max + min);
            h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            h *= 60;
        }
        return ($"#{c.R:X2}{c.G:X2}{c.B:X2}", $"rgb({c.R}, {c.G}, {c.B})",
            string.Create(CultureInfo.InvariantCulture, $"hsl({Math.Round(h)}, {Math.Round(s * 100)}%, {Math.Round(l * 100)}%)"));
    }

    public static (string First, int More) FirstLine(string text)
    {
        var body = text.AsSpan().Trim();
        int end = body.IndexOf('\n');
        if (end < 0) return (text.Trim().Replace('\t', ' '), 0);
        return (body[..end].TrimEnd().ToString().Replace('\t', ' '), body.Count('\n'));
    }

    public static int LineCount(string text) => text.Length == 0 ? 0 : text.Count(c => c == '\n') + 1;

    public static string Shown(string text, double width, double size, int lines = 1)
    {
        if (!(width > 0) || !(size > 0) || !double.IsFinite(width)) return text;
        double perLine = Math.Ceiling(width / (size * NarrowestLetter)) + 1;
        double room = perLine * (Math.Max(1, lines) + 1);
        if (text.Length <= room) return text;
        int end = (int)room;
        if (char.IsHighSurrogate(text[end - 1])) end--;
        return text[..end];
    }
    private const double NarrowestLetter = .15;

    public static string Count(string text)
    {
        var span = text.AsSpan().Trim();
        int characters = 0, lines = span.IsEmpty ? 0 : 1;
        for (int i = 0; i < span.Length;)
        {
            char c = span[i];
            if (c == '\n') { lines++; i++; continue; }
            if (c == '\r' && i + 1 < span.Length && span[i + 1] == '\n') { lines++; i += 2; continue; }
            int step = StringInfo.GetNextTextElementLength(span[i..]);
            characters++;
            i += step > 0 ? step : 1;
        }
        string count = Loc.T($"{characters} 字", characters == 1 ? "1 char" : $"{characters} chars");
        return lines > 1 ? count + Loc.S("shelf.lines", lines) : count;
    }

    public static (string Stem, string Extension) SplitName(string name)
    {
        string extension = Path.GetExtension(name);
        if (extension.Length is < 2 or > 5 || extension.Length == name.Length) extension = "";
        return (name[..^extension.Length], extension);
    }

    public sealed record TileLines(string First, string Second, string Extension, bool Two)
    {
        public bool Cut => First.EndsWith('…') || Second.EndsWith('…');
    }
    public static TileLines TileName(string name, double width, int lines, Func<string, double> measure)
    {
        var (stem, extension) = SplitName(name);
        if (measure(name) <= width) return new(stem, "", extension, false);
        string Fit(string text, double room, string tail)
        {
            int low = 1, high = text.Length;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (measure(text[..middle] + tail) <= room) low = middle; else high = middle - 1;
            }
            if (low < text.Length && char.IsLowSurrogate(text[low])) low = Math.Max(1, low - 1);
            return text[..Math.Min(low, text.Length)];
        }
        string Cut(string text, double room) => text.Length == 0 ? "" : Fit(text, room, "…").TrimEnd() + "…";
        if (lines < 2 || stem.Length == 0) return new(Cut(stem, width - measure(extension)), "", extension, false);
        string first = Fit(stem, width, "");
        if (first.Length == stem.Length) return new(stem, "", extension, true);
        static bool Word(char c) => c < 0x2E80 && !char.IsWhiteSpace(c);
        if (Word(first[^1]) && Word(stem[first.Length]) && first.LastIndexOf(' ') is var space && space >= first.Length / 2) first = first[..(space + 1)];
        string rest = stem[first.Length..].TrimStart();
        if (measure(rest + extension) <= width) return new(first.TrimEnd(), rest, extension, true);
        return new(first.TrimEnd(), Cut(rest, width - measure(extension)), extension, true);
    }

    public static readonly TimeSpan PictureRepeat = TimeSpan.FromSeconds(5);
    public static ClipEntry? RecentPicture(ShelfData data, int width, int height, DateTimeOffset now) =>
        data.Clips.FirstOrDefault() is { Kind: ClipKind.Image } top && top.PixelWidth == width && top.PixelHeight == height
        && now - top.Copied is var age && age >= TimeSpan.Zero && age <= PictureRepeat ? top : null;

    public static ClipEntry Add(ShelfData data, ClipEntry entry)
    {
        if (entry.Kind != ClipKind.Image)
        {
            var same = data.Clips.FirstOrDefault(clip => clip.Kind != ClipKind.Image && clip.Text == entry.Text);
            if (same is not null)
            {
                data.Clips.Remove(same);
                same.Copied = entry.Copied; same.Kind = entry.Kind;
                if (entry.Source.Length > 0) same.Source = entry.Source;
                data.Clips.Insert(0, same);
                return same;
            }
        }
        data.Clips.Insert(0, entry);
        return entry;
    }

    public static List<TransferFile> ClearableFiles(ShelfData data, Guid? category)
        => data.Files.Where(file => category is not { } id || file.Categories.Contains(id)).ToList();
    public static List<TransferFile> ClearFiles(ShelfData data, Guid? category) => Clear(ClearableFiles(data, category), category, file => file.Categories);

    public static void Recopied(ShelfData data, ClipEntry entry, DateTimeOffset now)
    {
        if (!data.Clips.Remove(entry)) return;
        entry.Copied = now;
        data.Clips.Insert(0, entry);
    }

    public static List<ClipEntry> History(ShelfData data) => data.Clips.Where(clip => !data.Kept(clip)).ToList();

    public static List<(ClipEntry Clip, string Html, string Rtf)> TakeRich(ShelfData data)
    {
        var taken = new List<(ClipEntry, string, string)>();
        foreach (var clip in data.Clips)
        {
            if (clip.SavedHtml is null && clip.SavedRtf is null) continue;
            if ((clip.SavedHtml ?? "").Length > 0 || (clip.SavedRtf ?? "").Length > 0) taken.Add((clip, clip.SavedHtml ?? "", clip.SavedRtf ?? ""));
            clip.SavedHtml = null; clip.SavedRtf = null;
        }
        return taken;
    }

    public static DateTimeOffset KeptSince(HistoryLength length, DateTimeOffset now)
        => now.AddDays(length switch { HistoryLength.Day => -1, HistoryLength.Week => -7, _ => -30 });
    public static List<ClipEntry> Expired(ShelfData data, HistoryLength length, DateTimeOffset now)
    {
        var since = KeptSince(length, now);
        return data.Clips.Where(clip => clip.Copied < since && !data.Kept(clip)).ToList();
    }

    public static List<ClipEntry> Clearable(ShelfData data, Guid? category) => category switch
    {
        null => History(data),
        { } id when id == ShelfData.Favorites => [],
        { } id => data.Clips.Where(clip => clip.Categories.Contains(id)).ToList()
    };
    public static List<ClipEntry> Clear(ShelfData data, Guid? category) => Clear(Clearable(data, category), category, clip => clip.Categories);
    private static List<T> Clear<T>(List<T> reached, Guid? category, Func<T, List<Guid>> categories)
    {
        if (category is not { } id) return reached;
        var gone = reached.Where(item => categories(item).All(other => other == id)).ToList();
        foreach (var item in reached) categories(item).Remove(id);
        return gone;
    }

    public static void SetCategory(IEnumerable<List<Guid>> categories, Guid id, bool add)
    {
        foreach (var list in categories)
            if (!add) list.Remove(id);
            else if (!list.Contains(id)) list.Add(id);
    }

    public static Guid? First(List<Guid> categories) => categories.Count > 0 ? categories[0] : null;
    public static void AddLegacy(List<Guid> categories, Guid? id)
    {
        if (id is { } known && !categories.Contains(known)) categories.Insert(0, known);
    }

    public static List<TransferFile> AddFiles(ShelfData data, IEnumerable<string> paths, Guid? category, DateTimeOffset now)
    {
        var added = new List<TransferFile>();
        var list = paths.Where(path => !string.IsNullOrWhiteSpace(path)).Select(path => path.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var existing = data.Files.FirstOrDefault(file => string.Equals(file.Path, list[i], StringComparison.OrdinalIgnoreCase));
            if (existing is not null) data.Files.Remove(existing);
            var file = existing ?? new TransferFile { Path = list[i] };
            file.Added = now;
            if (category is { } id && !file.Categories.Contains(id)) file.Categories.Add(id);
            data.Files.Insert(0, file);
            added.Add(file);
        }
        return added;
    }

    public static string CategoryName(ShelfCategory category) => category.Id == ShelfData.Favorites ? Loc.S("common.favorites") : category.Name;

    public static ShelfCategory AddCategory(ShelfData data, ShelfSide side, string name, IReadOnlyList<string> colors)
    {
        var categories = data.Categories(side);
        int own = data.OwnCategories(side).Count();
        var category = new ShelfCategory { Name = name, Color = colors.Count > 0 ? colors[own % colors.Count] : "#9CB9FF", Keep = false };
        categories.Add(category);
        return category;
    }

    public static void Reorder(ShelfData data, ShelfSide side, IReadOnlyList<Guid> order)
    {
        var categories = data.Categories(side);
        var rank = new Dictionary<Guid, int>();
        for (int i = 0; i < order.Count; i++) rank.TryAdd(order[i], i);
        var sorted = categories.Where(category => category.Id != ShelfData.Favorites)
            .OrderBy(category => rank.TryGetValue(category.Id, out int at) ? at : int.MaxValue).ToList();
        categories.RemoveAll(category => category.Id != ShelfData.Favorites);
        categories.AddRange(sorted);
    }

    public static ClipEntry AddPhrase(ShelfData data, string text, DateTimeOffset now)
    {
        var phrase = new ClipEntry { Kind = Classify(text), Text = text, Manual = true, Copied = now, Categories = [ShelfData.Favorites] };
        data.Clips.Insert(0, phrase);
        return phrase;
    }

    public static void DeleteCategory(ShelfData data, ShelfSide side, Guid id)
    {
        if (id == ShelfData.Favorites) return;
        data.Categories(side).RemoveAll(category => category.Id == id);
        if (side == ShelfSide.Clipboard) foreach (var clip in data.Clips) clip.Categories.Remove(id);
        else foreach (var file in data.Files) file.Categories.Remove(id);
    }

    public static bool Matches(string text, string query) => query.Trim().Length > 0 && text.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase);
    public static bool Matches(ClipEntry clip, string query) => clip.Kind != ClipKind.Image && Matches(clip.Text, query) || Matches(clip.Note, query);

    public const int MaxNote = 100;
    public static string CleanNote(string? note)
    {
        if (string.IsNullOrWhiteSpace(note)) return "";
        var line = string.Join(' ', note.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return Cut(line, MaxNote).Trim();
    }
    public static string Cut(string text, int length)
    {
        if (text.Length <= length) return text;
        int end = length;
        if (end > 0 && char.IsHighSurrogate(text[end - 1])) end--;
        return text[..end];
    }

    public static IEnumerable<(int Start, int Length)> MatchesIn(string line, string query)
    {
        query = query.Trim();
        if (query.Length == 0) yield break;
        int at = 0;
        while (at < line.Length && (at = line.IndexOf(query, at, StringComparison.CurrentCultureIgnoreCase)) >= 0) { yield return (at, query.Length); at += query.Length; }
    }

    public static string Size(long bytes)
    {
        if (bytes < 1024) return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");
        string[] units = ["KB", "MB", "GB", "TB"];
        double value = bytes; int unit = -1;
        do { value /= 1024; unit++; } while (value >= 1024 && unit < units.Length - 1);
        return (value < 10 ? value.ToString("0.#", CultureInfo.InvariantCulture) : value.ToString("0", CultureInfo.InvariantCulture)) + " " + units[unit];
    }

    public static string When(DateTimeOffset time, DateTimeOffset now)
    {
        var span = now - time;
        if (span < TimeSpan.FromMinutes(1)) return Loc.S("shelf.now");
        if (span < TimeSpan.FromHours(1)) return Loc.S("shelf.min", (int)span.TotalMinutes);
        var local = time.ToLocalTime(); var today = now.ToLocalTime().Date;
        if (local.Date == today) return local.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (local.Date == today.AddDays(-1)) return Loc.S("agendatext.yesterday");
        return local.Year == today.Year ? local.ToString(Loc.S("shelf.mmm_d"), CultureInfo.CurrentCulture) : local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
    public static string WhenExact(DateTimeOffset time, DateTimeOffset now)
    {
        string when = When(time, now);
        var local = time.ToLocalTime(); var today = now.ToLocalTime().Date;
        string clock = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (when == clock) return when;
        return now - time < TimeSpan.FromHours(1) || local.Year == today.Year ? when + " · " + clock : when;
    }
}

public sealed record ShelfLayout(ShelfTier Tier, double Side, double Gap, double Header, double Row, double Body, double Aux, double Title,
    double FileColumn, double ClipColumn, bool FileSize, bool FileDate, bool TwoLines, double Thumb, double ThumbHeight, double Icon, double DetailBody,
    bool Stacked = false, double Peek = 0, double Strip = 0, double StripOutset = 0, double StripGap = 0,
    ClipView ClipView = ClipView.Single, FileView FileView = FileView.Single, int FileColumns = 1, int ClipColumns = 1)
{
    private double Step(double compact, double standard, double spacious) => Tier switch { ShelfTier.Compact => compact, ShelfTier.Standard => standard, _ => spacious };
    public double TileIcon => Step(24, 32, 40);
    public double TileHeight => Step(60, 69, 88);
    public double TileMin => Step(56, 68, 76);
    public double TileAcross => Step(60, 72, 80);
    public double TileText => Step(10.5, 11, 12);
    public double TileLine => Step(14, 14, 16);
    public double TileTop => Step(4, 4, 6);
    public double TileGap => Step(2, 3, 5);
    public double TwoRow => Step(36, 44, 54);
    public double ThreeLine => Math.Round(Body * 1.45);
    public double ThreePad => Step(4, 5, 6);
    public double ThreeRow => 3 * ThreeLine + 2 * ThreePad;
    public double ThreeSide => Step(84, 96, 104);
    public double ThreeThumb => Step(36, 48, 60);
    public double BlockMin => Step(96, 104, 108);
    public double BlockGap => Step(5, 6, 8);
    public double BlockHeight => Step(56, 74, 100);
    public int BlockLines => (int)Step(2, 3, 4);
    public double BlockText => Step(11.5, 12, 12.5);
    public double BlockLine => Step(15, 15, 16.5);
    public double BlockPad => Step(6, 7, 9);
    public double BlockSide => Step(8, 9, 10);
    public double BlockFoot => Step(18, 20, 23);
    public static int TileColumns(double width, double least) => Math.Max(1, (int)Math.Floor(width / least));
    public static int BlockColumns(double width, double least, double gap) => Math.Max(1, (int)Math.Floor((width + gap) / (least + gap)));

    public const double DefaultShare = 40, MinShare = 20, MaxShare = 80;
    public const double MinFile = 170, MinClip = 180;
    public const double ColumnFile = 104, ColumnShare = 8;
    public static double LeastFile(FileView view) => view == FileView.Column ? ColumnFile : MinFile;
    public static double LeastShare(FileView view) => view == FileView.Column ? ColumnShare : MinShare;

    public static ShelfLayout For(double width, double height, double share = DefaultShare, bool stacked = false, ShelfShown shown = ShelfShown.Both,
        ClipView clipView = ClipView.Single, FileView fileView = FileView.Single)
    {
        stacked &= shown == ShelfShown.Both;
        var tier = height < 180 ? ShelfTier.Compact : height < 280 ? ShelfTier.Standard : ShelfTier.Spacious;
        var (side, gap, header, row, body, aux, title) = tier switch
        {
            ShelfTier.Compact => (14d, 24d, 26d, 22d, 11.5, 10.5, 12d),
            ShelfTier.Standard => (20d, 32d, 30d, 26d, 12.5, 11d, 13d),
            _ => (24d, 40d, 32d, 30d, 13d, 11.5, 13d)
        };
        var (strip, stripOutset, stripGap) = tier switch
        {
            ShelfTier.Compact => (32d, 6d, 10d),
            ShelfTier.Standard => (36d, 8d, 12d),
            _ => (40d, 8d, 14d)
        };
        double peek = (strip - stripOutset) + 2 * stripGap + 1;
        double files, clips;
        if (stacked)
            files = clips = Math.Max(0, width - 2 * side - peek);
        else if (shown != ShelfShown.Both)
        {
            double whole = Math.Max(0, width - 2 * side);
            files = shown == ShelfShown.Files ? whole : 0; clips = shown == ShelfShown.Clipboard ? whole : 0;
        }
        else
        {
            double inner = Math.Max(0, width - 2 * side - gap);
            files = FileWidth(inner, share, fileView); clips = Math.Max(0, inner - files);
        }
        bool spacious = tier == ShelfTier.Spacious;
        var layout = new ShelfLayout(tier, side, gap, header, row, body, aux, title, files, clips, files > 0, spacious && files >= 300, spacious,
            spacious ? 48 : 34, spacious ? 30 : Math.Max(14, row - 8), spacious ? 18 : 16, DetailText,
            stacked, stacked ? peek : 0, stacked ? strip : 0, stacked ? stripOutset : 0, stacked ? stripGap : 0, clipView, fileView);
        return layout with
        {
            FileColumns = fileView == FileView.Grid ? TileColumns(files, layout.TileMin) : 1,
            ClipColumns = clipView == ClipView.Blocks ? BlockColumns(clips, layout.BlockMin, layout.BlockGap) : 1
        };
    }
    public static double FileWidth(double inner, double share, FileView view = FileView.Single)
    {
        double want = Math.Round(inner * ClampShare(share, view) / 100);
        return Math.Max(LeastFile(view), Math.Min(want, inner - MinClip));
    }
    public static double ShareOf(double fileWidth, double inner, FileView view = FileView.Single) => inner <= 0 ? DefaultShare : ClampShare(Math.Round(fileWidth / inner * 100), view);
    public static double ClampShare(double share, FileView view = FileView.Single) => double.IsFinite(share) ? Math.Clamp(share, LeastShare(view), MaxShare) : DefaultShare;
    public const double DetailText = 13.5;
    public static bool DetailSide(double width) => width >= 560;
    public static double SearchWidth(double width) => Math.Round(Math.Clamp(width * .36, 180, 280));
}

public static class ShelfDeck
{
    public const double SwapSeconds = .28, FadeSeconds = .16;
    public static (double LeftDivider, double RightDivider) Dividers(double innerWidth, double strip, double stripOutset, double stripGap)
    {
        double left = Math.Max(0, strip - stripOutset + stripGap);
        double right = Math.Max(left, innerWidth - left - 1);
        return (left, right);
    }
    public static (bool Icon, bool Count) StripParts(double height, double padding, double gap, double icon, double name, double count)
    {
        double room = height - padding;
        if (icon + gap + name + gap + count <= room) return (true, true);
        return (icon + gap + name <= room, false);
    }
}

public enum ShelfArrangement { Split, Stacked }

public enum ShelfShown { Both, Clipboard, Files }

public enum ShelfTier { Compact, Standard, Spacious }

public enum ClipView { Single, Three, Blocks }

public enum FileView { Single, Two, Grid, Row, Column }
