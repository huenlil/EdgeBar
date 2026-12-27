using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EdgeBar.Protocol;

public static class AgentHookFormats
{
    public const string Claude = "claude", Codex = "codex", Cursor = "cursor", Antigravity = "antigravity";
    public const string OpenCode = "opencode";
    public static readonly IReadOnlySet<string> All = new HashSet<string> { Claude, Codex, Cursor, Antigravity, OpenCode };

    public static string DefaultName(string format) => format switch
    {
        Codex => "Codex", Cursor => "Cursor", Antigravity => "Antigravity", OpenCode => "OpenCode", _ => "Claude Code"
    };
}

public sealed class AgentHookPlan
{
    public NoticeMessage? Report { get; init; }
    public NoticeMessage? Notice { get; init; }
    public NoticeMessage? Ask { get; init; }
    public Func<NoticeMessage?, string?> Reply { get; init; } = _ => null;
    public NoticeMessage? Answered { get; init; }
    public string? Quiet { get; init; }
    public AgentCallWatch? Watch { get; init; }
}

public sealed record AgentCallWatch(string File, string Tool, string Call, NoticeMessage Moved, NoticeMessage Interrupted);

public static class AgentHook
{
    public const string Allow = "allow", AlwaysAllow = "always", Deny = "deny", Terminal = "terminal";
    private const string QuestionTool = "AskUserQuestion", CodexQuestionTool = "request_user_input";
    private const int MessageLimit = 600;

    public static bool ApprovalHolds(string format, string id) => format == AgentHookFormats.Codex || id == "commandcode";

    private static bool ApprovalHolds(string format, string id, bool ide) => ApprovalHolds(format, id);

    public static bool QuestionHolds(string format, string id) => format == AgentHookFormats.Claude && QuestionsAt(format, id).PreTool;

    private static (bool PreTool, bool Permission) QuestionsAt(string format, string id) => format != AgentHookFormats.Claude ? (true, false) : id switch
    {
        "claude" => (false, true), _ => (true, false)
    };

    private sealed record Scope(string Format, string Id, string Name, string Session, string Project, string? Transcript, Func<string, string, string> T, bool Ide = false)
    {
        public string? Context => Project.Length > 0 ? Project : null;
        public string Key => AgentKeysWire.For(Id, Session);

        public NoticeMessage State(string state, string? title = null, string? body = null, string? call = null) => new()
        {
            Type = NoticeTypes.Agent, AppId = Id, AppName = Name, Session = Session, State = state, Context = Context, Title = title,
            Body = body is null ? null : Cut(body, MessageLimit), Call = call, Transcript = Transcript
        };

        public AgentHookPlan Finished(bool failed, string? last, string? quiet = null) => new()
        {
            Report = State(AgentSessionStates.Done, body: last), Quiet = quiet,
            Notice = new NoticeMessage
            {
                AppName = Name, Context = Context, ReplaceId = AgentKeysWire.Done(Id, Session), Category = failed ? "error" : "success",
                Title = failed ? T("出错停止", "Stopped with an error") : T("已完成", "Done"), Body = last is { Length: > 0 } ? Cut(last, MessageLimit) : null
            }
        };

        public AgentHookPlan Told(string state, string title, string? body, string? code, string? call = null) => new()
        {
            Report = State(state, title, call: call),
            Notice = new NoticeMessage
            {
                AppName = Name, Context = Context, ReplaceId = Key, Category = state == AgentSessionStates.Approval ? "warning" : "info", Level = "persistent",
                Title = title, Body = body is { Length: > 0 } ? Cut(body, MessageLimit) : T($"请在 {Name} 中处理", $"Answer it in {Name}"),
                Code = code is { Length: > 0 } ? Cut(code, NoticeProtocol.MaxCode) : null
            }
        };
    }

