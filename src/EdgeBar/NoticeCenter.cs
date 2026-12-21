using System.IO;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Core.Agenda;
using EdgeBar.Core.Agents;
using EdgeBar.Core.Notices;
using EdgeBar.Native;
using EdgeBar.Protocol;

namespace EdgeBar;

internal sealed partial class NoticeCenter : IDisposable
{
    public const string TestAppKey = "edgebar:test";
    private readonly App _app;
    private readonly Dispatcher _dispatcher;
    private readonly PromptTimer _attentionTimer;
    private readonly DispatcherTimer _saveTimer = new() { Interval = SaveDelay };
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(2), MinorSaveDelay = TimeSpan.FromSeconds(12);
    private readonly DispatcherTimer _maintenance = new() { Interval = TimeSpan.FromMinutes(10) };
    private readonly DispatcherTimer _quietCheck = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer _resumeLimit = new() { Interval = TimeSpan.FromSeconds(4) };
    private bool _resuming;
    private int _resumeReading;
    private readonly WindowsNoticeSource _windows = new();
    private readonly WslNoticeBridge _wsl = new();
    private readonly NoticeQuiet _quiet;
    private NoticePipeServer? _pipe;
    private volatile NoticeHistory? _history;
    private volatile bool _keepHistory;
    private bool _historyLoaded, _loadingHistory, _saving, _savePending, _enabled, _disposed;
    private NoticeStorage.FolderTrust? _folderTrust;
    private NoticeHistory? _retired;
    private string? _moveFrom;
    private static readonly TimeSpan ChangeSpacing = TimeSpan.FromMilliseconds(250);
    private readonly PromptTimer _changeTimer, _refreshTimer;
    private bool _changeWaiting;
    private readonly HashSet<string> _refreshWaiting = new(StringComparer.Ordinal);
    private DateTimeOffset? _attentionAt;
    private int _droppedPending;
    private DateTimeOffset _droppedLogged;
    private Task _deleting = Task.CompletedTask;
    private const int IntakeLimit = 200;
    private static readonly TimeSpan IntakeWindow = TimeSpan.FromSeconds(10);
    private readonly Dictionary<string, Queue<DateTimeOffset>> _intake = new(StringComparer.Ordinal);
    private readonly PromptTimer _timeDue, _liveTick;
    private DateTimeOffset? _dueFor;
    private Action? _live;
    private static readonly TimeSpan DueRecheck = TimeSpan.FromMinutes(1);

    public NoticeHub Hub { get; }
    public AttentionCoordinator Attention { get; } = new();
    public NoticeSoundPlayer Sounds { get; }
    private readonly NoticeSoundPace _soundPace = new();
    public string SoundFolder => Path.Combine(_app.Store.DirectoryPath, NoticeSounds.Folder);
    internal IBannerRegistry BannerRegistry { get; } = new NoticeBannerRegistry();
    public NoticeIcons Icons { get; }
    public NoticeHistoryState HistoryState { get; private set; } = NoticeHistoryState.Empty;
    public bool HistoryLoaded => _historyLoaded;
    public NoticeSourceState WindowsState => _enabled ? _windows.State : NoticeSourceState.Off;
    public string WindowsFailure => WindowsState == NoticeSourceState.Failed ? _windows.Detail : "";
    public string? PipeError => _pipe?.Error;
    public IReadOnlyDictionary<string, (WslAgentState State, string Detail, bool Conflict)> WslStates => _wsl.States;
    public bool Enabled => _enabled;
    public bool Quiet { get; private set; }
    public bool FocusSupported => _quiet.FocusSupported;
    public int Epoch { get; private set; }
    public event Action? Changed;
    internal AppSettings Settings => _app.Settings;

