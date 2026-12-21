using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using EdgeBar.Core;

namespace EdgeBar.Native;

// PresentMon, MIT License): the DXGI runtime's Present start (DirectX 10 to 12, event 42), the D3D9 runtime's (DirectX 9 and WPF,
internal sealed class FrameRates : IDisposable
{
    private const string SessionPrefix = "EdgeBar Frames";
    private static readonly string Session = $"{SessionPrefix} {Environment.ProcessId}";
    private double _restarted = double.NegativeInfinity;
    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9"),
        DxgKrnl = new("802EC45A-1E99-4B83-9920-87C98277BA9D");
    private const uint DxgiData1 = 0xCA11C036, D3D9Data1 = 0x783ACA0A, DxgKrnlData1 = 0x802EC45A;
    private readonly object _lock = new();
    private const long Kernel = -1;
    private const double Lag = 0.4;
    private static readonly TimeSpan FlushEvery = TimeSpan.FromMilliseconds(250);
    private readonly object _flushLock = new();
    private IntPtr _flushProps;
    private Timer? _flusher;
    private const int MostEvents = 200_000;
    private List<(long Time, int Pid, long Chain)> _events = [];
    private List<(long Time, int Pid, long Chain)> _drained = [];
    private const int KeptCapacity = 16_384;
    private readonly Dictionary<(int Pid, long Chain), long> _counts = [];
    private readonly Dictionary<int, long> _busiest = [];
    private double _cutoff = double.NaN;
    private readonly EventRecordCallback _callback;
    private ulong _session, _trace;
    private Thread? _reader;
    private IntPtr _loggerName;
    private bool _wanted, _refused;
    private bool _reset = true;
    private const int Desktop = -1;
    private int _shown, _lastDrawing;
    private const int HistoryLength = 60;
    private readonly Queue<double> _history = new(HistoryLength);
    private readonly Dictionary<int, (string Name, string? Path)> _names = [];
    private IReadOnlyList<DisplayInfo> _displays = [];
    private Dictionary<int, (int Parent, string File)>? _processes;
    private double _processesAt = double.NegativeInfinity;
    private int _processesFront;
    private const double ProcessesSeconds = 10;

    public FrameRates() => _callback = OnEvent;

    public SensorState State { get; private set; } = SensorState.Unknown;

    public void Want(bool on)
    {
        lock (_lock)
        {
            if (on == _wanted) return;
            _wanted = on;
            _reset = true;
            if (!on) { StopTrace(); return; }
            if (_refused) return;
            try { StartTrace(); State = SensorState.Found; }
            catch (TraceRefused ex)
            {
                Debug.WriteLine(ex.Message);
                StopTrace();
                _refused = true; State = SensorState.None;
            }
        }
    }