    public static AgentHookPlan Plan(string format, string id, string name, JsonElement input, bool chinese)
    {
        string T(string zh, string en) => chinese ? zh : en;
        if (input.ValueKind != JsonValueKind.Object) return new();
        string evt = Normalize(Text(input, "hook_event_name") ?? Text(input, "hookEventName") ?? "");
        string? session = Text(input, "session_id") ?? Text(input, "conversation_id") ?? Text(input, "conversationId") ?? Text(input, "sessionId") ?? Text(input, "thread_id");
        if (session is null || evt.Length == 0) return new() { Quiet = Quiet(format, evt) };
        string? transcript = format == AgentHookFormats.Claude ? Text(input, "transcript_path") : null;
        var scope = new Scope(format, id, name, session, Project(input), transcript, T, false);
        if (format == AgentHookFormats.Antigravity) return Antigravity(scope, evt, input);
        if (format != AgentHookFormats.Cursor && input.TryGetProperty("cursor_version", out _)) return new();
        if (format == AgentHookFormats.Codex && scope.Project == "memories" && Text(input, "transcript_path") is null) return new();
        if (format == AgentHookFormats.Codex && (evt == "sessionstart" && Text(input, "source") == "fork"
            || evt == "userpromptsubmit" && Text(input, "transcript_path") is null && Text(input, "prompt") is { } asked && asked.StartsWith("This is an app-generated request", StringComparison.Ordinal)))
            return new();
        if (format == AgentHookFormats.Claude && Text(input, "agent_id") is { Length: > 0 } agent && agent == session) return new();
        if (format == AgentHookFormats.Cursor && evt is "pretooluse" or "posttooluse" or "posttoolusefailure" or "afterfileedit" or "aftershellexecution" or "aftermcpexecution"
            && Text(input, "generation_id") is { Length: > 0 } generation && generation != session)
            return new();
        string? tool = Tool(input);
        var args = Arguments(input);
        switch (evt)
        {
            case "sessionstart": return new() { Report = scope.State(AgentSessionStates.Started) };
            case "sessionend": return new() { Report = scope.State(scope.Ide ? AgentSessionStates.Idle : AgentSessionStates.Ended) };
            case "interrupt": return new() { Report = scope.State(AgentSessionStates.Idle) };
            case "userpromptsubmit" or "beforesubmitprompt": return new() { Report = scope.State(AgentSessionStates.Working, OneLine(Text(input, "prompt") ?? "", 200)) };
            case "posttooluse" or "posttoolusefailure" or "afterfileedit" or "aftershellexecution" or "aftermcpexecution":
                return new() { Report = scope.State(AgentSessionStates.Working, call: CallStamp(scope, input, tool, args)) };
            case "stop" or "agentstop":
            {
                string? status = Text(input, "status"), last = Text(input, "last_assistant_message");
                return status is "aborted" ? new() { Report = scope.State(AgentSessionStates.Idle) } : scope.Finished(status is "error", last);
            }
            case "stopfailure" when Text(input, "agent_id") is { Length: > 0 }: return new();
            case "stopfailure": return scope.Finished(true, Text(input, "last_assistant_message") ?? Text(input, "error_details") ?? Text(input, "error"));
            case "notification":
                return Text(input, "notification_type") switch
                {
                    "idle_prompt" => new() { Report = scope.State(AgentSessionStates.Idle) },
                    "ask_user_question" when format == AgentHookFormats.OpenCode
                        => scope.Told(AgentSessionStates.Question, Text(input, "title") ?? T("需要你选择", "Needs your choice"), Text(input, "message"), null),
                    _ => new()
                };
            case "permissionrequest" when format != AgentHookFormats.Cursor:
                if (tool != QuestionTool) return BypassedAsk(scope, input) || AutoReviewed(scope, input) ? new() : Approval(scope, input, tool ?? "", args);
                if (scope.Ide) return scope.Told(AgentSessionStates.Question, Header(args) ?? T("需要你选择", "Needs your choice"), FirstQuestion(args), null, Stamp(tool, args));
                return QuestionsAt(format, id).Permission ? Question(scope, args, atPermission: true) : new();
            case "pretooluse" when scope.Ide: return new();
            case "pretooluse" when format is AgentHookFormats.Claude or AgentHookFormats.OpenCode && tool == QuestionTool && QuestionsAt(format, id).PreTool:
                return Question(scope, args, atPermission: false);
            case "pretooluse" when format == AgentHookFormats.Codex && tool == CodexQuestionTool:
                return scope.Told(AgentSessionStates.Question, Header(args) ?? T("需要你选择", "Needs your choice"), FirstQuestion(args), null, Stamp(tool, args));
            default: return new();
        }
    }

