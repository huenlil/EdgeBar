using System.Text.Json;
using System.Text.Json.Nodes;
using EdgeBar.Protocol;
using JValue = System.Text.Json.Nodes.JsonValue;

namespace EdgeBar.Core.Agents;

public enum HookCommandStyle
{
    Exec,
    Cmd,
    PowerShell,
    Shell,
    Process
}

public enum HookFileShape
{
    Nested,
    Flat,
    Named,
    Events,
    PluginFile,
    Toml
}

public sealed record AgentPlugin(string Marker, Func<string, string> Text)
{
    public bool Ours(string? text) => text is not null && text.StartsWith(Marker, StringComparison.Ordinal);
}

public sealed record PluginRegistration(Func<AgentPaths, string> File, Func<string?, string, string?> Installed, Func<string, string> Removed, Func<string?, string, HookState> State);

public sealed record HookEntry(string Event, string? Matcher, bool Waits, bool Inline = false, int Timeout = 10);

public enum AgentAnswer
{
    None,
    Notice,
    Both,
    Choice
}

public sealed record AgentForm(Func<string>? Name, AgentAnswer Approvals, AgentAnswer Questions, Func<string>? QuestionsNote = null);

public sealed record AgentHarness(
    string Id, string Name, string Format, Func<string> Components,
    Func<AgentPaths, string> SettingsFile,
    Func<AgentPaths, IEnumerable<string>> Evidence,
    HookFileShape Shape, HookCommandStyle Style, IReadOnlyList<HookEntry> Hooks,
    bool Approvals, bool Questions,
    IReadOnlyList<Func<string>>? AfterInstall = null,
    bool Async = true,
    AgentPlugin? Plugin = null,
    bool Versioned = false,
    bool Tells = false,
    IReadOnlyList<AgentForm>? Forms = null,
    PluginRegistration? Registration = null)
{
    public bool HoldsApprovals => Approvals && AgentHook.ApprovalHolds(Format, Id);
    public bool HoldsQuestions => Questions && AgentHook.QuestionHolds(Format, Id);

    public IReadOnlyList<Func<string>> Steps => AfterInstall ?? [];

    public IReadOnlyList<AgentForm> Rows => Forms ?? [new(null, Answer(Approvals, HoldsApprovals), Answer(Questions, HoldsQuestions))];

    private AgentAnswer Answer(bool answers, bool holds) => answers ? (holds ? AgentAnswer.Choice : AgentAnswer.Both) : Tells ? AgentAnswer.Notice : AgentAnswer.None;
}

public sealed record AgentPaths(string Home, string Roaming, string Local, Func<string, string?> Variable)
{
    public static AgentPaths Current() => new(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetEnvironmentVariable);

    public string Under(string? variable, params string[] parts)
        => variable is not null && DataLocations.AbsolutePath(Variable(variable)) is { } set ? Path.Combine([set, .. parts.Skip(1)]) : Path.Combine([Home, .. parts]);

    internal string EditorData(string name) => Path.Combine(DataLocations.AbsolutePath(Variable("VSCODE_APPDATA")) ?? Roaming, name);

    internal string OpenCodeConfig => DataLocations.AbsolutePath(Variable("OPENCODE_CONFIG_DIR"))
        ?? Under("XDG_CONFIG_HOME", ".config", "opencode");

    public IEnumerable<string> OnPath(string file) => (Variable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(folder => folder.Trim('"')).Where(Path.IsPathFullyQualified).Select(folder => Path.Combine(folder, file));
}

public enum HookState { Missing, Installed, Outdated, Unreadable }

public static class AgentHarnesses
{
    public const int WaitingTimeoutSeconds = (int)(NoticeProtocol.MaxTimeoutMs / 1000) + 60;
    public const string HookName = "edgebar";

    private static readonly HookEntry[] ClaudeHooks =
    [
        new("SessionStart", null, false), new("UserPromptSubmit", null, false), new("PostToolUse", "*", false), new("Stop", null, false), new("StopFailure", null, false),
        new("Notification", null, false), new("SessionEnd", null, false), new("PermissionRequest", "*", true)
    ];

