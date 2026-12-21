using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using EdgeBar.Core;
using Windows.Devices.Enumeration;
using Windows.Devices.Power;

namespace EdgeBar.Native;

internal sealed class PowerProvider(PdhQuery? pdh, Action stuck) : IDisposable
{
    private const string EnergyPath = @"\Energy Meter(*)\Power", MeterPath = @"\Power Meter(*)\Power";
    private const double Awake = 8, Busy = .03;
    private const int GiveUpAfter = 5;
    private readonly GuardedDevice _device = new(GuardedReading.PowerMeter, SensorGuard.Board, Loc.S("powersensors.power_meter"));
    private bool _added, _available, _stopped;
    private int _empty;
    private bool _everFound;
    private volatile SensorState _state = SensorState.Unknown;
    private readonly Dictionary<string, double> _busyAt = new(StringComparer.OrdinalIgnoreCase);
    private NvidiaSmi? _smi;
    private double _smiStartedAt;
    public SensorState State => _state;

    public bool Prepare(bool wanted)
    {
        if (pdh is null) return false;
        _stopped = SensorGuard.Stopped(_device.Reading, _device.Device);
        if (!wanted || _stopped)
        {
            if (_added) { pdh.Remove(EnergyPath); pdh.Remove(MeterPath); _added = false; }
            return false;
        }
        return SensorGuard.Ask(_device, () =>
        {
            if (!_added) { _added = true; _available = pdh.Add(EnergyPath) | pdh.Add(MeterPath); }
            return _available && pdh.Collect();
        }, stuck);
    }

    public Reading<PowerSample> Sample(bool collected, bool wanted, double now, IReadOnlyList<GpuSample> gpus, Reading<double> discharge, bool hasBattery,
        double? processorWatts = null, double? processorMemory = null, double? bridgeWatts = null, int packages = 1)
    {
        if (!wanted)
        {
            if (_added && pdh is not null) { pdh.Remove(EnergyPath); pdh.Remove(MeterPath); _added = false; }
            _smi?.Dispose(); _smi = null; _busyAt.Clear();
            return Reading<PowerSample>.Unavailable(Why.Waiting);
        }
        Reading<double> system = Reading<double>.Unavailable(""), cpu = system, memory = system;
        if (_available && collected && pdh is not null)
            (system, cpu, memory) = PowerResolver.FromCounters(pdh.Read(EnergyPath), pdh.Read(MeterPath), packages);
        (cpu, memory) = PowerResolver.PackagePower(cpu, memory, packages, processorWatts, processorMemory);
        if (!cpu.HasValue && packages <= 1 && bridgeWatts is { } bridged) cpu = bridged;
        var inputs = new PowerInputs { SystemMeter = system, BatteryDischarge = discharge, Cpu = cpu, ProcessorPackages = packages, Memory = memory, Gpus = ReadGpus(gpus, now) };
        var power = PowerResolver.Resolve(inputs);
        if (power.HasValue) { _empty = 0; _everFound = true; _state = SensorState.Found; }
        else if (!_everFound && (collected || pdh is null || _stopped) && ++_empty >= GiveUpAfter && !gpus.Any(gpu => gpu.Name?.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) == true
            || gpu.Kind != GpuKind.Integrated && gpu.VendorId is GpuDriverReadings.Amd or GpuDriverReadings.Intel))
            _state = SensorState.None;
        return power;
    }

    private List<GpuPowerInput> ReadGpus(IReadOnlyList<GpuSample> gpus, double now)
    {
        var read = new List<GpuPowerInput>();
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var gpu in gpus)
        {
            string name = gpu.Name ?? "GPU";
            if (gpu.DriverWatts is { } watts)
            {
                read.Add(new GpuPowerInput(name, watts, GpuDriverReadings.SourceName(gpu.VendorId)));
                continue;
            }
            if (gpu.VendorId != GpuDriverReadings.Nvidia && !(gpu.VendorId == 0 && name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))) continue;
            int ordinal = seen.GetValueOrDefault(name); seen[name] = ordinal + 1;
            string key = name + "#" + ordinal;
            if (gpu.EngineUsage >= Busy) _busyAt[key] = now;
            if (!_busyAt.TryGetValue(key, out var last) || now - last > Awake)
            {
                read.Add(new GpuPowerInput(name, Reading<double>.Unavailable(Loc.S("powersensors.idle"))));
                continue;
            }
            if (_smi is not null && PowerResolver.RestartDue(_smi.Ended, now, _smiStartedAt)) { _smi.Dispose(); _smi = null; }
            if (_smi is null) { _smi = new NvidiaSmi(); _smiStartedAt = now; }
            read.Add(new GpuPowerInput(name, _smi.Read(GpuDriverReadings.Bus(gpu.Location), name, ordinal)));
        }
        if (_smi is not null && _busyAt.Values.All(at => now - at > Awake)) { _smi.Dispose(); _smi = null; }
        return read;
    }

    public void Dispose() { _smi?.Dispose(); _smi = null; }
}