    private static bool BypassedAsk(Scope scope, JsonElement input)
        => scope.Format == AgentHookFormats.Claude && scope.Id == "claude" && Text(input, "permission_mode") == "bypassPermissions";

    private static bool AutoReviewed(Scope scope, JsonElement input)
        => scope.Format == AgentHookFormats.Codex && CodexTranscripts.AutoReviewed(Text(input, "transcript_path"));

    public static string? Quiet(string format, string evt)
        => format != AgentHookFormats.Antigravity || evt == "pretooluse" ? null : evt == "stop" ? """{"decision":"stop"}""" : "{}";

    private static AgentHookPlan Antigravity(Scope scope, string evt, JsonElement input)
    {
        string? quiet = Quiet(AgentHookFormats.Antigravity, evt);
        switch (evt)
        {
            case "sessionstart": return new() { Report = scope.State(AgentSessionStates.Started), Quiet = quiet };
            case "preinvocation": return new() { Report = scope.State(AgentSessionStates.Working, Text(input, "lastUserInput") is { } words ? OneLine(words, 200) : null), Quiet = quiet };
            case "pretooluse" when input.TryGetProperty("toolCall", out var call) && Text(call, "name") == "ask_question":
                return scope.Told(AgentSessionStates.Question, scope.T("需要你选择", "Needs your choice"), call.TryGetProperty("args", out var asked) ? FirstQuestion(asked) : null, null);
            case "stop":
            {
                string reason = Normalize(Text(input, "terminationReason") ?? "");
                if (reason == "usercanceled") return new() { Report = scope.State(AgentSessionStates.Idle), Quiet = quiet };
                if (Flag(input, "fullyIdle") == false || Flag(input, "continuationActive") == true) return new() { Report = scope.State(AgentSessionStates.Working), Quiet = quiet };
                bool failed = reason == "error" || Text(input, "error") is { Length: > 0 };
                return scope.Finished(failed, failed ? Text(input, "error") : null, quiet);
            }
            default: return new() { Quiet = quiet };
        }
    }

    private static string? Tool(JsonElement input) => Text(input, "tool_name") ?? Text(input, "toolName");

    private static JsonElement Arguments(JsonElement input)
        => input.TryGetProperty("tool_input", out var args) || input.TryGetProperty("toolInput", out args) ? args : default;

    private static string? CallStamp(Scope scope, JsonElement input, string? tool, JsonElement args)
    {
        if (scope.Format == AgentHookFormats.Codex && tool == "Bash" && Text(args, "command") is { Length: > 0 })
            return Stamp(tool, args.GetProperty("command"), Text(input, "turn_id"), Text(input, "agent_id"));
        return Stamp(tool, args);
    }

    public static string? Stamp(string? tool, JsonElement args)
        => Stamp(tool, args, null, null);