    private static readonly HookEntry[] ClaudeLikeHooks =
    [
        new("SessionStart", null, false), new("UserPromptSubmit", null, false), new("PostToolUse", "*", false), new("Stop", null, false),
        new("Notification", null, false), new("SessionEnd", null, false),
        new("PermissionRequest", "*", true), new("PreToolUse", "AskUserQuestion", true)
    ];

    private static readonly HookEntry[] CodexHooks =
    [
        new("SessionStart", null, false), new("UserPromptSubmit", null, false), new("PostToolUse", null, false), new("Stop", null, false),
        new("SessionEnd", null, false, Inline: true, Timeout: 3), new("Interrupt", null, false, Timeout: 3),
        new("PreToolUse", "request_user_input", false), new("PermissionRequest", null, true)
    ];

    private static readonly HookEntry[] CursorHooks =
    [
        new("sessionStart", null, false), new("beforeSubmitPrompt", null, false), new("postToolUse", null, false), new("stop", null, false), new("sessionEnd", null, false)
    ];

    private static readonly HookEntry[] ZCodeHooks =
    [
        new("SessionStart", null, false), new("UserPromptSubmit", null, false), new("PostToolUse", null, false), new("PostToolUseFailure", null, false), new("Stop", null, false),
        new("PermissionRequest", null, true), new("PreToolUse", "AskUserQuestion", true)
    ];

    private static readonly HookEntry[] CodeBuddyHooks =
    [
        new("SessionStart", null, false), new("UserPromptSubmit", null, false), new("PostToolUse", "*", false), new("Stop", null, false),
        new("Notification", null, false), new("SessionEnd", null, false), new("PermissionRequest", "*", true)
    ];

    private static readonly HookEntry[] KimiHooks =
    [
        new("SessionStart", null, false), new("UserPromptSubmit", null, false), new("PostToolUse", null, false), new("PostToolUseFailure", null, false),
        new("PermissionRequest", null, false), new("PermissionResult", null, false), new("PreToolUse", "^AskUserQuestion$", false),
        new("Stop", null, false), new("StopFailure", null, false), new("Interrupt", null, false), new("SessionEnd", null, false)
    ];

    private static readonly HookEntry[] TraeHooks =
    [
        new("SessionStart", null, false), new("UserPromptSubmit", null, false), new("PostToolUse", null, false), new("Stop", null, false), new("Notification", null, false)
    ];

    private static readonly HookEntry[] AntigravityHooks =
    [
        new("SessionStart", null, false), new("PreInvocation", null, false), new("Stop", null, false), new("PreToolUse", "ask_question", false)
    ];

    private static AgentHarness ClaudeLike(string id, string name, Func<string> components, string folder, string? variable, Func<AgentPaths, IEnumerable<string>> evidence,
        IReadOnlyList<AgentForm>? forms = null)
        => new(id, name, AgentHookFormats.Claude, components, p => Path.Combine(p.Under(variable, folder), "settings.json"), evidence,
            HookFileShape.Nested, HookCommandStyle.Shell, ClaudeLikeHooks, Approvals: true, Questions: true, Async: false, Forms: forms);

    private static Func<string>[] Restart(string name) => [() => Loc.S("agentharnesses.restart", name)];

