namespace EdgeBar.Core.Notices;

public readonly record struct TextMark(int Start, int Length);

public sealed record NoticeHit(string Title, IReadOnlyList<TextMark> TitleMarks, string Preview, IReadOnlyList<TextMark> PreviewMarks);

public static class NoticeSearch
{
    private const int Lead = 6;
    public const string Ellipsis = "…", Separator = " · ";

    public static IReadOnlyList<string> Terms(string? query)
        => (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static (string Title, string Body, string App, string Context) Words(Notice notice, bool codesHidden)
    {
        var words = NoticeCodes.Words(notice, codesHidden);
        return (words.Title, words.Body, notice.AppName, notice.Context);
    }

    public static bool Matches(Notice notice, IReadOnlyList<string> terms, bool codesHidden)
    {
        if (terms.Count == 0) return true;
        var (title, body, app, context) = Words(notice, codesHidden);
        return Matches(title, body, app, context, terms);
    }

    public static bool Matches(string title, string body, string app, string context, IReadOnlyList<string> terms)
        => terms.All(term => Has(title, term) || Has(body, term) || Has(app, term) || Has(context, term));

    private static bool Has(string text, string term) => text.Contains(term, StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<TextMark> Marks(string text, IReadOnlyList<string> terms)
    {
        var found = new List<(int Start, int End)>();
        foreach (var term in terms)
            for (int at = text.IndexOf(term, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(term, at + term.Length, StringComparison.OrdinalIgnoreCase))
                found.Add((at, at + term.Length));
        found.Sort((a, b) => a.Start.CompareTo(b.Start));
        var marks = new List<TextMark>();
        int start = -1, end = -1;
        foreach (var (s, e) in found)
        {
            if (s <= end) { end = Math.Max(end, e); continue; }
            if (start >= 0) marks.Add(new TextMark(start, end - start));
            (start, end) = (s, e);
        }
        if (start >= 0) marks.Add(new TextMark(start, end - start));
        return marks;
    }

    public static string Flat(string body) => string.Join(' ', body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static NoticeHit Hit(string title, string body, string app, string context, IReadOnlyList<string> terms, Func<string, bool> fits, int max = 160)
    {
        string shownTitle = title.Length > 0 ? title : app;
        string text;
        if (body.Length == 0) text = app;
        else
        {
            string first = NoticeText.Summary(body), flat = Flat(body);
            var marks = Marks(flat, terms);
            if (marks.Count == 0) text = first;
            else
            {
                var mark = marks[0];
                int end = mark.Start + mark.Length;
                if (end <= first.Length && fits(first[..end])) text = first;
                else if (fits(flat[..end])) text = flat;
                else text = Ellipsis + flat[Start(flat, mark.Start)..];
            }
        }
        var names = new List<string>();
        if (body.Length > 0 || app.Length == 0)
        {
            var unseen = terms.Where(term => !Has(shownTitle, term) && !Has(body, term)).ToList();
            if (unseen.Any(term => Has(app, term))) names.Add(app);
            if (context.Length > 0 && !string.Equals(context, app, StringComparison.Ordinal) && unseen.Any(term => Has(context, term))) names.Add(context);
        }
        string preview = names.Count > 0 ? string.Join(Separator, names) + Separator + text : text;
        if (preview.Length > max) preview = preview[..(char.IsHighSurrogate(preview[max - 1]) ? max - 1 : max)];
        return new NoticeHit(shownTitle, Marks(shownTitle, terms), preview, Marks(preview, terms));
    }

    private static int Start(string flat, int match)
    {
        int start = Math.Max(0, match - Lead);
        while (start > 0 && start < match && Word(flat[start - 1]) && Word(flat[start])) start++;
        while (start < match && (char.IsWhiteSpace(flat[start]) || char.IsLowSurrogate(flat[start]) || char.IsPunctuation(flat[start]))) start++;
        return start;
    }

    private static bool Word(char c) => char.IsAsciiLetterOrDigit(c);

    public static ThemeColor MarkFill(PanelPalette palette)
    {
        var accent = palette["accent"].WithAlpha(255);
        var text = palette["textPrimary"];
        var grounds = palette.SurfaceStops.Concat(new[] { "hover", "fillSelected", "pressed" }.Select(key => palette[key].Over(palette.Surface))).ToList();
        for (int alpha = MarkAlpha; alpha > MarkFloor; alpha -= 4)
        {
            var fill = accent.WithAlpha((byte)alpha);
            if (grounds.All(ground => ThemeColor.Contrast(text, fill.Over(ground)) >= PanelThemes.TextContrast - .005)) return fill;
        }
        return accent.WithAlpha(MarkFloor);
    }

    public const byte MarkAlpha = 107, MarkFloor = 36;
}
