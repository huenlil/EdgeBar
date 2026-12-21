using System.Text.Json.Serialization;

namespace EdgeBar.Core.Notices;

public enum NoticeOrigin { Windows, Wsl, Cli, Test, Internal }
public enum NoticeCategory { Message, Task, Success, Warning, Error, Info }
public enum NoticePriority { Low, Normal, High }
public enum NoticeLevel { Auto, Silent, Plain, Glow, Lively, Persistent }
public enum NoticeSlot { Island, Usage, Music, Monitor, Clock, Transfer, Devices }
public enum NoticeAlign { Left, Center, Right }

[Flags]
public enum NoticeCapabilities
{
    None = 0,
    OpenApp = 1,
    Actions = 2,
    ReportDismissal = 4
}

public enum NoticeActionKind { Reply, Copy, Open }

public sealed record NoticeAction(string Key, string Label, NoticeActionKind Kind = NoticeActionKind.Reply, string? Value = null, bool Primary = false);

public sealed record NoticeInput
{
    public required NoticeOrigin Origin { get; init; }
    public required string AppKey { get; init; }
    public required string AppName { get; init; }
    public required string InstanceKey { get; init; }
    public string AppId { get; init; } = "";
    public string? Distro { get; init; }
    public string? ReplaceKey { get; init; }
    public string? Replaces { get; init; }
    public string? EventId { get; init; }
    public string Title { get; init; } = "";
    public string Body { get; init; } = "";
    public string? IconRef { get; init; }
    public string? Picture { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public TimeSpan? Age { get; init; }
    public NoticeCategory Category { get; init; } = NoticeCategory.Message;
    public NoticePriority PriorityHint { get; init; } = NoticePriority.Normal;
    public double? Progress { get; init; }
    public IReadOnlyList<NoticeAction> Actions { get; init; } = [];
    public NoticeCapabilities Capabilities { get; init; }
    public int? ExitCode { get; init; }
    public long? DurationMs { get; init; }
    public string? Command { get; init; }
    public NoticeTiming? Timing { get; init; }
    public bool StopTiming { get; init; }
    public string? TargetId { get; init; }
    public bool Missed { get; init; }
    public bool Redelivery { get; init; }
    public WindowsNoticeVersion WindowsVersion { get; init; }
    public bool Call { get; init; }
    public bool Transient { get; init; }
    public NoticeLevel Level { get; init; }
    public NoticeAlign? Align { get; init; }
    public NoticeSlot? Slot { get; init; }
    public string? Glow { get; init; }
    public string? Ink { get; init; }
    public string Context { get; init; } = "";
    public bool HideIcon { get; init; }
    public bool Unlisted { get; init; }
    public bool Awaited { get; init; }
    // How long it may stay until handled; null takes AttentionCoordinator.PersistentLimit.
    public TimeSpan? Timeout { get; init; }
    public IReadOnlyList<EdgeBar.Protocol.NoticeQuestion> Questions { get; init; } = [];
    public string Code { get; init; } = "";
    public ToastLaunch? Launch { get; init; }
}

public sealed class Notice
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string InstanceKey { get; set; } = "";
    public string AppKey { get; set; } = "";
    public string AppName { get; set; } = "";
    public string AppId { get; set; } = "";
    public NoticeOrigin Origin { get; set; }
    public string? Distro { get; set; }
    public string? ReplaceKey { get; set; }
    public string? EventId { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string? IconRef { get; set; }
    public string? Picture { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public NoticeCategory Category { get; set; }
    public NoticePriority Priority { get; set; } = NoticePriority.Normal;
    public double? Progress { get; set; }
    public List<NoticeAction> Actions { get; set; } = [];
    public NoticeCapabilities Capabilities { get; set; }
    public bool SourcePresent { get; set; } = true;
    public bool Viewed { get; set; }
    public bool AgendaDismissed { get; set; }
    public int Revision { get; set; }
    public NoticeTiming? Timing { get; set; }
    public bool Call { get; set; }
    public bool Transient { get; set; }
    public NoticeLevel Level { get; set; }
    public NoticeAlign? Align { get; set; }
    public NoticeSlot? Slot { get; set; }
    public string? Glow { get; set; }
    public string? Ink { get; set; }
    public string Context { get; set; } = "";
    public bool HideIcon { get; set; }
    [JsonIgnore] public bool Unlisted { get; set; }
    [JsonIgnore] public bool Awaited { get; set; }
    [JsonIgnore] public TimeSpan? Timeout { get; set; }
    [JsonIgnore] public IReadOnlyList<EdgeBar.Protocol.NoticeQuestion> Questions { get; set; } = [];
    public string Code { get; set; } = "";
    public ToastLaunch? Launch { get; set; }
    [JsonIgnore] public bool HasProgress => Progress is not null;
    [JsonIgnore] public NoticeTimeKind TimeKind => Timing?.Kind ?? NoticeTimeKind.None;
    public Notice Copy() { var copy = (Notice)MemberwiseClone(); copy.Actions = [.. Actions]; copy.Timing = Timing?.Copy(); return copy; }
}

public sealed class NoticeAppRule
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public NoticeLevel Level { get; set; }
    public NoticeLevelStyles? Styles { get; set; }
    public NoticeLevelStyles? SavedStyles { get; set; }
    public string AccentColor { get; set; } = "";
    public NoticeAppRule Copy() { var copy = (NoticeAppRule)MemberwiseClone(); copy.Styles = Styles?.Copy(); copy.SavedStyles = SavedStyles?.Copy(); return copy; }
}

public sealed class NoticeKnownApp
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public NoticeOrigin Origin { get; set; }
    public string? IconRef { get; set; }
    public DateTimeOffset LastSeen { get; set; }
    public bool Agent { get; set; }
}

