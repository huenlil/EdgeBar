using System.Runtime.CompilerServices;

namespace EdgeBar.Core.Notices;

public enum CodeMask { Off, Dots, Spoken }

public sealed class NoticeWords
{
    private readonly (int Start, int Length)[] _titleSpans, _bodySpans;
    private readonly string _rawTitle, _rawBody;

    internal NoticeWords(string title, string body, string maskedTitle, string maskedBody, (int, int)[] titleSpans, (int, int)[] bodySpans, VerificationCodeHit? hit)
    {
        _rawTitle = title; _rawBody = body; Title = maskedTitle; Body = maskedBody; _titleSpans = titleSpans; _bodySpans = bodySpans; Hit = hit;
    }

    public string Title { get; }
    public string Body { get; }
    public VerificationCodeHit? Hit { get; }
    public bool HasCode => Hit is not null;
    public string SpokenTitle => Spoken(_rawTitle, _titleSpans);
    public string SpokenBody => Spoken(_rawBody, _bodySpans);

    private static string Spoken(string text, (int Start, int Length)[] spans)
    {
        if (spans.Length == 0) return text;
        string hidden = Loc.S("noticecodes.verification_code_hidden");
        var result = new System.Text.StringBuilder();
        int at = 0;
        foreach (var (start, length) in spans.OrderBy(span => span.Start))
        {
            if (start < at) continue;
            result.Append(text, at, start - at).Append(hidden);
            at = start + length;
        }
        return result.Append(text, at, text.Length - at).ToString();
    }
}

public static class NoticeCodes
{
    private const int Rounds = 4;

    private sealed record Entry(string Title, string Body, NoticeWords Words);

    private static readonly ConditionalWeakTable<Notice, Entry> Cache = new();

    public static NoticeWords Words(Notice notice, bool on)
    {
        if (!on) return Plain(notice.Title, notice.Body);
        if (Cache.TryGetValue(notice, out var entry) && ReferenceEquals(entry.Title, notice.Title) && ReferenceEquals(entry.Body, notice.Body)) return entry.Words;
        var words = Words(notice.Title, notice.Body);
        Cache.AddOrUpdate(notice, new Entry(notice.Title, notice.Body, words));
        return words;
    }

    public static VerificationCodeHit? Code(Notice notice, bool offered) => offered ? Words(notice, true).Hit : null;

    private static NoticeWords Plain(string title, string body) => new(title, body, title, body, [], [], null);

    public static NoticeWords Words(string? title, string? body)
    {
        title ??= ""; body ??= "";
        var first = VerificationCode.Find(title, body);
        if (first is null) return Plain(title, body);
        string maskedTitle = title, maskedBody = body;
        var titleSpans = new List<(int, int)>(); var bodySpans = new List<(int, int)>();
        var hit = first;
        for (int round = 0; round < Rounds && hit is not null; round++)
        {
            if (hit.InTitle) { maskedTitle = VerificationCode.Mask(maskedTitle, hit.Start, hit.Length); titleSpans.Add((hit.Start, hit.Length)); }
            else { maskedBody = VerificationCode.Mask(maskedBody, hit.Start, hit.Length); bodySpans.Add((hit.Start, hit.Length)); }
            hit = VerificationCode.Find(maskedTitle, maskedBody);
        }
        maskedTitle = MaskLiteral(maskedTitle, first.Code, titleSpans);
        maskedBody = MaskLiteral(maskedBody, first.Code, bodySpans);
        return new(title, body, maskedTitle, maskedBody, [.. titleSpans], [.. bodySpans], first);
    }

    private static string MaskLiteral(string text, string code, List<(int, int)> spans)
    {
        char[]? letters = null;
        int found = 0;
        for (int at = text.IndexOf(code, StringComparison.Ordinal); at >= 0 && found < 16; at = text.IndexOf(code, at + code.Length, StringComparison.Ordinal))
        {
            bool alone = (at == 0 || !char.IsAsciiLetterOrDigit(text[at - 1])) && (at + code.Length == text.Length || !char.IsAsciiLetterOrDigit(text[at + code.Length]));
            if (!alone) continue;
            letters ??= text.ToCharArray();
            Array.Fill(letters, '•', at, code.Length); spans.Add((at, code.Length)); found++;
        }
        return letters is null ? text : new string(letters);
    }

    public static Notice ForHistory(Notice notice, bool on)
    {
        if (!on) return notice;
        var words = Words(notice, true);
        if (!words.HasCode) return notice;
        var copy = notice.Copy();
        copy.Title = words.Title; copy.Body = words.Body;
        return copy;
    }
}
