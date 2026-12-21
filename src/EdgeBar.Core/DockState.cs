using System.IO;

namespace EdgeBar.Core;

public enum DockViewMode
{
    Grid = 0,
    List = 1,
    BigIcon = 2
}

public readonly record struct DockViewSpec(
    double TileWidth,
    double TileHeight,
    double IconSize,
    double FontSize,
    double FanIconSize,
    double FanStep);

public sealed class DockItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public string IconPath { get; set; } = "";
    public bool RunAsAdmin { get; set; }
    public string Hotkey { get; set; } = "";

    public DockItem Copy() => (DockItem)MemberwiseClone();
}

public static class DockItems
{
    public const int MaxItems = 48;
    public const string DisabledHotkey = "-";

    private static readonly HashSet<string> StripExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".lnk", ".bat", ".cmd", ".msc", ".url", ".com"
    };

    public static string NormalizeHotkey(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string trimmed = raw.Trim();
        if (trimmed == DisabledHotkey) return DisabledHotkey;
        if (trimmed.Length == 1 && char.IsAsciiLetterOrDigit(trimmed[0]))
            return char.ToUpperInvariant(trimmed[0]).ToString();
        return "";
    }

    public static string DefaultNameForPath(string path)
    {
        string trimmed = (path ?? "").Trim().TrimEnd('\\', '/');
        if (trimmed.Length == 0) return "";
        if (trimmed.Length == 2 && trimmed[1] == ':') return trimmed;
        string ext = Path.GetExtension(trimmed);
        string name = StripExtensions.Contains(ext) ? Path.GetFileNameWithoutExtension(trimmed) : Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? trimmed : name;
    }

    public static List<DockItem> Normalize(IEnumerable<DockItem?>? items)
    {
        var result = new List<DockItem>();
        if (items is null) return result;
        var seenIds = new HashSet<Guid>();
        var seenHotkeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in items)
        {
            if (raw is null || string.IsNullOrWhiteSpace(raw.Path)) continue;
            string path = raw.Path.Trim();
            Guid id = raw.Id == Guid.Empty || !seenIds.Add(raw.Id) ? Guid.NewGuid() : raw.Id;
            if (id != raw.Id) seenIds.Add(id);

            string hotkey = NormalizeHotkey(raw.Hotkey);
            if (hotkey.Length == 1 && !seenHotkeys.Add(hotkey)) hotkey = "";

            string name = string.IsNullOrWhiteSpace(raw.Name) ? DefaultNameForPath(path) : raw.Name.Trim();
            result.Add(new DockItem
            {
                Id = id,
                Name = name,
                Path = path,
                Arguments = (raw.Arguments ?? "").Trim(),
                WorkingDirectory = (raw.WorkingDirectory ?? "").Trim(),
                IconPath = (raw.IconPath ?? "").Trim(),
                RunAsAdmin = raw.RunAsAdmin,
                Hotkey = hotkey
            });
            if (result.Count >= MaxItems) break;
        }
        return result;
    }

    public static string EffectiveHotkey(IReadOnlyList<DockItem> items, int index)
    {
        if (index < 0 || index >= items.Count) return "";
        string explicitKey = NormalizeHotkey(items[index].Hotkey);
        if (explicitKey == DisabledHotkey) return "";
        if (explicitKey.Length == 1) return explicitKey;
        if (index >= 9) return "";

        string autoKey = (index + 1).ToString();
        for (int i = 0; i < items.Count; i++)
        {
            if (i == index) continue;
            if (NormalizeHotkey(items[i].Hotkey) == autoKey) return "";
        }
        return autoKey;
    }

    public static DockItem? MatchHotkey(IReadOnlyList<DockItem> items, string? key)
    {
        string normalized = NormalizeHotkey(key);
        if (normalized.Length != 1) return null;
        for (int i = 0; i < items.Count; i++)
        {
            if (string.Equals(EffectiveHotkey(items, i), normalized, StringComparison.OrdinalIgnoreCase))
                return items[i];
        }
        return null;
    }

    public static bool TryAdd(List<DockItem> items, DockItem candidate)
    {
        if (items.Count >= MaxItems || string.IsNullOrWhiteSpace(candidate.Path)) return false;
        string path = candidate.Path.Trim();
        string args = (candidate.Arguments ?? "").Trim();
        foreach (var existing in items)
        {
            if (string.Equals(existing.Path.Trim(), path, StringComparison.OrdinalIgnoreCase)
                && string.Equals((existing.Arguments ?? "").Trim(), args, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        string name = string.IsNullOrWhiteSpace(candidate.Name) ? DefaultNameForPath(path) : candidate.Name.Trim();
        string hotkey = NormalizeHotkey(candidate.Hotkey);
        if (hotkey.Length == 1 && items.Any(existing => NormalizeHotkey(existing.Hotkey) == hotkey))
            hotkey = "";

        items.Add(new DockItem
        {
            Id = candidate.Id == Guid.Empty ? Guid.NewGuid() : candidate.Id,
            Name = name,
            Path = path,
            Arguments = args,
            WorkingDirectory = (candidate.WorkingDirectory ?? "").Trim(),
            IconPath = (candidate.IconPath ?? "").Trim(),
            RunAsAdmin = candidate.RunAsAdmin,
            Hotkey = hotkey
        });
        return true;
    }

    public static bool Move(List<DockItem> items, Guid id, int targetIndex)
    {
        int current = items.FindIndex(item => item.Id == id);
        if (current < 0) return false;
        int clamped = Math.Clamp(targetIndex, 0, items.Count - 1);
        if (clamped == current) return false;
        var item = items[current];
        items.RemoveAt(current);
        items.Insert(clamped, item);
        return true;
    }

    public static bool Remove(List<DockItem> items, Guid id)
    {
        int index = items.FindIndex(item => item.Id == id);
        if (index < 0) return false;
        items.RemoveAt(index);
        return true;
    }

    public static DockViewSpec ViewSpec(DockViewMode mode) => mode switch
    {
        DockViewMode.List => new(0, 34, 20, 11.5, 28, 36),
        DockViewMode.BigIcon => new(112, 98, 48, 12.0, 46, 54),
        _ => new(86, 74, 28, 11.0, 36, 44)
    };
}
