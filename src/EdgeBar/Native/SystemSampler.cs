using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar.Native;

// (https://github.com/Nongfsq/ftop, MIT License; see ThirdPartyNotices.txt): one provider per module keeps the counters
internal sealed class SystemSampler : IDisposable
{
    private const int PrimeMilliseconds = 210;
    public const int HistoryLength = 60;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _linger;
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _lifetime = new();
    private int _readers;
    private Thread? _thread;
    private int _generation;
    private volatile bool _wanted, _disposed, _listProcesses, _primeProcesses, _primeCounters;
    private volatile bool _keepCaches;
    private volatile int _processBufferLingerMilliseconds = (int)MemoryPlan.Balanced.ReadingsLinger.TotalMilliseconds;
    private long _stoppedListingAt;
    private bool _processCachesCleared;
    private volatile int _intervalMilliseconds = 1000;
    private PdhQuery? _cpuPdh, _gpuPdh;
    private DiskActivityReader? _disks;
    private CpuProvider? _cpu;
    private GpuProvider? _gpu;
    private GpuDrivers? _drivers;
    private SensorClient? _sensors;
    private readonly MonitorBridgeReader _bridges = new();
    private const double HeatHold = 30;
    private double _processorHeatUntil = double.NegativeInfinity, _driverHeatUntil = double.NegativeInfinity;
    private bool _processorHeat;
    private ThermalZones? _zones;
    private GpuTemperatures? _gpuTemperatures;
    private readonly StorageReader _storage = new();
    private volatile bool _readCpu = true, _readMemory = true, _readNetwork = true;
    private volatile bool _temperatures, _storageWanted, _driveTemperatures, _driveActivity, _powerWanted, _batteryWanted, _gpuWanted;
    private volatile GpuUsageSource _gpuUsage;
    public GpuUsageSource GpuUsage { set => _gpuUsage = value; }
    private volatile TrafficPeriod _trafficPeriod;
    public TrafficPeriod TrafficPeriod { set => _trafficPeriod = value; }
    private PowerProvider? _power;
    private BatteryProvider? _battery;
    private readonly int _packages = ProcessorPackages.Count;
    private readonly Queue<double> _powerHistory = new(HistoryLength);
    private readonly PowerStats _powerStats = new(HistoryLength);
    private PowerSource? _powerSource;
    private readonly PowerTrail _cpuPower = new(HistoryLength), _gpuPower = new(HistoryLength);
    private readonly FrameRates _frames = new();
    private readonly NetworkProvider _network = new();
    private readonly TrafficRecord _traffic = new();
    private readonly ProcessProvider _processes = new();
    private Reading<ProcessList> _lastProcesses = Reading<ProcessList>.Unavailable(Why.Waiting);
    private const double ProcessSeconds = 1.5;
    private double _processesAt = double.NegativeInfinity;
    private const double ShortestCounterSeconds = .2;
    private double _cpuAt = double.NegativeInfinity, _gpuAt = double.NegativeInfinity;
    private double _gpuJoinedAt = double.NegativeInfinity;
    private Reading<CpuSample> _lastCpu = Reading<CpuSample>.Unavailable(Why.Waiting);
    private Reading<IReadOnlyList<GpuSample>> _lastGpus = Reading<IReadOnlyList<GpuSample>>.Unavailable(Why.Waiting);
    private readonly Queue<(double Down, double Up)> _history = new(HistoryLength);
    private readonly Queue<double> _cpuHistory = new(HistoryLength);
    private readonly Dictionary<ulong, Queue<double>> _gpuHistories = [];
    private readonly Func<(string? Key, string? Name)> _gpuChoice;
    private ulong _autoGpu;

