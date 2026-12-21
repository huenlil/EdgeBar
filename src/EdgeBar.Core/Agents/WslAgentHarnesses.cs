using System.Text.Json.Serialization;

namespace EdgeBar.Core.Agents;

public sealed record WslAgentEntry(string HarnessId, string Distro, string Home)
{
    [JsonIgnore] public string Key => $"wsl:{Distro}:{Home}:{HarnessId}";
    [JsonIgnore] public string CliPath => Home.TrimEnd('/') + "/.local/bin/edgebar-cli";
    [JsonIgnore] public string AgentPath => Home.TrimEnd('/') + "/.local/share/edgebar/edgebar-agent";

    public string UncHome(string? wslRoot = null)
    {
        string root = wslRoot ?? (@"\\wsl.localhost\" + Distro);
        string relative = Home.Trim('/').Replace('/', Path.DirectorySeparatorChar);
        return relative.Length == 0 ? root : Path.Combine(root, relative);
    }

    public AgentPaths Paths(string? wslRoot = null) => new(UncHome(wslRoot), "", "", _ => null);

    public bool HasCliRuntime(string? wslRoot = null, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        string home = UncHome(wslRoot);
        return fileExists(Path.Combine(home, ".local", "bin", "edgebar-cli"))
            && fileExists(Path.Combine(home, ".local", "share", "edgebar", "edgebar-agent"));
    }
}

public enum WslInstalledState { Ready, MissingRuntime, Connected }

public static class WslAgentHarnesses
{
    public static string SeenKey(string distro, string harnessId) => $"wsl:{distro}:{harnessId}";

    public static WslInstalledState InstalledStatus(bool? hasCliRuntime, bool seen)
    {
        if (hasCliRuntime == false) return WslInstalledState.MissingRuntime;
        return seen ? WslInstalledState.Connected : WslInstalledState.Ready;
    }

    public static bool TryParseSeenKey(string key, out string distro, out string harnessId)
    {
        distro = ""; harnessId = "";
        if (!key.StartsWith("wsl:", StringComparison.Ordinal)) return false;
        int split = key.LastIndexOf(':');
        if (split <= 4 || split >= key.Length - 1) return false;
        string d = key[4..split].Trim(), h = key[(split + 1)..].Trim();
        if (d.Length == 0 || h.Length == 0) return false;
        distro = d; harnessId = h;
        return true;
    }

    public static IReadOnlyList<string> TargetDistributions(IEnumerable<string> installed, IEnumerable<string> enabled)
    {
        var distinct = installed.Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase);
        var allowed = enabled.Where(d => !string.IsNullOrWhiteSpace(d)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. distinct.Where(allowed.Contains)];
    }

    public static List<WslAgentEntry> RunningEntries(IEnumerable<WslAgentEntry> entries, IReadOnlySet<string> runningDistributions)
        => entries.Where(e => runningDistributions.Contains(e.Distro)).ToList();

    public static IReadOnlyList<(string LinuxHome, string UncHome)> Homes(string distributionRoot)
    {
        var homes = new List<(string, string)>();
        try
        {
            string rootHome = Path.Combine(distributionRoot, "root");
            if (Directory.Exists(rootHome)) homes.Add(("/root", rootHome));
            string users = Path.Combine(distributionRoot, "home");
            if (Directory.Exists(users))
            {
                foreach (var dir in Directory.EnumerateDirectories(users).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                {
                    string name = Path.GetFileName(dir);
                    if (!string.IsNullOrEmpty(name)) homes.Add(("/home/" + name, dir));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return homes;
    }

    public static IEnumerable<string> Evidence(AgentHarness harness, string uncHome) => harness.Id switch
    {
        "claude" => [P(uncHome, ".claude", "settings.json"), P(uncHome, ".claude", "projects"), P(uncHome, ".local", "bin", "claude")],
        "codex" => [P(uncHome, ".codex", "config.toml"), P(uncHome, ".codex", "sessions"), P(uncHome, ".codex", "hooks.json"), P(uncHome, ".local", "bin", "codex")],
        "antigravity" => [P(uncHome, ".local", "bin", "agy"), P(uncHome, ".gemini", "antigravity"), P(uncHome, ".gemini", "antigravity-cli"), P(uncHome, ".gemini", "antigravity-ide"), P(uncHome, ".gemini", "config", "hooks.json")],
        "cursor" => [P(uncHome, ".cursor", "cli-config.json"), P(uncHome, ".cursor", "hooks.json"), P(uncHome, ".local", "bin", "cursor-agent")],
        "opencode" => [P(uncHome, ".config", "opencode"), P(uncHome, ".local", "share", "opencode", "opencode.db"), P(uncHome, ".local", "bin", "opencode"), P(uncHome, ".opencode", "bin", "opencode")],
        "commandcode" => [P(uncHome, ".commandcode", "auth.json"), P(uncHome, ".commandcode", "projects")],
        _ => []
    };

    private static string P(params string[] parts) => Path.Combine(parts);

    public static bool Detected(AgentHarness harness, string uncHome, Func<string, bool> exists)
        => Evidence(harness, uncHome).Any(exists);

    public static List<WslAgentEntry> Discover(IEnumerable<string> distributions, Func<string, string>? rootOf = null, Func<string, bool>? exists = null)
    {
        rootOf ??= d => @"\\wsl.localhost\" + d;
        exists ??= p => File.Exists(p) || Directory.Exists(p);
        var found = new List<WslAgentEntry>();
        foreach (var distro in distributions)
        {
            if (string.IsNullOrWhiteSpace(distro)) continue;
            foreach (var (linuxHome, uncHome) in Homes(rootOf(distro)))
            {
                foreach (var harness in AgentHarnesses.All)
                    if (Detected(harness, uncHome, exists)) found.Add(new WslAgentEntry(harness.Id, distro, linuxHome));
            }
        }
        return found;
    }

    public static string SettingsFile(WslAgentEntry entry, AgentHarness harness, string? wslRoot = null)
        => harness.SettingsFile(entry.Paths(wslRoot));

    public static string DisplayFile(WslAgentEntry entry, AgentHarness harness)
    {
        string uncHome = entry.UncHome();
        string full = harness.SettingsFile(entry.Paths());
        if (full.StartsWith(uncHome + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return entry.Distro + ": ~/" + full[(uncHome.Length + 1)..].Replace('\\', '/');
        return entry.Distro + ": " + full;
    }

    public static HookState State(WslAgentEntry entry, AgentHarness harness, string? wslRoot = null)
        => AgentHookFiles.State(harness, entry.Paths(wslRoot), entry.CliPath);

    public static string? Install(WslAgentEntry entry, AgentHarness harness, string? wslRoot = null)
        => AgentHookFiles.Install(harness, entry.Paths(wslRoot), entry.CliPath);

    public static string? Uninstall(WslAgentEntry entry, AgentHarness harness, string? wslRoot = null)
        => AgentHookFiles.Uninstall(harness, entry.Paths(wslRoot));
}
