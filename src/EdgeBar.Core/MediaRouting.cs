namespace EdgeBar.Core;

public static class MediaRouting
{
    public static bool SameSong(MediaTrack a, MediaTrack b) =>
        string.Equals(a.Title.Trim(), b.Title.Trim(), StringComparison.OrdinalIgnoreCase) && SameArtists(a.Artist, b.Artist);
    private static bool SameArtists(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return true;
        if (string.Equals(Joined(a), Joined(b), StringComparison.OrdinalIgnoreCase)) return true;
        var first = Names(a); var second = Names(b);
        return first.Count > 0 && second.Count > 0 && (first.IsSubsetOf(second) || second.IsSubsetOf(first));
    }
    private static readonly char[] ArtistSeparators = ['/', ',', '\u3001', '&', ';', '\uFF0F', '\uFF0C', '\uFF06', '\uFF1B'];
    private static string Joined(string value) => string.Concat(value.Where(c => !char.IsWhiteSpace(c) && Array.IndexOf(ArtistSeparators, c) < 0));
    private static HashSet<string> Names(string value) => value.Split(ArtistSeparators, StringSplitOptions.RemoveEmptyEntries)
        .Select(Joined).Where(name => name.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static (string Artist, string Album) SessionArtistAlbum(string appId, string artist, string album)
    {
        const string separator = " — ";
        if (album.Length > 0 || !IsAppleMusic(appId)) return (artist, album);
        int dash = artist.IndexOf(separator, StringComparison.Ordinal);
        return dash > 0 ? (artist[..dash], artist[(dash + separator.Length)..]) : (artist, album);
    }
    public static bool IsAppleMusic(string appId) => appId.Contains("applemusic", StringComparison.OrdinalIgnoreCase);

    public static readonly TimeSpan WholeSecondJitter = TimeSpan.FromMilliseconds(150);
    public sealed record WholeSecondStart(MediaTrack Song, DateTimeOffset Earliest, DateTimeOffset Latest);
    public static (MediaTrack Track, WholeSecondStart? Start) FromWholeSeconds(WholeSecondStart? known, MediaTrack read)
    {
        var reported = read.ReportedPosition - read.Start;
        if (read is not { State: MediaState.Playing, HasTimeline: true, Rate: 1 } || reported.Ticks % TimeSpan.TicksPerSecond != 0) return (read, null);
        var latest = read.PositionAt - reported;
        var earliest = latest - TimeSpan.FromSeconds(1);
        if (known is not null && known.Song.Duration == read.Duration && SameSong(known.Song, read))
        {
            if (known.Earliest < latest && earliest < known.Latest)
            {
                if (known.Earliest > earliest) earliest = known.Earliest;
                if (known.Latest < latest) latest = known.Latest;
            }
            else if (latest <= known.Earliest && known.Earliest - latest <= WholeSecondJitter)
            {
                earliest = latest;
                latest = known.Latest - earliest > TimeSpan.FromSeconds(1) ? earliest + TimeSpan.FromSeconds(1) : known.Latest;
            }
            else if (earliest >= known.Latest && earliest - known.Latest <= WholeSecondJitter)
            {
                latest = earliest;
                earliest = latest - known.Earliest > TimeSpan.FromSeconds(1) ? latest - TimeSpan.FromSeconds(1) : known.Earliest;
            }
        }
        var middle = earliest + (latest - earliest) / 2;
        return (read with { ReportedPosition = read.Start + (read.PositionAt - middle) }, new(read, earliest, latest));
    }

    public readonly record struct AudioSessionCandidate(uint ProcessId, string ProcessName, bool Active, float Peak = 0)
    {
        public bool Sounds => Peak > SoundingPeak;
    }
    public const float SoundingPeak = 0.005f;

    public static uint? PickAudioSession(IReadOnlyList<AudioSessionCandidate> sessions, string preferredProcess)
    {
        int Rank(AudioSessionCandidate s) => (s.Sounds ? 4 : 0) + (s.Active ? 2 : 0)
            + (preferredProcess.Length > 0 && string.Equals(s.ProcessName, preferredProcess, StringComparison.OrdinalIgnoreCase) ? 1 : 0);
        uint? best = null; int bestRank = -1;
        foreach (var s in sessions)
            if (Rank(s) is var rank && rank > bestRank) { best = s.ProcessId; bestRank = rank; }
        return best;
    }

    public enum AudioCaptureAction { Keep, Switch, FallbackToPeak }
    public readonly record struct SilentCaptureDecision(AudioCaptureAction Action, uint? ProcessId = null, bool Unreadable = false);

    public static SilentCaptureDecision EvaluateSilentCapture(IReadOnlyList<AudioSessionCandidate> sessions, uint? captured, IReadOnlySet<uint> unreadable,
        string preferredProcess)
    {
        bool capturedSounds = false, sounds = false;
        var others = new List<AudioSessionCandidate>();
        foreach (var s in sessions)
        {
            if (!s.Sounds) continue;
            sounds = true;
            if (s.ProcessId == captured) capturedSounds = true;
            else if (!unreadable.Contains(s.ProcessId)) others.Add(s);
        }
        if (PickAudioSession(others, preferredProcess) is { } next) return new(AudioCaptureAction.Switch, next, capturedSounds);
        if (sounds && captured is not null) return new(AudioCaptureAction.FallbackToPeak, null, capturedSounds);
        return new(AudioCaptureAction.Keep);
    }

    public static readonly TimeSpan SeekSettle = TimeSpan.FromSeconds(1.5);
    public static bool SettlingAfterSeek(MediaTrack known, MediaTrack read, DateTimeOffset? seekAt, DateTimeOffset now) =>
        seekAt is { } at && now - at >= TimeSpan.Zero && now - at < SeekSettle &&
        known.State == MediaState.Playing && read.State == MediaState.Paused && SameSong(known, read);
}
