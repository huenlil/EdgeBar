namespace EdgeBar.Core;

public enum MemoryMode { Saver, Balanced, Smooth }

public sealed record MemoryPlan
{
    public bool TrimWhenIdle { get; init; }
    public TimeSpan TrimAfter { get; init; }
    public TimeSpan TrimEvery { get; init; }
    public TimeSpan ReleaseAfter { get; init; }
    public TimeSpan ReadingsLinger { get; init; }
    public bool LingerExtras { get; init; }
    public bool KeepReading { get; init; }
    public bool KeepCaches { get; init; }
    public TimeSpan MediaLinger { get; init; }
    public int RecentCovers { get; init; }
    public int PointerFarMilliseconds { get; init; }
    public bool WarmAtStart { get; init; }
    public int CollapsedSeconds { get; init; } = 1;

    public int RowKaraokeFrames { get; init; }
    public int PageKaraokeFrames { get; init; }
    public int RowBarsFrames { get; init; }
    public int PageBarsFrames { get; init; }
    public int GlideFrames { get; init; }
    public int ResizeFrames { get; init; }
    public int ScrollLaps { get; init; }
    public bool CarouselGlides { get; init; }
    public int AgentFrames { get; init; }
    public CompactSmoothing Smoothing { get; init; }
    public TimeSpan? TidyEvery { get; init; }
    public const long TidyAbove = 12L << 20;
    public TimeSpan? IdleRelease { get; init; }

    public const int PageSeconds = 1;
    public int ReadingSeconds(bool pageOpen) => pageOpen ? PageSeconds : CollapsedSeconds;

    public static readonly TimeSpan OwedAfter = TimeSpan.FromMinutes(1);

    public DateTime? TrimDue(DateTime usedAt, DateTime? trimmedAt)
    {
        if (trimmedAt is not { } last) return usedAt + (TrimWhenIdle && TrimAfter < OwedAfter ? TrimAfter : OwedAfter);
        if (!TrimWhenIdle) return null;
        DateTime quiet = usedAt + TrimAfter, again = last + TrimEvery;
        return again > quiet ? again : quiet;
    }

    public DateTime? NextTrim(DateTime usedAt, DateTime? trimmedAt, DateTime seenAt, bool unseen)
    {
        if (unseen || TrimDue(usedAt, trimmedAt) is not { } due) return null;
        if (trimmedAt is not null && seenAt + TrimEvery > due) due = seenAt + TrimEvery;
        return due;
    }

    public static bool ReleasesWhenUnseen(DateTime usedAt, DateTime? trimmedAt, DateTime? unseenReleasedAt) =>
        trimmedAt is not { } last || last != unseenReleasedAt || usedAt > last;

    public static readonly MemoryPlan Saver = new()
    {
        TrimWhenIdle = true, TrimAfter = TimeSpan.FromSeconds(45), TrimEvery = TimeSpan.FromMinutes(2), ReleaseAfter = TimeSpan.FromSeconds(30),
        ReadingsLinger = TimeSpan.FromSeconds(3), LingerExtras = false, KeepCaches = false, MediaLinger = TimeSpan.Zero, RecentCovers = 4,
        PointerFarMilliseconds = 320, WarmAtStart = false, CollapsedSeconds = 2,
        RowKaraokeFrames = 15, PageKaraokeFrames = 30, RowBarsFrames = 15, PageBarsFrames = 15, GlideFrames = 30, ResizeFrames = 30, ScrollLaps = 1,
        CarouselGlides = false, AgentFrames = 15, Smoothing = CompactSmoothing.Off
    };
    public static readonly MemoryPlan Balanced = new()
    {
        TrimWhenIdle = true, TrimAfter = TimeSpan.FromMinutes(3), TrimEvery = TimeSpan.FromMinutes(5), ReleaseAfter = TimeSpan.FromMinutes(2),
        ReadingsLinger = TimeSpan.FromSeconds(10), LingerExtras = true, KeepCaches = false, MediaLinger = TimeSpan.FromSeconds(5), RecentCovers = 16,
        PointerFarMilliseconds = 160, WarmAtStart = false, CollapsedSeconds = 1,
        RowKaraokeFrames = 30, PageKaraokeFrames = 60, RowBarsFrames = 15, PageBarsFrames = 30, GlideFrames = 30, ResizeFrames = 60, ScrollLaps = 3,
        CarouselGlides = true, AgentFrames = 30, Smoothing = CompactSmoothing.Ten
    };
    public static readonly MemoryPlan Smooth = new()
    {
        TrimWhenIdle = false, ReleaseAfter = TimeSpan.FromMinutes(5),
        ReadingsLinger = TimeSpan.FromMinutes(1), LingerExtras = true, KeepReading = true, KeepCaches = true, MediaLinger = TimeSpan.FromSeconds(30), RecentCovers = 32,
        PointerFarMilliseconds = 160, WarmAtStart = true, TidyEvery = TimeSpan.FromMinutes(3),
        IdleRelease = TimeSpan.FromMinutes(10), CollapsedSeconds = 1,
        RowKaraokeFrames = 60, PageKaraokeFrames = 60, RowBarsFrames = 30, PageBarsFrames = 60, GlideFrames = 60, ResizeFrames = 0, ScrollLaps = 3,
        CarouselGlides = true, AgentFrames = 60, Smoothing = CompactSmoothing.Thirty
    };

    public static MemoryPlan For(MemoryMode mode) => mode switch { MemoryMode.Saver => Saver, MemoryMode.Smooth => Smooth, _ => Balanced };
}
