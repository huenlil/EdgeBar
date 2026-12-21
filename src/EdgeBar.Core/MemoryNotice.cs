using EdgeBar.Core.Notices;

namespace EdgeBar.Core;

public static class MemoryNotice
{
    public static readonly string AppKey = NoticeKeys.Internal("memory");
    public const string ReplaceKey = "memory";
    public const string IconRef = "glyph:system";
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(10);

    public enum Kind { Released, Recent, AfterSettings }

    public static bool Owns(Notice? notice) => notice is { Origin: NoticeOrigin.Internal } && notice.AppKey == AppKey;

    public static bool Cooling(DateTime last, DateTime now) => now - last < Cooldown;

    public static string Title(Kind kind, long freedBytes) => kind switch
    {
        Kind.Recent => Loc.S("memorynotice.memory_was_just_freed_try_again"),
        Kind.AfterSettings => Loc.S("memorynotice.memory_will_be_freed_when_the"),
        _ when freedBytes < 0 => Loc.S("memorynotice.memory_freed"),
        _ when freedBytes < 1L << 20 => Loc.S("memorynotice.freed_less_than_1_mb"),
        _ => Loc.S("memorynotice.freed_mb", Megabytes(freedBytes))
    };

    public static long Megabytes(long bytes) => (long)Math.Round(Math.Max(0, bytes) / 1048576.0, MidpointRounding.AwayFromZero);

    public static NoticeInput Input(Kind kind, long freedBytes, DateTimeOffset now) => new()
    {
        Origin = NoticeOrigin.Internal,
        AppKey = AppKey,
        AppName = Loc.S("common.memory"),
        InstanceKey = $"memory:{kind}:{now.ToUnixTimeMilliseconds()}",
        ReplaceKey = ReplaceKey,
        IconRef = IconRef,
        HideIcon = true,
        Title = Title(kind, freedBytes),
        Category = NoticeCategory.Info,
        Level = NoticeLevel.Plain,
        CreatedAt = now,
        Unlisted = true
    };
}
