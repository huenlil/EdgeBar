using System.Runtime.ExceptionServices;

namespace EdgeBar.Core.Notices;

public enum WindowsNoticeAccess { Allowed, NeedsAccess, Denied }

public enum WindowsNoticeLoopState { EventLog, Polling, NeedsAccess, Denied }

public interface IWindowsNoticeHost
{
    DateTimeOffset Now { get; }
    DateTimeOffset LastInteraction { get; }
    WindowsNoticeAccess Access();
    void OpenListener();
    void CloseListener();
    WindowsNoticeNotificationRead ReadOne(uint id);
    bool Probe(IEnumerable<uint> ids);
    IReadOnlySet<uint>? DatabaseCandidates(uint newest) => null;
    WindowsNoticeNotificationRead Peek(uint id) => ReadOne(id);
    Task<WindowsNoticeReadSnapshot> ReadAll(IReadOnlyDictionary<uint, WindowsNoticeVersion> known, bool baseline, CancellationToken token);
    bool LogEnabled();
    bool LogOpen { get; }
    bool OpenLog();
    void CloseLog();
    void Wake();
    void Report(WindowsNoticeLoopState state);
    void Publish(WindowsNoticeList.Changes changes);
    void Synced(int covers);
    void DatabaseHit() { }
}

public sealed class WindowsNoticeRun
{
    internal readonly WindowsNoticeLogBatch Batch = new();
    internal readonly WindowsNoticeCoalescer Coalescer = new();
    internal readonly WindowsNoticeReadScheduler<WindowsNoticeReadSnapshot> FullRead = new();
    internal readonly WindowsNoticeLogRetry LogRetry = new();
    internal long ResultGeneration;
    internal bool HasListener;
    internal bool WaitingForIndex;
    internal bool RetryLog;
    internal volatile bool LogBroken;
    internal DateTimeOffset LastFull = DateTimeOffset.MinValue;
    internal DateTimeOffset WideUntil = DateTimeOffset.MinValue;
    internal int DatabaseProbe;
    internal readonly Dictionary<uint, WindowsNoticeNotificationRead> Peeked = [];

    public bool Reading => FullRead.IsRunning;
}

public sealed class WindowsNoticeLoop
{
    public static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(2.5), FullInterval = TimeSpan.FromSeconds(15),
        EventSafetyInterval = TimeSpan.FromSeconds(60), QuietInterval = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan ReconcileInterval = TimeSpan.FromSeconds(30);
    private static readonly WindowsNoticeList.Changes None = new([], [], []);
    private readonly WindowsNoticeList _list = new(FullInterval);
    private WindowsNoticeRun? _current;
    private bool _dirty, _quiet;
    private int _refreshes;
    private HashSet<uint>? _absorbed;
    private HashSet<uint>? _unread;
    private DateTimeOffset _lastActivity;

    public WindowsNoticeLoop(DateTimeOffset now) => _lastActivity = now;

    public object Gate { get; } = new();

    internal WindowsNoticeList List => _list;

    public void Begin(WindowsNoticeRun run, DateTimeOffset now)
    {
        lock (Gate) { _current = run; _list.Reset(); _absorbed = _unread = null; _lastActivity = now; }
    }

    public void End(WindowsNoticeRun run)
    {
        lock (Gate) if (_current == run) _current = null;
    }

    public bool IsCurrent(WindowsNoticeRun run)
    {
        lock (Gate) return _current == run;
    }

    public bool SetQuiet(bool quiet, DateTimeOffset now)
    {
        lock (Gate) { if (_quiet == quiet) return false; _quiet = quiet; if (!quiet) { _dirty = true; _lastActivity = now; } }
        return true;
    }

    public int Refresh(WindowsNoticeBaseline baseline, DateTimeOffset now)
    {
        lock (Gate)
        {
            _dirty = true; _list.ExpectBaseline(baseline); _lastActivity = now;
            if (baseline != WindowsNoticeBaseline.None) _absorbed = _unread = null;
            if (_current is { } run) Interlocked.Increment(ref run.ResultGeneration);
            return ++_refreshes;
        }
    }

    public static bool Arrive(WindowsNoticeRun run, WindowsNoticeLogEvent entry) => run.Batch.Add(entry) && run.Coalescer.Arrive();

    public bool Fired(WindowsNoticeRun run)
    {
        run.Coalescer.Fired();
        return IsCurrent(run);
    }

