using System.Text;
using System.Text.RegularExpressions;

namespace EdgeBar.Core.Notices;

public sealed record VerificationCodeHit(string Code, bool InTitle, int Start, int Length, int Score)
{
    public string CopyText
    {
        get
        {
            string code = Code;
            int dash = code.IndexOf('-');
            if (dash is > 0 and <= 3 && code[..dash].All(char.IsAsciiLetterUpper) && code[(dash + 1)..].All(char.IsAsciiDigit)) code = code[(dash + 1)..];
            return code.All(c => c is >= '0' and <= '9' or ' ' or '-') ? new string(code.Where(c => c is >= '0' and <= '9').ToArray()) : code;
        }
    }
}

// Recognises a verification code in a notice's words, and masks it. Ported from the otp.rs of xiaotang-daozai (MIT, see
// pattern runs with a time limit over a text cut to what a notice may hold. Further rules follow what other
public static class VerificationCode
{
    public const int Threshold = 65;
    public const int MaxTitle = 512, MaxBody = 4000;

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(200);

    private static readonly Regex Strong = new(
        @"[验驗][证證][码碼]|校[验驗][码碼]|[确確][认認][码碼]|[动動][态態](?:密)?[码碼]|安全[码碼]|登[录錄入][码碼]|激活[码碼]|随机码|隨機碼|" +
        @"[认認][证證][码碼]|[识識]别[码碼]|識別碼|授[权權][码碼]|交易[码碼]|" +
        @"一次性(?:密[码碼]|口令)|(?:短信|[动動][态態])口令|(?:安全|[账帳][户戶]|[验驗][证證]|登[录錄]|id)\s*代[码碼]|otp\s*密[码碼]|" +
        @"\botp\b|\bpins?(?:\s+code)?\b|one[-\s]?time\s+(?:code|password|passcode)|captcha|verify\s*code|" +
        @"verification\s+code|security\s+code|auth(?:entication)?\s+code|(?:confirmation|log[-\s]?in|sign[-\s]?in|access|2fa|mfa)\s+code|" +
        @"passcode|\bcodes?\b|認証コード|確認コード|ワンタイムパス(?:コード|ワード)|パスコード|パスワード|(?:認証|確認|暗証)番号|인증\s*(?:번호|코드)|" +
        @"(?:bestätigungs|sicherheits|verifizierungs|aktivierungs|anmelde|einmal)code|einmalkennwort|c[oó]digo|codice|код|пароль|doğrulama\s+kodu|" +
        @"\bkod[a-ząćęłńóśźżu]*\b|koodi|contraseña|\bclave\b|\b[sş][iı]fre|\bparol[ia]?\b|\bhas[łl]o\b", Options, MatchTimeout);

    private static readonly Regex NotCode = new(
        @"\b(?:purchase|promo(?:tion(?:al)?)?|coupon|discount|voucher|gift|invite|invitation|referral|reference|ref|zip|postal|post|area|country|" +
        @"error|status|tracking|order|booking(?:\s+confirmation)?|reservation|product|source|qr|bar|redemption|redeem|tax|swift|bank)\s*codes?\b|" +
        @"邀请码|邀請碼|优惠码|優惠碼|兑换码|兌換碼|推荐码|推薦碼|取件码|取件碼|取餐码|取餐碼|提货码|提貨碼|券码|券碼|源代码|源代碼|错误码|錯誤碼|邮政编码|郵政編碼", Options, MatchTimeout);

    private static readonly Regex OriginBound = new(@"(?:^|\s)@[a-z0-9-]+(?:\.[a-z0-9-]+)+ #([a-z0-9]{3,12})", Options, MatchTimeout);

