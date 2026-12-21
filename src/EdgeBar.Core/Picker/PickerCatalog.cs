using System.Text.Json;

namespace EdgeBar.Core;

public enum PickerKind { Emoji, Kaomoji, Symbol }
public enum PickerPage { Emoji, Symbols }

public sealed record PickerItem(string Text, string NameZh, string NameEn, string[] Keywords, PickerKind Kind)
{
    public string Name => Loc.T(NameZh.Length > 0 ? NameZh : NameEn, NameEn.Length > 0 ? NameEn : NameZh);
}

public sealed record PickerGroup(string Id, string NameZh, string NameEn, IReadOnlyList<PickerItem> Items)
{
    public string Name => Loc.T(NameZh, NameEn);
}

public static class PickerCatalog
{
    public const string KaomojiGroup = "kaomoji";
    public const int RecentKept = 30;

    private sealed record Catalog(List<PickerGroup> Emoji, List<PickerItem> Kaomoji, List<PickerGroup> Symbols, Dictionary<string, PickerItem> OnEmoji, Dictionary<string, PickerItem> OnSymbols);
    private static readonly Lazy<Catalog> Data = new(Load);

    public static IReadOnlyList<PickerGroup> EmojiGroups => Data.Value.Emoji;
    public static IReadOnlyList<PickerItem> Kaomoji => Data.Value.Kaomoji;
    public static IReadOnlyList<PickerGroup> SymbolGroups => Data.Value.Symbols;
    public static PickerItem? Find(PickerPage page, string text) => (page == PickerPage.Emoji ? Data.Value.OnEmoji : Data.Value.OnSymbols).GetValueOrDefault(text);

    public static List<PickerGroup> Groups(PickerPage page, Func<string, bool> drawable)
    {
        if (page == PickerPage.Symbols) return [.. SymbolGroups];
        var groups = new List<PickerGroup>();
        foreach (var group in EmojiGroups)
        {
            var items = group.Items.Where(item => drawable(item.Text)).ToList();
            if (items.Count > 0) groups.Add(group with { Items = items });
        }
        groups.Add(new PickerGroup(KaomojiGroup, "颜文字", "Kaomoji", Kaomoji));
        return groups;
    }

    public static List<PickerItem> Search(IEnumerable<PickerGroup> groups, string query)
    {
        string q = query.Trim();
        if (q.Length == 0) return [];
        var found = new List<(int Rank, int Order, PickerItem Item)>();
        int order = 0;
        foreach (var item in groups.SelectMany(group => group.Items))
        {
            int rank = Rank(item, q);
            if (rank >= 0) found.Add((rank, order, item));
            order++;
        }
        return [.. found.OrderBy(f => f.Rank).ThenBy(f => f.Order).Select(f => f.Item)];
    }

    private static int Rank(PickerItem item, string q)
    {
        const StringComparison Any = StringComparison.OrdinalIgnoreCase;
        bool Name(Func<string, bool> test) => item.NameZh.Length > 0 && test(item.NameZh) || item.NameEn.Length > 0 && test(item.NameEn);
        bool Word(Func<string, bool> test) => item.Keywords.Any(test);
        if (Name(n => n.Equals(q, Any))) return 0;
        if (Word(k => k.Equals(q, Any))) return 1;
        if (Name(n => n.StartsWith(q, Any))) return 2;
        if (Word(k => k.StartsWith(q, Any))) return 3;
        if (Name(n => n.Contains(q, Any))) return 4;
        if (Word(k => k.Contains(q, Any))) return 5;
        return -1;
    }

    public static List<string> Used(IEnumerable<string> recent, string text) => [.. new[] { text }.Concat(recent.Where(t => t != text)).Take(RecentKept)];

    private static Catalog Load()
    {
        using var stream = typeof(PickerCatalog).Assembly.GetManifestResourceStream("EdgeBar.Core.Picker.PickerData.json")
            ?? throw new InvalidOperationException("PickerData.json is not embedded.");
        using var json = JsonDocument.Parse(stream);
        var root = json.RootElement;
        static PickerItem Item(JsonElement e, PickerKind kind) =>
            new(e[0].GetString()!, e[1].GetString()!, e[2].GetString()!, [.. e[3].EnumerateArray().Select(k => k.GetString()!)], kind);
        List<PickerGroup> Groups(string name, PickerKind kind) => [.. root.GetProperty(name).EnumerateArray().Select(g => new PickerGroup(
            g.GetProperty("id").GetString()!, g.GetProperty("zh").GetString()!, g.GetProperty("en").GetString()!,
            [.. g.GetProperty("items").EnumerateArray().Select(e => Item(e, kind))]))];
        var emoji = Groups("emoji", PickerKind.Emoji);
        var kaomoji = root.GetProperty("kaomoji").EnumerateArray().Select(e => Item(e, PickerKind.Kaomoji)).ToList();
        var symbols = Groups("symbols", PickerKind.Symbol);
        var onEmoji = new Dictionary<string, PickerItem>(StringComparer.Ordinal);
        foreach (var item in emoji.SelectMany(g => g.Items).Concat(kaomoji)) onEmoji.TryAdd(item.Text, item);
        var onSymbols = new Dictionary<string, PickerItem>(StringComparer.Ordinal);
        foreach (var item in symbols.SelectMany(g => g.Items)) onSymbols.TryAdd(item.Text, item);
        return new Catalog(emoji, kaomoji, symbols, onEmoji, onSymbols);
    }
}
