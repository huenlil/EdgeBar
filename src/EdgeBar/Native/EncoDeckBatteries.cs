using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar.Native;

internal sealed class EncoDeckBatteries(Dispatcher dispatcher, Action<DeviceSource, IReadOnlyList<DeviceBattery>> report) : IDeviceSource
{
    private static readonly TimeSpan Answer = TimeSpan.FromSeconds(2);
    private DispatcherTimer? _poll;
    private DeviceDemand _demand;
    private bool _found, _reading, _disposed;
    private DeviceBattery? _last;
    private HashSet<string> _bluetooth = new(StringComparer.Ordinal);

    public bool Listed { get; private set; }

    public void Start(DeviceDemand demand)
    {
        if (_disposed) return;
        _demand = demand;
        if (demand == DeviceDemand.Watch) Try(); else Stop();
    }

    public void Stop()
    {
        _demand = DeviceDemand.None;
        _poll?.Stop();
        _found = false; Listed = false; _bluetooth.Clear();
        Publish(null);
    }

    public void Refresh() => Try();
    public void ReadNow(bool woke) => Try();

    public void Consider(IReadOnlyList<DeviceBattery> bluetooth)
    {
        var keys = bluetooth.Select(device => device.Key).ToHashSet(StringComparer.Ordinal);
        bool connected = keys.Any(key => !_bluetooth.Contains(key));
        _bluetooth = keys;
        if (connected && !_found) Try();
    }

    private async void Try()
    {
        if (_disposed || _demand != DeviceDemand.Watch || _reading) return;
        _reading = true;
        string? answer;
        try { answer = await Task.Run(ReadAsync); }
        catch { answer = null; }
        finally { _reading = false; }
        if (_disposed || _demand != DeviceDemand.Watch) return;
        Listed = true;
        _found = answer is not null;
        if (_found)
        {
            if (_poll is null) { _poll = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = DevicePolling.Cached }; _poll.Tick += (_, _) => Try(); }
            _poll.Start();
        }
        else _poll?.Stop();
        if (answer is not "") Publish(answer is null ? null : EncoDeckBattery.Parse(answer));
    }

    private void Publish(DeviceBattery? device)
    {
        if (device is null ? _last is null : _last is not null && device.Same(_last)) return;
        _last = device;
        report(DeviceSource.EncoDeck, device is null ? [] : [device]);
    }

    private static async Task<string?> ReadAsync()
    {
        var answer = await ReadOnceAsync();
        if (answer is not "") return answer;
        await Task.Delay(50);
        return await ReadOnceAsync() ?? "";
    }

    private static async Task<string?> ReadOnceAsync()
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", EncoDeckBattery.PipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            using var timeout = new CancellationTokenSource(Answer);
            await pipe.ConnectAsync(0, timeout.Token);
            if (!PipeOwner.IsMine(pipe)) return null;
            await pipe.WriteAsync(EncoDeckBattery.Request, timeout.Token);
            await pipe.FlushAsync(timeout.Token);
            using var content = new MemoryStream();
            var chunk = new byte[4096];
            while (content.Length < EncoDeckBattery.MaximumLength)
            {
                int read;
                try { read = await pipe.ReadAsync(chunk, timeout.Token); }
                catch (IOException) when (content.Length > 0) { break; }
                if (read == 0) break;
                content.Write(chunk, 0, read);
                if (Array.IndexOf(chunk, (byte)'\n', 0, read) >= 0) break;
            }
            return System.Text.Encoding.UTF8.GetString(content.GetBuffer(), 0, (int)content.Length);
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException or IOException or UnauthorizedAccessException) { return null; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _poll?.Stop();
    }
}
