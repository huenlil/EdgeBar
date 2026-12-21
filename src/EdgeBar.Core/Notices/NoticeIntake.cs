using EdgeBar.Core.Agents;
using EdgeBar.Protocol;

namespace EdgeBar.Core.Notices;

public static class NoticeIntake
{
    public static NoticeInput FromPipe(NoticeMessage message, DateTimeOffset? now = null, TimeZoneInfo? zone = null)
    {
        string name = Name(message.AppName, "edgebar-notify");
        string? distro = Blank(message.Distro) is { } named && IsDistroName(named) ? named : null;
        string instance = CliInstance(distro, name, message);
        if (distro is not null) instance = PipePrefix + instance["cli:".Length..];
        return Build(message, NoticeOrigin.Cli, NoticeKeys.Cli(distro, name), name, distro, instance, NoticeCapabilities.None, now, zone);
    }

    private const string PipePrefix = "pipe:";

    public static bool ViaPipe(string instanceKey) => instanceKey.StartsWith(PipePrefix, StringComparison.Ordinal);

    public static NoticeInput FromAgent(NoticeMessage message, string distro, bool agentIsServer, DateTimeOffset? now = null, TimeZoneInfo? zone = null)
    {
        if (message.Origin == "dbus")
        {
            string name = Name(message.AppName, Loc.S("noticeintake.linux_app"));
            var capabilities = agentIsServer ? NoticeCapabilities.ReportDismissal | (message.Actions is { Count: > 0 } ? NoticeCapabilities.Actions : 0) : NoticeCapabilities.None;
            string instance = $"wsl:{distro}:{message.Session ?? ""}:{message.NativeId ?? Guid.NewGuid().ToString("N")}";
            return Build(message, NoticeOrigin.Wsl, NoticeKeys.Wsl(distro, name), name, distro, instance, capabilities, now, zone);
        }
        string cliName = Name(message.AppName, "edgebar-notify");
        return Build(message, NoticeOrigin.Cli, NoticeKeys.Cli(distro, cliName), cliName, distro, CliInstance(distro, cliName, message), NoticeCapabilities.None, now, zone);
    }

    public static string? RefusalFromAgent(NoticeMessage message, bool noticesOn, bool distroOn)
        => !noticesOn && message.Type != NoticeTypes.Agent ? "notices-off" : !distroOn ? "distro-off" : NoticeProtocol.Validate(message);

    public static bool AnswersFromAgent(NoticeMessage message)
        => message.Type is NoticeTypes.Notify or NoticeTypes.List or NoticeTypes.Remove or NoticeTypes.Agent && message.Origin == "cli" && message.EventId is not null;

    public static Task<NoticeMessage> DispatchAgentReport(NoticeMessage message, string distro, bool admitted, Func<NoticeMessage, Task<NoticeMessage>>? report)
    {
        if (report is null) return Task.FromResult(NoticeProtocol.Reply(NoticeResults.Rejected, "unknown-type", message.EventId));
        if (!admitted) return Task.FromResult(NoticeProtocol.Reply(NoticeResults.Rejected, "rate-limited", message.EventId));
        message.Distro = distro;
        return report(message);
    }

    public static bool ValidateFromAgent(NoticeMessage message, out NoticeMessage? refusal)
    {
        if (NoticeProtocol.Validate(message) is not { } problem) { refusal = null; return true; }
        refusal = AnswersFromAgent(message) ? NoticeProtocol.Reply(NoticeResults.Rejected, problem, message.EventId) : null;
        return false;
    }

    public static Task ReadAgentFramesAsync(
        Stream stream,
        IntakeGate intake,
        Action<NoticeMessage> send,
        Action<NoticeMessage> onStatus,
        Action<NoticeMessage> onReceived,
        Action<Exception> log,
        Func<long>? clock = null)
        => NoticeFrames.ReadEachAsync(stream, message =>
        {
            if (!ValidateFromAgent(message, out var validationRefusal))
            {
                if (validationRefusal is not null) send(validationRefusal);
                return;
            }
            if (message.Type == NoticeTypes.Status)
            {
                onStatus(message);
                return;
            }
            if (!AdmitFromAgent(intake, message, (clock ?? (() => Environment.TickCount64))(), out var refusal))
            {
                if (refusal is not null) send(refusal);
                return;
            }
            onReceived(message);
        }, log);

    public static bool AdmitFromAgent(IntakeGate gate, NoticeMessage message, long nowMilliseconds, out NoticeMessage? refusal)
    {
        refusal = null;
        if (message.Type is not (NoticeTypes.Notify or NoticeTypes.List or NoticeTypes.Remove or NoticeTypes.Agent) || gate.Admit(nowMilliseconds)) return true;
        if (message.Origin == "cli" && message.EventId is { } id) refusal = NoticeProtocol.Reply(NoticeResults.Rejected, "rate-limited", id);
        return false;
    }

