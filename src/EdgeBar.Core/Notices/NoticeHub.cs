namespace EdgeBar.Core.Notices;

public enum NoticeReceipt { Accepted, Updated, Duplicate, Filtered }

public sealed record NoticeOutcome(NoticeReceipt Receipt, Notice? Notice, bool Present, string? Reason = null);

public sealed class NoticeHub
{
    public const int DefaultMaxCount = 500;
    public const int MaxPending = 200;
    private static readonly TimeSpan EventMemory = TimeSpan.FromMinutes(10);
    public const int MaxKnownApps = 200;
    private const int EventMemoryCount = 512;
    private readonly List<Notice> _notices = [];
    private readonly Dictionary<string, Notice> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NoticeKnownApp> _apps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _events = new(StringComparer.Ordinal);
    private readonly Func<string, NoticeAppRule?> _rule;
    private readonly Func<string, bool> _receives;
    private readonly HashSet<string> _deleted = new(StringComparer.Ordinal);
    private DateTimeOffset? _clearedAt, _doneClearedAt;
    private bool _trackRemovals;

    public NoticeHub(Func<string, NoticeAppRule?>? rule = null, Func<string, bool>? receives = null)
    {
        _rule = rule ?? (_ => null);
        _receives = receives ?? (key => _rule(key) is not { Enabled: false });
    }

    public TimeSpan Retention { get; set; } = TimeSpan.FromHours(24);
    public int MaxCount { get; set; } = DefaultMaxCount;
    public IReadOnlyList<Notice> Notices => _notices;
    public IEnumerable<NoticeKnownApp> KnownApps => _apps.Values.OrderByDescending(app => app.LastSeen);
    public int UnviewedCount { get; private set; }
    public event Action? Changed;
    public event Action<bool>? Persist;
    public event Action<int>? PendingDropped;

    public bool TrackRemovals
    {
        get => _trackRemovals;
        set
        {
            _trackRemovals = value;
            if (!value) { _deleted.Clear(); _clearedAt = _doneClearedAt = null; }
        }
    }

    private readonly List<Notice> _unlisted = [];
    public const int MaxUnlisted = 32;

    public Notice? Find(string id) => _byId.GetValueOrDefault(id);
    public Notice? FindInstance(string instanceKey) => _notices.FirstOrDefault(n => n.InstanceKey == instanceKey);

    private Notice? SameInstance(string instanceKey, NoticeInput input)
        => _notices.FirstOrDefault(n => n.InstanceKey == instanceKey && n.AppKey == input.AppKey && (n.Origin != NoticeOrigin.Wsl || n.SourcePresent));

    private static bool SameLink(Notice notice, NoticeInput input) => NoticeIntake.ViaPipe(notice.InstanceKey) == NoticeIntake.ViaPipe(input.InstanceKey);

    private Notice? Replacing(NoticeInput input, string key)
        => _notices.FirstOrDefault(n => n.AppKey == input.AppKey && n.ReplaceKey == key && SameLink(n, input))
            ?? (input.Distro is null || NoticeIntake.ViaPipe(input.InstanceKey) ? null
                : _notices.FirstOrDefault(n => n.AppKey == input.AppKey && n.ReplaceKey == key && NoticeIntake.ViaPipe(n.InstanceKey)));

    public Notice? Target(NoticeInput input)
        => input.TargetId is { Length: > 0 } id ? _notices.FirstOrDefault(n => n.Id == id)
            : input.ReplaceKey is { Length: > 0 } key ? Replacing(input, key) : null;

    private Notice? Progressing(NoticeInput input, string title, string body, DateTimeOffset now)
        => input.Origin != NoticeOrigin.Windows || input.Redelivery ? null
            : _notices.FirstOrDefault(n => n.Origin == NoticeOrigin.Windows && n.AppKey == input.AppKey && n.Title == title
                && now - n.UpdatedAt <= NoticeReplacements.ProgressWindow && NoticeReplacements.OnlyNumbersDiffer(title, n.Body, body));

    public static NoticePriority EffectivePriority(NoticePriority hint) => hint == NoticePriority.Low ? NoticePriority.Low : NoticePriority.Normal;

    public static NoticePriority AlertPriority(NoticePriority hint) => hint == NoticePriority.Low ? NoticePriority.Low : NoticePriority.High;

