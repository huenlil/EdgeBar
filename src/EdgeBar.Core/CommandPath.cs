namespace EdgeBar.Core;

public static class CommandPath
{
    public static bool Contains(string? path, string folder, Func<string, string>? expand = null)
    {
        string wanted = Normal(folder, expand);
        return wanted.Length > 0 && Entries(path).Any(entry => string.Equals(Normal(entry, expand), wanted, StringComparison.OrdinalIgnoreCase));
    }

    public static string With(string? path, string folder, Func<string, string>? expand = null)
    {
        string current = path ?? "";
        if (Normal(folder, expand).Length == 0 || Contains(current, folder, expand)) return current;
        string kept = current.TrimEnd(';', ' ');
        string entry = folder.Contains(';') ? '"' + folder + '"' : folder;
        return kept.Length == 0 ? entry : kept + ";" + entry;
    }

    public static string Without(string? path, string folder, Func<string, string>? expand = null)
    {
        string wanted = Normal(folder, expand);
        if (wanted.Length == 0) return path ?? "";
        return WithoutMatching(path, normalized => string.Equals(normalized, wanted, StringComparison.OrdinalIgnoreCase), expand);
    }

    public static string WithoutMatching(string? path, Func<string, bool> match, Func<string, string>? expand = null)
        => string.Join(";", Entries(path).Where(entry =>
        {
            string normalized = Normal(entry, expand);
            return normalized.Length == 0 || !match(normalized);
        }));

    private static readonly string[] AppExecutables = ["EdgeBar.exe", "edgebar-cli.exe"];

    public static bool MatchesAppFolder(string entry, string currentFolder, Func<string, string>? expand = null, Func<string, bool>? fileExists = null)
    {
        string normalized = Normal(entry, expand);
        if (normalized.Length == 0) return false;
        string current = Normal(currentFolder, expand);
        if (current.Length > 0 && string.Equals(normalized, current, StringComparison.OrdinalIgnoreCase))
            return true;
        if (normalized.EndsWith(@"\EdgeBar", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "EdgeBar", StringComparison.OrdinalIgnoreCase))
            return true;
        if (fileExists is not null)
        {
            foreach (string exe in AppExecutables)
            {
                if (fileExists(Path.Combine(normalized, exe)))
                    return true;
            }
        }
        return false;
    }

    public static bool ContainsAnyAppFolder(string? path, string currentFolder, Func<string, string>? expand = null, Func<string, bool>? fileExists = null)
        => Entries(path).Any(entry => MatchesAppFolder(entry, currentFolder, expand, fileExists));

    public static string WithoutAppFolders(string? path, string currentFolder, Func<string, string>? expand = null, Func<string, bool>? fileExists = null)
        => WithoutMatching(path, normalized => MatchesAppFolder(normalized, currentFolder, expand, fileExists), expand);

    public static IEnumerable<string> Entries(string? path)
    {
        if (string.IsNullOrEmpty(path)) yield break;
        int start = 0;
        bool quoted = false;
        for (int i = 0; i <= path.Length; i++)
        {
            if (i < path.Length && path[i] == '"') quoted = !quoted;
            if (i < path.Length && (path[i] != ';' || quoted)) continue;
            string entry = path[start..i].Trim();
            start = i + 1;
            if (entry.Length > 0) yield return entry;
        }
    }

    private static string Normal(string entry, Func<string, string>? expand)
    {
        string folder = entry.Trim().Trim('"').Trim();
        if (folder.Length == 0) return "";
        folder = (expand ?? Environment.ExpandEnvironmentVariables)(folder).Replace('/', '\\');
        while (folder.Length > 3 && folder[^1] == '\\') folder = folder[..^1];
        return folder;
    }
}