    public static IReadOnlyList<AgentHarness> All { get; } =
    [
        new("claude", "Claude Code", AgentHookFormats.Claude, () => Loc.S("agentharnesses.cli_desktop_app_ide_extensions"),
            p => Path.Combine(p.Under("CLAUDE_CONFIG_DIR", ".claude"), "settings.json"),
            p => [Path.Combine(p.Under("CLAUDE_CONFIG_DIR", ".claude"), "settings.json"), Path.Combine(p.Under("CLAUDE_CONFIG_DIR", ".claude"), "projects"), Path.Combine(p.Home, ".local", "bin", "claude.exe"), .. p.OnPath("claude.exe")],
            HookFileShape.Nested, HookCommandStyle.Exec, ClaudeHooks, Approvals: true, Questions: true),
        new("codex", "Codex", AgentHookFormats.Codex, () => Loc.S("agentharnesses.cli_desktop_app"),
            p => Path.Combine(p.Under("CODEX_HOME", ".codex"), "hooks.json"),
            p => [Path.Combine(p.Under("CODEX_HOME", ".codex"), "config.toml"), Path.Combine(p.Under("CODEX_HOME", ".codex"), "sessions")],
            HookFileShape.Nested, HookCommandStyle.PowerShell, CodexHooks, Approvals: true, Questions: false,
            AfterInstall: [() => Loc.S("agentharnesses.in_codex_enter_hooks_desktop_app")],
            Forms: [new(null, AgentAnswer.Choice, AgentAnswer.Notice, () => Loc.S("agentharnesses.the_island_tells_you_when_it"))]),
        new("antigravity", "Antigravity", AgentHookFormats.Antigravity, () => Loc.S("agentharnesses.desktop_app_ide_cli"),
            p => Path.Combine(p.Home, ".gemini", "config", "hooks.json"),
            p => [Path.Combine(p.Local, "agy", "bin", "agy.exe"), Path.Combine(p.Local, "Programs", "antigravity", "Antigravity.exe"), Path.Combine(p.Home, ".gemini", "antigravity"), Path.Combine(p.Home, ".gemini", "antigravity-ide"), Path.Combine(p.Home, ".gemini", "antigravity-cli")],
            HookFileShape.Named, HookCommandStyle.Cmd, AntigravityHooks, Approvals: false, Questions: false, Forms: [new(null, AgentAnswer.None, AgentAnswer.Notice)]),
        new("cursor", "Cursor", AgentHookFormats.Cursor, () => Loc.S("agentharnesses.editor_cli"),
            p => Path.Combine(p.Home, ".cursor", "hooks.json"),
            p => [Path.Combine(p.Local, "Programs", "cursor", "Cursor.exe"), Path.Combine(p.Home, ".cursor", "cli-config.json"), Path.Combine(p.Home, ".cursor", "hooks.json"), Path.Combine(p.EditorData("Cursor"), "User", "globalStorage", "state.vscdb"), .. p.OnPath("cursor-agent.cmd"), .. p.OnPath("cursor-agent.exe"), .. p.OnPath("cursor.cmd")],
            HookFileShape.Flat, HookCommandStyle.PowerShell, CursorHooks, Approvals: false, Questions: false, Versioned: true),
        new("opencode", "OpenCode", AgentHookFormats.OpenCode, () => Loc.S("agentharnesses.cli_desktop_app"),
            p => Path.Combine(p.OpenCodeConfig, "plugins", OpenCodePlugin.FileName),
            p => [p.OpenCodeConfig, OpenCodeUsage.Database(OpenCodeUsage.DataFolder(p.Home, p.Variable("XDG_DATA_HOME")), p.Variable("OPENCODE_DB")),
                .. p.OnPath("opencode.cmd"), .. p.OnPath("opencode.exe")],
            HookFileShape.PluginFile, HookCommandStyle.Exec, [], Approvals: true, Questions: true, Plugin: OpenCodePlugin.Plugin, AfterInstall: Restart("OpenCode"),
            Forms: [new(() => "1.x", AgentAnswer.Both, AgentAnswer.Both), new(() => "2.x", AgentAnswer.Both, AgentAnswer.Notice)]),
        new("commandcode", "Command Code", AgentHookFormats.Claude, () => Loc.S("agentharnesses.desktop_app_cli"),
            p => Path.Combine(p.Home, ".commandcode", "mods", CommandCodeMod.FileName),
            p => [Path.Combine(p.Home, ".commandcode", "auth.json"), Path.Combine(p.Home, ".commandcode", "projects")],
            HookFileShape.PluginFile, HookCommandStyle.Exec, [], Approvals: true, Questions: true, Plugin: CommandCodeMod.Plugin,
            AfterInstall: [() => Loc.S("agentharnesses.start_a_new_session_in_command")])
    ];

    public static AgentHarness? Find(string id) => All.FirstOrDefault(h => h.Id == id);

