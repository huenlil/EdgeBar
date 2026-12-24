using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EdgeBar.Core;

public sealed record PhoneLinkReading(string Name, int Percent, bool Charging);

public static class PhoneLinkCard
{
    public static readonly TimeSpan MaximumAge = TimeSpan.FromHours(2);
    public static readonly TimeSpan Unverified = TimeSpan.FromMinutes(30);

    public static bool Expired(TimeSpan age) => age > MaximumAge;
    public static bool NeedsLiveness(TimeSpan age) => age > Unverified;

    private static readonly string[] TextKeys = ["text", "title", "tooltip", "altText", "speak"];
    private static readonly string[] Interface = LoadWords("phonelink.interface_words");
    private static readonly Regex InterfaceWords = new(@"\b(" + string.Join("|",
        Interface.Where(word => word.All(c => c <= '\u007f')).Select(Regex.Escape)) + @")\b", RegexOptions.CultureInvariant);
    private static readonly string[] InterfaceCjk = Interface.Where(word => word.Any(c => c > '\u007f')).ToArray();
    private static readonly Regex PercentText = new(@"^\s*(\d{1,3})\s*%\s*$", RegexOptions.CultureInvariant);
    private static readonly string[] NotCharging = LoadWords("phonelink.not_charging");
    private static readonly string[] ChargingWords = LoadWords("phonelink.charging");

    private static string[] LoadWords(string key) => Loc.AllValues(key)
        .SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .Select(word => word.ToLowerInvariant())
        .Distinct(StringComparer.Ordinal)
        .ToArray();

    public static PhoneLinkReading? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        JsonDocument document;
        try { document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException) { return null; }
        using (document)
        {
            var texts = new List<string>();
            var spoken = new List<string>();
            Collect(document.RootElement, texts, spoken);
            int? percent = null;
            foreach (var text in texts) if (Percent(text) is { } value) { percent = value; break; }
            if (percent is not { } level) return null;
            return new PhoneLinkReading(Name(texts, spoken), level, Charging(texts));
        }
    }

    public static bool IsCurrent(DateTime stamp, DateTime? read, bool force) => !force && read is { } at && at == stamp;

    private static void Collect(JsonElement element, List<string> texts, List<string> spoken)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.String && TextKeys.Contains(property.Name, StringComparer.OrdinalIgnoreCase)
                        && property.Value.GetString() is { Length: > 0 } text)
                    {
                        texts.Add(text.Trim());
                        if (property.Name.Equals("speak", StringComparison.OrdinalIgnoreCase)) spoken.Add(text.Trim());
                    }
                    else Collect(property.Value, texts, spoken);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) Collect(item, texts, spoken);
                break;
        }
    }

    private static int? Percent(string text)
    {
        var match = PercentText.Match(text);
        return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            && value is >= 0 and <= 100 ? value : null;
    }

    private static bool Charging(IReadOnlyList<string> texts)
    {
        foreach (var text in texts)
        {
            var lower = text.ToLowerInvariant();
            if (NotCharging.Any(word => lower.Contains(word, StringComparison.Ordinal))) return false;
        }
        foreach (var text in texts)
        {
            var lower = text.ToLowerInvariant();
            if (ChargingWords.Any(word => lower.Contains(word, StringComparison.Ordinal))) return true;
        }
        return false;
    }

    private static string Name(IReadOnlyList<string> texts, IReadOnlyList<string> spoken)
    {
        foreach (var text in spoken)
        {
            int dash = text.IndexOf(" - ", StringComparison.Ordinal);
            if (dash < 2) dash = text.IndexOf(" – ", StringComparison.Ordinal);
            if (dash >= 2 && Looks(text[..dash].Trim())) return text[..dash].Trim();
        }
        foreach (var text in texts) if (Looks(text)) return text;
        return Loc.S("common.phone");
    }

    private static bool Looks(string text)
    {
        if (text.Length is < 2 or > 60 || Percent(text) is not null) return false;
        var lower = text.ToLowerInvariant();
        if (ChargingWords.Any(word => lower.Contains(word, StringComparison.Ordinal))
            || NotCharging.Any(word => lower.Contains(word, StringComparison.Ordinal))) return false;
        if (InterfaceText(lower)) return false;
        if (text.EndsWith('。') || text.EndsWith('.') || text.EndsWith('!') || text.EndsWith('！')) return false;
        foreach (var c in text) if (char.IsLetterOrDigit(c)) return true;
        return false;
    }

    private static bool InterfaceText(string lower)
    {
        int letters = 0;
        foreach (var c in lower) if (char.IsLetterOrDigit(c)) letters++;
        int claimed = 0;
        foreach (var word in InterfaceCjk)
            if (lower.Contains(word, StringComparison.Ordinal)) claimed += word.Length;
        foreach (Match match in InterfaceWords.Matches(lower)) claimed += match.Length;
        return claimed > 0 && claimed * 2 >= letters;
    }
}