    public static bool DatabaseChanged(WindowsNoticeRun run) => Interlocked.Exchange(ref run.DatabaseProbe, 1) == 0;

    public bool LogBroke(WindowsNoticeRun run)
    {
        run.LogBroken = true;
        lock (Gate) { if (_current != run) return false; _dirty = true; }
        return true;
    }

    public void Failed(WindowsNoticeRun run, IWindowsNoticeHost host)
    {
        lock (Gate) _dirty = true;
        Detach(run, host);
    }

    public static void Detach(WindowsNoticeRun run, IWindowsNoticeHost host)
    {
        Interlocked.Increment(ref run.ResultGeneration);
        host.CloseLog();
        host.CloseListener();
        run.HasListener = false;
    }

    public bool Step(WindowsNoticeRun run, IWindowsNoticeHost host, CancellationToken token)
    {
        var now = host.Now;
        if (Interlocked.Exchange(ref run.DatabaseProbe, 0) == 1) ProbeDatabase(run, host, now);
        if (run.HasListener && run.Batch.TryNext(out uint id, out string? app))
        {
            var access = host.Access();
            if (access != WindowsNoticeAccess.Allowed) { AccessLost(run, host, access); return false; }
            bool known, absorbed;
            lock (Gate) { if (_current != run) return false; absorbed = _absorbed?.Contains(id) == true; known = !absorbed && _list.Contains(id); }
            WindowsNoticeLogReadResult result;
            try { result = WindowsNoticeLogReader.Read(id, app, known, one => run.Peeked.Remove(one, out var peeked) ? peeked : host.ReadOne(one)); }
            catch (TimeoutException)
            {
                if (absorbed) lock (Gate) { if (_current == run) (_unread ??= []).Add(id); }
                run.Batch.CompleteIds(id);
                run.Batch.RequestReconcile(immediate: true);
                throw;
            }
            WindowsNoticeList.Changes changes;
            lock (Gate)
            {
                if (_current != run) return false;
                if (absorbed)
                {
                    if (result is { Observed: true, Input: { } late }) { _absorbed?.Remove(id); _unread?.Remove(id); changes = new([late], [], []); }
                    else if (result.Reconcile) { (_unread ??= []).Add(id); changes = None; }
                    else { _absorbed?.Remove(id); _unread?.Remove(id); changes = None; }
                }
                else changes = result.Apply(_list);
                if (changes.Arrived.Count + changes.Missed.Count > 0) _lastActivity = host.Now;
                if (_list.SkippedProbe) run.WideUntil = host.Now + WindowsNoticePace.WideFor;
            }
            run.Batch.CompleteIds(id);
            if (result is { Reconcile: true, ImmediateReconcile: false }) run.Batch.RequestReconcileForMissing();
            else if (result.Reconcile) run.Batch.RequestReconcile(result.ImmediateReconcile);
            host.Publish(changes);
            if (run.Batch.HasIds) host.Wake();
        }

        bool synced = false;
        if (run.FullRead.TryTakeCompleted(out var completion) && completion.Stamp.ResultGeneration == Volatile.Read(ref run.ResultGeneration))
        {
            if (completion.Error is { } error) ExceptionDispatchInfo.Throw(error);
            else
            {
                var access = host.Access();
                if (access != WindowsNoticeAccess.Allowed) { AccessLost(run, host, access); return false; }
                synced = Sync(completion, run, host);
                if (synced)
                {
                    run.LastFull = host.Now;
                    run.Batch.CompleteReconcile(completion.Stamp.ReconcileVersion);
                }
            }
        }

        bool full, quiet, confirmed;
        uint newest;
        TimeSpan unknownWait;
        DateTimeOffset active;
        lock (Gate)
        {
            full = _dirty || (!run.WaitingForIndex && _list.Baseline != WindowsNoticeBaseline.None); quiet = _quiet;
            newest = _list.Newest; confirmed = _list.Confirmed; unknownWait = _list.UnknownWait;
            var touched = host.LastInteraction;
            active = touched > _lastActivity ? touched : _lastActivity;
        }
        if (run.LogBroken) { run.LogBroken = false; host.CloseLog(); run.LogRetry.Failed(now); run.RetryLog = full = true; }

        if (run.FullRead.IsRunning)
        {
            if (run.RetryLog && run.HasListener)
            {
                run.RetryLog = false;
                StartLog(run, host, now);
                host.Report(host.LogOpen ? WindowsNoticeLoopState.EventLog : WindowsNoticeLoopState.Polling);
            }
            return synced;
        }

        var trigger = host.LogOpen ? WindowsNoticeTrigger.EventLog : WindowsNoticeTrigger.Polling;
        var interval = WindowsNoticeTriggers.Interval(trigger, quiet, QuietInterval, EventSafetyInterval,
            !confirmed ? WindowsNoticePace.Unconfirmed(now, active, unknownWait) : FullInterval);
        bool timed = false;
        if (!full && WindowsNoticeLogBatch.ReconcileDue(run.Batch.Snapshot(), now, run.LastFull, ReconcileInterval)) full = timed = true;
        if (!full && now - run.LastFull >= interval) full = timed = true;
        if (!full && run.HasListener && trigger == WindowsNoticeTrigger.Polling && !quiet && newest > 0
            && host.Probe(WindowsNoticePace.ProbeIds(newest, now, run.WideUntil)))
            full = true;
        if (!full && run.HasListener) return synced;

        var status = host.Access();
        token.ThrowIfCancellationRequested();
        if (status != WindowsNoticeAccess.Allowed) { AccessLost(run, host, status); return synced; }
        if (!run.HasListener) { host.OpenListener(); run.HasListener = true; run.RetryLog = true; }
        if (timed && host.LogOpen && !host.LogEnabled()) host.CloseLog();
        if (run.RetryLog || timed && !host.LogOpen) { run.RetryLog = false; StartLog(run, host, now); }
        host.Report(host.LogOpen ? WindowsNoticeLoopState.EventLog : WindowsNoticeLoopState.Polling);
        StartFullRead(run, host, token);
        return synced;
    }

