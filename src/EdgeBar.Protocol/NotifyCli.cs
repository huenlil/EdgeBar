using System.Diagnostics;
using System.Text;

namespace EdgeBar.Protocol;

public sealed record NotifySender(
    string Version,
    Func<NoticeMessage, Task<NoticeMessage?>> Send,
    Func<IReadOnlyList<string>, (Process? Process, int Failure, bool Report)> Start,
    string Unreachable,
    string NotReceiving)
{
    public string Name { get; init; } = "edgebar-notify";
    public string Usage { get; init; } = NotifyCommandLine.Usage;
    public Func<NoticeMessage, Task<(NoticeMessage? Reply, NoticeMessage? Result)>>? SendWaiting { get; init; }
    public Func<NoticeMessage, Task<NoticeMessage?>>? SendQuick { get; init; }
    public Func<Stream>? Input { get; init; }
}

public static class NotifyCli
{
    public const int Usage = 1, Refused = 2, Unreachable = 3, Dismissed = 4, Expired = 5;
    public const string TooLarge = "too-large";
    private const int MaxJson = NoticeProtocol.MaxFrame;

    private static string? s_name;
    private static string Name => s_name ?? "edgebar-notify";

    public static async Task<int> RunAsync(NotifyCommand command, NotifySender sender)
    {
        s_name = sender.Name;
        switch (command.Kind)
        {
            case NotifyCommandKind.Help: Console.WriteLine(sender.Usage); return 0;
            case NotifyCommandKind.Version: Console.WriteLine(sender.Version); return 0;
            case NotifyCommandKind.Error: Console.Error.WriteLine(Name + ": " + command.Error); Console.Error.WriteLine("Try " + Name + " --help."); return Usage;
            case NotifyCommandKind.Stdio: Console.Error.WriteLine(Name + ": --stdio is for the Windows sender."); return Usage;
            case NotifyCommandKind.Status when command.JsonOutput:
            {
                var reply = await sender.Send(new NoticeMessage { Type = NoticeTypes.Status });
                bool receiving = reply?.Result == NoticeResults.Accepted;
                Console.WriteLine($"{{\"running\":{Word(reply is not null)},\"receiving\":{Word(receiving)},\"detail\":{System.Text.Json.JsonSerializer.Serialize(reply?.Detail ?? "", NoticeJson.Default.String)}}}");
                return receiving ? 0 : Unreachable;
            }
            case NotifyCommandKind.Status:
            {
                var reply = await sender.Send(new NoticeMessage { Type = NoticeTypes.Status });
                if (reply is null) { Console.WriteLine(sender.NotReceiving); return Unreachable; }
                if (reply.Result != NoticeResults.Accepted)
                {
                    Console.WriteLine("EdgeBar did not confirm that it is receiving notices" + (reply.Detail is { Length: > 0 } why ? " (" + why + ")." : "."));
                    return Unreachable;
                }
                Console.WriteLine("EdgeBar is receiving notices." + (reply.Detail is { Length: > 0 } detail ? " " + detail : ""));
                return 0;
            }
            case NotifyCommandKind.Run: return await RunProgramAsync(command, sender);
            case NotifyCommandKind.List: return await ListAsync(command, sender);
            case NotifyCommandKind.Hook: return await HookAsync(command.Hook!, sender);
            default:
            {
                var message = command.Message!;
                if (command.JsonInput is { } file)
                {
                    if (ReadJson(file) is not { } read) return Usage;
                    if (NotifyCommandLine.Combine(read, message, Environment.GetEnvironmentVariable(EdgeBarCommandLine.SourceVariable) is { Length: > 0 } named ? named.Trim() : EdgeBarCommandLine.DefaultSource) is not { } whole)
                    {
                        Console.Error.WriteLine(Name + ": a title or body is needed");
                        return Usage;
                    }
                    message = whole;
                }
                if (message.Type == NoticeTypes.Agent && message.Icon is { } icon) message.Icon = AgentIconFile(icon, warn: true);
                if (message.Wait == true && message.Stop != true) return await WaitAsync(sender, message);
                int code = Report(await SendAsync(sender, message), sender.Unreachable, message);
                if (code == 0 && NotifyCommandLine.PrintsKey(message)) Console.WriteLine(message.ReplaceId);
                return code;
            }
        }
    }

    private static string Word(bool value) => value ? "true" : "false";

    private const int MaxHookInput = 8 * 1024 * 1024;

