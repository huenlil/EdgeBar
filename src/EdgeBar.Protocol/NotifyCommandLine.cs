using System.Globalization;

namespace EdgeBar.Protocol;

public enum NotifyCommandKind { Send, Run, Status, Stdio, Help, Version, Error, List, Hook }

public sealed record NotifyCommand(NotifyCommandKind Kind, NoticeMessage? Message = null, IReadOnlyList<string>? Program = null, string? Error = null,
    string? JsonInput = null, bool JsonOutput = false, AgentHookCommand? Hook = null);

public sealed record AgentHookCommand(string Format, string Name, string Id, string? Icon = null);

public static class NotifyCommandLine
{
    public static readonly string Usage = """
        edgebar-notify TITLE [BODY] [options]       Show a notice in EdgeBar
        edgebar-notify run [options] -- PROGRAM ... Run a program, then show its result
        edgebar-notify status                       Check that EdgeBar receives notices
        edgebar-notify timer DURATION [TITLE]       Count down (25m, 1h30m, 90s), then remind
        edgebar-notify timer --at TIME [TITLE]      Count down to a time (15:30)
        edgebar-notify stopwatch [TITLE]            Show the time elapsed since now
        edgebar-notify event TITLE --at TIME        An event; reminds before it starts
        edgebar-notify stop KEY                     End a timer, stopwatch or event
        edgebar-notify close KEY                    Close the notice sent with -r KEY (ends a persistent one)

        Options:
          -b, --body TEXT        Body text
          -s, --source NAME      Name the notice comes from (default: edgebar-notify)
          -i, --icon PATH        Local icon file (a relative path is from the current folder)
          -c, --category KIND    message, task, success, warning, error or info
          -p, --priority LEVEL   low, normal or high (a hint; EdgeBar's rules decide)
          -l, --level LEVEL      silent, plain, glow, lively or persistent (stays until handled or closed)
              --align SIDE       left, center or right: where the words sit on the island
          -r, --replace KEY      Update the earlier notice sent with the same key
              --id ID            Message id; a retry with the same id is shown once
              --progress N       Task progress, 0 to 100
          -t, --title TEXT       Title (for run: replaces the program name)
              --at TIME          When: 15:30, YYYY-MM-DD 15:30, or ISO 8601 with offset
              --in DURATION      When, from now: 25m, 1h30m, 90s
              --ends TIME        An event's end
              --remind DURATION  How long before an event's start to remind (default 0)
              --kind KIND        alarm or mail, for a plain notice
          -h, --help             Show this help
              --version          Show the version
        """.ReplaceLineEndings();

    private static readonly HashSet<string> Categories = ["message", "task", "success", "warning", "error", "info"];
    private static readonly HashSet<string> Priorities = ["low", "normal", "high"];
    private static readonly HashSet<string> Levels = ["silent", "plain", "flash", "glow", "lively", "persistent"];
    private static readonly string[] LevelNumbers = ["silent", "plain", "flash", "persistent"];
    private static readonly HashSet<string> Sides = ["left", "center", "right"];
    private static readonly HashSet<string> PlainKinds = [NoticeTimes.Alarm, NoticeTimes.Mail];

