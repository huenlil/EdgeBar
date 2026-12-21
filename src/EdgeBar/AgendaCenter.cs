using System.IO;
using System.Windows;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Core.Agenda;
using EdgeBar.Core.Notices;

namespace EdgeBar;

// Reminders due within NoticeClock.MissedLimit alert live; older missed ones are recorded silently.
internal sealed class AgendaCenter : IDisposable
{
    internal static AppSettings Habits => (Application.Current as App)?.Settings ?? NoSettings;
    private static readonly AppSettings NoSettings = new();

    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1), RetryDelay = TimeSpan.FromSeconds(30), ScanDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RemindRecheck = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RemindLookBack = TimeSpan.FromDays(2);
    private readonly AgendaFolder _folder;
    private readonly AgendaLedger _ledger = new();
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _save, _retry, _scan, _rescan;
    private FileSystemWatcher? _watcher;
    private readonly PromptTimer _remind;
    private DateTime? _checkedTo;
    private DateOnly? _movedOn;
    private readonly List<(string Id, DateTime Start, DateTime At)> _snoozed = [];
    private Task _work = Task.CompletedTask;
    private bool _loaded, _loading, _merging, _dirty, _indexStale, _disposed;

    public AgendaBook Book { get; } = new();
    public AgendaReadState? ReadState { get; private set; }
    public string? KeptAs { get; private set; }
    public bool SaveFailed { get; private set; }
    public int Unreadable { get; private set; }
    public string FolderPath => _folder.RootPath;

    public byte[]? NotePicture(DateOnly day, AgendaPicture picture)
        => Book.PendingPicture(picture.Key) ?? _folder.ReadPictures(_ledger.NotePaths(day)).GetValueOrDefault(picture.Key);

    public Dictionary<string, byte[]> NotePictures(DateOnly day)
    {
        var found = _folder.ReadPictures(_ledger.NotePaths(day));
        foreach (var picture in Book.NotePictures(day)) if (Book.PendingPicture(picture.Key) is { } bytes) found[picture.Key] = bytes;
        return found;
    }

    private void Written(IReadOnlyList<AgendaFileOp> ops, AgendaFolderWrite result)
    {
        var failed = result.Failed.ToHashSet();
        foreach (var op in ops) if (op.Item?.Bytes is { Count: > 0 } bytes && !failed.Contains(op)) Book.PicturesWritten(bytes.Keys);
    }
    public event Action? Changed;

    public AgendaReveal? PendingReveal { get; private set; }
    public event Action<AgendaReveal>? RevealRequested;

    public NoticeCenter? Notices { get => _notices; set { _notices = value; ScheduleReminders(); } }
    private NoticeCenter? _notices;
    public Func<DateTime> Clock { get; set; } = () => DateTime.Now;

    public AgendaCenter(string dataFolder, Dispatcher dispatcher) : this(dataFolder, dispatcher, false) { }
    public AgendaCenter(string dataFolder, Dispatcher dispatcher, bool apart)
    {
        _folder = new AgendaFolder(dataFolder, apart);
        _dispatcher = dispatcher;
        _save = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = SaveDelay };
        _save.Tick += (_, _) => { _save.Stop(); _save.Interval = SaveDelay; Save(); };
        _retry = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = RetryDelay };
        _retry.Tick += (_, _) => { _retry.Stop(); Load(); };
        _scan = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = ScanDelay };
        _scan.Tick += (_, _) => { _scan.Stop(); Scan(); };
        _rescan = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = RetryDelay };
        _rescan.Tick += (_, _) => { _rescan.Stop(); Scan(); };
        _remind = new PromptTimer(dispatcher, CheckReminders);
        Book.Changed += BookChanged;
        Microsoft.Win32.SystemEvents.TimeChanged += ClockMoved;
        Microsoft.Win32.SystemEvents.PowerModeChanged += PowerChanged;
        Load();
    }

    public void Reveal(DateOnly day, AgendaView view, string? itemId = null, object? from = null)
    {
        var reveal = new AgendaReveal(day, view, itemId, from);
        PendingReveal = reveal;
        RevealRequested?.Invoke(reveal);
    }

    public AgendaReveal? TakeReveal()
    {
        var reveal = PendingReveal;
        PendingReveal = null;
        return reveal;
    }

    private void BookChanged()
    {
        if (!_merging) { _dirty = true; QueueSave(); }
        Changed?.Invoke();
        ScheduleReminders();
    }

    private void ClockMoved(object? sender, EventArgs e) => _dispatcher.BeginInvoke(ScheduleReminders);
    private void PowerChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode != Microsoft.Win32.PowerModes.Resume) return;
        ClockMoved(sender, e);
        _dispatcher.BeginInvoke(Poke);
    }

    private IEnumerable<AgendaEvent> Reminding => Habits.AgendaRemindOthers ? Book.Events : Book.Events.Where(item => _ledger.IsOwn(item.Id));

    private void ScheduleReminders()
    {
        if (_disposed || !_loaded) return;
        CheckReminders();
    }

    private void CheckReminders()
    {
        _remind.Stop();
        if (_disposed || !_loaded) return;
        MoveLeftTodos();
        var now = AgendaTime.Second(Clock());
        if (_checkedTo is null)
        {
            _checkedTo = Book.RemindedTo ?? now;
            if (Book.RemindedTo is null) Keep(now);
        }
        var from = _checkedTo.Value;
        if (from > now) from = now;
        if (from < now - RemindLookBack) from = now - RemindLookBack;
        bool gave = false;
        if (Notices is { } notices)
        {
            if (now > from) foreach (var due in AgendaReminders.Due(Reminding, from, now)) gave |= Give(notices, due.Event, due.At, now);
            for (int i = _snoozed.Count - 1; i >= 0; i--)
            {
                var (id, start, at) = _snoozed[i];
                if (at > now) continue;
                _snoozed.RemoveAt(i);
                if (AgendaReminders.Find(Book.FindEvent(id), start) is { } time) gave |= Give(notices, time, at, now);
            }
        }
        _checkedTo = now;
        if (gave) Keep(now);
        var next = Notices is not null ? AgendaReminders.Next(Reminding, now) : null;
        if (Notices is not null)
            foreach (var (_, _, at) in _snoozed) if (next is null || at < next) next = at;
        if (Habits.AgendaLeftTodos == AgendaLeftTodos.Move && Book.Todos.Any(todo => !todo.Done && todo.Day is not null))
        {
            var midnight = AgendaTime.Midnight(DateOnly.FromDateTime(now).AddDays(1)).AddSeconds(1);
            if (next is null || midnight < next) next = midnight;
        }
        if (next is not { } then) return;
        var wait = then - Clock();
        _remind.Interval = wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > RemindRecheck ? RemindRecheck : wait;
        _remind.Start();
    }

    private static bool Give(NoticeCenter notices, AgendaEvent time, DateTime at, DateTime now)
    {
        bool ended = time.AllDay ? time.LastDay < DateOnly.FromDateTime(now) : time.End <= now;
        if (ended) return false;
        notices.Post(AgendaReminders.Notice(time, now, missed: now - at > NoticeClock.MissedLimit, TimeZoneInfo.Local, Habits.AgendaSnoozeMinutes));
        return true;
    }

    private void Keep(DateTime time)
    {
        Book.RemindedTo = time;
        _dirty = true; QueueSave();
    }

    public bool Snooze(Notice notice, TimeSpan delay, DateTime? at = null)
    {
        if (Notices is not { } notices || AgendaReminders.Parse(notice.InstanceKey) is not { } key || AgendaReminders.Find(Book.FindEvent(key.Id), key.Start) is null) return false;
        _snoozed.RemoveAll(item => item.Id == key.Id && item.Start == key.Start);
        _snoozed.Add((key.Id, key.Start, at ?? AgendaTime.Second(Clock() + delay)));
        notices.Delete(notice);
        ScheduleReminders();
        return true;
    }

    public static TimeSpan SnoozeDelay => TimeSpan.FromMinutes(AgendaReminders.SnoozeMinutes(Habits.AgendaSnoozeMinutes));

    public void ApplySettings()
    {
        _movedOn = null;
        MoveLeftTodos();
        ScheduleReminders();
    }

    private void MoveLeftTodos()
    {
        if (_disposed || !_loaded || Habits.AgendaLeftTodos != AgendaLeftTodos.Move) return;
        var today = DateOnly.FromDateTime(Clock());
        if (_movedOn == today) return;
        _movedOn = today;
        Book.MoveToToday(today, todo => _ledger.IsOwn(todo.Id));
    }

    public AgendaReveal? RevealFor(Notice notice, object? from)
    {
        if (AgendaReminders.Parse(notice.InstanceKey) is not { } key || Book.FindEvent(key.Id) is null) return null;
        return new AgendaReveal(DateOnly.FromDateTime(key.Start), AgendaView.Events, key.Id, from);
    }

    private void QueueSave()
    {
        if (!_loaded || _disposed || _save.IsEnabled) return;
        _save.Start();
    }

    private void Queue<T>(Func<T> work, Action<T> done)
    {
        var previous = _work;
        _work = Task.Run(async () =>
        {
            try { await previous.ConfigureAwait(false); } catch (Exception) { }
            var result = work();
            _ = _dispatcher.BeginInvoke(() => { if (!_disposed) done(result); });
        });
    }

    private async void Load()
    {
        if (_loading || _loaded || _disposed) return;
        _loading = true;
        AgendaFolderRead read;
        try { read = await Task.Run(() => _folder.Open(DateTime.Now, TimeZoneInfo.Local, DateTime.UtcNow)); }
        catch (Exception) { read = new(AgendaReadState.Unavailable, [], null, null, null, false, false, 0); }
        finally { _loading = false; }
        if (_disposed) return;
        ReadState = read.State;
        if (read.KeptAs is not null) KeptAs = read.KeptAs;
        if (read.State is AgendaReadState.Loaded or AgendaReadState.Recovered or AgendaReadState.Empty)
        {
            _loaded = true;
            var data = _ledger.Load(read);
            Unreadable = _ledger.Unreadable;
            _merging = true;
            try { Book.MergeLoaded(data); }
            finally { _merging = false; }
            _indexStale = read.IndexStale;
            if (_dirty || _indexStale) QueueSave();
            Watch();
            if (read.Retry) _rescan.Start();
            MoveLeftTodos();
            ScheduleReminders();
        }
        else _retry.Start();
        Changed?.Invoke();
    }

    private void Save()
    {
        if (!_loaded || _disposed) return;
        _dirty = false;
        var (ops, state) = _ledger.Plan(Book.Snapshot());
        if (ops.Count == 0 && state is null && !_indexStale) return;
        var index = _ledger.Index();
        _indexStale = false;
        var zone = TimeZoneInfo.Local;
        Queue(() =>
        {
            AgendaFolderWrite result;
            try { result = _folder.Apply(ops, state, zone, DateTime.UtcNow); }
            catch (Exception) { result = new(ops, state is not null, 0); }
            if (result.Failed.Count == 0) _folder.WriteIndex(index, zone);
            return result;
        }, result =>
        {
            _ledger.Done(ops, result);
            Written(ops, result);
            bool failed = result.Failed.Count > 0 || result.StateFailed;
            if (failed)
            {
                _dirty = true; _indexStale = true;
                _save.Stop(); _save.Interval = RetryDelay; _save.Start();
            }
            Watch();
            if (failed != SaveFailed) { SaveFailed = failed; Changed?.Invoke(); }
        });
    }

    private void Watch()
    {
        if (_watcher is not null || _disposed || !Directory.Exists(_folder.RootPath)) return;
        try
        {
            var watcher = new FileSystemWatcher(_folder.RootPath)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            watcher.Created += Touched; watcher.Changed += Touched; watcher.Deleted += Touched; watcher.Renamed += Touched;
            watcher.Error += (_, _) => _dispatcher.BeginInvoke(Poke);
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { }
    }

    private void Touched(object sender, FileSystemEventArgs e)
    {
        var name = e.Name ?? "";
        if (name.StartsWith(AgendaFolder.Meta, StringComparison.OrdinalIgnoreCase) || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return;
        _dispatcher.BeginInvoke(Poke);
    }

    private void Poke()
    {
        if (_disposed || !_loaded) return;
        _scan.Stop(); _scan.Start();
    }

    private void Scan()
    {
        if (_disposed || !_loaded) return;
        var zone = TimeZoneInfo.Local;
        Queue(() =>
        {
            try { return _folder.Scan(zone); }
            catch (Exception) { return new AgendaFolderScan([], [], true, false, 0); }
        }, scan =>
        {
            if (scan.Missing)
            {
                _watcher?.Dispose(); _watcher = null;
                _ledger.Forget();
                _indexStale = true; _dirty = true;
                QueueSave();
                return;
            }
            int unreadable = Unreadable;
            _merging = true;
            try { _ledger.Merge(scan, Book); }
            finally { _merging = false; }
            if (scan.Changed.Count > 0 || scan.Removed.Count > 0) { _indexStale = true; QueueSave(); }
            if (scan.Retry) { _rescan.Stop(); _rescan.Start(); }
            Unreadable = _ledger.Unreadable;
            if (Unreadable != unreadable) Changed?.Invoke();
        });
    }

    public void Flush()
    {
        if (!_loaded) return;
        _save.Stop();
        if (_checkedTo is { } checkedTo && !(Book.RemindedTo >= checkedTo)) Book.RemindedTo = checkedTo;
        try { _work.Wait(TimeSpan.FromSeconds(5)); } catch (AggregateException) { }
        var (ops, state) = _ledger.Plan(Book.Snapshot());
        if (ops.Count == 0 && state is null && !_indexStale) return;
        var zone = TimeZoneInfo.Local;
        try
        {
            var result = _folder.Apply(ops, state, zone, DateTime.UtcNow);
            _ledger.Done(ops, result);
            Written(ops, result);
            _folder.WriteIndex(_ledger.Index(), zone);
            _indexStale = false;
        }
        catch (Exception) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Flush();
        _disposed = true;
        _save.Stop(); _retry.Stop(); _remind.Stop(); _scan.Stop(); _rescan.Stop();
        _watcher?.Dispose(); _watcher = null;
        Book.Changed -= BookChanged;
        Microsoft.Win32.SystemEvents.TimeChanged -= ClockMoved;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= PowerChanged;
    }
}