    public static bool MarkSeen(string id, AppSettings current, IEnumerable<AppSettings> cached)
    {
        bool known = Find(id) is not null || (WslAgentHarnesses.TryParseSeenKey(id, out _, out var wslHarness) && Find(wslHarness) is not null);
        if (current.AgentHarnessesSeen.Contains(id) || !known) return false;
        current.AgentHarnessesSeen.Add(id);
        foreach (var settings in cached)
            if (!settings.AgentHarnessesSeen.Contains(id)) settings.AgentHarnessesSeen.Add(id);
        return true;
    }

    public static bool Detected(AgentHarness harness, AgentPaths paths, Func<string, bool> exists, Func<string, string?>? runningData = null)
    {
        if (harness.Evidence(paths).Any(exists)) return true;
        if (runningData is null) return false;
        return harness.Id switch
        {
            "cursor" => runningData("Cursor") is not null,
            _ => false
        };
    }

    internal static bool IsPosixPath(string path) => path.StartsWith('/');

    private static bool IsCliExecutable(string path)
    {
        string trimmed = path.Trim().Trim('"', '\'');
        if (trimmed.Length == 0) return false;
        string name = Path.GetFileName(trimmed.Replace('/', '\\'));
        return name.Equals("edgebar-cli.exe", StringComparison.OrdinalIgnoreCase)
            || name.Equals("edgebar-cli", StringComparison.OrdinalIgnoreCase);
    }

    private static string QuotePosix(string value)
    {
        bool quote = value.Length == 0;
        foreach (char c in value)
            if (char.IsWhiteSpace(c) || "'\"\\$`;&|()<>*?[]".Contains(c)) { quote = true; break; }
        return quote ? "'" + value.Replace("'", "'\\''") + "'" : value;
    }

    public static string[] Arguments(AgentHarness harness) => harness.Format == harness.Id && AgentHookFormats.DefaultName(harness.Format) == harness.Name
        ? ["hook", harness.Format] : ["hook", harness.Format, "--name", harness.Name, "--id", harness.Id];

    public static string CommandLine(AgentHarness harness, string cliPath)
    {
        string args = string.Join(' ', Arguments(harness).Select(a => a.Contains(' ') ? "\"" + a + "\"" : a));
        if (IsPosixPath(cliPath)) return QuotePosix(cliPath) + " " + args;
        bool spaces = cliPath.Contains(' ');
        return harness.Style switch
        {
            HookCommandStyle.PowerShell => (spaces ? "& '" + cliPath.Replace("'", "''") + "'" : cliPath) + " " + args,
            HookCommandStyle.Shell => (spaces ? "\"" + cliPath.Replace('\\', '/') + "\"" : cliPath.Replace('\\', '/')) + " " + args,
            _ => (spaces ? "\"" + cliPath + "\"" : cliPath) + " " + args
        };
    }

    public static bool Ours(JsonNode? hook)
    {
        if (hook is not JsonObject handler) return false;
        string command = handler["command"] is JValue value && value.TryGetValue(out string? text) ? text : "";
        if (handler["args"] is JsonArray args)
            return IsCliExecutable(command) && args.Count > 0 && args[0] is JValue first && first.TryGetValue(out string? word) && word == "hook";
        return Ours(command);
    }

    public static bool Ours(string command)
    {
        var span = command.AsSpan().TrimStart();
        if (span.Length > 1 && span[0] == '&' && char.IsWhiteSpace(span[1]))
            span = span[1..].TrimStart();
        if (span.IsEmpty) return false;

        string token;
        int restAt;
        if (span[0] == '\'')
        {
            var sb = new System.Text.StringBuilder();
            int i = 1;
            bool closed = false;
            while (i < span.Length)
            {
                if (span[i] == '\'')
                {
                    if (i + 1 < span.Length && span[i + 1] == '\'') { sb.Append('\''); i += 2; continue; }
                    if (i + 3 < span.Length && span[i + 1] == '\\' && span[i + 2] == '\'' && span[i + 3] == '\'') { sb.Append('\''); i += 4; continue; }
                    i++;
                    closed = true;
                    break;
                }
                sb.Append(span[i++]);
            }
            if (!closed) return false;
            token = sb.ToString();
            restAt = i;
        }
        else if (span[0] == '"')
        {
            var sb = new System.Text.StringBuilder();
            int i = 1;
            bool closed = false;
            while (i < span.Length)
            {
                if (span[i] == '\\' && i + 1 < span.Length && span[i + 1] == '"') { sb.Append('"'); i += 2; continue; }
                if (span[i] == '"') { i++; closed = true; break; }
                sb.Append(span[i++]);
            }
            if (!closed) return false;
            token = sb.ToString();
            restAt = i;
        }
        else
        {
            int i = 0;
            while (i < span.Length && !char.IsWhiteSpace(span[i])) i++;
            token = span[..i].ToString();
            restAt = i;
        }

        return IsCliExecutable(token) && restAt < span.Length && char.IsWhiteSpace(span[restAt]) && span[restAt..].TrimStart().StartsWith("hook ", StringComparison.Ordinal);
    }