    public SystemSampler(Dispatcher dispatcher, Func<(string? Key, string? Name)> gpuChoice)
    {
        _dispatcher = dispatcher; _gpuChoice = gpuChoice;
        _linger = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = MemoryPlan.For(MemoryMode.Balanced).ReadingsLinger };
        _linger.Tick += (_, _) => { _linger.Stop(); _wanted = false; Latest = null; if (!_disposed) _wake.Set(); };
    }

    public MonitorSnapshot? Latest { get; private set; }
    public bool Resting => !_wanted;
    public event Action<MonitorSnapshot>? Updated;
    public event Action<string, string>? GpuKeyUpgraded;
    public bool HoldProcesses { get => _processes.Hold; set => _processes.Hold = value; }

    public void UsePlan(MemoryPlan plan)
    {
        _linger.Interval = plan.ReadingsLinger;
        _processBufferLingerMilliseconds = (int)plan.ReadingsLinger.TotalMilliseconds;
        _keepCaches = plan.KeepCaches;
    }

    public void Warm() { if (!_disposed && _thread is null) StartThread(0); }

    public void SetDemand(bool wanted, int intervalSeconds, bool processes, bool immediate = false)
    {
        if (_disposed) return;
        _intervalMilliseconds = Math.Clamp(intervalSeconds, 1, 2) * 1000;
        bool listing = _listProcesses;
        bool willList = wanted && processes;
        if (listing && !willList) Volatile.Write(ref _stoppedListingAt, Environment.TickCount64);
        _listProcesses = willList;
        if (_listProcesses && !listing && _wanted) { _primeProcesses = true; _wake.Set(); }
        if (!wanted && immediate) { _linger.Stop(); _wanted = false; Latest = null; _wake.Set(); return; }
        if (!wanted) { if (_wanted && !_linger.IsEnabled) _linger.Start(); return; }
        _linger.Stop();
        if (_wanted) return;
        _wanted = true;
        if (_thread is null) StartThread(0);
        else _wake.Set();
    }

    private void StartThread(int generation)
    {
        lock (_lifetime)
        {
            if (_disposed) return;
            var thread = new Thread(() =>
            {
                try { Run(generation); }
                finally
                {
                    lock (_lifetime)
                        if (--_readers == 0 && _disposed) ReleaseShared();
                }
            }) { IsBackground = true, Name = "EdgeBar system monitor", Priority = ThreadPriority.BelowNormal };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            _thread = thread;
            _readers++;
        }
    }

    private void Replace(int generation)
    {
        if (_disposed || Interlocked.CompareExchange(ref _generation, generation + 1, generation) != generation) return;
        StartThread(generation + 1);
    }

    private const double CpuGapSeconds = 3;
    private volatile bool _networkRestart, _cpuRestart;
    private double _cpuOffAt;
    private void CpuOff(double now) { if (!_cpuRestart) Volatile.Write(ref _cpuOffAt, now); _cpuRestart = true; }
    public void SetReads(bool cpu, bool memory, bool network)
    {
        if (_readNetwork && !network) _networkRestart = true;
        if (_readCpu && !cpu) CpuOff(Now());
        _readCpu = cpu; _readMemory = memory; _readNetwork = network;
    }
    public void SetExtras(bool temperatures, bool storage, bool driveTemperatures, bool power = false, bool battery = false, bool frames = false, bool gpu = false, bool driveActivity = false)
    {
        if (_disposed) return;
        _frames.Want(frames);
        bool newly = power && !_powerWanted || gpu && !_gpuWanted || storage && driveActivity && !_driveActivity;
        _temperatures = temperatures; _storageWanted = storage; _driveTemperatures = storage && driveTemperatures; _driveActivity = storage && driveActivity;
        _powerWanted = power; _batteryWanted = power || battery;
        _gpuWanted = gpu || power;
        if (newly && _wanted && _thread is not null) { _primeCounters = true; _wake.Set(); }
        if (storage && (_storage.Drives == SensorState.Unknown || _driveTemperatures && _storage.Temperatures == SensorState.Unknown)) _storage.Start(_driveTemperatures);
    }
    public SensorState CpuSensor => Now() < Volatile.Read(ref _processorHeatUntil) ? SensorState.Found : _zones?.State ?? SensorState.Unknown;
    public SensorState GpuSensor => Now() < Volatile.Read(ref _driverHeatUntil) ? SensorState.Found : _gpuTemperatures?.State ?? SensorState.Unknown;
    public SensorState DriveSensor => _storage.Temperatures;
    public SensorState StorageState => _storage.Drives;
    public int StorageCount => _storage.Count;
    public SensorState DiskActivitySensor => _disks?.State ?? SensorState.Unknown;
    public SensorState PowerSensor => _power?.State ?? SensorState.Unknown;
    public SensorState BatterySensor => _battery?.State ?? SensorState.Unknown;
    public SensorState FramesSensor => _frames.State;

    private void Run(int generation)
    {
        static PdhQuery? Query()
        {
            try { return new PdhQuery(); }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { MonitorLog.Note("performance counters", ex); return null; }
        }
        Action stuck = () => Replace(generation);
        using var cpuPdh = _cpuPdh = Query();
        using var gpuPdh = _gpuPdh = Query();
        using var zonesPdh = Query();
        using var meterPdh = Query();
        using var diskPdh = Query();
        _disks = new DiskActivityReader(diskPdh);
        _cpu = new CpuProvider(_cpuPdh);
        _gpu = new GpuProvider(_gpuPdh);
        using var drivers = _drivers = new GpuDrivers(stuck);
        using var sensors = _sensors = new SensorClient();
        _zones = new ThermalZones(zonesPdh, stuck);
        using var power = _power = new PowerProvider(meterPdh, stuck);
        using var temperatures = _gpuTemperatures = new GpuTemperatures(stuck);
        bool primed = false, first = false, holdGpu = false;
        bool replacing = generation > 0;
        while (!_disposed && Volatile.Read(ref _generation) == generation)
        {
            try
            {
                if (!_wanted)
                {
                    if (!_cpu!.Attached) { AttachCounters(); if (_gpuWanted) _gpu!.Describe(); }
                    primed = false; replacing = false; Rest(); _wake.WaitOne(); continue;
                }
                bool primeCounters = _primeCounters;
                _primeCounters = false;
                if (!primed || _primeProcesses || primeCounters)
                {
                    bool primeProcesses = _primeProcesses;
                    _primeProcesses = false;
                    if (!primed)
                    {
                        _bridges.Rescan();
                        var early = Collect(listProcesses: true);
                        if (!replacing) { ForgetWindowed(); Publish(early.WithoutWindowed(Why.Waiting)); }
                        replacing = false; holdGpu = false;
                    }
                    else
                    {
                        holdGpu = !(primeCounters && PrimeCounters());
                        if (_listProcesses && (primeProcesses || !_lastProcesses.HasValue)) _processes.Sample(Now());
                    }
                    primed = true; first = true;
                    Pause(PrimeMilliseconds);
                    continue;
                }
                bool wasFirst = first;
                var snapshot = Collect(listProcesses: first, holdGpu);
                first = false; holdGpu = false;
                if (_disposed) break;
                Publish(snapshot, urgent: wasFirst);
                if (_processes.Resolve() is { } named)
                {
                    _lastProcesses = named;
                    Publish(snapshot with { Processes = named });
                }
                if (!_cpu!.Attached) { AttachCounters(); _primeCounters = true; if (_listProcesses) _primeProcesses = true; continue; }
                Pause(_intervalMilliseconds);
            }
            catch (ReadingAbandoned) { return; }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                MonitorLog.Note("sampler", ex);
                _wake.WaitOne(_intervalMilliseconds);
            }
        }
    }

    private static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    private void Publish(MonitorSnapshot snapshot, bool urgent = false) => _dispatcher.BeginInvoke(urgent ? DispatcherPriority.DataBind : DispatcherPriority.Background, () =>
    {
        if (_disposed || !_wanted) return;
        Latest = WithGpu(snapshot, Volatile.Read(ref _autoGpu), out _);
        Updated?.Invoke(Latest);
    });

    private void AttachCounters()
    {
        _cpu!.Attach();
        _cpuAt = Now();
    }

    private void Pause(int milliseconds)
    {
        double end = Now() + milliseconds / 1000.0;
        for (double left; (left = end - Now()) > 0;)
            if (_wake.WaitOne(TimeSpan.FromSeconds(left)) && (_disposed || !_wanted || _primeProcesses || _primeCounters)) return;
    }

    private void Rest()
    {
        ForgetWindowed();
        _network.Forget();
        _gpu?.Want(false);
        _zones?.Sample(false, 0);
        _sensors?.Close();
        _power!.Sample(false, false, 0, [], default, false); _storage.Rest(); _bridges.Rest(); _disks?.Rest();
        _lastProcesses = Reading<ProcessList>.Unavailable(Why.Waiting);
        _lastCpu = Reading<CpuSample>.Unavailable(Why.Waiting);
        _lastGpus = Reading<IReadOnlyList<GpuSample>>.Unavailable(Why.Waiting);
        _processes.Forget();
        if (!_keepCaches) { _processes.Dispose(); ProcessIcons.Clear(); _processCachesCleared = true; }
        _cpu!.Forget();
    }

    private void ForgetWindowed()
    {
        _history.Clear(); _cpuHistory.Clear(); _gpuHistories.Clear(); _powerHistory.Clear(); _powerStats.Reset(); _powerSource = null; _cpuPower.Clear(); _gpuPower.Clear();
    }

    private bool PrimeCounters()
    {
        if (!_cpu!.Attached) return false;
        _power!.Prepare(_powerWanted);
        _disks!.Sample(_driveActivity);
        _zones!.Sample(_temperatures && !_processorHeat, Now());
        if (!_gpu!.Want(_gpuWanted)) return false;
        _gpuPdh?.Collect(); _gpuJoinedAt = _gpuAt = Now();
        return true;
    }

    private MonitorSnapshot Collect(bool listProcesses, bool holdGpu = false)
    {
        double now = Now();
        bool counters = _cpu!.Attached;
        bool meter = _power!.Prepare(_powerWanted && counters);
        bool gpuJoined = _gpu!.Want(_gpuWanted && counters);
        if (gpuJoined) _gpuJoinedAt = now;
        double gpuMinStep = _listProcesses || listProcesses || !_lastGpus.HasValue ? ShortestCounterSeconds : 1.85;
        bool cpuSoon = now - _cpuAt < ShortestCounterSeconds;
        bool gpuSoon = now - _gpuAt < gpuMinStep || holdGpu && !gpuJoined && _gpuWanted && _gpuAt > _gpuJoinedAt && _lastGpus.HasValue;
        bool readCpu = _readCpu;
        bool cpuCollected = readCpu && !cpuSoon && counters && _cpuPdh?.Collect() == true;
        bool gpuCollected = !gpuSoon && _gpuWanted && counters && _gpuPdh?.Collect() == true;
        if (!cpuSoon) _cpuAt = now;
        if (!gpuSoon) _gpuAt = now;
        if (!_readNetwork || _networkRestart) { _networkRestart = false; _network.Forget(); _history.Clear(); }
        var network = _readNetwork ? _network.Sample(now) : Reading<NetworkSample>.Unavailable(Why.Waiting);
        if (_readNetwork)
        {
            var period = _trafficPeriod;
            _traffic.Refresh(period, now);
            if (network.TryGet(out var withRates) && _traffic.For(period) is { } moved)
                network = Reading<NetworkSample>.Of(withRates with { DownTotalBytes = moved.Received, UpTotalBytes = moved.Sent, TotalPeriod = period });
        }
        if (network.TryGet(out var rates))
        {
            if (_history.Count == HistoryLength) _history.Dequeue();
            _history.Enqueue((rates.DownBytesPerSecond, rates.UpBytesPerSecond));
        }
        bool temperatures = _temperatures;
        if (!readCpu) CpuOff(now);
        bool cpuStart = readCpu && _cpuRestart && !cpuSoon;
        bool cpuPrime = cpuStart && now - Volatile.Read(ref _cpuOffAt) > CpuGapSeconds;
        if (cpuStart) _cpuRestart = false;
        var cpu = !readCpu ? Reading<CpuSample>.Unavailable(Why.Waiting) : cpuPrime ? PrimeCpu(cpuCollected) : cpuSoon ? _lastCpu : _cpu!.Sample(cpuCollected);
        bool listing = _listProcesses;
        bool sampleProcesses = listing && (listProcesses || !_lastProcesses.HasValue || now - _processesAt >= ProcessSeconds);
        bool needHeldShares = gpuSoon && sampleProcesses && _gpuWanted && _lastGpus.HasValue && _gpu.ProcessUsage is null;
        var gpus = gpuSoon && !needHeldShares ? _lastGpus : _gpu.Sample(gpuCollected || needHeldShares, sampleProcesses);
        _lastCpu = cpu; _lastGpus = gpus;
        if (!listing)
        {
            _lastProcesses = Reading<ProcessList>.Unavailable(Why.Waiting);
            _processes.Forget();
            if (!_keepCaches && !_processCachesCleared && Environment.TickCount64 - Volatile.Read(ref _stoppedListingAt) >= _processBufferLingerMilliseconds)
            {
                _processes.Dispose();
                ProcessIcons.Clear();
                _processCachesCleared = true;
            }
        }
        else if (sampleProcesses)
        {
            _processCachesCleared = false;
            _lastProcesses = _processes.Sample(now, _gpu.ProcessUsage, _gpu.ProcessUsageReadable, name: !listProcesses); _processesAt = now;
        }
        if (_zones!.Sample(temperatures && !_processorHeat && counters, now) is { } zone) cpu = cpu.Map(sample => sample with { Temperature = zone.Celsius, TemperatureZone = zone.Zone });
        bool servicePower = _powerWanted && _packages <= 1;
        bool needProcessorSensors = temperatures || servicePower;
        var report = _sensors!.Read(needProcessorSensors, now) is { Status: SensorStatus.Ok } ok ? ok : null;
        var bridge = temperatures && report?.Package is null || servicePower && report?.PackageWatts is null ? _bridges.Read(now) : default;
        if (!needProcessorSensors) _bridges.Rest();
        if (temperatures && report?.Package is { } package)
            cpu = cpu.Map(sample => sample with
            {
                Temperature = package, TemperatureZone = null, TemperatureSource = CpuTemperatureSource.Processor,
                CoreTemperatures = report.Cores, CoreTemperaturesAreCcds = report.CoresAreCcds
            });
        else if (temperatures && bridge.Celsius is { } bridged)
            cpu = cpu.Map(sample => sample with { Temperature = bridged, TemperatureZone = null, TemperatureSource = bridge.Source });
        _processorHeat = temperatures && cpu.OrDefault?.TemperatureSource is not null and not CpuTemperatureSource.Zone;
        if (_processorHeat) Volatile.Write(ref _processorHeatUntil, now + HeatHold);
        IReadOnlyList<StorageDrive> storage = _storageWanted ? _storage.Sample(now, _driveTemperatures) : [];
        var activity = _disks!.Sample(_driveActivity && counters);
        if (storage.Count > 0) storage = DiskActivities.With(storage, activity);
        Remember(_cpuHistory, cpu.OrDefault?.Usage);
        var adapters = gpus.TryGet(out var read) ? Remember(_drivers!.Read(read, now, temperatures, _gpuUsage, _powerWanted)) : [];
        if (!_gpuWanted) _gpuHistories.Clear();
        var power = Reading<PowerSample>.Unavailable(Why.Waiting);
        var battery = Reading<BatterySample>.Unavailable(Why.Waiting);
        bool powerWanted = _powerWanted, batteryWanted = _batteryWanted;
        if (batteryWanted)
        {
            try
            {
                _battery ??= new BatteryProvider();
                var (batteryInputs, batterySample) = _battery.Sample();
                battery = batterySample;
                if (powerWanted && counters)
                {
                    power = _power!.Sample(meter, true, now, adapters, BatteryModel.Discharge(batteryInputs, batterySample), _battery.Present,
                        report?.PackageWatts, report?.MemoryWatts, bridge.Watts, packages: _packages);
                    if (power.TryGet(out var drawn))
                    {
                        if (_powerHistory.Count == HistoryLength) _powerHistory.Dequeue();
                        if (_powerSource is { } last && last != drawn.Source) _powerStats.Reset();
                        _powerSource = drawn.Source;
                        _powerHistory.Enqueue(drawn.Watts); _powerStats.Add(drawn.Watts, now);
                        if (PowerResolver.PartWatts(drawn, "cpu") is { } cpuWatts) _cpuPower.Add(cpuWatts, now);
                        if (PowerResolver.PartWatts(drawn, "gpu") is { } gpuWatts) _gpuPower.Add(gpuWatts, now);
                    }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                MonitorLog.Note("battery and power", ex);
                power = Reading<PowerSample>.Unavailable(ex.Message); battery = Reading<BatterySample>.Unavailable(ex.Message);
            }
        }
        if (!powerWanted)
        {
            if (_powerHistory.Count > 0) { _powerHistory.Clear(); _powerStats.Reset(); }
            _powerSource = null;
            _cpuPower.Clear(); _gpuPower.Clear();
            _power!.Sample(false, false, now, [], default, false);
        }
        var frames = _frames.Sample(now);
        if (frames.TryGet(out var drawing) && drawing.Path is { } program) ProcessIcons.Prepare(program);
        var snapshot = new MonitorSnapshot(DateTimeOffset.Now, Environment.ProcessorCount, cpu, _readMemory ? MemoryProvider.Sample() : Reading<MemorySample>.Unavailable(Why.Waiting), network,
            Reading<GpuSample>.Unavailable(gpus.Reason), _lastProcesses)
        {
            DownHistory = _history.Select(reading => reading.Down).ToArray(), UpHistory = _history.Select(reading => reading.Up).ToArray(),
            CpuHistory = _cpuHistory.ToArray(), Gpus = adapters, Storage = storage,
            Power = power, Battery = battery, PowerHistory = _powerHistory.ToArray(),
            PowerSummary = _powerStats.Summary(now),
            CpuPower = _cpuPower.Track(now), GpuPower = _gpuPower.Track(now),
            Frames = frames
        };
        var shown = WithGpu(snapshot, _autoGpu, out bool automatic);
        if (automatic && shown.Gpu.TryGet(out var gpu)) Volatile.Write(ref _autoGpu, gpu.Luid);
        return temperatures ? WithTemperature(shown, now) : shown;
    }
    private Reading<CpuSample> PrimeCpu(bool collected) { _cpu!.Prime(collected); return Reading<CpuSample>.Unavailable(Why.Waiting); }
    private MonitorSnapshot WithTemperature(MonitorSnapshot snapshot, double now)
    {
        if (!snapshot.Gpu.TryGet(out var gpu)) return snapshot;
        var working = snapshot.Gpus.Where(adapter => adapter.EngineUsage > 0).Select(adapter => GpuReadings.LuidText(adapter.Luid)).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var adapter in snapshot.Gpus) names.TryAdd(GpuReadings.LuidText(adapter.Luid), adapter.Name ?? "GPU");
        if (_gpuTemperatures!.ReadFor(GpuReadings.LuidText(gpu.Luid), working, names, now) is not { } heat)
        {
            if (gpu.DriverTemperature is not { } own) return snapshot;
            Volatile.Write(ref _driverHeatUntil, now + HeatHold);
            return snapshot with { Gpu = gpu with { Temperature = own } };
        }
        var from = heat.Adapter == GpuReadings.LuidText(gpu.Luid) ? null : snapshot.Gpus.FirstOrDefault(adapter => GpuReadings.LuidText(adapter.Luid) == heat.Adapter);
        return snapshot with
        {
            Gpu = gpu with
            {
                Temperature = heat.Celsius,
                TemperatureFrom = from is null ? null : from.Name ?? "GPU",
                TemperatureKind = from is null ? null : GpuChoice.KindName(from.Kind) is { Length: > 0 } kind ? kind : Temperatures.AdapterKind(from.DedicatedTotal ?? 0)
            }
        };
    }
    private List<GpuSample> Remember(IReadOnlyList<GpuSample> gpus)
    {
        var adapters = new List<GpuSample>(gpus.Count);
        foreach (var gpu in gpus)
        {
            if (!_gpuHistories.TryGetValue(gpu.Luid, out var history)) _gpuHistories[gpu.Luid] = history = new Queue<double>(HistoryLength);
            Remember(history, gpu.Usage);
            adapters.Add(gpu with { History = history.ToArray() });
        }
        if (_gpuHistories.Count > adapters.Count)
            foreach (var luid in _gpuHistories.Keys.ToList()) if (!adapters.Exists(gpu => gpu.Luid == luid)) _gpuHistories.Remove(luid);
        return adapters;
    }
    private MonitorSnapshot WithGpu(MonitorSnapshot snapshot, ulong previousAuto, out bool automatic)
    {
        var (key, name) = _gpuChoice();
        if (GpuChoice.Resolve(snapshot.Gpus, key, name, previousAuto, out automatic, out var upgrade) is not { } gpu) return snapshot;
        if (upgrade is not null) _dispatcher.BeginInvoke(DispatcherPriority.Background, () => GpuKeyUpgraded?.Invoke(key!, upgrade));
        if (snapshot.Gpu.TryGet(out var shown) && shown.Luid == gpu.Luid) gpu = shown;
        return snapshot with { Gpu = gpu, GpuHistory = gpu.History };
    }
    public void ShowGpuChoice()
    {
        if (_disposed || Latest is not { } latest) return;
        Latest = WithGpu(latest, Volatile.Read(ref _autoGpu), out _);
        Updated?.Invoke(Latest);
    }
    private static void Remember(Queue<double> history, double? usage)
    {
        if (usage is not { } value) return;
        if (history.Count == HistoryLength) history.Dequeue();
        history.Enqueue(Math.Clamp(value, 0, 1));
    }

    public void Dispose()
    {
        Thread? thread;
        lock (_lifetime)
        {
            if (_disposed) return;
            _disposed = true; _wanted = false;
            _wake.Set();
            if (_readers == 0) ReleaseShared();
            thread = _thread;
        }
        _linger.Stop();
        _frames.Dispose();
        thread?.Join(1000);
    }
    private void ReleaseShared() { _processes.Dispose(); _network.Dispose(); _wake.Dispose(); }
}