    public NoticeOutcome Receive(NoticeInput input, DateTimeOffset now)
    {
        var rule = _rule(input.AppKey);
        if (!_receives(input.AppKey))
        {
            if (!input.StopTiming && !input.Redelivery) RememberApp(input, now);
            return new(NoticeReceipt.Filtered, null, false, "disabled");
        }
        if (input.EventId is { Length: > 0 } eventId)
        {
            ForgetEvents(now);
            var key = (NoticeIntake.ViaPipe(input.InstanceKey) ? "pipe\n" : "") + input.AppKey + "\n" + eventId;
            if (_events.ContainsKey(key) || _notices.Any(n => n.EventId == eventId && n.AppKey == input.AppKey && SameLink(n, input))) return new(NoticeReceipt.Duplicate, null, false);
            _events[key] = now;
        }
        if (input.StopTiming) return StopByKey(input, now);
        RememberApp(input, now);
        var (title, body) = Words(input);
        var priority = NoticeClock.Alerting(input.Timing, now) || input.Call ? AlertPriority(input.PriorityHint) : EffectivePriority(input.PriorityHint);
        bool Quiet(Notice kept) => kept.Priority == NoticePriority.Low || NoticeLevels.Resolve(kept, rule, now) == NoticeLevel.Silent;
        bool late = Late(input, priority, now);
        if (input.Unlisted)
        {
            var shown = input.ReplaceKey is { Length: > 0 } unlistedKey ? _unlisted.FirstOrDefault(n => n.AppKey == input.AppKey && n.ReplaceKey == unlistedKey) : null;
            bool fresh = shown is null;
            shown ??= new Notice { Unlisted = true, Viewed = true, AppKey = input.AppKey, Origin = input.Origin, Distro = input.Distro, ReplaceKey = input.ReplaceKey, CreatedAt = input.CreatedAt ?? now, ReceivedAt = now };
            bool differs = fresh || shown.Title != title || shown.Body != body || shown.Category != input.Category || !shown.SourcePresent;
            shown.InstanceKey = input.InstanceKey; shown.AppName = input.AppName; shown.AppId = input.AppId; shown.EventId = input.EventId ?? shown.EventId;
            shown.Title = title; shown.Body = body; shown.IconRef = input.IconRef ?? shown.IconRef; shown.Picture = input.Picture ?? shown.Picture;
            shown.Category = input.Category; shown.Priority = priority; shown.Progress = input.Progress; shown.Actions = [.. input.Actions]; shown.Capabilities = input.Capabilities;
            shown.Level = input.Level; shown.Align = input.Align; shown.UpdatedAt = now; shown.SourcePresent = true; shown.Revision++;
            Extras(shown, input);
            if (fresh)
            {
                _unlisted.Add(shown); _byId[shown.Id] = shown;
                while (_unlisted.Count > MaxUnlisted) { _byId.Remove(_unlisted[0].Id); _unlisted.RemoveAt(0); }
            }
            return new(fresh ? NoticeReceipt.Accepted : NoticeReceipt.Updated, shown, differs && !Quiet(shown) && !late, late ? "late" : null);
        }
        var sameInstance = SameInstance(input.InstanceKey, input);
        var replaced = input.Replaces is { Length: > 0 } replacedKey ? SameInstance(replacedKey, input) : null;
        if (input.Redelivery && sameInstance is null)
        {
            if (replaced is not null) SourceRemoved(replaced.InstanceKey);
            return new(NoticeReceipt.Duplicate, null, false, "removed");
        }
        Notice? existing;
        if (input.Origin == NoticeOrigin.Windows && sameInstance is { Origin: NoticeOrigin.Windows } && replaced is { Origin: NoticeOrigin.Windows } && sameInstance.AppKey == input.AppKey && replaced.AppKey == input.AppKey && !ReferenceEquals(sameInstance, replaced))
        {
            _notices.Remove(replaced); _byId.Remove(replaced.Id);
            if (_trackRemovals) _deleted.Add(replaced.Id);
            existing = sameInstance;
        }
        else existing = sameInstance ?? replaced
            ?? (input.ReplaceKey is { Length: > 0 } replace ? Replacing(input, replace) : null)
            ?? Progressing(input, title, body, now);
        if (existing is not null)
        {
            bool counting = input.Origin == NoticeOrigin.Windows && existing.Origin == NoticeOrigin.Windows && now - existing.UpdatedAt <= NoticeReplacements.ProgressWindow
                && NoticeReplacements.OnlyNumbersDiffer(title, existing.Body, body);
            bool significant = existing.Title != title || existing.Category != input.Category || existing.Call != input.Call || existing.TimeKind != (input.Timing?.Kind ?? NoticeTimeKind.None)
                || existing.Progress is < 1 && (input.Progress is null || input.Progress >= 1) || existing.Body != body && input.Progress is null && !counting
                || input.Level == NoticeLevel.Persistent && (existing.Level != NoticeLevel.Persistent || !existing.SourcePresent)
                || input.Progress is null && (existing.Glow != input.Glow || existing.Ink != input.Ink)
                || input.Awaited;
            existing.InstanceKey = input.InstanceKey;
            if (input.Origin == NoticeOrigin.Windows && existing.Origin == NoticeOrigin.Windows) existing.ReplaceKey = input.ReplaceKey;
            existing.AppName = input.AppName; existing.Title = title; existing.Body = body;
            existing.IconRef = input.IconRef ?? existing.IconRef; existing.Picture = input.Picture ?? existing.Picture; existing.Category = input.Category; existing.Priority = priority;
            existing.Progress = input.Progress; existing.Actions = [.. input.Actions]; existing.Capabilities = input.Capabilities;
            existing.Timing = input.Timing?.Copy(); existing.Call = input.Call; existing.Transient = input.Transient;
            existing.Level = input.Level; existing.Align = input.Align;
            Extras(existing, input);
            existing.EventId = input.EventId ?? existing.EventId;
            if (significant) { existing.CreatedAt = input.CreatedAt ?? now; existing.ReceivedAt = now; }
            existing.UpdatedAt = now; existing.SourcePresent = true; existing.Revision++;
            if (significant)
            {
                existing.Viewed = false;
                _notices.Remove(existing); _notices.Insert(0, existing);
            }
            Recount(); Changed?.Invoke(); Persist?.Invoke(!significant);
            return new(NoticeReceipt.Updated, existing, significant && !Quiet(existing) && !late, late ? "late" : null);
        }
        var notice = new Notice
        {
            InstanceKey = input.InstanceKey, AppKey = input.AppKey, AppName = input.AppName, AppId = input.AppId, Origin = input.Origin,
            Distro = input.Distro, ReplaceKey = input.ReplaceKey, EventId = input.EventId, Title = title, Body = body, IconRef = input.IconRef, Picture = input.Picture,
            CreatedAt = input.CreatedAt ?? now, ReceivedAt = now, UpdatedAt = now, Category = input.Category, Priority = priority,
            Progress = input.Progress, Actions = [.. input.Actions], Capabilities = input.Capabilities, Timing = input.Timing?.Copy(), Call = input.Call,
            Transient = input.Transient, Level = input.Level, Align = input.Align
        };
        Extras(notice, input);
        _notices.Insert(0, notice); _byId[notice.Id] = notice;
        Prune(now, notify: false, keep: notice);
        Recount(); Changed?.Invoke(); Persist?.Invoke(false);
        return new(NoticeReceipt.Accepted, notice, !Quiet(notice) && !late, late ? "late" : null);
    }

