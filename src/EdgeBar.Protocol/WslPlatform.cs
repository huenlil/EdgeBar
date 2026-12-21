namespace EdgeBar.Protocol;

public static class WslPlatform
{
    public const string AgentName = "edgebar-agent";
    public static readonly string[] Rids = ["linux-x64", "linux-arm64", "linux-musl-x64", "linux-musl-arm64"];
    public const string LegacyRid = "linux-x64";

    public const string Probe = "printf '%s' \"$(uname -m 2>/dev/null)\"; for f in /lib64/ld-linux-x86-64.so.2 /lib/ld-linux-aarch64.so.1 /lib/ld-musl-x86_64.so.1 /lib/ld-musl-aarch64.so.1; do [ -e \"$f\" ] && printf ' %s' \"${f##*/}\"; done; echo";

    public static (string? Rid, string Machine, string Libc) Select(string? probe)
    {
        var parts = (probe ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string machine = parts.Length > 0 ? parts[0] : "";
        string? arch = machine.ToLowerInvariant() switch
        {
            "x86_64" or "amd64" => "x64",
            "aarch64" or "arm64" => "arm64",
            _ => null
        };
        if (arch is null) return (null, machine, "");
        var loaders = parts.Skip(1).ToHashSet(StringComparer.Ordinal);
        if (loaders.Contains(arch == "x64" ? "ld-linux-x86-64.so.2" : "ld-linux-aarch64.so.1")) return ("linux-" + arch, machine, "glibc");
        if (loaders.Contains(arch == "x64" ? "ld-musl-x86_64.so.1" : "ld-musl-aarch64.so.1")) return ("linux-musl-" + arch, machine, "musl");
        return (null, machine, "");
    }

    public static string AgentFile(string rid) => Path.Combine("wsl", rid, AgentName);
    public static string LegacyAgentFile => Path.Combine("wsl", AgentName);

    public static string? Find(string baseDirectory, string rid, Func<string, bool> exists)
    {
        var path = Path.Combine(baseDirectory, AgentFile(rid));
        if (exists(path)) return path;
        var legacy = Path.Combine(baseDirectory, LegacyAgentFile);
        return rid == LegacyRid && exists(legacy) ? legacy : null;
    }

    public static bool AnyPackaged(string baseDirectory, Func<string, bool> exists)
        => Rids.Any(rid => Find(baseDirectory, rid, exists) is not null);
}
