namespace EdgeBar.Core.Notices;

public enum AttentionKind { Notice, Summary, Track }

public sealed class AttentionItem
{
    public required string Lane { get; init; }
    public required AttentionKind Kind { get; init; }
    public required string Key { get; set; }
    public string Group { get; init; } = "";
    public NoticePriority Priority { get; init; } = NoticePriority.Normal;
    public TimeSpan Duration { get; init; }
    public object? Payload { get; set; }
    public int Count { get; set; } = 1;
    public bool Refresh { get; init; }
    public bool Restart { get; init; }
    // back only by UrgentLimit.
    public bool Urgent { get; init; }
    public NoticeLevel Level { get; set; } = NoticeLevel.Lively;
    public NoticeStyle? Style { get; set; }
    // source no longer has it), or after PersistentLimit.
    public bool Persistent => Level == NoticeLevel.Persistent;
    // How long it may stay until handled: the settings' time, or its sender's when shorter (NoticeCenter.StayLimit); null takes
    // PersistentLimit.
    public TimeSpan? Limit { get; set; }
    internal TimeSpan StaysFor => Limit ?? AttentionCoordinator.PersistentLimit;
    // Started beyond the rate limit: it shows at once all the same, but as a plain notice (no backlight, no ripples).
    public bool Subdued { get; internal set; }
    internal DateTimeOffset SubmittedAt { get; set; }
    internal DateTimeOffset StartedAt { get; set; }
    internal TimeSpan Remaining { get; set; }
    public int Rank => Kind switch
    {
        AttentionKind.Notice or AttentionKind.Summary when Priority == NoticePriority.High => 2,
        AttentionKind.Notice or AttentionKind.Summary => Level == NoticeLevel.Plain ? 4 : 3,
        _ => 5
    };
    public bool Queueable => Kind != AttentionKind.Track;
    public bool IsNotice => Kind is AttentionKind.Notice or AttentionKind.Summary;
}

public readonly record struct AttentionChange(string Lane, AttentionItem? Ended, AttentionItem? Started, AttentionItem? Updated);

// More than RateLimit flashes per RateWindow still show at once, but subdued: as plain notices, so the island does not
// keep flashing. Urgent ones (an alarm) are never subdued and are held back beyond UrgentLimit per UrgentWindow. A notice
public sealed class AttentionCoordinator
{
    public static readonly TimeSpan RateWindow = TimeSpan.FromSeconds(10);
    public const int RateLimit = 3;
    // Urgent notices are not subdued by RateLimit, so that an alarm rings when it is due; a sender that sets off many at once
    // still cannot keep the island ringing (sec-L5). The limit is per source (UrgentBucket): a flood of timers from one script
    public static readonly TimeSpan UrgentWindow = TimeSpan.FromMinutes(1);
    public const int UrgentLimit = 3;
    public static readonly TimeSpan Staleness = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan HighStaleness = TimeSpan.FromMinutes(5);
    public const int QueueLimit = 32;
    public static readonly TimeSpan MinimumRemaining = TimeSpan.FromMilliseconds(1500);
    public static readonly TimeSpan MinimumShown = TimeSpan.FromMilliseconds(1500);
    // A persistent item without a Limit of its own ends after this, so that it does not hold the island for ever; a sender that
    public static readonly TimeSpan PersistentLimit = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan PersistentReplay = TimeSpan.FromSeconds(3);

    private sealed class Lane
    {
        public AttentionItem? Current;
        public DateTimeOffset Ends;
        public DateTimeOffset Yields;
        public bool Held, Busy, Leaving;
        public readonly List<AttentionItem> Queue = [];
    }

    private readonly Dictionary<string, Lane> _lanes = new(StringComparer.Ordinal);
    private readonly List<(DateTimeOffset At, string Key)> _noticeShows = [];
    private readonly List<(DateTimeOffset At, string Group, string Key)> _urgentShows = [];
    private readonly HashSet<string> _suppressedKeys = new(StringComparer.Ordinal);

    public bool Suppressed { get; private set; }
    public Func<AttentionItem, bool>? CanShow { get; set; }
    public int SuppressedCount { get; private set; }