    public NoticeCenter(App app)
    {
        _app = app; _dispatcher = app.Dispatcher;
        Hub = new NoticeHub(key => _app.Settings.NoticeRule(key), key => _app.Settings.NoticeReceives(key));
        Sounds = new NoticeSoundPlayer(() => SoundFolder, () => _app.Settings.NoticeSoundVolume, Log);
        string dataFolder = DataHome.Default;
        _ = Task.Run(() =>
        {
            try { NoticeBannerRegistry.RestoreAll(dataFolder); }
            catch (Exception ex) { Log(ex); }
        });
        Icons = new NoticeIcons(_dispatcher, _windows.LogoAsync, distro => _wsl.States.TryGetValue(distro, out var state) && state.State is WslAgentState.Server or WslAgentState.Monitor or WslAgentState.MonitorDenied);
        _quiet = new NoticeQuiet(_dispatcher);
        _quiet.Changed += UpdateQuiet;
        _attentionTimer = new PromptTimer(_dispatcher, () => { _attentionTimer!.Stop(); _attentionAt = null; Apply(Attention.Tick(DateTimeOffset.UtcNow)); });
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); _ = SaveAsync(); };
        _maintenance.Tick += (_, _) => { Hub.Prune(DateTimeOffset.UtcNow); if (_droppedPending > 0) LogDropped(); UpdateQuiet(); if (HistoryState is NoticeHistoryState.Unavailable or NoticeHistoryState.Denied) LoadHistory(); };
        _quietCheck.Tick += (_, _) => UpdateQuiet();
        _resumeLimit.Tick += (_, _) => FinishResume(int.MaxValue);
        _timeDue = new PromptTimer(_dispatcher, FireDue);
        _liveTick = new PromptTimer(_dispatcher, LiveStep);
        _changeTimer = new PromptTimer(_dispatcher, ChangeStep);
        _refreshTimer = new PromptTimer(_dispatcher, RefreshStep);
        Microsoft.Win32.SystemEvents.TimeChanged += ClockMoved;
        Microsoft.Win32.SystemEvents.PowerModeChanged += PowerChanged;
        Attention.CanShow = CanShow;
        Hub.Changed += HubChanged;
        Hub.Persist += QueueSave;
        Hub.TrackRemovals = true;
        // Counted here and written at most once a minute, in the background (L3): a script looping past the limit drops one with
        Hub.PendingDropped += count => { _droppedPending += count; if (DateTimeOffset.UtcNow - _droppedLogged >= TimeSpan.FromMinutes(1)) LogDropped(); };
        _windows.Received += input => _dispatcher.BeginInvoke(() =>
        {
            if (!_enabled || _disposed) return;
            Receive(NoticeTimeSources.Classify(input, TimeZoneInfo.Local));
        });
        _windows.Missed += input => _dispatcher.BeginInvoke(() => OnMissed(input));
        _windows.Removed += key => _dispatcher.BeginInvoke(() => { if (!_disposed) Hub.SourceRemoved(key); });
        _windows.StateChanged += () => _dispatcher.BeginInvoke(() => Changed?.Invoke());
        _windows.Synced += covers => _dispatcher.BeginInvoke(() => FinishResume(covers));
        _wsl.Received += (distro, message) => _dispatcher.BeginInvoke(() => FromAgent(distro, message));
        _wsl.StateChanged += () => _dispatcher.BeginInvoke(() => Changed?.Invoke());
    }

    public void ApplySettings()
    {
        if (_disposed) return;
        var settings = Settings;
        _enabled = settings.NoticesEnabled;
        if (_pipe is null) { _pipe = new NoticePipeServer(HandlePipeAsync) { Failed = Log }; _pipe.Start(); }
        Hub.Retention = TimeSpan.FromHours(settings.NoticeHistoryHours);
        Hub.MaxCount = NoticeHub.DefaultMaxCount;
        UseHistoryFolder(settings);
        if (!_enabled)
        {
            _windows.Stop(); _wsl.Apply([]);
            EndWaits();
            _maintenance.Stop(); _quietCheck.Stop();
            ScheduleDue();
            EndResume();
            if (Attention.Suppressed) Apply(Attention.SetSuppressed(false, DateTimeOffset.UtcNow, out _));
            Apply(Attention.Remove(item => item.IsNotice, DateTimeOffset.UtcNow));
            Quiet = false;
            Changed?.Invoke();
            return;
        }
        var silent = _app.Panels.Where(panel => !panel.ShowsNewNotices).Select(panel => panel.NoticeLane).ToHashSet(StringComparer.Ordinal);
        if (silent.Count > 0) Apply(Attention.Remove(item => item.IsNotice && silent.Contains(item.Lane), DateTimeOffset.UtcNow));
        LoadHistory();
        _windows.Start();
        _wsl.Apply(settings.NoticeWslDistros);
        _maintenance.Start();
        Hub.Prune(DateTimeOffset.UtcNow);
        DropMissing();
        UpdateQuiet();
        ScheduleDue();
        SyncLoop();
        Changed?.Invoke();
    }

    public async Task<Windows.UI.Notifications.Management.UserNotificationListenerAccessStatus> RequestWindowsAccessAsync()
    {
        var status = await WindowsNoticeSource.RequestAccessAsync();
        _windows.Refresh(baseline: true);
        Changed?.Invoke();
        return status;
    }

    public NoticeOutcome Receive(NoticeInput input)
    {
        if (_disposed) return new(NoticeReceipt.Filtered, null, false, "shutting-down");
        var now = DateTimeOffset.UtcNow;
        var outcome = Hub.Receive(input, now);
        if (outcome.Notice is not { } notice) return outcome;
        if (input.StopTiming && !notice.SourcePresent) { EndWait(notice.Id, NoticeWaits.Dismissed); Withdraw(notice.Id); }
        if (outcome.Present) Present(notice, refresh: outcome.Receipt == NoticeReceipt.Updated);
        else if (outcome.Receipt == NoticeReceipt.Updated) QueueRefresh(notice);
        return outcome;
    }

    private void OnMissed(NoticeInput input)
    {
        if (_enabled && !_disposed) Receive(NoticeTimeSources.Classify(input, TimeZoneInfo.Local) with { Missed = true });
    }

    private void QueueRefresh(Notice notice)
    {
        if (_refreshTimer.IsEnabled) { _refreshWaiting.Add(notice.Id); return; }
        RefreshShown(notice);
        _refreshTimer.Interval = ChangeSpacing; _refreshTimer.Start();
    }

    private void RefreshStep()
    {
        if (_refreshWaiting.Count == 0) { _refreshTimer.Stop(); return; }
        var waiting = _refreshWaiting.ToList();
        _refreshWaiting.Clear();
        foreach (var id in waiting) if (Hub.Find(id) is { } notice) RefreshShown(notice);
    }

    private void HubChanged()
    {
        if (_waits.Count > 0) foreach (var id in _waits.Keys.Where(id => Hub.Find(id) is null).ToList()) EndWait(id, NoticeWaits.Dismissed);
        if (_samples.Count > 0) foreach (var key in _samples.Keys.Where(key => Hub.Notices.All(notice => notice.InstanceKey != key)).ToList()) _samples.Remove(key);
        if (_lookSamples.Count > 0) foreach (var key in _lookSamples.Keys.Where(key => Hub.Notices.All(notice => notice.InstanceKey != key)).ToList()) _lookSamples.Remove(key);
        DropMissing(); ScheduleDue();
        if (_changeTimer.IsEnabled) { _changeWaiting = true; return; }
        Changed?.Invoke();
        _changeTimer.Interval = ChangeSpacing; _changeTimer.Start();
    }

    private void ChangeStep()
    {
        if (!_changeWaiting) { _changeTimer.Stop(); return; }
        _changeWaiting = false;
        Changed?.Invoke();
    }

    private void RefreshShown(Notice notice)
    {
        var now = DateTimeOffset.UtcNow;
        NoticeShow? show = null;
        foreach (var panel in _app.Panels)
            if (Attention.Current(panel.NoticeLane) is { Kind: AttentionKind.Notice, Payload: Notice shown } && shown.Id == notice.Id)
                Apply(Attention.Submit(Item(panel.NoticeLane, notice, show ??= Show(notice, now), now, refresh: true), now));
    }

    private static AttentionItem Item(string lane, Notice notice, NoticeShow show, DateTimeOffset now, bool refresh = false, bool restart = false)
    {
        return new()
        {
            Lane = lane, Kind = AttentionKind.Notice, Key = notice.Id, Group = AttentionCoordinator.GroupOf(notice.AppKey, notice.Title),
            Priority = notice.Priority, Payload = notice, Refresh = refresh, Restart = restart, Level = show.Level, Style = show.Style, Limit = show.Stay,
            Urgent = NoticeClock.Alerting(notice.Timing, now) || notice.Call && notice.Priority != NoticePriority.Low,
            Duration = TimeSpan.FromSeconds(show.Style.Seconds)
        };
    }

    internal NoticeShow Show(Notice notice, DateTimeOffset now)
        => _lookSamples.TryGetValue(notice.InstanceKey, out var fixedShow) ? fixedShow : AgentShows.Of(notice, Settings.NoticeRule(notice.AppKey), Settings, now,
            _samples.TryGetValue(notice.InstanceKey, out var sample) ? sample : AgentShows.LookOf(notice, Settings));

    internal NoticeLevel Level(Notice notice, DateTimeOffset now) => Show(notice, now).Level;

    private void Present(Notice notice, bool refresh)
    {
        var now = DateTimeOffset.UtcNow;
        UpdateQuiet();
        var show = Show(notice, now);
        if (show.Level == NoticeLevel.Silent) return;
        if (Attention.Suppressed) { if (!notice.Unlisted) Attention.Submit(Item("", notice, show, now), now); return; }
        var lanes = Lanes();
        bool restart = refresh && ClipboardNotices.Owns(notice);
        foreach (var lane in lanes) Apply(Attention.Submit(Item(lane, notice, show, now, refresh, restart), now));
        if (!refresh && lanes.Count > 0 && Attention.AnyOpen) PlayOnce(Item(lanes[0], notice, show, now));
    }

    private IReadOnlyList<string> Lanes() =>
        _app.Panels.Where(panel => panel.ShowsNewNotices && panel.CanShowNotices).Select(panel => panel.NoticeLane).Distinct(StringComparer.Ordinal).ToList();

    private async Task<NoticePipeServer.Answer> HandlePipeAsync(NoticeMessage message)
    {
        if (NoticeProtocol.Validate(message) is { } problem) return new(NoticeProtocol.Reply(NoticeResults.Rejected, problem, message.EventId));
        if (message.Type == NoticeTypes.Remove)
        {
            var (reply, windows) = await _dispatcher.InvokeAsync(() =>
                _disposed ? (NoticeProtocol.Reply(NoticeResults.Rejected, "shutting-down", message.EventId), null)
                : !_enabled ? (NoticeProtocol.Reply(NoticeResults.Rejected, "notices-off", message.EventId), null)
                : !Admit("pipe") ? (NoticeProtocol.Reply(NoticeResults.Rejected, "rate-limited", message.EventId), null)
                : Remove(NoticeIntake.FromPipe(message), message.EventId));
            if (windows is not null && !await windows) reply.Detail = WindowsKept;
            return new(reply);
        }
        if (message.Type == NoticeTypes.Agent)
        {
            var reported = await _dispatcher.InvokeAsync(() =>
                _disposed ? Task.FromResult(NoticeProtocol.Reply(NoticeResults.Rejected, "shutting-down", message.EventId))
                : AgentReport is not { } report ? Task.FromResult(NoticeProtocol.Reply(NoticeResults.Rejected, "unknown-type", message.EventId))
                : !Admit("agent") ? Task.FromResult(NoticeProtocol.Reply(NoticeResults.Rejected, "rate-limited", message.EventId))
                : report(message));
            return new(await reported);
        }
        return await _dispatcher.InvokeAsync(() =>
        {
            NoticePipeServer.Answer Refuse(string why) => new(NoticeProtocol.Reply(NoticeResults.Rejected, why, message.EventId));
            if (_disposed) return Refuse("shutting-down");
            if (!_enabled) return Refuse("notices-off");
            if (message.Type == NoticeTypes.Status) return new(NoticeProtocol.Reply(NoticeResults.Accepted, StatusLine(), message.EventId));
            if (message.Type == NoticeTypes.List) return Admit("pipe") ? new(ListReply(message)) : Refuse("rate-limited");
            if (message.Type != NoticeTypes.Notify) return Refuse("unknown-type");
            if (!Admit("pipe")) return Refuse("rate-limited");
            var (input, agentWait) = AgentAsks.FromPipe(message, Settings, AgentNoticeIcon);
            var outcome = Receive(input);
            var reply = Reply(outcome, message.EventId);
            if (!input.Awaited || outcome is not { Notice: { } notice, Receipt: NoticeReceipt.Accepted or NoticeReceipt.Updated }) return new(reply);
            reply.Waiting = true;
            var wait = WaitAsPlanned(notice, agentWait);
            return new NoticePipeServer.Answer(reply, wait.Task, () => _dispatcher.BeginInvoke(() => Abandon(notice.Id, wait)));
        });
    }

    private TaskCompletionSource<NoticeMessage> WaitAsPlanned(Notice notice, AgentWait? agentWait)
        => BeginWait(notice, agentWait is { Kind: AgentWaitKind.Answer } planned ? planned.For : null);

    private const string WindowsKept = "windows-kept";

    private NoticeMessage ListReply(NoticeMessage message)
    {
        bool all = Settings.NoticeCommandAccess;
        var entries = NoticeEntries.Of(Hub.Notices, all, message.AppName, Settings.CodesHidden, Shown, Awaits);
        return NoticeProtocol.ListPage(entries, message.Cursor, all ? NoticeScopes.All : NoticeScopes.Cli, message.EventId);
    }

    private bool Shown(Notice notice) => _app.Panels.Any(panel => Attention.Current(panel.NoticeLane) is { IsNotice: true } item && item.Key == notice.Id);

    private (NoticeMessage Reply, Task<bool>? Windows) Remove(NoticeInput input, string? eventId)
    {
        if (Hub.Target(input) is not { } notice || !NoticeEntries.Reachable(notice, Settings.NoticeCommandAccess))
            return (NoticeProtocol.Reply(NoticeResults.Filtered, "not-found", eventId), null);
        EndWait(notice.Id, NoticeWaits.Dismissed);
        Delete(notice);
        var windows = notice.Origin == NoticeOrigin.Windows && notice.InstanceKey.StartsWith("windows:", StringComparison.Ordinal) ? _windows.RemoveAsync(notice.InstanceKey) : null;
        return (NoticeProtocol.Reply(NoticeResults.Accepted, null, eventId), windows);
    }

    private sealed record Waiter(TaskCompletionSource<NoticeMessage> Result, DispatcherTimer Timer);
    private readonly Dictionary<string, Waiter> _waits = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Notice, TaskCompletionSource<NoticeMessage> Wait)> _agentWaits = new(StringComparer.Ordinal);

    private TaskCompletionSource<NoticeMessage> BeginWait(Notice notice, TimeSpan? wait = null)
    {
        if (_waits.Remove(notice.Id, out var before)) Tell(before, NoticeWaits.Replaced, null);
        var result = new TaskCompletionSource<NoticeMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var interval = wait ?? notice.Timeout ?? AttentionCoordinator.PersistentLimit;
        var timer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = interval > TimeSpan.Zero ? interval : TimeSpan.FromMilliseconds(1) };
        string id = notice.Id;
        timer.Tick += (_, _) => Expire(id);
        timer.Start();
        _waits[id] = new Waiter(result, timer);
        return result;
    }

    private void Expire(string id) => EndWait(id, NoticeWaits.Expired);

    private static void Tell(Waiter waiter, string result, string? key, List<NoticeAnswer>? answers = null)
    {
        waiter.Timer.Stop();
        waiter.Result.TrySetResult(new NoticeMessage { Type = NoticeTypes.Result, Result = result, ActionKey = key, Answers = answers });
    }

    public const string AnswerKey = "answer";

    public bool Answer(Notice notice, List<NoticeAnswer> answers)
    {
        Hub.MarkViewed(notice.Id);
        if (!_waits.Remove(notice.Id, out var waiter)) return false;
        Tell(waiter, NoticeWaits.Action, AnswerKey, answers);
        Hub.Answered(notice.Id);
        Withdraw(notice.Id);
        Answered?.Invoke(notice, AnswerKey);
        return true;
    }

    public Func<NoticeMessage, Task<NoticeMessage>>? AgentReport { get; set; }
    public Func<string, string, string?>? AgentSessionIcon { get; set; }

    public string? AgentIcon(string harness, string session) => AgentSessionIcon is { } icon ? icon(harness, session) : AgentIcons.Ref(harness);

    public string? AgentNoticeIcon(string? replaceKey)
        => (AgentKeys.Ask(replaceKey) ?? AgentKeys.Done(replaceKey) ?? AgentKeys.Started(replaceKey)) is var (harness, session) ? AgentIcon(harness, session) : null;

    public event Action<Notice, string?>? Answered;
    public event Action<Notice>? Abandoned;

    public void CloseAsk(string key)
    {
        foreach (var notice in Hub.Notices.Where(notice => notice.ReplaceKey == key && notice.SourcePresent && notice.Timing is null).ToList())
        {
            EndWait(notice.Id, NoticeWaits.Dismissed);
            Hub.SourceRemoved(notice.InstanceKey);
            Withdraw(notice.Id);
        }
    }

    public bool Awaits(Notice notice) => _waits.ContainsKey(notice.Id);

    private void EndWait(string id, string result, string? key = null)
    {
        if (!_waits.Remove(id, out var waiter)) return;
        Tell(waiter, result, key);
        Hub.Answered(id);
        Withdraw(id);
    }

    private void Abandon(string id, TaskCompletionSource<NoticeMessage> wait)
    {
        if (_disposed || !_waits.TryGetValue(id, out var waiter) || waiter.Result != wait) return;
        EndWait(id, NoticeWaits.Dismissed);
        if (Hub.Find(id) is { } notice) Abandoned?.Invoke(notice);
    }

    private void EndWaits()
    {
        foreach (var id in _waits.Keys.ToList()) EndWait(id, NoticeWaits.Dismissed);
    }

    public IReadOnlyList<NoticeAction> Buttons(Notice notice)
        => [.. notice.Actions.Where(action => action.Key != "default" && (action.Kind != NoticeActionKind.Reply || (notice.Capabilities & NoticeCapabilities.Actions) != 0
            || AgendaReminders.Owns(notice)))];

    public async Task<bool> RunAsync(Notice notice, NoticeAction action)
    {
        Hub.MarkViewed(notice.Id);
        bool done;
        switch (action.Kind)
        {
            case NoticeActionKind.Copy: done = Copy(action.Value ?? ""); break;
            case NoticeActionKind.Open: done = await OpenTargetAsync(action.Value ?? ""); break;
            default:
                if (_waits.ContainsKey(notice.Id)) { EndWait(notice.Id, NoticeWaits.Action, action.Key); Answered?.Invoke(notice, action.Key); return true; }
                if (AgendaReminders.Owns(notice)) return _app.MainPanel?.AgendaReminderAction(notice, action.Key) == true;
                return Invoke(notice, action.Key);
        }
        if (!done) return false;
        if (_waits.ContainsKey(notice.Id)) EndWait(notice.Id, NoticeWaits.Action, action.Key); else Withdraw(notice.Id);
        return true;
    }

    internal static bool Copy(string text)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try { System.Windows.Clipboard.SetDataObject(new System.Windows.DataObject(System.Windows.DataFormats.UnicodeText, text), true); return true; }
            catch (System.Runtime.InteropServices.ExternalException) { Thread.Sleep(30); }
        }
        return false;
    }

    private async Task<bool> OpenTargetAsync(string target)
    {
        if (target.StartsWith(NoticeIntake.AppTarget, StringComparison.OrdinalIgnoreCase)) return await _windows.LaunchAsync(target[NoticeIntake.AppTarget.Length..], null);
        try
        {
            bool web = Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
            System.Diagnostics.ProcessStartInfo start;
            if (web || Directory.Exists(target)) start = new(target) { UseShellExecute = true };
            else if (!File.Exists(target)) return false;
            else if (NoticeIntake.Runs(target)) start = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "/select,\"" + target + "\"") { UseShellExecute = false };
            else start = new(target) { UseShellExecute = true };
            using var process = System.Diagnostics.Process.Start(start);
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException or UnauthorizedAccessException) { Log(ex); return false; }
    }

    public NoticeOutcome Post(NoticeInput input)
    {
        if (input.Origin != NoticeOrigin.Internal || !input.AppKey.StartsWith(NoticeKeys.InternalPrefix, StringComparison.Ordinal)) throw new ArgumentException("Not a notice of EdgeBar's own.", nameof(input));
        return _enabled ? Receive(input) : new(NoticeReceipt.Filtered, null, false, "notices-off");
    }

    private static NoticeMessage Reply(NoticeOutcome outcome, string? eventId) => NoticeProtocol.Reply(outcome.Receipt switch
    {
        NoticeReceipt.Accepted => NoticeResults.Accepted, NoticeReceipt.Updated => NoticeResults.Updated,
        NoticeReceipt.Duplicate => NoticeResults.Duplicate, _ => NoticeResults.Filtered
    }, outcome.Reason, eventId);

    private string StatusLine() => $"Windows: {WindowsState}{(WindowsFailure.Length > 0 ? " (" + WindowsFailure + ")" : "")}; WSL: {string.Join(", ", WslStates.Select(pair => pair.Key + " " + pair.Value.State))}" + (Quiet ? "; held back" : "");

    private void FromAgent(string distro, NoticeMessage message)
    {
        if (_disposed) return;
        if (NoticeIntake.RefusalFromAgent(message, _enabled, Settings.NoticeWslDistros.Contains(distro, StringComparer.OrdinalIgnoreCase)) is { } refusal)
        {
            if (NoticeIntake.AnswersFromAgent(message)) _wsl.Send(distro, NoticeProtocol.Reply(NoticeResults.Rejected, refusal, message.EventId));
            return;
        }
        bool server = _wsl.States.TryGetValue(distro, out var state) && state.State == WslAgentState.Server;
        switch (message.Type)
        {
            case NoticeTypes.Notify:
            {
                if (!Admit("wsl:" + distro))
                {
                    if (message.Origin == "cli" && message.EventId is { } refused) _wsl.Send(distro, NoticeProtocol.Reply(NoticeResults.Rejected, "rate-limited", refused));
                    break;
                }
                var (input, agentWait) = AgentAsks.FromAgent(message, distro, server, Settings, AgentNoticeIcon);
                var outcome = Receive(input);
                if (message.Origin == "cli" && message.EventId is { } id)
                {
                    var reply = Reply(outcome, id);
                    if (input.Awaited && outcome is { Notice: { } notice, Receipt: NoticeReceipt.Accepted or NoticeReceipt.Updated })
                    {
                        reply.Waiting = true;
                        var wait = WaitAsPlanned(notice, agentWait);
                        string key = distro + "\n" + id;
                        _agentWaits[key] = (notice.Id, wait);
                        _ = wait.Task.ContinueWith(done => _dispatcher.BeginInvoke(() =>
                        {
                            if (_agentWaits.TryGetValue(key, out var kept) && kept.Wait == wait) _agentWaits.Remove(key);
                            if (_disposed || !done.IsCompletedSuccessfully) return;
                            var result = done.Result;
                            result.EventId = id;
                            _wsl.Send(distro, result);
                        }), TaskScheduler.Default);
                    }
                    _wsl.Send(distro, reply);
                }
                break;
            }
            case NoticeTypes.Agent:
            {
                var reported = NoticeIntake.DispatchAgentReport(message, distro, AgentReport is not null && Admit("agent:wsl:" + distro), AgentReport);
                if (message.Origin == "cli" && message.EventId is { } reportId)
                    _ = reported.ContinueWith(done => _dispatcher.BeginInvoke(() =>
                    {
                        if (_disposed) return;
                        _wsl.Send(distro, done.IsCompletedSuccessfully ? done.Result : NoticeProtocol.Reply(NoticeResults.Rejected, "internal-error", reportId));
                    }), TaskScheduler.Default);
                break;
            }
            case NoticeTypes.List when message.EventId is { } listed:
                _wsl.Send(distro, Admit("wsl:" + distro) ? ListReply(message) : NoticeProtocol.Reply(NoticeResults.Rejected, "rate-limited", listed));
                break;
            case NoticeTypes.Remove when message.EventId is { } removing:
            {
                if (!Admit("wsl:" + distro)) { _wsl.Send(distro, NoticeProtocol.Reply(NoticeResults.Rejected, "rate-limited", removing)); break; }
                var (reply, windows) = Remove(NoticeIntake.FromAgent(message, distro, server), removing);
                if (windows is null) { _wsl.Send(distro, reply); break; }
                _ = windows.ContinueWith(done => _dispatcher.BeginInvoke(() =>
                {
                    if (!done.IsCompletedSuccessfully || !done.Result) reply.Detail = WindowsKept;
                    if (!_disposed) _wsl.Send(distro, reply);
                }), TaskScheduler.Default);
                break;
            }
            case NoticeTypes.Close when message.Origin == "cli" && message.EventId is { } gone:
                if (_agentWaits.TryGetValue(distro + "\n" + gone, out var waiting)) Abandon(waiting.Notice, waiting.Wait);
                break;
            case NoticeTypes.Close when message.NativeId is { } native:
                Hub.SourceRemoved($"wsl:{distro}:{message.Session ?? ""}:{native}");
                break;
        }
    }

    private bool Admit(string link)
    {
        var now = DateTimeOffset.UtcNow;
        if (!_intake.TryGetValue(link, out var times)) _intake[link] = times = new Queue<DateTimeOffset>();
        while (times.Count > 0 && now - times.Peek() >= IntakeWindow) times.Dequeue();
        if (times.Count >= IntakeLimit) return false;
        times.Enqueue(now);
        return true;
    }

    private void Apply(IReadOnlyList<AttentionChange> changes)
    {
        foreach (var change in changes)
        {
            var panel = _app.Panels.FirstOrDefault(d => d.NoticeLane == change.Lane);
            if (panel is null) continue;
            if (change.Ended is { } ended) panel.AttentionEnded(ended);
            if (change.Started is { } started) { panel.AttentionStarted(started); if (!started.Persistent) PlayOnce(started); }
            if (change.Updated is { } updated) panel.AttentionUpdated(updated);
        }
        SyncLoop();
        Schedule();
    }

    private void PlayOnce(AttentionItem item)
    {
        if (NoticeSounds.For(item) is not { Length: > 0 } sound) return;
        if (_soundPace.Admit(item.Key + ":" + item.Level, Sounds.Looping, DateTimeOffset.UtcNow)) Sounds.Once(sound);
    }

    private void SyncLoop()
    {
        string? loop = null;
        if (!_disposed)
            foreach (var panel in _app.Panels)
                if (Attention.Current(panel.NoticeLane) is { Persistent: true } item && NoticeSounds.For(item) is { Length: > 0 } sound) { loop = sound; break; }
        Sounds.Loop(loop);
    }

    private void Schedule()
    {
        var now = DateTimeOffset.UtcNow;
        var next = Attention.NextDeadline(now);
        if (next == _attentionAt && _attentionTimer.IsEnabled) return;
        _attentionTimer.Stop(); _attentionAt = next;
        if (next is not { } at) return;
        var wait = at - now;
        _attentionTimer.Interval = wait > TimeSpan.FromMilliseconds(1) ? wait : TimeSpan.FromMilliseconds(1);
        _attentionTimer.Start();
    }

    public bool TryTrack(MainWindow panel)
    {
        var style = Settings.NoticeStyles.For(NoticeLevel.Plain);
        var changes = Attention.Submit(new AttentionItem { Lane = panel.NoticeLane, Kind = AttentionKind.Track, Key = "track", Duration = TimeSpan.FromSeconds(style.Seconds), Level = NoticeLevel.Plain, Style = style }, DateTimeOffset.UtcNow);
        Apply(changes);
        return Attention.Current(panel.NoticeLane) is { Kind: AttentionKind.Track };
    }
    public void Withdraw(string key) => Apply(Attention.Withdraw(key, DateTimeOffset.UtcNow));

    internal bool IsPending(string noticeId)
        => _app.Panels.Any(panel => Attention.Current(panel.NoticeLane)?.Key == noticeId
            || Attention.Queued(panel.NoticeLane).Any(item => item.Key == noticeId));

    public void Playing(MainWindow panel, TimeSpan length)
    {
        var now = DateTimeOffset.UtcNow;
        Attention.Playing(panel.NoticeLane, now + length, now);
        Schedule();
    }
    public void Hold(MainWindow panel, bool held) => Apply(Attention.Hold(panel.NoticeLane, held, DateTimeOffset.UtcNow));
    public void PanelExpanded(MainWindow panel, bool expanded) => Apply(Attention.SetBusy(panel.NoticeLane, expanded, DateTimeOffset.UtcNow));
    public void PanelLeaving(MainWindow panel, bool leaving) => Attention.SetLeaving(panel.NoticeLane, leaving);
    public void PanelRetired(MainWindow panel) { Attention.RemoveLane(panel.NoticeLane); SyncLoop(); Schedule(); }
    public void PanelHidden(MainWindow panel)
    {
        string lane = panel.NoticeLane;
        Apply(Attention.Remove(item => item.Lane == lane && item.IsNotice, DateTimeOffset.UtcNow));
        if (Attention.Current(lane) is not null) Apply(Attention.Dismiss(lane, DateTimeOffset.UtcNow));
    }

    private bool CanShow(AttentionItem item)
    {
        if (!item.IsNotice) return true;
        if (!_enabled) return false;
        if (item.Payload is Notice notice && Hub.Find(notice.Id) is null) return false;
        return _app.Panels.FirstOrDefault(d => d.NoticeLane == item.Lane) is { CanShowNotices: true, ShowsNewNotices: true };
    }

    private void DropMissing()
    {
        var now = DateTimeOffset.UtcNow;
        bool Missing(AttentionItem item) => item.Payload is Notice notice && (Hub.Find(notice.Id) is null || item.Persistent && Level(notice, now) != NoticeLevel.Persistent);
        foreach (var panel in _app.Panels)
            if (Attention.Current(panel.NoticeLane) is { } current && Missing(current) || Attention.Queued(panel.NoticeLane).Any(Missing))
            {
                Apply(Attention.Remove(Missing, DateTimeOffset.UtcNow));
                return;
            }
    }

    public void Dismiss(MainWindow panel, bool reportToSource)
    {
        var now = DateTimeOffset.UtcNow;
        var current = Attention.Current(panel.NoticeLane);
        if (current is { IsNotice: true }) Apply(Attention.Withdraw(current.Key, now)); else Apply(Attention.Dismiss(panel.NoticeLane, now));
        if (reportToSource && current?.Payload is Notice notice) { ReportDismissed(notice); EndWait(notice.Id, NoticeWaits.Dismissed); }
    }

    public void Skip(MainWindow panel) => Apply(Attention.Dismiss(panel.NoticeLane, DateTimeOffset.UtcNow));

    private void ReportDismissed(Notice notice)
    {
        if ((notice.Capabilities & NoticeCapabilities.ReportDismissal) == 0 || notice.Distro is not { } distro) return;
        if (NoticeProtocol.ToAgent(NoticeTypes.Dismissed, notice.InstanceKey) is { } message) _wsl.Send(distro, message);
    }

    public bool CanOpen(Notice notice) => notice.Origin == NoticeOrigin.Windows && (notice.Capabilities & NoticeCapabilities.OpenApp) != 0
        || notice.Actions.Any(action => action.Key == "default") && (notice.Capabilities & NoticeCapabilities.Actions) != 0;

    public async Task<bool> OpenAsync(Notice notice)
    {
        try { return await OpenCoreAsync(notice); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Log(ex); return false; }
    }

    private async Task<bool> OpenCoreAsync(Notice notice)
    {
        Hub.MarkViewed(notice.Id);
        if (notice.Origin == NoticeOrigin.Windows)
        {
            if (notice.AppId.Length == 0) return false;
            uint? id = ToastActivation.NotificationId(notice.InstanceKey, notice.AppId);
            WindowsNoticeSource.Replay? replay = id is not null || notice.Launch is not null ? new WindowsNoticeSource.Replay(id, notice.Launch) : null;
            return await _windows.LaunchAsync(notice.AppId, replay);
        }
        if (notice.Actions.Any(action => action.Key == "default")) return Invoke(notice, "default");
        return false;
    }

    public bool Invoke(Notice notice, string key)
    {
        if ((notice.Capabilities & NoticeCapabilities.Actions) == 0 || notice.Distro is not { } distro
            || NoticeProtocol.ToAgent(NoticeTypes.Action, notice.InstanceKey, key) is not { } message) return false;
        _wsl.Send(distro, message);
        Hub.SourceRemoved(notice.InstanceKey);
        Withdraw(notice.Id);
        return true;
    }

    public void Delete(Notice notice) { Withdraw(notice.Id); Hub.Delete(notice.Id); }
    public void Delete(IReadOnlyCollection<Notice> notices)
    {
        foreach (var notice in notices) Withdraw(notice.Id);
        Hub.Delete(notices.Select(notice => notice.Id).ToList());
    }
    public void Clear()
    {
        Apply(Attention.Remove(item => item.IsNotice, DateTimeOffset.UtcNow));
        Hub.Clear();
    }

    public enum WindowsSyncStatus { Done, Off, NoAccess, Failed }

    public async Task<(WindowsSyncStatus Status, int Removed, int Added)> SyncWindowsAsync()
    {
        bool On() => _enabled && !_disposed;
        if (!On()) return (WindowsSyncStatus.Off, 0, 0);
        IReadOnlyList<NoticeInput>? present;
        try { present = await _windows.ReadCenterAsync(); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or TimeoutException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException)
        {
            Log(ex);
            return (WindowsSyncStatus.Failed, 0, 0);
        }
        if (present is null) return (WindowsSyncStatus.NoAccess, 0, 0);
        if (!On()) return (WindowsSyncStatus.Off, 0, 0);
        var sorted = present.Select(input => NoticeTimeSources.Classify(input, TimeZoneInfo.Local)).ToList();
        var (removed, added) = Hub.SyncWindows(sorted, DateTimeOffset.UtcNow);
        foreach (var id in removed) Withdraw(id);
        return (WindowsSyncStatus.Done, removed.Count, added);
    }

    public void SendTest(NoticeLevel level, NoticeAlign? align = null)
    {
        bool plain = level == NoticeLevel.Plain;
        Receive(new NoticeInput
        {
            Origin = NoticeOrigin.Test, AppKey = TestAppKey, AppName = "EdgeBar", InstanceKey = "test:" + Guid.NewGuid().ToString("N"),
            Title = plain ? Loc.S("noticecenter.subtle_notice") : Loc.S("noticecenter.notice_test"),
            Body = plain
                ? Loc.S("noticecenter.track_changes_clipboard_quota_and_batter")
                : Loc.S("noticecenter.notices_show_on_the_island_rest"),
            Category = NoticeCategory.Info, Level = level, Align = align
        });
    }

    private readonly Dictionary<string, NoticeShow> _lookSamples = new(StringComparer.Ordinal);

    public void SendLookSample(string appName, string? iconRef, string title, NoticeLevel level, NoticeStyle look)
    {
        if (_disposed) return;
        var input = new NoticeInput
        {
            Origin = NoticeOrigin.Test, AppKey = TestAppKey, AppName = appName, InstanceKey = "test:" + Guid.NewGuid().ToString("N"), IconRef = iconRef,
            Title = title, Body = Loc.S("noticecenter.this_is_an_example_notice"), Category = NoticeCategory.Info, Level = level, Transient = true
        };
        _lookSamples[input.InstanceKey] = new NoticeShow(level, look.Copy(), TimeSpan.FromSeconds(Settings.NoticeStaySeconds));
        if (Receive(input).Notice is null) _lookSamples.Remove(input.InstanceKey);
    }

    private readonly Dictionary<string, AgentMomentLook> _samples = new(StringComparer.Ordinal);

    public void SendAgentSample(AgentStyle style, AgentMoment moment, AgentHarness? tool)
    {
        var look = style.Of(moment).Copy();
        if (look.Show == AgentShow.None || _disposed) return;
        string harness = tool?.Id ?? "claude", name = tool?.Name ?? "Claude Code", session = "sample-" + Guid.NewGuid().ToString("N");
        string key = moment switch
        {
            AgentMoment.Start => AgentKeys.Start(harness, session), AgentMoment.Done => AgentKeysWire.Done(harness, session), _ => AgentKeys.For(harness, session)
        };
        string project = Loc.S("noticecenter.sample_project");
        var input = new NoticeInput
        {
            Origin = NoticeOrigin.Test, AppKey = TestAppKey, AppName = name, InstanceKey = "test:" + session, ReplaceKey = key, IconRef = AgentIcons.ForNotice(key),
            Context = project, Transient = true
        };
        input = moment switch
        {
            AgentMoment.Start => input with
            {
                Title = Loc.S("noticecenter.working_on_a_prompt"), Category = NoticeCategory.Info,
                Body = Loc.S("noticecenter.fix_the_form_checks_on_the")
            },
            AgentMoment.Done => input with
            {
                Title = Loc.S("common.done_2"), Category = NoticeCategory.Success,
                Body = Loc.S("noticecenter.fixed_the_form_checks_on_the")
            },
            AgentMoment.Approval => input with
            {
                Title = Loc.S("noticecenter.wants_to_run_a_command"), Category = NoticeCategory.Warning, Code = "npm test",
                Awaited = true, Capabilities = NoticeCapabilities.Actions,
                Actions = [new("allow", Loc.S("noticecenter.allow"), Primary: true), new("deny", Loc.S("noticecenter.deny"))]
            },
            _ => input with
            {
                Title = Loc.S("noticecenter.needs_your_choice"), Category = NoticeCategory.Info,
                Body = Loc.S("noticecenter.what_should_come_next"), Awaited = true, Capabilities = NoticeCapabilities.Actions,
                Questions =
                [
                    new NoticeQuestion
                    {
                        Id = "0", Question = Loc.S("noticecenter.what_should_come_next"), AllowOther = true,
                        Options =
                        [
                            new NoticeOption { Key = "0", Label = Loc.S("noticecenter.write_the_tests") },
                            new NoticeOption { Key = "1", Label = Loc.S("noticecenter.fix_the_warnings") },
                            new NoticeOption { Key = "2", Label = Loc.S("noticecenter.update_the_docs") }
                        ]
                    }
                ]
            }
        };
        _samples[input.InstanceKey] = look;
        var outcome = Receive(input);
        if (outcome.Notice is not { } notice) { _samples.Remove(input.InstanceKey); return; }
        if (input.Awaited) BeginWait(notice, Show(notice, DateTimeOffset.UtcNow) is { Level: not NoticeLevel.Silent } shown ? shown.OnIsland : null);
    }

    internal void MarkAgentSeen(string harness) => _app.MarkAgentSeen(harness);

    public void PostAgentPrompt(string harness, string session, string name, string project, string prompt, bool first)
    {
        if (!_enabled || _disposed || Settings.AgentStyleFor(harness).Start.Show == AgentShow.None) return;
        string key = AgentKeys.Start(harness, session), app = NoticeKeys.Cli(null, name);
        if (Hub.Notices.FirstOrDefault(notice => notice.AppKey == app && notice.ReplaceKey == key) is { } earlier) Delete(earlier);
        Receive(new NoticeInput
        {
            Origin = NoticeOrigin.Cli, AppKey = app, AppName = name, InstanceKey = "cli::" + name + ":" + key, ReplaceKey = key, IconRef = AgentIcon(harness, session),
            Title = first ? Loc.S("noticecenter.session_started") : Loc.S("noticecenter.working_on_a_prompt"), Body = prompt, Context = project, Category = NoticeCategory.Info
        });
    }

    private void ScheduleDue()
    {
        var next = _enabled && !_disposed ? Hub.NextDue() : null;
        if (next is not { } at) { _timeDue.Stop(); _dueFor = null; return; }
        if (_timeDue.IsEnabled && _dueFor == at) return;
        _dueFor = at;
        var wait = at - DateTimeOffset.UtcNow;
        _timeDue.Interval = wait < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : wait > DueRecheck ? DueRecheck : wait;
        _timeDue.Start();
    }

    private void FireDue()
    {
        _timeDue.Stop(); _dueFor = null;
        if (!_enabled) return;
        foreach (var notice in Hub.FireDue(DateTimeOffset.UtcNow)) Present(notice, refresh: false);
        ScheduleDue();
    }

    private void ClockMoved(object? sender, EventArgs e) => _dispatcher.BeginInvoke(() =>
    {
        if (_disposed) return;
        TimeZoneInfo.ClearCachedData();
        _dueFor = null; _timeDue.Stop(); ScheduleDue();
        Epoch++;
        Changed?.Invoke();
    });
    private void PowerChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e) { if (e.Mode == Microsoft.Win32.PowerModes.Resume) ClockMoved(sender, e); }

    public event Action LiveTick
    {
        add { _live += value; UpdateLive(); }
        remove { _live -= value; UpdateLive(); }
    }

    private void UpdateLive()
    {
        if (_live is null || _disposed) { _liveTick.Stop(); return; }
        if (_liveTick.IsEnabled) return;
        _liveTick.Interval = ToNextSecond();
        _liveTick.Start();
    }

    private void LiveStep()
    {
        if (_live is null) { _liveTick.Stop(); return; }
        _liveTick.Interval = ToNextSecond();
        _live.Invoke();
    }

    private static TimeSpan ToNextSecond() => TimeSpan.FromMilliseconds(1000 - DateTimeOffset.UtcNow.Millisecond + 5);

    public IReadOnlyList<NoticeAction> TimeActions(Notice notice) => NoticeClock.Actions(notice.Timing, DateTimeOffset.UtcNow);

    public void TimeAction(Notice notice, string key)
    {
        var now = DateTimeOffset.UtcNow;
        Hub.MarkViewed(notice.Id);
        switch (key)
        {
            case NoticeClock.StopAction or NoticeClock.CancelAction:
                if (Hub.StopTimer(notice.Id, now)) RefreshShown(notice);
                break;
            case NoticeClock.SnoozeAction:
                if (Hub.Snooze(notice.Id, NoticeClock.Snooze, now)) Withdraw(notice.Id);
                break;
        }
    }

    public bool Paused => Settings.NoticesPausedUntil is { } until && until > DateTimeOffset.UtcNow;

    public void Pause(TimeSpan? duration)
    {
        _app.Settings.NoticesPausedUntil = duration is { } span ? DateTimeOffset.UtcNow + span : null;
        _app.QueueSave();
        UpdateQuiet();
        Changed?.Invoke();
    }

    public void UpdateQuiet()
    {
        if (!_enabled) return;
        if (Settings.NoticesPausedUntil is { } until && until <= DateTimeOffset.UtcNow) { _app.Settings.NoticesPausedUntil = null; _app.QueueSave(); }
        _quiet.Recheck();
        bool quiet = _quiet.Locked || Paused || Settings.NoticeRespectFocus && (_quiet.FocusActive || NoticeQuiet.PresentationOrQuietTime());
        _windows.SetQuiet(_quiet.Locked || Paused);
        if (quiet) { if (!_quietCheck.IsEnabled) _quietCheck.Start(); } else _quietCheck.Stop();
        if (quiet == Quiet) return;
        Quiet = quiet;
        if (quiet) { EndResume(); Apply(Attention.SetSuppressed(true, DateTimeOffset.UtcNow, out _)); }
        else if (_windows.State is NoticeSourceState.Polling or NoticeSourceState.EventLog)
        {
            _resuming = true;
            _resumeLimit.Stop(); _resumeLimit.Start();
            _resumeReading = _windows.Refresh();
        }
        else Resume();
        Changed?.Invoke();
    }

    private void FinishResume(int covers)
    {
        if (!_resuming || covers < _resumeReading) return;
        EndResume();
        if (_enabled && !Quiet) Resume();
    }

    private void EndResume() { _resuming = false; _resumeLimit.Stop(); }

    private void Resume()
    {
        var now = DateTimeOffset.UtcNow;
        Apply(Attention.SetSuppressed(false, now, out int arrived));
        if (arrived <= 0) return;
        foreach (var lane in Lanes())
            Apply(Attention.Submit(new AttentionItem
            {
                Lane = lane, Kind = AttentionKind.Summary, Key = "summary:" + now.Ticks, Payload = arrived, Level = NoticeLevel.Glow,
                Style = Settings.NoticeStyles.Flash, Duration = TimeSpan.FromSeconds(Settings.NoticeStyles.Flash.Seconds)
            }, now));
    }

    public static void Log(Exception error) => Write($"{error.GetType().FullName} 0x{error.HResult:X8}\n{error.StackTrace}\n\n");

    private static void Log(string line) => Write(line + "\n");

    private void LogDropped()
    {
        int count = _droppedPending;
        _droppedPending = 0; _droppedLogged = DateTimeOffset.UtcNow;
        _ = Task.Run(() => Log($"Dropped {count} reminders or stopwatches beyond {NoticeHub.MaxPending} (C-M3)."));
    }

    private static readonly object LogGate = new();
    private static void Write(string entry)
    {
        lock (LogGate)
        try
        {
            var path = Path.Combine(DataHome.Root, "notices.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024) File.Move(path, path + ".old", true);
            File.AppendAllText(path, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] {ApplicationVersion.Current} {entry}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static string HistoryFolder(AppSettings settings) => NoticeStorage.Folder;

    private void UseHistoryFolder(AppSettings settings)
    {
        string folder = HistoryFolder(settings);
        bool keep = settings.NoticeHistory, kept = _keepHistory;
        bool oldTrusted = _folderTrust is null or NoticeStorage.FolderTrust.Trusted;
        _keepHistory = keep;
        var old = _history;
        bool? loaded = _historyLoaded ? true : !_loadingHistory && HistoryState == NoticeHistoryState.Empty ? false : null;
        var steps = NoticeHistoryPlan.For(old?.DirectoryPath, folder, kept, keep, loaded);
        if (old is null || !NoticeHistoryPlan.SameFolder(old.DirectoryPath, folder))
        {
            _history = new NoticeHistory(folder, new NoticeProtection());
            SetLoaded(false); HistoryState = NoticeHistoryState.Empty;
            _folderTrust = null; _moveFrom = null;
        }
        else if (keep && !kept && _folderTrust is null) SetLoaded(false);
        UseIconFolder();
        foreach (var step in steps)
            switch (step)
            {
                case NoticeHistoryStep.DeleteOld when steps.Contains(NoticeHistoryStep.Save): _retired = old; break;
                case NoticeHistoryStep.DeleteOld when oldTrusted: DeleteFiles(old!); break;
                case NoticeHistoryStep.MoveOld when oldTrusted: _moveFrom = old!.DirectoryPath; break;
                case NoticeHistoryStep.Save when !steps.Contains(NoticeHistoryStep.Load): QueueSave(); break;
            }
        if (!keep && _retired is { } retired) { _retired = null; DeleteFiles(retired); }
    }

    private void UseIconFolder()
        => Icons.Folder = _keepHistory && _folderTrust == NoticeStorage.FolderTrust.Trusted && _history is { } history ? history.DirectoryPath : "";

    private void DeleteFiles(NoticeHistory history) => Remove(() => { history.Delete(); NoticeIcons.DeleteStored(history.DirectoryPath); });

    private void Remove(Action work)
    {
        if (_disposed) { work(); return; }
        _deleting = _deleting.ContinueWith(_ => { try { work(); } catch (Exception ex) { Log(ex); } }, TaskScheduler.Default);
    }

    private void SetLoaded(bool loaded) { _historyLoaded = loaded; Hub.TrackRemovals = !loaded; }

    private void LoadHistory()
    {
        if (_historyLoaded || _loadingHistory || _history is not { } history) return;
        if (!Settings.NoticeHistory) { Remove(history.Delete); SetLoaded(true); HistoryState = NoticeHistoryState.Empty; return; }
        if (_folderTrust is { } trust && trust is not (NoticeStorage.FolderTrust.Trusted or NoticeStorage.FolderTrust.Unreachable)) { HistoryState = NoticeHistoryState.Refused; return; }
        _loadingHistory = true;
        var moveFrom = _moveFrom;
        _ = LoadHistoryAsync(history, true, moveFrom, check: _folderTrust != NoticeStorage.FolderTrust.Trusted);
    }

    private async Task LoadHistoryAsync(NoticeHistory history, bool moveLegacy, string? moveFrom, bool check)
    {
        (NoticeStorage.FolderTrust Trust, NoticeHistoryState State, List<Notice> Notices, List<NoticeKnownApp> Apps, List<AgentSession> Agents) read;
        bool closable = false;
        try
        {
            await _deleting;
            bool apart = DataHome.KeptApart(DataPart.Notices);
            string chosen = DataHome.Folder(DataPart.Notices);
            read = await Task.Run(() =>
            {
                if (apart && !Directory.Exists(chosen)) return (NoticeStorage.FolderTrust.Unreachable, NoticeHistoryState.Unavailable, new List<Notice>(), new List<NoticeKnownApp>(), new List<AgentSession>());
                var trust = check ? NoticeStorage.Prepare(history.DirectoryPath) : NoticeStorage.FolderTrust.Trusted;
                closable = trust == NoticeStorage.FolderTrust.Shared && NoticeStorage.Closable(history.DirectoryPath);
                if (trust != NoticeStorage.FolderTrust.Trusted) return (trust, NoticeHistoryState.Refused, new List<Notice>(), new List<NoticeKnownApp>(), new List<AgentSession>());
                if (moveFrom is not null) NoticeStorage.Move(moveFrom, history.DirectoryPath);
                if (moveLegacy) NoticeStorage.MoveLegacy(history.DirectoryPath);
                var state = history.Load(out var notices, out var apps, out var agents);
                return (trust, state, notices, apps, agents);
            });
        }
        finally { _loadingHistory = false; }
        if (_disposed) return;
        if (_history != history) { if (_enabled) LoadHistory(); return; }
        _folderTrust = read.Trust == NoticeStorage.FolderTrust.Unreachable ? null : read.Trust;
        HistoryClosable = closable;
        UseIconFolder();
        if (read.Trust == NoticeStorage.FolderTrust.Trusted && _moveFrom == moveFrom) _moveFrom = null;
        HistoryState = read.Trust == NoticeStorage.FolderTrust.Unreachable ? NoticeHistoryState.Unavailable : read.State;
        if (read.State is NoticeHistoryState.Loaded or NoticeHistoryState.Empty)
        {
            bool arrived = Hub.Notices.Count > 0;
            if (read.State == NoticeHistoryState.Loaded)
            {
                foreach (var kept in read.Notices) kept.IconRef ??= AgentIcons.ForNotice(kept.ReplaceKey);
                Hub.Load(read.Notices, read.Apps, DateTimeOffset.UtcNow);
                LoadedAgents = read.Agents;
                AgentsLoaded?.Invoke(read.Agents);
            }
            SetLoaded(true);
            if (arrived || _retired is not null) QueueSave();
        }
        Changed?.Invoke();
    }

    public void RetryHistory() { if (_enabled && HistoryState is NoticeHistoryState.Unavailable or NoticeHistoryState.Denied) LoadHistory(); }

    public NoticeStorage.FolderTrust? HistoryRefusal => _folderTrust is { } trust && trust != NoticeStorage.FolderTrust.Trusted ? trust : null;

    public bool HistoryClosable { get; private set; }

    public async Task CloseHistoryFolderAsync()
    {
        if (_history is not { } history || _folderTrust != NoticeStorage.FolderTrust.Shared || !HistoryClosable) return;
        await Task.Run(() => NoticeStorage.Close(history.DirectoryPath));
        if (_disposed || _history != history) return;
        _folderTrust = null; HistoryState = NoticeHistoryState.Empty;
        UseIconFolder();
        if (_enabled) LoadHistory();
        Changed?.Invoke();
    }

    public void ResetHistory()
    {
        if (_folderTrust != NoticeStorage.FolderTrust.Trusted || _loadingHistory) return;
        if (_history is { } history) Remove(history.Delete);
        HistoryState = NoticeHistoryState.Empty;
        SetLoaded(true);
        QueueSave();
        Changed?.Invoke();
    }

    public Func<IReadOnlyList<AgentSession>>? AgentHistory { get; set; }
    public List<AgentSession>? LoadedAgents { get; private set; }
    public event Action<List<AgentSession>>? AgentsLoaded;
    public void AgentsChanged() => QueueSave(minor: true);

    private bool CanSave => Settings.NoticeHistory && _history is not null && _historyLoaded && !_loadingHistory && _folderTrust == NoticeStorage.FolderTrust.Trusted;

    private void QueueSave(bool minor = false)
    {
        if (_disposed || !CanSave) return;
        var wait = minor ? MinorSaveDelay : SaveDelay;
        if (_saveTimer.IsEnabled && _saveTimer.Interval <= wait) return;
        _saveTimer.Interval = wait;
        _saveTimer.Start();
    }

    private async Task SaveAsync()
    {
        if (_history is not { } history || !CanSave) return;
        if (_saving) { _savePending = true; return; }
        _saving = true;
        bool codes = Settings.CodesHidden;
        var notices = new List<Notice>(Hub.Notices.Count);
        foreach (var n in Hub.Notices)
        {
            if (n.Transient) continue;
            var sanitized = NoticeCodes.ForHistory(n, codes);
            notices.Add(ReferenceEquals(sanitized, n) ? n.Copy() : sanitized);
        }
        var apps = Hub.KnownApps.ToList();
        long order = history.NextOrder();
        bool written = false;
        var agents = AgentHistory?.Invoke() ?? [];
        bool trimAfter = HeapPages.Out && _app.CanTrimBackgroundWork;
        try
        {
            await _deleting;
            written = await Task.Run(() =>
            {
                bool saved = history.Save(notices, apps, () => _keepHistory && _history == history, order, agents);
                if (trimAfter && HeapPages.Out) HeapPages.Trim();
                return saved;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { }
        finally { _saving = false; }
        if (written) Retire(history);
        if (_savePending) { _savePending = false; QueueSave(); }
    }

    private void Retire(NoticeHistory written)
    {
        if (_retired is not { } retired || _history != written) return;
        _retired = null;
        if (!NoticeHistoryPlan.SameFolder(retired.DirectoryPath, written.DirectoryPath)) DeleteFiles(retired);
    }

    public void Flush()
    {
        if (!_saveTimer.IsEnabled && !_savePending && !_saving) return;
        _saveTimer.Stop(); _savePending = false;
        if (_history is not { } history || !CanSave) return;
        try { if (history.Save(Hub.Notices.Select(n => NoticeCodes.ForHistory(n, Settings.CodesHidden)).ToList(), Hub.KnownApps, agents: AgentHistory?.Invoke())) Retire(history); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _pipe?.Dispose(); _pipe = null;
        _windows.Dispose(); _wsl.Dispose();
        _disposed = true;
        foreach (var waiter in _waits.Values) { waiter.Timer.Stop(); waiter.Result.TrySetCanceled(); }
        _waits.Clear(); _agentWaits.Clear(); _samples.Clear(); _lookSamples.Clear();
        Flush();
        _attentionTimer.Stop(); _saveTimer.Stop(); _maintenance.Stop(); _quietCheck.Stop(); _resumeLimit.Stop(); _timeDue.Stop(); _liveTick.Stop();
        _changeTimer.Stop(); _refreshTimer.Stop();
        Sounds.Dispose();
        Microsoft.Win32.SystemEvents.TimeChanged -= ClockMoved;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= PowerChanged;
        _quiet.Dispose();
    }
}