    public static JsonObject? Parse(string? text, out bool unreadable)
    {
        unreadable = false;
        if (string.IsNullOrWhiteSpace(text)) return new JsonObject();
        try { return JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject ?? Fail(out unreadable); }
        catch (JsonException) { return Fail(out unreadable); }
    }

    private static JsonObject? Fail(out bool unreadable) { unreadable = true; return null; }

    public static HookState State(AgentHarness harness, string? text, string cliPath)
    {
        if (harness.Plugin is { } plugin)
            return text is null ? HookState.Missing : text == plugin.Text(cliPath) ? HookState.Installed : plugin.Ours(text) ? HookState.Outdated : HookState.Unreadable;
        if (harness.Shape == HookFileShape.Toml) return TomlHooks.State(harness, text, cliPath);
        if (Parse(text, out bool unreadable) is not { } root) return unreadable ? HookState.Unreadable : HookState.Missing;
        var expected = Install(harness, root.DeepClone().AsObject(), cliPath);
        var found = Ours(harness, root);
        if (found.Count == 0) return HookState.Missing;
        var wanted = Ours(harness, expected);
        return found.Count == wanted.Count && found.Zip(wanted).All(pair => JsonNode.DeepEquals(pair.First, pair.Second)) ? HookState.Installed : HookState.Outdated;
    }

    public static string? Installed(AgentHarness harness, string? text, string cliPath)
        => harness.Plugin is { } plugin ? (text is null || plugin.Ours(text) ? plugin.Text(cliPath) : null)
            : harness.Shape == HookFileShape.Toml ? TomlHooks.Installed(harness, text, cliPath)
            : Parse(text, out _) is { } root ? Write(Install(harness, root, cliPath), IsPosixPath(cliPath)) : null;

    public static string? Removed(AgentHarness harness, string? text)
        => harness.Plugin is { } plugin ? (text is null || plugin.Ours(text) ? "" : null)
            : harness.Shape == HookFileShape.Toml ? TomlHooks.Removed(text ?? "")
            : Parse(text, out _) is { } root ? Write(Remove(harness, root), text is not null && !text.Contains("\r\n", StringComparison.Ordinal) && text.Contains('\n')) : null;

    private static string Write(JsonObject root, bool posix = false)
    {
        string json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return posix ? json.Replace("\r\n", "\n") + "\n" : json + Environment.NewLine;
    }

    private static JsonObject Events(AgentHarness harness, JsonObject root)
    {
        if (harness.Shape == HookFileShape.Events)
        {
            if (root["hooks"] is not JsonObject block) root["hooks"] = block = new JsonObject();
            block["enabled"] = true;
            if (block["events"] is not JsonObject inner) block["events"] = inner = new JsonObject();
            return inner;
        }
        string key = harness.Shape == HookFileShape.Named ? HookName : "hooks";
        if (root[key] is not JsonObject events) root[key] = events = harness.Shape == HookFileShape.Named ? new JsonObject { ["enabled"] = true } : new JsonObject();
        return events;
    }

    private static JsonObject Install(AgentHarness harness, JsonObject root, string cliPath)
    {
        Remove(harness, root);
        if (harness.Versioned) root["version"] ??= 1;
        var hooks = Events(harness, root);
        foreach (var entry in harness.Hooks)
        {
            if (hooks[entry.Event] is not JsonArray list) hooks[entry.Event] = list = new JsonArray();
            bool direct = harness.Shape == HookFileShape.Flat || harness.Shape == HookFileShape.Named && entry.Matcher is null;
            list.Add(direct ? Handler(harness, entry, cliPath) : Group(harness, entry, cliPath));
        }
        return root;
    }