internal static class MemoryProvider
{
    private const long CachedEvery = 5000;
    private static ulong _cached;
    private static long _cachedAt;
    public static Reading<MemorySample> Sample()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status)) return Reading<MemorySample>.Unavailable(Why.NoMemory);
        long tick = Environment.TickCount64;
        if (tick - _cachedAt >= CachedEvery || _cachedAt == 0)
        {
            var performance = new PerformanceInformation { Size = (uint)Marshal.SizeOf<PerformanceInformation>() };
            _cached = GetPerformanceInfo(ref performance, performance.Size) ? (ulong)performance.SystemCache * (ulong)performance.PageSize : 0;
            _cachedAt = tick == 0 ? 1 : tick;
        }
        ulong cached = _cached;
        // TotalPageFile is the commit limit: physical memory plus the page files.
        return new MemorySample(status.TotalPhys, status.TotalPhys - Math.Min(status.TotalPhys, status.AvailPhys),
            status.TotalPageFile - Math.Min(status.TotalPageFile, status.AvailPageFile), status.TotalPageFile, cached);
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct PerformanceInformation
    {
        public uint Size;
        public nuint CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
        public uint HandleCount, ProcessCount, ThreadCount;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);
    [DllImport("kernel32.dll", EntryPoint = "K32GetPerformanceInfo", SetLastError = true)] private static extern bool GetPerformanceInfo(ref PerformanceInformation information, uint size);
}

