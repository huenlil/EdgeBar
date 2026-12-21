namespace EdgeBar.Core;

public sealed class BackgroundPrices(Func<CancellationToken, Task<bool>> refresh, Action landed)
{
    private Task? _running;

    public void Start(CancellationToken cancellation)
    {
        if (_running is { IsCompleted: false }) return;
        _running = Task.Run(async () =>
        {
            bool changed;
            try { changed = await refresh(cancellation).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("EdgeBar prices: " + ex.GetType().Name); return; }
            if (changed) landed();
        }, CancellationToken.None);
    }

    public Task? Running => _running;
}
