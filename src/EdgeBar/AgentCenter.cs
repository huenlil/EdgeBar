using System.Windows.Threading;
using EdgeBar.Core.Agents;
using EdgeBar.Core.Notices;
using EdgeBar.Protocol;

namespace EdgeBar;

internal sealed class AgentCenter
{
    private readonly AgentSessions _sessions = new();
    private readonly NoticeCenter _notices;
    private readonly DispatcherTimer _age = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly Dictionary<string, TranscriptTail> _tails = new(StringComparer.Ordinal);
    private bool _reading;
    private readonly HashSet<string> _starting = new(StringComparer.Ordinal);

    public event Action? Changed;

    public AgentCenter(NoticeCenter notices)
    {
        _notices = notices;
        notices.AgentReport = ReportAsync;
        notices.AgentSessionIcon = SessionIcon;
        notices.Answered += (notice, key) => { if (key != AgentHook.Terminal) Moved(notice); };
        notices.Abandoned += Moved;
        _age.Tick += (_, _) => { if (_sessions.Age(DateTimeOffset.UtcNow, Keep)) { DropNotices(); Changed?.Invoke(); } UpdateTimers(); CleanIcons(); };
        _watch.Tick += async (_, _) => await ReadTranscriptsAsync();
        notices.AgentHistory = () => _sessions.All;
        notices.AgentsLoaded += Restore;
        if (notices.LoadedAgents is { } kept) Restore(kept);
        Changed += notices.AgentsChanged;
    }

    private TimeSpan Keep => TimeSpan.FromHours(Math.Max(1, _notices.Settings.NoticeHistoryHours));

    private void Restore(List<AgentSession> kept)
    {
        if (!_sessions.Restore(kept, DateTimeOffset.UtcNow, Keep)) return;
        DropNotices();
        Changed?.Invoke();
        UpdateTimers();
    }

    public IReadOnlyList<AgentSession> All => _sessions.All;
    public int Count => _sessions.Count;
    public IReadOnlyList<AgentSession> Active => _sessions.Active(DateTimeOffset.UtcNow);

    private static bool Waits(AgentSession? session) => session?.State is AgentState.Approval or AgentState.Question;
    private static bool Busy(AgentSession? session) => session?.State is AgentState.Working or AgentState.Approval or AgentState.Question;

    private void Moved(Notice notice)
    {
        if (AgentKeys.Ask(notice.ReplaceKey) is var (harness, session) && _sessions.Answered(harness, session, DateTimeOffset.UtcNow)) Changed?.Invoke();
    }

    private static readonly TimeSpan IconWait = TimeSpan.FromSeconds(1);
    private readonly Dictionary<string, Task<string?>> _copying = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task> _taking = new(StringComparer.Ordinal);
    private string _cleaned = "\0";

    public string? SessionIcon(string harness, string id) => _sessions.Find(harness, id)?.Icon ?? AgentIcons.Ref(harness);

    public string? ToolIcon(string harness) => AgentIcons.Ref(harness) ?? _sessions.LastIcon(harness);

    private async Task<NoticeMessage> ReportAsync(NoticeMessage message)
    {
        string harness = (message.AppId ?? "").Trim(), id = (message.Session ?? "").Trim(), key = harness + "\u0001" + id;
        string? path = message.Icon is { Length: > 0 } named && message.HideIcon != true && AgentSessions.Parse(message.State) != AgentState.Ended ? named.Trim() : null;
        message.Icon = null;
        if (path is null && !_taking.ContainsKey(key)) return Report(message);
        var earlier = _taking.GetValueOrDefault(key) ?? Task.CompletedTask;
        var taken = new TaskCompletionSource();
        _taking[key] = taken.Task;
        try
        {
            Task<string?>? late = null;
            var copying = path is null ? null : Copy(path);
            await earlier;
            if (copying is not null)
            {
                if (await Task.WhenAny(copying, Task.Delay(IconWait)) == copying) message.Icon = await copying;
                else late = copying;
            }
            var reply = Report(message);
            if (late is not null) _ = late.ContinueWith(done => Icon(harness, id, done.Result), TaskScheduler.FromCurrentSynchronizationContext());
            return reply;
        }
        finally
        {
            taken.SetResult();
            if (_taking.GetValueOrDefault(key) == taken.Task) _taking.Remove(key);
        }
    }