internal sealed class NetworkProvider : IDisposable
{
    private const int Relist = 30;
    private Dictionary<ulong, (ulong Received, ulong Sent)> _previous = [];
    private List<ulong> _adapters = [];
    private int _sinceList = Relist;
    private double? _time;
    private readonly IntPtr _row = Marshal.AllocHGlobal(RowSize);

    public void Forget() { _previous = []; _time = null; _sinceList = Relist; }

    public Reading<NetworkSample> Sample(double now)
    {
        var current = _sinceList++ >= Relist ? List() : Read();
        if (current is null) return Reading<NetworkSample>.Unavailable(Why.NoNetwork);
        if (current.Count == 0) { _previous = []; _time = null; return Reading<NetworkSample>.Unavailable(Why.NoAdapter); }
        var previous = _previous; var then = _time;
        _previous = current; _time = now;
        if (then is not { } start || now - start <= 0) return Reading<NetworkSample>.Unavailable(Why.Waiting);
        double seconds = now - start, down = 0, up = 0;
        foreach (var (luid, (received, sent)) in current)
        {
            if (!previous.TryGetValue(luid, out var before)) continue;
            down += MonitorMetrics.Rate(before.Received, received, seconds) ?? 0;
            up += MonitorMetrics.Rate(before.Sent, sent, seconds) ?? 0;
        }
        return new NetworkSample(down, up);
    }

