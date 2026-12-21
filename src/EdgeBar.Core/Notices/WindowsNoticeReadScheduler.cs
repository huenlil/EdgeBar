namespace EdgeBar.Core.Notices;

public sealed record WindowsNoticeReadSnapshot(
    IReadOnlyList<uint> NotificationIds,
    IReadOnlyDictionary<uint, NoticeInput?> Inputs)
{
    public bool IndexAvailable { get; private init; } = true;
    public static WindowsNoticeReadSnapshot Unavailable { get; } = new([], new Dictionary<uint, NoticeInput?>()) { IndexAvailable = false };
}

public readonly record struct WindowsNoticeReadStamp(long ObservationGeneration, long ResultGeneration, int Covers, long ReconcileVersion);

public readonly record struct WindowsNoticeReadCompletion<T>(T? Snapshot, WindowsNoticeReadStamp Stamp, Exception? Error)
{
    public bool TryApply(object gate, Func<bool> current, Action<T> apply)
    {
        lock (gate)
        {
            if (Error is not null || Snapshot is not { } snapshot || !current()) return false;
            apply(snapshot);
            return true;
        }
    }
}

public sealed class WindowsNoticeReadScheduler<T>
{
    private readonly object _gate = new();
    private Task<T>? _task;
    private WindowsNoticeReadStamp _stamp;

    public bool IsRunning { get { lock (_gate) return _task is not null; } }

    public Task<T>? Start(WindowsNoticeReadStamp stamp, Func<CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_task is not null) return null;
            _stamp = stamp;
            try { _task = read(cancellationToken) ?? Task.FromException<T>(new InvalidOperationException("The full-read factory returned no task.")); }
            catch (Exception ex) { _task = Task.FromException<T>(ex); }
            return _task;
        }
    }

    public bool TryTakeCompleted(out WindowsNoticeReadCompletion<T> completion)
    {
        Task<T> task;
        WindowsNoticeReadStamp stamp;
        lock (_gate)
        {
            if (_task is not { IsCompleted: true } finished)
            {
                completion = default;
                return false;
            }
            task = finished;
            stamp = _stamp;
            _task = null;
        }

        if (task.IsCanceled)
            completion = new(default, stamp, new OperationCanceledException("The full notification read was cancelled."));
        else if (task.IsFaulted)
            completion = new(default, stamp, task.Exception?.GetBaseException() ?? new InvalidOperationException("The full notification read failed."));
        else
            completion = new(task.GetAwaiter().GetResult(), stamp, null);
        return true;
    }
}
