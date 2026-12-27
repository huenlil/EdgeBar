using System.IO;
using System.Windows.Threading;
using EdgeBar.Core;
using Windows.Devices.Enumeration;

namespace EdgeBar.Native;

internal sealed class HidBatteries(Dispatcher dispatcher, Action<DeviceSource, IReadOnlyList<DeviceBattery>> report) : IDeviceSource
{
    private static readonly DeviceSource[] Sources = [DeviceSource.Logitech, DeviceSource.Razer, DeviceSource.SteelSeries, DeviceSource.HyperX, DeviceSource.Sony, DeviceSource.Hid];
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _gate = new();
    private Thread? _thread;
    private volatile DeviceDemand _demand;
    private volatile bool _disposed;
    private DeviceWatcher? _arrivals;
    private int _generation;
    private readonly Dictionary<string, HidInfo> _infos = [];
    private readonly HashSet<string> _ignoredBluetooth = new(StringComparer.OrdinalIgnoreCase);
    private readonly LogitechReader _logitech = new();
    private readonly Dictionary<string, (DeviceBattery Device, int Missed)> _lastRead = [];
    private volatile bool _listed;
    public bool Listed => _listed;

    public void Start(DeviceDemand demand)
    {
        var was = _demand;
        lock (_gate)
        {
            _demand = demand;
            _events ??= new HidppEvents(Received);
            _pushes ??= new PushEvents(Side);
            _corsair ??= new CorsairReader(Side);
            if (_thread is null)
            {
                _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "EdgeBar HID batteries" };
                _thread.Start();
            }
        }
        if (demand == DeviceDemand.Watch) WatchArrivals(); else StopArrivals();
        if (demand != was) Wake();
    }

    public void Stop()
    {
        _demand = DeviceDemand.None;
        _listed = false; _restart = true;
        StopArrivals(); StopListeners();
        Wake();
        foreach (var source in Sources) report(source, []);
    }

    public void Refresh() { if (_demand == DeviceDemand.Watch) Wake(); }
    public void ReadNow(bool woke)
    {
        if (_demand != DeviceDemand.Watch) return;
        if (woke) _forced = true; else _returned = true;
        _corsair?.ReadNow(atOnce: woke);
        Wake();
    }

    public void Dispose()
    {
        _disposed = true; _demand = DeviceDemand.None;
        StopArrivals();
        _events?.Dispose(); _pushes?.Dispose(); _corsair?.Dispose();
        Wake();
    }
    private void StopListeners() { _events?.Stop(); _pushes?.Stop(); _corsair?.Stop(); }

    private void Wake() => _wake.Set();
    private const long Never = DeviceAsk.Never;
    private long _logitechAt = Never, _askAt = Never, _listenAt = Never;
    private volatile bool _arrived, _removed, _forced, _returned;
    private bool _scanned;
    private volatile bool _restart;
    private IReadOnlySet<string>? _offSeen;
    private readonly Dictionary<DeviceSource, List<DeviceBattery>> _current = [];

    private HidppEvents? _events;
    private readonly System.Collections.Concurrent.ConcurrentQueue<(string Group, byte[] Report)> _pending = new();
    private volatile Dictionary<(string Group, byte Index), (byte Feature, int Battery)> _indices = [];

    private void Received(string group, byte[] report)
    {
        if (Hidpp.Connection(report) is null
            && !(Hidpp.Event(report) is { Event: 0 } e && _indices.TryGetValue((group, e.Device), out var battery) && battery.Feature == e.Feature)) return;
        _pending.Enqueue((group, report));
        Wake();
    }

    private bool ApplyEvents(ref bool linkUp)
    {
        bool changed = false;
        while (_pending.TryDequeue(out var item))
        {
            var (group, report) = item;
            DeviceBattery? device = null;
            if (Hidpp.Connection(report) is { } connection)
            {
                if (connection.Linked) { linkUp = true; _linked.Add((group, connection.Device)); continue; }
                device = _logitech.LinkLost(group, connection.Device);
            }
            else if (Hidpp.Event(report) is { } e && _indices.TryGetValue((group, e.Device), out var battery) && battery.Feature == e.Feature)
                device = _logitech.Event(group, e.Device, battery.Battery, e.Parameters);
            if (device is null || device.Hardware is { } hardware && DeviceReadSwitches.IsOff(hardware)) continue;
            if (!_current.TryGetValue(DeviceSource.Logitech, out var list)) _current[DeviceSource.Logitech] = list = [];
            int at = list.FindIndex(known => known.Key == device.Key);
            if (at >= 0 && list[at] == device) continue;
            if (at >= 0) list[at] = device; else list.Add(device);
            _lastRead[device.Key] = (device, 0);
            changed = true;
        }
        return changed;
    }

    private PushEvents? _pushes;
    private CorsairReader? _corsair;
    private readonly System.Collections.Concurrent.ConcurrentQueue<(string Origin, DeviceBattery Device)> _sideQueue = new();
    private readonly Dictionary<string, DeviceBattery> _side = new(StringComparer.OrdinalIgnoreCase);

    private void Side(string origin, DeviceBattery device)
    {
        _sideQueue.Enqueue((origin, device));
        Wake();
    }

    private bool ApplySide()
    {
        bool changed = false;
        while (_sideQueue.TryDequeue(out var item))
        {
            var (origin, device) = item;
            if (_demand == DeviceDemand.None || !Attached(device) || DeviceReadSwitches.IsOff(device.Hardware!)) continue;
            _side[origin] = device;
            if (!_current.TryGetValue(device.Source, out var list)) _current[device.Source] = list = [];
            int at = list.FindIndex(known => known.Key == device.Key);
            if (at >= 0 && list[at] == device) continue;
            if (at >= 0) list[at] = device; else list.Add(device);
            _lastRead[device.Key] = (device, 0);
            changed = true;
        }
        return changed;
    }
    private bool Attached(DeviceBattery device) => device.Hardware is { } hardware && _hardware.Contains(hardware);
    private HashSet<string> _hardware = new(StringComparer.OrdinalIgnoreCase);

    internal static DeviceBattery Pushed(HidInfo info, Pushes.Kind kind, BatteryRead state, string? name)
    {
        string key = Key("push", info) + (kind == Pushes.Kind.SteamPuck ? ":" + info.Interface : "");
        return new DeviceBattery(key, name ?? Pushes.Name(kind, null, info.Product), Pushes.KindOf(kind), Pushes.Source(kind), state.Percent)
            { Charging = state.Charging, Accuracy = state.Accuracy, Asleep = state.Asleep, Hardware = Devices.Hardware(info.Vendor, info.Product) };
    }

    private void WatchArrivals()
    {
        if (_arrivals is not null) return;
        int generation = Interlocked.Increment(ref _generation);
        try
        {
            var watcher = DeviceInformation.CreateWatcher("System.Devices.InterfaceClassGuid:=\"{4D1E55B2-F16F-11CF-88CB-001111000030}\" AND System.Devices.InterfaceEnabled:=System.StructuredQueryType.Boolean#True",
                [], DeviceInformationKind.DeviceInterface);
            bool listed = false;
            watcher.EnumerationCompleted += (_, _) => Volatile.Write(ref listed, true);
            watcher.Added += (_, _) => { if (Volatile.Read(ref listed) && generation == Volatile.Read(ref _generation)) { _arrived = true; Wake(); } };
            watcher.Removed += (_, update) =>
            {
                Identities.TryRemove(update.Id, out var _);
                if (Hid.Ids(update.Id) is var (vendor, product) and not (0, 0) && !Hid.IsBluetooth(update.Id))
                    Removals[Devices.Hardware(vendor, product)] = Environment.TickCount64;
                if (Volatile.Read(ref listed) && generation == Volatile.Read(ref _generation)) { _removed = true; Wake(); }
            };
            watcher.Updated += (_, _) => { };
            watcher.Start();
            _arrivals = watcher;
        }
        catch { }
    }
    private void StopArrivals()
    {
        Interlocked.Increment(ref _generation);
        try { if (_arrivals?.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) _arrivals.Stop(); } catch { }
        _arrivals = null;
    }

    private void Run()
    {
        while (!_disposed)
        {
            try { if (!Pass()) return; }
            catch { _wake.WaitOne(DevicePolling.Ask.Interval); }
        }
    }

    private bool Pass()
    {
        var demand = _demand;
        if (_restart) { _restart = false; _scanned = false; }
        if (demand != DeviceDemand.None)
        {
            bool changed = _arrived || _removed; _arrived = _removed = false;
            if (changed || !_scanned) Thread.Sleep(300);
            if (changed) _followUps = FollowUps;
            if (changed || _forced) _corsair?.ReadNow(atOnce: true);
            bool followUp = !changed && _followUps > 0 && Due(_askAt, FollowUpDelay);
            if (followUp) _followUps--;
            bool forced = _forced; _forced = false;
            bool returned = _returned; _returned = false;
            bool linkUp = false;
            bool moved = ApplyEvents(ref linkUp) | ApplySide();
            bool atOnce = changed || followUp || forced || !_scanned;
            bool all = atOnce || returned;
            var off = DeviceReadSwitches.Off;
            bool switched = !ReferenceEquals(off, _offSeen);
            var turnedOn = switched && _offSeen is not null ? _offSeen.Where(hardware => !off.Contains(hardware)).ToHashSet(StringComparer.OrdinalIgnoreCase) : [];
            _offSeen = off;
            bool logitech = all || linkUp || DevicePolling.Logitech.Due(_logitechAt);
            bool ask = all || switched || DevicePolling.Ask.Due(_askAt);
            bool listen = all || _current.TryGetValue(DeviceSource.Sony, out var sony) && sony.Count > 0 && Due(_listenAt, DevicePolling.Listen);
            if (logitech || ask || listen)
            {
                try { Scan(logitech, ask, listen, atOnce, turnedOn); moved = true; }
                catch { }
                if (logitech) _linked.Clear();
                long now = Environment.TickCount64;
                if (logitech) _logitechAt = now;
                if (ask) _askAt = now;
                if (listen) _listenAt = now;
                _scanned = true;
                if (logitech) _indices = _logitech.BatteryIndices();
                _events?.Watch([.. _logitech.Groups.Where(group => !DeviceReadSwitches.IsOff(Devices.Hardware(group.Long.Vendor, group.Long.Product)))]);
            }
            if (moved && _demand != DeviceDemand.None && !_disposed) Publish();
            DeviceReadStore.Save();
        }
        else
        {
            _infos.Clear(); _ignoredBluetooth.Clear(); _logitech.Clear(); _lastRead.Clear(); _slow.Clear(); _current.Clear(); _pending.Clear(); _indices = []; _hardware = new(StringComparer.OrdinalIgnoreCase);
            _side.Clear(); _sideQueue.Clear(); _silentAt.Clear(); _readGroup.Clear(); _deviceOf.Clear(); _away.Clear(); _linked.Clear();
            _listed = false; _scanned = false; _followUps = 0; _logitechAt = _askAt = _listenAt = Never;
            StopListeners();
            lock (_gate)
            {
                if (_demand != DeviceDemand.None) return true;
                _thread = null;
                return false;
            }
        }
        _wake.WaitOne(NextWait());
        return true;
    }
    private const int FollowUps = 2;
    private static readonly TimeSpan FollowUpDelay = TimeSpan.FromSeconds(2);
    private int _followUps;

    private static bool Due(long at, TimeSpan interval) => at == Never || Environment.TickCount64 - at >= (long)interval.TotalMilliseconds - 50;
    private static long Left(long at, TimeSpan interval) => at == Never ? 0 : (long)interval.TotalMilliseconds - (Environment.TickCount64 - at);
    private TimeSpan NextWait()
    {
        if (_followUps > 0) return FollowUpDelay;
        long wait = Math.Min(DevicePolling.Logitech.Left(_logitechAt), DevicePolling.Ask.Left(_askAt));
        if (_current.TryGetValue(DeviceSource.Sony, out var sony) && sony.Count > 0) wait = Math.Min(wait, Left(_listenAt, DevicePolling.Listen));
        return TimeSpan.FromMilliseconds(Math.Clamp(wait, 500, DevicePolling.Ask.Milliseconds));
    }

    private void Publish()
    {
        var lists = Sources.Select(source => (source, (IReadOnlyList<DeviceBattery>)(_current.TryGetValue(source, out var list) ? [.. list] : []))).ToList();
        dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (_demand == DeviceDemand.None || _disposed) return;
            foreach (var (source, list) in lists) report(source, list);
            _listed = true;
        });
    }

    private readonly Dictionary<string, long> _slow = [];

    private static readonly DeviceSource[] Asked = [DeviceSource.Razer, DeviceSource.SteelSeries, DeviceSource.HyperX, DeviceSource.Hid];

    private void Scan(bool logitech, bool ask, bool listen, bool atOnce = true, IReadOnlySet<string>? turnedOn = null)
    {
        var found = new Dictionary<DeviceSource, List<DeviceBattery>>();
        string? reading = null;
        void Add(DeviceBattery device)
        {
            if (reading is not null) _deviceOf[device.Key] = reading;
            if (!found.TryGetValue(device.Source, out var list)) found[device.Source] = list = [];
            int same = list.FindIndex(known => known.Key == device.Key);
            if (same < 0) list.Add(device);
            else if (list[same].Asleep && !device.Asleep) list[same] = device;
            else if (device.Source == DeviceSource.Hid && !device.Asleep && !list[same].Asleep && (device.Percent is null || list[same].Percent is null))
            {
                var prior = list[same];
                var measured = prior.Percent is not null ? prior : device;
                list[same] = measured with { Charging = prior.Charging || device.Charging };
            }
        }
        var paths = Hid.Paths();
        if (paths.Count == 0 && _infos.Count > 0) throw new IOException("No HID collection was listed.");
        var present = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        if (_infos.Count > 0)
            foreach (var gone in _infos.Keys.Where(path => !present.Contains(path)).ToList()) { _infos.Remove(gone); Identities.TryRemove(gone, out _); }
        if (_ignoredBluetooth.Count > 0) _ignoredBluetooth.IntersectWith(present);
        var infos = new List<HidInfo>(paths.Count);
        foreach (var path in paths)
        {
            if (_ignoredBluetooth.Contains(path)) continue;
            if (!_infos.TryGetValue(path, out var info))
            {
                bool bluetooth = Hid.IsBluetooth(path);
                if (bluetooth && !Spoken(Hid.Ids(path))) { _ignoredBluetooth.Add(path); continue; }
                info = Hid.Query(path, batteries: !bluetooth);
                if (info is not null) _infos[path] = info;
            }
            if (info is not null) { Sort(info); infos.Add(info); }
        }
        _hardware = infos.Select(info => Devices.Hardware(info.Vendor, info.Product)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var resting = ask ? Resting(infos, atOnce, turnedOn) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Rest(HidInfo info) => resting.Count > 0 && DeviceOf(info) is { } device && resting.Contains(device);
        Present(infos);
        _passInfos = infos;
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Try(Func<IEnumerable<DeviceBattery>> read)
        {
            try { foreach (var device in read()) Add(device); }
            catch { }
        }

        HashSet<DeviceBrand>? software = null;
        bool Aside(int vendor)
        {
            if (VendorSoftware.BrandOf(vendor) is not { } brand) return false;
            software ??= RunningSoftware();
            return software.Contains(brand);
        }

        static bool Off(HidInfo info) => DeviceReadSwitches.IsOff(Devices.Hardware(info.Vendor, info.Product));
        var hidpp = infos.Where(info => info.Vendor == Hidpp.Vendor && (info.UsagePage == 0xFF00 || Hidpp.HeadsetCollection(info.Product, info.UsagePage, info.Usage, info.InputLength, info.OutputIds))
            && !Off(info)).ToList();
        if (logitech) Try(() => _logitech.Read(hidpp, claimed, atOnce, _linked, turnedOn));
        else foreach (var info in hidpp) claimed.Add(info.Path);
        if (ask)
            foreach (var group in infos.Where(info => info.Vendor == Razer.Vendor && !Off(info) && !Rest(info)).GroupBy(info => info.Product))
                if (Razer.Find(group.Key) is { } model) { reading = DeviceOf(group.First()); Try(() => ReadRazer(model, [.. group], claimed)); }
                else foreach (var device in group.GroupBy(info => info.Group))
                    if (Razer.Unlisted(group.Key, device.Select(info => info.ProductName).FirstOrDefault(name => name.Length > 0) ?? ""))
                    {
                        reading = DeviceOf(device.First());
                        Try(() => ReadUnlistedRazer([.. device], claimed));
                    }
        var answered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unanswered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reportedZeros = new HashSet<string>();
        void AskBrand(HidInfo info, Func<IEnumerable<DeviceBattery>> reader)
        {
            _familyCalls = _familyAsks = 0;
            try
            {
                foreach (var device in reader())
                {
                    var direct = UsbCable(info) is not null;
                    if (direct && device.Percent == 0) reportedZeros.Add(device.Key);
                    Add(direct && device.Asleep ? device with { Asleep = false } : device);
                    _readGroup[device.Key] = info.Group;
                }
            }
            catch { }
            if (claimed.Contains(info.Path)) answered.Add(info.Group);
            else if (_familyCalls == 0 || _familyAsks > 0) unanswered.Add(info.Group);
        }
        HashSet<string>? familyAside = null;
        static HashSet<string> Running()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ProcessSnapshot.Any(file => { names.Add(file.ToString()); return false; });
            return names;
        }
        foreach (var receiver in infos.Where(info => info.Vendor == Asus.Vendor && info.Product == Asus.OmniReceiver && !info.Bluetooth && !Off(info)).GroupBy(info => info.Group))
            if (ask && !Rest(receiver.First())) { reading = DeviceOf(receiver.First()); Try(() => ReadOmni([.. receiver], claimed)); }
            else foreach (var each in receiver) claimed.Add(each.Path);
        foreach (var info in infos.OrderBy(info => info.Vendor == Dongles.WlmouseVendor && info.UsagePage == 0xFFFF && info.Usage != 0 ? 1 : 0))
        {
            if (claimed.Contains(info.Path) || Off(info)) continue;
            if (info.Vendor == PlayStation.Vendor && (PlayStation.IsDualSense(info.Product) || PlayStation.IsDualShock(info.Product)) && info.UsagePage == 0x01 && info.Usage == 0x05)
            {
                if (listen) Try(() => ReadPlayStation(info, claimed)); else claimed.Add(info.Path);
                continue;
            }
            if (!ask || Rest(info)) continue;
            reading = DeviceOf(info);
            if (AppleMagic.Find(info.Vendor, info.Product) is { } apple)
            {
                if (AppleMagic.Collection(info.Vendor, info.Product, info.InputIds, info.InputLength) && !answered.Contains(info.Group))
                    Try(() => ReadApple(apple, info, claimed, answered));
                continue;
            }
            if (Headsets.Find(info.Vendor, info.Product) is { } headset)
            {
                if (Headsets.Reads(headset, info.Interface, info.UsagePage, info.Usage)) Try(() => ReadHeadset(headset, info, claimed, infos));
                continue;
            }
            if (info.Dongle is { } dongle)
            {
                if (!answered.Contains(info.Group) && (Dongles.IsAjazz(info.Vendor, info.Product) || !Aside(info.Vendor)))
                    AskBrand(info, () => dongle(info, claimed));
            }
            else if (info.Brand is { Ways.Count: > 0 } brand && !answered.Contains(info.Group)
                && !(brand.Family.StandAsideFor.Count > 0 && (familyAside ??= Running()).Overlaps(brand.Family.StandAsideFor)))
                AskBrand(info, () => ReadBrand(info, claimed, brand.Family, brand.Ways));
        }
        reading = null;
        ListOff(found);
        var restingKeys = new HashSet<string>();
        if (resting.Count > 0)
        {
            long restAt = Environment.TickCount64;
            foreach (var source in Asked)
                if (_current.TryGetValue(source, out var shown))
                    foreach (var device in shown.ToList())
                    {
                        if (!_deviceOf.TryGetValue(device.Key, out var of) || !resting.Contains(of) || device.Hardware is { } off && DeviceReadSwitches.IsOff(off)) continue;
                        restingKeys.Add(device.Key);
                        Add(_silentAt.TryGetValue(device.Key, out var since) && restAt - since >= SilentAsleepMs ? device with { Charging = false, Asleep = true } : device);
                    }
        }
        var pushes = new List<PushEvents.Collection>();
        var corsair = new List<HidInfo>();
        var bragi = infos.Where(info => Corsair.Find(info.Vendor, info.Product) is not null && Corsair.Collection(info.UsagePage)).Select(info => info.Group).ToHashSet();
        foreach (var info in infos.Where(info => !claimed.Contains(info.Path) && !info.Bluetooth && !Off(info)))
        {
            if (Pushes.Find(info.Vendor, info.Product, info.UsagePage, info.Usage, info.Interface, info.InputLength) is { } kind) pushes.Add(new(info, kind));
            else if (Corsair.Find(info.Vendor, info.Product) is not null
                && (Corsair.Collection(info.UsagePage) || !bragi.Contains(info.Group) && info.UsagePage >= 0xFF00)) corsair.Add(info);
            else continue;
            claimed.Add(info.Path);
        }
        _pushes?.Watch(pushes);
        _corsair?.Watch(corsair);
        foreach (var (origin, device) in _side.ToList())
        {
            if (!Attached(device) || device.Hardware is { } hardware && DeviceReadSwitches.IsOff(hardware)) { _side.Remove(origin); continue; }
            Add(device);
        }
        long now = Environment.TickCount64;
        foreach (var info in infos.Where(info => ask && info.HasStandardBattery && !Off(info) && !claimed.Contains(info.Path) && !Rest(info)
            && (!_slow.TryGetValue(info.Path, out var until) || now >= until)))
        {
            reading = DeviceOf(info);
            try
            {
                if (ReadUsage(info) is { } device)
                {
                    if (device.Percent == 0) reportedZeros.Add(device.Key);
                    Add(device);
                }
            }
            catch (TimeoutException) { _slow[info.Path] = now + 10 * 60_000; }
            catch { }
        }
        reading = null;
        if (resting.Count > 0 && _away.Count > 0)
        {
            var away = _away.Keys.Select(key => _deviceOf.GetValueOrDefault(key)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            claimed.UnionWith(infos.Where(info => Rest(info) && DeviceOf(info) is { } device && away.Contains(device)).Select(info => info.Path));
        }
        HashSet<string> silent = ask ? ListUnread(infos, claimed, unanswered, found) : [];
        void DropShadowed()
        {
            foreach (var source in new[] { DeviceSource.Hid, DeviceSource.SteelSeries })
                if (found.TryGetValue(source, out var list))
                {
                    var shadowed = list.Where(device => Dongles.AjazzShadowed(device, list) || Dongles.Shadowed(device, list)).ToList();
                    list.RemoveAll(shadowed.Contains);
                }
        }

        var read = new HashSet<DeviceSource>();
        if (logitech) read.Add(DeviceSource.Logitech);
        if (ask) read.UnionWith(Asked);
        if (listen) read.Add(DeviceSource.Sony);

        foreach (var source in Asked)
        {
            if (!found.TryGetValue(source, out var list)) continue;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (restingKeys.Contains(list[i].Key)) continue;
                if (list[i] is { Percent: 0, Charging: false } placeholder && !reportedZeros.Contains(placeholder.Key))
                    list[i] = _lastRead.TryGetValue(placeholder.Key, out var last) && last.Device.Percent > 0
                        ? last.Device with { Charging = false, Asleep = true } : placeholder with { Percent = null, Asleep = true };
                else if (list[i] is { Percent: null, Asleep: true } asleep)
                {
                    if (_lastRead.TryGetValue(asleep.Key, out var last) && last.Device.Percent > 0) list[i] = last.Device with { Charging = false, Asleep = true };
                    else { list.RemoveAt(i); _away[asleep.Key] = asleep.Kind; }
                }
            }
        }

        var seen = new HashSet<string>(found.Values.SelectMany(list => list).Select(device => device.Key));
        foreach (var list in found.Values)
            foreach (var device in list)
            {
                if (restingKeys.Contains(device.Key)) continue;
                _lastRead[device.Key] = (device, 0);
                _away.Remove(device.Key);
                if (device is { Hardware: { } hardware, Percent: not null }) _readAs[hardware] = device;
            }
        foreach (var key in _away.Keys.Where(key => !Present(key)).ToList()) _away.Remove(key);
        foreach (var key in seen) if (!restingKeys.Contains(key)) _silentAt.Remove(key);
        long passAt = Environment.TickCount64;
        foreach (var (key, (device, missed)) in _lastRead.ToList())
        {
            if (!read.Contains(device.Source) || seen.Contains(key)) continue;
            if (device.Hardware is { } listedAs && _readAs.TryGetValue(listedAs, out var readAgain) && seen.Contains(readAgain.Key) && SameDeviceIdentity(key, readAgain.Key))
            {
                _lastRead.Remove(key); _silentAt.Remove(key); _readGroup.Remove(key);
                continue;
            }
            bool kept = device.Percent is not null && silent.Contains(key);
            if (!Present(key) || missed >= 1 && !kept) { _lastRead.Remove(key); _silentAt.Remove(key); _readGroup.Remove(key); continue; }
            if (kept) _silentAt.TryAdd(key, passAt); else _silentAt.Remove(key);
            _lastRead[key] = (device, 1);
            Add(device with { Charging = false, Asleep = device.Asleep || kept && passAt - _silentAt[key] >= SilentAsleepMs });
        }
        if (ask) DropShadowed();
        foreach (var source in read) _current[source] = found.TryGetValue(source, out var list) ? list : [];
        if (DeviceReadSwitches.Off.Count > 0)
            foreach (var (source, list) in _current)
                if (!read.Contains(source)) list.RemoveAll(device => device.Hardware is { } hardware && DeviceReadSwitches.IsOff(hardware) && !(source == DeviceSource.Hid && _offKeys.Contains(device.Key)));
    }

    private readonly Dictionary<string, string> _deviceOf = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DeviceKind> _away = new(StringComparer.Ordinal);
    private static string? DeviceOf(HidInfo info) => DeviceUse.Of(info.Path);
    private HashSet<string> Resting(List<HidInfo> infos, bool atOnce, IReadOnlySet<string>? turnedOn)
    {
        var resting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var through = new Dictionary<string, List<(DeviceKind Kind, bool Answers)>>(StringComparer.OrdinalIgnoreCase);
        void Through(string of, DeviceKind kind, bool answers)
        {
            if (!through.TryGetValue(of, out var devices)) through[of] = devices = [];
            devices.Add((kind, answers));
        }
        foreach (var (device, _) in _lastRead.Values)
            if (Asked.Contains(device.Source) && _deviceOf.TryGetValue(device.Key, out var of)) Through(of, device.Kind, device.Percent is not null);
        foreach (var (key, kind) in _away)
            if (_deviceOf.TryGetValue(key, out var of)) Through(of, kind, true);
        foreach (var group in infos.GroupBy(DeviceOf))
        {
            if (group.Key is not { } device || !through.TryGetValue(device, out var known) || !DeviceUses.Waits(known)) continue;
            var hardware = group.Select(info => Devices.Hardware(info.Vendor, info.Product)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (hardware.Any(DeviceReadSwitches.IsOff)) continue;
            if (atOnce || turnedOn is { Count: > 0 } && hardware.Overlaps(turnedOn)) DeviceUse.Asked(device, InputFrom.Any, "hid");
            else if (!DeviceUse.Due(device, InputFrom.Any, "hid")) resting.Add(device);
        }
        return resting;
    }
    private readonly HashSet<(string Group, byte Index)> _linked = [];
    private static bool SameDeviceIdentity(string a, string b)
    {
        int ai = a.IndexOf(':'), bi = b.IndexOf(':');
        return ai >= 0 && bi >= 0 && a.AsSpan(ai + 1).Equals(b.AsSpan(bi + 1), StringComparison.OrdinalIgnoreCase);
    }

    private readonly HashSet<string> _offKeys = [];
    private void ListOff(Dictionary<DeviceSource, List<DeviceBattery>> found)
    {
        _offKeys.Clear();
        if (DeviceReadSwitches.Off.Count == 0) return;
        var listed = DeviceReadSwitches.Devices.Where(device => !device.Read).ToList();
        foreach (var device in listed)
        {
            if (!_hardware.Contains(device.Hardware) || device.Key.StartsWith("hid:", StringComparison.Ordinal)
                && listed.Any(other => other.Hardware == device.Hardware && !other.Key.StartsWith("hid:", StringComparison.Ordinal))) continue;
            if (!_offKeys.Add(device.Key)) continue;
            if (!found.TryGetValue(DeviceSource.Hid, out var list)) found[DeviceSource.Hid] = list = [];
            list.Add(new DeviceBattery(device.Key, device.Name, device.Kind, DeviceSource.Hid, null) { Hardware = device.Hardware });
        }
    }
    private static HashSet<DeviceBrand> RunningSoftware()
    {
        var running = new HashSet<DeviceBrand>();
        ProcessSnapshot.Any(file => { VendorSoftware.Note(file, running); return false; });
        return running;
    }

    internal HashSet<string> ListUnread(List<HidInfo> infos, HashSet<string> claimed, HashSet<string> unanswered, Dictionary<DeviceSource, List<DeviceBattery>> found)
    {
        var silent = new HashSet<string>();
        var read = found.Values.SelectMany(list => list).Select(device => device.Hardware).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groups = infos.Where(info => !info.Bluetooth && (info.Dongle is not null || info.Brand is not null || info.HasStandardBattery || UsbCable(info) is not null)).GroupBy(info => info.Group)
            .Where(group => !group.Any(info => claimed.Contains(info.Path))).ToList();
        foreach (var group in groups.Where(group => unanswered.Contains(group.Key) && UsbCable(group.First()) is null))
        {
            var kept = _lastRead.Where(last => last.Value.Device.Percent is not null && _readGroup.TryGetValue(last.Key, out var through)
                && string.Equals(through, group.Key, StringComparison.OrdinalIgnoreCase)).Select(last => last.Key).ToList();
            if (kept.Count == 0) continue;
            silent.UnionWith(kept);
            var first = group.First();
            read.Add(Devices.Hardware(first.Vendor, first.Product));
        }
        foreach (var group in groups)
        {
            var info = group.FirstOrDefault(each => !string.IsNullOrWhiteSpace(each.ProductName)) ?? group.First();
            var cable = UsbCable(info);
            string hardware = Devices.Hardware(info.Vendor, info.Product);
            if (read.Contains(hardware) || cable is null && _lastRead.Values.Any(last => last.Missed == 0 && last.Device.Percent is not null && last.Device.Hardware == hardware)) continue;
            DeviceBattery? before = _readAs.TryGetValue(hardware, out var known) ? known : null;
            var remembered = before is null ? DeviceReadSwitches.Remembered(hardware) : null;
            string key = before?.Key ?? remembered?.Key ?? Key("hid", info);
            var kind = before?.Kind ?? remembered?.Kind ?? cable?.Kind ?? (info.Vendor == Dongles.MchoseVendor ? Dongles.MchoseKind(info.Product, info.ProductName)
                : Devices.Named(info.ProductName) ?? group.Select(each => each.Brand?.Family.Kind(Shape(each))).FirstOrDefault(each => each is not null)) ?? DeviceKind.Other;
            string name = before?.Name ?? remembered?.Name ?? cable?.Model ?? NameOf(info, cable is null ? hardware : Devices.KindName(kind) + " (" + hardware + ")");
            if (!found.TryGetValue(DeviceSource.Hid, out var list)) found[DeviceSource.Hid] = list = [];
            list.Add(new DeviceBattery(key, name, kind, DeviceSource.Hid, null) { Hardware = hardware });
            read.Add(hardware);
        }
        var listedKeyboards = new HashSet<string>();
        foreach (var info in infos.Where(info => !info.Bluetooth && info is
            { Vendor: 0x05AC, Product: 0x024F, UsagePage: 1, Usage: 6, FeatureLength: 65 }))
        {
            string hardware = Devices.Hardware(info.Vendor, info.Product);
            string key = Key("hid", info);
            if (read.Contains(hardware) || claimed.Contains(info.Path) || !listedKeyboards.Add(key)) continue;
            if (!found.TryGetValue(DeviceSource.Hid, out var list)) found[DeviceSource.Hid] = list = [];
            string name = NameOf(info, Devices.KindName(DeviceKind.Keyboard) + " (" + hardware + ")");
            list.Add(new DeviceBattery(key, name, DeviceKind.Keyboard, DeviceSource.Hid, null) { Hardware = hardware });
        }
        return silent;
    }

    private static (DeviceKind Kind, string? Model)? UsbCable(HidInfo info) => (info.Vendor, info.Product) switch
    {
        (0x3151, 0x4015) => (DeviceKind.Keyboard, null),
        (0x0BDA, KeychronMice.L7MixCable) => (DeviceKind.Mouse, KeychronMice.L7MixName),
        (AulaMice.Sc380Vendor, 0x0136) => (DeviceKind.Mouse, "AULA SC380 Pro"),
        (0x391D, var product) when KeychronMice.VgnCables.TryGetValue(product, out var model) => (DeviceKind.Mouse, model),
        (AtkHeadsets.Vendor, var product) when AtkHeadsets.CableName(product) is { } model => (DeviceKind.Headphones, model),
        (NvidiaShield.Vendor, NvidiaShield.Product2015) => (DeviceKind.Controller, "NVIDIA SHIELD Controller"),
        _ => null,
    };
    private static readonly long SilentAsleepMs = 2 * DevicePolling.Ask.Milliseconds - 1000;
    private readonly Dictionary<string, long> _silentAt = [];
    private readonly Dictionary<string, string> _readGroup = [];
    private readonly Dictionary<string, DeviceBattery> _readAs = new(StringComparer.OrdinalIgnoreCase);

    private bool KeyOwner(string key)
    {
        foreach (var hardware in _hardware) if (key.Contains(hardware, StringComparison.Ordinal)) return true;
        return false;
    }
    private bool Present(string key) => key.StartsWith("logitech:", StringComparison.Ordinal)
        ? _logitech.Receiver(key) is { } group && _infos.Values.Any(info => info.Group == group)
        : KeyOwner(key);

    internal static bool Spoken((int Vendor, int Product) ids) => ids.Vendor == PlayStation.Vendor
        || ids.Vendor == Razer.Vendor && Razer.Find(ids.Product) is not null || Headsets.Find(ids.Vendor, ids.Product) is not null
        || AppleMagic.Find(ids.Vendor, ids.Product) is not null;

    private static string Key(string prefix, HidInfo info)
        => $"{prefix}:{info.Vendor:X4}:{info.Product:X4}" + (info.Serial.Length > 0 ? ":" + info.Serial : AddressOf(info) is { } address ? ":" + address : "");
    internal static string GroupKey(string path) => Hid.Group(path);
    private static string NameOf(HidInfo info, string fallback) => string.IsNullOrWhiteSpace(info.ProductName) ? fallback : info.ProductName;
    private static string? AddressOf(HidInfo info) => info.Bluetooth ? Devices.AddressIn(info.Path) : null;

    private IEnumerable<DeviceBattery> ReadRazer(Razer.Model model, List<HidInfo> collections, HashSet<string> claimed)
    {
        if (Razer.IsViperV4(model.Product)) return ReadViperV4(model, collections, claimed);
        return ReadRazerModel(model, collections, claimed);
    }
    private static IEnumerable<DeviceBattery> ReadRazerModel(Razer.Model model, List<HidInfo> collections, HashSet<string> claimed)
    {
        int usage = model.Kind == DeviceKind.Keyboard ? 0x06 : 0x02;
        var candidates = collections.Where(info => model.Interface < 0
                ? info.UsagePage == 0x01 && info.Usage == usage || UsagePages.Vendor(info.UsagePage)
                : info.Interface < 0 || info.Interface == model.Interface)
            .OrderBy(info => info.UsagePage == 0x01 && info.Usage == usage ? 0 : info.UsagePage >= 0xFF00 ? 1 : 2).ToList();
        foreach (var info in candidates)
        {
            HidDevice device;
            try { device = new HidDevice(info, readWrite: false); }
            catch { continue; }
            using (device)
            {
                var battery = RazerQuery(device, model, Razer.Battery);
                if (battery is null) continue;
                bool charging = !Razer.NoCharging.Contains(model.Product) && RazerQuery(device, model, Razer.ChargingState) is { } state && state != 0;
                foreach (var each in collections) claimed.Add(each.Path);
                string hardware = Devices.Hardware(info.Vendor, info.Product);
                var level = Razer.Level(hardware, Razer.Percent(battery.Value));
                yield return new DeviceBattery(Key("razer", info), model.Name, model.Kind, DeviceSource.Razer, level.Percent)
                { Charging = charging, Accuracy = level.Accuracy, Hardware = hardware, Address = AddressOf(info) };
                yield break;
            }
        }
    }
    private static byte? RazerQuery(HidDevice device, Razer.Model model, (byte Class, byte Id, byte Size) command)
    {
        var request = new byte[Razer.ReportLength + 1];
        Razer.Request(model.Transaction, command).CopyTo(request, 1);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (attempt > 0) Thread.Sleep(10);
            if (!device.SetFeature(request)) return null;
            Thread.Sleep(Math.Max(1, model.WaitMicroseconds / 1000));
            var reply = device.GetFeature(0, Math.Max(device.FeatureLength, Razer.ReportLength + 1));
            if (reply is null || reply.Length < Razer.ReportLength + 1) return null;
            if (Razer.Reply(reply[1..(Razer.ReportLength + 1)], command) is not { } answer) continue;
            if (answer.Status == Razer.Success) return answer.Value;
            if (answer.Status is not (Razer.Busy or Razer.NoResponse)) return null;
        }
        return null;
    }

    private static IEnumerable<DeviceBattery> ReadViperV4(Razer.Model model, List<HidInfo> collections, HashSet<string> claimed)
    {
        foreach (var info in collections.Where(info => Razer.ViperV4Collection(info.Interface, info.UsagePage, info.Usage, info.FeatureLength, info.FeatureIds)))
        {
            HidDevice device;
            try { device = new HidDevice(info, readWrite: false); }
            catch { continue; }
            using (device)
            {
                int? percent = ViperV4Ask(device, model, Razer.Battery, Razer.ViperV4Level);
                if (percent is null) continue;
                bool charging = ViperV4Ask(device, model, Razer.ChargingState, reply => Razer.ViperV4Charging(reply) is { } state ? (int?)(state ? 1 : 0) : null) == 1;
                foreach (var each in collections) claimed.Add(each.Path);
                return [new DeviceBattery(Key("razer", info), model.Name, model.Kind, DeviceSource.Razer, percent)
                    { Charging = charging, Hardware = Devices.Hardware(info.Vendor, info.Product), Address = AddressOf(info) }];
            }
        }
        return [];
    }

    private static int? ViperV4Ask(HidDevice device, Razer.Model model, (byte Class, byte Id, byte Size) command, Func<byte[], int?> parse)
    {
        var request = new byte[Razer.ReportLength + 1];
        Razer.Request(model.Transaction, command).CopyTo(request, 1);
        if (!device.SetFeature(request)) return null;
        for (int get = 0; get < Razer.ViperV4Gets; get++)
        {
            Thread.Sleep(get == 0 ? Math.Max(1, model.WaitMicroseconds / 1000) : Razer.ViperV4GapMs);
            if (device.GetFeature(0, Razer.ReportLength + 1) is { } reply && parse(reply) is { } value) return value;
        }
        return null;
    }

    private static IEnumerable<DeviceBattery> ReadUnlistedRazer(List<HidInfo> collections, HashSet<string> claimed)
    {
        var ways = Razer.UnlistedTransactions.ToDictionary(Razer.UnlistedWay);
        foreach (var info in collections.Where(info => info.FeatureLength >= Razer.ReportLength + 1 && info.FeatureIds.Contains(0))
            .OrderBy(info => Razer.UnlistedOrder(info.UsagePage, info.Interface)))
        {
            bool refused = false;
            string? kept = DeviceReadStore.Book.Entry(Devices.Hardware(info.Vendor, info.Product))?.Way;
            (BatteryRead Read, string? Model)? Ask(string way)
            {
                if (refused) return null;
                using var device = new HidDevice(info, readWrite: false);
                return UnlistedQuery(device, ways[way], out refused) is { } read && (!read.Asleep || way == kept) ? (read, null) : null;
            }
            if (Family(info, [.. ways.Keys], Ask) is not { } found) continue;
            foreach (var each in collections) claimed.Add(each.Path);
            return [new DeviceBattery(Key("razer", info), NameOf(info, "Razer"), Devices.Named(info.ProductName) ?? DeviceKind.Other, DeviceSource.Razer, found.Read.Percent)
                { Charging = found.Read.Charging, Asleep = found.Read.Asleep, Hardware = Devices.Hardware(info.Vendor, info.Product), Address = AddressOf(info) }];
        }
        return [];
    }

    private static BatteryRead? UnlistedQuery(HidDevice device, byte transaction, out bool refused)
    {
        refused = false;
        var status = UnlistedAsk(device, transaction, Razer.Battery, out byte raw);
        if (status is null) { refused = true; return null; }
        if (status == Razer.NoResponse) return new BatteryRead(null, Asleep: true);
        if (status != Razer.Success) return null;
        bool charging = UnlistedAsk(device, transaction, Razer.ChargingState, out byte state) == Razer.Success && state != 0;
        return new BatteryRead(Razer.Percent(raw), charging);
    }
    // One question as myfinder-device-battery's razer.py asks it (AGPL; facts only): set, got back 60 ms later and again every
    private static byte? UnlistedAsk(HidDevice device, byte transaction, (byte Class, byte Id, byte Size) command, out byte value)
    {
        value = 0;
        var request = new byte[Razer.ReportLength + 1];
        Razer.Request(transaction, command).CopyTo(request, 1);
        if (!device.SetFeature(request)) return null;
        int sends = 1, other = 0;
        long deadline = Environment.TickCount64 + 1000;
        Thread.Sleep(60);
        while (true)
        {
            var reply = device.GetFeature(0, Math.Max(device.FeatureLength, Razer.ReportLength + 1));
            if (reply is null || reply.Length < Razer.ReportLength + 1) return null;
            var data = reply[1..(Razer.ReportLength + 1)];
            if (Razer.Reply(data, command) is { Status: Razer.Success } answer) { value = answer.Value; return Razer.Success; }
            bool another = data[0] == Razer.Success;
            if (data[0] != Razer.Busy && !another) return data[0];
            if (Environment.TickCount64 >= deadline) return Razer.Busy;
            if (another && ++other % 4 == 0 && sends < 3)
            {
                if (!device.SetFeature(request)) return null;
                sends++;
            }
            Thread.Sleep(80);
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> HeadsetAnswered = new(StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<DeviceBattery> ReadHeadset(Headsets.Kind kind, HidInfo info, HashSet<string> claimed, List<HidInfo> infos)
    {
        bool one = Headsets.AsksOne(kind);
        if (one && HeadsetAnswered.TryGetValue(info.Group, out var answeredPath) && answeredPath != info.Path
            && infos.Any(other => string.Equals(other.Path, answeredPath, StringComparison.OrdinalIgnoreCase))) return [];
        using var device = new HidDevice(info) { StripZero = true };
        var listeners = new List<HidDevice> { device };
        if (Headsets.ReadsSiblings(kind))
            foreach (var other in infos.Where(other => other.Path != info.Path && other.Interface == info.Interface && other.Group == info.Group && other.InputLength > 0))
                try { listeners.Add(new HidDevice(other) { StripZero = true }); } catch { }
        try
        {
            void Send(byte[] request)
            {
                try { device.Write(request); }
                catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode == 1 && Headsets.FeatureFallback(kind)) { device.SetFeature(request); }
            }
            int wait = Headsets.Wait(kind);
            if (Headsets.ConnectionRequest(kind) is { } ask
                && Hid.Transact<object>(listeners, () => Send(ask), r => Headsets.Connected(kind, r) is { } connected ? connected : null, wait) is false) return [];
            var reading = Hid.Transact<object>(listeners, () => Send(Headsets.Request(kind)), r => Headsets.Battery(kind, r) is { } read ? read : null, wait);
            if (reading is not BatteryRead battery) return [];
            if (one)
            {
                HeadsetAnswered[info.Group] = info.Path;
                foreach (var other in infos.Where(other => other.Path != info.Path && other.Group == info.Group && Headsets.Reads(kind, other.Interface, other.UsagePage, other.Usage)))
                    claimed.Add(other.Path);
            }
            bool charging = battery.Charging;
            if (Headsets.ChargingRequest(kind) is { } second)
                charging |= Hid.Transact<object>(listeners, () => Send(second), r => Headsets.Charging(kind, r) is { } state ? state : null, wait) is true;
            claimed.Add(info.Path);
            return [new DeviceBattery(Key("headset", info), NameOf(info, Headsets.Name(kind)), DeviceKind.Headphones, Headsets.Source(kind), battery.Percent)
                { Charging = charging, Accuracy = battery.Accuracy, Asleep = battery.Asleep, Hardware = Devices.Hardware(info.Vendor, info.Product), Address = AddressOf(info) }];
        }
        finally { foreach (var other in listeners.Skip(1)) other.Dispose(); }
    }

    private static IEnumerable<DeviceBattery> ReadPlayStation(HidInfo info, HashSet<string> claimed)
    {
        using var device = new HidDevice(info);
        claimed.Add(info.Path);
        long deadline = Environment.TickCount64 + 300;
        while (Environment.TickCount64 < deadline)
        {
            if (device.Read((int)Math.Max(1, deadline - Environment.TickCount64)) is not { } report) break;
            if (PlayStation.Battery(info.Product, report, info.Bluetooth) is not { } battery) continue;
            string name = PlayStation.IsDualSense(info.Product) ? "DualSense Wireless Controller" : "DUALSHOCK 4 Wireless Controller";
            return [new DeviceBattery(Key("ps", info), NameOf(info, name), DeviceKind.Controller, DeviceSource.Sony, battery.Percent)
                { Charging = battery.Charging, Hardware = Devices.Hardware(info.Vendor, info.Product), Address = AddressOf(info) }];
        }
        return [new DeviceBattery(Key("ps", info), NameOf(info, "PlayStation Controller"), DeviceKind.Controller, DeviceSource.Sony, null)
            { Hardware = Devices.Hardware(info.Vendor, info.Product), Address = AddressOf(info) }];
    }

    private IEnumerable<DeviceBattery> ReadApple(AppleMagic.Model model, HidInfo info, HashSet<string> claimed, HashSet<string> answered)
    {
        claimed.Add(info.Path);
        long now = Environment.TickCount64;
        if (_slow.TryGetValue(info.Path, out var until) && now < until) return [];
        byte[]? report;
        using (var device = new HidDevice(info, readWrite: false))
        {
            try { report = device.GetInput(AppleMagic.BatteryReport, Math.Max(info.InputLength, 3), timeoutMs: 800); }
            catch (TimeoutException) { _slow[info.Path] = now + AppleQuietMs; return []; }
        }
        if (report is null || AppleMagic.Battery(report) is not { } battery) return [];
        answered.Add(info.Group);
        string? address = AddressOf(info);
        if (address is null && info.Bluetooth)
        {
            if (!_parentAddresses.TryGetValue(info.Path, out address)) _parentAddresses[info.Path] = address = Hid.ParentAddress(info.Path);
        }
        return [new DeviceBattery(Key("apple", info), NameOf(info, model.Name), model.Kind, DeviceSource.Hid, battery.Percent)
            { Charging = battery.Charging, Hardware = Devices.Hardware(info.Vendor, info.Product), Address = address }];
    }
    private const long AppleQuietMs = 2 * 60_000;
    private readonly Dictionary<string, string?> _parentAddresses = new(StringComparer.OrdinalIgnoreCase);

    private static Func<HidInfo, HashSet<string>, IEnumerable<DeviceBattery>>? Dongle(HidInfo info) => info.Bluetooth ? null
        : Dongles.Find(info.Vendor, info.Product, info.UsagePage, info.ProductName, info.FeatureLength, info.Interface, info.Usage,
            info.InputLength, info.OutputLength, info.Collection, info.OutputIds) switch
        {
            Dongles.Protocol.BitMouse => BitMouse,
            Dongles.Protocol.Compx => Compx,
            Dongles.Protocol.Vgn => Vgn,
            Dongles.Protocol.Endgame => Endgame,
            Dongles.Protocol.Vaxee => Vaxee,
            Dongles.Protocol.Inphic => Inphic,
            Dongles.Protocol.Mchose => Mchose,
            Dongles.Protocol.Ajazz => Ajazz,
            Dongles.Protocol.CompxFramed => CompxFramed,
            Dongles.Protocol.F83 => F83,
            Dongles.Protocol.Nordic => Nordic,
            Dongles.Protocol.MchoseRealtek => MchoseRealtek,
            Dongles.Protocol.Gmouse => Gmouse,
            Dongles.Protocol.Lingbao => Lingbao,
            Dongles.Protocol.Nzxt => Nzxt,
            Dongles.Protocol.Cherry => (info, claimed) => StatusBlock(info, claimed, Dongles.StatusBlock.Cherry),
            Dongles.Protocol.Hecate => (info, claimed) => StatusBlock(info, claimed, Dongles.StatusBlock.Hecate),
            Dongles.Protocol.Asus => ReadAsus,
            Dongles.Protocol.SteelSeries => SteelSeriesMouse,
            Dongles.Protocol.RapooGen1 => RapooGen1,
            Dongles.Protocol.RapooQuery => RapooQuery,
            Dongles.Protocol.Aula => Aula,
            Dongles.Protocol.MchoseKeyboard => MchoseKeyboard,
            Dongles.Protocol.AtkSerial => AtkSerial,
            Dongles.Protocol.EposSerial => EposSerial,
            Dongles.Protocol.CompxSplit => CompxSplit,
            _ => null
        };

    private static DeviceBattery Mouse(string prefix, HidInfo info, string fallback, BatteryRead battery, DeviceKind kind = DeviceKind.Mouse, string? preferredName = null)
        => new(Key(prefix, info), preferredName is { Length: > 0 } ? preferredName : NameOf(info, fallback),
            Devices.Named(info.ProductName) is { } named and not DeviceKind.Other ? named : kind, DeviceSource.Hid, battery.Percent)
        { Charging = battery.Charging, Accuracy = battery.Accuracy, Asleep = battery.Asleep, Hardware = Devices.Hardware(info.Vendor, info.Product), Parts = battery.Parts ?? [] };

    private static IEnumerable<DeviceBattery> BitMouse(HidInfo info, HashSet<string> claimed)
    {
        if (info.Vendor == Dongles.AtkVendor && info.Product == Dongles.AtkNano) return AtkNano(info, claimed);
        using var device = new HidDevice(info);
        foreach (byte target in new byte[] { 1, 0 })
        {
            var read = Hid.Transact<object>([device], () => device.Write(Dongles.BitMouseRequest(0x07, target)), r => Dongles.BitMouseBattery(r) is { } b ? b : null, 500);
            if (read is not BatteryRead battery) continue;
            bool charging = Hid.Transact<object>([device], () => device.Write(Dongles.BitMouseRequest(0x0F, target)), r => Dongles.BitMouseCharging(r) is { } c ? c : null, 500) is true;
            claimed.Add(info.Path);
            return [Mouse("atk", info, "ATK / VXE", battery with { Charging = charging })];
        }
        return [];
    }
    private static IEnumerable<DeviceBattery> AtkNano(HidInfo info, HashSet<string> claimed)
    {
        if (Dongles.AtkNanoInput(info.InputLength, info.InputIds) is not { } input) return [];
        using var device = new HidDevice(info);
        if (Hid.Transact<object>([device], () => device.Write(Dongles.BitMouseRequest(0x07, 1)), r => Dongles.AtkNanoBattery(r, input) is { } b ? b : null, 1000)
            is not BatteryRead battery) return [];
        bool charging = Hid.Transact<object>([device], () => device.Write(Dongles.BitMouseRequest(0x0F, 1)), r => Dongles.AtkNanoCharging(r, input) is { } c ? c : null, 1000) is true;
        claimed.Add(info.Path);
        return [Mouse("atk", info, "ATK / VXE", battery with { Charging = charging })];
    }

    private static IEnumerable<DeviceBattery> Compx(HidInfo info, HashSet<string> claimed)
    {
        using var device = new HidDevice(info);
        var request = Dongles.CompxRequest(0x04);
        object? read = null;
        if (device.SetFeature(request) && device.GetFeature(0x08, Math.Max(17, device.FeatureLength)) is { } feature) read = Dongles.CompxBattery(feature);
        if (read is null)
        {
            try { read = Hid.Transact<object>([device], () => device.Write(request), r => Dongles.CompxBattery(r) is { } b ? b : null, 500); }
            catch (System.ComponentModel.Win32Exception) { }
        }
        if (read is not BatteryRead battery) return [];
        claimed.Add(info.Path);
        return [Mouse("compx", info, "VXE", battery)];
    }

    private static IEnumerable<DeviceBattery> Vgn(HidInfo info, HashSet<string> claimed)
    {
        using var device = new HidDevice(info);
        bool atk = info.Vendor == Dongles.AtkVendor;
        Func<byte[], BatteryRead?> parse = !atk ? Dongles.VgnBattery : info.Product == 0x1012 ? Dongles.EvisionKeyboardBattery : Dongles.AtkKeyboardBattery;
        var read = Hid.Transact<object>([device], () => device.Write(Dongles.VgnRequest()), r => parse(r) is { } b ? b : null, atk ? 500 : Dongles.VgnWaitMs);
        if (read is not BatteryRead battery) return [];
        claimed.Add(info.Path);
        return [Mouse(atk ? "atkkb" : "vgn", info, atk ? "ATK" : "VGN", battery, DeviceKind.Keyboard, atk ? Dongles.AtkKeyboard(info.Product) : null)];
    }

    private const int AulaAsks = 3, AulaWaitMs = 500;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> AulaNames = new(StringComparer.OrdinalIgnoreCase);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> AulaQuiet = new(StringComparer.OrdinalIgnoreCase);
    private static IEnumerable<DeviceBattery> Aula(HidInfo info, HashSet<string> claimed)
    {
        using var device = new HidDevice(info);
        BatteryRead? battery = null;
        bool heard = false;
        int asks = AulaQuiet.TryGetValue(info.Path, out long since) && Environment.TickCount64 - since >= SilentAsleepMs ? 1 : AulaAsks;
        device.Flush();
        for (int ask = 0; ask < asks && battery is null; ask++)
        {
            device.Write(Dongles.AulaRequest(0x05));
            long deadline = Environment.TickCount64 + AulaWaitMs;
            while (battery is null)
            {
                long left = deadline - Environment.TickCount64;
                if (left <= 0 || Hid.ReadAny([device], (int)left, out var report) is null || report is null) break;
                heard = true;
                if (Dongles.AulaModel(report) is { } model) AulaNames[info.Path] = model;
                battery = Dongles.AulaBattery(report, AulaNames.TryGetValue(info.Path, out var named) ? named : null);
            }
        }
        if (heard) AulaQuiet.TryRemove(info.Path, out _); else AulaQuiet.TryAdd(info.Path, Environment.TickCount64);
        if (battery is not { } level) return [];
        claimed.Add(info.Path);
        return [Mouse("aula", info, "Compx 2.4G keyboard", level, DeviceKind.Keyboard, AulaNames.TryGetValue(info.Path, out var name) ? name : null)];
    }

    private static IEnumerable<DeviceBattery> Feature(HidInfo info, HashSet<string> claimed, string prefix, string fallback, byte[] request, int waitMs, Func<byte[], BatteryRead?> parse)
    {
        using var device = new HidDevice(info);
        if (!device.SetFeature(request)) return [];
        Thread.Sleep(waitMs);
        if (device.GetFeature(request[0], device.FeatureLength) is not { } reply || parse(reply) is not { } battery) return [];
        claimed.Add(info.Path);
        return [Mouse(prefix, info, fallback, battery)];
    }
    private static IEnumerable<DeviceBattery> Endgame(HidInfo info, HashSet<string> claimed) => Feature(info, claimed, "endgame", "Endgame Gear", Dongles.EndgameRequest(info.FeatureLength), 350, Dongles.EndgameBattery);
    private static IEnumerable<DeviceBattery> Vaxee(HidInfo info, HashSet<string> claimed) => info.Vendor == 0x3710
        ? Feature(info, claimed, "pulsar", "Pulsar", Dongles.VaxeeRequest(info.FeatureLength), 120, Dongles.VaxeeBattery)
        : Feature(info, claimed, "vaxee", "VAXEE", Dongles.VaxeeRequest(info.FeatureLength), 120, Dongles.VaxeeBattery);

    private static int _inphicSequence;
    private static IEnumerable<DeviceBattery> Inphic(HidInfo info, HashSet<string> claimed)
    {
        using var device = new HidDevice(info);
        if (Dongles.InphicExchange(sequence => device.SetFeature(Dongles.InphicRequest(0x20, sequence)), () => device.GetFeature(0x0C, 33), Thread.Sleep,
            () => (byte)(Interlocked.Increment(ref _inphicSequence) % 255 + 1)) is not { } found) return [];
        claimed.Add(info.Path);
        return [Mouse("inphic", info, "Inphic", found.Read, preferredName: Dongles.InphicModel(found.Reply))];
    }

    private static volatile List<HidInfo> _passInfos = [];
    private static volatile HashSet<string> _present = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> Removals = new(StringComparer.OrdinalIgnoreCase),
        ArrivedAt = new(StringComparer.OrdinalIgnoreCase);
    private sealed record Tried(string Device, string Way, long Start, long End);
    private static readonly List<Tried> Probed = [];
    private const long ProbeHarmMs = 3000, ProbeKeepMs = 15_000, SettleMs = 5000;
    internal static string Collection(HidInfo info) => $"{info.UsagePage:X4}:{info.Usage:X4}:{info.Interface}:{info.Collection}";

    [ThreadStatic] private static int _familyCalls, _familyAsks;

    private static (BatteryRead Read, string? Model, string Way)? Family(HidInfo info, IReadOnlyList<string> ways, Func<string, (BatteryRead Read, string? Model)?> ask,
        IReadOnlySet<string>? probeOnAsleep = null)
    {
        _familyCalls++;
        string device = Devices.Hardware(info.Vendor, info.Product), collection = Collection(info);
        if (ways.Count == 0 || DeviceReadSwitches.IsOff(device)) return null;
        var book = DeviceReadStore.Book;
        bool keptPresent = book.KeptCollection(device) is { } kept && _present.Contains(device + "|" + kept);
        long now = Environment.TickCount64;
        var plan = book.Plan(device, collection, ways, now, keptPresent);
        if (plan.Ways.Count == 0) return null;
        if (plan.Kind == DeviceReadBook.Kind.Probe && ArrivedAt.TryGetValue(device, out var came) && now - came < SettleMs) return null;
        (BatteryRead Read, string? Model, string Way)? asleep = null, tentative = null;
        foreach (var way in plan.Ways)
        {
            bool first = way != plan.Kept;
            long start = Environment.TickCount64;
            (BatteryRead Read, string? Model)? answer;
            bool gone = false;
            _familyAsks++;
            try { answer = first ? DeviceReadStore.Probe(device, way, () => ask(way)) : ask(way); }
            catch (Exception error) when (error is not OutOfMemoryException) { answer = null; gone = Gone(error); }
            if (gone) return asleep;
            if (first) lock (Probed) Probed.Add(new(device, way, start, Environment.TickCount64));
            if (answer is not { } found) continue;
            if (plan.Kind == DeviceReadBook.Kind.Recheck && way != plan.Kept && found.Read is { Percent: null, Asleep: true }) { asleep ??= (found.Read, found.Model, way); continue; }
            if (first && probeOnAsleep?.Contains(way) == true && found.Read is { Percent: null, Asleep: true }) { tentative ??= (found.Read, found.Model, way); continue; }
            book.Answered(device, collection, way, DateTimeOffset.Now);
            return (found.Read, found.Model, way);
        }
        if (tentative is { } settled)
        {
            book.Answered(device, collection, settled.Way, DateTimeOffset.Now);
            return settled;
        }
        book.Silent(device, collection, plan.Kind, Environment.TickCount64);
        return asleep;
    }
    private static bool Gone(Exception error) => error is System.ComponentModel.Win32Exception { NativeErrorCode: 2 or 3 or 1167 or 1617 };

    private void Present(List<HidInfo> infos)
    {
        var devices = _hardware;
        var book = DeviceReadStore.Book;
        long now = Environment.TickCount64;
        bool first = _seen.Count == 0;
        foreach (var device in devices)
            if (!_seen.Contains(device))
            {
                book.Arrived(device);
                if (!first) ArrivedAt[device] = now;
            }
        lock (Probed)
        {
            var harmed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var tries in Probed.GroupBy(tried => tried.Device, StringComparer.OrdinalIgnoreCase))
            {
                long lost;
                if (Removals.TryGetValue(tries.Key, out var removed)) lost = removed;
                else if (_seen.Contains(tries.Key) && !devices.Contains(tries.Key)) lost = now;
                else continue;
                var culprit = tries.Where(tried => tried.Start <= lost && lost <= tried.End + ProbeHarmMs).MaxBy(tried => tried.Start);
                if (culprit is null) continue;
                book.Harmed(culprit.Device, culprit.Way);
                harmed.Add(culprit.Device);
            }
            Probed.RemoveAll(tried => harmed.Contains(tried.Device) || now - tried.End > ProbeKeepMs);
        }
        foreach (var (device, at) in Removals) if (now - at > ProbeKeepMs) Removals.TryRemove(device, out _);
        foreach (var (device, at) in ArrivedAt) if (now - at > SettleMs) ArrivedAt.TryRemove(device, out _);
        _seen.Clear(); _seen.UnionWith(devices);
        _present = infos.Select(info => Devices.Hardware(info.Vendor, info.Product) + "|" + Collection(info)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static void Sort(HidInfo info)
    {
        if (info.Sorted) return;
        info.Dongle = Dongle(info);
        info.Brand = info.Dongle is null && !info.Bluetooth ? BrandFamilies.Find(Shape(info)) : null;
        info.Sorted = true;
    }

    internal static HidShape Shape(HidInfo info) => new(info.Vendor, info.Product, info.UsagePage, info.Usage, info.Interface, info.InputLength,
        info.OutputLength, info.FeatureLength, info.OutputIds, info.FeatureIds, info.ProductName) { InputIds = info.InputIds };

    private static IEnumerable<DeviceBattery> ReadBrand(HidInfo info, HashSet<string> claimed, BrandFamily family, IReadOnlyList<BrandWay> ways)
    {
        var shape = Shape(info);
        var byName = ways.ToDictionary(way => way.Name);
        var onAsleep = ways.Where(way => way.ProbeOnAsleep).Select(way => way.Name).ToHashSet();
        if (Family(info, [.. byName.Keys], name => Run(info, byName[name]) is { } read ? (read, null) : null, onAsleep) is not { } found) return [];
        claimed.Add(info.Path);
        return [Mouse(family.Prefix, info, family.Brand, found.Read, family.WayKind(found.Way) ?? family.Kind(shape) ?? DeviceKind.Other,
            found.Read.Model ?? family.DisplayName(shape))];
    }

    private static readonly Dictionary<string, (long At, BatteryRead? Read)> Spaced = new(StringComparer.OrdinalIgnoreCase);
    private static BatteryRead? Run(HidInfo info, BrandWay way)
    {
        string spacedKey = info.Path + "|" + way.Name;
        if (way.MinIntervalMs > 0)
            lock (Spaced)
                if (Spaced.TryGetValue(spacedKey, out var last) && Environment.TickCount64 - last.At < way.MinIntervalMs) return last.Read;
        BatteryRead? read = null;
        try { read = RunNow(info, way); }
        finally
        {
            if (way.MinIntervalMs > 0)
                lock (Spaced)
                {
                    long now = Environment.TickCount64;
                    if (Spaced.Count > 64) foreach (var (key, (at, _)) in Spaced.ToList()) if (now - at > 3_600_000) Spaced.Remove(key);
                    Spaced[spacedKey] = (now, read);
                }
        }
        return read;
    }

    private static BatteryRead? RunNow(HidInfo info, BrandWay way)
    {
        using var device = new HidDevice(info) { StripZero = way.StripZero };
        bool feature = way.Transport is WayTransport.Feature or WayTransport.FeatureListen or WayTransport.FeatureGet;
        void Send(byte[] frame)
        {
            if (!feature) { device.Write(frame); return; }
            if (!device.SetFeature(frame)) throw new IOException("The feature report was refused.");
        }
        int inputLength = Math.Max(2, info.InputLength);
        T? Ask<T>(byte[] question, Func<byte[], T?> parse) where T : struct
        {
            switch (way.Step)
            {
                case WayStep.SetThenGet:
                {
                    Send(question);
                    Thread.Sleep(way.GapMs);
                    return device.GetFeature(question[0], way.GetLength(question, device.FeatureLength)) is { } reply ? parse(reply) : null;
                }
                case WayStep.Get:
                    return device.GetFeature(question[0], way.GetLength(question, device.FeatureLength)) is { } got ? parse(got) : null;
                case WayStep.WriteThenFetch:
                    return GetInputExchange.Run(() => device.GetInput(way.ReplyId, inputLength), () => Send(question), parse, way.TimeoutMs, way.GapMs,
                        Thread.Sleep, () => Environment.TickCount64);
                default:
                {
                    Action send = way.Step == WayStep.Listen ? () => { } : () => Send(question);
                    return Hid.Transact<object>([device], send, r => parse(r) is { } value ? (object)value : null, way.TimeoutMs) is T answer ? answer : null;
                }
            }
        }
        try
        {
            foreach (var frame in way.Before) { Send(frame); Thread.Sleep(way.GapMs); }
            if (way.Transport == WayTransport.Converse)
            {
                if (way.Converse is not { } converse) return null;
                device.Flush();
                return converse(new Exchange(info.Path, device));
            }
            if (way.Gate is { Length: > 0 } gate && way.Gated is { } gated)
            {
                if (Ask(gate, gated) is not { } linked) return null;
                if (!linked) return new BatteryRead(null, Asleep: true);
            }
            BatteryRead? read = null;
            for (int attempt = 0; attempt < Math.Max(1, way.Attempts) && read is null; attempt++)
            {
                if (attempt > 0) Thread.Sleep(way.GapMs);
                read = Ask(way.Request, way.Parse);
            }
            if (read is { Percent: not null } level && way.Then is { Length: > 0 } then && way.Charging is { } charging && way.Transport != WayTransport.Listen)
            {
                bool? state = null;
                try { state = Ask(then, charging); }
                catch (Exception error) when (error is System.ComponentModel.Win32Exception or TimeoutException or IOException) { }
                read = BrandWay.WithCharging(level, state);
            }
            if (way.Identify is { Length: > 0 } identify && way.Identity is { } identity && way.Transport is not (WayTransport.Listen or WayTransport.Converse)
                && read is { } got)
            {
                var known = Identities.GetValueOrDefault(info.Path);
                if (known.Name is null && known.Tries < BrandWay.IdentifyTries && got.Percent is not null)
                {
                    string? name = null;
                    try { name = Ask(identify, r => identity(r) is { } n ? new Named(n) : (Named?)null)?.Name; }
                    catch (Exception error) when (error is System.ComponentModel.Win32Exception or TimeoutException or IOException) { }
                    known = (name, known.Tries + 1);
                    Identities[info.Path] = known;
                }
                if (known.Name is { Length: > 0 } model) read = got with { Model = model };
            }
            return read;
        }
        finally
        {
            foreach (var frame in way.After) try { Send(frame); } catch (Exception error) when (error is System.ComponentModel.Win32Exception or TimeoutException or IOException) { }
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string? Name, int Tries)> Identities = new(StringComparer.OrdinalIgnoreCase);
    private readonly record struct Named(string Name);

    private sealed class Exchange(string key, HidDevice device) : IHidExchange
    {
        public string Key => key;
        public void Write(byte[] report) => device.Write(report);
        public byte[]? Read(int timeoutMs) => device.Read(Math.Max(1, timeoutMs));
    }

    private static string WayName(Dongles.MchoseRead read) => "mchose." + read.ToString().ToLowerInvariant();
    private static IEnumerable<DeviceBattery> Mchose(HidInfo info, HashSet<string> claimed)
    {
        var reads = Dongles.MchoseReads(info.Product, info.ProductName, info.UsagePage, info.Usage, info.FeatureLength, info.OutputLength, info.OutputIds, info.FeatureIds,
                info.InputIds)
            .ToDictionary(WayName);
        if (Family(info, [.. reads.Keys], way => MchoseAsk(info, reads[way])) is not { } found) return [];
        claimed.Add(info.Path);
        var kind = Dongles.MchoseKind(info.Product, info.ProductName) is { } named and not DeviceKind.Other ? named
            : reads[found.Way] == Dongles.MchoseRead.Audio ? DeviceKind.Headphones : DeviceKind.Mouse;
        var keyed = Dongles.MchoseKind(info.Product, info.ProductName, legacy: true) is { } old and not DeviceKind.Other ? old
            : reads[found.Way] == Dongles.MchoseRead.Audio ? DeviceKind.Headphones : DeviceKind.Mouse;
        string prefix = keyed is DeviceKind.Headphones or DeviceKind.Earbuds ? "headset" : "mchose";
        return [Mouse(prefix, info, "MCHOSE", found.Read, kind, found.Model)];
    }

    // mchose_qhw_keyboard.py counts it (AGPL; facts only).
    private static int _qhwSequence = -1;
    private static Func<(byte[] Request, Func<byte[], BatteryRead?> Parse)> Fixed(byte[] request, Func<byte[], BatteryRead?> parse) => () => (request, parse);

    private static (BatteryRead Read, string? Model)? MchoseAsk(HidInfo info, Dongles.MchoseRead read)
    {
        switch (read)
        {
            case Dongles.MchoseRead.Realtek:
                return RealtekAsk(info) is { } realtek ? (realtek.Read, Dongles.MchoseRealtekModel(realtek.Model)) : null;
            case Dongles.MchoseRead.Gmouse:
            {
                using var device = new HidDevice(info) { StripZero = true };
                if (info.Product == Dongles.MchoseG3V2)
                {
                    var state = Hid.Transact<object>([device], () => device.Write(Dongles.G3V2OnlineRequest()), r => Dongles.G3V2Online(r) is { } s ? s : null, 550) as int?;
                    if (state == 1) return (new(null, Asleep: true), null);
                    if (state is not (null or 0 or 2)) return null;
                }
                return Hid.Transact<object>([device], () => device.Write(Dongles.GmouseRequest()), r => Dongles.GmouseBattery(r) is { } b ? b : null, 800) is BatteryRead battery
                    ? (battery, null) : null;
            }
            default:
            {
                Func<byte[], BatteryRead?> status = Dongles.MchoseStatusHeadsets.Contains(info.Product) ? Dongles.MchoseHeadsetStatus : Dongles.MchoseStatus;
                var (next, attempts, timeout) = read switch
                {
                    Dongles.MchoseRead.Status => (Fixed(Dongles.MchoseStatusRequest(), status), 2, 400),
                    Dongles.MchoseRead.Audio => (Fixed(Dongles.MchoseAudioRequest(), Dongles.MchoseAudio), 2, 400),
                    Dongles.MchoseRead.Config => (Fixed(Dongles.MchoseConfigRequest(), Dongles.MchoseConfig), 2, 400),
                    Dongles.MchoseRead.Qhw => ((Func<(byte[], Func<byte[], BatteryRead?>)>)(() =>
                    {
                        byte sequence = (byte)Interlocked.Increment(ref _qhwSequence);
                        return (Dongles.MchoseQhwRequest(sequence), r => Dongles.MchoseQhw(r, sequence));
                    }), 2, 400),
                    Dongles.MchoseRead.By => (Fixed(Dongles.MchoseKeyboardRequest(), r => Dongles.MchoseKeyboardBattery(r, modelKnown: true)), 1, 1500),
                    // myfinder-device-battery's upstream-protocols.md gives it; AGPL, facts only), and asking again would flush
                    _ => (Fixed(Dongles.MchoseRequest(), Dongles.MchoseBattery), 1, 1500)
                };
                using var device = new HidDevice(info) { StripZero = read is Dongles.MchoseRead.Config };
                for (int attempt = 0; attempt < attempts; attempt++)
                {
                    if (attempt > 0) Thread.Sleep(30);
                    var (request, parse) = next();
                    if (Hid.Transact<object>([device], () => device.Write(request), r => parse(r) is { } b ? b : null, timeout) is BatteryRead battery) return (battery, null);
                }
                return null;
            }
        }
    }

    private static IEnumerable<DeviceBattery> Ajazz(HidInfo info, HashSet<string> claimed)
    {
        using var device = new HidDevice(info) { StripZero = true };
        var reading = Hid.Transact<object>([device], () => device.Write(Dongles.AjazzInfoRequest()), r =>
        {
            if (Dongles.AjazzParseInfo(r) is { } infoReply) return infoReply;
            if (Dongles.AjazzParseStatus(r) is { Online: true, Percent: { } percent } status)
                return new Dongles.AjazzInfo(percent, status.Charging, Connected: true, DeviceId: "");
            return null;
        }, 1500);
        bool cable = info.Vendor == Dongles.AjazzWiredVendor && Dongles.IsAjazzWired(info.Product);
        if (reading is not Dongles.AjazzInfo parsed || Dongles.AjazzBattery(parsed, cable) is not { } battery) return [];
        claimed.Add(info.Path);
        string name = Dongles.AjazzModel(parsed.DeviceId) ?? (parsed.DeviceId.Length > 0 ? parsed.DeviceId : NameOf(info, "AJAZZ"));
        return [Mouse("ajazz", info, "AJAZZ", battery, preferredName: name)];
    }

    private static IEnumerable<DeviceBattery> CompxFramed(HidInfo info, HashSet<string> claimed)
    {
        using var device = new HidDevice(info);
        var read = Hid.Transact<object>([device], () => device.Write(Dongles.CompxRequest(0x04)), r => Dongles.CompxFrame(r, info.Vendor == Dongles.PulsarVendor) is { } b ? b : null, 600);
        if (read is not BatteryRead battery) return [];
        claimed.Add(info.Path);
        string prefix = info.Vendor == Dongles.AtkVendor && Dongles.IsCompxOfficial(info.Vendor, info.Product) ? "atk" : "compx";
        return [Mouse(prefix, info, Dongles.CompxName(info.Vendor, info.Product), battery, Dongles.CompxKind(info.Vendor, info.Product))];
    }

    private static IEnumerable<DeviceBattery> CompxSplit(HidInfo info, HashSet<string> claimed)
    {
        if (Dongles.CompxSplitFind(info.Vendor, info.Product) is not { } model) return [];
        string group = info.Group;
        var replyInfo = _passInfos.FirstOrDefault(other => other.Vendor == info.Vendor && other.Product == info.Product && other.Group == group
            && Dongles.CompxSplitReply(other.UsagePage, other.Usage, other.InputLength));
        if (replyInfo is null || !Dongles.CompxSplitDeclared(model, info.FeatureIds, replyInfo.InputIds)) return [];
        if (Family(info, ["compx.split"], _ => SplitAsk(model, info, replyInfo) is { } read ? (read, null) : null) is not { } found) return [];
        claimed.Add(info.Path); claimed.Add(replyInfo.Path);
        return [Mouse("compx", info, model.Name, found.Read, preferredName: found.Read.Model)];
    }
    private static BatteryRead? SplitAsk(Dongles.CompxSplitModel model, HidInfo command, HidInfo reply)
    {
        using var writer = new HidDevice(command);
        using var reader = new HidDevice(reply);
        void Send(byte code) { if (!writer.SetFeature(Dongles.CompxRequest(code))) throw new IOException("The feature report was refused."); }
        if (model.Online && Hid.Transact<object>([reader], () => Send(0x03), r => Dongles.CompxSplitOnline(r) is { } online ? online : null, 500) is not true)
            return new(null, Asleep: true);
        if (Hid.Transact<object>([reader], () => Send(0x04), r => Dongles.CompxSplitBattery(model, r) is { } read ? read : null, 600) is not BatteryRead battery) return null;
        if (!model.Shared) return battery;
        var known = Identities.GetValueOrDefault(command.Path);
        if (known.Name is null && known.Tries < BrandWay.IdentifyTries && battery.Percent > 0)
        {
            string? name = null;
            try { name = Hid.Transact([reader], () => { if (!writer.SetFeature(Dongles.CompxIdentityRequest())) throw new IOException("The feature report was refused."); }, Dongles.CompxIdentity, 600); }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception or TimeoutException or IOException) { }
            known = (name, known.Tries + 1);
            Identities[command.Path] = known;
        }
        return known.Name is { Length: > 0 } named ? battery with { Model = named } : battery;
    }

    private static IEnumerable<DeviceBattery> F83(HidInfo info, HashSet<string> claimed)
    {
        if (Dongles.F83Find(info.Vendor, info.Product) is not { } model) return [];
        bool wlmouse = Dongles.IsWlmouseF83(model), lamzu = Dongles.IsLamzuF83(model);
        HidDevice Open()
        {
            if (wlmouse) return new HidDevice(info);
            try { return new HidDevice(info); }
            catch (System.ComponentModel.Win32Exception) { return new HidDevice(info, readWrite: false); }
        }
        using var device = Open();
        var request = Dongles.F83Request(model);
        BatteryRead? read = null;
        if (device.SetFeature(request))
        {
            Thread.Sleep(wlmouse || lamzu ? 100 : 34);
            int resends = 0;
            for (int attempt = 0; attempt < 15 && read is null; attempt++)
            {
                if (attempt > 0) Thread.Sleep(wlmouse ? 60 : 50);
                var reply = device.GetFeature(0, Math.Max(65, device.FeatureLength));
                if (reply is null) continue;
                read = Dongles.F83Battery(model, reply);
                if (read is null && wlmouse && resends < 4 && reply.Length > 1 && (reply[0] == 0xA2 || reply[1] == 0xA2))
                {
                    device.SetFeature(request);
                    Thread.Sleep(80);
                    resends++;
                }
                else if (read is null && lamzu && resends < 5 && reply.Length > 1 && reply[0] != 0xA1 && reply[1] != 0xA1)
                {
                    device.SetFeature(request);
                    Thread.Sleep(60);
                    resends++;
                }
            }
        }
        if (wlmouse && read is null && info.InputLength > 0)
        {
            long deadline = Environment.TickCount64 + 500;
            while (read is null)
            {
                long left = deadline - Environment.TickCount64;
                if (left <= 0) break;
                var pkt = device.Read((int)left);
                if (pkt is null) break;
                read = Dongles.WlmouseHeartbeat(pkt);
            }
        }
        if (read is not { } battery) return [];
        claimed.Add(info.Path);
        return [Mouse("f83", info, model.Name, battery, preferredName: model.BrandOnly ? null : model.Name)];
    }

    private static IEnumerable<DeviceBattery> Nordic(HidInfo info, HashSet<string> claimed)
    {
        if (Dongles.NinjutsoLegacy(info.Product, info.ProductName, info.Usage, info.FeatureLength, info.FeatureSizes)) return NinjutsoLegacy(info, claimed);
        bool cable = Dongles.IsNordicCable(info.Product);
        bool sprime = Dongles.IsSprime(info.Product);
        return Feature(info, claimed, sprime ? "sprime" : "nordic", sprime ? "Sprime PM1" : "Ninjutso Sora V2",
            Dongles.NordicRequest(32), 90, reply => Dongles.NordicBattery(reply, cable));
    }
    private static IEnumerable<DeviceBattery> NinjutsoLegacy(HidInfo info, HashSet<string> claimed)
    {
        using var device = new HidDevice(info);
        int? profile = null;
        for (int attempt = 0; attempt < 2 && profile is not (>= 1 and <= 255); attempt++)
        {
            if (!device.SetFeature(Dongles.NinjutsoProfileRequest())) return [];
            Thread.Sleep(15);
            profile = device.GetFeature(0x05, Dongles.NinjutsoProfileLength) is { } reply ? Dongles.NinjutsoProfile(reply) : null;
            if (profile is null) return [];
        }
        if (profile is not (>= 1 and <= 255) || !device.SetFeature(Dongles.NinjutsoSettingsRequest((byte)profile))) return [];
        Thread.Sleep(90);
        if (device.GetFeature(0x04, Dongles.NinjutsoSettingsLength) is not { } settings || Dongles.NinjutsoSettingsBattery(settings) is not { } battery) return [];
        claimed.Add(info.Path);
        return [Mouse("nordic", info, Dongles.NinjutsoLegacyName, battery)];
    }
    private static IEnumerable<DeviceBattery> Lingbao(HidInfo info, HashSet<string> claimed)
        => Feature(info, claimed, "lingbao", Dongles.LingbaoFallbackName, Dongles.LingbaoRequest(), 50, Dongles.LingbaoBattery);

    private static IEnumerable<DeviceBattery> AtkSerial(HidInfo info, HashSet<string> claimed)
    {
        var ports = UsbSerial.Ports(info.Vendor, info.Product);
        if (ports.Count == 0) return [];
        if (Family(info, ["atk.n9-serial"], _ => ports.Select(port => UsbSerial.Exchange(port, AtkHeadsets.SerialBaud, AtkHeadsets.SerialRequest(),
                AtkHeadsets.SerialPacket, AtkHeadsets.SerialBattery, 1500)).FirstOrDefault(read => read is not null) is { } read ? (read, null) : null) is not { } found)
            return [];
        claimed.Add(info.Path);
        string name = AtkHeadsets.SerialProducts.First(p => p.Product == info.Product).Name;
        return [Mouse("atk-headset", info, name, found.Read, DeviceKind.Headphones, name)];
    }

    private static IEnumerable<DeviceBattery> EposSerial(HidInfo info, HashSet<string> claimed)
    {
        var ports = UsbSerial.Ports(info.Vendor, info.Product);
        if (ports.Count == 0) return [];
        if (Family(info, ["epos.gsp370-serial"], _ => ports.Select(port => UsbSerial.AskStream<BatteryRead>(port, Epos.SerialBaud, Epos.SerialRequest(),
                Epos.SerialBattery, Epos.SerialSettleMs, 2000)).FirstOrDefault(read => read is not null) is { } read ? (read, null) : null) is not { } found)
            return [];
        claimed.Add(info.Path);
        string name = Epos.SerialProducts.First(p => p.Product == info.Product).Name;
        return [Mouse("epos", info, name, found.Read, DeviceKind.Headphones, name)];
    }

    private static IEnumerable<DeviceBattery> MchoseRealtek(HidInfo info, HashSet<string> claimed)
    {
        if (RealtekAsk(info) is not { } answer) return [];
        claimed.Add(info.Path);
        return [Mouse("mchose", info, "MCHOSE", answer.Read, preferredName: Dongles.MchoseRealtekModel(answer.Model))];
    }

    private static (BatteryRead Read, int Model)? RealtekAsk(HidInfo info)
    {
        if (info.Vendor == Dongles.MchoseVendor && info.Product == Dongles.MchoseA5V2Receiver) return A5V2Ask(info);
        using var device = new HidDevice(info);
        (BatteryRead Read, int Model)? asleep = null;
        foreach (bool longReport in new[] { false, true })
        {
            var request = Dongles.MchoseRealtekRequest(longReport);
            if (info.FeatureIds.Count > 0 && !info.FeatureIds.Contains(request[0])) continue;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (!device.SetFeature(request)) break;
                Thread.Sleep(120);
                if (device.GetFeature(request[0], Math.Max(request.Length, device.FeatureLength)) is not { } reply || Dongles.MchoseRealtekBattery(reply, info.Vendor) is not { } answer) continue;
                if (!answer.Read.Asleep) return answer;
                asleep = answer;
            }
        }
        return asleep;
    }

    private static (BatteryRead Read, int Model)? A5V2Ask(HidInfo info)
    {
        if (Dongles.MchoseA5V2Request(info.FeatureLength) is not { } request) return null;
        using var device = new HidDevice(info);
        long deadline = Environment.TickCount64 + Dongles.MchoseA5V2BudgetMs;
        byte[]? previous = null, last = null;
        for (int round = 0; round < Dongles.MchoseA5V2Rounds; round++)
        {
            if (Environment.TickCount64 >= deadline || !device.SetFeature(request)) break;
            if (deadline - Environment.TickCount64 < Dongles.MchoseA5V2WaitMs) break;
            Thread.Sleep(Dongles.MchoseA5V2WaitMs);
            byte[]? reply = null;
            try { reply = device.GetFeature(0x11, request.Length); }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception or TimeoutException or IOException) { }
            if (reply is null || Dongles.MchoseA5V2Payload(reply) is not { } payload) { previous = null; continue; }
            if (previous is not null && payload.AsSpan().SequenceEqual(previous)) return Dongles.MchoseA5V2Battery(payload);
            previous = last = payload;
        }
        return last is null ? null : Dongles.MchoseA5V2Battery(last);
    }

    // way (myfinder-device-battery's upstream-protocols.md, AGPL; facts only). An answer is kept for 30 minutes (another
    private sealed record KeyboardIdentity(string? Model, bool Answered, long Next, long Wait);
    private const long IdentityKeptMs = 30 * 60_000, IdentityFirstWaitMs = 60_000;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, KeyboardIdentity> MchoseKeyboardModels = new(StringComparer.OrdinalIgnoreCase);
    private static IEnumerable<DeviceBattery> MchoseKeyboard(HidInfo info, HashSet<string> claimed)
    {
        using var device = new HidDevice(info);
        long now = Environment.TickCount64;
        MchoseKeyboardModels.TryGetValue(info.Path, out var identity);
        if (identity is null || now >= identity.Next)
        {
            if (Hid.Transact<object>([device], () => device.Write(Dongles.AulaRequest(0x05)), r => Dongles.AulaIdentity(r) is { } named ? named : null, 500)
                is ValueTuple<string?, bool> answer)
                identity = new(answer.Item1, true, now + IdentityKeptMs, IdentityFirstWaitMs);
            else
            {
                long wait = identity is { Answered: false } ? identity.Wait : IdentityFirstWaitMs;
                identity = new(identity?.Model, identity?.Answered ?? false, now + wait, Math.Min(wait * 2, IdentityKeptMs));
            }
            MchoseKeyboardModels[info.Path] = identity;
        }
        string? model = identity.Model;
        var read = Hid.Transact<object>([device], () => device.Write(Dongles.MchoseKeyboardRequest()),
            r => Dongles.MchoseKeyboardBattery(r, Dongles.IsMchoseModel(model)) is { } b ? b : null, 1500);
        if (read is not BatteryRead battery) return [];
        claimed.Add(info.Path);
        return [Mouse("mchose", info, "MCHOSE", battery, DeviceKind.Keyboard, model)];
    }

    private static IEnumerable<DeviceBattery> Gmouse(HidInfo info, HashSet<string> claimed)
    {
        if (info.OutputIds.Contains(0xF0) && Dongles.N87Ids.Contains((info.Vendor, info.Product)))
        {
            var ways = AjazzDevices.GmouseWays(Shape(info)).ToDictionary(way => way.Name);
            if (Family(info, [.. ways.Keys], name => Run(info, ways[name]) is { } read ? (read, null) : null) is not { } found) return [];
            claimed.Add(info.Path);
            if (found.Way == AjazzDevices.N87Way.Name) return [Mouse("vgn", info, "VGN N87", found.Read, DeviceKind.Keyboard)];
            if (found.Way == AjazzDevices.G7Way.Name) return [Mouse("mchose", info, "MCHOSE", found.Read)];
            return [Mouse("ajazz", info, "AJAZZ", found.Read)];
        }
        using var device = new HidDevice(info) { StripZero = true };
        var read = Hid.Transact<object>([device], () => device.Write(Dongles.GmouseRequest()), r => Dongles.GmouseBattery(r) is { } b ? b : null, 800);
        if (read is not BatteryRead battery) return [];
        claimed.Add(info.Path);
        if (Dongles.IsAjazzGmouse(info.Vendor, info.Product)) return [Mouse("ajazz", info, "AJAZZ", battery)];
        return [Mouse("mchose", info, "MCHOSE", battery)];
    }

    private static IEnumerable<DeviceBattery> Nzxt(HidInfo info, HashSet<string> claimed)
    {
        using var device = new HidDevice(info);
        var read = Hid.Transact<object>([device], () => device.Write(Dongles.NzxtRequest()), r => Dongles.NzxtBattery(r) is { } b ? b : null, 1500);
        if (read is not BatteryRead battery) return [];
        claimed.Add(info.Path);
        return [Mouse("nzxt", info, "NZXT Lift Elite", battery, preferredName: "NZXT Lift Elite")];
    }

    private static IEnumerable<DeviceBattery> StatusBlock(HidInfo info, HashSet<string> claimed, Dongles.StatusBlock kind)
    {
        using var device = new HidDevice(info);
        var read = Hid.Transact<object>([device], () => device.Write(Dongles.StatusBlockRequest(kind)), r => Dongles.StatusBlockBattery(kind, r) is { } b ? b : null, 700);
        if (read is not BatteryRead battery) return [];
        claimed.Add(info.Path);
        return kind == Dongles.StatusBlock.Cherry
            ? [Mouse("cherry", info, "CHERRY PIXIU75", battery, DeviceKind.Keyboard)]
            : [Mouse("hecate", info, "HECATE G5M Pro", battery)];
    }

    private static IEnumerable<DeviceBattery> ReadAsus(HidInfo info, HashSet<string> claimed)
    {
        if (Asus.Find(info.Vendor, info.Product) is not { } model) return [];
        using var device = new HidDevice(info);
        IReadOnlyList<PartBattery> parts = [];
        if (AskAsus(device, model, found => parts = found) is not { } battery) return [];
        claimed.Add(info.Path);
        return [Mouse("asus", info, model.Name, battery, Asus.Kind(model)) with { Parts = [.. parts.Select(part => part with { Charging = battery.Charging && part.Part != BatteryPart.Case })] }];
    }
    private static BatteryRead? AskAsus(HidDevice device, Asus.Model model, Action<IReadOnlyList<PartBattery>>? parts = null)
    {
        object? reply = null;
        for (int attempt = 0; attempt < 3 && reply is null; attempt++)
            reply = Hid.Transact<object>([device], () => device.Write(Sized(device, Asus.Request(model))), r =>
            {
                var answer = Asus.Reply(model, r);
                if (answer is BatteryRead) parts?.Invoke(Asus.Parts(model, r));
                return answer;
            }, 300);
        if (reply is not BatteryRead battery) return null;
        if (Asus.ChargingRequest(model) is { } second
            && Hid.Transact<object>([device], () => device.Write(Sized(device, second)), r => Asus.Charging(model, r) is { } state ? state : null, 300) is true)
            battery = battery with { Charging = true };
        return battery;
    }
    private static byte[] Sized(HidDevice device, byte[] request) { Array.Resize(ref request, device.OutputLength); return request; }

    private static IEnumerable<DeviceBattery> ReadOmni(List<HidInfo> receiver, HashSet<string> claimed)
    {
        foreach (var each in receiver) claimed.Add(each.Path);
        HidInfo? Channel(int collection) => receiver.FirstOrDefault(info => info.Interface == Asus.OmniInterface && info.Collection == collection && info.OutputLength >= 64);
        if (Channel(Asus.OmniTableCollection) is not { } tableInfo) return [];
        IReadOnlyList<Asus.Model>? paired;
        using (var table = new HidDevice(tableInfo))
            paired = Hid.Transact<IReadOnlyList<Asus.Model>>([table], () => table.Write(Sized(table, Asus.OmniTableRequest())), Asus.OmniTable, 700);
        var found = new List<DeviceBattery>();
        foreach (var model in paired ?? [])
        {
            if (Channel(model.Collection) is not { } info) continue;
            try
            {
                using var device = new HidDevice(info);
                if (AskAsus(device, model) is not { } battery) continue;
                found.Add(new DeviceBattery(Key("asus", info) + $":{model.Product:X4}", model.Name, Asus.Kind(model), DeviceSource.Hid, battery.Percent)
                    { Charging = battery.Charging, Accuracy = battery.Accuracy, Asleep = battery.Asleep, Hardware = Devices.Hardware(info.Vendor, info.Product) });
            }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception or TimeoutException or IOException) { }
        }
        return found;
    }

    private static IEnumerable<DeviceBattery> RapooGen1(HidInfo info, HashSet<string> claimed)
    {
        using var device = new HidDevice(info);
        var request = Dongles.RapooGen1Request(cable: info.Product == 0x4431);
        long deadline = Environment.TickCount64 + 1500;
        for (int sends = 0; sends < 4 && Environment.TickCount64 < deadline; sends++)
        {
            device.Write(request);
            long sent = Environment.TickCount64;
            bool busy = false;
            while (Environment.TickCount64 < deadline)
            {
                Thread.Sleep(5);
                byte[]? reply;
                try { reply = device.GetInput(Dongles.RapooGen1Report, Math.Max(33, device.InputLength), 300); }
                catch (TimeoutException) { continue; }
                if (reply is null || Dongles.RapooGen1Status(reply) is not { } ok) continue;
                if (!ok) { busy = true; continue; }
                if (busy)
                {
                    if (Dongles.RapooGen1Battery(reply) is not { } battery) break;
                    claimed.Add(info.Path);
                    return [Mouse("rapoo", info, "Rapoo VT3 PRO", battery)];
                }
                if (Environment.TickCount64 - sent >= 100) break;
            }
        }
        return [];
    }

    private static IEnumerable<DeviceBattery> RapooQuery(HidInfo info, HashSet<string> claimed)
    {
        using var device = new HidDevice(info);
        var request = Dongles.RapooGen1Request(cable: false);
        long deadline = Environment.TickCount64 + 1500;
        for (int sends = 0; sends < 4 && Environment.TickCount64 < deadline; sends++)
        {
            device.Write(request);
            Thread.Sleep(100);
            byte[]? reply;
            try { reply = device.GetInput(Dongles.RapooGen1Report, device.InputLength, 300); }
            catch (TimeoutException) { continue; }
            if (reply is not null && Dongles.RapooGen1Status(reply) == true && Dongles.RapooGen1Battery(reply) is { } battery)
            {
                claimed.Add(info.Path);
                return [Mouse("rapoo", info, "Rapoo Mouse", battery, preferredName: Pushes.RapooMice.GetValueOrDefault(info.Product))];
            }
        }
        return [];
    }

    private static IEnumerable<DeviceBattery> SteelSeriesMouse(HidInfo info, HashSet<string> claimed)
    {
        if (SteelSeriesMice.Find(info.Vendor, info.Product) is not { } model) return [];
        using var device = new HidDevice(info);
        var read = Hid.Transact<object>([device], () => device.Write(SteelSeriesMice.Request(model)), r => SteelSeriesMice.Battery(model, r) is { } b ? b : null, 600);
        if (read is not BatteryRead battery) return [];
        claimed.Add(info.Path);
        return [Mouse("steelseries", info, model.Name, battery) with { Source = DeviceSource.SteelSeries }];
    }

    private static DeviceBattery? ReadUsage(HidInfo info)
    {
        using var device = new HidDevice(info, readWrite: false);
        return StandardBattery(info, field => Hid.BatteryValue(device, field, info));
    }

    internal static DeviceBattery? StandardBattery(HidInfo info, Func<HidBatteryField, int?> read)
    {
        BatteryReportType? timedOut = null;
        int? percent = null;
        bool? charging = null;
        foreach (var battery in info.BatteryFields)
        {
            if (battery.Type == timedOut || (battery.Charging ? charging.HasValue : percent.HasValue)) continue;
            int? raw;
            try { raw = read(battery); }
            catch (TimeoutException) { timedOut = battery.Type; continue; }
            if (raw is not { } value) continue;
            if (battery.Charging)
            {
                if (value is 0 or 1) charging = value == 1;
            }
            else percent = HidBattery.Percent(value, battery.Min, battery.Max);
        }
        if (percent is null && charging != true)
        {
            if (timedOut is not null) throw new TimeoutException();
            return null;
        }
        var cable = UsbCable(info);
        var kind = cable?.Kind ?? Devices.Named(info.ProductName) ?? (info.UsagePage, info.Usage) switch
        {
            (0x01, 0x06) => DeviceKind.Keyboard, (0x01, 0x02) => DeviceKind.Mouse, (0x01, 0x04 or 0x05) => DeviceKind.Controller, (0x0D, _) => DeviceKind.Pen, _ => DeviceKind.Other
        };
        return new DeviceBattery(Key("hid", info), cable?.Model ?? NameOf(info, Devices.KindName(kind)), kind, DeviceSource.Hid, percent)
            { Charging = charging == true, Hardware = Devices.Hardware(info.Vendor, info.Product), Address = AddressOf(info) };
    }

    private sealed class LogitechReader
    {
        private sealed class Slot { public string Key = "", Name = "", Hardware = ""; public bool Legacy, Empty, Asleep; public DeviceKind Kind = DeviceKind.Other; public readonly Dictionary<int, byte> Features = []; public DeviceBattery? Last; public long LastAt; }
        private const long Asleep = 10 * 60_000;
        private static DeviceBattery? Remembered(Slot? slot) => slot?.Last is { } last && Environment.TickCount64 - slot.LastAt < Asleep ? last with { Charging = false, Asleep = true } : null;
        private readonly Dictionary<string, Slot> _known = [];
        private readonly HashSet<string> _silent = [];
        public void Clear() { _known.Clear(); _silent.Clear(); }
        public string? Receiver(string key) => _known.FirstOrDefault(pair => pair.Value.Key == key).Key is { } slot ? slot[..slot.LastIndexOf('|')] : null;

        public List<HidppEvents.Group> Groups { get; } = [];

        public IEnumerable<DeviceBattery> Read(List<HidInfo> collections, HashSet<string> claimed, bool atOnce = true, IReadOnlySet<(string Group, byte Index)>? linked = null, IReadOnlySet<string>? turnedOn = null)
        {
            var found = new List<DeviceBattery>();
            var shorts = collections.Where(info => info.UsagePage == 0xFF00 && info.Usage == 0x0001).GroupBy(info => info.Group).ToDictionary(g => g.Key, g => g.First());
            Groups.Clear();
            foreach (var longInfo in collections.Where(info => info.UsagePage == 0xFF00 ? info.Usage == 0x0002 : Hidpp.HeadsetCollection(info.Product, info.UsagePage, info.Usage, info.InputLength, info.OutputIds)))
            {
                string group = longInfo.Group;
                shorts.TryGetValue(group, out var shortInfo);
                bool receiver = longInfo.UsagePage == 0xFF00 && Hidpp.IsReceiver(longInfo.Product, longInfo.ProductName);
                Groups.Add(new HidppEvents.Group(group, longInfo, shortInfo, receiver));
                Channel channel;
                try { channel = new Channel(longInfo, shortInfo); }
                catch { continue; }
                using (channel)
                {
                    claimed.Add(longInfo.Path); if (shortInfo is not null) claimed.Add(shortInfo.Path);
                    var use = new Use(DeviceUse.Of(longInfo.Path), [.. _known.Where(pair => pair.Key.StartsWith(group + "|", StringComparison.Ordinal) && !pair.Value.Empty).Select(pair => pair.Value.Kind)]);
                    bool switchedOn = turnedOn is { Count: > 0 } && turnedOn.Contains(Devices.Hardware(longInfo.Vendor, longInfo.Product));
                    foreach (var index in Hidpp.Indices(receiver))
                    {
                        DeviceBattery? device;
                        bool now = atOnce || switchedOn || linked is { Count: > 0 } && linked.Contains((group, index));
                        try { device = ReadOne(channel, group, index, longInfo, now, use); }
                        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { device = Remembered(_known.GetValueOrDefault(group + "|" + index)); }
                        if (device is null) continue;
                        int same = found.FindIndex(known => known.Key == device.Key);
                        if (same < 0) found.Add(device);
                        else if (found[same].Asleep && !device.Asleep) found[same] = device;
                    }
                }
            }
            return found;
        }

        private sealed record Use(string? Device, List<DeviceKind> Kinds);

        private DeviceBattery? ReadOne(Channel channel, string group, byte index, HidInfo info, bool atOnce, Use use)
        {
            string slotKey = group + "|" + index;
            _known.TryGetValue(slotKey, out var slot);
            if (slot is { Empty: false, Last: { } last } && DeviceUses.Among(slot.Kind, use.Kinds) is { } from)
            {
                if (atOnce) DeviceUse.Asked(use.Device, from, "logitech:" + slotKey);
                else if (!DeviceUse.Due(use.Device, from, "logitech:" + slotKey)) return slot.Asleep ? Remembered(slot) : last;
            }
            try
            {
                var version = channel.Request(index, 0x00, 1, [0, 0, 0x5A], Hidpp.PingTimeout(_silent.Contains(slotKey)));
                _silent.Remove(slotKey);
                if (version[0] < 2) return null;
            }
            catch (TimeoutException) { _silent.Add(slotKey); if (slot is not null) slot.Asleep = true; return Remembered(slot); }
            catch (HidppError error)
            {
                _silent.Remove(slotKey);
                switch (Hidpp.Ping(error.Code))
                {
                    case Hidpp.PingError.Legacy:
                        if (Registers(channel, index, info) is not { } read) return Remembered(slot is { Legacy: true } ? slot : null);
                        _known[slotKey] = new Slot { Key = read.Key, Name = read.Name, Legacy = true, Last = read, LastAt = Environment.TickCount64, Kind = read.Kind, Hardware = read.Hardware ?? "" };
                        return read;
                    case Hidpp.PingError.Empty:
                        if (slot is not null) _known[slotKey] = slot = new Slot { Key = slot.Key, Hardware = slot.Hardware, Empty = true, Last = slot.Last, LastAt = slot.LastAt };
                        return Remembered(slot);
                    default:
                        if (slot is not null) slot.Asleep = true;
                        return Remembered(slot);
                }
            }
            if (slot is { Legacy: true } or { Empty: true }) slot = null;
            var device = new Device(channel, index, slot ?? new Slot());
            try
            {
                if (slot is null)
                {
                    var identity = device.Call(Hidpp.DeviceInfo, 0);
                    string unit = identity is { Length: >= 5 } ? Convert.ToHexString(identity, 1, 4) : "";
                    device.Slot.Key = "logitech:" + (unit.Length > 0 && unit != "00000000" && info.Product != Hidpp.G535 ? unit : $"{info.Product:X4}:{index}");
                    device.Slot.Hardware = Devices.Hardware(info.Vendor, info.Product);
                    string name = device.ReadName();
                    device.Slot.Name = name.Length > 0 ? name : info.ProductName.Length > 0 && index == 0xFF ? info.ProductName : Hidpp.HeadsetName(info.Product) ?? "Logitech #" + index;
                    device.Slot.Kind = device.ReadKind();
                    if (device.Slot.Kind == DeviceKind.Other && Hidpp.HeadsetName(info.Product) is not null) device.Slot.Kind = DeviceKind.Headphones;
                    _known[slotKey] = slot = device.Slot;
                }
                if (device.ReadBattery() is not { } battery) return Remembered(slot);
                return Take(slot, battery);
            }
            catch (Exception error) when (error is TimeoutException or HidppError)
            {
                slot?.Features.Clear();
                if (slot is not null) slot.Asleep = true;
                return Remembered(slot);
            }
        }

        private static DeviceBattery Take(Slot slot, BatteryRead battery)
        {
            slot.Last = new DeviceBattery(slot.Key, slot.Name, slot.Kind != DeviceKind.Other ? slot.Kind : Devices.Named(slot.Name) ?? DeviceKind.Other, DeviceSource.Logitech, battery.Percent)
            { Charging = battery.Charging, Accuracy = battery.Accuracy, Hardware = slot.Hardware.Length > 0 ? slot.Hardware : null };
            slot.LastAt = Environment.TickCount64;
            slot.Asleep = false;
            return slot.Last;
        }

        public Dictionary<(string Group, byte Index), (byte Feature, int Battery)> BatteryIndices()
        {
            var indices = new Dictionary<(string, byte), (byte, int)>();
            foreach (var (slotKey, slot) in _known)
            {
                if (slot.Legacy) continue;
                int bar = slotKey.LastIndexOf('|');
                if (!byte.TryParse(slotKey[(bar + 1)..], out var index)) continue;
                if (slot.Features.TryGetValue(Hidpp.UnifiedBattery, out var unified) && unified != 0) indices[(slotKey[..bar], index)] = (unified, Hidpp.UnifiedBattery);
                else if (slot.Features.TryGetValue(Hidpp.BatteryStatus, out var status) && status != 0) indices[(slotKey[..bar], index)] = (status, Hidpp.BatteryStatus);
            }
            return indices;
        }

        public DeviceBattery? Event(string group, byte index, int battery, byte[] parameters)
        {
            if (!_known.TryGetValue(group + "|" + index, out var slot) || slot.Legacy || slot.Empty || slot.Key.Length == 0) return null;
            var read = battery == Hidpp.UnifiedBattery ? Hidpp.Unified(parameters) : Hidpp.Status(parameters);
            return read is { } level ? Take(slot, level) : null;
        }

        public DeviceBattery? LinkLost(string group, byte index)
        {
            if (!_known.TryGetValue(group + "|" + index, out var slot) || slot.Last is not { } last) return null;
            slot.Asleep = true;
            return last with { Charging = false, Asleep = true };
        }

        private static DeviceBattery? Registers(Channel channel, byte index, HidInfo info)
        {
            BatteryRead? read = null;
            try { read = Hidpp.Mileage(channel.Register(index, 0x0D)); }
            catch (Exception error) when (error is TimeoutException or HidppError) { }
            if (read is null)
                try { read = Hidpp.Level(channel.Register(index, 0x07)); }
                catch (Exception error) when (error is TimeoutException or HidppError) { }
            if (read is not { } battery) return null;
            string name = index == 0xFF && info.ProductName.Length > 0 ? info.ProductName : "Logitech #" + index;
            return new DeviceBattery($"logitech:{info.Product:X4}:{index}", name, Devices.Named(name) ?? DeviceKind.Other, DeviceSource.Logitech, battery.Percent)
            { Charging = battery.Charging, Accuracy = battery.Accuracy, Hardware = Devices.Hardware(info.Vendor, info.Product) };
        }

        private sealed class HidppError(int code) : Exception($"HID++ error 0x{code:X2}") { public int Code { get; } = code; }

        private sealed class Channel : IDisposable
        {
            private readonly HidDevice _long;
            private readonly List<HidDevice> _all = [];
            public Channel(HidInfo longInfo, HidInfo? shortInfo)
            {
                _long = new HidDevice(longInfo); _all.Add(_long);
                if (shortInfo is not null) try { _all.Add(new HidDevice(shortInfo)); } catch { }
            }
            public void Dispose() { foreach (var device in _all) device.Dispose(); }

            public byte[] Request(byte index, byte feature, int function, byte[] parameters, int timeoutMs = Hidpp.RequestTimeoutMs)
            {
                var message = Hidpp.Request(index, feature, function, parameters);
                var result = Hid.Transact<object>(_all, () => _long.Write(message), report =>
                {
                    var (reply, error) = Hidpp.Match(report, index, feature, function);
                    return reply is not null ? reply : error is { } code ? new HidppError(code) : null;
                }, timeoutMs);
                return result switch { byte[] reply => reply, HidppError error => throw error, _ => throw new TimeoutException() };
            }

            public byte[] Register(byte index, byte register)
            {
                if (_all.Count < 2) throw new HidppError(0);
                var shortDevice = _all[1];
                var result = Hid.Transact<object>(_all, () => shortDevice.Write(Hidpp.RegisterRequest(index, register)), report =>
                {
                    if (report.Length < 6 || report[1] != index) return null;
                    if (report[2] == 0x81 && report[3] == register) return report[4..];
                    if (report[2] == 0x8F && report[3] == 0x81 && report[4] == register) return new HidppError(report[5]);
                    return null;
                }, Hidpp.RequestTimeoutMs);
                return result switch { byte[] reply => reply, HidppError error => throw error, _ => throw new TimeoutException() };
            }
        }

        private sealed class Device(Channel channel, byte index, Slot slot)
        {
            public readonly Slot Slot = slot;

            public byte[]? Call(int feature, int function, params byte[] parameters)
            {
                if (!Slot.Features.TryGetValue(feature, out var featureIndex))
                    Slot.Features[feature] = featureIndex = channel.Request(index, 0x00, 0, Hidpp.FeatureParameters(feature))[0];
                return featureIndex == 0 ? null : channel.Request(index, featureIndex, function, parameters);
            }

            public string ReadName()
            {
                var count = Call(Hidpp.DeviceName, 0);
                if (count is null) return "";
                var name = new List<byte>();
                while (name.Count < count[0])
                {
                    var chunk = Call(Hidpp.DeviceName, 1, (byte)name.Count);
                    var part = (chunk ?? []).Take(count[0] - name.Count).TakeWhile(b => b != 0).ToArray();
                    if (part.Length == 0) break;
                    name.AddRange(part);
                }
                return System.Text.Encoding.UTF8.GetString([.. name]).Trim();
            }

            public DeviceKind ReadKind() => Call(Hidpp.DeviceName, 2) is { } reply ? Hidpp.Kind(reply[0]) : DeviceKind.Other;

            public BatteryRead? ReadBattery()
            {
                if (Call(Hidpp.UnifiedBattery, 1) is { } status && Hidpp.Unified(status) is { } unified) return unified;
                if (Call(Hidpp.BatteryStatus, 0) is { } level && Hidpp.Status(level) is { } read) return read;
                if (Call(Hidpp.BatteryVoltage, 0) is { } voltage && Hidpp.Voltage(voltage) is { } volts) return volts;
                bool g535 = Slot.Hardware == Devices.Hardware(Hidpp.Vendor, Hidpp.G535);
                try { return Call(Hidpp.AdcMeasurement, 0) is { } adc ? Hidpp.Adc(adc, g535) : null; }
                catch (HidppError) when (Slot.Features.GetValueOrDefault(Hidpp.AdcMeasurement) != 0) { return null; }
            }
        }
    }
}