    public AttentionItem? Current(string lane) => _lanes.TryGetValue(lane, out var state) ? state.Current : null;
    public IReadOnlyList<AttentionItem> Queued(string lane) => _lanes.TryGetValue(lane, out var state) ? state.Queue : [];
    public bool Open(string lane) => _lanes.TryGetValue(lane, out var state) && state.Busy && !state.Leaving;
    public bool AnyOpen => _lanes.Values.Any(state => state.Busy && !state.Leaving);

    public static string GroupOf(string appKey, string title) => title.Length > 0 ? appKey + GroupSeparator + title : appKey;
    private const char GroupSeparator = '\n';

    private Lane Get(string lane) { if (!_lanes.TryGetValue(lane, out var state)) _lanes[lane] = state = new Lane(); return state; }

    public IReadOnlyList<AttentionChange> Submit(AttentionItem item, DateTimeOffset now)
    {
        var changes = new List<AttentionChange>();
        if (Suppressed) { if (item.Kind == AttentionKind.Notice && _suppressedKeys.Add(item.Key)) SuppressedCount++; return changes; }
        var lane = Get(item.Lane);
        if (item.Urgent)
        {
            if (lane.Current is { Urgent: false } quiet && quiet.Key == item.Key && !lane.Held && CanStart(item, now)) End(lane, now, changes);
            lane.Queue.RemoveAll(q => q.Key == item.Key && !q.Urgent);
        }
        if (lane.Current is { } previous && previous.Key == item.Key && !lane.Held && Promotes(item, previous) && CanStart(item, now))
            End(lane, now, changes);
        if (lane.Current is { } current && current.Key == item.Key)
        {
            bool persisted = current.Persistent;
            current.Payload = item.Payload;
            if (item.IsNotice) { current.Level = item.Level; current.Style = item.Style; current.Limit = item.Limit; }
            if (item.Kind == AttentionKind.Track || item.Restart && !current.Persistent)
            {
                if (lane.Held) current.Remaining = item.Duration; else lane.Ends = now + item.Duration;
            }
            if (current.Persistent != persisted)
            {
                var span = current.Persistent ? current.StaysFor : Positive(current.Duration);
                if (lane.Held) current.Remaining = span; else lane.Ends = now + span;
            }
            else if (item.Refresh && !current.Persistent) Extend(lane, current, now);
            changes.Add(new(item.Lane, null, null, current));
            return changes;
        }
        if (lane.Queue.FirstOrDefault(q => q.Key == item.Key) is { } waiting)
        {
            if (waiting.Rank == item.Rank)
            {
                waiting.Payload = item.Payload;
                if (item.IsNotice) { waiting.Level = item.Level; waiting.Style = item.Style; waiting.Limit = item.Limit; }
                return changes;
            }
            // Submit at its new rank, including a possible immediate takeover.
            lane.Queue.Remove(waiting);
        }
        if (Merges(item))
        {
            if (lane.Current is { } shown && Merges(shown) && shown.Group == item.Group && shown.Rank == item.Rank)
            {
                Merge(shown, item);
                Extend(lane, shown, now);
                changes.Add(new(item.Lane, null, null, shown));
                return changes;
            }
            if (lane.Queue.FirstOrDefault(q => Merges(q) && q.Group == item.Group && q.Rank == item.Rank) is { } queued) { Merge(queued, item); return changes; }
        }
        item.SubmittedAt = now; item.Remaining = item.Duration;
        if (lane.Busy)
        {
            if (lane.Leaving && item.IsNotice) Enqueue(lane, item);
            return changes;
        }
        if (item.IsNotice && AnyOpen) return changes;
        if (lane.Current is null)
        {
            if (CanStart(item, now)) Start(lane, item, now, changes);
            else if (item.Queueable) Enqueue(lane, item);
            return changes;
        }
        if (!lane.Current.IsNotice)
        {
            if (!lane.Held && item.Rank < lane.Current.Rank && CanStart(item, now))
            {
                End(lane, now, changes);
                Start(lane, item, now, changes);
            }
            else if (item.Queueable) Enqueue(lane, item);
            return changes;
        }
        if (!item.Queueable) return changes;
        Enqueue(lane, item);
        TakeOver(lane, now, changes);
        return changes;
    }