    public static bool Late(NoticeInput input, NoticePriority priority, DateTimeOffset now)
    {
        if (input.Missed) return !DueNow(input, now);
        if (input.Origin is not (NoticeOrigin.Cli or NoticeOrigin.Wsl) || input.Timing is { Kind: not NoticeTimeKind.Mail }) return false;
        var age = input.Age ?? (input.Distro is null && input.CreatedAt is { } created ? now - created : null);
        return age > (priority == NoticePriority.High ? AttentionCoordinator.HighStaleness : AttentionCoordinator.Staleness);
    }

    // its event starts, within NoticeClock.MissedLimit. Older ones, and every other kind, are only recorded.
    private static bool DueNow(NoticeInput input, DateTimeOffset now)
    {
        if (!NoticeClock.Alerting(input.Timing, now)) return false;
        bool Near(DateTimeOffset? time) => time is { } at && (now - at).Duration() <= NoticeClock.MissedLimit;
        return Near(input.CreatedAt) || Near(input.Timing!.StartsAt);
    }

    private NoticeOutcome StopByKey(NoticeInput input, DateTimeOffset now)
    {
        if (input.ReplaceKey is { Length: > 0 } unlistedKey && _unlisted.FirstOrDefault(n => n.AppKey == input.AppKey && n.ReplaceKey == unlistedKey) is { } shown)
        {
            _unlisted.Remove(shown); _byId.Remove(shown.Id);
            shown.SourcePresent = false; shown.Awaited = false;
            return new(NoticeReceipt.Updated, shown, false);
        }
        var target = input.TargetId is { Length: > 0 } id ? (_notices.FirstOrDefault(n => n.Id == id) is { Origin: NoticeOrigin.Cli } byId ? byId : null)
            : input.ReplaceKey is { Length: > 0 } key ? Replacing(input, key) : null;
        if (target is null) return new(NoticeReceipt.Filtered, null, false, "no-timer");
        if (target.Timing is null && target.SourcePresent) Gone(target);
        else if (!StopTimer(target.Id, now)) return new(NoticeReceipt.Filtered, null, false, "no-timer");
        return new(NoticeReceipt.Updated, target, false);
    }