    private static string? Stamp(string? tool, JsonElement args, string? turn, string? agent)
    {
        if (tool is not { Length: > 0 }) return null;
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartArray();
            json.WriteStringValue(tool);
            Ordered(json, tool == QuestionTool && args.ValueKind == JsonValueKind.Object && args.TryGetProperty("questions", out var questions) ? questions : args);
            if (turn is not null || agent is not null)
            {
                json.WriteStringValue(turn);
                json.WriteStringValue(agent);
            }
            json.WriteEndArray();
        }
        return Convert.ToHexString(SHA256.HashData(buffer.ToArray()))[..16];
    }

    private static void Ordered(Utf8JsonWriter json, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Undefined: json.WriteNullValue(); break;
            case JsonValueKind.Object:
                json.WriteStartObject();
                foreach (var member in value.EnumerateObject().OrderBy(m => m.Name, StringComparer.Ordinal)) { json.WritePropertyName(member.Name); Ordered(json, member.Value); }
                json.WriteEndObject();
                break;
            case JsonValueKind.Array:
                json.WriteStartArray();
                foreach (var item in value.EnumerateArray()) Ordered(json, item);
                json.WriteEndArray();
                break;
            default: value.WriteTo(json); break;
        }
    }

    private static string? FirstQuestion(JsonElement args) => First(args) is { } first ? Text(first, "question") : null;

    private static string? Header(JsonElement args) => First(args) is { } first ? Text(first, "header") : null;

    private static JsonElement? First(JsonElement args)
        => args.ValueKind == JsonValueKind.Object && args.TryGetProperty("questions", out var list) && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0 ? list[0] : null;

    private static string Words(JsonElement input, string name)
    {
        if (!input.TryGetProperty(name, out var value)) return "";
        if (value.ValueKind == JsonValueKind.String) return value.GetString() ?? "";
        if (value.ValueKind != JsonValueKind.Array) return "";
        return string.Join(' ', value.EnumerateArray().Select(part => part.ValueKind == JsonValueKind.String ? part.GetString() : Text(part, "text")).Where(text => text is { Length: > 0 }));
    }

    private static (string Title, string Code) Wanted(string tool, JsonElement args, Func<string, string, string> T)
    {
        string? command = Text(args, "command"), file = Text(args, "file_path") ?? Text(args, "path") ?? Text(args, "notebook_path"), url = Text(args, "url");
        string title = tool == "apply_patch" ? T("请求修改文件", "Wants to change a file")
            : command is not null ? T("请求运行命令", "Wants to run a command")
            : file is not null ? T("请求修改文件", "Wants to change a file")
            : url is not null ? T("请求访问网页", "Wants to open a web page")
            : T($"请求使用 {tool}", $"Wants to use {tool}");
        return (title, command ?? file ?? url ?? (args.ValueKind == JsonValueKind.Object ? args.GetRawText() : ""));
    }

    private static AgentHookPlan Approval(Scope scope, JsonElement input, string tool, JsonElement args)
    {
        var T = scope.T;
        string format = scope.Format;
        var (title, code) = Wanted(tool, args, T);
        var actions = new List<NoticeActionInfo>
        {
            new() { Key = Allow, Label = T("允许", "Allow"), Style = NoticeActionTypes.Primary },
            new() { Key = Deny, Label = T("拒绝", "Deny") }
        };
        var suggestions = format is AgentHookFormats.Claude or AgentHookFormats.OpenCode && input.TryGetProperty("permission_suggestions", out var given)
            && given.ValueKind == JsonValueKind.Array ? given.EnumerateArray().Select(s => s.Clone()).ToList() : [];
        var offered = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (format == AgentHookFormats.OpenCode)
        {
            var patterns = suggestions.Where(s => s.ValueKind == JsonValueKind.String).Select(s => s.GetString()!).ToList();
            if (suggestions.Count > 0)
                actions.Add(new() { Key = AlwaysAllow, Label = patterns.Count > 0 ? Cut(T($"总是允许 {string.Join(" ", patterns)}", $"Always allow {string.Join(" ", patterns)}"), OfferLimit) : T("总是允许", "Always allow") });
        }
        else
        {
            void Add(JsonElement suggestion, string scopeWords = "")
            {
                if (Offer(suggestion, T) is not { } offer) return;
                string label = offer + scopeWords;
                if (actions.Any(a => a.Label == label)) return;
                string key = offered.Count == 0 ? AlwaysAllow : AlwaysAllow + ":" + offered.Count.ToString(CultureInfo.InvariantCulture);
                offered[key] = suggestion;
                actions.Add(new() { Key = key, Label = label });
            }
            foreach (var suggestion in suggestions)
                if (offered.Count < MaxOffers) Add(suggestion);
            if (AutoMode(scope, input, suggestions) is { } auto) Add(auto);
        }
        bool holds = ApprovalHolds(format, scope.Id, scope.Ide);
        if (holds) actions.Add(new() { Key = Terminal, Label = T($"在 {scope.Name} 中处理", $"Handle in {scope.Name}") });
        var ask = new NoticeMessage
        {
            AppName = scope.Name, Context = scope.Context, ReplaceId = scope.Key, Category = "warning",
            Title = title, Body = Text(args, "description") is { Length: > 0 } why ? Cut(why, MessageLimit) : null, Code = Cut(code, NoticeProtocol.MaxCode),
            Actions = actions, Wait = true, Holds = holds ? true : null
        };
        string? call = CallStamp(scope, input, tool, args);
        string? transcriptCall = Stamp(tool, args);
        return new()
        {
            Report = scope.State(AgentSessionStates.Approval, title, call: call), Ask = ask, Answered = scope.State(AgentSessionStates.Working, call: call),
            Reply = result => result is { Result: NoticeWaits.Action, ActionKey: { } key }
                && (key is Allow or Deny || offered.ContainsKey(key) || format == AgentHookFormats.OpenCode && key == AlwaysAllow && suggestions.Count > 0)
                ? format == AgentHookFormats.OpenCode ? OpenCodeReply(key) : scope.Ide ? IdeDecision(key, T) : Decision(key, offered.TryGetValue(key, out var picked) ? picked : null, T)
                : null,
            Watch = scope.Transcript is { } file && transcriptCall is not null ? new(file, tool, transcriptCall, scope.State(AgentSessionStates.Working, call: call), scope.State(AgentSessionStates.Idle)) : null
        };
    }

    private const int MaxOffers = 3, OfferLimit = 40, RuleLimit = 24, FolderLimit = 32;

    private static string? Offer(JsonElement suggestion, Func<string, string, string> T)
    {
        if (suggestion.ValueKind != JsonValueKind.Object) return null;
        string scope = Text(suggestion, "destination") switch
        {
            "session" => T("（本会话）", " (this session)"), "localSettings" => T("（本项目）", " (this project)"),
            "projectSettings" => T("（本项目，共享）", " (this project, shared)"), "userSettings" => T("（所有项目）", " (all projects)"), _ => ""
        };
        string? what = Text(suggestion, "type") switch
        {
            "addRules" when Text(suggestion, "behavior") is null or "allow" && suggestion.TryGetProperty("rules", out var rules) && rules.ValueKind == JsonValueKind.Array && rules.GetArrayLength() > 0
                => T("总是允许 ", "Always allow ") + Cut(string.Join(", ", rules.EnumerateArray().Select(r => Text(r, "ruleContent") ?? Text(r, "toolName")).OfType<string>()), RuleLimit),
            "addDirectories" when suggestion.TryGetProperty("directories", out var folders) && folders.ValueKind == JsonValueKind.Array && folders.GetArrayLength() > 0
                => T("允许访问 ", "Allow access to ") + Tail(string.Join(", ", folders.EnumerateArray().Where(f => f.ValueKind == JsonValueKind.String).Select(f => f.GetString())), FolderLimit),
            "setMode" when Text(suggestion, "mode") is { } mode => T("允许并切换到" + ModeName(mode, T) + "模式", "Allow and switch to " + ModeName(mode, T) + " mode"),
            _ => null
        };
        return what is null ? null : what + scope;
    }

    private static JsonElement? AutoMode(Scope scope, JsonElement input, List<JsonElement> suggestions)
    {
        if (scope.Format != AgentHookFormats.Claude || scope.Id != "claude" || Text(input, "permission_mode") is not ("default" or "acceptEdits")) return null;
        if (suggestions.Any(s => Text(s, "type") == "setMode" && Text(s, "mode") == "auto")) return null;
        return JsonDocument.Parse("""{"type":"setMode","mode":"auto","destination":"session"}""").RootElement.Clone();
    }

    private static string ModeName(string mode, Func<string, string, string> T) => mode switch
    {
        "auto" => T("自动", "auto"), "acceptEdits" => T("自动接受编辑", "accept edits"), "plan" => T("计划", "plan"), "default" or "manual" => T("默认", "default"),
        _ => Cut(mode, 20)
    };

    private static string Tail(string text, int limit) => text.Length <= limit ? text : "…" + text[^(limit - 1)..];

    private static string OpenCodeReply(string key) => "{\"reply\":\"" + (key == Deny ? "reject" : key == AlwaysAllow ? "always" : "once") + "\"}";

    private static string Decision(string key, JsonElement? suggestion, Func<string, string, string> T)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteStartObject("hookSpecificOutput");
            json.WriteString("hookEventName", "PermissionRequest");
            json.WriteStartObject("decision");
            json.WriteString("behavior", key == Deny ? "deny" : "allow");
            if (key == Deny) json.WriteString("message", T("用户在 EdgeBar 中拒绝了这个操作。", "The user denied this in EdgeBar."));
            if (key != Deny && key != Allow && suggestion is { } picked) { json.WritePropertyName("updatedPermissions"); json.WriteStartArray(); picked.WriteTo(json); json.WriteEndArray(); }
            json.WriteEndObject();
            json.WriteEndObject();
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static string IdeDecision(string key, Func<string, string, string> T)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteStartObject("hookSpecificOutput");
            json.WriteString("hookEventName", "PermissionRequest");
            json.WriteString("permissionDecision", key == Deny ? "deny" : "allow");
            if (key == Deny) json.WriteString("permissionDecisionReason", T("用户在 EdgeBar 中拒绝了这个操作。", "The user denied this in EdgeBar."));
            json.WriteEndObject();
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static AgentHookPlan Question(Scope scope, JsonElement args, bool atPermission)
    {
        var T = scope.T;
        string format = scope.Format;
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("questions", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            return new();
        var questions = new List<NoticeQuestion>();
        var words = new List<(string Text, List<string> Labels)>();
        int index = 0;
        foreach (var item in list.EnumerateArray())
        {
            if (Text(item, "question") is not { } text) { index++; continue; }
            var labels = new List<string>();
            var options = new List<NoticeOption>();
            if (item.TryGetProperty("options", out var choices) && choices.ValueKind == JsonValueKind.Array)
                foreach (var choice in choices.EnumerateArray())
                    if (Text(choice, "label") is { } label)
                    {
                        options.Add(new() { Key = labels.Count.ToString(CultureInfo.InvariantCulture), Label = label, Description = Text(choice, "description") });
                        labels.Add(label);
                    }
            questions.Add(new()
            {
                Id = index.ToString(CultureInfo.InvariantCulture), Header = Text(item, "header"), Question = text,
                MultiSelect = item.TryGetProperty("multiSelect", out var multi) && multi.ValueKind == JsonValueKind.True, AllowOther = true, Options = options
            });
            words.Add((text, labels));
            index++;
        }
        if (questions.Count == 0) return new();
        string title = questions[0].Header is { Length: > 0 } header ? header : T("需要你选择", "Needs your choice");
        bool holds = !atPermission && QuestionHolds(format, scope.Id);
        var ask = new NoticeMessage
        {
            AppName = scope.Name, Context = scope.Context, ReplaceId = scope.Key, Category = "info",
            Title = title, Body = questions.Count == 1 ? questions[0].Question : string.Join("\n", questions.Select(q => "· " + q.Question)),
            Questions = questions, Actions = holds ? [new() { Key = Terminal, Label = T($"在 {scope.Name} 中回答", $"Answer in {scope.Name}") }] : null, Wait = true,
            Holds = holds ? true : null
        };
        var original = args.Clone();
        string? call = Stamp(QuestionTool, args);
        return new()
        {
            Report = scope.State(AgentSessionStates.Question, title, call: call), Ask = ask, Answered = scope.State(AgentSessionStates.Working, call: call),
            Reply = result => result is { Result: NoticeWaits.Action, Answers: { Count: > 0 } answers }
                ? (format == AgentHookFormats.OpenCode ? OpenCodeAnswers(words, questions, answers) : QuestionReply(original, words, questions, answers, atPermission)) : null,
            Watch = scope.Transcript is { } file && call is not null ? new(file, QuestionTool, call, scope.State(AgentSessionStates.Working, call: call), scope.State(AgentSessionStates.Idle)) : null
        };
    }

    private static List<List<string>>? Given(List<(string Text, List<string> Labels)> words, List<NoticeQuestion> questions, List<NoticeAnswer> answers)
    {
        var given = new List<List<string>>();
        for (int i = 0; i < questions.Count; i++)
        {
            var answer = answers.FirstOrDefault(a => a.Id == questions[i].Id);
            var labels = (answer?.Keys ?? []).Select(k => int.TryParse(k, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 0 && n < words[i].Labels.Count ? words[i].Labels[n] : null)
                .OfType<string>().ToList();
            if (answer?.Text is { } typed && typed.Trim().Length > 0) labels.Add(typed.Trim());
            if (labels.Count == 0) return null;
            given.Add(labels);
        }
        return given;
    }

    private static string? OpenCodeAnswers(List<(string Text, List<string> Labels)> words, List<NoticeQuestion> questions, List<NoticeAnswer> answers)
    {
        if (Given(words, questions, answers) is not { } given) return null;
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteStartArray("answers");
            foreach (var labels in given) { json.WriteStartArray(); foreach (var label in labels) json.WriteStringValue(label); json.WriteEndArray(); }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static string? QuestionReply(JsonElement original, List<(string Text, List<string> Labels)> words, List<NoticeQuestion> questions, List<NoticeAnswer> answers, bool atPermission)
    {
        if (Given(words, questions, answers) is not { } given) return null;
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteStartObject("hookSpecificOutput");
            json.WriteString("hookEventName", atPermission ? "PermissionRequest" : "PreToolUse");
            if (atPermission) { json.WriteStartObject("decision"); json.WriteString("behavior", "allow"); }
            else json.WriteString("permissionDecision", "allow");
            json.WriteStartObject("updatedInput");
            foreach (var property in original.EnumerateObject())
                if (property.Name != "answers") property.WriteTo(json);
            json.WriteStartObject("answers");
            for (int i = 0; i < given.Count; i++) json.WriteString(words[i].Text, string.Join(", ", given[i]));
            json.WriteEndObject();
            json.WriteEndObject();
            if (atPermission) json.WriteEndObject();
            json.WriteEndObject();
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    // "UserPromptSubmit", "user_prompt_submit" and "beforeSubmitPrompt" alike: lower case without separators.
    public static string Normalize(string name) => new([.. name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);

    private static string Project(JsonElement input)
    {
        string? folder = Text(input, "cwd");
        if (folder is null && (input.TryGetProperty("workspace_roots", out var roots) || input.TryGetProperty("workspacePaths", out roots)) && roots.ValueKind == JsonValueKind.Array && roots.GetArrayLength() > 0)
            folder = roots[0].ValueKind == JsonValueKind.String ? roots[0].GetString() : null;
        if (string.IsNullOrWhiteSpace(folder)) return "";
        string trimmed = folder.Trim().TrimEnd('/', '\\');
        int cut = trimmed.LastIndexOfAny(['/', '\\']);
        return cut >= 0 ? trimmed[(cut + 1)..] : trimmed;
    }

    private static string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private static bool? Flag(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) ? value.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null } : null;

    private static string OneLine(string text, int limit) => Cut(string.Join(' ', text.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim(), limit);

    private static string Cut(string text, int limit) => text.Length <= limit ? text : text[..(char.IsHighSurrogate(text[limit - 2]) ? limit - 2 : limit - 1)] + "…";
}

public static class AgentKeysWire
{
    public static string For(string harness, string session) => "agent:" + harness + ":" + session;

    public static string Done(string harness, string session) => "agent-done:" + harness + ":" + session;
}
