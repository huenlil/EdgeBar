using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace EdgeBar.Core;

public enum RuleMatch { Any, All }
public enum RuleField { Kind, Text, Site, Source, FileType, Extension, FileName, Folder }
public enum RuleTest { Contains, StartsWith, EndsWith, Format, Regex }
public enum TextFormat { Email, Phone, Path, IpAddress, Number, Commit }
public enum FileKind { Folder, Image, Document, Spreadsheet, Presentation, Pdf, Archive, Installer, Video, Audio, Code }

public sealed class ShelfRule
{
    public RuleMatch Match { get; set; } = RuleMatch.Any;
    public List<RuleCondition> Conditions { get; set; } = [];
}

public sealed class RuleCondition
{
    public RuleField Field { get; set; }
    public RuleTest Test { get; set; }
    public List<string> Values { get; set; } = [];
    public string Value { get; set; } = "";
}

public static class ShelfRules
{
    public static readonly RuleField[] ClipFields = [RuleField.Kind, RuleField.Text, RuleField.Site, RuleField.Source];
    public static readonly RuleField[] FileFields = [RuleField.FileType, RuleField.Extension, RuleField.FileName, RuleField.Folder];
    public static RuleField[] Fields(ShelfSide side) => side == ShelfSide.Clipboard ? ClipFields : FileFields;

    public static RuleCondition NewCondition(ShelfSide side) => new() { Field = side == ShelfSide.Clipboard ? RuleField.Kind : RuleField.FileType };

    public static bool Filled(RuleCondition condition) => condition.Field is RuleField.Kind or RuleField.FileType
        ? condition.Values.Count > 0 : condition.Value.Trim().Length > 0;
    static IEnumerable<RuleCondition> Used(ShelfRule rule, ShelfSide side) => rule.Conditions.Where(c => Fields(side).Contains(c.Field) && Filled(c));

    public static bool Active(ShelfRule? rule, ShelfSide side) => rule is not null && Used(rule, side).Any() && Problem(rule, side) is null;

    public static string? Problem(RuleCondition condition)
    {
        if (condition.Field is not (RuleField.Text or RuleField.FileName) || condition.Test != RuleTest.Regex || condition.Value.Length == 0) return null;
        try { _ = Pattern(condition.Value); return null; }
        catch (RegexParseException error)
        {
            return error.Error switch
            {
                RegexParseError.InsufficientClosingParentheses => Loc.S("shelfrules.a_closing_parenthesis_is_missing"),
                RegexParseError.InsufficientOpeningParentheses => Loc.S("shelfrules.there_are_more_closing_parentheses_than"),
                RegexParseError.UnterminatedBracket => Loc.S("shelfrules.a_closing_bracket_is_missing"),
                RegexParseError.QuantifierAfterNothing => Loc.S("shelfrules.a_quantifier_has_nothing_before_it"),
                RegexParseError.UnescapedEndingBackslash => Loc.S("shelfrules.the_backslash_at_the_end_needs"),
                _ => Loc.S("shelfrules.there_is_a_mistake_at_character", error.Offset)
            };
        }
    }
    public static string? Problem(ShelfRule? rule, ShelfSide side) => rule is null ? null : Used(rule, side).Select(Problem).FirstOrDefault(problem => problem is not null);

    public static bool Matches(ShelfRule rule, ClipEntry clip) => Combine(rule, ShelfSide.Clipboard, condition => Test(condition, clip));
    public static bool Matches(ShelfRule rule, string path) => Combine(rule, ShelfSide.Files, condition => Test(condition, path));
    static bool Combine(ShelfRule rule, ShelfSide side, Func<RuleCondition, bool> test)
    {
        if (!Active(rule, side)) return false;
        var used = Used(rule, side);
        return rule.Match == RuleMatch.All ? used.All(test) : used.Any(test);
    }

