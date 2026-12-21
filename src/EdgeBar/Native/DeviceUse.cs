using System.Runtime.InteropServices;
using EdgeBar.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace EdgeBar.Native;

internal static class DeviceUse
{
    private static readonly object Gate = new();
    private static readonly DeviceUseBook Book = new();
    private static readonly Dictionary<IntPtr, string?> Handles = [];
    private static readonly Dictionary<string, string?> Paths = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> Nodes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Seen = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Guid?> Containers = new(StringComparer.OrdinalIgnoreCase);
    private static Dictionary<Guid, List<string>> _sound = [];
    private const long Unlisted = -1;
    private static long _listedAt = Unlisted, _soundAt = Unlisted;
    private static volatile bool _on;
    public static event Action? Changed;
    public static bool On => _on;

    public static void Start()
    {
        if (_on) return;
        _on = true;
        lock (Gate) { Book.Clear(); Handles.Clear(); Pads.Clear(); Seen.Clear(); Containers.Clear(); _listedAt = _soundAt = Unlisted; }
        var thread = new Thread(Listen) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "EdgeBar device use" };
        _thread = thread;
        thread.Start();
        Changed?.Invoke();
    }

    public static void Stop()
    {
        if (!_on) return;
        _on = false;
        lock (Gate)
        {
            Book.Hears(InputFrom.Pointer, false); Book.Hears(InputFrom.Pad, false); Book.Hears(InputFrom.Sound, false);
            if (_window != IntPtr.Zero) PostMessage(_window, WmClose, IntPtr.Zero, IntPtr.Zero);
            _window = IntPtr.Zero;
        }
        _thread = null;
        Changed?.Invoke();
    }

    public static string? Of(string path)
    {
        lock (Gate)
        {
            if (!Paths.TryGetValue(path, out var device)) Paths[path] = device = Find(path);
            return device;
        }
    }

    private static string? Find(string path)
    {
        try
        {
            if (CM_Locate_DevNodeW(out uint node, Hid.InstanceId(path), 0) != 0) return null;
            for (int depth = 0; depth < 5; depth++)
            {
                var buffer = new char[512];
                if (CM_Get_Device_IDW(node, buffer, buffer.Length, 0) != 0) return null;
                string id = new string(buffer).TrimEnd('\0');
                if (id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) && !id.Contains("&MI_", StringComparison.OrdinalIgnoreCase))
                {
                    string device = id.ToUpperInvariant();
                    Nodes[device] = id;
                    return device;
                }
                if ((id.StartsWith(@"BTHENUM\", StringComparison.OrdinalIgnoreCase) || id.StartsWith(@"BTHLEDEVICE\", StringComparison.OrdinalIgnoreCase)
                    || id.StartsWith(@"BTHLE\", StringComparison.OrdinalIgnoreCase)) && Devices.AddressIn(id) is { } address)
                {
                    string device = Bluetooth(address);
                    Nodes.TryAdd(device, id);
                    return device;
                }
                if (CM_Get_Parent(out uint parent, node, 0) != 0) return null;
                node = parent;
            }
        }
        catch { }
        return null;
    }

    public static string Bluetooth(string address) => "BT:" + address.Replace(":", "", StringComparison.Ordinal).ToUpperInvariant();

    public static bool Due(string? device, InputFrom from, string reader)
    {
        if (device is null || !_on) return true;
        long now = Environment.TickCount64;
        try
        {
            lock (Gate)
            {
                Prepare(device, from, now);
                bool due = Book.Due(device, from, reader, now);
                Arm();
                return due;
            }
        }
        catch { return true; }
    }

    public static void Asked(string? device, InputFrom from, string reader)
    {
        if (device is null || !_on) return;
        long now = Environment.TickCount64;
        try { lock (Gate) { Prepare(device, from, now); Book.Asked(device, from, reader, now); Arm(); } }
        catch { }
    }

    public static bool PadUsedWithin(long milliseconds)
    {
        if (!_on) return false;
        lock (Gate) return Book.UsedSince(InputFrom.Pad, Environment.TickCount64 - milliseconds);
    }

    public static string? PadWith(int vendor, int product)
    {
        if (!_on) return null;
        try
        {
            lock (Gate)
            {
                Relist(Environment.TickCount64, force: false);
                var found = Pads.Values.Where(pad => pad.Vendor == vendor && pad.Product == product && pad.Device is not null).Select(pad => pad.Device!).Distinct().ToList();
                return found.Count == 1 ? found[0] : null;
            }
        }
        catch { return null; }
    }

    public static void HearsKeys(bool hears) { lock (Gate) Book.Hears(InputFrom.Keys, hears); }

    public static void KeyFrom(IntPtr input)
    {
        try { if (_on && Header(input) is { Type: RimTypeKeyboard } header) Used(header.Device, InputFrom.Keys); }
        catch { }
    }

    private static void Used(IntPtr handle, InputFrom from)
    {
        if (handle == IntPtr.Zero) return;
        long now = Environment.TickCount64;
        lock (Gate)
        {
            if (DeviceOf(handle) is { } device) Book.Use(device, from, now);
        }
    }

    private static string? DeviceOf(IntPtr handle)
    {
        if (!Handles.TryGetValue(handle, out var device)) Handles[handle] = device = NameOf(handle) is { } name ? Of(name) : null;
        return device;
    }

    private static void Prepare(string device, InputFrom from, long now)
    {
        bool known = Book.Known(device);
        Relist(now, force: !known && _listedAt != Unlisted && now - _listedAt >= 2_000);
        if (from is not (InputFrom.Sound or InputFrom.Any)) return;
        bool added = Seen.Add(device);
        if (added || _soundAt == Unlisted || now - _soundAt >= 10_000) ListSound(now);
        if (Book.Listed(device, InputFrom.Sound) && Sounding(device)) Book.Use(device, InputFrom.Sound, now);
    }

    private static void Relist(long now, bool force)
    {
        if (!force && _listedAt != Unlisted && now - _listedAt < 10_000) return;
        _listedAt = now;
        uint count = 0, size = (uint)Marshal.SizeOf<RAWINPUTDEVICELIST>();
        if (GetRawInputDeviceList(null, ref count, size) == uint.MaxValue || count == 0) return;
        var list = new RAWINPUTDEVICELIST[count + 4];
        count = (uint)list.Length;
        uint listed = GetRawInputDeviceList(list, ref count, size);
        if (listed == uint.MaxValue) return;
        var pointers = new List<string>();
        var keyboards = new List<string>();
        var pads = new List<string>();
        Handles.Clear(); Pads.Clear();
        for (int i = 0; i < listed; i++)
        {
            var (handle, type) = (list[i].Device, list[i].Type);
            if (type == RimTypeHid)
            {
                if (Info(handle) is not { Page: 0x01, Usage: 0x04 or 0x05 } info) continue;
                var pad = DeviceOf(handle);
                Pads[handle] = new Pad(pad, info.Vendor, info.Product);
                if (pad is not null) pads.Add(pad);
                continue;
            }
            if (type is not (RimTypeMouse or RimTypeKeyboard) || DeviceOf(handle) is not { } device) continue;
            (type == RimTypeMouse ? pointers : keyboards).Add(device);
        }
        Book.List(InputFrom.Pointer, pointers);
        Book.List(InputFrom.Keys, keyboards);
        Book.List(InputFrom.Pad, pads);
    }

    private static void ListSound(long now)
    {
        _soundAt = now;
        try
        {
            var sound = new Dictionary<Guid, List<string>>();
            using (var enumerator = new MMDeviceEnumerator())
            {
                var endpoints = enumerator.EnumerateAudioEndPoints(DataFlow.All, DeviceState.Active);
                for (int i = 0; i < endpoints.Count; i++)
                {
                    using var endpoint = endpoints[i];
                    if (Container(@"SWD\MMDEVAPI\" + endpoint.ID) is not { } container) continue;
                    if (!sound.TryGetValue(container, out var ids)) sound[container] = ids = [];
                    ids.Add(endpoint.ID);
                }
            }
            _sound = sound;
            var listed = new List<string>();
            foreach (var device in Seen)
            {
                if (!Containers.TryGetValue(device, out var container)) Containers[device] = container = Nodes.TryGetValue(device, out var node) ? Container(node) : null;
                if (container is { } found && sound.ContainsKey(found)) listed.Add(device);
            }
            Book.List(InputFrom.Sound, listed);
            Book.Hears(InputFrom.Sound, _on);
        }
        catch { Book.Hears(InputFrom.Sound, false); }
    }

    private static bool Sounding(string device)
    {
        if (!Containers.TryGetValue(device, out var container) || container is not { } found || !_sound.TryGetValue(found, out var ids)) return false;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var id in ids)
            {
                using var endpoint = enumerator.GetDevice(id);
                var manager = endpoint.AudioSessionManager;
                try
                {
                    var sessions = manager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        using var session = sessions[i];
                        if (session.State == AudioSessionState.AudioSessionStateActive) return true;
                    }
                }
                finally { manager.Dispose(); }
            }
        }
        catch { }
        return false;
    }

    private static Guid? Container(string instance)
    {
        if (CM_Locate_DevNodeW(out uint node, instance, 0) != 0) return null;
        var key = ContainerKey;
        var buffer = new byte[16];
        uint size = 16;
        if (CM_Get_DevNode_PropertyW(node, ref key, out _, buffer, ref size, 0) != 0 || size != 16) return null;
        var container = new Guid(buffer);
        return container == NullContainer || container == Guid.Empty ? null : container;
    }
    private static readonly Guid NullContainer = new("00000000-0000-0000-ffff-ffffffffffff");
    private static readonly DEVPROPKEY ContainerKey = new() { Category = new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), Id = 2 };

    private sealed record Pad(string? Device, int Vendor, int Product);
    private static readonly Dictionary<IntPtr, Pad> Pads = [];
    private static readonly Dictionary<IntPtr, byte[]> Reports = [];
    private static readonly Dictionary<IntPtr, PadParser?> Parsers = [];
    private static readonly Dictionary<IntPtr, (HashSet<int> Buttons, Dictionary<int, (long, int)> Axes)> States = [];

    private sealed class PadParser
    {
        private readonly byte[] _preparsed;
        private readonly List<(ushort Usage, ushort Link, int Bits)> _axes = [];
        private readonly int _buttons;
        public PadParser(byte[] preparsed)
        {
            _preparsed = preparsed;
            var handle = GCHandle.Alloc(_preparsed, GCHandleType.Pinned);
            try
            {
                IntPtr data = handle.AddrOfPinnedObject();
                _buttons = Math.Max(0, HidP_MaxUsageListLength(0, 0x09, data));
                ushort length = 64;
                var caps = new byte[72 * length];
                if (HidP_GetValueCaps(0, caps, ref length, data) == HidpStatusSuccess)
                    for (int i = 0; i < length; i++)
                    {
                        int at = i * 72;
                        ushort page = BitConverter.ToUInt16(caps, at);
                        bool range = caps[at + 12] != 0;
                        ushort link = BitConverter.ToUInt16(caps, at + 6), bits = BitConverter.ToUInt16(caps, at + 18);
                        ushort usage = BitConverter.ToUInt16(caps, at + 56);
                        if (page == 0x01 && !range && usage is >= 0x30 and <= 0x35 or 0x39) _axes.Add((usage, link, bits));
                    }
            }
            finally { handle.Free(); }
        }

        public (HashSet<int> Buttons, Dictionary<int, (long, int)> Axes)? Read(byte[] report)
        {
            var handle = GCHandle.Alloc(_preparsed, GCHandleType.Pinned);
            try
            {
                IntPtr data = handle.AddrOfPinnedObject();
                var buttons = new HashSet<int>();
                if (_buttons > 0)
                {
                    var usages = new ushort[_buttons];
                    int count = _buttons;
                    if (HidP_GetUsages(0, 0x09, 0, usages, ref count, data, report, report.Length) == HidpStatusSuccess)
                        for (int i = 0; i < count; i++) buttons.Add(usages[i]);
                }
                var axes = new Dictionary<int, (long, int)>();
                foreach (var (usage, link, bits) in _axes)
                    if (HidP_GetUsageValue(0, 0x01, link, usage, out uint value, data, report, (uint)report.Length) == HidpStatusSuccess)
                        axes[usage] = (value, bits);
                return axes.Count == 0 && _axes.Count > 0 ? null : (buttons, axes);
            }
            finally { handle.Free(); }
        }
    }

    private static void PadReport(IntPtr input, IntPtr handle)
    {
        uint size = 0, header = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        if (GetRawInputData(input, RidInput, null, ref size, header) != 0 || size <= header + 8 || size > 65536) return;
        var buffer = new byte[size];
        if (GetRawInputData(input, RidInput, buffer, ref size, header) == uint.MaxValue) return;
        int each = BitConverter.ToInt32(buffer, (int)header), count = BitConverter.ToInt32(buffer, (int)header + 4);
        if (each <= 0 || count <= 0 || header + 8 + (long)each * count > size) return;
        Reports[handle] = buffer.AsSpan((int)header + 8 + each * (count - 1), each).ToArray();
    }

    private static void PadSampled()
    {
        long now = Environment.TickCount64;
        foreach (var (handle, report) in Reports)
        {
            if (!Parsers.TryGetValue(handle, out var parser)) Parsers[handle] = parser = PreparsedOf(handle) is { } preparsed ? new PadParser(preparsed) : null;
            if (parser?.Read(report) is not { } state) continue;
            bool moved = States.TryGetValue(handle, out var before) && DeviceUses.Moved(before.Buttons, state.Buttons, before.Axes, state.Axes);
            States[handle] = state;
            if (!moved) continue;
            lock (Gate) if (Pads.TryGetValue(handle, out var pad) && pad.Device is { } device) Book.Use(device, InputFrom.Pad, now);
        }
        Reports.Clear();
    }

    private static Thread? _thread;
    private static IntPtr _window;
    private static IntPtr _registered;
    private static bool _padsRegistered;
    private static uint _sampleFrom;
    private static PadSampleCheck _check = new();
    private const uint WmClose = 0x0010, WmDestroy = 0x0002, WmQuit = 0x0012, WmTimer = 0x0113, WmInput = 0x00FF, WmInputDeviceChange = 0x00FE, WmArm = 0x8001;
    private const uint RidevRemove = 0x1, RidevInputSink = 0x100, RidevDevNotify = 0x2000, RidHeader = 0x10000005, RidInput = 0x10000003;
    private const uint RidiDeviceName = 0x20000007, RidiPreparsedData = 0x20000005, RidiDeviceInfo = 0x2000000b;
    private const uint RimTypeMouse = 0, RimTypeKeyboard = 1, RimTypeHid = 2, PmRemove = 1;
    private const int HidpStatusSuccess = 0x00110000;
    private const uint SampleTimer = 1, SampleEnd = 2;
    private const uint SampleEveryMs = 2000, SampleMs = 250;
    private const string WindowClass = "EdgeBar.DeviceUse";
    private static readonly WndProc Procedure = WindowProcedure;
    private static bool _classRegistered;

    private static void Arm()
    {
        if (_registered == IntPtr.Zero && _window != IntPtr.Zero && Book.Wants(InputFrom.Pointer)) PostMessage(_window, WmArm, IntPtr.Zero, IntPtr.Zero);
    }

    private static void Listen()
    {
        try { Listening(); }
        catch { lock (Gate) { Book.Hears(InputFrom.Pointer, false); Book.Hears(InputFrom.Pad, false); } }
    }

    private static void Listening()
    {
        var instance = GetModuleHandle(null);
        if (!_classRegistered)
        {
            var windowClass = new WNDCLASSEX { Size = (uint)Marshal.SizeOf<WNDCLASSEX>(), Procedure = Marshal.GetFunctionPointerForDelegate(Procedure), Instance = instance, ClassName = WindowClass };
            _classRegistered = RegisterClassEx(ref windowClass) != 0 || Marshal.GetLastWin32Error() == 1410;
        }
        var window = _classRegistered ? CreateWindowEx(0, WindowClass, "", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, instance, IntPtr.Zero) : IntPtr.Zero;
        if (window == IntPtr.Zero) return;
        lock (Gate)
        {
            if (!_on || _thread != Thread.CurrentThread) { DestroyWindow(window); return; }
            _window = window;
            Relist(Environment.TickCount64, force: true);
            Register(window);
        }
        Reports.Clear(); Parsers.Clear(); States.Clear(); _padsRegistered = false; _check = new();
        SetTimer(window, SampleTimer, SampleEveryMs, IntPtr.Zero);
        bool running = true;
        while (running && GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            DispatchMessage(ref message);
            if (message.Message != WmInput) continue;
            while (PeekMessage(out message, IntPtr.Zero, 0, 0, PmRemove))
            {
                if (message.Message == WmQuit) { running = false; break; }
                DispatchMessage(ref message);
            }
            lock (Gate) if (_registered == window && !Book.Wants(InputFrom.Pointer)) Unregister();
            if (running) Thread.Sleep(100);
        }
        KillTimer(window, SampleTimer); KillTimer(window, SampleEnd);
        if (_padsRegistered) RegisterPads(window, remove: true);
        lock (Gate) { if (_registered == window) Unregister(); if (_window == window) _window = IntPtr.Zero; }
    }

    private static IntPtr WindowProcedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        try { if (Handle(window, message, wParam, lParam) is { } handled) return handled; }
        catch { }
        return DefWindowProc(window, message, wParam, lParam);
    }

    private static IntPtr? Handle(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case WmInput:
                if (Header(lParam) is { } header)
                {
                    if (header.Type == RimTypeMouse) Used(header.Device, InputFrom.Pointer);
                    else if (header.Type == RimTypeHid && header.Device != IntPtr.Zero && _padsRegistered) PadReport(lParam, header.Device);
                }
                return null;
            case WmInputDeviceChange:
                lock (Gate) _listedAt = Unlisted;
                return IntPtr.Zero;
            case WmArm:
                lock (Gate) if (_on && _window == window && _registered == IntPtr.Zero && Book.Wants(InputFrom.Pointer)) Register(window);
                return IntPtr.Zero;
            case WmTimer:
                if (wParam == (nint)SampleTimer)
                {
                    bool pads;
                    lock (Gate) { Relist(Environment.TickCount64, force: false); pads = _on && Pads.Count > 0; }
                    if (pads && !_padsRegistered && !SamplingStops())
                    {
                        uint from = unchecked((uint)Environment.TickCount);
                        if (RegisterPads(window, remove: false)) { _sampleFrom = from; SetTimer(window, SampleEnd, SampleMs, IntPtr.Zero); }
                    }
                    if (!pads || _check.Stopped) lock (Gate) Book.Hears(InputFrom.Pad, false);
                }
                else if (wParam == (nint)SampleEnd)
                {
                    KillTimer(window, SampleEnd);
                    if (_padsRegistered) { RegisterPads(window, remove: true); _check.Sampled(_sampleFrom, unchecked((uint)Environment.TickCount)); }
                    PadSampled();
                }
                return IntPtr.Zero;
            case WmClose:
                KillTimer(window, SampleTimer); KillTimer(window, SampleEnd);
                if (_padsRegistered) RegisterPads(window, remove: true);
                lock (Gate) if (_registered == window) Unregister();
                DestroyWindow(window);
                return IntPtr.Zero;
            case WmDestroy:
                PostQuitMessage(0);
                return IntPtr.Zero;
        }
        return null;
    }

    private static void Register(IntPtr window)
    {
        var device = new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x02, Flags = RidevInputSink | RidevDevNotify, Target = window };
        bool done = RegisterRawInputDevices([device], 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        _registered = done ? window : IntPtr.Zero;
        Book.Hears(InputFrom.Pointer, done && _on);
    }

    private static void Unregister()
    {
        var device = new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x02, Flags = RidevRemove, Target = IntPtr.Zero };
        RegisterRawInputDevices([device], 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        _registered = IntPtr.Zero;
    }

    private static bool SamplingStops()
    {
        if (_check.Stopped) return true;
        var info = new LASTINPUTINFO { Size = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!_check.Judge(GetLastInputInfo(ref info) ? info.Time : null)) return false;
        string pads;
        lock (Gate) pads = string.Join(", ", Pads.Values.Select(pad => $"{pad.Vendor:X4}:{pad.Product:X4}").Distinct());
        MonitorLog.Note("device use", "controller sampling", $"Game controller sampling stopped: Windows counted its input as the user's, which kept the screen on (#539). Controllers: {pads}");
        return true;
    }

    private static bool RegisterPads(IntPtr window, bool remove)
    {
        uint flags = remove ? RidevRemove : RidevInputSink;
        IntPtr target = remove ? IntPtr.Zero : window;
        RAWINPUTDEVICE[] devices = [new() { UsagePage = 0x01, Usage = 0x04, Flags = flags, Target = target }, new() { UsagePage = 0x01, Usage = 0x05, Flags = flags, Target = target }];
        bool done = RegisterRawInputDevices(devices, 2, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        if (remove) { _padsRegistered = false; return done; }
        _padsRegistered = done;
        lock (Gate) Book.Hears(InputFrom.Pad, done && _on);
        return done;
    }

    private static RAWINPUTHEADER? Header(IntPtr input)
    {
        uint size = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        return GetRawInputData(input, RidHeader, out var header, ref size, size) == uint.MaxValue ? null : header;
    }

    private static string? NameOf(IntPtr handle)
    {
        uint chars = 0;
        if (GetRawInputDeviceInfo(handle, RidiDeviceName, null, ref chars) != 0 || chars == 0 || chars > 1024) return null;
        var name = new char[chars];
        return GetRawInputDeviceInfo(handle, RidiDeviceName, name, ref chars) == uint.MaxValue ? null : new string(name).TrimEnd('\0');
    }

    private static (int Vendor, int Product, ushort Page, ushort Usage)? Info(IntPtr handle)
    {
        var buffer = new byte[32];
        BitConverter.TryWriteBytes(buffer.AsSpan(0, 4), 32u);
        uint size = 32;
        if (GetRawInputDeviceInfoBytes(handle, RidiDeviceInfo, buffer, ref size) == uint.MaxValue || BitConverter.ToUInt32(buffer, 4) != RimTypeHid) return null;
        return ((int)BitConverter.ToUInt32(buffer, 8), (int)BitConverter.ToUInt32(buffer, 12), BitConverter.ToUInt16(buffer, 20), BitConverter.ToUInt16(buffer, 22));
    }

    private static byte[]? PreparsedOf(IntPtr handle)
    {
        uint size = 0;
        if (GetRawInputDeviceInfoBytes(handle, RidiPreparsedData, null, ref size) != 0 || size == 0 || size > 1 << 20) return null;
        var buffer = new byte[size];
        return GetRawInputDeviceInfoBytes(handle, RidiPreparsedData, buffer, ref size) == uint.MaxValue ? null : buffer;
    }

    private delegate IntPtr WndProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] private struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)] private struct RAWINPUTHEADER { public uint Type, Size; public IntPtr Device, WParam; }
    [StructLayout(LayoutKind.Sequential)] private struct RAWINPUTDEVICELIST { public IntPtr Device; public uint Type; }
    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint Size, Time; }
    [StructLayout(LayoutKind.Sequential)] private struct DEVPROPKEY { public Guid Category; public uint Id; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr Window; public uint Message; public IntPtr WParam, LParam; public uint Time; public POINT Point; public uint Private; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint Size, Style; public IntPtr Procedure; public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background; public string? MenuName; public string ClassName; public IntPtr SmallIcon;
    }
    [DllImport("user32", SetLastError = true)] private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32")] private static extern uint GetRawInputData(IntPtr input, uint command, out RAWINPUTHEADER data, ref uint size, uint headerSize);
    [DllImport("user32")] private static extern uint GetRawInputData(IntPtr input, uint command, [Out] byte[]? data, ref uint size, uint headerSize);
    [DllImport("user32", SetLastError = true)] private static extern uint GetRawInputDeviceList([In, Out] RAWINPUTDEVICELIST[]? list, ref uint count, uint size);
    [DllImport("user32", EntryPoint = "GetRawInputDeviceInfoW", CharSet = CharSet.Unicode)] private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, [Out] char[]? data, ref uint size);
    [DllImport("user32", EntryPoint = "GetRawInputDeviceInfoW")] private static extern uint GetRawInputDeviceInfoBytes(IntPtr device, uint command, [In, Out] byte[]? data, ref uint size);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassEx(ref WNDCLASSEX windowClass);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32")] private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetMessage(out MSG message, IntPtr window, uint min, uint max);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool PeekMessage(out MSG message, IntPtr window, uint min, uint max, uint remove);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr DispatchMessage(ref MSG message);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32")] private static extern void PostQuitMessage(int code);
    [DllImport("user32")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [DllImport("user32")] private static extern nuint SetTimer(IntPtr window, nuint id, uint elapse, IntPtr procedure);
    [DllImport("user32")] private static extern bool KillTimer(IntPtr window, nuint id);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("hid.dll")] private static extern int HidP_GetValueCaps(int reportType, [Out] byte[] caps, ref ushort length, IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetUsageValue(int reportType, ushort page, ushort link, ushort usage, out uint value, IntPtr data, byte[] report, uint length);
    [DllImport("hid.dll")] private static extern int HidP_MaxUsageListLength(int reportType, ushort page, IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetUsages(int reportType, ushort page, ushort link, [Out] ushort[] usages, ref int count, IntPtr data, byte[] report, int length);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")] private static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_IDW(uint node, [Out] char[] buffer, int length, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_DevNode_PropertyW(uint node, ref DEVPROPKEY key, out uint type, [Out] byte[] buffer, ref uint size, uint flags);
}
