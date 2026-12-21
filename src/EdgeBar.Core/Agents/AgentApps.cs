namespace EdgeBar.Core.Agents;

public static class AgentApps
{
    private static readonly Dictionary<string, string[]> s_ids = new(StringComparer.Ordinal)
    {
        ["claude"] = ["Claude_pzs8sxrjxfjjc!Claude"],
        ["codex"] = ["OpenAI.Codex_2p2nqsd0c76g0!App"],
        ["cursor"] = ["Anysphere.Cursor"],
        ["antigravity"] = ["electron.app.Antigravity", "Google.AntigravityIDE"],
        ["opencode"] = ["ai.opencode.desktop"],
        ["commandcode"] = ["ai.commandcode.desktop", "electron.app.Command Code"],
    };

    private static readonly Dictionary<string, string> s_harnessOf = s_ids.SelectMany(pair => pair.Value.Select(id => (Id: id, Harness: pair.Key)))
        .ToDictionary(entry => entry.Id, entry => entry.Harness, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<string> Ids(string harness) => s_ids.TryGetValue(harness, out var ids) ? ids : [];

    public static string? Harness(string? appId) => appId is { Length: > 0 } && s_harnessOf.TryGetValue(appId, out var harness) ? harness : null;
}