    public IReadOnlyList<AttentionChange> Tick(DateTimeOffset now)
    {
        var changes = new List<AttentionChange>();
        Forget(now);
        foreach (var lane in _lanes.Values)
        {
            if (lane.Current is not null && !lane.Held && now >= lane.Ends) End(lane, now, changes);
            lane.Queue.RemoveAll(item => Stale(item, now));
            if (lane.Current is not null) TakeOver(lane, now, changes);
            else if (!lane.Busy) StartNext(lane, now, changes);
        }
        return changes;
    }

    public DateTimeOffset? NextDeadline(DateTimeOffset now)
    {
        DateTimeOffset? next = null;
        void Consider(DateTimeOffset time) { if (next is null || time < next) next = time; }
        foreach (var lane in _lanes.Values)
        {
            if (lane.Current is not null && !lane.Held) Consider(lane.Ends);
            // Waiting only for the urgent limit: wake when the oldest show leaves its window.
            if (lane.Current is null && !lane.Busy)
                foreach (var item in lane.Queue) Consider(StartsFrom(item, now));
            if (lane.Current is { } shown && Yielding(lane))
                foreach (var item in lane.Queue)
                    if (Takes(item, shown)) { var from = StartsFrom(item, now); Consider(Immediate(item, shown) || from > lane.Yields ? from : lane.Yields); }
            foreach (var item in lane.Queue) if (StaleAfter(item) is { } limit) Consider(item.SubmittedAt + limit);
        }
        return next;
    }

    // longer than MotionLimit, whatever the presenter asks.
    public void Playing(string laneName, DateTimeOffset until, DateTimeOffset now)
    {
        if (!_lanes.TryGetValue(laneName, out var lane) || lane.Current is not { IsNotice: true }) return;
        if (until > now + MotionLimit) until = now + MotionLimit;
        if (until > lane.Yields) lane.Yields = until;
    }
    public static readonly TimeSpan MotionLimit = TimeSpan.FromSeconds(5);

    public IReadOnlyList<AttentionChange> Hold(string laneName, bool held, DateTimeOffset now)
    {
        var changes = new List<AttentionChange>();
        var lane = Get(laneName);
        if (lane.Held == held) return changes;
        lane.Held = held;
        if (lane.Current is { } current)
        {
            if (held) current.Remaining = Positive(lane.Ends - now);
            else
            {
                lane.Ends = now + (current.Remaining > MinimumRemaining ? current.Remaining : MinimumRemaining);
                if (lane.Yields < now + MinimumRemaining) lane.Yields = now + MinimumRemaining;
            }
        }
        if (!held && lane.Current is null && !lane.Busy) StartNext(lane, now, changes);
        return changes;
    }

    public IReadOnlyList<AttentionChange> SetBusy(string laneName, bool busy, DateTimeOffset now)
    {
        var changes = new List<AttentionChange>();
        var lane = Get(laneName);
        if (lane.Busy == busy) return changes;
        lane.Busy = busy; lane.Leaving = false;
        if (busy)
        {
            lane.Held = false;
            if (lane.Current is not null) End(lane, now, changes);
            lane.Queue.Clear();
            foreach (var other in _lanes.Values)
            {
                if (other == lane) continue;
                other.Queue.RemoveAll(item => item.IsNotice);
                if (other.Current is { IsNotice: true })
                {
                    End(other, now, changes);
                    if (!other.Busy) StartNext(other, now, changes);
                }
            }
        }
        else StartNext(lane, now, changes);
        return changes;
    }

    // meanwhile wait for the panel to close (Submit); coming back, the user sees them on the page, so they wait no longer.
    public void SetLeaving(string laneName, bool leaving)
    {
        var lane = Get(laneName);
        if (!lane.Busy || lane.Leaving == leaving) return;
        lane.Leaving = leaving;
        if (!leaving) lane.Queue.RemoveAll(item => item.IsNotice);
    }