    public Reading<FrameSample> Sample(double now)
    {
        List<(long Time, int Pid, long Chain)> events;
        bool reset;
        lock (_lock)
        {
            if (!_wanted) return Reading<FrameSample>.Unavailable(Why.Waiting);
            if (_refused) return Reading<FrameSample>.Unavailable(Loc.S("framerates.not_allowed_to_read_frame_events"));
            if (_reader is { IsAlive: false } && now - _restarted >= 5)
            {
                _restarted = now;
                StopTrace();
                try { StartTrace(); _reset = true; }
                catch (TraceRefused ex) { Debug.WriteLine(ex.Message); StopTrace(); }
            }
            events = _events; _events = _drained;
            reset = _reset; _reset = false;
        }
        double cutoff = now - Lag;
        long through = (long)(cutoff * Stopwatch.Frequency);
        var counts = _counts; counts.Clear();
        int later = 0;
        foreach (var e in events)
            if (e.Time > through) later++;
            else if (!reset) counts[(e.Pid, e.Chain)] = counts.GetValueOrDefault((e.Pid, e.Chain)) + 1;
        lock (_lock)
        {
            if (later > 0 && _wanted && _events.Count + later <= MostEvents)
                foreach (var e in events) if (e.Time > through) _events.Add(e);
            events.Clear();
            _drained = events.Capacity <= KeptCapacity ? events : [];
        }
        if (reset) { _cutoff = double.NaN; _history.Clear(); _shown = _lastDrawing = 0; _processes = null; _processesAt = _wallpaperAt = _mainAt = double.NegativeInfinity; }
        var front = GetForegroundWindow();
        int frontPid = Owner(front);
        double seconds = cutoff - _cutoff;
        _cutoff = cutoff;
        if (!double.IsFinite(seconds) || seconds <= 0) return Reading<FrameSample>.Unavailable(Why.Waiting);

        var busiest = _busiest; busiest.Clear();
        foreach (var ((pid, _), count) in counts) busiest[pid] = Math.Max(busiest.GetValueOrDefault(pid), count);
        if (IsDesktop(front)) return DesktopRate(front, frontPid, busiest, seconds, now);
        Dictionary<int, (int Parent, string File)> Known(int pid)
        {
            bool stale = _processes is null || _processesFront != frontPid || now - _processesAt >= ProcessesSeconds
                || !_processes.ContainsKey(pid) || busiest.Keys.Any(process => !_processes.ContainsKey(process));
            if (stale && _processesAt != now) { _processes = ProcessSnapshot.Read(); _processesAt = now; _processesFront = frontPid; }
            return _processes!;
        }
        long Family(int pid)
        {
            if (pid == 0) return 0;
            long own = busiest.GetValueOrDefault(pid);
            if (own > 0) return own;
            var processes = Known(pid);
            if (!processes.TryGetValue(pid, out var self)) return 0;
            long most = 0;
            foreach (var (process, count) in busiest)
                if (count > most && processes.TryGetValue(process, out var child) && (Same(child.File, self.File) || Same(child.File, "msedgewebview2.exe"))
                    && Descends(process, pid, processes))
                    most = count;
            return most;
        }
        long frontFrames = Family(frontPid);
        int shown;
        long frames;
        if (frontFrames > 0 || _lastDrawing == 0 || _lastDrawing == frontPid) { shown = frontPid; frames = frontFrames; }
        else
        {
            long last = Family(_lastDrawing);
            (shown, frames) = last > 0 ? (_lastDrawing, last) : (frontPid, frontFrames);
        }
        if (frames > 0) _lastDrawing = shown;
        if (shown != _shown) { _shown = shown; _history.Clear(); }
        var window = shown == frontPid ? front : MainWindow(shown, front, now);
        var display = Display(window);
        double rate = frames / seconds;
        if (_history.Count == HistoryLength) _history.Dequeue();
        _history.Enqueue(rate);
        var (name, path) = Describe(shown);
        return new FrameSample(rate, name) { Path = path, Refresh = display?.Refresh, History = _history.ToArray() };
    }

    private Reading<FrameSample> DesktopRate(IntPtr front, int explorerPid, Dictionary<int, long> busiest, double seconds, double now)
    {
        var display = Display(front);
        if (_wallpaperFront != front || now - _wallpaperAt >= LookAgainSeconds) { _wallpaper = Wallpaper(explorerPid); _wallpaperFront = front; _wallpaperAt = now; }
        int wallpaper = _wallpaper;
        int key = wallpaper != 0 ? wallpaper : Desktop;
        if (_shown != key) { _shown = key; _history.Clear(); }
        double rate = busiest.GetValueOrDefault(wallpaper != 0 ? wallpaper : explorerPid) / seconds;
        if (_history.Count == HistoryLength) _history.Dequeue();
        _history.Enqueue(rate);
        var (name, path) = wallpaper != 0 ? Describe(wallpaper) : (Loc.S("framerates.desktop"), null);
        return new FrameSample(rate, name) { Path = path, Refresh = display?.Refresh, History = _history.ToArray() };
    }

    private const double LookAgainSeconds = 5;
    private IntPtr _wallpaperFront, _mainFront, _mainWindow;
    private int _wallpaper, _mainPid;
    private double _wallpaperAt = double.NegativeInfinity, _mainAt = double.NegativeInfinity;

