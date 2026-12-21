namespace EdgeBar.Core;

public sealed class TrackNoticeGate
{
    public static readonly TimeSpan StartWindow = TimeSpan.FromSeconds(5);
    private DateTimeOffset? _until;
    public bool Armed => _until is not null;

    public void Arm(DateTimeOffset now) => _until = now + StartWindow;
    public void Disarm() => _until = null;
    public bool Observe(MediaTrack? track, DateTimeOffset now)
    {
        if (_until is not { } until || track is null) return false;
        if (track.State != MediaState.Playing) return false;
        _until = null;
        return now <= until;
    }
}
