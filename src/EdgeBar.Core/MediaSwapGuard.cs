namespace EdgeBar.Core;

public sealed class MediaSwapGuard
{
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(1.5);
    public static readonly TimeSpan FreshStart = TimeSpan.FromSeconds(3);
    private DateTimeOffset? _since;
    public DateTimeOffset? RecheckAt => _since + Hold;

    public bool Holds(MediaTrack? shown, MediaTrack read, DateTimeOffset now)
    {
        if (shown is not { State: MediaState.Playing } || string.IsNullOrWhiteSpace(shown.Title) ||
            !string.IsNullOrWhiteSpace(read.Title) && (MediaRouting.SameSong(shown, read) || Fresh(read, now)))
        { _since = null; return false; }
        _since ??= now;
        if (now - _since < Hold) return true;
        _since = null; return false;
    }
    private static bool Fresh(MediaTrack read, DateTimeOffset now) =>
        read.State == MediaState.Playing && (!read.HasTimeline || read.Position(now) <= FreshStart);
}