    private static int Wallpaper(int explorerPid)
    {
        int found = 0;
        EnumWindows((window, _) =>
        {
            if (ClassName(window, stackalloc char[64]) is not ("Progman" or "WorkerW")) return true;
            EnumChildWindows(window, (child, _) =>
            {
                GetWindowThreadProcessId(child, out int owner);
                if (owner == explorerPid || owner == 0 || !IsWindowVisible(child)) return true;
                found = owner;
                return false;
            }, IntPtr.Zero);
            return found == 0;
        }, IntPtr.Zero);
        return found;
    }

    private static bool IsDesktop(IntPtr window) => window != IntPtr.Zero && (window == GetShellWindow() || WindowsHost.IsShell(window));
    private static ReadOnlySpan<char> ClassName(IntPtr window, Span<char> buffer) => WindowsHost.ClassName(window, buffer);

    private static int Owner(IntPtr window)
    {
        GetWindowThreadProcessId(window, out int pid);
        if (window == IntPtr.Zero || ClassName(window, stackalloc char[64]) is not "ApplicationFrameWindow") return pid;
        int app = 0;
        EnumChildWindows(window, (child, _) =>
        {
            if (ClassName(child, stackalloc char[64]) is not "Windows.UI.Core.CoreWindow") return true;
            GetWindowThreadProcessId(child, out int owner);
            if (owner == pid || owner == 0) return true;
            app = owner;
            return false;
        }, IntPtr.Zero);
        return app != 0 ? app : pid;
    }
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private DisplayInfo? Display(IntPtr window)
    {
        if (window == IntPtr.Zero) return null;
        var monitor = MonitorFromWindow(window, 2 );
        var known = _displays.FirstOrDefault(display => display.Handle == monitor);
        if (known is not null) return known;
        _displays = Displays.Current();
        return _displays.FirstOrDefault(display => display.Handle == monitor);
    }

    private (string Name, string? Path) Describe(int pid)
    {
        if (_names.TryGetValue(pid, out var known)) return known;
        string name = pid == 0 ? "—" : $"PID {pid}";
        string? file = null;
        if (AppIdentity.ImagePath(pid) is { Length: > 0 } path)
        {
            file = path;
            string? described = null;
            try { described = FileVersionInfo.GetVersionInfo(file).FileDescription?.Trim(); } catch (FileNotFoundException) { }
            name = described is { Length: > 0 } ? described : Path.GetFileNameWithoutExtension(file);
        }
        if (_names.Count > 256) _names.Clear();
        return _names[pid] = (name, file);
    }