    private void ProbeDatabase(WindowsNoticeRun run, IWindowsNoticeHost host, DateTimeOffset now)
    {
        uint newest;
        bool confirmed;
        lock (Gate)
        {
            if (_current != run || _quiet || !run.HasListener || _list.Baseline != WindowsNoticeBaseline.None) return;
            newest = _list.Newest; confirmed = _list.Confirmed;
        }
        if (newest == 0) return;
        var candidates = host.DatabaseCandidates(newest);
        if (candidates is { Count: 0 }) return;
        foreach (uint id in WindowsNoticePace.ProbeIds(newest, now, confirmed ? run.WideUntil : DateTimeOffset.MaxValue))
        {
            if (candidates is not null && !candidates.Contains(id)) continue;
            lock (Gate) if (_list.Contains(id)) continue;
            WindowsNoticeNotificationRead found;
            try { found = host.Peek(id); }
            catch (Exception ex) when (ex is not OperationCanceledException) { return; }
            if (!found.Found || string.IsNullOrWhiteSpace(found.AppUserModelId)) continue;
            if (run.Peeked.Count >= 16) run.Peeked.Clear();
            run.Peeked[id] = found;
            run.Batch.Add(new(WindowsNoticeLogEventKind.Notification, id, found.AppUserModelId, false));
            host.DatabaseHit();
            return;
        }
    }

    public TimeSpan NextWait(WindowsNoticeRun run, IWindowsNoticeHost host)
    {
        if (!run.HasListener || run.Batch.HasIds || run.FullRead.IsRunning) return ProbeInterval;
        bool quiet, confirmed;
        TimeSpan unknownWait;
        DateTimeOffset active;
        var now = host.Now;
        lock (Gate)
        {
            if (_dirty || (!run.WaitingForIndex && _list.Baseline != WindowsNoticeBaseline.None)) return TimeSpan.Zero;
            quiet = _quiet; confirmed = _list.Confirmed; unknownWait = _list.UnknownWait;
            var touched = host.LastInteraction;
            active = touched > _lastActivity ? touched : _lastActivity;
        }
        if (!host.LogOpen && !quiet) return ProbeInterval;
        var trigger = host.LogOpen ? WindowsNoticeTrigger.EventLog : WindowsNoticeTrigger.Polling;
        var interval = WindowsNoticeTriggers.Interval(trigger, quiet, QuietInterval, EventSafetyInterval,
            !confirmed ? WindowsNoticePace.Unconfirmed(now, active, unknownWait) : FullInterval);
        var batch = run.Batch.Snapshot();
        if (batch.Reconcile)
        {
            var reconcile = batch.ImmediateReconcile ? WindowsNoticeLogBatch.FailedReadReconcileInterval : ReconcileInterval;
            if (reconcile < interval) interval = reconcile;
        }
        var left = run.LastFull == DateTimeOffset.MinValue ? ProbeInterval : (run.LastFull + interval) - now;
        if (left < TimeSpan.FromMilliseconds(200)) return TimeSpan.FromMilliseconds(200);
        return left > EventSafetyInterval ? EventSafetyInterval : left;
    }

