namespace EdgeBar.Protocol;

public static class LinuxIcons
{
    public static readonly string[] Trees = ["/usr/share/icons/", "/usr/share/pixmaps/"];
    public const int MaxLinks = 8;

    public static IEnumerable<string> Candidates(string icon)
    {
        if (icon.StartsWith('/')) { yield return icon; yield break; }
        foreach (var size in new[] { "48x48", "64x64", "32x32", "128x128" })
            yield return $"/usr/share/icons/hicolor/{size}/apps/{icon}.png";
        yield return $"/usr/share/pixmaps/{icon}.png";
    }

    public static string? Resolve(string? icon, Func<string, string?> linkTarget, Func<string, bool> exists)
    {
        if (string.IsNullOrEmpty(icon) || icon.Contains("://", StringComparison.Ordinal) || !icon.StartsWith('/') && icon.Contains('/')
            || icon.Split('/').Any(part => part is "." or "..")) return icon;
        foreach (var candidate in Candidates(icon))
        {
            if (linkTarget(candidate) is null)
            {
                if (exists(candidate)) return icon;
                continue;
            }
            if (Follow(candidate, linkTarget) is { } real && exists(real)) return real;
        }
        return icon;
    }

    public static string? Follow(string path, Func<string, string?> linkTarget)
    {
        if (!Within(path)) return null;
        for (int hop = 0; hop <= MaxLinks; hop++)
        {
            if (linkTarget(path) is not { } target) return path;
            if (target.Length == 0) return null;
            if (Normalize(target.StartsWith('/') ? target : path[..(path.LastIndexOf('/') + 1)] + target) is not { } next || !Within(next)) return null;
            path = next;
        }
        return null;
    }

    private static bool Within(string path) => Trees.Any(tree => path.StartsWith(tree, StringComparison.Ordinal) && path.Length > tree.Length);

    public static string? Normalize(string path)
    {
        var parts = new List<string>();
        foreach (var part in path.Split('/'))
        {
            if (part is "" or ".") continue;
            if (part == "..") { if (parts.Count == 0) return null; parts.RemoveAt(parts.Count - 1); continue; }
            parts.Add(part);
        }
        return "/" + string.Join('/', parts);
    }
}