    public DateTimeOffset? NextDue()
    {
        DateTimeOffset? next = null;
        foreach (var notice in _notices)
            if (NoticeClock.NextDue(notice.Timing) is { } due && (next is null || due < next)) next = due;
        return next;
    }

    // Reminders missed past NoticeClock.MissedLimit are recorded silently.
    public IReadOnlyList<Notice> FireDue(DateTimeOffset now)
    {
        var shown = new List<Notice>();
        bool changed = false;
        foreach (var notice in _notices.ToList())
        {
            if (notice.Timing is not { } timing || NoticeClock.Advance(timing, now) is not { } due) continue;
            changed = true;
            var rule = _rule(notice.AppKey);
            if (notice.Priority != NoticePriority.Low) notice.Priority = AlertPriority(NoticePriority.Normal);
            notice.UpdatedAt = now; notice.Revision++;
            if (now - due > NoticeClock.MissedLimit) continue;
            notice.Viewed = false;
            notice.ReceivedAt = now;
            _notices.Remove(notice); _notices.Insert(0, notice);
            if (_receives(notice.AppKey) && notice.Priority != NoticePriority.Low
                && NoticeLevels.Resolve(notice, rule, now) != NoticeLevel.Silent) shown.Add(notice);
        }
        if (changed) { Recount(); Changed?.Invoke(); Persist?.Invoke(false); }
        return shown;
    }

    public bool StopTimer(string id, DateTimeOffset now)
    {
        if (Find(id) is not { Timing: { Stopped: false } timing } notice) return false;
        if (timing.Kind == NoticeTimeKind.Stopwatch && timing.EndsAt is null) timing.EndsAt = now;
        timing.Stopped = true;
        notice.UpdatedAt = now; notice.Revision++;
        Changed?.Invoke(); Persist?.Invoke(false);
        return true;
    }

    public bool Snooze(string id, TimeSpan span, DateTimeOffset now)
    {
        if (Find(id) is not { Timing: { Kind: NoticeTimeKind.Countdown, Native: true, Stopped: false, Stage: >= 1 } timing } notice) return false;
        timing.StartsAt = now; timing.EndsAt = now + span; timing.Stage = 0;
        notice.UpdatedAt = now; notice.Revision++;
        Changed?.Invoke(); Persist?.Invoke(false);
        return true;
    }

    public void SourceRemoved(string instanceKey)
    {
        if (_notices.FirstOrDefault(n => n.InstanceKey == instanceKey && n.SourcePresent) is { } notice) Gone(notice);
    }

    private static void Extras(Notice notice, NoticeInput input)
    {
        notice.Slot = input.Slot; notice.Glow = input.Glow; notice.Ink = input.Ink; notice.Context = input.Context; notice.HideIcon = input.HideIcon;
        notice.Awaited = input.Awaited; notice.Timeout = input.Timeout;
        notice.Questions = input.Questions; notice.Code = input.Code;
        notice.Launch = input.Launch ?? notice.Launch;
    }

    public void Answered(string id)
    {
        if (Find(id) is not { Awaited: true } notice) return;
        notice.Awaited = false;
        if (notice.Unlisted) { _unlisted.Remove(notice); _byId.Remove(notice.Id); notice.SourcePresent = false; return; }
        if (notice.SourcePresent) Gone(notice);
    }

    private void Gone(Notice notice)
    {
        notice.Awaited = false;
        notice.SourcePresent = false; notice.Capabilities &= ~(NoticeCapabilities.Actions | NoticeCapabilities.ReportDismissal); notice.Revision++;
        Changed?.Invoke(); Persist?.Invoke(true);
    }