    private Dictionary<ulong, (ulong, ulong)>? List()
    {
        if (GetIfTable2(out var table) != 0) return null;
        var current = new Dictionary<ulong, (ulong, ulong)>();
        try
        {
            int count = Marshal.ReadInt32(table);
            for (int i = 0; i < count; i++)
            {
                var row = table + 8 + i * RowSize;
                if (!Physical(row)) continue;
                current[(ulong)Marshal.ReadInt64(row, 0)] = Counters(row);
            }
        }
        finally { FreeMibTable(table); }
        _adapters = [.. current.Keys]; _sinceList = 0;
        return current;
    }

    private Dictionary<ulong, (ulong, ulong)>? Read()
    {
        var current = new Dictionary<ulong, (ulong, ulong)>(_adapters.Count);
        foreach (var luid in _adapters)
        {
            Marshal.WriteInt64(_row, 0, (long)luid); Marshal.WriteInt32(_row, 8, 0);
            if (GetIfEntry2(_row) != 0 || !Physical(_row)) return List();
            current[luid] = Counters(_row);
        }
        return current;
    }

    private static bool Physical(IntPtr row)
    {
        byte flags = Marshal.ReadByte(row, 1152);
        return (flags & 1) != 0 && (flags & 2) == 0 && Marshal.ReadInt32(row, 1128) != 24;
    }
    private static (ulong, ulong) Counters(IntPtr row) => ((ulong)Marshal.ReadInt64(row, 1208), (ulong)Marshal.ReadInt64(row, 1280));

