using System.Diagnostics;
using System.Runtime.InteropServices;
using EdgeBar.Core;

namespace EdgeBar.Native;

internal sealed class GpuDrivers(Action stuck) : IDisposable
{
    private readonly GpuDriverGate _gate = new();
    private readonly NvidiaDriver _nvidia = new();
    private readonly AmdDriver _amd = new();
    private readonly IntelDriver _intel = new();

    public void Dispose()
    {
        _nvidia.Dispose();
        _amd.Dispose();
        _intel.Dispose();
    }

    public List<GpuSample> Read(IReadOnlyList<GpuSample> gpus, double now, bool temperatures, GpuUsageSource usage, bool power)
    {
        _gate.Keep(gpus.Select(gpu => gpu.Luid));
        _nvidia.Temperatures = temperatures;
        var read = new List<GpuSample>(gpus.Count);
        foreach (var gpu in gpus)
        {
            IGpuDriver? driver = gpu.VendorId switch
            {
                GpuDriverReadings.Nvidia => _nvidia, GpuDriverReadings.Amd => _amd, GpuDriverReadings.Intel => _intel, _ => null
            };
            string name = gpu.Name ?? "GPU";
            var device = new GuardedDevice(GuardedReading.GpuDriver, name, name);
            if (driver is null || !_gate.Awake(gpu, now) || SensorGuard.Stopped(device.Reading, device.Device)) { read.Add(gpu); continue; }
            var (percent, watts, celsius) = SensorGuard.Ask(device, () => driver.Read(gpu, now), stuck);
            read.Add(GpuDriverReadings.Apply(gpu, percent, watts, celsius, usage, power));
        }
        return read;
    }
}

internal interface IGpuDriver
{
    (double? Percent, double? Watts, double? Celsius) Read(GpuSample gpu, double now);
}

internal abstract class DriverLibrary : IGpuDriver, IDisposable
{
    private const double FirstPause = 5, LongestPause = 600;
    private bool _tried, _ready, _disposed;
    private double _listedAt = double.NegativeInfinity, _pause = FirstPause;
    protected IntPtr Library { get; private set; }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { if (_ready) Stop(); }
        catch (Exception ex) when (ex is EntryPointNotFoundException or MarshalDirectiveException or SEHException) { MonitorLog.Note("gpu drivers", ex); }
        _ready = false;
        Clear();
    }

    protected virtual void Stop() { }

    public (double? Percent, double? Watts, double? Celsius) Read(GpuSample gpu, double now)
    {
        try
        {
            if (!_tried)
            {
                _tried = true;
                _ready = NativeLibrary.TryLoad(FileName, typeof(DriverLibrary).Assembly, DllImportSearchPath.System32, out var library) && Start(Library = library);
            }
            if (!_ready) return default;
            if (!Listed(gpu) && now - _listedAt >= _pause)
            {
                _listedAt = now; List();
                _pause = Listed(gpu) ? FirstPause : Math.Min(LongestPause, _pause * 2);
            }
            return Listed(gpu) ? Sample(gpu, now) : default;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or MarshalDirectiveException or SEHException)
        {
            MonitorLog.Note("gpu drivers", ex); _ready = false; return default;
        }
    }

    protected void Forget() => Clear();

    protected abstract string FileName { get; }
    protected abstract bool Start(IntPtr library);
    protected abstract void List();
    protected abstract void Clear();
    protected abstract bool Listed(GpuSample gpu);
    protected abstract (double? Percent, double? Watts, double? Celsius) Sample(GpuSample gpu, double now);

    protected T Export<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(Library, name));
    protected T? TryExport<T>(string name) where T : Delegate =>
        NativeLibrary.TryGetExport(Library, name, out var address) ? Marshal.GetDelegateForFunctionPointer<T>(address) : null;
}