    private static readonly Regex BoundBefore = new(
        @"^\s*(?:[（(][^()（）\n]{0,12}[)）])?\s*(?:(?:for\s+[^\s,，。]{1,40}(?:\s+[^\s,，。]{1,20}){0,2}\s+)?(?:is|are|was|ist|lautet|es|est|è|é)\b|=|是|为|為|如下|は)?\s*[:：]?\s*[""'“‘「『\[【(（<]?\s*$", Options, MatchTimeout);
    private static readonly Regex BoundAfter = new(
        @"^[""'”’」』\]】)）>]?\s*(?:(?:[（(—–-]|(?:is|ist|est|es|è)\b|是|为|為|即)[^,，。.;；!！?？\n]{0,24}|[一-鿿]{1,6})?$", Options, MatchTimeout);
    private static readonly Regex LoneNumber = new(@"(?:^|[^a-z0-9])[0-9]+(?:[^a-z0-9]|$)", Options, MatchTimeout);

    private static readonly Regex VerbBefore = new(@"(?:\buse|\benter|\btype|\binput|输入|填写|填入)\s*[:：]?\s*[""'“‘「]?\s*$", Options, MatchTimeout);

    private static readonly Regex SenderTitle = new(@"^[\s+()（）-]*[0-9][0-9\s+()（）-]*$", Options, MatchTimeout);

    private static readonly Regex Context = new(
        @"[验驗][证證]|[认認][证證]|核[验驗]|登[录錄陆陸入]|密[码碼]|" +
        @"\bverif(?:y|ied|ication)\b|\bauthenticat(?:e|ion)\b|\bvalidat(?:e|ion)\b|\blog[-\s]?in\b|\bsign[-\s]?in\b|\bpass(?:word|code)\b|\bpasswort\b|" +
        @"\b2fa\b|\b(?:two|2)[-\s]?factor\b|\bone[-\s]?time\b", Options, MatchTimeout);
    private static readonly char[] SentenceEnds = ['。', '.', '!', '！', '?', '？'];

    private static readonly Regex Warning = new(
        @"[请請切][勿務](?:将|將|把)?.{0,8}?(?:泄露|洩露|透露|告知|告诉|告訴|转发|轉發|分享|提供给|提供給)|不要(?:将|將|把)?.{0,10}?(?:泄露|洩露|透露|告知|告诉|告訴|转发|轉發|分享)|" +
        @"\b(?:do\s+not|don'?t|never|not)\s+share\b|\bkeep\s+(?:it|this)\s+(?:secret|private|confidential)\b", Options, MatchTimeout);

    private static readonly Regex Contact = new(
        @"(?:\b(?:text|sms|call|dial|reply|fax)\b|发送|發送|回复|回覆|编辑短信|拨打|撥打|致电|致電)(?<gap>[^\d\n]{0,16})$|(?:\bfrom|来自|來自)\s*[:：]?\s*$", Options, MatchTimeout);

    private static readonly Regex Weak = new(
        @"登[录錄入陆陸]|[验驗][证證]|校[验驗]|身份|[确確][认認]|安全|" +
        @"sign[-\s]?in|log[-\s]?in|verify|verification|confirm|authenticate|authori[sz]e|approve|password|passwort|captcha", Options, MatchTimeout);

    private static readonly Regex Candidate = new(
        @"(?:[A-Za-z]{1,3}-)?(?:[0-9]{3,4}[- ][0-9]{3,4}|[0-9]{4}-[0-9]{4}|[0-9]{2}[- ][0-9]{2}[- ][0-9]{2}|[0-9](?: [0-9]){3,7}|[A-Za-z0-9]{3,4}-[A-Za-z0-9]{3,4}|[0-9]{4,8}|[A-Za-z0-9]{4,8})", Options, MatchTimeout);

    private static readonly string[] LabelWords =
    [
        "account id", "account number", "account no", "user id", "uid", "member", "room", "booking", "reservation", "reference", "ref", "call", "dial", "fax", "zip",
        "账号", "帐号", "賬號", "帳號", "账户号", "卡号", "卡號", "工号", "工號", "学号", "學號", "会员", "會員", "房间", "房間", "群号", "群號", "致电", "致電", "拨打", "撥打", "热线", "熱線", "客服"
    ];