    public void Dispose() => Marshal.FreeHGlobal(_row);

    private const int RowSize = 1352;
    [DllImport("iphlpapi.dll")] private static extern int GetIfTable2(out IntPtr table);
    [DllImport("iphlpapi.dll")] private static extern int GetIfEntry2(IntPtr row);
    [DllImport("iphlpapi.dll")] private static extern void FreeMibTable(IntPtr memory);
}

internal sealed class ProcessProvider : IDisposable
{
    private const int Kept = MonitorLayout.MaximumRows * MonitorLayout.MaximumColumns + 2;
    private const uint InfoLengthMismatch = 0xC0000004;
    private IntPtr _buffer;
    private int _capacity;
    private Dictionary<int, (long Created, long Time)> _previous = [];
    private double? _time;
    private readonly SteadyRanking _cpuRanking = SteadyRanking.Cpu(), _memoryRanking = SteadyRanking.Memory(), _gpuRanking = SteadyRanking.Gpu();
    private readonly Dictionary<string, (string? Path, string Name)> _apps = new(StringComparer.OrdinalIgnoreCase);
    private const int MaximumApps = 256;
    private readonly HashSet<int> _unreadable = [];
    public volatile bool Hold;

    private List<ProcessSample>? _unnamedByCpu, _unnamedByMemory, _unnamedByGpu, _plainByCpu, _plainByMemory, _plainByGpu;
    private bool _gpuReadable = true;