    private IntPtr MainWindow(int pid, IntPtr front, double now)
    {
        if (pid != _mainPid || front != _mainFront || now - _mainAt >= LookAgainSeconds || !IsWindow(_mainWindow))
        { _mainWindow = LargestWindow(pid); _mainPid = pid; _mainFront = front; _mainAt = now; }
        return _mainWindow;
    }
    private static IntPtr LargestWindow(int pid)
    {
        IntPtr best = IntPtr.Zero; long area = 0;
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || Owner(window) != pid || !GetWindowRect(window, out var r)) return true;
            long size = (long)(r.Right - r.Left) * (r.Bottom - r.Top);
            if (size > area) { area = size; best = window; }
            return true;
        }, IntPtr.Zero);
        return best;
    }

    private static bool Descends(int process, int ancestor, Dictionary<int, (int Parent, string File)> processes)
    {
        for (int depth = 0; depth < 8 && processes.TryGetValue(process, out var entry) && entry.Parent != 0 && entry.Parent != process; depth++)
        {
            if (entry.Parent == ancestor) return true;
            process = entry.Parent;
        }
        return false;
    }

    private void StartTrace()
    {
        StopLeftSessions();
        IntPtr properties = Properties();
        try
        {
            uint error = StartTraceW(out _session, Session, properties);
            if (error != 0) throw new TraceRefused("StartTrace", error);
        }
        finally { Marshal.FreeHGlobal(properties); }
        Enable(DxgKrnl, 0x8000001, 0x8000001, 0xAB);
        Enable(Dxgi, 0x8000000000000002, 0x8000000000000002, 0x2A);
        Enable(D3D9, 0x8000000000000002, 0x8000000000000002, 0x01);
        IntPtr logfile = Zeroed(448);
        try
        {
            _loggerName = Marshal.StringToHGlobalUni(Session);
            Marshal.WriteIntPtr(logfile, 8, _loggerName);
            Marshal.WriteInt32(logfile, 28, 0x100 | 0x10000000 | 0x1000);
            Marshal.WriteIntPtr(logfile, 424, Marshal.GetFunctionPointerForDelegate(_callback));
            _trace = OpenTraceW(logfile);
            if (_trace == ulong.MaxValue) throw new TraceRefused("OpenTrace", (uint)Marshal.GetLastWin32Error());
        }
        finally { Marshal.FreeHGlobal(logfile); }
        ulong trace = _trace;
        _reader = new Thread(() => ProcessTrace([trace], 1, IntPtr.Zero, IntPtr.Zero)) { IsBackground = true, Name = "EdgeBar frame events" };
        _reader.Start();
        lock (_flushLock) _flushProps = Properties();
        _flusher = new Timer(_ => FlushTrace(), null, FlushEvery, FlushEvery);
    }

    private void FlushTrace()
    {
        lock (_flushLock)
        {
            if (_flushProps == IntPtr.Zero) return;
            ResetProperties(_flushProps);
            ControlTraceW(0, Session, _flushProps, 3 );
        }
    }

    private void StopTrace()
    {
        if (_session != 0) { Control(0, Session, 1); _session = 0; }
        if (_trace != 0 && _trace != ulong.MaxValue) CloseTrace(_trace);
        _trace = 0;
        _reader = null;
        _flusher?.Dispose(); _flusher = null;
        lock (_flushLock)
        {
            if (_flushProps != IntPtr.Zero) { Marshal.FreeHGlobal(_flushProps); _flushProps = IntPtr.Zero; }
        }
        if (_loggerName != IntPtr.Zero) { Marshal.FreeHGlobal(_loggerName); _loggerName = IntPtr.Zero; }
        _events = []; _drained = [];
    }

    private static void StopLeftSessions()
    {
        const int Most = 64, Size = 120 + 2048;
        var properties = new IntPtr[Most];
        try
        {
            for (int i = 0; i < Most; i++)
            {
                properties[i] = Zeroed(Size);
                Marshal.WriteInt32(properties[i], 0, Size);
                Marshal.WriteInt32(properties[i], 112, 120 + 1024);
                Marshal.WriteInt32(properties[i], 116, 120);
            }
            if (QueryAllTracesW(properties, Most, out uint count) != 0) return;
            for (int i = 0; i < count && i < Most; i++)
            {
                string? name = Marshal.PtrToStringUni(properties[i] + Marshal.ReadInt32(properties[i], 116));
                if (name is null || !name.StartsWith(SessionPrefix, StringComparison.Ordinal)) continue;
                bool alive = int.TryParse(name.AsSpan(SessionPrefix.Length).Trim(), out int pid) && pid != Environment.ProcessId && Running(pid);
                if (!alive) Control(0, name, 1);
            }
        }
        finally { foreach (var p in properties) if (p != IntPtr.Zero) Marshal.FreeHGlobal(p); }
    }
    private static bool Running(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return !process.HasExited; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    private static void Control(ulong session, string? name, uint code)
    {
        IntPtr properties = Properties();
        try { ControlTraceW(session, name, properties, code); }
        finally { Marshal.FreeHGlobal(properties); }
    }

    private const int PropertiesSize = 120 + 512;
    private static IntPtr Properties()
    {
        IntPtr p = Marshal.AllocHGlobal(PropertiesSize);
        ResetProperties(p);
        return p;
    }
    private static void ResetProperties(IntPtr p)
    {
        Marshal.Copy(Zeros, 0, p, PropertiesSize);
        Marshal.WriteInt32(p, 0, PropertiesSize);
        Marshal.WriteInt32(p, 40, 1);
        Marshal.WriteInt32(p, 44, 0x20000);
        Marshal.WriteInt32(p, 48, 16);
        Marshal.WriteInt32(p, 52, 2);
        Marshal.WriteInt32(p, 56, 8);
        Marshal.WriteInt32(p, 64, 0x100);
        Marshal.WriteInt32(p, 68, 1);
        Marshal.WriteInt32(p, 116, 120);
    }

    private void Enable(Guid provider, ulong any, ulong all, params ushort[] ids)
    {
        int size = 4 + 2 * ids.Length;
        IntPtr filter = Zeroed(size), descriptor = Zeroed(16), parameters = Zeroed(48);
        try
        {
            Marshal.WriteByte(filter, 0, 1); Marshal.WriteInt16(filter, 2, (short)ids.Length);
            for (int i = 0; i < ids.Length; i++) Marshal.WriteInt16(filter, 4 + 2 * i, (short)ids[i]);
            Marshal.WriteIntPtr(descriptor, 0, filter); Marshal.WriteInt32(descriptor, 8, size); Marshal.WriteInt32(descriptor, 12, unchecked((int)0x80000200));
            Marshal.WriteInt32(parameters, 0, 2);
            Marshal.WriteIntPtr(parameters, 32, descriptor);
            Marshal.WriteInt32(parameters, 40, 1);
            uint error = EnableTraceEx2(_session, provider, 1 , 4, any, all, 0, parameters);
            if (error != 0) throw new TraceRefused($"EnableTraceEx2 {provider}", error);
        }
        finally { Marshal.FreeHGlobal(filter); Marshal.FreeHGlobal(descriptor); Marshal.FreeHGlobal(parameters); }
    }

    private void OnEvent(IntPtr record)
    {
        int pid = Marshal.ReadInt32(record, 12);
        uint provider = (uint)Marshal.ReadInt32(record, 24);
        if (provider is not (DxgiData1 or D3D9Data1 or DxgKrnlData1)) return;
        int length = (ushort)Marshal.ReadInt16(record, 86);
        IntPtr data = Marshal.ReadIntPtr(record, 96);
        long time = Marshal.ReadInt64(record, 16);
        if (provider == DxgKrnlData1) { Count(time, pid, Kernel); return; }
        int pointer = (Marshal.ReadInt16(record, 4) & 0x40) != 0 ? 8 : 4;
        long chain = 0;
        if (data != IntPtr.Zero && length >= pointer + 4)
        {
            chain = pointer == 8 ? Marshal.ReadInt64(data, 0) : Marshal.ReadInt32(data, 0);
            if (provider == DxgiData1 && (Marshal.ReadInt32(data, pointer) & 1) != 0) return;
        }
        Count(time, pid, chain);
    }
    private void Count(long time, int pid, long chain)
    {
        lock (_lock) if (_events.Count < MostEvents) _events.Add((time, pid, chain));
    }

    private static readonly byte[] Zeros = new byte[120 + 2048];
    private static IntPtr Zeroed(int size)
    {
        IntPtr p = Marshal.AllocHGlobal(size);
        Marshal.Copy(Zeros, 0, p, size);
        return p;
    }

    public void Dispose()
    {
        lock (_lock) { _wanted = false; StopTrace(); }
    }

    private sealed class TraceRefused(string call, uint error) : Exception($"{call} failed: {error}");

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void EventRecordCallback(IntPtr record);
    private delegate bool WindowProc(IntPtr window, IntPtr data);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern uint StartTraceW(out ulong handle, string name, IntPtr properties);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern uint ControlTraceW(ulong handle, string? name, IntPtr properties, uint code);
    [DllImport("advapi32.dll")] private static extern uint EnableTraceEx2(ulong handle, in Guid provider, uint code, byte level, ulong any, ulong all, uint timeout, IntPtr parameters);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern ulong OpenTraceW(IntPtr logfile);
    [DllImport("advapi32.dll")] private static extern uint ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
    [DllImport("advapi32.dll")] private static extern uint CloseTrace(ulong handle);
    [DllImport("advapi32.dll")] private static extern uint QueryAllTracesW([In] IntPtr[] properties, uint count, out uint loggers);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowProc proc, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, WindowProc proc, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out RECT rect);
}