    public void MarkViewed(string id)
    {
        if (Find(id) is not { Viewed: false } notice) return;
        notice.Viewed = true; Recount(); Changed?.Invoke(); Persist?.Invoke(true);
    }
    public void MarkViewed(IEnumerable<string> ids)
    {
        bool changed = false;
        foreach (string id in ids)
            if (Find(id) is { Viewed: false } notice) { notice.Viewed = true; changed = true; }
        if (!changed) return;
        Recount(); Changed?.Invoke(); Persist?.Invoke(true);
    }
    public void MarkUnviewed(string id)
    {
        if (Find(id) is not { Viewed: true } notice) return;
        notice.Viewed = false; Recount(); Changed?.Invoke(); Persist?.Invoke(true);
    }
    public void DismissAgenda(string id)
    {
        if (Find(id) is not { AgendaDismissed: false } notice) return;
        notice.AgendaDismissed = true; Changed?.Invoke(); Persist?.Invoke(true);
    }
    public void MarkAllViewed()
    {
        if (UnviewedCount == 0) return;
        foreach (var notice in _notices) notice.Viewed = true;
        Recount(); Changed?.Invoke(); Persist?.Invoke(true);
    }
    public bool Delete(string id)
    {
        int index = _notices.FindIndex(n => n.Id == id);
        if (index < 0)
        {
            if (_unlisted.FirstOrDefault(n => n.Id == id) is not { } shown) return false;
            _unlisted.Remove(shown); _byId.Remove(id);
            return true;
        }
        if (_trackRemovals) _deleted.Add(id);
        _byId.Remove(id); _notices.RemoveAt(index); Recount(); Changed?.Invoke(); Persist?.Invoke(false);
        return true;
    }
    public int Delete(IReadOnlyCollection<string> ids)
    {
        var gone = ids.ToHashSet(StringComparer.Ordinal);
        var removed = _notices.Where(n => gone.Contains(n.Id)).ToList();
        if (removed.Count == 0) return 0;
        foreach (var notice in removed)
        {
            if (_trackRemovals) _deleted.Add(notice.Id);
            _byId.Remove(notice.Id); _notices.Remove(notice);
        }
        Recount(); Changed?.Invoke(); Persist?.Invoke(false);
        return removed.Count;
    }
    public static bool KeptByClearing(Notice notice, DateTimeOffset now) => notice.Awaited || Pending(notice, now);
    public void Clear(DateTimeOffset? now = null)
    {
        if (_trackRemovals) _clearedAt = now ?? DateTimeOffset.UtcNow;
        if (_notices.Count == 0) return;
        _notices.Clear(); _byId.Clear(); Recount(); Changed?.Invoke(); Persist?.Invoke(false);
    }

    public static bool FromWindowsCenter(Notice notice) => notice.Origin == NoticeOrigin.Windows && notice.InstanceKey.StartsWith(WindowsCenterPrefix, StringComparison.Ordinal);
    private const string WindowsCenterPrefix = "windows:";