internal sealed class NvidiaSmi : IDisposable
{
    private readonly Process? _process;
    private readonly IntPtr _job;
    private readonly object _lock = new();
    private List<(uint? Bus, string Name, double? Watts)> _ready = [], _batch = [];
    private long _lastLine, _readyAt;
    private readonly string? _failure;

    public NvidiaSmi()
    {
        string? path = new[] { Environment.SystemDirectory, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI") }
            .Select(folder => Path.Combine(folder, "nvidia-smi.exe")).FirstOrDefault(File.Exists);
        if (path is null) { _failure = Loc.S("powersensors.no_nvidia_driver_tool"); return; }
        try
        {
            var start = new ProcessStartInfo(path, "--query-gpu=pci.bus_id,name,power.draw --format=csv,noheader,nounits -l 1")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = Path.GetDirectoryName(path)!
            };
            _process = Process.Start(start);
            if (_process is null) { _failure = Loc.S("powersensors.did_not_start"); return; }
            _job = CreateJobObjectW(IntPtr.Zero, null);
            if (_job != IntPtr.Zero)
            {
                int size = IntPtr.Size == 8 ? 144 : 112;
                var info = Marshal.AllocHGlobal(size);
                try
                {
                    for (int i = 0; i < size; i += 8) Marshal.WriteInt64(info, i, 0);
                    Marshal.WriteInt32(info, 16, 0x2000);
                    if (SetInformationJobObject(_job, 9, info, (uint)size)) AssignProcessToJobObject(_job, _process.Handle);
                }
                finally { Marshal.FreeHGlobal(info); }
            }
            _process.OutputDataReceived += (_, e) => { if (e.Data is { Length: > 0 } line) Line(line); };
            _process.BeginOutputReadLine();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            MonitorLog.Note("nvidia power", ex); _failure = Loc.S("powersensors.did_not_start");
        }
    }

