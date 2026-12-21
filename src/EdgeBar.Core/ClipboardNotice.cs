using System.Globalization;
using System.Text;
using EdgeBar.Core.Notices;

namespace EdgeBar.Core;

public static class ClipboardNotice
{
    public static readonly string AppKey = NoticeKeys.Internal("clipboard");
    public const string CopyReplaceKey = "copy";
    public const string IconRef = "glyph:clipboard";
    public const int MaxLength = 120;
    private const int ScanBudget = 1024, MaxElementLength = 256;

    public static string Summarize(string? text, int maximum = MaxLength)
    {
        if (string.IsNullOrEmpty(text)) return "";
        maximum = Math.Max(1, maximum);
        var result = new StringBuilder();
        int start = 0;
        while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
        var elements = StringInfo.GetTextElementEnumerator(text, start);
        int scanned = 0, shown = 0;
        bool space = false;
        while (elements.MoveNext())
        {
            if (++scanned > ScanBudget) { result.Append('…'); break; }
            string element = elements.GetTextElement();
            if (element.Length > MaxElementLength) { result.Append('…'); break; }
            if (string.IsNullOrWhiteSpace(element)) { space = result.Length > 0; continue; }
            var category = CharUnicodeInfo.GetUnicodeCategory(element, 0);
            if (category is UnicodeCategory.Control or UnicodeCategory.Format) continue;
            if (shown + (space ? 1 : 0) >= maximum) { result.Append('…'); break; }
            if (space) { result.Append(' '); shown++; space = false; }
            result.Append(element); shown++;
        }
        return result.ToString();
    }

    public static string Body(ClipEntry entry)
        => entry.Kind == ClipKind.Image
            ? Loc.S("clipboardnotice.image", entry.PixelWidth, entry.PixelHeight)
            : Summarize(entry.Text);

    public static NoticeInput Input(ClipEntry entry, DateTimeOffset now) => new()
    {
        Origin = NoticeOrigin.Internal,
        AppKey = AppKey,
        AppName = Loc.S("common.clipboard"),
        InstanceKey = $"clipboard:copy:{entry.Id:N}:{now.ToUnixTimeMilliseconds()}",
        ReplaceKey = CopyReplaceKey,
        IconRef = IconRef,
        HideIcon = true,
        Title = Loc.S("common.copied"),
        Body = Body(entry),
        Category = NoticeCategory.Info,
        Level = NoticeLevel.Plain,
        CreatedAt = now,
        Unlisted = true
    };
}