    private static async Task<int> HookAsync(AgentHookCommand hook, NotifySender sender)
    {
        System.Text.Json.JsonElement input;
        try
        {
            using var stream = sender.Input?.Invoke() ?? Console.OpenStandardInput();
            using var buffer = new MemoryStream();
            var chunk = new byte[16384];
            int n;
            while ((n = await stream.ReadAsync(chunk)) > 0)
            {
                buffer.Write(chunk, 0, n);
                if (buffer.Length > MaxHookInput) return Print(AgentHook.Quiet(hook.Format, ""));
            }
            ReadOnlySpan<byte> json = InputText.Utf8(buffer.ToArray());
            if (json.StartsWith("\uFEFF"u8)) json = json[3..];
            using var document = System.Text.Json.JsonDocument.Parse(json.ToArray());
            input = document.RootElement.Clone();
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { return Print(AgentHook.Quiet(hook.Format, "")); }
        bool chinese = System.Globalization.CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        var plan = AgentHook.Plan(hook.Format, hook.Id, hook.Name, input, chinese);
        if (hook.Icon is { } icon) Stamp(plan, icon);
        var quick = sender.SendQuick ?? sender.Send;
        if (plan.Report is { } report && await quick(report) is null) return Print(plan.Quiet);
        if (plan.Notice is { } notice && Prepare(notice) is null) await quick(notice);
        if (plan.Ask is not { } ask || sender.SendWaiting is null) return Print(plan.Quiet);
        while (Prepare(ask) is not null && ask.Code is { Length: > 256 } code) ask.Code = code[..(code.Length / 2)] + "…";
        if (Prepare(ask) is not null) return Print(plan.Quiet);
        var waiting = sender.SendWaiting(ask);
        if (plan.Watch is { } watch)
        {
            using var stop = new CancellationTokenSource();
            var watching = WatchAsync(watch, stop.Token);
            if (await Task.WhenAny(waiting, watching) == watching && await watching is { } moved)
            {
                await quick(moved);
                return Print(plan.Quiet);
            }
            stop.Cancel();
        }
        var (reply, result) = await waiting;
        if (reply?.Waiting != true || plan.Reply(result) is not { } output) return Print(plan.Quiet);
        Print(output);
        if (plan.Answered is { } answered) await quick(answered);
        return 0;
    }

    private static void Stamp(AgentHookPlan plan, string icon)
    {
        bool none = icon.Equals("none", StringComparison.OrdinalIgnoreCase);
        string? file = none ? null : AgentIconFile(icon, warn: false);
        foreach (var message in new[] { plan.Report, plan.Answered, plan.Watch?.Moved, plan.Watch?.Interrupted })
        {
            if (message?.Type != NoticeTypes.Agent) continue;
            if (none) message.HideIcon = true;
            else message.Icon = file;
        }
    }

    private const long MaxIconFile = 2_000_000;
    private static readonly string[] IconKinds = [".png", ".ico", ".jpg", ".jpeg", ".bmp"];

    internal static string? AgentIconFile(string icon, bool warn)
    {
        string? full = NotifyCommandLine.ResolveIcon(icon, OperatingSystem.IsWindows(), Path.GetFullPath, File.Exists);
        string? problem;
        try
        {
            var file = full is null ? null : new FileInfo(full);
            problem = file is null || full!.StartsWith(@"\\", StringComparison.Ordinal) ? "is not on a local drive"
                : !file.Exists ? "does not exist"
                : !IconKinds.Contains(file.Extension.ToLowerInvariant()) ? "is not a PNG, ICO, JPEG or BMP file"
                : file.Length is 0 or > MaxIconFile ? "is empty or larger than 2 MB"
                : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException) { problem = "is not a valid path"; }
        if (problem is null) return full;
        if (warn) Console.Error.WriteLine(Name + ": the icon " + icon + " " + problem + "; the report is sent without it.");
        return null;
    }

    private static readonly TimeSpan WatchEvery = TimeSpan.FromMilliseconds(400), StopFollows = TimeSpan.FromMilliseconds(500);
    private const int WatchBack = 2 * 1024 * 1024;

    private static async Task<NoticeMessage?> WatchAsync(AgentCallWatch watch, CancellationToken stop)
    {
        try
        {
            long start = AgentTranscripts.Length(watch.File);
            if (start < 0) { await Task.Delay(Timeout.Infinite, stop); return null; }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in AgentTranscripts.Lines(watch.File, Math.Max(0, start - WatchBack), start))
                using (var record = AgentTranscripts.Record(line))
                    if (record is not null) AgentTranscripts.Calls(record.RootElement, watch.Tool, watch.Call, ids);
            var tail = new TranscriptTail(watch.File, start);
            bool moved = false;
            while (true)
            {
                foreach (var line in tail.Read())
                    using (var record = AgentTranscripts.Record(line))
                    {
                        if (record is null) continue;
                        if (AgentTranscripts.Interrupted(record.RootElement)) return watch.Interrupted;
                        AgentTranscripts.Calls(record.RootElement, watch.Tool, watch.Call, ids);
                        moved |= AgentTranscripts.Result(record.RootElement, ids);
                    }
                if (moved)
                {
                    await Task.Delay(StopFollows, stop);
                    foreach (var line in tail.Read())
                        using (var record = AgentTranscripts.Record(line))
                            if (record is not null && AgentTranscripts.Interrupted(record.RootElement)) return watch.Interrupted;
                    return watch.Moved;
                }
                await Task.Delay(WatchEvery, stop);
            }
        }
        catch (OperationCanceledException) { return null; }
    }