    private static string CliInstance(string? distro, string name, NoticeMessage message)
        => $"cli:{distro}:{name}:" + (Blank(message.EventId) ?? Guid.NewGuid().ToString("N"));

    private static NoticeInput Build(NoticeMessage message, NoticeOrigin origin, string appKey, string appName, string? distro, string instance, NoticeCapabilities capabilities,
        DateTimeOffset? now, TimeZoneInfo? zone) => new()
    {
        Origin = origin, AppKey = appKey, AppName = appName, AppId = NoticeText.Clean(message.AppId ?? "", singleLine: true), Distro = distro, InstanceKey = instance,
        ReplaceKey = Blank(message.ReplaceId), EventId = Blank(message.EventId),
        Title = message.Title ?? "", Body = message.Body ?? "", IconRef = IconRef(message.Icon, origin, distro),
        CreatedAt = message.CreatedAt, Age = message.AgeMs is >= 0 and var age ? TimeSpan.FromMilliseconds(age) : null, Category = NoticeKeys.Category(message.Category), PriorityHint = NoticeKeys.Priority(message.Priority),
        Progress = message.Progress,
        Capabilities = capabilities | (origin == NoticeOrigin.Cli && Waits(message) ? NoticeCapabilities.Actions : 0),
        Actions = origin == NoticeOrigin.Cli ? Buttons(message, distro) : DesktopActions(message, capabilities),
        ExitCode = message.ExitCode, DurationMs = message.DurationMs, Command = Blank(message.Command),
        Timing = NoticeTimeIntake.Resolve(message, now ?? DateTimeOffset.UtcNow, zone ?? TimeZoneInfo.Local),
        StopTiming = message.Stop == true, TargetId = Blank(message.NoticeId),
        Transient = message.Transient == true,
        Level = NoticeKeys.Level(message.Level), Align = NoticeKeys.Align(message.Align),
        Slot = NoticeKeys.Slot(message.Slot), Glow = NoticeKeys.Color(message.Glow),
        Context = NoticeText.Clean(message.Context ?? "", singleLine: true).Trim(),
        Picture = IconRef(message.Picture, origin, distro), HideIcon = message.HideIcon == true,
        Unlisted = message.History == false && !Waits(message),
        Awaited = Waits(message),
        Questions = Waits(message) && origin == NoticeOrigin.Cli ? Questions(message) : [],
        Code = message.Code is { Length: > 0 } code ? NoticeText.Clean(code).Trim() : "",
        Timeout = message.TimeoutMs is { } limit ? TimeSpan.FromMilliseconds(Math.Clamp(limit, NoticeProtocol.MinTimeoutMs, NoticeProtocol.MaxTimeoutMs)) : null
    };

    public static bool Waits(NoticeMessage message)
        => message.Wait == true && message.Stop != true && message.Kind is not (NoticeTimes.Countdown or NoticeTimes.Stopwatch or NoticeTimes.Event);

    private static List<NoticeQuestion> Questions(NoticeMessage message)
        => message.Questions is not { } questions ? [] : [.. questions.Where(q => q is not null && !string.IsNullOrWhiteSpace(q.Question)).Select(q => new NoticeQuestion
        {
            Id = q.Id, Header = q.Header is { Length: > 0 } header ? NoticeText.Clean(header, singleLine: true).Trim() : null, Question = NoticeText.Clean(q.Question).Trim(),
            MultiSelect = q.MultiSelect == true, AllowOther = q.AllowOther == true || q.Options is not { Count: > 0 },
            Options = [.. (q.Options ?? []).Select(o => new NoticeOption { Key = o.Key, Label = NoticeText.Clean(o.Label, singleLine: true).Trim(), Description = o.Description is { Length: > 0 } d ? NoticeText.Clean(d).Trim() : null })]
        })];

    public const int MaxButtons = 4;
    public const int MaxAgentButtons = 6;
    public static int ButtonLimit(string? replaceKey) => AgentKeys.Ask(replaceKey) is not null ? MaxAgentButtons : MaxButtons;

    private static List<NoticeAction> DesktopActions(NoticeMessage message, NoticeCapabilities capabilities)
        => (capabilities & NoticeCapabilities.Actions) != 0 && message.Actions is { } actions ? actions.Select(a => new NoticeAction(a.Key, Name(a.Label, a.Key))).ToList() : [];

