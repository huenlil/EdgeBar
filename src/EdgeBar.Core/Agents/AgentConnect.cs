using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EdgeBar.Protocol;

namespace EdgeBar.Core.Agents;

public static class AgentConnect
{
    public static IReadOnlyList<HookEntry> Hooks { get; } =
    [
        new("SessionStart", null, false), new("UserPromptSubmit", null, false), new("PostToolUse", "*", false), new("Stop", null, false),
        new("Notification", null, false), new("SessionEnd", null, false),
        new("PermissionRequest", "*", true), new("PreToolUse", "AskUserQuestion", true)
    ];

    public const int ReportTimeoutSeconds = 10;

    public static IReadOnlyList<string> States { get; } =
    [
        AgentSessionStates.Started, AgentSessionStates.Working, AgentSessionStates.Approval, AgentSessionStates.Question,
        AgentSessionStates.Done, AgentSessionStates.Idle, AgentSessionStates.Ended
    ];

    private static readonly AgentHarness Shell = new("connect", "", AgentHookFormats.Claude, () => "", _ => "", _ => [],
        HookFileShape.Nested, HookCommandStyle.Shell, Hooks, Approvals: true, Questions: true, Async: false);

    public static string Name(string? typed, string placeholder)
    {
        string name = new string([.. (typed ?? "").Select(c => char.IsControl(c) ? ' ' : c)]).Trim();
        return name.Length > 0 ? name : placeholder;
    }

    public static string HookProgram(string cliPath) => AgentHookFiles.Program(Shell, cliPath);

    public static string HookCommand(string program, string name)
    {
        string path = program.Replace('\\', '/');
        return (path.Contains(' ') ? "\"" + path + "\"" : path) + " hook " + AgentHookFormats.Claude + " --name " + ShellQuote(name);
    }

    public static string HooksJson(string program, string name)
    {
        string command = HookCommand(program, name);
        var events = new JsonObject();
        foreach (var entry in Hooks)
        {
            var group = new JsonObject();
            if (entry.Matcher is not null) group["matcher"] = entry.Matcher;
            group["hooks"] = new JsonArray(new JsonObject
            {
                ["type"] = "command", ["command"] = command,
                ["timeout"] = entry.Waits ? AgentHarnesses.WaitingTimeoutSeconds : ReportTimeoutSeconds
            });
            events[entry.Event] = new JsonArray(group);
        }
        return new JsonObject { ["hooks"] = events }.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    public static string ReportCommand(string cliPath, string name, string session, string state)
        => Argument(cliPath) + " agent report --tool " + Argument(name) + " --session " + session + " --state " + state;

    public static string AskCommand(string cliPath, string name, string title, string body, string allow, string deny)
        => Argument(cliPath) + " notify send " + Argument(title) + " -b " + Argument(body) + (name.StartsWith('-') ? " --source=" : " -s ") + Argument(name)
            + " --action " + Pair("allow", allow) + " --action " + Pair("deny", deny) + " --timeout 5m";

    private static string Pair(string key, string label) => label.IndexOfAny([' ', '\t', '"', '\\']) < 0 ? key + "=" + label : Argument(key + "=" + label);

    public static string ShellQuote(string value)
        => value.IndexOfAny(['"', '\\', '$', '`']) < 0 ? "\"" + value + "\"" : "'" + value.Replace("'", "'\\''") + "'";

    public static string Argument(string value)
    {
        var text = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in value)
        {
            if (c == '\\') { slashes++; continue; }
            text.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        return text.Append('\\', slashes * 2).Append('"').ToString();
    }
}