    private static readonly Regex Clock = new(@"[0-9]{1,2}:[0-9]{2}", Options, MatchTimeout);

    private static readonly string[] OrderWords =
    [
        "订单", "单号", "快递", "运单", "物流", "包裹", "编号", "序号", "发票", "金额", "合计", "实付", "应付", "电话", "手机号", "会议号", "会议", "卡尾号", "尾号", "邮编", "sku",
        "訂單", "單號", "快遞", "運單", "編號", "序號", "發票", "金額", "合計", "實付", "應付", "電話", "手機號", "會議", "尾號", "郵編",
        "order", "track", "invoice", "amount", "phone", "meeting", "card ending"
    ];
    private static readonly string[] MoneyWords = ["¥", "￥", "$", "€", "元", "价格", "金额", "合计", "实付", "应付", "價格", "金額", "合計", "實付", "應付"];
    private static readonly string[] PromoWords = ["优惠", "折扣", "促销", "满减", "券", "红包", "coupon", "promo", "discount", "sale", "優惠", "促銷", "滿減", "紅包"];
    private static readonly string[] ExpireWords = ["有效", "过期", "失效", "expire", "valid", "minutes", "分钟", "小时内", "過期", "分鐘", "小時內"];
    private static readonly string[] IsWords = ["验证码是", "验证码为", "校验码是", "驗證碼是", "驗證碼為", "校驗碼是", "code is", "code:"];
    private static readonly char[] Quotes = ['"', '\'', '“', '”', '‘', '’', '「', '」', '`'];

    private static readonly HashSet<string> Prose = new(StringComparer.Ordinal)
    {
        "please", "verify", "confirm", "code", "your", "this", "that", "enter", "click", "continue",
        "account", "email", "password", "security", "valid", "invalid", "expired", "expires", "expire",
        "required", "secret", "secure", "private", "unique", "ready", "active", "inactive", "pending", "sent", "received",
        "request", "requested", "welcome", "thanks", "thank", "regards", "dear", "hello", "team",
        "support", "help", "here", "open", "login", "signin", "sign", "will", "soon", "sample", "example",
        "test", "token", "success", "failure", "correct", "check", "located", "below", "above",
        "copy", "paste", "next", "back", "cancel", "close", "submit", "resend", "retry", "start", "finish",
        "send", "reset", "refresh", "change", "update", "updated", "enabled", "disabled", "complete",
        "only", "none", "normal", "unknown", "missing", "allowed", "denied", "blocked",
        "google", "github", "openai", "apple", "amazon"
    };

    public static VerificationCodeHit? Find(string? title, string? body)
    {
        try { return Search(title, body); }
        catch (RegexMatchTimeoutException) { return null; }
    }

