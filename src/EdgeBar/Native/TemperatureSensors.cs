using System.Diagnostics;
using System.Runtime.InteropServices;
using EdgeBar.Core;

namespace EdgeBar.Native;

internal sealed class ThermalZones(PdhQuery? pdh, Action stuck)
{
    private const string PrecisePath = @"\Thermal Zone Information(*)\High Precision Temperature";
    private const string WholePath = @"\Thermal Zone Information(*)\Temperature";
    private readonly SteadyZones _steady = new();
    private readonly GuardedDevice _device = new(GuardedReading.CpuTemperature, SensorGuard.Board, "CPU");
    private bool _added, _available;
    private double _firstRead = double.NaN;
    private volatile SensorState _state = pdh is null ? SensorState.None : SensorState.Unknown;
    private volatile bool _stopped;
    public SensorState State => _stopped ? SensorState.None : _state;

    public (double Celsius, string Zone)? Sample(bool wanted, double now)
    {
        if (pdh is null) return null;
        _stopped = SensorGuard.Stopped(_device.Reading, _device.Device);
        if (!wanted || _stopped)
        {
            if (_added) { pdh.Remove(PrecisePath); pdh.Remove(WholePath); _added = false; }
            return null;
        }
        bool collected = SensorGuard.Ask(_device, () =>
        {
            if (!_added) { _added = true; _available = pdh.Add(PrecisePath) | pdh.Add(WholePath); }
            return _available && pdh.Collect();
        }, stuck);
        if (!_available) { _state = SensorState.None; return null; }
        if (!collected) return null;
        var zones = Temperatures.Zones(pdh.Read(PrecisePath), pdh.Read(WholePath));
        var cpu = _steady.Choose(zones, now);
        if (double.IsNaN(_firstRead)) _firstRead = now;
        if (cpu is not null) _state = SensorState.Found;
        else if (_state == SensorState.Unknown && (zones.Count == 0 || now - _firstRead >= SteadyZones.SteadySeconds)) _state = SensorState.None;
        return cpu;
    }
}

internal sealed class GpuTemperatures(Action stuck) : IDisposable
{
    private const int PerfDataSize = 64, TemperatureOffset = 56, AdapterPerfData = 62;
    private const uint NotSupported = 0xC00000BB, InvalidParameter = 0xC000000D;
    private const double FirstPause = 5, LongestPause = 300, ZeroPause = 5;
    private const double ZeroLimit = 60;
    private sealed class Adapter { public uint Handle; public bool Never, Stopped; public double RetryAt = double.NegativeInfinity, Pause, ZeroSince = double.NaN; }
    private readonly Dictionary<string, Adapter> _adapters = new(StringComparer.OrdinalIgnoreCase);
    private readonly IntPtr _data = Marshal.AllocHGlobal(PerfDataSize);
    private string? _last, _shown;
    private bool _disposed;
    private volatile SensorState _state;
    public SensorState State => _state;

    public (double Celsius, string Adapter)? ReadFor(string shown, IReadOnlyList<string> working, IReadOnlyDictionary<string, string> names, double now)
    {
        if (shown != _shown) { _shown = shown; if (_adapters.TryGetValue(shown, out var fresh) && !fresh.Never) { fresh.Pause = 0; fresh.RetryAt = double.NegativeInfinity; } }
        var adapters = working;
        string Name(string key) => names.GetValueOrDefault(key) ?? "GPU";
        if (Read(shown, Name(shown), now) is { } own) return Found(own, shown);
        if (_last is { } last && last != shown && adapters.Contains(last, StringComparer.OrdinalIgnoreCase) && Read(last, Name(last), now) is { } kept) return Found(kept, last);
        foreach (var adapter in adapters)
            if (adapter != shown && adapter != _last && Read(adapter, Name(adapter), now) is { } other) return Found(other, adapter);
        // It is None once every adapter asked has said it does not report the data, or has answered zero for ZeroLimit seconds:
        if (_state == SensorState.Unknown && _adapters.Count > 0
            && _adapters.Values.All(known => known.Never || known.Stopped || !double.IsNaN(known.ZeroSince) && now - known.ZeroSince >= ZeroLimit)) _state = SensorState.None;
        return null;
    }
    private (double, string) Found(double celsius, string adapter) { _last = adapter; _state = SensorState.Found; return (celsius, adapter); }

