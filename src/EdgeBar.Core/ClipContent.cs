using System.Buffers;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace EdgeBar.Core;

public enum ContentKind { Text, Emoji, Symbol, Formula, Link, Code, Color, Image }

public static class ClipContent
{
    public static ContentKind Of(ClipEntry clip) => clip.Kind switch
    {
        ClipKind.Link => ContentKind.Link,
        ClipKind.Color => ContentKind.Color,
        ClipKind.Image => ContentKind.Image,
        ClipKind.Code => IsFormula(clip.Text) ? ContentKind.Formula : ContentKind.Code,
        _ => IsFormula(clip.Text, written: false) ? ContentKind.Formula : Marks(clip.Text) ?? (IsFormula(clip.Text, written: true) ? ContentKind.Formula : ContentKind.Text)
    };

    const int MostEmoji = 50, MostSymbols = 32;

    static ContentKind? Marks(string text)
    {
        if (text.Length > 1000 || !Icu.Ready) return null;
        int count = 0;
        bool emoji = false, wide = false;
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            string element = elements.GetTextElement();
            if (string.IsNullOrWhiteSpace(element)) continue;
            if (++count > MostEmoji) return null;
            if (IsEmoji(element)) { emoji = true; continue; }
            if (!IsSymbol(element)) return null;
            if (element[0] > 0x7F) wide = true;
        }
        if (count == 0) return null;
        if (emoji) return ContentKind.Emoji;
        return wide && count <= MostSymbols ? ContentKind.Symbol : null;
    }

    static bool IsEmoji(string element)
    {
        int first = Rune.GetRuneAt(element, 0).Value;
        if (Icu.Has(first, Icu.EmojiPresentation) || Icu.Has(first, Icu.RegionalIndicator)) return true;
        if (!Icu.Has(first, Icu.Emoji) && !Icu.Has(first, Icu.ExtendedPictographic)) return false;
        return element.Contains('\uFE0F') || element.Contains('\u20E3');
    }

    const string SymbolPunctuation = "§¶†‡•※‰‱′″‴⁂";
    static bool IsSymbol(string element)
    {
        var rune = Rune.GetRuneAt(element, 0);
        return Rune.GetUnicodeCategory(rune) switch
        {
            UnicodeCategory.MathSymbol or UnicodeCategory.CurrencySymbol or UnicodeCategory.ModifierSymbol
                or UnicodeCategory.OtherSymbol or UnicodeCategory.OtherNumber => true,
            UnicodeCategory.OtherPunctuation => rune.IsBmp && SymbolPunctuation.Contains((char)rune.Value),
            _ => false
        };
    }

    public static bool IsFormula(string text) => IsFormula(text, written: false) || IsFormula(text, written: true);
    static bool IsFormula(string text, bool written)
    {
        if (text.Length > 4500) return false;
        var trimmed = text.Trim();
        if (trimmed.Length < 3 || trimmed.Length > 4000) return false;
        try { return written ? IsWritten(trimmed) : IsMathMl(trimmed) || IsLatex(trimmed); }
        catch (RegexMatchTimeoutException) { return false; }
    }

    static bool IsMathMl(string text) => (Starts(text, "<math") || Starts(text, "<mml:math")) && text.EndsWith("math>", StringComparison.OrdinalIgnoreCase);
    static bool Starts(string text, string tag) => text.Length > tag.Length && text.StartsWith(tag, StringComparison.OrdinalIgnoreCase)
        && (text[tag.Length] is '>' or '/' || char.IsWhiteSpace(text[tag.Length]));

    static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(50);
    static readonly Regex Delimited = new(@"^(\$\$[\s\S]+\$\$|\$[^$]+\$|\\\([\s\S]+\\\)|\\\[[\s\S]+\\\])$", RegexOptions.CultureInvariant, Limit);
    static readonly Regex Environments = new(@"\\begin\{(equation|align|alignat|gather|multline|eqnarray|displaymath|math|matrix|pmatrix|bmatrix|vmatrix|Vmatrix|cases|split|array)\*?\}",
        RegexOptions.CultureInvariant, Limit);
    static readonly Regex Command = new(@"\\(d?frac|tfrac|sqrt|sum|prod|i{1,3}nt|oint|lim|infty|partial|nabla|alpha|beta|gamma|delta|epsilon|varepsilon|zeta|eta|theta|vartheta|iota|kappa|lambda|xi|pi|rho|sigma|tau|upsilon|phi|varphi|chi|psi|omega|Gamma|Delta|Theta|Lambda|Xi|Pi|Sigma|Phi|Psi|Omega|cdots?|ldots|times|div|pm|mp|leq|geq|neq|approx|equiv|propto|mathbf|mathrm|mathbb|mathcal|mathit|operatorname|left|right|binom|log|sin|cos|tan|exp|vec|hat|overline|underline|rightarrow|Rightarrow|Leftrightarrow|forall|exists|subseteq|subset|supset|cup|cap|emptyset|notin)(?![A-Za-z])",
        RegexOptions.CultureInvariant, Limit);
    static readonly Regex WindowsPath = new(@"(^|[\s""'=(])([A-Za-z]:\\|\\\\[^\\\s]+\\)", RegexOptions.CultureInvariant, Limit);

    static bool IsLatex(string text)
    {
        if (WindowsPath.IsMatch(text)) return false;
        if (Delimited.IsMatch(text))
        {
            string inside = text.Trim('$');
            if (text.StartsWith('\\')) inside = text[2..^2];
            if (inside.IndexOfAny(['\\', '^', '_', '=', '+', '<', '>', '{']) >= 0) return true;
        }
        if (Environments.IsMatch(text)) return true;
        if (text.Split('\n').Any(line => line.TrimEnd().EndsWith(';'))) return false;
        int commands = Command.Matches(text).Count;
        return commands >= 2 || commands == 1 && text.IndexOfAny(['{', '^', '_', '=']) >= 0;
    }

    static readonly SearchValues<char> Relations = SearchValues.Create("=≠≤≥≈≡∝≅∼≪≫<>∈∉⊂⊆⊃⊇");
    static readonly string[] CodeMarks = [";", "\"", "`", "==", "!=", "=>", "&&", "||", "://", "+=", "-=", ":="];
    static readonly HashSet<string> Functions = ["sin", "cos", "tan", "cot", "sec", "csc", "log", "exp", "lim", "max", "min", "sup", "inf",
        "det", "gcd", "lcm", "mod", "arg", "deg", "dim", "ker", "sinh", "cosh", "tanh", "sqrt", "arcsin", "arccos", "arctan"];

    static bool IsWritten(string text)
    {
        if (text.Length > 200 || text.Count(c => c == '\n') > 2) return false;
        if (!text.AsSpan().ContainsAny(Relations) || CodeMarks.Any(text.Contains)) return false;
        bool mathematical = false;
        int words = 0;
        for (int i = 0; i < text.Length;)
        {
            var rune = Rune.GetRuneAt(text, i);
            int value = rune.Value;
            var category = Rune.GetUnicodeCategory(rune);
            if (category == UnicodeCategory.OtherLetter) return false;
            if (category == UnicodeCategory.MathSymbol && value > 0x7F && !IsArrow(value) || value is 0xB2 or 0xB3 or 0xB9 or >= 0x2070 and <= 0x209F
                || value is >= 0x370 and <= 0x3FF || category == UnicodeCategory.OtherNumber && value > 0x7F) mathematical = true;
            if (char.IsAsciiLetter(text[i]))
            {
                int end = i;
                while (end < text.Length && char.IsAsciiLetter(text[end])) end++;
                if (end - i >= 3 && !Functions.Contains(text[i..end].ToLowerInvariant()) && ++words > 1) return false;
                i = end;
                continue;
            }
            i += rune.Utf16SequenceLength;
        }
        return mathematical;
    }
    static bool IsArrow(int value) => value is >= 0x2190 and <= 0x21FF or >= 0x27F0 and <= 0x27FF or >= 0x2900 and <= 0x297F or >= 0x2B00 and <= 0x2BFF;

    static class Icu
    {
        public const int Emoji = 57, EmojiPresentation = 58, RegionalIndicator = 62, ExtendedPictographic = 64;

        [DllImport("icu.dll", EntryPoint = "u_hasBinaryProperty", ExactSpelling = true)]
        static extern sbyte HasBinaryProperty(int c, int which);

        static readonly Lazy<bool> Loaded = new(() =>
        {
            try { return HasBinaryProperty(0x1F600, EmojiPresentation) != 0 && HasBinaryProperty('A', EmojiPresentation) == 0; }
            catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { return false; }
        });
        public static bool Ready => Loaded.Value;
        public static bool Has(int c, int which) => Ready && HasBinaryProperty(c, which) != 0;
    }
}
