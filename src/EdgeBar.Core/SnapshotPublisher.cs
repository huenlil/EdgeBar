namespace EdgeBar.Core;

public sealed class SnapshotPublisher(Action<IReadOnlyList<ProviderSnapshot>> publish, TimeSpan interval) : IDisposable
{
    private readonly object _sync = new();
    private readonly System.Diagnostics.Stopwatch _clock = new();
    private IReadOnlyList<ProviderSnapshot>? _held;
    private Timer? _timer;
    private bool _disposed;

    public void Publish(IReadOnlyList<ProviderSnapshot> snapshots)
    {
        lock (_sync)
        {
            if (_disposed) return;
            var elapsed = _clock.Elapsed;
            if (!_clock.IsRunning || elapsed >= interval) { Send(snapshots); return; }
            _held = snapshots;
            _timer ??= new Timer(_ => Flush(), null, interval - elapsed, Timeout.InfiniteTimeSpan);
        }
    }

    private void Flush()
    {
        lock (_sync)
        {
            _timer?.Dispose(); _timer = null;
            if (_disposed || _held is not { } snapshots) return;
            Send(snapshots);
        }
    }

    private void Send(IReadOnlyList<ProviderSnapshot> snapshots)
    {
        _held = null; _timer?.Dispose(); _timer = null; _clock.Restart();
        publish(snapshots);
    }

    public void Dispose()
    {
        lock (_sync) { _disposed = true; _held = null; _timer?.Dispose(); _timer = null; }
    }
}