    public IReadOnlyList<AttentionChange> Dismiss(string laneName, DateTimeOffset now)
    {
        var changes = new List<AttentionChange>();
        if (!_lanes.TryGetValue(laneName, out var lane) || lane.Current is null) return changes;
        lane.Held = false;
        End(lane, now, changes);
        if (!lane.Busy) StartNext(lane, now, changes);
        return changes;
    }

    public IReadOnlyList<AttentionChange> Withdraw(string key, DateTimeOffset now) => Remove(item => item.Key == key, now);

    public IReadOnlyList<AttentionChange> Remove(Func<AttentionItem, bool> match, DateTimeOffset now)
    {
        var changes = new List<AttentionChange>();
        foreach (var lane in _lanes.Values)
        {
            lane.Queue.RemoveAll(item => match(item));
            if (lane.Current is { } current && match(current)) { lane.Held = false; End(lane, now, changes); if (!lane.Busy) StartNext(lane, now, changes); }
        }
        return changes;
    }

    public IReadOnlyList<AttentionChange> SetSuppressed(bool suppressed, DateTimeOffset now, out int arrived)
    {
        arrived = 0;
        var changes = new List<AttentionChange>();
        if (Suppressed == suppressed) return changes;
        Suppressed = suppressed;
        if (suppressed)
        {
            SuppressedCount = 0; _suppressedKeys.Clear();
            foreach (var lane in _lanes.Values)
            {
                lane.Held = false;
                if (lane.Current is not null) End(lane, now, changes);
                foreach (var item in lane.Queue.Where(item => item.Kind == AttentionKind.Notice && _suppressedKeys.Add(item.Key))) SuppressedCount += item.Count;
                lane.Queue.Clear();
            }
        }
        else { arrived = SuppressedCount; SuppressedCount = 0; _suppressedKeys.Clear(); }
        return changes;
    }

    public void RemoveLane(string laneName) => _lanes.Remove(laneName);

    private static bool Merges(AttentionItem item) => item.Kind == AttentionKind.Notice && item.Group.Length > 0 && !item.Urgent && !item.Persistent;

    private static void Merge(AttentionItem target, AttentionItem item)
    {
        target.Key = item.Key; target.Payload = item.Payload; target.Level = item.Level; target.Style = item.Style; target.Count += item.Count;
    }

    private static void Extend(Lane lane, AttentionItem item, DateTimeOffset now)
    {
        if (!lane.Held && lane.Ends - now < MinimumRemaining && now - item.StartedAt < item.Duration * 2) lane.Ends = now + MinimumRemaining;
    }

    private static void Enqueue(Lane lane, AttentionItem item)
    {
        int index = lane.Queue.FindIndex(queued => queued.Rank > item.Rank);
        if (index < 0) lane.Queue.Add(item); else lane.Queue.Insert(index, item);
        while (lane.Queue.Count > QueueLimit)
        {
            int worst = lane.Queue.Max(queued => queued.Rank);
            var oldest = lane.Queue.Where(queued => queued.Rank == worst).MinBy(queued => queued.SubmittedAt)!;
            lane.Queue.Remove(oldest);
        }
    }

    private static bool Yielding(Lane lane) => lane.Current is { IsNotice: true, Persistent: false } && !lane.Held && !lane.Busy;

    private static bool Takes(AttentionItem item, AttentionItem shown) => item.IsNotice && item.Rank <= shown.Rank;

    private static bool Promotes(AttentionItem item, AttentionItem shown)
        => shown is { IsNotice: true, Level: NoticeLevel.Plain } && item.IsNotice && item.Level > NoticeLevel.Plain;
    private static bool Immediate(AttentionItem item, AttentionItem shown) => item.Urgent || Promotes(item, shown);

    private void TakeOver(Lane lane, DateTimeOffset now, List<AttentionChange> changes)
    {
        if (!Yielding(lane)) return;
        var shown = lane.Current!;
        bool Ready(AttentionItem item) => Takes(item, shown) && (Immediate(item, shown) || now >= lane.Yields) && CanStart(item, now);
        lane.Queue.RemoveAll(item => Stale(item, now) || Ready(item) && CanShow?.Invoke(item) == false);
        if (lane.Queue.FirstOrDefault(Ready) is not { } next) return;
        lane.Queue.Remove(next);
        End(lane, now, changes);
        Start(lane, next, now, changes);
    }