    private Task<string?> Copy(string path)
    {
        if (_copying.TryGetValue(path, out var copying)) return copying;
        _copying[path] = copying = Task.Run(() => AgentIconCopies.Make(path));
        _ = copying.ContinueWith(_ => _copying.Remove(path), TaskScheduler.FromCurrentSynchronizationContext());
        return copying;
    }

    private void Icon(string harness, string id, string? copy)
    {
        if (copy is not null && _sessions.Iconed(harness, id, copy)) Changed?.Invoke();
    }

    private void CleanIcons()
    {
        if (_notices.Settings.NoticeHistory && !_notices.HistoryLoaded) return;
        var keep = _sessions.All.Select(s => s.Icon).OfType<string>().ToHashSet(StringComparer.Ordinal);
        string mark = string.Join('|', keep.Order(StringComparer.Ordinal));
        if (mark == _cleaned && _copying.Count == 0) return;
        _cleaned = mark;
        _ = Task.Run(() => AgentIconCopies.Clean(keep));
    }

    private NoticeMessage Report(NoticeMessage message)
    {
        string harness = (message.AppId ?? "").Trim(), id = (message.Session ?? "").Trim();
        var before = _sessions.Find(harness, id);
        if (_sessions.Apply(message, DateTimeOffset.UtcNow)) { DropNotices(); Changed?.Invoke(); }
        var session = _sessions.Find(harness, id);
        if (id.Length > 0 && AgentSessions.Parse(message.State) is not null) Seen(harness, message.Distro);
        bool prompted = message.Title is { Length: > 0 } && session?.State == AgentState.Working
            && !(Busy(before) && before!.Prompt == session.Prompt);
        if (session is null) _starting.Remove(harness + "\u0001" + id);
        else if (before is null && session.State == AgentState.Started) _starting.Add(session.Key);
        else if (Busy(session))
        {
            bool first = _starting.Remove(session.Key) || before is null;
            if (first || prompted) _notices.PostAgentPrompt(session.Harness, session.Id, session.Name, session.Project, prompted ? session.Prompt : "", first: first);
        }
        else if (session.State == AgentState.Done) _starting.Remove(session.Key);
        if (!Waits(session)) _notices.CloseAsk(AgentKeys.For(harness, id));
        if (session is null) _tails.Remove(harness + "\u0001" + id);
        else if (message.Title is { Length: > 0 } && session.State == AgentState.Working || !Busy(before) || !_tails.ContainsKey(session.Key)) Follow(session);
        if (session is not null && (before is null || session.State == AgentState.Done && before.State != AgentState.Done)) ReadTitle(session);
        if (session is { Turns.Count: > 0, Transcript: { Length: > 0 } } && session.Turns[^1].Prompt.Length == 0) ReadPrompt(session);
        UpdateTimers();
        return NoticeProtocol.Reply(NoticeResults.Accepted, null, message.EventId);
    }

    private readonly HashSet<string> _titling = new(StringComparer.Ordinal);

