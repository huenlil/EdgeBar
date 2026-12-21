namespace EdgeBar.Core;

public sealed record MediaStackDecision(string? Current, string? Started, DateTimeOffset? RecheckAt);

public sealed class MediaPlaybackStack
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(3);

    private sealed class Entry
    {
        public string Source = "";
        public long Order;
        public bool Playing;
        public DateTimeOffset? StoppedAt;
    }

    private readonly Dictionary<string, Entry> _entries = new();
    private long _next;

    public static string? FollowPin(string? pinned, string? source, IReadOnlyList<MediaTrack> tracks, IReadOnlyList<MediaTrack> previous)
    {
        if (pinned is null || tracks.Any(t => t.Id == pinned)) return pinned;
        return tracks.FirstOrDefault(t => t.Source == source && previous.All(p => p.Id != t.Id))?.Id;
    }

    public bool BrieflyStopped(string id, DateTimeOffset now) =>
        _entries.TryGetValue(id, out var entry) && !entry.Playing && entry.StoppedAt is { } stopped && now - stopped <= Grace;

    public MediaStackDecision Update(IReadOnlyList<MediaTrack> tracks, DateTimeOffset now, string? systemCurrent = null, string? previous = null)
    {
        var live = tracks.Select(t => t.Id).ToHashSet();
        var vanished = _entries.Where(e => !live.Contains(e.Key)).ToList();
        foreach (var (id, _) in vanished) _entries.Remove(id);
        string? started = null;
        foreach (var track in tracks.OrderBy(t => t.Id == systemCurrent))
        {
            bool playing = track.State == MediaState.Playing;
            if (!_entries.TryGetValue(track.Id, out var entry))
            {
                int inherited = vanished.FindIndex(e => e.Value.Source == track.Source);
                if (inherited >= 0) { entry = vanished[inherited].Value; vanished.RemoveAt(inherited); }
                else entry = new Entry { Source = track.Source };
                _entries[track.Id] = entry;
            }
            if (playing && !entry.Playing)
            {
                bool resumedWithinGrace = entry.StoppedAt is { } stopped && now - stopped <= Grace;
                if (!resumedWithinGrace) { entry.Order = ++_next; started = track.Id; }
                entry.StoppedAt = null;
            }
            else if (!playing && entry.Playing) entry.StoppedAt = now;
            entry.Playing = playing;
        }

        bool Held(Entry e) => e.Playing || e.StoppedAt is { } stopped && now - stopped <= Grace;
        var active = tracks.Where(t => Held(_entries[t.Id])).OrderByDescending(t => _entries[t.Id].Order).FirstOrDefault();
        var current = active?.Id
            ?? tracks.FirstOrDefault(t => t.Id == previous)?.Id
            ?? tracks.OrderByDescending(t => _entries[t.Id].Order).FirstOrDefault()?.Id;
        var recheck = _entries.Values.Where(e => !e.Playing && e.StoppedAt is { } stopped && now - stopped <= Grace)
            .Select(e => (DateTimeOffset?)(e.StoppedAt!.Value + Grace)).Min();
        return new(current, started, recheck);
    }
}