    private bool CanStart(AttentionItem item, DateTimeOffset now) => StartsFrom(item, now) <= now;

    // The earliest moment the item may start: now, or for an urgent notice once its source's limit allows.
    private DateTimeOffset StartsFrom(AttentionItem item, DateTimeOffset now)
    {
        if (!item.IsNotice || !item.Urgent) return now;
        Forget(now);
        if (_urgentShows.Any(show => show.Key == item.Key)) return now;
        string bucket = UrgentBucket(item.Group);
        var own = _urgentShows.Where(show => show.Group == bucket).Select(show => show.At).ToList();
        return own.Count < UrgentLimit ? now : own.Min() + UrgentWindow;
    }

    // Each Windows application has its own urgent limit; senders that name themselves freely (edgebar-notify, WSL applications)
    // share one per kind, so a script cannot get round the limit by changing its name (S4). The title in a group
    private static string UrgentBucket(string group)
    {
        int title = group.IndexOf(GroupSeparator);
        if (title >= 0) group = group[..title];
        if (group.StartsWith("windows:", StringComparison.Ordinal)) return group;
        int colon = group.IndexOf(':');
        return colon < 0 ? group : group[..colon];
    }

    private void Forget(DateTimeOffset now)
    {
        _noticeShows.RemoveAll(show => now - show.At >= RateWindow);
        _urgentShows.RemoveAll(show => now - show.At >= UrgentWindow);
    }

    // beyond RateLimit in RateWindow it does, unless it is urgent or stays until handled. Only notices that show with their
    // full effect count, so the island flashes at most RateLimit times per window.
    private void Count(AttentionItem item, DateTimeOffset now)
    {
        Forget(now);
        if (_noticeShows.Any(show => show.Key == item.Key)) item.Subdued = false;
        else
        {
            item.Subdued = !item.Urgent && !item.Persistent && _noticeShows.Count >= RateLimit;
            if (!item.Subdued) _noticeShows.Add((now, item.Key));
        }
        if (item.Urgent && !_urgentShows.Any(show => show.Key == item.Key)) _urgentShows.Add((now, UrgentBucket(item.Group), item.Key));
    }

    private void Start(Lane lane, AttentionItem item, DateTimeOffset now, List<AttentionChange> changes)
    {
        if (CanShow?.Invoke(item) == false) { StartNext(lane, now, changes); return; }
        lane.Current = item;
        item.StartedAt = now;
        lane.Yields = now + MinimumShown;
        lane.Ends = now + (item.Persistent ? item.StaysFor : Positive(item.Remaining > TimeSpan.Zero ? item.Remaining : item.Duration));
        if (item.IsNotice && (item.Level != NoticeLevel.Plain || item.Urgent)) Count(item, now);
        changes.Add(new(item.Lane, null, item, null));
    }

    private static void End(Lane lane, DateTimeOffset now, List<AttentionChange> changes)
    {
        var item = lane.Current!;
        lane.Current = null; lane.Held = false;
        changes.Add(new(item.Lane, item, null, null));
    }

    private void StartNext(Lane lane, DateTimeOffset now, List<AttentionChange> changes)
    {
        lane.Queue.RemoveAll(item => Stale(item, now) || CanShow?.Invoke(item) == false);
        foreach (var item in lane.Queue)
        {
            if (!CanStart(item, now)) continue;
            lane.Queue.Remove(item);
            Start(lane, item, now, changes);
            return;
        }
    }

    private static TimeSpan? StaleAfter(AttentionItem item) => item.Kind switch
    {
        AttentionKind.Notice when item.Persistent => null,
        AttentionKind.Notice => item.Priority == NoticePriority.High ? HighStaleness : Staleness,
        _ => null
    };
    private static bool Stale(AttentionItem item, DateTimeOffset now) => StaleAfter(item) is { } limit && now - item.SubmittedAt > limit;
    private static TimeSpan Positive(TimeSpan span) => span > TimeSpan.Zero ? span : TimeSpan.Zero;
}