    private static VerificationCodeHit? Search(string? title, string? body)
    {
        title ??= ""; body ??= "";
        if (title.Length > MaxTitle) title = title[..MaxTitle];
        if (body.Length > MaxBody) body = body[..MaxBody];
        Normalize(title, out var subject, out var subjectMap);
        Normalize(body, out var rest, out var bodyMap);
        bool sender = SenderTitle.IsMatch(subject);
        subject = Blank(subject); rest = Blank(rest);
        string hay = subject + "\n" + rest;
        int subjectEnd = subject.Length + 1;

        if (OriginBound.Match(rest) is { Success: true } origin)
        {
            var group = origin.Groups[1];
            int at = subjectEnd + group.Index;
            return Hit(group.Value, Threshold, at, at + group.Length, subject.Length, subjectMap, bodyMap);
        }

        (int Score, int Position, bool InSubject, string Text, int Start, int End)? best = null;
        string? alphabetic = null; int alphabeticStart = 0, alphabeticEnd = 0;
        bool ambiguous = false;
        foreach (Match match in Candidate.Matches(hay))
        {
            int start = match.Index, end = match.Index + match.Length;
            if (sender && start < subjectEnd) continue;
            if (start > 0 && AsciiAlnum(hay[start - 1]) || end < hay.Length && AsciiAlnum(hay[end])) continue;
            if (start > 0 && hay[start - 1] is '-' or '_' || end < hay.Length && hay[end] is '-' or '_') continue;
            if (InNumber(hay, start, end)) continue;
            string text = match.Value;
            if (InPhone(hay, start, end, text)) continue;
            int dash = text.IndexOf('-');
            if (dash > 0 && text[..dash].All(char.IsAsciiLetter) && text[(dash + 1)..].All(char.IsAsciiDigit) && !text[..dash].All(char.IsAsciiLetterUpper)) continue;
            if (text.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '-' or ' '))
            {
                if (AlphabeticCodeAt(hay, start, end, text))
                {
                    if (alphabetic is not null) ambiguous |= alphabetic != text;
                    else { alphabetic = text; alphabeticStart = start; alphabeticEnd = end; }
                }
                continue;
            }
            var scored = ScoreAt(hay, start, end, text, sender ? 0 : subjectEnd);
            if (scored is not { Strong: true }) continue;
            int score = scored.Value.Score;
            bool inSubject = start < subjectEnd;
            bool better = best is not { } b || score > b.Score || score == b.Score && inSubject && !b.InSubject || score == b.Score && inSubject == b.InSubject && start < b.Position;
            if (better) best = (score, start, inSubject, text, start, end);
        }
        if (best is { } found && found.Score >= Threshold) return Hit(found.Text, found.Score, found.Start, found.End, subject.Length, subjectMap, bodyMap);
        if (alphabetic is not null && !ambiguous) return Hit(alphabetic, Threshold, alphabeticStart, alphabeticEnd, subject.Length, subjectMap, bodyMap);
        return null;
    }

    private static VerificationCodeHit Hit(string text, int score, int start, int end, int subjectLength, int[] subjectMap, int[] bodyMap)
    {
        if (start < subjectLength) return new(text, true, subjectMap[start], subjectMap[end - 1] + 1 - subjectMap[start], score);
        int from = start - subjectLength - 1, to = end - subjectLength - 1;
        return new(text, false, bodyMap[from], bodyMap[to - 1] + 1 - bodyMap[from], score);
    }

    private static bool InNumber(string hay, int start, int end)
    {
        if (end + 1 < hay.Length && hay[end] == '.' && char.IsAsciiDigit(hay[end + 1])) return true;
        if (start > 1 && hay[start - 1] == '.' && char.IsAsciiDigit(hay[start - 2])) return true;
        bool Thousands(int at) => at + 3 < hay.Length + 1 && at + 3 <= hay.Length && hay.AsSpan(at, 3).IndexOfAnyExceptInRange('0', '9') < 0 && (at + 3 == hay.Length || !char.IsAsciiDigit(hay[at + 3]));
        if (end < hay.Length && hay[end] == ',' && Thousands(end + 1)) return true;
        if (start > 1 && hay[start - 1] == ',' && char.IsAsciiDigit(hay[start - 2]) && end - start == 3) return true;
        return false;
    }

    private static bool InPhone(string hay, int start, int end, string text)
    {
        if (text.Contains(' ') || text.Contains('-'))
        {
            if (end + 1 < hay.Length && hay[end] is ' ' or '-' && char.IsAsciiDigit(hay[end + 1])) return true;
            if (start > 1 && hay[start - 1] is ' ' or '-' && char.IsAsciiDigit(hay[start - 2])) return true;
        }
        int at = start - 1;
        while (at >= 0 && start - at <= 6 && (char.IsAsciiDigit(hay[at]) || hay[at] is ' ' or '-' or '(' or ')')) at--;
        return at >= 0 && hay[at] == '+';
    }

    private static string Blank(string text)
    {
        if (!NotCode.IsMatch(text)) return text;
        var chars = text.ToCharArray();
        foreach (Match m in NotCode.Matches(text)) Array.Fill(chars, '·', m.Index, m.Length);
        return new string(chars);
    }

    public static string Mask(string text, int start, int length, char dot = '•')
    {
        if (start < 0 || length <= 0 || start > text.Length || length > text.Length - start) return text;
        return string.Concat(text.AsSpan(0, start), new string(dot, length), text.AsSpan(start + length));
    }

    internal static void Normalize(string text, out string result, out int[] map)
    {
        var builder = new StringBuilder(text.Length);
        var positions = new List<int>(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '​' or '‌' or '‍' or '﻿' or '⁠') continue;
            builder.Append(c == '　' ? ' ' : c is >= '！' and <= '～' ? (char)(c - 0xfee0) : c);
            positions.Add(i);
        }
        result = builder.ToString(); map = [.. positions];
    }

    private static bool AsciiAlnum(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'z' or >= 'A' and <= 'Z';
    private static bool AsciiLetter(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    private static string Before(string text, int at, int n) { int from = Math.Max(0, at - n); return text.Substring(from, at - from); }
    private static string After(string text, int at, int n) => text.Substring(at, Math.Min(n, text.Length - at));
    private static string Around(string text, int start, int end, int n) => Before(text, start, n) + After(text, end, n);
    private static string Tail(string text, int at, int n) { string after = After(text, at, n); int stop = after.IndexOfAny(ClauseEnds); return stop < 0 ? after : after[..stop]; }
    private static string Near(string text, int start, int end, int n) => Before(text, start, n) + Tail(text, end, n);
    private static readonly char[] ClauseEnds = ['，', ',', '。', '；', ';', '！', '!', '\n'];
    private static bool Has(string window, params string[] words) { foreach (var word in words) if (window.Contains(word, StringComparison.OrdinalIgnoreCase)) return true; return false; }

    private static bool AlphabeticCodeAt(string hay, int start, int end, string text)
    {
        string core = text.Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        if (core.Length is < 4 or > 8 || !core.All(AsciiLetter) || Prose.Contains(core.ToLowerInvariant())) return false;
        string prefix = Before(hay, start, 64);
        Match? label = null;
        foreach (Match m in Strong.Matches(prefix))
        {
            if (m.Value.Equals("code", StringComparison.OrdinalIgnoreCase)) continue;
            if (m.Index > 0 && AsciiAlnum(prefix[m.Index - 1])) continue;
            int after = m.Index + m.Length;
            if (after < prefix.Length && AsciiAlnum(prefix[after])) continue;
            label = m;
        }
        if (label is null) return false;
        string rawGap = prefix[(label.Index + label.Length)..];
        string gap = rawGap.Trim().TrimEnd(Quotes).Trim().TrimEnd(':', '：', '=').Trim().ToLowerInvariant();
        if (gap is not ("" or "is" or "为" or "為" or "是")) return false;
        string tail = hay[end..].TrimStart(Quotes).TrimStart(' ', '\t');
        if (tail.Length > 0 && "@/\\_-".Contains(tail[0])) return false;
        if (tail.Length > 1 && tail[0] == '.' && AsciiAlnum(tail[1])) return false;
        bool terminal = tail.Length == 0 || "\r\n.,，。;；!！)）".Contains(tail[0]);
        if (!terminal) return false;
        int lineStart = start == 0 ? 0 : hay.LastIndexOf('\n', start - 1) + 1;
        int lineEnd = hay.IndexOf('\n', end); if (lineEnd < 0) lineEnd = hay.Length;
        bool ownLine = hay[lineStart..lineEnd].Trim().Trim(Quotes) == text;
        if (rawGap.Contains('\n')) { if (!ownLine) return false; }
        else if (!rawGap.Any(c => c is ':' or '：' or '=') && !(gap != "" && core.Count(c => c is >= 'A' and <= 'Z') >= 2)) return false;
        return !Has(Near(hay, start, end, 6), MoneyWords) && !Has(Before(hay, start, 20), OrderWords) && !Has(Tail(hay, end, 8), OrderWords)
            && !Has(Around(hay, start, end, 40), PromoWords);
    }

    private static (int Score, bool Strong)? ScoreAt(string hay, int start, int end, string text, int subjectEnd)
    {
        string core = new(text.Where(char.IsLetterOrDigit).ToArray());
        int digits = core.Count(c => c is >= '0' and <= '9'), letters = core.Count(AsciiLetter);
        if (digits == 0) return null;
        bool mixed = letters > 0, separated = text.Contains('-') || text.Contains(' ');
        int length = core.Length, score;
        if (mixed)
        {
            if (length < 5) return null;
            score = length == 6 ? 20 : separated ? 22 : 14;
        }
        else
        {
            switch (length)
            {
                case 6: score = separated ? 28 : 30; break;
                case 7 or 8: score = separated ? 22 : 18; break;
                case 5: score = 20; break;
                case 4: score = 16; break;
                default: return null;
            }
        }

        string b40 = Before(hay, start, 40), b250 = Before(hay, start, 250), b60 = Before(hay, start, 60), a40 = After(hay, end, 40);

        int left = start; while (left > 0 && !TokenEnd(hay[left - 1])) left--;
        int right = end; while (right < hay.Length && !TokenEnd(hay[right])) right++;
        string token = hay[left..right];
        if (token.Contains("http", StringComparison.OrdinalIgnoreCase) || token.Contains("www.", StringComparison.OrdinalIgnoreCase) || token.Contains('/') || token.Contains('@')) return null;
        string near = Near(hay, start, end, 6);
        if (Has(near, "年", "月", "日", "有效期至") || Clock.IsMatch(near) || Clock.IsMatch(Before(hay, start, 8))) return null;
        if (Has(near, MoneyWords)) return null;
        if (LabelledBefore(hay, start, OrderWords) || LabelledBefore(hay, start, LabelWords, close: true) || Has(Tail(hay, end, 8), OrderWords)) return null;
        if (Contact.Match(Before(hay, start, 24)) is { Success: true } contact && !Strong.IsMatch(contact.Groups["gap"].Value)) return null;
        if (length == 4 && !mixed && int.TryParse(core, out int year) && year is >= 1900 and <= 2100) return null;
        if (mixed && LowerRun().IsMatch(core)) return null;
        if (Has(Before(hay, start, 20), PromoWords)) return null;

        bool strongBefore = Strong.IsMatch(b40);
        bool context = ContextNear(hay, start, end);
        if (strongBefore || context) score += 40;
        else if (Strong.IsMatch(b250)) score += 22;
        else if (Weak.IsMatch(b60) || Weak.IsMatch(a40)) score += 15;
        bool strongAfter = Strong.IsMatch(a40);
        if (strongAfter) score += 28;
        bool warned = Warning.IsMatch(Around(hay, start, end, 120));
        if (warned) score += 20;
        bool bound = BoundToKeyword(hay, start, end);
        if (bound) score += 40;
        else if (VerbBefore.IsMatch(Before(hay, start, 12)) && (Strong.IsMatch(Around(hay, start, end, 60)) || Weak.IsMatch(Around(hay, start, end, 60)))) { score += 40; bound = true; }
        bool prefixed = PrefixedDigits().IsMatch(text);
        if (prefixed) score += 30;

        int lineStart = start == 0 ? 0 : hay.LastIndexOf('\n', start - 1) + 1;
        int lineEnd = hay.IndexOf('\n', start); if (lineEnd < 0) lineEnd = hay.Length;
        string line = hay[lineStart..lineEnd].Trim().TrimEnd('。', '，', ',', '.', '！', '!', '、', ';', '；').Trim().Trim('[', ']', '【', '】', '「', '」', '(', ')', '（', '）').Trim();
        bool ownLine = line == text;
        bool colon = hay[..start].TrimEnd().EndsWith(':');
        bool inSubject = start < subjectEnd;
        if (mixed && !(ownLine || colon || inSubject || bound || prefixed)) return null;
        if (ownLine) score += 15;
        if (ownLine && (warned || Strong.IsMatch(Around(hay, start, end, 120)) || Ask.IsMatch(Around(hay, start, end, 120)))) score += 20;
        if (colon) score += 10;
        if (inSubject) score += 15;
        if (Has(b40, IsWords)) score += 5;
        if (Has(a40, ExpireWords) || Has(b60, ExpireWords)) score += 5;
        if (Has(Around(hay, start, end, 40), PromoWords)) score -= 30;
        return (score, strongBefore || strongAfter || context || warned || inSubject || ownLine || colon || bound || prefixed);
    }

    private static bool TokenEnd(char c) => char.IsWhiteSpace(c) || c >= '⺀' || c is ',' or ';' or '(' or ')' or '[' or ']' or '<' or '>' or '"' or '\'';

    private static bool ContextNear(string hay, int start, int end)
    {
        string before = Before(hay, start, 50);
        Match? last = null;
        foreach (Match m in Context.Matches(before)) last = m;
        if (last is not null && before.AsSpan(last.Index + last.Length).Count(SentenceEnds) <= 1) return true;
        string after = After(hay, end, 50);
        var first = Context.Match(after);
        return first.Success && after.AsSpan(0, first.Index).IndexOfAny(SentenceEnds) < 0;
    }

    private static bool LabelledBefore(string hay, int start, string[] words, bool close = false)
    {
        string window = Before(hay, start, 20);
        int last = -1, length = 0;
        foreach (var word in words)
        {
            int at = window.LastIndexOf(word, StringComparison.OrdinalIgnoreCase);
            if (at > last) { last = at; length = word.Length; }
        }
        if (last < 0) return false;
        if (AsciiLetter(window[last]) && (last > 0 && AsciiLetter(window[last - 1]) || last + length < window.Length && AsciiLetter(window[last + length]))) return false;
        string between = window[(last + length)..];
        if (close) return CloseLabel.IsMatch(between);
        return !between.AsSpan().ContainsAny("0123456789");
    }

    private static readonly Regex Ask = new(
        @"please\s+(?:verify|confirm|enter|use)|(?:verify|confirm)\s+(?:your|the|this)|to\s+(?:verify|confirm|sign\s+in|log\s+in|continue)|" +
        @"请(?:验证|驗證|确认|確認|输入|輸入|填写|使用)|[验驗][证證](?:您|你)的|[确確][认認](?:您|你)的", Options, MatchTimeout);

    private static readonly Regex CloseLabel = new(@"^\s*(?:id|no\.?|号|號)?\s*(?:is|是|为|為|:|：|#|=)?\s*[:：#]?\s*$", Options, MatchTimeout);

    private static readonly Regex LowerRunPattern = new(@"[a-z]{3}", RegexOptions.CultureInvariant, MatchTimeout);
    private static Regex LowerRun() => LowerRunPattern;
    private static readonly Regex PrefixedPattern = new(@"^[A-Z]{1,3}-[0-9]{4,8}$", RegexOptions.CultureInvariant, MatchTimeout);
    private static Regex PrefixedDigits() => PrefixedPattern;

    private static bool BoundToKeyword(string hay, int start, int end)
    {
        string before = Before(hay, start, 48);
        foreach (Match m in Strong.Matches(before))
            if (BoundBefore.IsMatch(before[(m.Index + m.Length)..])) return true;
        string after = After(hay, end, 48);
        foreach (Match m in Strong.Matches(after))
            if (BoundAfter.IsMatch(after[..m.Index]) && !LoneNumber.IsMatch(after[..m.Index])) return true;
        return false;
    }
}