    public static void Apply(ShelfData data, ClipEntry clip)
    {
        if (clip.Manual) return;
        foreach (var category in data.OwnCategories(ShelfSide.Clipboard))
            if (category.Rule is { } rule && !clip.Categories.Contains(category.Id) && Matches(rule, clip)) clip.Categories.Add(category.Id);
    }
    public static void Apply(ShelfData data, TransferFile file)
    {
        foreach (var category in data.FileCategories)
            if (category.Rule is { } rule && !file.Categories.Contains(category.Id) && Matches(rule, file.Path)) file.Categories.Add(category.Id);
    }
    public static List<ClipEntry> Outside(ShelfData data, ShelfCategory category) => category.Rule is { } rule
        ? data.Clips.Where(clip => !clip.Manual && !clip.Categories.Contains(category.Id) && Matches(rule, clip)).ToList() : [];
    public static List<TransferFile> OutsideFiles(ShelfData data, ShelfCategory category) => category.Rule is { } rule
        ? data.Files.Where(file => !file.Categories.Contains(category.Id) && Matches(rule, file.Path)).ToList() : [];

    static bool Test(RuleCondition condition, ClipEntry clip) => condition.Field switch
    {
        RuleField.Kind => condition.Values.Contains(ClipContent.Of(clip).ToString()),
        RuleField.Text => clip.Kind != ClipKind.Image && TestText(condition, clip.Text),
        RuleField.Site => clip.Kind == ClipKind.Link && Uri.TryCreate(clip.Text.Trim(), UriKind.Absolute, out var uri) && Items(condition.Value).Any(site => OnSite(uri.Host, site)),
        RuleField.Source => ClipboardExclusions.Excludes(Items(condition.Value), clip.Source),
        _ => false
    };
    static bool Test(RuleCondition condition, string path)
    {
        string name = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
        string extension = System.IO.Path.GetExtension(name).TrimStart('.');
        return condition.Field switch
        {
            RuleField.FileType => condition.Values.Any(value => Enum.TryParse<FileKind>(value, out var kind) && IsKind(path, extension, kind)),
            RuleField.Extension => extension.Length > 0 && Items(condition.Value).Any(item => string.Equals(item.TrimStart('.'), extension, StringComparison.OrdinalIgnoreCase)),
            RuleField.FileName => TestText(condition, name),
            RuleField.Folder => InFolder(path, condition.Value.Trim()),
            _ => false
        };
    }
    static bool TestText(RuleCondition condition, string text)
    {
        string value = condition.Value;
        return condition.Test switch
        {
            RuleTest.Contains => text.Contains(value, StringComparison.CurrentCultureIgnoreCase),
            RuleTest.StartsWith => text.TrimStart().StartsWith(value, StringComparison.CurrentCultureIgnoreCase),
            RuleTest.EndsWith => text.TrimEnd().EndsWith(value, StringComparison.CurrentCultureIgnoreCase),
            RuleTest.Format => Enum.TryParse<TextFormat>(value, out var format) && IsFormat(text.Trim(), format),
            RuleTest.Regex => Problem(condition) is null && Search(value, text),
            _ => false
        };
    }