    private static JsonObject Group(AgentHarness harness, HookEntry entry, string cliPath)
    {
        var group = new JsonObject();
        if (entry.Matcher is not null) group["matcher"] = entry.Matcher;
        group["hooks"] = new JsonArray(Handler(harness, entry, cliPath));
        return group;
    }

    private static JsonObject Handler(AgentHarness harness, HookEntry entry, string cliPath)
    {
        var handler = new JsonObject();
        if (harness.Shape != HookFileShape.Flat) handler["type"] = "command";
        if (harness.Style == HookCommandStyle.Process)
        {
            handler["type"] = "process";
            handler["command"] = cliPath;
            handler["args"] = new JsonArray([.. Arguments(harness).Select(a => (JsonNode)JValue.Create(a)!)]);
            handler["timeoutMs"] = (entry.Waits ? WaitingTimeoutSeconds : entry.Timeout) * 1000;
            return handler;
        }
        if (harness.Style == HookCommandStyle.Exec)
        {
            handler["command"] = cliPath;
            handler["args"] = new JsonArray([.. Arguments(harness).Select(a => (JsonNode)JValue.Create(a)!)]);
        }
        else handler["command"] = CommandLine(harness, cliPath);
        if (entry.Waits) handler["timeout"] = WaitingTimeoutSeconds;
        else if (harness.Shape == HookFileShape.Nested && harness.Async && !entry.Inline) { handler["async"] = true; handler["timeout"] = entry.Timeout; }
        else handler["timeout"] = entry.Timeout;
        if (entry.Matcher is not null && harness.Shape == HookFileShape.Flat) handler["matcher"] = entry.Matcher;
        return handler;
    }

    private static JsonObject Remove(AgentHarness harness, JsonObject root)
    {
        if (harness.Shape == HookFileShape.Named)
        {
            if (root[HookName] is JsonObject own && (Handlers(own).Any(Ours) || own.All(p => p.Key == "enabled"))) root.Remove(HookName);
            return root;
        }
        var block = root["hooks"] as JsonObject;
        var hooks = harness.Shape == HookFileShape.Events ? block?["events"] as JsonObject : block;
        if (hooks is null) return root;
        foreach (var (name, value) in hooks.ToList())
        {
            if (value is not JsonArray list) continue;
            foreach (var item in list.ToList())
            {
                if (harness.Shape == HookFileShape.Flat || item is JsonObject && item["hooks"] is null) { if (Ours(item)) list.Remove(item); continue; }
                if (item?["hooks"] is not JsonArray handlers) continue;
                foreach (var handler in handlers.ToList()) if (Ours(handler)) handlers.Remove(handler);
                if (handlers.Count == 0) list.Remove(item);
            }
            if (list.Count == 0) hooks.Remove(name);
        }
        if (harness.Shape == HookFileShape.Events)
        {
            if (hooks.Count == 0) block!.Remove("events");
            if (block!.All(p => p.Key == "enabled")) root.Remove("hooks");
            return root;
        }
        if (hooks.Count == 0) root.Remove("hooks");
        return root;
    }

    private static IEnumerable<JsonNode?> Handlers(JsonObject events)
        => events.Where(p => p.Value is JsonArray).SelectMany(p => ((JsonArray)p.Value!).SelectMany(item => item?["hooks"] is JsonArray inner ? inner.AsEnumerable() : new[] { item }));

