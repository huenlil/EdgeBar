namespace EdgeBar.Core;

public sealed class MusicTimelineHold
{
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(2), PendingHold = TimeSpan.FromSeconds(8);
    private MediaTrack? _last;
    private DateTimeOffset? _until;
    public DateTimeOffset? Until => _until;

    public void Observe(MediaTrack? track, DateTimeOffset now)
    {
        if (track is null || track.HasTimeline || _last?.Id != track.Id) _until = null;
        else if (_last.HasTimeline) _until = now + (track.TimelinePending ? PendingHold : Hold);
        else if (_until is { } until && !track.TimelinePending && until > now + Hold) _until = now + Hold;
        _last = track;
    }
    public bool Holds(DateTimeOffset now) => _until > now;
}