    public void Forget() => _unnamedByCpu = _unnamedByMemory = _unnamedByGpu = _plainByCpu = _plainByMemory = _plainByGpu = null;

    public Reading<ProcessList> Sample(double now, GpuProcessUsage? gpu = null, bool gpuReadable = true, bool name = true)
    {
        Forget();
        _gpuReadable = gpuReadable;
        if (!Read()) return Reading<ProcessList>.Unavailable(Why.NoProcesses);
        var current = new Dictionary<int, (long, long)>(_previous.Count);
        var then = _time;
        var samples = then.HasValue ? new List<ProcessSample>(Math.Max(512, _previous.Count)) : null;
        double seconds = then is { } start ? now - start : 0;
        for (int offset = 0; ;)
        {
            var entry = _buffer + offset;
            int pid = (int)Marshal.ReadIntPtr(entry, 80);
            if (pid != 0)
            {
                long created = Marshal.ReadInt64(entry, 32), time = Marshal.ReadInt64(entry, 40) + Marshal.ReadInt64(entry, 48);
                current[pid] = (created, time);
                if (samples is not null)
                {
                    ulong memory = (ulong)Math.Max(0, Marshal.ReadInt64(entry, 8));
                    int length = Marshal.ReadInt16(entry, 56) & 0xFFFF;
                    var image = length > 0 ? Marshal.PtrToStringUni(Marshal.ReadIntPtr(entry, 64), length / 2) : pid == 4 ? "System" : "";
                    double cpu = _previous.TryGetValue(pid, out var before) && before.Created == created ? MonitorMetrics.CpuPercent(before.Time, time, seconds) ?? 0 : 0;
                    if (image.Length > 0) samples.Add(new ProcessSample(pid, image, cpu, memory, image.ToLowerInvariant()) { GpuPercent = gpu?.Of(pid) });
                }
            }
            int next = Marshal.ReadInt32(entry);
            if (next == 0) break;
            offset += next;
        }
        _previous = current; _time = now;
        _unreadable.IntersectWith(current.Keys);
        if (samples is null) return Reading<ProcessList>.Unavailable(Why.Waiting);
        // One entry for each executable ever seen would grow for as long as the app runs: past the limit, the ones not running are let go.
        NameCache.Trim(_apps, samples.Select(sample => sample.AppKey ?? sample.Name), MaximumApps);
        double elapsed = seconds;
        var folded = ProcessSample.FoldedRanks(samples, gpu);
        var top = _cpuRanking.Arrange(folded.Top, sample => sample.CpuPercent, elapsed, Hold);
        var byMemory = _memoryRanking.Arrange(folded.ByMemory, sample => sample.MemoryBytes, elapsed, Hold);
        var byGpu = _gpuRanking.Arrange(folded.ByGpu, sample => sample.GpuPercent ?? 0, elapsed, Hold);
        if (name) return new ProcessList(Named(top.Take(Kept)), Named(byMemory.Take(Kept)), Named(byGpu.Take(Kept))) { GpuReadable = gpuReadable };
        _unnamedByCpu = top.Take(Kept).ToList(); _unnamedByMemory = byMemory.Take(Kept).ToList(); _unnamedByGpu = byGpu.Take(Kept).ToList();
        _plainByCpu = Plain(_unnamedByCpu); _plainByMemory = Plain(_unnamedByMemory); _plainByGpu = Plain(_unnamedByGpu);
        return new ProcessList(_plainByCpu, _plainByMemory, _plainByGpu) { GpuReadable = gpuReadable };
    }

