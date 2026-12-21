namespace EdgeBar.Core;

public enum UiFontRole
{
    Text,
    Panel,
    Display,
    Menu,
    Label
}

public static class UiFonts
{
    public const int MaxNameLength = 64;

    public const string TextChain = "Microsoft YaHei";
    public const string PanelChain = "Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI";
    public const string DisplayChain = "Segoe UI Variable Display, Segoe UI, Microsoft YaHei UI";
    public const string MenuChain = "Microsoft YaHei UI, Segoe UI Variable Text, Segoe UI";
    public const string TraditionalTextChain = "Microsoft JhengHei, Microsoft YaHei";
    public const string TraditionalPanelChain = "Segoe UI Variable Text, Segoe UI, Microsoft JhengHei UI, Microsoft YaHei UI";
    public const string TraditionalDisplayChain = "Segoe UI Variable Display, Segoe UI, Microsoft JhengHei UI, Microsoft YaHei UI";
    public const string TraditionalMenuChain = "Microsoft JhengHei UI, Microsoft YaHei UI, Segoe UI Variable Text, Segoe UI";
    public const string LabelChain = "Segoe UI";

    public const string IconChain = "Segoe Fluent Icons, Segoe MDL2 Assets";
    public const string IconMdl2Chain = "Segoe MDL2 Assets";
    public const string MonoChain = "Cascadia Mono, Consolas";

    public static string DefaultChain(UiFontRole role) => role switch
    {
        UiFontRole.Text => Loc.IsTraditional ? TraditionalTextChain : TextChain,
        UiFontRole.Display => Loc.IsTraditional ? TraditionalDisplayChain : DisplayChain,
        UiFontRole.Menu => Loc.IsTraditional ? TraditionalMenuChain : MenuChain,
        UiFontRole.Label => LabelChain,
        _ => Loc.IsTraditional ? TraditionalPanelChain : PanelChain
    };

    public static string Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var parts = name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var clean = string.Join(' ', parts);
        if (clean.Length > MaxNameLength) return "";
        foreach (var c in clean)
            if (char.IsControl(c) || c is ',' or ';' or '"' or '\'' or '#' or '/' or '\\' or ':' or '<' or '>' or '|' or '*' or '?') return "";
        return clean;
    }

    public static bool IsSymbolFamily(string? name)
    {
        var clean = Normalize(name);
        return clean.StartsWith("Wingdings", StringComparison.OrdinalIgnoreCase) || clean.StartsWith("Webdings", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("Marlett", StringComparison.OrdinalIgnoreCase) || clean.StartsWith("Segoe MDL2", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("Segoe Fluent Icons", StringComparison.OrdinalIgnoreCase) || clean.StartsWith("HoloLens MDL2", StringComparison.OrdinalIgnoreCase) ||
            clean.Equals("Symbol", StringComparison.OrdinalIgnoreCase) || clean.StartsWith("Bookshelf Symbol", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("MT Extra", StringComparison.OrdinalIgnoreCase);
    }

    public static string Chain(UiFontRole role, string? custom)
    {
        var name = Normalize(custom);
        var fallback = DefaultChain(role);
        if (name.Length == 0) return fallback;
        var rest = fallback.Split(", ").Where(family => !string.Equals(family, name, StringComparison.OrdinalIgnoreCase));
        return string.Join(", ", rest.Prepend(name));
    }
}