    private static List<JsonNode> Ours(AgentHarness harness, JsonObject root)
    {
        var found = new List<JsonNode>();
        var container = root[harness.Shape == HookFileShape.Named ? HookName : "hooks"];
        if ((harness.Shape == HookFileShape.Events ? container?["events"] : container) is not JsonObject hooks) return found;
        foreach (var (name, value) in hooks)
        {
            if (value is not JsonArray list) continue;
            foreach (var item in list)
            {
                if (item is JsonObject && item["hooks"] is null) { if (Ours(item)) found.Add(new JsonObject { ["event"] = name, ["hook"] = item.DeepClone() }); continue; }
                if (item?["hooks"] is not JsonArray handlers) continue;
                foreach (var handler in handlers)
                    if (Ours(handler)) found.Add(new JsonObject { ["event"] = name, ["matcher"] = item["matcher"]?.DeepClone(), ["hook"] = handler!.DeepClone() });
            }
        }
        if (harness.Shape == HookFileShape.Events && found.Count > 0) found.Add(new JsonObject { ["enabled"] = container?["enabled"]?.DeepClone() });
        return [.. found.OrderBy(n => n.ToJsonString(), StringComparer.Ordinal)];
    }
}

internal static class TomlHooks
{
    private static readonly string[] Keys = ["event", "matcher", "command", "timeout"];

    public static HookState State(AgentHarness harness, string? text, string cliPath)
    {
        if (text is null) return HookState.Missing;
        var lines = Lines(text);
        var ours = Ours(lines);
        if (ours.Count == 0) return HookState.Missing;
        var expected = Tables(harness, cliPath);
        var found = ours.Select(range => lines[range.Start..range.End].Select(line => line.Trim()).ToArray()).ToList();
        return found.Count == expected.Count && found.Zip(expected).All(pair => pair.First.SequenceEqual(pair.Second)) ? HookState.Installed : HookState.Outdated;
    }

    public static string? Installed(AgentHarness harness, string? text, string cliPath)
    {
        string kept = Removed(text ?? "");
        if (Lines(kept).TakeWhile(line => !line.TrimStart().StartsWith('[')).Any(line => Key(line) == "hooks")) return null;
        string newline = text is { Length: > 0 } ? Newline(text) : AgentHarnesses.IsPosixPath(cliPath) ? "\n" : Environment.NewLine;
        var builder = new System.Text.StringBuilder(kept.TrimEnd());
        foreach (var table in Tables(harness, cliPath))
        {
            if (builder.Length > 0) builder.Append(newline).Append(newline);
            builder.Append(string.Join(newline, table));
        }
        return builder.Append(newline).ToString();
    }

    public static string Removed(string text)
    {
        var lines = Lines(text);
        var ours = Ours(lines);
        if (ours.Count == 0) return text;
        var keep = new List<string>();
        int at = 0;
        foreach (var (start, end) in ours)
        {
            keep.AddRange(lines[at..start]);
            while (keep.Count > 0 && keep[^1].Trim().Length == 0) keep.RemoveAt(keep.Count - 1);
            at = end;
            while (at < lines.Length && lines[at].Trim().Length == 0) at++;
            if (at < lines.Length && keep.Count > 0) keep.Add("");
        }
        keep.AddRange(lines[at..]);
        while (keep.Count > 0 && keep[^1].Trim().Length == 0) keep.RemoveAt(keep.Count - 1);
        string newline = Newline(text);
        return keep.Count == 0 ? "" : string.Join(newline, keep) + newline;
    }

    private static string Newline(string? text) => text is { Length: > 0 } ? (text.Contains("\r\n") ? "\r\n" : "\n") : Environment.NewLine;

    private static string[] Lines(string text) => [.. text.Split('\n').Select(line => line.TrimEnd('\r'))];

    private static List<string[]> Tables(AgentHarness harness, string cliPath) => [.. harness.Hooks.Select(entry => (string[])
    [
        "[[hooks]]", "event = " + Basic(entry.Event), .. entry.Matcher is { } matcher ? new[] { "matcher = " + Basic(matcher) } : [],
        "command = " + Basic(AgentHarnesses.CommandLine(harness, cliPath)), "timeout = " + (entry.Waits ? Math.Min(600, AgentHarnesses.WaitingTimeoutSeconds) : entry.Timeout)
    ])];