    private static List<NoticeAction> Buttons(NoticeMessage message, string? distro)
    {
        var buttons = new List<NoticeAction>();
        if (message.Actions is not { } actions) return buttons;
        bool waits = Waits(message), main = false;
        int limit = ButtonLimit(Blank(message.ReplaceId));
        foreach (var action in actions)
        {
            if (buttons.Count >= limit) break;
            if (action is null || Blank(action.Key) is not { } key) continue;
            string label = Name(action.Label, key);
            bool primary = !main && string.Equals(action.Style, NoticeActionTypes.Primary, StringComparison.OrdinalIgnoreCase);
            NoticeAction? button = action.Type?.Trim().ToLowerInvariant() switch
            {
                null or "" or NoticeActionTypes.Reply => waits ? new(key, label, NoticeActionKind.Reply, null, primary) : null,
                NoticeActionTypes.Copy => action.Value is { Length: > 0 } text ? new(key, label, NoticeActionKind.Copy, text, primary) : null,
                NoticeActionTypes.Open => OpenTarget(action.Value, distro) is { } target ? new(key, label, NoticeActionKind.Open, target, primary) : null,
                _ => null
            };
            if (button is null || buttons.Any(b => b.Key == button.Key)) continue;
            main |= primary;
            buttons.Add(button);
        }
        return buttons;
    }

    public const string AppTarget = "app:";

    private static readonly HashSet<string> Runnable = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".msc", ".msi", ".msp", ".msix", ".appx", ".scr", ".pif", ".cpl",
        ".lnk", ".url", ".reg", ".hta", ".jar", ".py", ".pyw", ".appref-ms", ".application", ".gadget", ".inf", ".scf", ".sh", ".dll", ".sys", ".appinstaller"
    };

    public static bool Runs(string path)
    {
        string extension;
        try { extension = Path.GetExtension(path.TrimEnd(' ', '.')); }
        catch (ArgumentException) { return true; }
        return extension.Length == 0 || Runnable.Contains(extension)
            || (Environment.GetEnvironmentVariable("PATHEXT") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    public static string? OpenTarget(string? value, string? distro)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        if (value.Length > NoticeProtocol.MaxActionValue || value.Any(char.IsControl)) return null;
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https") return uri.IsWellFormedOriginalString() || uri.Host.Length > 0 ? uri.AbsoluteUri : null;
        if (distro is not null) return null;
        if (value.StartsWith(AppTarget, StringComparison.OrdinalIgnoreCase))
        {
            string id = value[AppTarget.Length..].Trim();
            return id.Length is > 0 and <= 256 && id.IndexOfAny(['\\', '/', '"', ' ', '*', '?', '<', '>', '|']) < 0 ? AppTarget + id : null;
        }
        return IsLocalWindowsPath(value) ? value.Replace('/', '\\') : null;
    }

    public static string? IconRef(string? icon, NoticeOrigin origin, string? distro)
    {
        if (string.IsNullOrWhiteSpace(icon)) return null;
        icon = icon.Trim();
        if (icon.Contains("://", StringComparison.Ordinal) && !icon.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) return null;
        if (icon.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) icon = Uri.TryCreate(icon, UriKind.Absolute, out var uri) ? uri.LocalPath : "";
        if (icon.Length == 0 || icon.Length > 1024 || icon.Any(char.IsControl)) return null;
        if (distro is null) return IsLocalWindowsPath(icon) ? "file:" + icon : null;
        return IsLinuxIcon(icon) ? $"wsl:{distro}:{icon}" : null;
    }

    public static bool IsLocalWindowsPath(string path)
    {
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/')) return false;
        if (path.IndexOf(':', 2) >= 0 || path.Contains("..", StringComparison.Ordinal) || path.Contains("\\\\", StringComparison.Ordinal) || path.Contains("//", StringComparison.Ordinal)) return false;
        return path.IndexOfAny(['*', '?', '"', '<', '>', '|']) < 0;
    }

    public static bool IsLinuxIcon(string icon)
    {
        if (icon.IndexOfAny(['\\', ':', '*', '?', '"', '<', '>', '|']) >= 0) return false;
        if (icon.Split('/').Any(part => part == "..")) return false;
        return icon.StartsWith('/') ? !icon.StartsWith("//", StringComparison.Ordinal) : icon.IndexOf('/') < 0;
    }

    public static bool IsDistroName(string name)
        => name.Length is > 0 and <= 64 && name is not ("." or "..") && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    private static string Name(string? name, string fallback) => NoticeText.Clean(name ?? "", singleLine: true).Trim() is { Length: > 0 } clean ? clean : fallback;
    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