    public (IReadOnlyList<string> Removed, int Added) SyncWindows(IReadOnlyCollection<NoticeInput> present, DateTimeOffset now)
    {
        var keys = present.Where(input => input.Origin == NoticeOrigin.Windows && input.InstanceKey.StartsWith(WindowsCenterPrefix, StringComparison.Ordinal))
            .GroupBy(input => input.InstanceKey, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var removed = new List<string>();
        bool changed = false;
        foreach (var notice in _notices.Where(FromWindowsCenter).ToList())
        {
            if (keys.Remove(notice.InstanceKey))
            {
                if (!notice.SourcePresent) { notice.SourcePresent = true; notice.Revision++; changed = true; }
                continue;
            }
            if (_trackRemovals) _deleted.Add(notice.Id);
            _notices.Remove(notice); _byId.Remove(notice.Id);
            removed.Add(notice.Id);
        }
        int added = 0;
        foreach (var input in keys.Values)
        {
            RememberApp(input, now);
            if (!_receives(input.AppKey)) continue;
            var (title, body) = Words(input);
            var created = input.CreatedAt is { } at && at < now ? at : now;
            var notice = new Notice
            {
                InstanceKey = input.InstanceKey, AppKey = input.AppKey, AppName = input.AppName, AppId = input.AppId, Origin = input.Origin,
                Title = title, Body = body, IconRef = input.IconRef, Picture = input.Picture,
                CreatedAt = created, ReceivedAt = created, UpdatedAt = now, Category = input.Category,
                Priority = input.Call ? AlertPriority(input.PriorityHint) : EffectivePriority(input.PriorityHint),
                Progress = input.Progress, Actions = [.. input.Actions], Capabilities = input.Capabilities, Timing = input.Timing?.Copy(), Call = input.Call,
                Transient = input.Transient, Launch = input.Launch
            };
            _notices.Add(notice); _byId[notice.Id] = notice;
            added++;
        }
        if (removed.Count == 0 && added == 0 && !changed) return (removed, 0);
        if (added > 0)
        {
            var ordered = _notices.OrderByDescending(n => n.ReceivedAt).ToList();
            _notices.Clear(); _notices.AddRange(ordered);
            Prune(now, notify: false);
        }
        Recount(); Changed?.Invoke(); Persist?.Invoke(false);
        return (removed, added);
    }

    public void ClearDone(DateTimeOffset now)
    {
        if (_trackRemovals) _doneClearedAt = now;
        if (_notices.RemoveAll(n => !Pending(n, now)) == 0) return;
        Reindex(); Recount(); Changed?.Invoke(); Persist?.Invoke(false);
    }

    private static bool Pending(Notice notice, DateTimeOffset now)
        => NoticeClock.NextDue(notice.Timing) is not null || notice.Timing is { Kind: NoticeTimeKind.Stopwatch } && NoticeClock.IsLive(notice.Timing, now);

    // Drops notices older than the retention and beyond the count limit. Returns whether anything was dropped. keep, the
    public bool Prune(DateTimeOffset now, bool notify = true, Notice? keep = null)
    {
        int before = _notices.Count;
        var limit = now - Retention;
        // to give and a stopwatch still running stay past the retention and past the count limit; beyond the limit the oldest
        bool Drop(Notice notice) { _byId.Remove(notice.Id); return true; }
        _notices.RemoveAll(n => LastChange(n) < limit && !Pending(n, now) && Drop(n));
        for (int i = _notices.Count - 1; i >= 0 && _notices.Count > MaxCount; i--)
            if (!Pending(_notices[i], now) && _notices[i] != keep) { Drop(_notices[i]); _notices.RemoveAt(i); }
        // The pending ones have their own limit (C-M3).
        var pending = _notices.Where(n => Pending(n, now)).ToList();
        if (pending.Count > MaxPending)
        {
            var dropped = Excess(pending, pending.Count - MaxPending, keep);
            _notices.RemoveAll(n => dropped.Contains(n) && Drop(n));
            PendingDropped?.Invoke(dropped.Count);
        }
        foreach (var stale in _apps.Values.Where(app => app.LastSeen < now - TimeSpan.FromDays(30)).Select(app => app.Key).ToList()) _apps.Remove(stale);
        bool changed = _notices.Count != before;
        if (changed && notify) { Recount(); Changed?.Invoke(); Persist?.Invoke(false); }
        return changed;
    }

    private static HashSet<Notice> Excess(List<Notice> pending, int count, Notice? keep)
    {
        var sources = pending.GroupBy(n => n.AppKey, StringComparer.Ordinal)
            .Select(g => (Held: g.Count(), Oldest: new Queue<Notice>(g.Where(n => n != keep).OrderBy(n => n.ReceivedAt)))).ToList();
        var dropped = new HashSet<Notice>();
        while (dropped.Count < count)
        {
            int most = -1;
            for (int i = 0; i < sources.Count; i++)
                if (sources[i].Oldest.Count > 0 && (most < 0 || sources[i].Held > sources[most].Held
                    || sources[i].Held == sources[most].Held && sources[i].Oldest.Peek().ReceivedAt < sources[most].Oldest.Peek().ReceivedAt)) most = i;
            if (most < 0) break;
            dropped.Add(sources[most].Oldest.Dequeue());
            sources[most] = (sources[most].Held - 1, sources[most].Oldest);
        }
        return dropped;
    }

    private static DateTimeOffset LastChange(Notice notice) => notice.ReceivedAt > notice.UpdatedAt ? notice.ReceivedAt : notice.UpdatedAt;

    private bool Removed(Notice notice, DateTimeOffset now)
        => _deleted.Contains(notice.Id) || LastChange(notice) <= _clearedAt || LastChange(notice) <= _doneClearedAt && !Pending(notice, now);

    public void Load(IEnumerable<Notice> notices, IEnumerable<NoticeKnownApp> apps, DateTimeOffset now)
    {
        var saved = new List<Notice>();
        foreach (var notice in notices.Where(n => n is not null && n.Id is { Length: > 0 } && !_byId.ContainsKey(n.Id) && !Removed(n, now)).DistinctBy(n => n.Id))
        {
            notice.SourcePresent = notice.Timing is { Native: true };
            notice.Capabilities &= ~(NoticeCapabilities.Actions | NoticeCapabilities.ReportDismissal);
            notice.Title ??= ""; notice.Body ??= ""; notice.AppName ??= ""; notice.AppKey ??= ""; notice.Actions ??= [];
            notice.InstanceKey ??= ""; notice.AppId ??= "";
            saved.Add(notice);
        }
        var merged = _notices.Concat(saved).OrderByDescending(n => n.ReceivedAt).ToList();
        _notices.Clear(); _notices.AddRange(merged);
        foreach (var app in apps.Where(a => a is not null && !string.IsNullOrEmpty(a.Key))) _apps.TryAdd(app.Key, app);
        foreach (var notice in _notices)
            if (EdgeBar.Core.Agents.AgentKeys.Harness(notice.ReplaceKey) is not null && _apps.TryGetValue(notice.AppKey, out var agent)) agent.Agent = true;
        while (_apps.Count > MaxKnownApps) _apps.Remove(_apps.Values.MinBy(known => known.LastSeen)!.Key);
        Reindex();
        Prune(now, notify: false);
        Recount(); Changed?.Invoke();
    }

    private void Reindex()
    {
        _byId.Clear();
        foreach (var notice in _notices) _byId[notice.Id] = notice;
    }

    private void RememberApp(NoticeInput input, DateTimeOffset now)
    {
        if (!_apps.TryGetValue(input.AppKey, out var app))
        {
            if (_apps.Count >= MaxKnownApps) _apps.Remove(_apps.Values.MinBy(known => known.LastSeen)!.Key);
            _apps[input.AppKey] = app = new NoticeKnownApp { Key = input.AppKey, Origin = input.Origin };
        }
        app.Name = input.AppName; app.LastSeen = now; app.IconRef = input.IconRef ?? app.IconRef;
        if (EdgeBar.Core.Agents.AgentKeys.Harness(input.ReplaceKey) is not null) app.Agent = true;
    }

    private void ForgetEvents(DateTimeOffset now)
    {
        if (_events.Count < EventMemoryCount && !_events.Values.Any(time => now - time > EventMemory)) return;
        foreach (var old in _events.Where(pair => now - pair.Value > EventMemory).Select(pair => pair.Key).ToList()) _events.Remove(old);
        if (_events.Count >= EventMemoryCount)
            foreach (var oldest in _events.OrderBy(pair => pair.Value).Take(_events.Count - EventMemoryCount + 1).Select(pair => pair.Key).ToList()) _events.Remove(oldest);
    }

    private void Recount() => UnviewedCount = _notices.Count(n => !n.Viewed);

    public static (string Title, string Body) Words(NoticeInput input)
    {
        string title = NoticeText.Clean(input.Title, singleLine: true).Trim(), body = NoticeText.Clean(input.Body).Trim();
        if (input.ExitCode is { } code)
        {
            string command = NoticeText.Clean(input.Command ?? "", singleLine: true).Trim() is { Length: > 0 } run ? run : Loc.S("noticehub.command");
            if (title.Length == 0) title = code == 0 ? Loc.S("noticehub.finished", command) : Loc.S("noticehub.failed", command);
            if (body.Length == 0)
            {
                string took = input.DurationMs is { } ms ? NoticeText.Duration(TimeSpan.FromMilliseconds(ms)) : "";
                body = took.Length > 0 ? Loc.S("noticehub.exit_code_took", code, took) : Loc.S("noticehub.exit_code", code);
            }
        }
        if (title.Length == 0) { title = body.Split('\n')[0]; body = body.Length > title.Length ? body[title.Length..].TrimStart('\n') : ""; }
        if (title.Length == 0 && input.Timing is { } timing) title = NoticeClock.Name(timing.Kind);
        return (title, body);
    }
}