    public static List<string> Items(string value) => [.. value.Split([',', '，', ';', '；', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(item => item.Trim())];

    static bool OnSite(string host, string site)
    {
        site = site.Trim().ToLowerInvariant();
        if (Uri.TryCreate(site.Contains("://") ? site : "https://" + site, UriKind.Absolute, out var typed)) site = typed.Host;
        if (site.StartsWith("www.", StringComparison.Ordinal)) site = site[4..];
        host = host.ToLowerInvariant();
        return site.Length > 0 && (host == site || host.EndsWith("." + site, StringComparison.Ordinal));
    }

    static bool InFolder(string path, string folder)
    {
        folder = folder.TrimEnd('\\', '/');
        return folder.Length > 0 && path.Length > folder.Length + 1 && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && path[folder.Length] is '\\' or '/';
    }

    static readonly Dictionary<string, Regex> Patterns = [];
    static Regex Pattern(string pattern)
    {
        lock (Patterns)
        {
            if (Patterns.TryGetValue(pattern, out var known)) return known;
            var regex = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
            if (Patterns.Count > 200) Patterns.Clear();
            return Patterns[pattern] = regex;
        }
    }
    static bool Search(string pattern, string text)
    {
        try { return Pattern(pattern).IsMatch(text); }
        catch (RegexMatchTimeoutException) { return false; }
    }

    static readonly Regex Email = new(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.CultureInvariant);
    static readonly Regex Phone = new(@"^(\+?86)?1[3-9]\d{9}$", RegexOptions.CultureInvariant);
    static readonly Regex WindowsPath = new(@"^([A-Za-z]:\\|\\\\[^\\\s]+\\)[^\r\n]*$", RegexOptions.CultureInvariant);
    static readonly Regex Ipv4 = new(@"^(\d{1,3}(\.\d{1,3}){3})(:\d{1,5})?$", RegexOptions.CultureInvariant);
    static readonly Regex Number = new(@"^[+-]?(\d{1,3}(,\d{3})+|\d+)(\.\d+)?$", RegexOptions.CultureInvariant);
    static readonly Regex Commit = new(@"^[0-9a-fA-F]{7,40}$", RegexOptions.CultureInvariant);
    public static bool IsFormat(string text, TextFormat format) => format switch
    {
        TextFormat.Email => Email.IsMatch(text),
        TextFormat.Phone => Phone.IsMatch(text.Replace(" ", "").Replace("-", "")),
        TextFormat.Path => WindowsPath.IsMatch(text),
        TextFormat.IpAddress => Ipv4.Match(text) is { Success: true } v4 ? IPAddress.TryParse(v4.Groups[1].Value, out _)
            : text.Contains(':') && IPEndPoint.TryParse(text, out var end) && end.Address.AddressFamily == AddressFamily.InterNetworkV6,
        TextFormat.Number => Number.IsMatch(text),
        TextFormat.Commit => Commit.IsMatch(text),
        _ => false
    };

    static readonly Dictionary<FileKind, string[]> Extensions = new()
    {
        [FileKind.Image] = ["jpg", "jpeg", "png", "gif", "bmp", "webp", "tif", "tiff", "heic", "heif", "avif", "svg", "ico", "psd"],
        [FileKind.Document] = ["doc", "docx", "odt", "rtf", "txt", "md", "pages", "wps"],
        [FileKind.Spreadsheet] = ["xls", "xlsx", "xlsm", "csv", "ods", "numbers", "et"],
        [FileKind.Presentation] = ["ppt", "pptx", "odp", "key", "dps"],
        [FileKind.Pdf] = ["pdf"],
        [FileKind.Archive] = ["zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "xz", "zst", "iso", "cab"],
        [FileKind.Installer] = ["exe", "msi", "msix", "msixbundle", "appx", "appxbundle"],
        [FileKind.Video] = ["mp4", "mkv", "mov", "avi", "wmv", "flv", "webm", "m4v"],
        [FileKind.Audio] = ["mp3", "flac", "wav", "aac", "m4a", "ogg", "opus", "wma", "ape"],
        [FileKind.Code] = ["cs", "js", "ts", "tsx", "jsx", "py", "java", "c", "cpp", "h", "hpp", "go", "rs", "rb", "php", "swift", "kt",
            "json", "xml", "yaml", "yml", "toml", "html", "css", "sql", "sh", "ps1", "bat"],
    };
    public static IReadOnlyList<string> ExtensionsOf(FileKind kind) => Extensions.TryGetValue(kind, out var list) ? list : [];
    static bool IsKind(string path, string extension, FileKind kind) => kind == FileKind.Folder
        ? Directory.Exists(path) : extension.Length > 0 && ExtensionsOf(kind).Contains(extension.ToLowerInvariant());

    public static string Name(RuleField field) => field switch
    {
        RuleField.Kind => Loc.S("shelfrules.kind"), RuleField.Text => Loc.S("settingsmusic.text"), RuleField.Site => Loc.S("shelfrules.link_site"),
        RuleField.Source => Loc.S("shelfrules.source_app"), RuleField.FileType => Loc.S("shelfrules.file_type"), RuleField.Extension => Loc.S("shelfrules.extension"),
        RuleField.FileName => Loc.S("shelfrules.file_name"), _ => Loc.S("shelfrules.folder")
    };
    public static string Name(RuleTest test) => test switch
    {
        RuleTest.Contains => Loc.S("shelfrules.contains"), RuleTest.StartsWith => Loc.S("shelfrules.starts_with"), RuleTest.EndsWith => Loc.S("shelfrules.ends_with"),
        RuleTest.Format => Loc.S("settingsshelfrules.is"), _ => Loc.S("shelfrules.matches_regex")
    };
    public static string Name(ContentKind kind) => kind switch
    {
        ContentKind.Emoji => Loc.S("mainwindow_shelfpicker.emoji"), ContentKind.Symbol => Loc.S("shelfrules.symbol"), ContentKind.Formula => Loc.S("shelfrules.formula"),
        ContentKind.Link => Loc.S("common.link"), ContentKind.Code => Loc.S("common.code"), ContentKind.Color => Loc.S("common.color"), ContentKind.Image => Loc.S("common.picture"), _ => Loc.S("settingsmusic.text")
    };
    public static string? Example(ContentKind kind) => kind switch
    {
        ContentKind.Text => Loc.S("shelfrules.not_emoji_symbols_or_formulas"),
        ContentKind.Emoji => "😀 👍 🎉",
        ContentKind.Symbol => "→ ★ ℃ ① ±",
        ContentKind.Formula => Loc.S("shelfrules.latex_mathml_a_b_c"),
        _ => null
    };
    public static string Name(TextFormat format) => format switch
    {
        TextFormat.Email => Loc.S("settingsmail.email_address"), TextFormat.Phone => Loc.S("shelfrules.mobile_number"), TextFormat.Path => Loc.S("shelfrules.file_path"),
        TextFormat.IpAddress => Loc.S("shelfrules.ip_address"), TextFormat.Number => Loc.S("shelfrules.number"), _ => Loc.S("shelfrules.git_commit")
    };
    public static string Example(TextFormat format) => format switch
    {
        TextFormat.Email => "name@example.com", TextFormat.Phone => "138 0013 8000", TextFormat.Path => @"D:\Projects\EdgeBar",
        TextFormat.IpAddress => "192.168.1.10:8080", TextFormat.Number => "1,280.50", _ => "5e43f0f"
    };
    public static string Name(FileKind kind) => kind switch
    {
        FileKind.Folder => Loc.S("shelfrules.folder_2"), FileKind.Image => Loc.S("shelfrules.image"), FileKind.Document => Loc.S("shelfrules.document"),
        FileKind.Spreadsheet => Loc.S("shelfrules.spreadsheet"), FileKind.Presentation => Loc.S("shelfrules.presentation"), FileKind.Pdf => "PDF",
        FileKind.Archive => Loc.S("shelfrules.archive"), FileKind.Installer => Loc.S("shelfrules.installer"), FileKind.Video => Loc.S("noticeglyphs.video"),
        FileKind.Audio => Loc.S("shelfrules.audio"), _ => Loc.S("common.code")
    };

    public static string Summary(ShelfRule rule, ShelfSide side)
    {
        var parts = Used(rule, side).Select(Describe).ToList();
        return string.Join(rule.Match == RuleMatch.All ? Loc.S("shelfrules.and") : Loc.S("shelfrules.or_2"), parts);
    }
    static string Describe(RuleCondition c)
    {
        string or = Loc.S("shelfrules.or");
        string Quote(string text) => Loc.S("shelfrules.text", text);
        string list = string.Join(Loc.S("common.text_4"), Items(c.Value));
        string Apps() => string.Join(Loc.S("common.text_4"), Items(c.Value).Select(ClipboardExclusions.ProcessName));
        return c.Field switch
        {
            RuleField.Kind => string.Join(or, c.Values.Select(v => Enum.TryParse<ContentKind>(v, out var k) ? Name(k) : v)),
            RuleField.FileType => string.Join(or, c.Values.Select(v => Enum.TryParse<FileKind>(v, out var k) ? Name(k) : v)),
            RuleField.Site => Loc.S("shelfrules.links_to", list),
            RuleField.Source => Loc.S("shelfrules.from", Apps()),
            RuleField.Extension => list,
            RuleField.Folder => Loc.S("shelfrules.in", c.Value.Trim()),
            _ when c.Test == RuleTest.Format => Enum.TryParse<TextFormat>(c.Value, out var f) ? Name(f) : c.Value,
            _ when c.Test == RuleTest.Regex => Loc.S("shelfrules.matches", Name(c.Field), c.Value),
            _ => Loc.T($"{Name(c.Field)}{Name(c.Test)}{Quote(c.Value)}", $"{Name(c.Field)} {Name(c.Test)} {Quote(c.Value)}")
        };
    }
}