    private static List<(int Start, int End)> Ours(string[] lines)
    {
        var found = new List<(int, int)>();
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Trim() != "[[hooks]]") continue;
            int end = i + 1;
            bool ours = false;
            for (; end < lines.Length && Key(lines[end]) is { } key && Keys.Contains(key); end++)
                if (key == "command" && AgentHarnesses.Ours(Value(lines[end]))) ours = true;
            if (ours) found.Add((i, end));
            i = end - 1;
        }
        return found;
    }

    private static string? Key(string line)
    {
        int equals = line.IndexOf('=');
        string key = equals > 0 ? line[..equals].Trim() : "";
        return key.Length > 0 && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ? key : null;
    }

    private static string Value(string line)
    {
        string value = line[(line.IndexOf('=') + 1)..].Trim();
        if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'') return value[1..^1];
        if (value.Length < 2 || value[0] != '"') return value;
        var text = new System.Text.StringBuilder();
        for (int i = 1; i < value.Length && value[i] != '"'; i++) text.Append(value[i] == '\\' && i + 1 < value.Length ? value[++i] : value[i]);
        return text.ToString();
    }

    private static string Basic(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}

public static class AgentHookFiles
{
    public const string BackupSuffix = ".edgebar-backup";

    public static string Program(AgentHarness harness, string cliPath)
        => AgentHarnesses.IsPosixPath(cliPath) ? cliPath
            : harness.Style is HookCommandStyle.Shell or HookCommandStyle.Cmd && cliPath.Contains(' ') && Short(cliPath) is { } shortened && !shortened.Contains(' ') ? shortened : cliPath;

    public static HookState State(AgentHarness harness, AgentPaths paths, string cliPath)
    {
        try
        {
            string file = harness.SettingsFile(paths);
            var state = AgentHarnesses.State(harness, Read(file), Program(harness, cliPath));
            if (harness.Registration is not { } registration || state == HookState.Unreadable) return state;
            var named = registration.State(Read(registration.File(paths)), file);
            return state == named && state is HookState.Missing or HookState.Installed ? state : HookState.Outdated;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return HookState.Unreadable; }
    }

    public static string? Install(AgentHarness harness, AgentPaths paths, string cliPath)
    {
        string file = harness.SettingsFile(paths);
        return Change(file, text => AgentHarnesses.Installed(harness, text, Program(harness, cliPath)), plugin: harness.Shape == HookFileShape.PluginFile)
            ?? (harness.Registration is { } registration ? Change(registration.File(paths), text => registration.Installed(text, file), emptyGoes: true) : null);
    }

    public static string? Uninstall(AgentHarness harness, AgentPaths paths)
        => (harness.Registration is { } registration ? Change(registration.File(paths), text => text is null ? null : registration.Removed(text), missingIsDone: true, emptyGoes: true) : null)
            ?? Change(harness.SettingsFile(paths), text => text is null ? null : AgentHarnesses.Removed(harness, text), missingIsDone: true, plugin: harness.Shape == HookFileShape.PluginFile);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "GetShortPathNameW")]
    private static extern uint GetShortPathName(string longPath, System.Text.StringBuilder shortPath, uint size);

    private static string? Short(string path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var buffer = new System.Text.StringBuilder(1024);
            uint length = GetShortPathName(path, buffer, (uint)buffer.Capacity);
            return length > 0 && length < buffer.Capacity ? buffer.ToString() : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    private static string? Read(string file) => File.Exists(file) ? File.ReadAllText(file) : null;

    private static string? Change(string file, Func<string?, string?> change, bool missingIsDone = false, bool plugin = false, bool emptyGoes = false)
    {
        try
        {
            string? text = Read(file);
            if (text is null && missingIsDone) return null;
            if (change(text) is not { } changed)
                return plugin ? Loc.S("agentharnesses.a_file_of_the_same_name")
                    : emptyGoes ? Loc.S("agentharnesses.the_settings_file_is_in_a")
                    : Loc.S("agentharnesses.the_settings_file_is_not_valid");
            if (changed == text) return null;
            if ((plugin || emptyGoes) && changed.Length == 0) { if (text is not null) File.Delete(file); return null; }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            if (text is not null && !plugin && !File.Exists(file + BackupSuffix)) File.Copy(file, file + BackupSuffix);
            string temporary = file + ".edgebar-tmp";
            File.WriteAllText(temporary, changed, new System.Text.UTF8Encoding(false));
            File.Move(temporary, file, overwrite: true);
            return null;
        }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33)
        {
            return Loc.S("agentharnesses.the_file_is_in_use_by");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
    }
}
