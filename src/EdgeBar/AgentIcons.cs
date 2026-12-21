using System.IO;
using EdgeBar.Core.Agents;

namespace EdgeBar;

internal static class AgentIcons
{
    private const string Prefix = "agent:", BrandPrefix = "agent-";

    private static readonly Dictionary<string, Func<string[]>> s_sources = new(StringComparer.Ordinal)
    {
        ["claude"] = () => [.. Aumids("claude"), Brand("claude")],
        ["codex"] = () => [Brand("codex")],
        ["cursor"] = () => [.. Aumids("cursor"), Brand("cursor")],
        ["antigravity"] = () => [.. Aumids("antigravity"), Brand("antigravity")],
        ["opencode"] = () => [.. Aumids("opencode"), Brand("opencode")],
        ["commandcode"] = () => [.. Aumids("commandcode"), Brand("commandcode")],
    };

    private static readonly HashSet<string> s_brands = new(StringComparer.Ordinal) { "claude", "codex", "cursor", "antigravity", "opencode", "commandcode" };

    private static IEnumerable<string> Aumids(string harness) => AgentApps.Ids(harness).Select(id => "aumid:" + id);

    private static string Exe(Environment.SpecialFolder folder, params string[] parts) => "exe:" + Path.Combine([Environment.GetFolderPath(folder), .. parts]);

    private static string Home(string variable, params string[] parts) => "exe:" + AgentPaths.Current().Under(variable, parts);

    private static string Brand(string id) => "brand:" + BrandPrefix + id;

    public static bool IsBrand(string name) => name.StartsWith(BrandPrefix, StringComparison.Ordinal) && s_brands.Contains(name[BrandPrefix.Length..]);

    public static string? Ref(string harness) => s_sources.ContainsKey(harness) ? Prefix + harness : null;

    public static string? ForNotice(string? replaceKey) => AgentKeys.Harness(replaceKey) is { } harness ? Ref(harness) : null;

    public static string[]? Sources(string iconRef)
        => iconRef.StartsWith(Prefix, StringComparison.Ordinal) && s_sources.TryGetValue(iconRef[Prefix.Length..], out var sources) ? sources() : null;
}