    private void Line(string line)
    {
        int first = line.IndexOf(','), comma = line.LastIndexOf(',');
        if (first <= 0 || comma <= first) return;
        uint? bus = NvidiaSmiBus(line[..first].Trim());
        string name = line[(first + 1)..comma].Trim();
        double? watts = double.TryParse(line[(comma + 1)..].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;
        long now = Stopwatch.GetTimestamp();
        lock (_lock)
        {
            if (_batch.Count > 0 && (now - _lastLine) * 1000 / Stopwatch.Frequency > 400) { _ready = _batch; _readyAt = _lastLine; _batch = []; }
            _batch.Add((bus, name, watts)); _lastLine = now;
            if (_ready.Count == 0 || _readyAt == 0) { _ready = [.. _batch]; _readyAt = now; }
        }
    }

    public bool Ended => _failure is not null || _process is { HasExited: true };

    public Reading<double> Read(uint? bus, string adapter, int ordinal)
    {
        if (_failure is not null) return Reading<double>.Unavailable(_failure);
        if (_process is { HasExited: true }) return Reading<double>.Unavailable(Loc.S("powersensors.stopped"));
        List<(uint? Bus, string Name, double? Watts)> ready; long at;
        lock (_lock) { ready = _ready; at = _readyAt; }
        if (ready.Count == 0) return Reading<double>.Unavailable(Loc.S("powersensors.starting"));
        if ((Stopwatch.GetTimestamp() - at) * 1000 / Stopwatch.Frequency > 4000) return Reading<double>.Unavailable(Loc.S("powersensors.stale"));
        if (bus is not null && ready.FindIndex(line => line.Bus == bus) is var on and >= 0)
            return ready[on].Watts is { } watts && PowerResolver.Plausible(watts) ? watts : Reading<double>.Unavailable(Loc.S("power.no_power_data"));
        return PowerResolver.PickGpu(ready.ConvertAll(line => (line.Name, line.Watts)), adapter, ordinal);
    }

    private static uint? NvidiaSmiBus(string id)
    {
        var parts = id.Split(':');
        return parts.Length == 3 && uint.TryParse(parts[1], System.Globalization.NumberStyles.AllowHexSpecifier, null, out uint bus) ? bus : null;
    }

    public void Dispose()
    {
        try
        {
            if (_process is { HasExited: false }) { _process.Kill(); _process.WaitForExit(1000); }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { MonitorLog.Note("nvidia power", ex); }
        _process?.Dispose();
        if (_job != IntPtr.Zero) CloseHandle(_job);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObjectW(IntPtr attributes, string? name);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr job, int informationClass, IntPtr information, uint length);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}

internal sealed class BatteryProvider
{
    private const int Relist = 60;
    private readonly List<Windows.Devices.Power.Battery> _batteries = [];
    private int _sinceList = Relist, _unusable;
    private volatile SensorState _state = SensorState.Unknown;
    public SensorState State => _state;
    public bool Present => _state == SensorState.Found;

    public static bool SystemHasBattery => GetSystemPowerStatus(out var status) && status.BatteryFlag is not (128 or 255);
    public static Reading<BatterySample> Quick()
    {
        if (!GetSystemPowerStatus(out var status) || status.BatteryFlag is 128 or 255 || status.BatteryLifePercent > 100) return Reading<BatterySample>.Unavailable(BatteryModel.NoBattery);
        bool? ac = status.ACLineStatus switch { 0 => false, 1 => true, _ => null };
        var cell = new BatteryCell("system", null, null, null, null, (status.BatteryFlag & 8) != 0, ac == false);
        return BatteryModel.Build(new BatteryInputs([cell], ac, (status.SystemStatusFlag & 1) != 0, BatteryModel.ModeOf(Overlay()), status.BatteryLifePercent,
            status.BatteryLifeTime != uint.MaxValue ? TimeSpan.FromSeconds(status.BatteryLifeTime) : null));
    }

    public static bool OnMains => GetSystemPowerStatus(out var status) && status.ACLineStatus == 1;

    public (BatteryInputs Inputs, Reading<BatterySample> Sample) Sample()
    {
        var status = SystemStatus();
        bool systemBattery = status.BatteryFlag is not (128 or 255);
        if (systemBattery)
        {
            if (_sinceList++ >= Relist) List();
        }
        else if (_batteries.Count > 0)
        {
            _batteries.Clear();
            _sinceList = Relist;
        }
        var cells = new List<BatteryCell>(_batteries.Count);
        foreach (var battery in _batteries)
        {
            try
            {
                var report = battery.GetReport();
                if (report.Status == Windows.System.Power.BatteryStatus.NotPresent) continue;
                cells.Add(new BatteryCell(battery.DeviceId ?? "", report.RemainingCapacityInMilliwattHours, report.FullChargeCapacityInMilliwattHours,
                    report.DesignCapacityInMilliwattHours, report.ChargeRateInMilliwatts, report.Status == Windows.System.Power.BatteryStatus.Charging,
                    report.Status == Windows.System.Power.BatteryStatus.Discharging));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { MonitorLog.Note("battery", ex); }
        }
        var inputs = new BatteryInputs(cells, status.AcOnline, status.Saver, BatteryModel.ModeOf(Overlay()), status.Percent, status.Remaining);
        if (cells.Count == 0 && systemBattery && status.Percent is not null)
            inputs = inputs with { Cells = [new BatteryCell("system", null, null, null, null, (status.BatteryFlag & 8) != 0, status.AcOnline == false)] };
        var sample = BatteryModel.Build(inputs);
        if (sample.HasValue) { _unusable = 0; _state = SensorState.Found; }
        else if (cells.Count == 0 && !systemBattery) _state = SensorState.None;
        else if (_state != SensorState.Found && ++_unusable >= 5) _state = SensorState.None;
        return (inputs, sample);
    }

    private void List()
    {
        _sinceList = 0;
        try
        {
            var found = DeviceInformation.FindAllAsync(Windows.Devices.Power.Battery.GetDeviceSelector()).AsTask().GetAwaiter().GetResult();
            var batteries = new List<Windows.Devices.Power.Battery>();
            foreach (var info in found)
                if (Windows.Devices.Power.Battery.FromIdAsync(info.Id).AsTask().GetAwaiter().GetResult() is { } battery) batteries.Add(battery);
            _batteries.Clear(); _batteries.AddRange(batteries);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            MonitorLog.Note("battery", ex);
        }
    }

    private static (bool? AcOnline, byte BatteryFlag, double? Percent, TimeSpan? Remaining, bool Saver) SystemStatus()
    {
        if (!GetSystemPowerStatus(out var status)) return (null, 255, null, null, false);
        return (status.ACLineStatus switch { 0 => false, 1 => true, _ => null }, status.BatteryFlag, status.BatteryLifePercent <= 100 ? status.BatteryLifePercent : null,
            status.BatteryLifeTime != uint.MaxValue ? TimeSpan.FromSeconds(status.BatteryLifeTime) : null, (status.SystemStatusFlag & 1) != 0);
    }

    private static readonly Lock OverlayGate = new();
    private static readonly ModeChanged OnModeChanged = (_, _) => Interlocked.Increment(ref _modeChanges);
    private static int _modeChanges;
    private static bool _modeWatched, _modeTried;
    private static (Guid Scheme, int At)? _overlay;
    private static Guid Overlay()
    {
        lock (OverlayGate)
        {
            try
            {
                if (!_modeTried) { _modeTried = true; _modeWatched = PowerRegisterForEffectivePowerModeNotifications(1, OnModeChanged, IntPtr.Zero, out _) == 0; }
                int changes = Volatile.Read(ref _modeChanges);
                if (_modeWatched && _overlay is { } known && known.At == changes) return known.Scheme;
                var scheme = PowerGetEffectiveOverlayScheme(out var read) == 0 ? read : Guid.Empty;
                _overlay = (scheme, changes);
                return scheme;
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return Guid.Empty; }
        }
    }
    private delegate void ModeChanged(int mode, IntPtr context);

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public uint BatteryLifeTime, BatteryFullLifeTime; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
    [DllImport("powrprof.dll")] private static extern uint PowerGetEffectiveOverlayScheme(out Guid scheme);
    [DllImport("powrprof.dll")] private static extern int PowerRegisterForEffectivePowerModeNotifications(uint version, ModeChanged callback, IntPtr context, out IntPtr registration);
}