internal sealed class NvidiaDriver : DriverLibrary
{
    private const uint Initialize = 0x0150E828, EnumPhysicalGpus = 0xE5AC921F, GetBusId = 0x1BE0B8E5, GetDynamicPstatesInfoEx = 0x60DED2ED,
        GetThermalSettings = 0xE3640A56;
    private const int PstatesInts = 18, PstatesVersion = PstatesInts * 4 | 1 << 16, MaxGpus = 64;
    private const int ThermalInts = 17, ThermalVersion = ThermalInts * 4 | 2 << 16, AllSensors = 15, GpuTarget = 1;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr QueryInterface(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InitializeFunction();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int EnumFunction([Out] IntPtr[] handles, out int count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int BusIdFunction(IntPtr gpu, out uint bus);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PstatesFunction(IntPtr gpu, [In, Out] int[] info);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ThermalFunction(IntPtr gpu, int sensor, [In, Out] int[] settings);
    private ThermalFunction? _thermal;
    private EnumFunction? _enumerate;
    private BusIdFunction? _busId;
    private PstatesFunction? _pstates;
    private readonly Dictionary<uint, IntPtr> _gpus = [];
    private readonly int[] _info = new int[PstatesInts], _thermalSettings = new int[ThermalInts];
    public bool Temperatures;

    protected override string FileName => "nvapi64.dll";

    protected override bool Start(IntPtr library)
    {
        var query = Export<QueryInterface>("nvapi_QueryInterface");
        T? Function<T>(uint id) where T : Delegate => query(id) is var address && address != IntPtr.Zero ? Marshal.GetDelegateForFunctionPointer<T>(address) : null;
        if (Function<InitializeFunction>(Initialize) is not { } initialize || initialize() != 0) return false;
        _enumerate = Function<EnumFunction>(EnumPhysicalGpus); _busId = Function<BusIdFunction>(GetBusId); _pstates = Function<PstatesFunction>(GetDynamicPstatesInfoEx);
        _thermal = Function<ThermalFunction>(GetThermalSettings);
        return _enumerate is not null && _busId is not null && _pstates is not null;
    }

    protected override void List()
    {
        _gpus.Clear();
        var handles = new IntPtr[MaxGpus];
        if (_enumerate!(handles, out int count) != 0) return;
        for (int i = 0; i < Math.Min(count, MaxGpus); i++)
            if (_busId!(handles[i], out uint bus) == 0) _gpus.TryAdd(bus, handles[i]);
    }
    protected override void Clear() => _gpus.Clear();

    private IntPtr? Handle(GpuSample gpu) => GpuDriverReadings.Bus(gpu.Location) is { } bus
        ? _gpus.TryGetValue(bus, out var handle) ? handle : null
        : _gpus.Count == 1 ? _gpus.Values.First() : null;
    protected override bool Listed(GpuSample gpu) => Handle(gpu) is not null;

    protected override (double? Percent, double? Watts, double? Celsius) Sample(GpuSample gpu, double now)
    {
        var info = _info;
        Array.Clear(info); info[0] = PstatesVersion;
        var handle = Handle(gpu)!.Value;
        if (_pstates!(handle, info) != 0) { Forget(); return default; }
        double? celsius = null;
        var thermal = _thermalSettings;
        Array.Clear(thermal); thermal[0] = ThermalVersion;
        if (Temperatures && _thermal is not null && _thermal(handle, AllSensors, thermal) == 0)
            for (int i = 0; i < Math.Min(thermal[1], 3); i++)
                if (thermal[2 + i * 5 + 4] == GpuTarget) { celsius = thermal[2 + i * 5 + 3]; break; }
        return ((info[2] & 1) != 0 ? (uint)info[3] : null, null, celsius);
    }
}

internal sealed class AmdDriver : DriverLibrary
{
    private const int InfoSize = 1572, IndexAt = 4, BusAt = 264, DeviceAt = 268, FunctionAt = 272, VendorAt = 276;
    private const int Sensors = 256, ActivityGfx = 19, AsicPower = 23, BoardPower = 73, EdgeTemperature = 8, GfxTemperature = 28;
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate IntPtr Allocate(int size);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CreateFunction(Allocate allocate, int connected, out IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DestroyFunction(IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CountFunction(IntPtr context, out int count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InfoFunction(IntPtr context, IntPtr info, int size);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int LogFunction(IntPtr context, int adapter, [In, Out] int[] output);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ActivityFunction(IntPtr context, int adapter, [In, Out] int[] activity);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PowerFunction(IntPtr context, int adapter, int type, out int power);
    private static readonly Allocate Allocator = size => Marshal.AllocHGlobal(size);
    private IntPtr _context;
    private DestroyFunction? _destroy;
    private CountFunction? _count;
    private InfoFunction? _info;
    private LogFunction? _log;
    private ActivityFunction? _activity;
    private PowerFunction? _power;
    private readonly Dictionary<string, int> _adapters = [];

    protected override string FileName => "atiadlxx.dll";

    protected override bool Start(IntPtr library)
    {
        if (Export<CreateFunction>("ADL2_Main_Control_Create")(Allocator, 1, out _context) != 0 || _context == IntPtr.Zero) return false;
        _destroy = TryExport<DestroyFunction>("ADL2_Main_Control_Destroy");
        _count = Export<CountFunction>("ADL2_Adapter_NumberOfAdapters_Get"); _info = Export<InfoFunction>("ADL2_Adapter_AdapterInfo_Get");
        _log = TryExport<LogFunction>("ADL2_New_QueryPMLogData_Get"); _activity = TryExport<ActivityFunction>("ADL2_Overdrive5_CurrentActivity_Get");
        _power = TryExport<PowerFunction>("ADL2_Overdrive6_CurrentPower_Get");
        return true;
    }

    protected override void Stop()
    {
        if (_context != IntPtr.Zero) { _destroy?.Invoke(_context); _context = IntPtr.Zero; }
    }

    protected override void List()
    {
        _adapters.Clear();
        if (_count!(_context, out int count) != 0 || count <= 0 || count > 256) return;
        var buffer = Marshal.AllocHGlobal(count * InfoSize);
        try
        {
            for (int i = 0; i < count * InfoSize; i += 4) Marshal.WriteInt32(buffer, i, 0);
            if (_info!(_context, buffer, count * InfoSize) != 0) return;
            for (int i = 0; i < count; i++)
            {
                var entry = buffer + i * InfoSize;
                if (Marshal.ReadInt32(entry, VendorAt) is not (0x1002 or 1002)) continue;
                if (GpuReadings.Location((uint)Marshal.ReadInt32(entry, BusAt), (uint)Marshal.ReadInt32(entry, DeviceAt), (uint)Marshal.ReadInt32(entry, FunctionAt)) is { } location)
                    _adapters.TryAdd(location, Marshal.ReadInt32(entry, IndexAt));
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
    protected override void Clear() => _adapters.Clear();

    private int? Index(GpuSample gpu) => gpu.Location is { } location
        ? _adapters.TryGetValue(location, out int index) ? index : null
        : _adapters.Count == 1 ? _adapters.Values.First() : null;
    protected override bool Listed(GpuSample gpu) => Index(gpu) is not null;

    private readonly int[] _output = new int[1 + Sensors * 2], _activityInfo = new int[10];

    protected override (double? Percent, double? Watts, double? Celsius) Sample(GpuSample gpu, double now)
    {
        int adapter = Index(gpu)!.Value;
        double? percent = null, watts = null, celsius = null;
        if (_log is not null)
        {
            var output = _output;
            Array.Clear(output); output[0] = output.Length * 4;
            if (_log(_context, adapter, output) == 0)
            {
                int? Sensor(int sensor) => output[1 + sensor * 2] != 0 ? output[2 + sensor * 2] : null;
                percent = Sensor(ActivityGfx);
                watts = Sensor(BoardPower) is > 0 and var board ? board : Sensor(AsicPower);
                celsius = Sensor(EdgeTemperature) is > 0 and var edge ? edge : Sensor(GfxTemperature);
            }
        }
        if (percent is null && _activity is not null)
        {
            var activity = _activityInfo;
            Array.Clear(activity); activity[0] = activity.Length * 4;
            if (_activity(_context, adapter, activity) == 0) percent = activity[4];
        }
        if (watts is null && _power is not null && _power(_context, adapter, 0, out int power) == 0) watts = power / 256.0;
        if (percent is null && watts is null) Forget();
        return (percent, watts, celsius);
    }
}

internal sealed class IntelDriver : DriverLibrary
{
    private const int PropertiesSize = 320, TelemetrySize = 1024, DoubleType = 9;
    private const int TimeAt = 8, ChipEnergyAt = 32, TemperatureAt = 104, ActivityAt = 128, CardEnergyAt = 384;
    [StructLayout(LayoutKind.Sequential)]
    private struct InitArgs { public uint Size; public byte Version; public uint AppVersion, Flags, SupportedVersion; public Guid ApplicationUid; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InitFunction(ref InitArgs args, out IntPtr api);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CloseFunction(IntPtr api);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int EnumerateFunction(IntPtr api, ref uint count, [Out] IntPtr[]? devices);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PropertiesFunction(IntPtr device, IntPtr properties);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int TelemetryFunction(IntPtr device, [In, Out] byte[] telemetry);
    private IntPtr _api;
    private CloseFunction? _close;
    private EnumerateFunction? _enumerate;
    private PropertiesFunction? _properties;
    private TelemetryFunction? _telemetry;
    private readonly Dictionary<ulong, IntPtr> _devices = [];
    private readonly Dictionary<ulong, (double At, double Busy, double Card, double Chip)> _last = [];
    private readonly byte[] _telemetryData = new byte[TelemetrySize];

    protected override string FileName => "ControlLib.dll";

    protected override bool Start(IntPtr library)
    {
        var args = new InitArgs { Size = (uint)Marshal.SizeOf<InitArgs>(), AppVersion = 1u << 16 | 1, Flags = 1 };
        if (Export<InitFunction>("ctlInit")(ref args, out _api) != 0 || _api == IntPtr.Zero) return false;
        _close = TryExport<CloseFunction>("ctlClose");
        _enumerate = Export<EnumerateFunction>("ctlEnumerateDevices"); _properties = Export<PropertiesFunction>("ctlGetDeviceProperties");
        _telemetry = Export<TelemetryFunction>("ctlPowerTelemetryGet");
        return true;
    }

    protected override void Stop()
    {
        if (_api != IntPtr.Zero) { _close?.Invoke(_api); _api = IntPtr.Zero; }
    }

    protected override void List()
    {
        _devices.Clear();
        uint count = 0;
        if (_enumerate!(_api, ref count, null) != 0 || count == 0 || count > 64) return;
        var devices = new IntPtr[count];
        if (_enumerate(_api, ref count, devices) != 0) return;
        IntPtr properties = Marshal.AllocHGlobal(PropertiesSize), luid = Marshal.AllocHGlobal(8);
        try
        {
            foreach (var device in devices.Take((int)count))
            {
                for (int i = 0; i < PropertiesSize; i += 4) Marshal.WriteInt32(properties, i, 0);
                Marshal.WriteInt64(luid, 0);
                Marshal.WriteInt32(properties, 0, PropertiesSize); Marshal.WriteByte(properties, 4, 2);
                Marshal.WriteIntPtr(properties, 8, luid); Marshal.WriteInt32(properties, 16, 8);
                if (_properties!(device, properties) != 0 || Marshal.ReadInt32(properties, 20) != 1) continue;
                ulong id = (ulong)(uint)Marshal.ReadInt32(luid, 4) << 32 | (uint)Marshal.ReadInt32(luid, 0);
                if (id != 0) _devices.TryAdd(id, device);
            }
        }
        finally { Marshal.FreeHGlobal(properties); Marshal.FreeHGlobal(luid); }
    }
    protected override void Clear() { _devices.Clear(); _last.Clear(); }
    protected override bool Listed(GpuSample gpu) => _devices.ContainsKey(gpu.Luid);

    protected override (double? Percent, double? Watts, double? Celsius) Sample(GpuSample gpu, double now)
    {
        var telemetry = _telemetryData;
        Array.Clear(telemetry);
        BitConverter.TryWriteBytes(telemetry.AsSpan(0), TelemetrySize);
        telemetry[4] = 1;
        if (_telemetry!(_devices[gpu.Luid], telemetry) != 0) { Forget(); return default; }
        double Item(int at) => telemetry[at] != 0 && BitConverter.ToInt32(telemetry, at + 8) == DoubleType ? BitConverter.ToDouble(telemetry, at + 16) : double.NaN;
        var current = (At: Item(TimeAt), Busy: Item(ActivityAt), Card: Item(CardEnergyAt), Chip: Item(ChipEnergyAt));
        bool had = _last.TryGetValue(gpu.Luid, out var last);
        _last[gpu.Luid] = current;
        double? celsius = Item(TemperatureAt) is var heat && !double.IsNaN(heat) ? heat : null;
        if (!had || double.IsNaN(current.At)) return (null, null, celsius);
        double? Rate(double before, double after) => double.IsNaN(before) || double.IsNaN(after) ? null : GpuDriverReadings.Rate(before, last.At, after, current.At);
        return (Rate(last.Busy, current.Busy) * 100, Rate(last.Card, current.Card) ?? Rate(last.Chip, current.Chip), celsius);
    }
}
