using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using EdgeBar.Core;
using Microsoft.Win32;

namespace EdgeBar.Native;

internal static class DisplayPower
{
    private static readonly DisplayWatch Watch = new();
    private static Dispatcher? _dispatcher;
    private static HwndSource? _window;
    private static IntPtr _notification;
    private static DispatcherTimer? _recheck;

    public static bool Off => Watch.Off;
    public static bool Unseen => Watch.Unseen;
    public static bool Locked => Watch.Locked;
    public static event Action? Changed;

    public static void Install(Dispatcher dispatcher)
    {
        if (_dispatcher is not null) return;
        _dispatcher = dispatcher;
        SystemEvents.SessionSwitch += SessionSwitch;
        if (NoticeQuiet.SessionLocked() == true && Watch.Lock(true)) dispatcher.BeginInvoke(Raise);
        try
        {
            _window = new HwndSource(new HwndSourceParameters("EdgeBar display") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x80 | 0x08000000, Width = 0, Height = 0 });
            _window.AddHook(PowerMessage);
            Register();
        }
        catch (Exception ex) when (ex is Win32Exception or EntryPointNotFoundException) { _window?.Dispose(); _window = null; }
    }

    public static void Uninstall()
    {
        if (_dispatcher is null) return;
        SystemEvents.SessionSwitch -= SessionSwitch;
        _recheck?.Stop(); _recheck = null;
        Unregister();
        _window?.Dispose(); _window = null;
        _dispatcher = null; Changed = null;
    }

    public static void InputSeen()
    {
        bool changed = Watch.Seen();
        if (Watch.Locked && NoticeQuiet.SessionLocked() == false) changed |= Watch.Lock(false);
        if (changed) Raise();
    }

    private static void Register()
    {
        if (_window is null) return;
        var setting = SessionDisplayStatus;
        _notification = RegisterPowerSettingNotification(_window.Handle, ref setting, 0);
    }
    private static void Unregister()
    {
        if (_notification == IntPtr.Zero) return;
        UnregisterPowerSettingNotification(_notification); _notification = IntPtr.Zero;
    }

    private static void SessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        var reason = e.Reason;
        _dispatcher?.BeginInvoke(() =>
        {
            bool changed;
            switch (reason)
            {
                case SessionSwitchReason.SessionLock: changed = Watch.Lock(true); break;
                case SessionSwitchReason.SessionUnlock or SessionSwitchReason.SessionLogon: changed = Watch.Lock(false) | Watch.Seen(); break;
                case SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect:
                    changed = Watch.Seen() | Watch.Lock(NoticeQuiet.SessionLocked() ?? Watch.Locked); break;
                default: return;
            }
            if (changed) Raise();
        });
    }

    private static IntPtr PowerMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int PowerBroadcast = 0x0218, PowerSettingChange = 0x8013;
        if (message != PowerBroadcast || wParam != PowerSettingChange || lParam == IntPtr.Zero) return IntPtr.Zero;
        if (Marshal.PtrToStructure<Guid>(lParam) != SessionDisplayStatus) return IntPtr.Zero;
        if (Watch.Report(Marshal.ReadInt32(lParam, 16), Marshal.ReadInt32(lParam, 20))) Raise();
        return IntPtr.Zero;
    }

    private static void Raise()
    {
        if (Watch.Unseen)
        {
            if (_recheck is null)
            {
                _recheck = new DispatcherTimer(DispatcherPriority.Background) { Interval = DisplayWatch.Recheck };
                _recheck.Tick += (_, _) =>
                {
                    if (Watch.Off) { Unregister(); Register(); }
                    if (Watch.Locked && NoticeQuiet.SessionLocked() == false && Watch.Lock(false)) Raise();
                };
            }
            _recheck.Start();
        }
        else _recheck?.Stop();
        Changed?.Invoke();
    }

    private static readonly Guid SessionDisplayStatus = new("2B84C20E-AD23-4DDF-93DB-05FFBD7EFCA5");
    [DllImport("user32")] private static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, int flags);
    [DllImport("user32")] private static extern bool UnregisterPowerSettingNotification(IntPtr handle);
}
