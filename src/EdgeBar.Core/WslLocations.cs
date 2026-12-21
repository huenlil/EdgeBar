using Microsoft.Win32;

namespace EdgeBar.Core;

public sealed record WslHome(string Distribution, string Claude, string Codex);

public static class WslLocations
{
    public static IReadOnlyList<string> Distributions()
    {
        var names = new List<string>();
        try
        {
            if (!OperatingSystem.IsWindows()) return names;
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
            if (key is null) return names;
            foreach (var id in key.GetSubKeyNames())
            {
                using var item = key.OpenSubKey(id);
                if (item?.GetValue("DistributionName") is string name && name.Length > 0 &&
                    !name.StartsWith("docker-desktop", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("rancher-desktop", StringComparison.OrdinalIgnoreCase))
                    names.Add(name);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return names;
    }

    public static string? DefaultDistribution()
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return null;
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
            if (key?.GetValue("DefaultDistribution") is not string id || id.Length == 0) return null;
            using var item = key.OpenSubKey(id);
            return item?.GetValue("DistributionName") is string name && name.Length > 0 ? name : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    public static IReadOnlyList<WslHome> Discover() =>
        Distributions().SelectMany(name => Homes(name, @"\\wsl.localhost\" + name)).ToList();

    public static IReadOnlyList<string> HomeDirectories(string distributionRoot)
    {
        var homes = new List<string> { Path.Combine(distributionRoot, "root") };
        try
        {
            var users = Path.Combine(distributionRoot, "home");
            if (Directory.Exists(users)) homes.AddRange(Directory.EnumerateDirectories(users));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return homes;
    }

    public static IReadOnlyList<WslHome> Homes(string distribution, string distributionRoot)
    {
        var result = new List<WslHome>();
        try
        {
            foreach (var home in HomeDirectories(distributionRoot))
            {
                var claude = Path.Combine(home, ".claude"); var codex = Path.Combine(home, ".codex");
                bool hasClaude = Directory.Exists(Path.Combine(claude, "projects")), hasCodex = Directory.Exists(codex);
                if (hasClaude || hasCodex) result.Add(new(distribution, hasClaude ? claude : "", hasCodex ? codex : ""));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return result;
    }
}