    private void StartFullRead(WindowsNoticeRun run, IWindowsNoticeHost host, CancellationToken token)
    {
        WindowsNoticeReadStamp stamp;
        Dictionary<uint, WindowsNoticeVersion> known;
        bool baseline;
        lock (Gate)
        {
            if (_current != run) return;
            _dirty = false;
            stamp = new(_list.BeginRead(), Volatile.Read(ref run.ResultGeneration), _refreshes, run.Batch.Snapshot().ReconcileVersion);
            known = _list.KnownVersions;
            baseline = _list.Baseline == WindowsNoticeBaseline.Start;
            if (_unread is not null) foreach (uint id in _unread) known.Remove(id);
        }
        var reading = run.FullRead.Start(stamp, ct => host.ReadAll(known, baseline, ct), token);
        _ = reading?.ContinueWith(completed =>
        {
            if (completed.IsFaulted) _ = completed.Exception;
            if (IsCurrent(run)) host.Wake();
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private bool Sync(WindowsNoticeReadCompletion<WindowsNoticeReadSnapshot> completion, WindowsNoticeRun run, IWindowsNoticeHost host)
    {
        var changes = None;
        bool applied = completion.TryApply(Gate,
            () => _current == run && completion.Stamp.ResultGeneration == Volatile.Read(ref run.ResultGeneration),
            snapshot =>
            {
                run.WaitingForIndex = !snapshot.IndexAvailable;
                if (run.WaitingForIndex) return;
                var taken = _list.Baseline == WindowsNoticeBaseline.Start ? _list.KnownIds : null;
                var unread = taken is null ? _unread : null;
                changes = _list.Compare(snapshot.NotificationIds,
                    id => snapshot.Inputs.TryGetValue(id, out var input) ? input : null, completion.Stamp.ObservationGeneration, snapshot.Inputs);
                _absorbed = taken is null ? null : snapshot.NotificationIds.Where(id => !taken.Contains(id)).ToHashSet();
                _unread = null;
                if (unread is { Count: > 0 })
                {
                    var late = new List<NoticeInput>();
                    foreach (uint id in unread.Where(snapshot.NotificationIds.Contains))
                    {
                        if (snapshot.Inputs.TryGetValue(id, out var input) && input is not null) late.Add(input);
                        else { (_absorbed ??= []).Add(id); (_unread ??= []).Add(id); }
                    }
                    if (late.Count > 0) changes = new([.. changes.Arrived, .. late], changes.Missed, changes.Removed);
                }
                if (changes.Arrived.Count + changes.Missed.Count > 0) _lastActivity = host.Now;
                if (_list.SkippedProbe) run.WideUntil = host.Now + WindowsNoticePace.WideFor;
            });
        if (!applied) return false;
        host.Publish(changes);
        host.Synced(completion.Stamp.Covers);
        return true;
    }

    private void AccessLost(WindowsNoticeRun run, IWindowsNoticeHost host, WindowsNoticeAccess access)
    {
        lock (Gate) { if (_current == run) { _list.Reset(); _absorbed = _unread = null; _dirty = false; } }
        run.Batch.Reset();
        Detach(run, host);
        host.Report(access == WindowsNoticeAccess.NeedsAccess ? WindowsNoticeLoopState.NeedsAccess : WindowsNoticeLoopState.Denied);
    }

    private static void StartLog(WindowsNoticeRun run, IWindowsNoticeHost host, DateTimeOffset now)
    {
        bool mayTry = run.LogRetry.MayTry(now);
        if (WindowsNoticeTriggers.Choose(mayTry && host.LogEnabled(), mayTry) != WindowsNoticeTrigger.EventLog) return;
        if (host.OpenLog()) run.LogRetry.Started(now); else run.LogRetry.Failed(now);
    }
}