public static class NoticeKeys
{
    public static string Windows(string appUserModelId) => "windows:" + appUserModelId;
    public static string Wsl(string distro, string appName) => "wsl:" + distro + ":" + appName;
    public static string Cli(string? distro, string appName) => distro is null ? "cli:" + appName : "cli:" + distro + ":" + appName;
    public static bool OnAppList(string appKey) => appKey.StartsWith("windows:", StringComparison.Ordinal) && appKey != UnknownWindowsApp;
    public const string UnknownWindowsApp = "windows:";
    public static NoticeCategory Category(string? text) => text switch
    {
        "task" => NoticeCategory.Task, "success" => NoticeCategory.Success, "warning" => NoticeCategory.Warning,
        "error" => NoticeCategory.Error, "info" => NoticeCategory.Info, _ => NoticeCategory.Message
    };
    public static NoticePriority Priority(string? text) => text switch { "low" => NoticePriority.Low, "high" => NoticePriority.High, _ => NoticePriority.Normal };
    public const string InternalPrefix = "edgebar:";
    public static string Internal(string module) => InternalPrefix + module;
    public static NoticeLevel Level(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "silent" or "0" => NoticeLevel.Silent, "plain" or "1" => NoticeLevel.Plain, "flash" or "glow" or "lively" or "2" => NoticeLevel.Glow,
        "persistent" or "3" => NoticeLevel.Persistent, _ => NoticeLevel.Auto
    };
    public static CompactPart? Part(NoticeSlot slot) => slot switch
    {
        NoticeSlot.Usage => CompactPart.Rings, NoticeSlot.Music => CompactPart.Music, NoticeSlot.Monitor => CompactPart.Monitor,
        NoticeSlot.Clock => CompactPart.Clock, NoticeSlot.Transfer => CompactPart.Transfer, NoticeSlot.Devices => CompactPart.Devices, _ => null
    };
    public static NoticeSlot? Slot(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "island" => NoticeSlot.Island, "usage" => NoticeSlot.Usage, "music" => NoticeSlot.Music, "monitor" => NoticeSlot.Monitor,
        "clock" => NoticeSlot.Clock, "transfer" => NoticeSlot.Transfer, "devices" => NoticeSlot.Devices, _ => null
    };
    public static string? Color(string? text)
        => text?.Trim() is { Length: 7 } hex && hex[0] == '#' && hex.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0 ? hex.ToUpperInvariant() : null;
    public static NoticeAlign? Align(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "left" => NoticeAlign.Left, "center" => NoticeAlign.Center, "right" => NoticeAlign.Right, _ => null
    };
}