    private async void ReadTitle(AgentSession session)
    {
        if (!_titling.Add(session.Key)) return;
        string? localTranscript = IsLocalDrivePath(session.Transcript) ? session.Transcript : null;
        try
        {
            var title = await Task.Run(() => AgentTitles.Read(session.Harness, session.Id, localTranscript));
            if (_sessions.Titled(session.Harness, session.Id, title)) Changed?.Invoke();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
        finally { _titling.Remove(session.Key); }
    }

    private readonly Dictionary<string, DateTimeOffset> _promptRead = new(StringComparer.Ordinal);

    private async void ReadPrompt(AgentSession session)
    {
        if (!IsLocalDrivePath(session.Transcript)) return;
        string key = session.Key;
        var turn = session.Turns[^1].StartedAt;
        if (_promptRead.TryGetValue(key, out var read) && read == turn) return;
        _promptRead[key] = turn;
        try
        {
            var prompt = await Task.Run(() => AgentTitles.LastPromptOf(session.Transcript));
            if (_sessions.Prompted(session.Harness, session.Id, prompt)) Changed?.Invoke();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }

    private void DropNotices()
    {
        var gone = _sessions.TakeDropped().Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        if (gone.Count == 0) return;
        var notices = _notices.Hub.Notices.Where(n => (AgentKeys.Done(n.ReplaceKey) ?? AgentKeys.Started(n.ReplaceKey) ?? AgentKeys.Ask(n.ReplaceKey)) is var (harness, session)
            && gone.Contains(harness + "\u0001" + session)).ToList();
        if (notices.Count > 0) _notices.Delete(notices);
    }

    public void ClearRecords()
    {
        if (!_sessions.ClearRecords()) return;
        UpdateTimers();
        Changed?.Invoke();
    }

    public void Forget(AgentSession session)
    {
        if (!_sessions.Forget(session.Harness, session.Id)) return;
        _tails.Remove(session.Key);
        UpdateTimers();
        Changed?.Invoke();
    }

    private void Seen(string harness, string? distro)
    {
        if (AgentHarnesses.Find(harness) is null) return;
        string key = string.IsNullOrWhiteSpace(distro) ? harness : WslAgentHarnesses.SeenKey(distro.Trim(), harness);
        _notices.MarkAgentSeen(key);
    }

    private static bool IsLocalDrivePath(string? file)
        => file is { Length: > 3 } && char.IsAsciiLetter(file[0]) && file[1] == ':' && file[2] is ('\\' or '/');

    private void Follow(AgentSession session)
    {
        _tails.Remove(session.Key);
        if (!IsLocalDrivePath(session.Transcript)) return;
        long length = AgentTranscripts.Length(session.Transcript!);
        if (length >= 0) _tails[session.Key] = new TranscriptTail(session.Transcript!, length);
    }

    private async Task ReadTranscriptsAsync()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            var reads = new List<(AgentSession Session, TranscriptTail Tail)>();
            foreach (var (key, tail) in _tails)
                if (_sessions.Find(key) is { } session && Busy(session)) reads.Add((session, tail));
            if (reads.Count == 0) return;
            var stopped = await Task.Run(() => reads.Where(read => Stopped(read.Tail)).ToList());
            bool changed = false;
            foreach (var (session, tail) in stopped)
            {
                if (!ReferenceEquals(_tails.GetValueOrDefault(session.Key), tail) || !_sessions.Interrupted(session.Harness, session.Id, DateTimeOffset.UtcNow)) continue;
                _notices.CloseAsk(AgentKeys.For(session.Harness, session.Id));
                changed = true;
            }
            if (changed) Changed?.Invoke();
        }
        finally { _reading = false; UpdateTimers(); }
    }

    private static bool Stopped(TranscriptTail tail)
    {
        bool stopped = false;
        foreach (var line in tail.Read())
        {
            if (!line.Contains(AgentTranscripts.InterruptMark, StringComparison.Ordinal)) continue;
            using var record = AgentTranscripts.Record(line);
            stopped |= record is not null && AgentTranscripts.Interrupted(record.RootElement);
        }
        return stopped;
    }

    private void UpdateTimers()
    {
        if (_sessions.Count > 0 && !_age.IsEnabled) _age.Start(); else if (_sessions.Count == 0) _age.Stop();
        bool watch = false;
        foreach (var key in _tails.Keys)
        {
            var session = _sessions.Find(key);
            if (session is null) _tails.Remove(key);
            else if (Busy(session)) watch = true;
        }
        _starting.RemoveWhere(key => _sessions.Find(key) is null);
        foreach (var key in _promptRead.Keys)
            if (_sessions.Find(key) is null) _promptRead.Remove(key);
        if (watch && !_watch.IsEnabled) _watch.Start(); else if (!watch) _watch.Stop();
    }

    public void Clear() { _sessions.Clear(); _tails.Clear(); _starting.Clear(); UpdateTimers(); Changed?.Invoke(); }
}
