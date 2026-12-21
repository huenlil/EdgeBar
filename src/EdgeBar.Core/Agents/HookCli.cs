namespace EdgeBar.Core.Agents;

public static class HookCli
{
    public const string Variable = "EDGEBAR_HOOK_CLI";

    public static string Choose(string beside, string? variable, Func<string, bool> exists)
    {
        string named = (variable ?? "").Trim().Trim('"').Trim();
        if (named.Length == 0 || !Path.IsPathFullyQualified(named)) return beside;
        named = Path.GetFullPath(named);
        return Path.GetFileName(named).Equals("edgebar-cli.exe", StringComparison.OrdinalIgnoreCase) && exists(named) ? named : beside;
    }
}
