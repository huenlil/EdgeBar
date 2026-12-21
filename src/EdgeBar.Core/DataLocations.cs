namespace EdgeBar.Core;

public sealed record DataLocations(string ClaudeHome, string CodexHome, string CursorDatabase, string Roaming, string Local)
{
    public string PiSessions { get; init; } = "";
    public string CommandCodeHome { get; init; } = "";
    public IReadOnlyList<string> AntigravityConversations { get; init; } = [];
    public string OpenCodeData { get; init; } = "";
    public string OpenCodeDatabase { get; init; } = "";
    public string? EditorAppData { get; init; }
    public string? GrokBotDirectory { get; init; }
    public string HermesRoot { get; init; } = "";

    public static DataLocations Detect() => (Resolve(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"), Environment.GetEnvironmentVariable("CODEX_HOME"),
        piOverride: Environment.GetEnvironmentVariable("PI_CODING_AGENT_DIR"),
        piSessionOverride: Environment.GetEnvironmentVariable("PI_CODING_AGENT_SESSION_DIR"))
    with { HermesRoot = HermesUsage.Root(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetEnvironmentVariable("HERMES_HOME")) })
    .WithOverrides(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetEnvironmentVariable);

    internal DataLocations WithOverrides(string home, Func<string, string?> variable)
    {
        var xdg = variable("XDG_DATA_HOME");
        return WithOpenCode(home, xdg, variable("OPENCODE_DB")) with
        {
            EditorAppData = AbsolutePath(variable("VSCODE_APPDATA")),
            GrokBotDirectory = AbsolutePath(variable("SAND_USER_DATA_DIR")),
        };
    }

    public DataLocations WithOpenCode(string home, string? xdgData, string? database)
    {
        var data = OpenCodeUsage.DataFolder(home, xdgData);
        return this with
        {
            OpenCodeData = data, OpenCodeDatabase = OpenCodeUsage.Database(data, database)
        };
    }

    public static DataLocations Resolve(string home, string roaming, string local, string? claudeOverride, string? codexOverride, string? piOverride = null, string? piSessionOverride = null) => new(
        ConfigDirectory(claudeOverride, Path.Combine(home, ".claude")),
        ConfigDirectory(codexOverride, Path.Combine(home, ".codex")),
        Path.Combine(roaming, "Cursor", "User", "globalStorage", "state.vscdb"), roaming, local)
    {
        AntigravityConversations = AntigravityUsage.Folders(home),
        PiSessions = PiSessionDirectory(home, piOverride, piSessionOverride),
        CommandCodeHome = Path.Combine(home, ".commandcode"),
        OpenCodeData = OpenCodeUsage.DataFolder(home, null),
        OpenCodeDatabase = OpenCodeUsage.Database(OpenCodeUsage.DataFolder(home, null), null),
        HermesRoot = HermesUsage.Root(local, null)
    };

    internal static string? AbsolutePath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value)) return null;
        try { return Path.GetFullPath(value); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return null; }
    }

    private static string ConfigDirectory(string? value, string fallback) => AbsolutePath(value) ?? fallback;

    private static string PiSessionDirectory(string home, string? agent, string? sessions) =>
        !string.IsNullOrEmpty(sessions) ? PiDirectory(sessions, home) :
        Path.Combine(!string.IsNullOrEmpty(agent) ? PiDirectory(agent, home) : Path.Combine(home, ".pi", "agent"), "sessions");

    private static string PiDirectory(string value, string home)
    {
        if (OperatingSystem.IsWindows() && value.StartsWith('/') && !value.StartsWith("//", StringComparison.Ordinal) && !value.Contains('\\'))
        {
            var drive = System.Text.RegularExpressions.Regex.Match(value, @"^/(?:mnt/|cygdrive/)?([a-z])(?:/(.*))?$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (drive.Success) value = char.ToUpperInvariant(drive.Groups[1].Value[0]) + @":\" + drive.Groups[2].Value.Replace('/', '\\');
        }
        if (value == "~") value = home;
        else if (value.StartsWith("~/", StringComparison.Ordinal) || (OperatingSystem.IsWindows() && value.StartsWith(@"~\", StringComparison.Ordinal)))
            value = Path.Join(home, value[2..]);
        else if (value.StartsWith("file://", StringComparison.Ordinal)) value = new Uri(value).LocalPath;
        return Path.GetFullPath(value);
    }

    public IReadOnlyList<string> ClaudeDesktopProfiles()
    {
        var paths = new List<string> { Path.Combine(Roaming, "Claude") };
        void Add(string parent, string pattern, Func<IEnumerable<string>, IEnumerable<string>> profiles)
        {
            try
            {
                if (Directory.Exists(parent)) paths.AddRange(profiles(Directory.EnumerateDirectories(parent, pattern)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Add(Path.Combine(Local, "Packages"), "Claude_*", packages => packages.Select(package => Path.Combine(package, "LocalCache", "Roaming", "Claude")));
        Add(Path.Combine(Local, "Packages"), "AnthropicPBC.Claude_*", packages => packages.Select(package => Path.Combine(package, "LocalCache", "Roaming", "Claude")));
        Add(Path.Combine(Local, "Claude-Data"), "*", folders => folders.Where(HasConfig));
        return paths.Where(path => Directory.Exists(path) && (HasConfig(path) || !Left(path))).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(path => File.GetLastWriteTimeUtc(Path.Combine(path, "config.json"))).ToList();
    }

    private static bool HasConfig(string profile) => File.Exists(Path.Combine(profile, "config.json"));

    private static bool Left(string profile)
    {
        try { return Directory.EnumerateFiles(profile, ".user-data-left.*").Any(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