    private static int Print(string? output)
    {
        if (output is null) return 0;
        Console.Out.Write(output);
        Console.Out.Flush();
        return 0;
    }

    private static readonly NoticeJson Readable = new(new System.Text.Json.JsonSerializerOptions(NoticeJson.Default.Options) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private const int MaxPages = 600;

    private static async Task<int> ListAsync(NotifyCommand command, NotifySender sender)
    {
        var listing = new NoticeListing();
        string? cursor = null;
        for (int page = 0; page < MaxPages; page++)
        {
            var request = new NoticeMessage { Type = NoticeTypes.List, AppName = command.Message?.AppName, Cursor = cursor };
            var reply = await sender.Send(request);
            if (reply?.Result != NoticeResults.Accepted) return Report(reply, sender.Unreachable, request);
            listing.Scope = reply.Scope ?? NoticeScopes.Cli;
            listing.Notices.AddRange(reply.Notices ?? []);
            cursor = reply.Cursor;
            if (cursor is null) break;
        }
        if (command.JsonOutput) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(listing, Readable.NoticeListing)); return 0; }
        if (listing.Scope != NoticeScopes.All)
            Console.Error.WriteLine("Only the notices of " + Name + " and other programs are listed. To list every notice, turn on \"Let the command line list and remove all notices\" in EdgeBar's settings (Notices › Apps).");
        if (listing.Notices.Count == 0) { Console.Error.WriteLine("No notices."); return 0; }
        foreach (var notice in listing.Notices) Console.WriteLine(Line(notice));
        return 0;
    }

    private static string Line(NoticeEntry notice)
    {
        var line = new StringBuilder(notice.Id).Append("  ").Append(notice.ReceivedAt.ToLocalTime().ToString("MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture))
            .Append("  ").Append(notice.Source);
        if (notice.Origin != "cli") line.Append(" (").Append(notice.Origin).Append(')');
        if (notice.Key is { Length: > 0 } key) line.Append("  key=").Append(key);
        foreach (var (on, word) in new[] { (notice.Unread, "unread"), (notice.Shown, "shown"), (notice.Waiting, "waiting"), (notice.Closed, "closed") })
            if (on) line.Append("  ").Append(word);
        string words = notice.Body.Length > 0 ? (notice.Title.Length > 0 ? notice.Title + " — " + notice.Body : notice.Body) : notice.Title;
        line.Append("  ").Append(words.ReplaceLineEndings(" "));
        return line.ToString();
    }

    private static NoticeMessage? ReadJson(string file)
    {
        byte[] json;
        try
        {
            if (file == "-")
            {
                using var input = Console.OpenStandardInput();
                using var buffer = new MemoryStream();
                var chunk = new byte[8192];
                int n;
                while ((n = input.Read(chunk, 0, chunk.Length)) > 0)
                {
                    buffer.Write(chunk, 0, n);
                    if (buffer.Length > MaxJson) { Console.Error.WriteLine(Name + ": the JSON on standard input is larger than a message may be."); return null; }
                }
                json = buffer.ToArray();
            }
            else
            {
                if (new FileInfo(file) is { Exists: true, Length: > MaxJson }) { Console.Error.WriteLine(Name + ": " + file + " is larger than a message may be."); return null; }
                json = File.ReadAllBytes(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.Error.WriteLine(Name + ": could not read " + (file == "-" ? "standard input" : file) + ": " + ex.Message);
            return null;
        }
        ReadOnlySpan<byte> text = InputText.Utf8(json, file: file != "-");
        if (text.StartsWith("﻿"u8)) text = text[3..];
        if (NoticeProtocol.Deserialize(text) is { } message) return message;
        Console.Error.WriteLine(Name + ": " + (file == "-" ? "standard input" : file) + " does not hold a message as JSON.");
        return null;
    }

    private static async Task<int> WaitAsync(NotifySender sender, NoticeMessage message)
    {
        if (sender.SendWaiting is null) { Console.Error.WriteLine(Name + ": this sender cannot wait for an answer."); return Usage; }
        if (Prepare(message) is { } tooLarge) return Report(tooLarge, sender.Unreachable, message);
        var (reply, result) = await sender.SendWaiting(message);
        int code = Report(reply, sender.Unreachable, message);
        if (code != 0) return code;
        if (reply!.Result == NoticeResults.Filtered) return Dismissed;
        if (reply.Waiting != true)
        {
            Console.Error.WriteLine(Name + ": the notice is shown, but this EdgeBar does not wait for an answer.");
            return 0;
        }
        if (result is null) { Console.Error.WriteLine(Name + ": the connection to EdgeBar ended before the notice was answered."); return Unreachable; }
        switch (result.Result)
        {
            case NoticeWaits.Action: Console.WriteLine(result.ActionKey ?? ""); return 0;
            case NoticeWaits.Expired: return Expired;
            default: return Dismissed;
        }
    }

    private static async Task<NoticeMessage?> SendAsync(NotifySender sender, NoticeMessage message)
        => Prepare(message) ?? await sender.Send(message);

    private static NoticeMessage? Prepare(NoticeMessage message)
    {
        NoticeProtocol.ClipTexts(message);
        bool windows = OperatingSystem.IsWindows();
        message.Icon = NotifyCommandLine.ResolveIcon(message.Icon, windows, Path.GetFullPath, File.Exists);
        message.Picture = NotifyCommandLine.ResolveIcon(message.Picture, windows, Path.GetFullPath, File.Exists);
        return NoticeProtocol.Serialize(message).Length > NoticeProtocol.MaxFrame - 512 ? NoticeProtocol.Reply(NoticeResults.Rejected, TooLarge) : null;
    }

    public static int Report(NoticeMessage? reply, string unreachable, NoticeMessage? sent = null)
    {
        if (reply is null) { Console.Error.WriteLine(Name + ": " + unreachable); return Unreachable; }
        if (reply is { Result: NoticeResults.Rejected, Detail: TooLarge })
        {
            Console.Error.WriteLine(Name + ": the message is too large to send, even with its texts cut to EdgeBar's limits.");
            return Usage;
        }
        if (reply is { Result: NoticeResults.Rejected, Detail: "no-reply" })
        {
            Console.Error.WriteLine(Name + ": EdgeBar did not answer in time; the notice may still be shown.");
            return Unreachable;
        }
        if (reply is { Result: NoticeResults.Rejected, Detail: "unknown-type" } && sent?.Type is NoticeTypes.List or NoticeTypes.Remove)
        {
            Console.Error.WriteLine(Name + ": this EdgeBar cannot " + sent.Type + " notices; update EdgeBar.");
            return Refused;
        }
        if (reply.Result == NoticeResults.Rejected) { Console.Error.WriteLine(Name + ": " + "EdgeBar refused the notice: " + (reply.Detail ?? "unknown reason")); return Refused; }
        if (reply is { Result: NoticeResults.Filtered, Detail: "no-timer" or "not-found" })
        {
            Console.Error.WriteLine(Name + ": " + (sent?.NoticeId is { } id ? "no notice " + Name + " can reach has the id " + id + " (" + Name + " notify list gives the ids)."
                : (sent?.Type == NoticeTypes.Remove ? "no notice has the key " : "no timer, stopwatch, event or open notice has the key ") + (sent?.ReplaceId ?? "given")
                    + " (one sent with -s is " + (sent?.Type == NoticeTypes.Remove ? "removed" : "stopped or closed") + " with the same -s)."));
            return Refused;
        }
        if (reply.Result == NoticeResults.Filtered) Console.Error.WriteLine(Name + ": received; EdgeBar's rules keep this source quiet.");
        if (reply is { Result: NoticeResults.Accepted, Detail: "windows-kept" })
            Console.Error.WriteLine(Name + ": removed from EdgeBar; Windows' notification center still has it (Windows did not allow removing it, or it changed meanwhile).");
        return 0;
    }

    private static async Task<int> RunProgramAsync(NotifyCommand command, NotifySender sender)
    {
        var watch = Stopwatch.StartNew();
        var (process, failure, report) = sender.Start(command.Program!);
        if (process is null) return report ? await ReportRunAsync(command, sender, failure, watch.Elapsed) : failure;
        using (process)
        {
            Console.CancelKeyPress += (_, e) => e.Cancel = true;
            await process.WaitForExitAsync();
            return await ReportRunAsync(command, sender, process.ExitCode, watch.Elapsed);
        }
    }

    private static async Task<int> ReportRunAsync(NotifyCommand command, NotifySender sender, int code, TimeSpan elapsed)
    {
        if (await SendAsync(sender, NotifyCommandLine.RunResult(command.Message!, code, elapsed)) is null)
            Console.Error.WriteLine(Name + ": the program finished, but EdgeBar could not be reached.");
        return code;
    }
}

public static class WindowsPrograms
{
    public const int NotFound = 9009;

    private static readonly HashSet<string> Builtins = new(StringComparer.OrdinalIgnoreCase)
    {
        "assoc", "cd", "chdir", "cls", "copy", "date", "del", "dir", "echo", "erase", "ftype", "md", "mkdir", "mklink",
        "move", "path", "rd", "ren", "rename", "rmdir", "set", "time", "title", "type", "ver", "vol"
    };

    public static bool Reparses(string name) => name.Equals("call", StringComparison.OrdinalIgnoreCase) || name.Equals("start", StringComparison.OrdinalIgnoreCase);

    public static string? Find(string name, string? path, string? pathExt, Func<string, bool> exists, string? skip = null)
    {
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || name.Contains('*') || name.Contains('?')) return null;
        var extensions = (string.IsNullOrWhiteSpace(pathExt) ? ".COM;.EXE;.BAT;.CMD" : pathExt).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (name.Contains('\\') || name.Contains('/') || name.Contains(':'))
            return Candidates(Path.GetFullPath(name), extensions).FirstOrDefault(exists);
        string? skipped = skip is null ? null : Folder(skip);
        foreach (var folder in (path ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var folderPath = folder.Trim('"');
            if (!Path.IsPathFullyQualified(folderPath)) continue;
            if (skipped is not null && string.Equals(Folder(folderPath), skipped, StringComparison.OrdinalIgnoreCase)) continue;
            if (Candidates(Path.Combine(folderPath, name), extensions).FirstOrDefault(exists) is { } found) return found;
        }
        return null;
    }

    private static string Folder(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static IEnumerable<string> Candidates(string file, string[] extensions)
    {
        if (extensions.Any(extension => file.EndsWith(extension, StringComparison.OrdinalIgnoreCase))) return [file];
        var appended = extensions.Select(extension => file + extension);
        return Path.HasExtension(file) ? appended.Prepend(file) : appended;
    }

    public static bool IsBuiltin(string name) => Builtins.Contains(name);

    public static bool RunsDirectly(string file)
        => file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".com", StringComparison.OrdinalIgnoreCase);

    public static string? CmdArguments(string program, IEnumerable<string> arguments, bool builtin)
    {
        var line = new StringBuilder("/e:on /d /v:off /s /c \"");
        if (builtin) line.Append(program);
        else
        {
            if (program.Length == 0 || program.Contains('"') || program.EndsWith('\\') || Unsafe(program)) return null;
            line.Append('"');
            AppendEscaped(line, program);
            line.Append('"');
        }
        foreach (var argument in arguments)
        {
            if (Unsafe(argument)) return null;
            line.Append(' ');
            AppendArgument(line, argument);
        }
        return line.Append('"').ToString();
    }

    private static bool Unsafe(string text) => text.IndexOfAny(['\r', '\n', '\0']) >= 0;

    private static void AppendArgument(StringBuilder line, string argument)
    {
        bool quote = argument.Length == 0 || argument.EndsWith('\\');
        foreach (char c in argument)
            if (c < 128 && !(char.IsAsciiLetterOrDigit(c) || "#$*+-./:?@\\_".Contains(c)) || char.IsControl(c)) { quote = true; break; }
        if (!quote) { line.Append(argument); return; }
        line.Append('"');
        int backslashes = AppendEscaped(line, argument);
        line.Append('\\', backslashes).Append('"');
    }

    private static int AppendEscaped(StringBuilder line, string text)
    {
        int backslashes = 0;
        foreach (char c in text)
        {
            if (c == '\\') { backslashes++; line.Append(c); continue; }
            if (c == '"') line.Append('\\', backslashes).Append('"');
            else if (c == '%') line.Append("%%cd:~,");
            backslashes = 0;
            line.Append(c);
        }
        return backslashes;
    }
}
