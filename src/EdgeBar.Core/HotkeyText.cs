namespace EdgeBar.Core;

public enum HotkeyKind { Hide, Expand, Resize, Move, ClickThrough, OpenSettings, Page1, Page2, Page3, Page4, Page5, Page6, Page7, Page8, Page9, Page10, Refresh, CycleStyle, LineStyle, NextProfile, HoldClickThrough, Notices, ReleaseMemory, DockMenu }

public enum HotkeyStatus { Unset, Active, InUse, Invalid, Duplicate }

[Flags]
public enum HotkeyModifiers { None = 0, Ctrl = 1, Alt = 2, Shift = 4, Win = 8 }

public static class HotkeyText
{
    private static readonly (HotkeyModifiers Flag, string Name)[] Order =
        [(HotkeyModifiers.Ctrl, "Ctrl"), (HotkeyModifiers.Alt, "Alt"), (HotkeyModifiers.Shift, "Shift"), (HotkeyModifiers.Win, "Win")];

    public static bool TryParse(string? text, out HotkeyModifiers modifiers, out string key, bool bareKeyOk = false)
    {
        modifiers = HotkeyModifiers.None; key = "";
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+');
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i].Trim();
            if (part.Length == 0 || part.Any(char.IsWhiteSpace)) return false;
            var flag = Modifier(part);
            if (i < parts.Length - 1)
            {
                if (flag == HotkeyModifiers.None || modifiers.HasFlag(flag)) return false;
                modifiers |= flag;
            }
            else
            {
                if (flag != HotkeyModifiers.None) return false;
                key = part;
            }
        }
        return IsAllowed(modifiers, key, bareKeyOk);
    }

    public static bool AllowsBareKey(HotkeyKind kind) => kind == HotkeyKind.HoldClickThrough;

    public static string Format(HotkeyModifiers modifiers, string key)
        => string.Join("+", Order.Where(o => modifiers.HasFlag(o.Flag)).Select(o => o.Name).Append(key));

    public static string Normalize(string? text, bool bareKeyOk = false)
        => TryParse(text, out var modifiers, out var key, bareKeyOk) ? Format(modifiers, key) : "";

    public static bool IsUnset(string? text) => string.IsNullOrWhiteSpace(text);

    public static bool IsAllowed(HotkeyModifiers modifiers, string key, bool bareKeyOk = false)
        => key.Length > 0 && (modifiers & ~(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Shift | HotkeyModifiers.Win)) == 0
           && (modifiers != HotkeyModifiers.None || IsFunctionKey(key)
               || (bareKeyOk && !IsTypingKey(key) && !string.Equals(key, Arrows, StringComparison.OrdinalIgnoreCase)));

    public static bool IsFunctionKey(string key)
        => key.Length is 2 or 3 && (key[0] is 'F' or 'f') && int.TryParse(key.AsSpan(1), System.Globalization.NumberStyles.None, null, out int n)
           && n is >= 1 and <= 24 && key[1] != '0';

    public static bool IsTypingKey(string key)
        => key.Length == 1 && char.IsLetter(key[0])
           || key.Length == 2 && (key[0] is 'D' or 'd') && char.IsDigit(key[1])
           || key.StartsWith("NumPad", StringComparison.OrdinalIgnoreCase)
           || key.StartsWith("Oem", StringComparison.OrdinalIgnoreCase)
           || key is ("Space" or "Add" or "Subtract" or "Multiply" or "Divide" or "Decimal");

    public static bool Same(string? first, string? second)
        => Canonical(first) is { Length: > 0 } a && string.Equals(a, Canonical(second), StringComparison.OrdinalIgnoreCase);

    private static string Canonical(string? text)
        => Normalize(text) is { Length: > 0 } usual ? usual : Normalize(text, bareKeyOk: true);

    public static bool IsArrows(HotkeyKind kind) => kind is HotkeyKind.Resize or HotkeyKind.Move;

    public static IReadOnlyList<HotkeyKind> Priority { get; } = [.. Enum.GetValues<HotkeyKind>().OrderBy(IsArrows)];

    public static Dictionary<HotkeyKind, (HotkeyStatus? Status, string Text)> Plan(Func<HotkeyKind, string?> saved, Func<string, bool> isKey)
    {
        var plans = new Dictionary<HotkeyKind, (HotkeyStatus? Status, string Text)>();
        var claimed = new List<string>();
        foreach (var kind in Priority)
        {
            var plan = PlanOne(kind, saved(kind), isKey);
            if (plan.Status is null && claimed.Any(other => Overlap(plan.Text, other))) plan = (HotkeyStatus.Duplicate, plan.Text);
            else if (plan.Status is null) claimed.Add(plan.Text);
            plans[kind] = plan;
        }
        return plans;
    }

    private static (HotkeyStatus? Status, string Text) PlanOne(HotkeyKind kind, string? text, Func<string, bool> isKey)
    {
        if (IsUnset(text)) return (HotkeyStatus.Unset, "");
        if (IsArrows(kind)) return TryParseArrows(text, out var arrowModifiers) ? (null, Format(arrowModifiers, Arrows)) : (HotkeyStatus.Invalid, "");
        bool bare = AllowsBareKey(kind);
        if (!TryParse(text, out var modifiers, out var key, bare) || !isKey(key) || string.Equals(key, Arrows, StringComparison.OrdinalIgnoreCase)) return (HotkeyStatus.Invalid, "");
        return (null, Format(modifiers, key));
    }

    public const string Arrows = "Arrows";
    public static readonly IReadOnlyList<string> ArrowKeys = ["Left", "Right", "Up", "Down"];

    public static bool ArrowModifiersAllowed(HotkeyModifiers modifiers)
        => modifiers.HasFlag(HotkeyModifiers.Alt) && modifiers != HotkeyModifiers.Alt;

    public static bool TryParseArrows(string? text, out HotkeyModifiers modifiers)
        => TryParse(text, out modifiers, out var key) && string.Equals(key, Arrows, StringComparison.OrdinalIgnoreCase) && ArrowModifiersAllowed(modifiers);

    public static string ArrowExtras(string? text)
        => TryParseArrows(text, out var modifiers) ? FormatModifiers(modifiers & ~HotkeyModifiers.Alt) : "";

    public static string FromArrowExtras(HotkeyModifiers extras)
    {
        var modifiers = (extras & (HotkeyModifiers.Ctrl | HotkeyModifiers.Shift | HotkeyModifiers.Win)) | HotkeyModifiers.Alt;
        return ArrowModifiersAllowed(modifiers) ? Format(modifiers, Arrows) : "";
    }

    public static string FormatModifiers(HotkeyModifiers modifiers)
        => string.Join("+", Order.Where(o => modifiers.HasFlag(o.Flag)).Select(o => o.Name));

    public static string[] Combinations(string? text)
        => TryParseArrows(text, out var modifiers) ? [.. ArrowKeys.Select(key => Format(modifiers, key))] : Canonical(text) is { Length: > 0 } one ? [one] : [];

    public static bool Overlap(string? first, string? second)
    {
        var others = Combinations(second);
        return Combinations(first).Any(a => others.Contains(a, StringComparer.OrdinalIgnoreCase));
    }

    private static HotkeyModifiers Modifier(string part) => part.ToLowerInvariant() switch
    {
        "ctrl" or "control" => HotkeyModifiers.Ctrl,
        "alt" => HotkeyModifiers.Alt,
        "shift" => HotkeyModifiers.Shift,
        "win" or "windows" => HotkeyModifiers.Win,
        _ => HotkeyModifiers.None
    };
}
