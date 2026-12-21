using System.Runtime.InteropServices;
using System.Windows.Threading;
using EdgeBar.Core;
using Microsoft.Win32;

namespace EdgeBar.Native;

internal enum DeviceDemand { None, Watch }

internal interface IDeviceSource : IDisposable
{
    void Start(DeviceDemand demand);
    void Stop();
    void Refresh();
    void ReadNow(bool woke);
    bool Listed { get; }
}

internal sealed class DeviceBatteries : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly DeviceRoster _roster = new();
    private readonly List<IDeviceSource> _sources = [];
    private readonly DispatcherTimer _linger;
    private readonly AppleBatteries _apple;
    private readonly EncoDeckBatteries _encoDeck;
    private DeviceDemand _demand = DeviceDemand.None, _running = DeviceDemand.None;
    private bool _disposed;

    public DeviceBatteries(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _idle = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(2) };
        _idle.Tick += (_, _) => Idle();
        SystemEvents.PowerModeChanged += PowerModeChanged;
        _linger = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = MemoryPlan.For(MemoryMode.Balanced).ReadingsLinger };
        _linger.Tick += (_, _) => { _linger.Stop(); Run(_demand); };
        _apple = new AppleBatteries(dispatcher, Report);
        _roster.Told = _apple.Kinds;
        _encoDeck = new EncoDeckBatteries(dispatcher, Report);
        _sources.Add(new PhoneLinkBatteries(dispatcher, Report));
        _sources.Add(new BluetoothBatteries(dispatcher, Report));
        _sources.Add(new HidBatteries(dispatcher, Report));
        _sources.Add(new GamingBatteries(dispatcher, Report));
        _sources.Add(_apple);
        _sources.Add(_encoDeck);
    }

    private void Report(DeviceSource source, IReadOnlyList<DeviceBattery> devices)
    {
        if (_disposed || _running == DeviceDemand.None) return;
        bool changed = _roster.Set(source, devices);
        if (source == DeviceSource.Bluetooth) { _apple.Consider(_roster.Of(DeviceSource.Bluetooth)); _encoDeck.Consider(_roster.Of(DeviceSource.Bluetooth)); }
        if (changed) { Show(); Changed?.Invoke(); }
    }

    public IReadOnlyList<DeviceBattery> All => _roster.All;
    public IReadOnlyList<DeviceBattery> Showing { get; private set; } = [];
    private IReadOnlyList<DeviceBattery> _earlier = [];
    private void Show() => Showing = Settled || _running == DeviceDemand.None ? _roster.All : DeviceRoster.WithEarlier(_roster.All, _earlier);
    public bool Settled { get; private set; }
    public DeviceDemand Demand => _running;
    public event Action? Changed;

    public void UsePlan(MemoryPlan plan) => _linger.Interval = plan.ReadingsLinger;

    public void SetDemand(DeviceDemand demand)
    {
        if (_disposed) return;
        _demand = demand;
        if (demand < _running) { if (!_linger.IsEnabled) _linger.Start(); return; }
        _linger.Stop();
        Run(demand);
    }

    public void Refresh() { if (_running == DeviceDemand.Watch) foreach (var source in _sources) source.Refresh(); }

    private static readonly TimeSpan Away = TimeSpan.FromSeconds(20), Again = TimeSpan.FromSeconds(5);
    private readonly DispatcherTimer _idle;
    private bool _away;
    private long _readNowAt;

    private void ReadNow(bool input = false)
    {
        if (_running != DeviceDemand.Watch || Environment.TickCount64 - _readNowAt < (long)Again.TotalMilliseconds) return;
        _readNowAt = Environment.TickCount64;
        if (input) DeviceReadStore.Book.Again(_readNowAt, woke: false);
        foreach (var source in _sources) source.ReadNow(woke: !input);
    }

    private void Idle()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return;
        uint idle = unchecked((uint)Environment.TickCount - info.dwTime);
        if (idle >= Away.TotalMilliseconds && !DeviceUse.PadUsedWithin((long)Away.TotalMilliseconds)) { _away = true; DevicePolling.Away = true; return; }
        if (_away) { _away = false; DevicePolling.Away = false; ReadNow(input: true); }
    }

    private void PowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            var later = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(2) };
            later.Tick += (_, _) => { later.Stop(); if (_disposed) return; DeviceReadStore.Book.Again(Environment.TickCount64, woke: true); _readNowAt = 0; ReadNow(); };
            later.Start();
        });
    }

    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    private DispatcherTimer? _settle;
    private void Run(DeviceDemand demand)
    {
        if (demand == _running) return;
        var was = _running;
        _running = demand;
        _away = false; DevicePolling.Away = false;
        if (demand == DeviceDemand.Watch) { _idle.Start(); DeviceUse.Start(); } else { _idle.Stop(); DeviceUse.Stop(); }
        if (demand == DeviceDemand.None)
        {
            foreach (var source in _sources) source.Stop();
            _earlier = [.. Showing.Where(device => device.Lowest is not null)];
            _roster.Clear(); Settled = false; _settle?.Stop();
            Show();
            Changed?.Invoke();
            return;
        }
        if (was == DeviceDemand.None)
        {
            Show();
            if (Showing.Count > 0) _dispatcher.BeginInvoke(() => { if (!_disposed) Changed?.Invoke(); });
        }
        foreach (var source in _sources) source.Start(demand);
        if (was == DeviceDemand.None)
        {
            _settleStarted = DateTime.UtcNow;
            _settle ??= new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
            _settle.Tick -= Settle; _settle.Tick += Settle; _settle.Start();
        }
    }
    private DateTime _settleStarted;
    private void Settle(object? sender, EventArgs e)
    {
        if (_running == DeviceDemand.None || Settled) { _settle?.Stop(); return; }
        if (!_sources.All(source => source.Listed) && DateTime.UtcNow - _settleStarted < TimeSpan.FromSeconds(10)) return;
        _settle?.Stop();
        Settled = true; _earlier = []; Show(); Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _linger.Stop(); _settle?.Stop(); _idle.Stop(); DeviceUse.Stop();
        SystemEvents.PowerModeChanged -= PowerModeChanged;
        foreach (var source in _sources) { try { source.Dispose(); } catch { } }
    }
}

internal static class DevicePolling
{
    public static readonly DeviceAsk Ask = new(TimeSpan.FromSeconds(15)), Logitech = new(TimeSpan.FromSeconds(30)),
        Gatt = new(TimeSpan.FromSeconds(60)), Slow = new(TimeSpan.FromSeconds(60));
    public static readonly TimeSpan Cached = TimeSpan.FromSeconds(5), Listen = TimeSpan.FromSeconds(5), Local = TimeSpan.FromSeconds(15);

    private static volatile bool _away;
    public static bool Away { get => _away; set => _away = value; }
}

internal readonly record struct DeviceAsk(TimeSpan Interval)
{
    public const long Never = -1;
    public long Milliseconds => (long)Interval.TotalMilliseconds;
    public bool Due(long lastAt) => lastAt == Never || !DevicePolling.Away && Environment.TickCount64 - lastAt >= Milliseconds - 50;
    public long Left(long lastAt) => lastAt == Never ? 0 : DevicePolling.Away ? Milliseconds : Milliseconds - (Environment.TickCount64 - lastAt);
    public DispatcherTimer Timer(Dispatcher dispatcher, Action read)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = Interval };
        timer.Tick += (_, _) => { if (!DevicePolling.Away) read(); };
        return timer;
    }
}
