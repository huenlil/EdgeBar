using EdgeBar.Core;
using EdgeBar.Core.Agents;

internal static class ProfileDirectoryTests
{
    public static async Task Run(string root, Action<string, bool> check)
    {
        string At(params string[] parts) => Path.Combine([root, "custom profiles", .. parts]);
        var variables = new Dictionary<string, string>
        {
            ["VSCODE_APPDATA"] = At("editors"), ["XDG_DATA_HOME"] = At("data"), ["XDG_CONFIG_HOME"] = At("config"),
            ["OPENCODE_CONFIG_DIR"] = At("open config"),
            ["OPENCODE_DB"] = At("db", "custom.db"),
            ["SAND_USER_DATA_DIR"] = At("sand"),
            ["CODEX_HOME"] = At("codex"), ["CLAUDE_CONFIG_DIR"] = At("claude")
        };
        string? Env(string name) => variables.GetValueOrDefault(name);
        var paths = new AgentPaths(At("home"), At("roaming"), At("local"), Env);
        var locations = DataLocations.Resolve(paths.Home, paths.Roaming, paths.Local, null, null).WithOverrides(paths.Home, Env);
        check("OpenCode custom database and editor profiles are evidence of installation",
            AgentHarnesses.Detected(AgentHarnesses.Find("opencode")!, paths, p => p == At("db", "custom.db"))
            && AgentHarnesses.Detected(AgentHarnesses.Find("cursor")!, paths, _ => false, app => app == "Cursor" ? At("custom") : null));

        var expected = new Dictionary<string, string>
        {
            ["cursor"] = At("home", ".cursor", "hooks.json"),
            ["opencode"] = At("open config", "plugins", "edgebar.js"),
            ["claude"] = At("claude", "settings.json"), ["codex"] = At("codex", "hooks.json"),
            ["antigravity"] = At("home", ".gemini", "config", "hooks.json"),
            ["commandcode"] = At("home", ".commandcode", "mods", CommandCodeMod.FileName)
        };
        const string cliPath = @"D:\test\edgebar-cli.exe";
        foreach (var (id, file) in expected)
        {
            var h = AgentHarnesses.Find(id)!;
            check($"{id} installs, checks and removes hooks in its own config directory",
                h.SettingsFile(paths) == file && AgentHookFiles.Install(h, paths, cliPath) is null && File.Exists(file)
                && AgentHookFiles.State(h, paths, cliPath) == HookState.Installed && AgentHookFiles.Uninstall(h, paths) is null
                && AgentHookFiles.State(h, paths, cliPath) == HookState.Missing);
        }
        variables.Remove("OPENCODE_CONFIG_DIR");
        check("XDG global plugins apply without an OpenCode override",
            paths.OpenCodeConfig == At("config", "opencode"));

        var desktop = new Desktop();
        using var service = new UsageService(desktop, locations);
        var settings = new AppSettings { Apps = [new AppEntry { QuotaSource = ProviderId.Cursor }] };
        settings.Normalize();
        await service.RefreshAsync(settings);
        check("Cursor resolves VSCODE_APPDATA when closed; Grok Bot has an independent data directory",
            desktop.Cursor == At("editors", "Cursor", "User", "globalStorage", "state.vscdb")
            && locations.GrokBotDirectory == At("sand"));
        desktop.Running = At("running");
        await service.RefreshAsync(settings);
        check("Cursor picks up the running profile on the next refresh",
            desktop.Cursor == At("running", "Cursor", "User", "globalStorage", "state.vscdb"));
    }

    private sealed class Desktop : IDesktopSources
    {
        public string? Running, Cursor;
        public string? UserDataDirectory(string app) => Running is null ? null : Path.Combine(Running, app);
        public string? ReadCursorToken(string database) { Cursor = database; return null; }
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => throw new NotSupportedException();
    }
}