    public double? Read(string key, string name, double now)
    {
        if (_disposed) return null;
        if (!_adapters.TryGetValue(key, out var adapter)) _adapters[key] = adapter = new Adapter();
        var device = new GuardedDevice(GuardedReading.GpuTemperature, name, name);
        adapter.Stopped = SensorGuard.Stopped(device.Reading, device.Device);
        if (adapter.Never || adapter.Stopped || now < adapter.RetryAt) return null;
        if (adapter.Handle == 0 && (adapter.Handle = SensorGuard.Ask(device, () => Open(key), stuck)) == 0) return Wait(adapter, now);
        for (int i = 0; i < PerfDataSize; i += 8) Marshal.WriteInt64(_data, i, 0);
        var query = new QueryAdapterInfo { Adapter = adapter.Handle, Type = AdapterPerfData, Data = _data, Size = PerfDataSize };
        uint status;
        try { status = SensorGuard.Ask(device, () => (uint)D3DKMTQueryAdapterInfo(ref query), stuck); }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { MonitorLog.Note("gpu temperature", ex); adapter.Never = true; return null; }
        if (status == 0)
        {
            if (Temperatures.FromDeciCelsius((uint)Marshal.ReadInt32(_data, TemperatureOffset)) is { } celsius) { adapter.Pause = 0; adapter.ZeroSince = double.NaN; return celsius; }
            if (double.IsNaN(adapter.ZeroSince)) adapter.ZeroSince = now;
            adapter.RetryAt = now + ZeroPause;
            return null;
        }
        Close(adapter.Handle); adapter.Handle = 0;
        if (status is NotSupported or InvalidParameter) { adapter.Never = true; return null; }
        return Wait(adapter, now);
    }
    private static double? Wait(Adapter adapter, double now)
    {
        adapter.Pause = Math.Clamp(adapter.Pause * 2, FirstPause, LongestPause);
        adapter.RetryAt = now + adapter.Pause;
        return null;
    }

    private static uint Open(string adapter)
    {
        if (AdapterLuid.Parse(adapter) is not { } luid) return 0;
        var open = new OpenAdapterFromLuid { Low = luid.Low, High = luid.High };
        try { return D3DKMTOpenAdapterFromLuid(ref open) == 0 ? open.Adapter : 0; }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { MonitorLog.Note("gpu temperature", ex); return 0; }
    }

    private static void Close(uint handle)
    {
        if (handle == 0) return;
        var close = new CloseAdapter { Adapter = handle };
        try { D3DKMTCloseAdapter(ref close); } catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var adapter in _adapters.Values) Close(adapter.Handle);
        _adapters.Clear();
        Marshal.FreeHGlobal(_data);
    }

    [StructLayout(LayoutKind.Sequential)] private struct OpenAdapterFromLuid { public uint Low; public int High; public uint Adapter; }
    [StructLayout(LayoutKind.Sequential)] private struct CloseAdapter { public uint Adapter; }
    [StructLayout(LayoutKind.Sequential)] private struct QueryAdapterInfo { public uint Adapter; public int Type; public IntPtr Data; public uint Size; }
    [DllImport("gdi32.dll")] private static extern int D3DKMTOpenAdapterFromLuid(ref OpenAdapterFromLuid open);
    [DllImport("gdi32.dll")] private static extern int D3DKMTCloseAdapter(ref CloseAdapter close);
    [DllImport("gdi32.dll")] private static extern int D3DKMTQueryAdapterInfo(ref QueryAdapterInfo query);
}
