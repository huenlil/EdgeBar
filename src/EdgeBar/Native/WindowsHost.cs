using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar.Native;

public sealed class WindowsHost : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(1000) };
    private readonly DispatcherTimer _foregroundSettle = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly Func<IntPtr> _monitor;
    private string _appName = "", _appPath = "";
    private string _resolvedName = "", _resolvedPath = "";
    public (string Name, string Path) App => (_resolvedName, _resolvedPath);
    private ScreenContext _backgroundKind = ScreenContext.Desktop;
    public ScreenContext BackgroundKind => _backgroundKind;
    private string _backgroundName = "", _backgroundPath = "";
    private IntPtr _identityWindow;
    private uint _identityPid;
    private string _identityName = "", _identityPath = "";
    private IntPtr _backgroundWindow;
    private uint _backgroundPid;
    private string _backgroundIdentityName = "", _backgroundIdentityPath = "";
    public event Action<ScreenContext>? ContextChanged;
    public static IntPtr KeyboardPanel { get => s_keyboardPanel; set => s_keyboardPanel = value; }
    private static volatile nint s_keyboardPanel;
    public event Action<(string Name, string Path, ScreenContext Kind)>? AppChanged;
    public ScreenContext Current { get; private set; }
    public WindowsHost(Func<IntPtr> monitor, Func<IntPtr> window, Func<Rect?> island, Func<bool>? forceTopmost = null,
        Func<bool>? backgroundWindows = null, Func<bool>? alwaysOnTop = null, Func<Rect?>? occupiedArea = null,
        Func<bool>? interactingWithCapturePanel = null)
    {
        _monitor = monitor; _window = window; _island = island; _forceTopmost = forceTopmost; _backgroundWindows = backgroundWindows;
        _alwaysOnTop = alwaysOnTop; _occupiedArea = occupiedArea;
        _interactingWithCapturePanel = interactingWithCapturePanel;
        _timer.Tick += (_, _) => Poll();
        _timer.Start();
        _foregroundSettle.Tick += (_, _) => { _foregroundSettle.Stop(); if (!DisplayPower.Unseen) Poll(); };
        DisplayPower.Changed += DisplayChanged;
        if (DisplayPower.Unseen) _timer.Stop();
        _desktopSettle.Tick += (_, _) => { _desktopSettle.Stop(); RaiseOverDesktop(_window()); };
        _lowerAgain.Tick += (_, _) => { _lowerAgain.Stop(); if (!_overDesktop) Lower(_window()); };
        RegisterSharedHooks(this);
    }
    private static readonly WinEventProc s_orderEvent = OnSharedOrderEvent;
    private static readonly List<WindowsHost> s_hosts = [];
    private static IntPtr[]? s_hooks;
    private static bool s_orderCheckPending, s_foregroundPending;
    private static readonly IntPtr DesktopWindow = GetDesktopWindow();
    private static IntPtr Hook(uint winEvent) => SetWinEventHook(winEvent, winEvent, IntPtr.Zero, s_orderEvent, 0, 0, 0x0002);
    private static void RegisterSharedHooks(WindowsHost host)
    {
        if (!s_hosts.Contains(host)) s_hosts.Add(host);
        s_hooks ??= [Hook(0x0003), Hook(0x8002), Hook(0x8004)];
    }
    private static void UnregisterSharedHooks(WindowsHost host)
    {
        s_hosts.Remove(host);
        if (s_hosts.Count > 0 || s_hooks is null) return;
        foreach (var hook in s_hooks) if (hook != IntPtr.Zero) UnhookWinEvent(hook);
        s_hooks = null;
    }
    private static void OnSharedOrderEvent(IntPtr hook, uint winEvent, IntPtr window, int idObject, int idChild, uint thread, uint time)
    {
        if (winEvent == 0x8004 ? window != DesktopWindow : idObject != 0 || idChild != 0) return;
        if (winEvent == 0x0003) { ProcessSnapshot.Expire(); s_foregroundPending = true; LastForeground = window; }
        if (s_orderCheckPending || s_hosts.Count == 0) return;
        s_orderCheckPending = true;
        var dispatcher = s_hosts[0]._timer.Dispatcher;
        dispatcher.BeginInvoke(() =>
        {
            s_orderCheckPending = false;
            bool switched = s_foregroundPending;
            s_foregroundPending = false;
            for (int i = 0; i < s_hosts.Count; i++)
            {
                var host = s_hosts[i];
                if (switched) host.OnForegroundSwitched();
                else host.WatchOrder(host._window());
            }
        });
    }
    internal static IntPtr LastForeground;
    public event Action? OrderChecked;
    public event Action? ForegroundSwitched;
    public void CheckOrder() => WatchOrderOnce(_window());
    private readonly Func<IntPtr> _window;
    private readonly Func<bool>? _forceTopmost;
    public Func<bool>? CanMirror { get; set; }
    public bool MirrorsTopmost => _forceTopmost?.Invoke() == true && CanMirror?.Invoke() != false && !PopupOpen(_window());
    private readonly Func<bool>? _backgroundWindows;
    private readonly Func<bool>? _alwaysOnTop;
    private readonly Func<Rect?>? _occupiedArea;
    private readonly Func<bool>? _interactingWithCapturePanel;
    private (IntPtr Window, uint Pid) _previousForeground;
    private readonly Func<Rect?> _island;
    private string _raisedName = "", _raisedPath = "";
    private ScreenContext _raisedKind = ScreenContext.Desktop;
    private void OnForegroundSwitched()
    {
        if (!DisplayPower.Unseen)
        {
            Poll();
            if (Current is ScreenContext.Exclusive or ScreenContext.Borderless or ScreenContext.BackgroundFullscreen)
            {
                _foregroundSettle.Stop();
                _foregroundSettle.Start();
            }
            else _foregroundSettle.Stop();
        }
        else
        {
            _foregroundSettle.Stop();
            WatchOrder(_window());
        }
        ForegroundSwitched?.Invoke();
    }
    private void DisplayChanged()
    {
        if (DisplayPower.Unseen) { _timer.Stop(); _foregroundSettle.Stop(); return; }
        if (_timer.IsEnabled) return;
        _timer.Start();
        Poll();
    }
    internal Func<bool>? HoldContext { get; init; }
    internal void Poll()
    {
        if (HoldContext?.Invoke() == true) { WatchOrder(_window()); return; }
        var taken = _taken;
        var takenKind = _takenKind;
        var context = DetectNow();
        _taken = null;
        _takenKind = null;
        var change = ScreenPolicy.WhatChanged(context, _resolvedName, _resolvedPath, Current, _raisedName, _raisedPath, taken,
            _backgroundKind, _raisedKind, takenKind);
        if (change == ScreenPolicy.ForegroundChange.None) { WatchOrder(_window()); return; }
        var previous = (_raisedName, _raisedPath, _raisedKind);
        Current = context; _raisedName = _resolvedName; _raisedPath = _resolvedPath; _raisedKind = _backgroundKind;
        if (change == ScreenPolicy.ForegroundChange.Context) ContextChanged?.Invoke(context);
        else AppChanged?.Invoke(previous);
        WatchOrder(_window());
    }

    private void WatchOrder(IntPtr window) { WatchOrderOnce(window); OrderChecked?.Invoke(); }
    private void WatchOrderOnce(IntPtr window)
    {
        if (window == IntPtr.Zero || !IsWindowVisible(window) || IsIconic(window)) return;
        if (_alwaysOnTop?.Invoke() == false) { WatchDesktop(window); return; }
        _overDesktop = _open = false; _desktopSettle.Stop(); _lowerAgain.Stop();
        var island = _island();
        string? cause = null;
        var culprit = IntPtr.Zero;
        bool recover = false, mirrored = false;
        if ((GetWindowLongPtr(window, -20).ToInt64() & 0x8) == 0) { cause = "topmost flag lost"; recover = true; }
        else
        {
            int walked = 0;
            for (var above = GetWindow(window, 3); above != IntPtr.Zero && walked < 32; above = GetWindow(above, 3), walked++)
            {
                if (!IsWindowVisible(above) || IsIconic(above)) continue;
                if (DwmGetWindowAttribute(above, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
                if (IsPenCanvas(above)) continue;
                GetWindowThreadProcessId(above, out var pid);
                if (pid == Environment.ProcessId) continue;
                bool over = (GetWindowLongPtr(above, -20).ToInt64() & 0x8) != 0;
                if (!over) { cause = "under"; culprit = above; recover = true; break; }
                if (island is { } strip && Covers(above, strip))
                {
                    if (IsTaskbar(above)) { cause = "covered by topmost taskbar"; recover = true; }
                    else if (IsMenu(above)) { cause = "covered by a menu of"; culprit = above; }
                    else
                    {
                        cause = "covered by topmost"; culprit = above;
                        mirrored = MirrorsTopmost;
                        recover = !mirrored && _forceTopmost?.Invoke() == true;
                        if (recover && Yield()) { cause = "repeatedly covered by topmost"; recover = false; }
                    }
                    break;
                }
            }
        }
        if (cause is null) return;
        if (recover) RaiseWithOwn(window);
        if (culprit != _namedWindow) { _namedWindow = culprit; _namedProcess = culprit == IntPtr.Zero ? "" : ProcessName(culprit); }
        var note = "panel " + (_namedProcess.Length == 0 ? cause : cause + " " + _namedProcess) + (recover ? "; topmost restored" : mirrored ? "; mirrored" : "; left as is");
        var now = Environment.TickCount64;
        if (_orderNotes.TryGetValue(note, out var at) && now - at < 10000) return;
        if (_orderNotes.Count >= 32) foreach (var old in _orderNotes.Where(n => now - n.Value >= 10000).Select(n => n.Key).ToList()) _orderNotes.Remove(old);
        _orderNotes[note] = now;
        NoteOrder($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {note}");
    }
    private static void RaiseWithOwn(IntPtr window)
    {
        var own = new List<IntPtr>();
        for (var above = GetWindow(window, 3); above != IntPtr.Zero && own.Count < 32; above = GetWindow(above, 3))
        {
            if (!IsWindowVisible(above) || (GetWindowLongPtr(above, -20).ToInt64() & 0x8) == 0) continue;
            GetWindowThreadProcessId(above, out var pid);
            if (pid == Environment.ProcessId) own.Add(above);
        }
        SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        foreach (var above in own) SetWindowPos(above, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }
    public Rect? TopmostCover(Rect island, Rect area)
    {
        var window = _window();
        if (!MirrorsTopmost || window == IntPtr.Zero || !(island.Width > 0) || !(island.Height > 0)) return null;
        Rect? cover = null;
        int walked = 0;
        for (var above = GetWindow(window, 3); above != IntPtr.Zero && walked < 64; above = GetWindow(above, 3), walked++)
        {
            if (!IsWindowVisible(above) || IsIconic(above)) continue;
            if ((GetWindowLongPtr(above, -20).ToInt64() & 0x8) == 0) continue;
            if (DwmGetWindowAttribute(above, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            if (IsPenCanvas(above)) continue;
            GetWindowThreadProcessId(above, out var pid);
            if (pid == Environment.ProcessId || !GetWindowRect(above, out var r)) continue;
            var reach = Rect.Intersect(island, r.ToRect());
            if (reach.IsEmpty || !(reach.Width >= 1) || !(reach.Height >= 1) || IsTaskbar(above) || IsMenu(above)) continue;
            var part = Rect.Intersect(area, r.ToRect());
            if (part.IsEmpty) continue;
            cover = cover is { } so ? Rect.Union(so, part) : part;
        }
        return cover;
    }
    private bool _overDesktop;
    private readonly DispatcherTimer _desktopSettle = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly DispatcherTimer _lowerAgain = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private void WatchDesktop(IntPtr window)
    {
        if (_open) { _desktopSettle.Stop(); return; }
        bool desktop = IsDesktop(GetForegroundWindow());
        if (_overDesktop)
        {
            if (desktop) return;
            _overDesktop = false;
            SetWindowPos(window, new IntPtr(-2), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            Lower(window);
            _lowerAgain.Stop(); _lowerAgain.Start();
            return;
        }
        if (desktop && DesktopInFront()) { if (!_desktopSettle.IsEnabled) _desktopSettle.Start(); }
        else _desktopSettle.Stop();
    }
    private void RaiseOverDesktop(IntPtr window)
    {
        if (_overDesktop || _open || _alwaysOnTop?.Invoke() != false || window == IntPtr.Zero || !IsWindowVisible(window)) return;
        if (!IsDesktop(GetForegroundWindow()) || !DesktopInFront()) return;
        _overDesktop = SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }
    private bool _open;
    public bool Open => _open;
    public void Front(bool open)
    {
        var window = _window();
        if (_alwaysOnTop?.Invoke() != false || window == IntPtr.Zero) return;
        if (open)
        {
            if (_open) return;
            _open = true; _desktopSettle.Stop();
            SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            return;
        }
        _open = false;
        var foreground = GetForegroundWindow();
        _overDesktop = IsDesktop(foreground) && DesktopInFront();
        if (_overDesktop) return;
        SetWindowPos(window, new IntPtr(-2), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        if (foreground == IntPtr.Zero || !IsWindowVisible(foreground) || IsIconic(foreground) || IsShell(foreground)) return;
        if ((GetWindowLongPtr(foreground, -20).ToInt64() & 0x8) != 0) return;
        GetWindowThreadProcessId(foreground, out var pid);
        if (pid != Environment.ProcessId) SetWindowPos(window, foreground, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }
    private static bool IsDesktop(IntPtr window) => window != IntPtr.Zero && ClassName(window, stackalloc char[32]) is "Progman" or "WorkerW";
    private static bool DesktopInFront()
    {
        for (var window = GetTopWindow(IntPtr.Zero); window != IntPtr.Zero; window = GetWindow(window, 2))
        {
            if (!IsWindowVisible(window) || IsIconic(window) || (GetWindowLongPtr(window, -20).ToInt64() & 0x8) != 0) continue;
            if (DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            GetWindowThreadProcessId(window, out var pid);
            if (pid == Environment.ProcessId) continue;
            if (IsDesktop(window)) return true;
            if (!GetWindowRect(window, out var r) || r.Right <= r.Left || r.Bottom <= r.Top) continue;
            return false;
        }
        return false;
    }
    private static void Lower(IntPtr window)
    {
        if (window == IntPtr.Zero) return;
        for (var above = GetWindow(FindWindow("Progman", null), 3); above != IntPtr.Zero; above = GetWindow(above, 3))
        {
            if (!IsWindowVisible(above) || IsIconic(above) || IsShell(above)) continue;
            if (DwmGetWindowAttribute(above, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            GetWindowThreadProcessId(above, out var pid);
            if (pid == Environment.ProcessId) continue;
            SetWindowPos(window, above, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            return;
        }
    }
    private readonly Dictionary<string, long> _orderNotes = [];
    private IntPtr _namedWindow;
    private string _namedProcess = "";
    private long _raisesFrom, _yieldUntil;
    private int _raises;
    private bool Yield()
    {
        var now = Environment.TickCount64;
        if (now < _yieldUntil) return true;
        if (now - _raisesFrom > 2000) { _raisesFrom = now; _raises = 0; }
        if (++_raises <= 10) return false;
        _yieldUntil = now + 5000;
        return true;
    }
    private static bool IsMenu(IntPtr window)
    {
        if (ClassName(window, stackalloc char[32]) is "#32768") return true;
        var owner = GetWindow(window, 4);
        if (owner == IntPtr.Zero || !IsWindowVisible(owner) || !GetWindowRect(window, out var r)) return false;
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfo(MonitorFromWindow(window, 2), ref info) && r.Right - r.Left < (info.Monitor.Right - info.Monitor.Left) / 2;
    }
    private static bool Covers(IntPtr above, Rect island)
    {
        if (!(island.Width > 0) || !GetWindowRect(above, out var r)) return false;
        return r.Left < island.Right && r.Right > island.Left && r.Top < island.Bottom && r.Bottom > island.Top;
    }
    private static bool IsTaskbar(IntPtr window) => ClassName(window, stackalloc char[32]) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    private static bool IsPenCanvas(IntPtr window) => ClassName(window, stackalloc char[32]).StartsWith("ShellHandwritingCanvas");
    private static bool PopupOpen(IntPtr panel)
    {
        if (panel == IntPtr.Zero || !GetWindowRect(panel, out var p)) return false;
        foreach (PresentationSource source in PresentationSource.CurrentSources)
        {
            if (source is not HwndSource { IsDisposed: false } hwnd || hwnd.Handle == panel) continue;
            var window = hwnd.Handle;
            if (!IsWindowVisible(window) || IsIconic(window) || (GetWindowLongPtr(window, -20).ToInt64() & 0x8) == 0) continue;
            if (GetWindow(window, 4) == panel) return true;
            if (GetWindowRect(window, out var r) && r.Left < p.Right && r.Right > p.Left && r.Top < p.Bottom && r.Bottom > p.Top) return true;
        }
        return false;
    }
    internal static bool IsShell(IntPtr window) => ClassName(window, stackalloc char[64]) is
        "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
        or "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame"
        or "TaskSwitcherWnd" or "TaskSwitcherOverlayWnd" or "ForegroundStaging";
    internal static ReadOnlySpan<char> ClassName(IntPtr window, Span<char> buffer) =>
        buffer[..Math.Max(0, GetClassName(window, ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(buffer)), buffer.Length))];
    private static string ProcessName(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var pid);
        return AppIdentity.NameAndPath((int)pid).Name is { Length: > 0 } name ? name : "pid " + pid;
    }
    private const long OrderLogLimit = 262144;
    private const int OrderLogKept = 3;
    private static Task s_orderLog = Task.CompletedTask;
    private static readonly object s_orderLogLock = new();
    private static void NoteOrder(string line)
    {
        lock (s_orderLogLock)
        {
            s_orderLog = s_orderLog.ContinueWith(_ => WriteOrderLog(line), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }
    private static void WriteOrderLog(string line)
    {
        try
        {
            var file = Path.Combine(Core.DataHome.Root, "zorder.log");
            var folder = Path.GetDirectoryName(file);
            if (folder is { Length: > 0 }) Directory.CreateDirectory(folder);
            if (File.Exists(file) && new FileInfo(file).Length >= OrderLogLimit)
            {
                for (int i = OrderLogKept - 1; i >= 1; i--)
                {
                    var from = $"{file}.{i}";
                    if (File.Exists(from)) File.Move(from, $"{file}.{i + 1}", true);
                }
                File.Move(file, file + ".1", true);
            }
            File.AppendAllText(file, line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    public ScreenContext DetectNow()
    {
        if (HoldContext?.Invoke() == true) return _taken ?? Current;
        var context = Detect(_monitor());
        (_resolvedName, _resolvedPath) = context == ScreenContext.BackgroundFullscreen
            ? (_backgroundName, _backgroundPath) : (_appName, _appPath);
        _taken = context;
        _takenKind = _backgroundKind;
        return context;
    }
    private ScreenContext? _taken;
    private ScreenContext? _takenKind;
    public static IntPtr PrimaryMonitor() => MonitorFromPoint(new POINT(), 1);
    public static (Rect Bounds, Rect Work, double Scale) PrimaryScreen() => Screen(PrimaryMonitor());
    public static (Rect Bounds, Rect Work, double Scale)? MonitorScreen(IntPtr monitor)
    {
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        return monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info) ? Screen(monitor, info) : null;
    }
    public static void MoveTo(Window window, int x, int y)
        => SetWindowPos(new WindowInteropHelper(window).Handle, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);
    internal static bool TryResizePanel(Window window, double width, double height)
    {
        if (window.WindowState != WindowState.Normal || window.SizeToContent != SizeToContent.Manual ||
            PresentationSource.FromVisual(window) is not HwndSource { CompositionTarget: { } target } source) return false;
        var pixels = target.TransformToDevice.Transform(new Vector(width, height));
        int w = (int)Math.Round(pixels.X, MidpointRounding.AwayFromZero);
        int h = (int)Math.Round(pixels.Y, MidpointRounding.AwayFromZero);
        const uint noMove = 0x0002, noZOrder = 0x0004, noActivate = 0x0010;
        return w > 0 && h > 0 && SetWindowPos(source.Handle, IntPtr.Zero, 0, 0, w, h, noMove | noZOrder | noActivate);
    }
    public static void RaiseOnce(Window window, bool topmost = true)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero || !IsWindowVisible(handle) || IsIconic(handle)) return;
        SetWindowPos(handle, new IntPtr(topmost ? -1 : 0), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }
    internal static IntPtr RelayWindow { get; set; }
    public static bool OwnWindowAt(Point point)
    {
        var hit = WindowFromPoint(new POINT { X = (int)point.X, Y = (int)point.Y });
        if (hit == IntPtr.Zero) return false;
        if (hit == RelayWindow) return true;
        GetWindowThreadProcessId(hit, out var pid);
        return pid == Environment.ProcessId;
    }
    public static bool CoveredAt(Window window, Point point)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var hit = WindowFromPoint(new POINT { X = (int)point.X, Y = (int)point.Y });
        if (handle == IntPtr.Zero || hit == IntPtr.Zero) return false;
        hit = GetAncestor(hit, 2);
        if (hit == handle || hit == RelayWindow) return false;
        GetWindowThreadProcessId(hit, out var pid);
        if (pid == Environment.ProcessId) return false;
        for (var above = GetWindow(handle, 3); above != IntPtr.Zero; above = GetWindow(above, 3))
            if (above == hit) return true;
        return false;
    }
    public static void PlaceBelow(IntPtr window, IntPtr above)
        => SetWindowPos(window, above, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    public static (Rect Bounds, Rect Work, double Scale) CursorScreen()
    { GetCursorPos(out var point); return Screen(MonitorFromPoint(point, 2)); }
    public static Rect WorkAreaAt(Point point) => Screen(MonitorFromPoint(new POINT { X = (int)point.X, Y = (int)point.Y }, 2)).Work;
    public static (IntPtr Monitor, Rect Bounds, Rect Work, double Scale) WindowScreen(Window window)
    {
        var monitor = MonitorFromWindow(new WindowInteropHelper(window).Handle, 2);
        var (bounds, work, scale) = Screen(monitor);
        return (monitor, bounds, work, scale);
    }
    private static (Rect Bounds, Rect Work, double Scale) Screen(IntPtr monitor)
    {
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref info);
        return Screen(monitor, info);
    }
    private static (Rect Bounds, Rect Work, double Scale) Screen(IntPtr monitor, MONITORINFO info)
    {
        GetDpiForMonitor(monitor, 0, out var dpi, out _);
        return (info.Monitor.ToRect(), info.Work.ToRect(), dpi > 0 ? dpi / 96.0 : 1);
    }
    public static Point Cursor()
    { GetCursorPos(out var point); return new Point(point.X, point.Y); }
    internal IntPtr ForegroundForRules(IntPtr foreground)
    {
        var own = _window();
        if (foreground != IntPtr.Zero && foreground != own)
        {
            GetWindowThreadProcessId(foreground, out var pid);
            _previousForeground = (foreground, pid);
            return foreground;
        }
        var (previous, previousPid) = _previousForeground;
        bool panelInFront = foreground != IntPtr.Zero && foreground == own;
        if (previousPid != 0 && (panelInFront || _interactingWithCapturePanel?.Invoke() == true) && IsWindowVisible(previous) && !IsIconic(previous))
        {
            GetWindowThreadProcessId(previous, out var pid);
            if (pid == previousPid && (DwmGetWindowAttribute(previous, 14, out int cloaked, sizeof(int)) != 0 || cloaked == 0))
                return previous;
        }
        _previousForeground = default;
        return foreground;
    }

    private ScreenContext Detect(IntPtr monitor)
    {
        var foreground = GetForegroundWindow();
        if (foreground != IntPtr.Zero && foreground == KeyboardPanel && IsWindowVisible(foreground) && !IsIconic(foreground)) return Current;
        foreground = ForegroundForRules(foreground);
        _backgroundName = ""; _backgroundPath = ""; _backgroundKind = ScreenContext.Desktop;
        ScreenContext? background = null;
        var area = _occupiedArea?.Invoke();
        ScreenContext Desktop()
        {
            if (background is null)
            {
                bool behind = _backgroundWindows?.Invoke() != false;
                var (filled, filledKind) = behind ? BackgroundFilled(monitor, foreground) : (IntPtr.Zero, ScreenContext.Desktop);
                background = filled != IntPtr.Zero ? ScreenContext.BackgroundFullscreen
                    : behind && area is { } place && AnyOccupies(place) ? ScreenContext.Occupied : ScreenContext.Desktop;
                if (filled != IntPtr.Zero)
                {
                    GetWindowThreadProcessId(filled, out var filledPid);
                    DescribeBackground(filled, filledPid, out _backgroundName, out _backgroundPath);
                    _backgroundKind = filledKind;
                }
            }
            return background.Value;
        }
        if (foreground == IntPtr.Zero || !IsWindowVisible(foreground) || IsIconic(foreground)) { _appName = ""; _appPath = ""; return Desktop(); }
        GetWindowThreadProcessId(foreground, out var pid);
        if (pid == Environment.ProcessId) { _appName = ""; _appPath = ""; return Desktop(); }
        if (MonitorFromWindow(foreground, 2) != monitor) { _appName = ""; _appPath = ""; return Desktop(); }
        if (IsShell(foreground)) { _appName = ""; _appPath = ""; return Desktop(); }
        Describe(foreground, pid, out _appName, out _appPath);
        if (SHQueryUserNotificationState(out var state) == 0 && state == 3) return ScreenContext.Exclusive;
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return ScreenContext.Desktop;
        var context = ClassifyWindow(foreground, ref info);
        if (context != ScreenContext.Desktop) return context;
        return area is { } own && Occupies(foreground, own) ? ScreenContext.Occupied : Desktop();
    }
    private static bool Occupies(IntPtr window, Rect area)
    {
        if ((GetWindowLongPtr(window, -20).ToInt64() & 0xA0) != 0) return false;
        if (GetWindowRect(window, out var wr) && (wr.Right <= wr.Left || wr.Bottom <= wr.Top
            || wr.Left >= area.Right || wr.Right <= area.Left || wr.Top >= area.Bottom || wr.Bottom <= area.Top)) return false;
        if (DwmGetWindowAttribute(window, 9, out RECT r, Marshal.SizeOf<RECT>()) != 0 && !GetWindowRect(window, out r)) return false;
        return r.Right > r.Left && r.Bottom > r.Top
            && r.Left < area.Right && r.Right > area.Left && r.Top < area.Bottom && r.Bottom > area.Top;
    }
    private static bool AnyOccupies(Rect area)
    {
        for (var window = GetTopWindow(IntPtr.Zero); window != IntPtr.Zero; window = GetWindow(window, 2))
        {
            if (!IsWindowVisible(window) || IsIconic(window)) continue;
            if ((GetWindowLongPtr(window, -20).ToInt64() & 0xA0) != 0) continue;
            GetWindowThreadProcessId(window, out var pid);
            if (pid == Environment.ProcessId || IsShell(window)) continue;
            if (!Occupies(window, area)) continue;
            if (DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            return true;
        }
        return false;
    }
    private static ScreenContext ClassifyWindow(IntPtr window, ref MONITORINFO info)
    {
        if ((DwmGetWindowAttribute(window, 9, out RECT rect, Marshal.SizeOf<RECT>()) != 0 || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
            && !GetWindowRect(window, out rect))
            return ScreenContext.Desktop;
        if (rect.Right <= rect.Left || rect.Bottom <= rect.Top) return ScreenContext.Desktop;
        var style = GetWindowLongPtr(window, -16).ToInt64();
        bool caption = ScreenPolicy.HasCaption(style);
        bool covers = ScreenPolicy.CoversMonitor(rect.Left, rect.Top, rect.Right, rect.Bottom,
            info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom);
        return ScreenPolicy.Classify(false, covers, caption, IsZoomed(window));
    }
    private static (IntPtr Window, ScreenContext Kind) BackgroundFilled(IntPtr monitor, IntPtr foreground)
    {
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return (IntPtr.Zero, ScreenContext.Desktop);
        var found = IntPtr.Zero;
        var kind = ScreenContext.Desktop;
        EnumWindows((window, _) =>
        {
            if (window == foreground) return true;
            if (!IsWindowVisible(window) || IsIconic(window)) return true;
            var exStyle = GetWindowLongPtr(window, -20).ToInt64();
            bool zeroAlpha = (exStyle & 0x00080000L) != 0
                && GetLayeredWindowAttributes(window, out uint _, out byte alpha, out uint flags)
                && (flags & 0x2) != 0 && alpha == 0;
            if (ScreenPolicy.IgnoresBackground(exStyle, zeroAlpha)) return true;
            if (MonitorFromWindow(window, 2) != monitor) return true;
            if (DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            GetWindowThreadProcessId(window, out var pid);
            if (pid == Environment.ProcessId || IsShell(window)) return true;
            var matchedKind = ClassifyWindow(window, ref info);
            if (matchedKind == ScreenContext.Desktop) return true;
            found = window;
            kind = matchedKind;
            return false;
        }, IntPtr.Zero);
        return (found, kind);
    }
    private void Describe(IntPtr window, uint pid, out string processName, out string imagePath)
        => Describe(ref _identityWindow, ref _identityPid, ref _identityName, ref _identityPath, window, pid, out processName, out imagePath);
    private void DescribeBackground(IntPtr window, uint pid, out string processName, out string imagePath)
        => Describe(ref _backgroundWindow, ref _backgroundPid, ref _backgroundIdentityName, ref _backgroundIdentityPath, window, pid, out processName, out imagePath);
    private static void Describe(ref IntPtr cachedWindow, ref uint cachedPid, ref string cachedName, ref string cachedPath,
        IntPtr window, uint pid, out string processName, out string imagePath)
    {
        if (window != cachedWindow || pid != cachedPid)
        {
            cachedWindow = window; cachedPid = pid;
            (cachedName, cachedPath) = AppIdentity.NameAndPath((int)pid);
        }
        processName = cachedName; imagePath = cachedPath;
    }
    public static void ConfigureOverlay(Window window, bool capturable)
    {
        var handle = new WindowInteropHelper(window).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(OverlayMessages);
        SetCapturable(window, capturable);
    }
    public static void SetCapturable(Window window, bool capturable)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        long style = GetWindowLongPtr(handle, -20).ToInt64();
        long wanted = capturable ? style & ~0x08000000L : style | 0x08000000L;
        if (wanted != style) SetWindowLongPtr(handle, -20, new IntPtr(wanted));
    }
    private const uint WdaNone = 0x00000000u, WdaExcludeFromCapture = 0x00000011u;
    public static bool SetExcludeFromCapture(Window window, bool exclude)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return false;
        return SetWindowDisplayAffinity(handle, exclude ? WdaExcludeFromCapture : WdaNone);
    }
    private static IntPtr OverlayMessages(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != 0x0021) return IntPtr.Zero;
        handled = true;
        return new IntPtr(3);
    }
    public void Dispose()
    {
        DisplayPower.Changed -= DisplayChanged;
        _timer.Stop(); _foregroundSettle.Stop(); _desktopSettle.Stop(); _lowerAgain.Stop();
        UnregisterSharedHooks(this);
    }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT
    { public int Left, Top, Right, Bottom; public readonly Rect ToRect() => new(Left, Top, Right - Left, Bottom - Top); }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int Size; public RECT Monitor, Work; public int Flags; }
    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);
    private delegate void WinEventProc(IntPtr hook, uint winEvent, IntPtr window, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc callback, uint pid, uint thread, uint flags);
    [DllImport("user32")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32")] private static extern IntPtr GetDesktopWindow();
    [DllImport("user32")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
    [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32", EntryPoint = "GetClassNameW")] private static extern int GetClassName(IntPtr window, ref ushort name, int max);
    [DllImport("user32")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32")] private static extern bool GetWindowRect(IntPtr window, out RECT rect);
    [DllImport("user32")] private static extern IntPtr MonitorFromPoint(POINT point, uint flags);
    [DllImport("user32")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("shcore")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("shell32")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("dwmapi")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out RECT rect, int size);
    [DllImport("dwmapi")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("user32")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32")] private static extern IntPtr GetTopWindow(IntPtr window);
    [DllImport("user32")] private static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? className, string? title);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
    [DllImport("user32")] private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
    [DllImport("user32")] private static extern bool GetLayeredWindowAttributes(IntPtr window, out uint colorKey, out byte alpha, out uint flags);
    [DllImport("user32")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);}