    public static NotifyCommand Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0) return new(NotifyCommandKind.Help);
        int index = 0;
        var kind = NotifyCommandKind.Send;
        string? timeKind = null;
        switch (args[0])
        {
            case "run": kind = NotifyCommandKind.Run; index = 1; break;
            case "timer": timeKind = NoticeTimes.Countdown; index = 1; break;
            case "stopwatch": timeKind = NoticeTimes.Stopwatch; index = 1; break;
            case "event": timeKind = NoticeTimes.Event; index = 1; break;
            case "stop": timeKind = "stop"; index = 1; break;
            case "close": timeKind = "close"; index = 1; break;
            case "status": return args.Count == 1 ? new(NotifyCommandKind.Status) : Fail("status takes no arguments");
            case "--stdio": return args.Count == 1 ? new(NotifyCommandKind.Stdio) : Fail("--stdio takes no arguments");
            case "-h" or "--help" or "help": return new(NotifyCommandKind.Help);
            case "--version": return new(NotifyCommandKind.Version);
        }
        return ParseOptions(kind, timeKind, args, index, "edgebar-notify", "edgebar-notify " + (timeKind ?? "run"));
    }

    internal static NotifyCommand ParseOptions(NotifyCommandKind kind, string? timeKind, IReadOnlyList<string> args, int index, string source, string said)
    {
        var message = new NoticeMessage { Origin = "cli" };
        var positional = new List<string>();
        List<string>? program = null;
        string? jsonInput = null;
        int replies = 0, extras = 0;
        for (; index < args.Count; index++)
        {
            string arg = args[index];
            if (arg == "--")
            {
                if (kind == NotifyCommandKind.Run) { program = args.Skip(index + 1).ToList(); break; }
                positional.AddRange(args.Skip(index + 1)); break;
            }
            if (arg == "--wait") { message.Wait = true; continue; }
            if (arg == "--no-history") { message.History = false; continue; }
            if (arg.Length > 1 && arg[0] == '-' && !IsNumber(arg))
            {
                string name = arg, value;
                int equals = arg.IndexOf('=');
                if (arg.StartsWith("--", StringComparison.Ordinal) && equals > 0) { name = arg[..equals]; value = arg[(equals + 1)..]; }
                else if (name is "-h" or "--help") return new(NotifyCommandKind.Help);
                else
                {
                    if (index + 1 >= args.Count) return Fail(arg + " needs a value");
                    string next = args[index + 1];
                    if (name is not ("-b" or "--body" or "-t" or "--title" or "--action" or "--copy" or "--open") && next.Length > 1 && next[0] == '-' && !IsNumber(next))
                        return Fail(arg + " needs a value");
                    value = args[++index];
                }
                switch (name)
                {
                    case "-b" or "--body": message.Body = value; break;
                    case "-s" or "--source": message.AppName = value; break;
                    case "-i" or "--icon":
                        if (value.Equals("none", StringComparison.OrdinalIgnoreCase)) { message.HideIcon = true; message.Icon = null; }
                        else message.Icon = value;
                        break;
                    case "-t" or "--title": message.Title = value; break;
                    case "-r" or "--replace" or "-k" or "--key": message.ReplaceId = value; break;
                    case "--context": message.Context = value; break;
                    case "--image": message.Picture = value; break;
                    case "--json": jsonInput = value; break;
                    case "--slot":
                        if (!NoticeSlots.All.Contains(value.ToLowerInvariant())) return Fail("--slot takes island, usage, music, monitor, clock, transfer or devices");
                        message.Slot = value.ToLowerInvariant(); break;
                    case "--glow":
                        if (!IsColor(value)) return Fail("--glow takes a color as #RRGGBB");
                        message.Glow = value.ToUpperInvariant(); break;
                    case "--timeout":
                        if (NoticeTimes.ParseDuration(value) is not { } limit || limit.TotalMilliseconds < NoticeProtocol.MinTimeoutMs || limit.TotalMilliseconds > NoticeProtocol.MaxTimeoutMs)
                            return Fail("--timeout takes a duration from 1s to 30m, for example 5m");
                        message.TimeoutMs = (long)limit.TotalMilliseconds; break;
                    case "--action":
                    {
                        if (Pair(value) is not var (key, label)) return Fail("--action takes KEY=LABEL, for example allow=Allow");
                        (message.Actions ??= []).Add(new NoticeActionInfo { Key = key, Label = label, Style = replies++ == 0 ? NoticeActionTypes.Primary : null });
                        message.Wait = true; break;
                    }
                    case "--copy" or "--open":
                    {
                        if (Pair(value) is not var (label, text)) return Fail(name + " takes LABEL=" + (name == "--copy" ? "TEXT" : "TARGET"));
                        string type = name == "--copy" ? NoticeActionTypes.Copy : NoticeActionTypes.Open;
                        (message.Actions ??= []).Add(new NoticeActionInfo { Key = type + "-" + ++extras, Label = label, Type = type, Value = text });
                        break;
                    }
                    case "--id": message.EventId = value; break;
                    case "--notice":
                        if (timeKind is not ("stop" or "close" or "remove")) return Fail("--notice is for close and remove");
                        message.NoticeId = value; break;
                    case "-c" or "--category":
                        if (!Categories.Contains(value.ToLowerInvariant())) return Fail("unknown category: " + value);
                        message.Category = value.ToLowerInvariant(); break;
                    case "-p" or "--priority":
                        if (!Priorities.Contains(value.ToLowerInvariant())) return Fail("unknown priority: " + value);
                        message.Priority = value.ToLowerInvariant(); break;
                    case "-l" or "--level":
                        if (value.Length == 1 && value[0] is >= '0' and <= '3') value = LevelNumbers[value[0] - '0'];
                        if (!Levels.Contains(value.ToLowerInvariant())) return Fail("unknown level: " + value);
                        message.Level = value.ToLowerInvariant(); break;
                    case "--align":
                        if (!Sides.Contains(value.ToLowerInvariant())) return Fail("--align takes left, center or right");
                        message.Align = value.ToLowerInvariant(); break;
                    case "--at": message.At = value; break;
                    case "--ends": message.Until = value; break;
                    case "--in":
                        if (NoticeTimes.ParseDuration(value) is not { } inSpan || inSpan < NoticeTimes.MinDuration || inSpan > NoticeTimes.MaxDuration)
                            return Fail("--in takes a duration from 1s to 31d, for example 25m or 1h30m");
                        message.InMs = (long)inSpan.TotalMilliseconds; break;
                    case "--remind":
                        if (NoticeTimes.ParseDuration(value) is not { } lead || lead > NoticeTimes.MaxLead)
                            return Fail("--remind takes a duration up to 7d, for example 10m");
                        message.LeadMs = (long)lead.TotalMilliseconds; break;
                    case "--kind":
                        if (timeKind is not null || !PlainKinds.Contains(value.ToLowerInvariant())) return Fail("--kind takes alarm or mail");
                        message.Kind = value.ToLowerInvariant(); break;
                    case "--progress":
                        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent) || !double.IsFinite(percent) || percent < 0 || percent > 100)
                            return Fail("--progress takes a number from 0 to 100");
                        message.Progress = percent / 100; break;
                    default: return Fail("unknown option: " + name);
                }
                continue;
            }
            if (kind == NotifyCommandKind.Run) { program = args.Skip(index).ToList(); break; }
            positional.Add(arg);
        }
        bool waits = message.Wait == true || message.TimeoutMs is not null || message.Actions is not null || jsonInput is not null;
        if (kind == NotifyCommandKind.Run)
        {
            if (program is not { Count: > 0 }) return Fail("run needs a program, for example: " + said + " -- make test");
            if (positional.Count > 0) return Fail("unexpected argument: " + positional[0]);
            if (waits) return Fail("--wait, --timeout, --json and buttons are for a notice, not for run");
            message.Command = Path.GetFileName(program[0]);
            message.Category ??= "task";
            return new(NotifyCommandKind.Run, message, program);
        }
        if (timeKind is not null)
        {
            if (waits || message.Slot is not null || message.History is not null) return Fail("--wait, --timeout, --json, --slot, --no-history and buttons are for a plain notice");
            return TimeCommand(timeKind, message, positional, source, said);
        }
        if (message.At is not null || message.Until is not null || message.InMs is not null || message.LeadMs is not null)
            return Fail("--at, --in, --ends and --remind are for timer and event");
        if (positional.Count > 2) return Fail("unexpected argument: " + positional[2] + " (quote a title or body with spaces)");
        if (positional.Count > 0)
        {
            if (message.Title is not null) return Fail("the title is given twice");
            message.Title = positional[0];
        }
        if (positional.Count > 1)
        {
            if (message.Body is not null) return Fail("the body is given twice");
            message.Body = positional[1];
        }
        if (jsonInput is not null) return new(NotifyCommandKind.Send, message, JsonInput: jsonInput);
        if (string.IsNullOrWhiteSpace(message.Title) && string.IsNullOrWhiteSpace(message.Body)) return Fail("a title or body is needed");
        message.AppName ??= source;
        return new(NotifyCommandKind.Send, message);
    }

    private static (string, string)? Pair(string value)
    {
        int at = value.IndexOf('=');
        return at > 0 && at < value.Length - 1 ? (value[..at].Trim(), value[(at + 1)..]) : null;
    }

    public static bool IsColor(string text) => text.Length == 7 && text[0] == '#' && text.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;

    public static NoticeMessage? Combine(NoticeMessage file, NoticeMessage options, string source)
    {
        file.Version = NoticeProtocol.Version; file.Type = NoticeTypes.Notify; file.Origin = "cli";
        file.NativeId = null; file.Distro = null; file.Session = null; file.AppId = null; file.Result = null; file.Waiting = null; file.State = null; file.Detail = null;
        file.Reason = null; file.ActionKey = null; file.Transient = null; file.Stop = null; file.Kind = null; file.At = null; file.InMs = null; file.Until = null; file.LeadMs = null;
        file.ExitCode = null; file.DurationMs = null; file.Command = null; file.CreatedAt = null; file.AgeMs = null;
        file.Title = options.Title ?? file.Title; file.Body = options.Body ?? file.Body; file.AppName = options.AppName ?? file.AppName ?? source;
        file.Icon = options.Icon ?? file.Icon; file.Picture = options.Picture ?? file.Picture; file.HideIcon = options.HideIcon ?? file.HideIcon;
        if (options.HideIcon == true) file.Icon = null;
        file.Category = options.Category ?? file.Category; file.Priority = options.Priority ?? file.Priority; file.Level = options.Level ?? file.Level;
        file.Align = options.Align ?? file.Align; file.Slot = options.Slot ?? file.Slot; file.Glow = options.Glow ?? file.Glow; file.Context = options.Context ?? file.Context;
        file.ReplaceId = options.ReplaceId ?? file.ReplaceId; file.EventId = options.EventId ?? file.EventId; file.Progress = options.Progress ?? file.Progress;
        file.History = options.History ?? file.History; file.TimeoutMs = options.TimeoutMs ?? file.TimeoutMs;
        if (options.Actions is { Count: > 0 } added) file.Actions = [.. file.Actions ?? [], .. added];
        file.Wait = options.Wait ?? file.Wait ?? (file.Actions?.Any(action => action is not null && action.Type is null or NoticeActionTypes.Reply) == true ? true : null);
        return string.IsNullOrWhiteSpace(file.Title) && string.IsNullOrWhiteSpace(file.Body) ? null : file;
    }

    private static NotifyCommand TimeCommand(string timeKind, NoticeMessage message, List<string> positional, string source, string said)
    {
        bool timed = message.At is not null || message.Until is not null || message.InMs is not null || message.LeadMs is not null;
        if (timeKind is "stop" or "close" or "remove")
        {
            if (message.NoticeId is not null ? positional.Count != 0 || message.ReplaceId is not null : positional.Count != 1 || message.ReplaceId is not null)
                return Fail($"{timeKind} takes one key or --notice ID: {said} KEY");
            if (timed || message.Title is not null || message.Body is not null || message.Kind is not null || message.Level is not null || message.Align is not null)
                return Fail(timeKind + " takes only a key and --source, or --notice ID");
            message.ReplaceId = positional.Count == 1 ? positional[0] : null;
            if (timeKind == "remove") message.Type = NoticeTypes.Remove;
            else { message.Stop = true; message.Kind = NoticeTimes.Stopwatch; }
            message.AppName ??= source;
            return new(NotifyCommandKind.Send, message);
        }
        if (message.Kind is not null) return Fail("--kind is for a plain notice");
        message.Kind = timeKind;
        if (timeKind == NoticeTimes.Countdown && message.At is null && message.InMs is null && positional.Count > 0)
        {
            if (NoticeTimes.ParseDuration(positional[0]) is not { } span || span < NoticeTimes.MinDuration || span > NoticeTimes.MaxDuration)
                return Fail("timer needs a duration from 1s to 31d (25m, 1h30m, 90s) or --at TIME");
            message.InMs = (long)span.TotalMilliseconds;
            positional.RemoveAt(0);
        }
        if (timeKind is NoticeTimes.Countdown or NoticeTimes.Event && message.At is null && message.InMs is null)
            return Fail(timeKind == NoticeTimes.Event ? "event needs --at TIME or --in DURATION" : "timer needs a duration or --at TIME");
        if (message.At is not null && message.InMs is not null) return Fail("give either --at or --in");
        if (timeKind == NoticeTimes.Stopwatch && timed) return Fail("stopwatch starts now and takes no time options");
        if (timeKind != NoticeTimes.Event && (message.Until is not null || message.LeadMs is not null)) return Fail("--ends and --remind are for event");
        if (positional.Count > 2) return Fail("unexpected argument: " + positional[2] + " (quote a title or body with spaces)");
        if (positional.Count > 0) { if (message.Title is not null) return Fail("the title is given twice"); message.Title = positional[0]; }
        if (positional.Count > 1) { if (message.Body is not null) return Fail("the body is given twice"); message.Body = positional[1]; }
        if (timeKind == NoticeTimes.Event && string.IsNullOrWhiteSpace(message.Title)) return Fail("event needs a title");
        message.ReplaceId ??= timeKind + "-" + Guid.NewGuid().ToString("N")[..8];
        message.AppName ??= source;
        return new(NotifyCommandKind.Send, message);
    }

    public static string? ResolveIcon(string? icon, bool windows, Func<string, string> fullPath, Func<string, bool> exists)
    {
        if (string.IsNullOrWhiteSpace(icon) || icon.Contains("://", StringComparison.Ordinal)) return icon;
        try
        {
            if (windows) return Path.IsPathFullyQualified(icon) ? icon : fullPath(icon);
            if (icon.StartsWith('/')) return icon;
            if (icon.Contains('/')) return fullPath(icon);
            return exists(icon) ? fullPath(icon) : icon;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return icon; }
    }

    public static bool PrintsKey(NoticeMessage message) => message.Stop != true && message.Kind is NoticeTimes.Countdown or NoticeTimes.Stopwatch or NoticeTimes.Event;

    public static NoticeMessage RunResult(NoticeMessage options, int exitCode, TimeSpan duration)
    {
        var message = new NoticeMessage
        {
            Origin = options.Origin, AppName = options.AppName ?? "edgebar-notify", Icon = options.Icon, Title = options.Title, Body = options.Body,
            Picture = options.Picture, HideIcon = options.HideIcon, Context = options.Context, Glow = options.Glow,
            ReplaceId = options.ReplaceId, EventId = options.EventId, Priority = options.Priority, Level = options.Level, Align = options.Align, Command = options.Command,
            ExitCode = exitCode, DurationMs = (long)Math.Max(0, duration.TotalMilliseconds),
            Category = exitCode == 0 ? "success" : "error"
        };
        return message;
    }

    private static bool IsNumber(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    private static NotifyCommand Fail(string error) => new(NotifyCommandKind.Error, Error: error);
}