    public Reading<ProcessList>? Resolve()
    {
        if (_unnamedByCpu is not { } cpu || _unnamedByMemory is not { } memory || _unnamedByGpu is not { } gpu
            || _plainByCpu is not { } plainCpu || _plainByMemory is not { } plainMemory || _plainByGpu is not { } plainGpu) return null;
        Forget();
        int icons = ProcessIcons.Prepared;
        var byCpu = Named(cpu); var byMemory = Named(memory); var byGpu = Named(gpu);
        bool same = ProcessIcons.Prepared == icons && Same(byCpu, plainCpu) && Same(byMemory, plainMemory) && Same(byGpu, plainGpu);
        if (same) return null;
        return new ProcessList(byCpu, byMemory, byGpu) { GpuReadable = _gpuReadable };
    }
    private static bool Same(List<ProcessSample> named, List<ProcessSample> plain)
        => named.Count == plain.Count && named.Zip(plain).All(pair => pair.First.Name == pair.Second.Name && pair.First.Path == pair.Second.Path);

    private List<ProcessSample> Plain(List<ProcessSample> entries) => entries.Select(entry =>
    {
        if (_apps.TryGetValue(entry.AppKey ?? entry.Name, out var known)) return entry with { Name = known.Name, Path = known.Path };
        return entry with { Name = entry.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? entry.Name[..^4] : entry.Name };
    }).ToList();

    private List<ProcessSample> Named(IEnumerable<ProcessSample> entries) => entries.Select(entry =>
    {
        var (path, name) = App(entry);
        ProcessIcons.Prepare(path);
        return entry with { Name = name, Path = path };
    }).ToList();

    private (string? Path, string Name) App(ProcessSample entry)
    {
        string image = entry.AppKey ?? entry.Name;
        if (_apps.TryGetValue(image, out var known) && known.Path is not null) return known;
        string plain = entry.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? entry.Name[..^4] : entry.Name;
        string? path = _unreadable.Contains(entry.Pid) ? null : AppIdentity.ImagePath(entry.Pid) is { Length: > 0 } read ? read : null;
        if (path is null) { _unreadable.Add(entry.Pid); return _apps[image] = known.Name is { } kept ? (null, kept) : (null, plain); }
        string name = plain;
        try
        {
            var description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            if (!string.IsNullOrEmpty(description) && description.Length <= 40) name = description;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return _apps[image] = (path, name);
    }

    private bool Read()
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (_buffer == IntPtr.Zero) { _capacity = 1 << 20; _buffer = Marshal.AllocHGlobal(_capacity); }
            uint status = (uint)NtQuerySystemInformation(5, _buffer, _capacity, out int needed);
            if (status == 0) return true;
            if (status != InfoLengthMismatch) return false;
            Marshal.FreeHGlobal(_buffer);
            _capacity = Math.Max(_capacity * 2, needed + (256 << 10)); _buffer = Marshal.AllocHGlobal(_capacity);
        }
        return false;
    }

    public void Dispose()
    {
        if (_buffer != IntPtr.Zero) { Marshal.FreeHGlobal(_buffer); _buffer = IntPtr.Zero; }
        _previous.Clear(); _time = null; _apps.Clear(); _unreadable.Clear();
    }

    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int informationClass, IntPtr buffer, int length, out int returnLength);
}
