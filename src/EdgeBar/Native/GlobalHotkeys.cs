using System.Runtime.InteropServices;
using System.Windows.Interop;
using EdgeBar.Core;

namespace EdgeBar.Native;

internal sealed class GlobalHotkeys : IDisposable
{
    private const int WmHotkey = 0x0312, WmInput = 0x00FF, ErrorHotkeyAlreadyRegistered = 1409, Slots = 8;
    private const uint RidevRemove = 0x1, RidevInputSink = 0x100, RidInput = 0x10000003, RimTypeKeyboard = 1;
    private const ushort RiKeyBreak = 1;
    private readonly HwndSource _source;
    private readonly HashSet<(HotkeyKind Kind, int Slot)> _registered = [];
    private int _watchedKey;
    private bool _keyboard, _deviceUse;
    public event Action<HotkeyKind, int>? Pressed;
    public event Action? WatchedKeyDown;

    public GlobalHotkeys()
    {
        _source = new HwndSource(new HwndSourceParameters("EdgeBar.Hotkeys") { ParentWindow = new IntPtr(-3), WindowStyle = 0, Width = 0, Height = 0 });
        _source.AddHook(Hook);
        DeviceUse.Changed += FollowDeviceUse;
        FollowDeviceUse();
    }

    public HotkeyStatus Register(HotkeyKind kind, uint fsModifiers, uint vk, int slot = 0)
    {
        Unregister(kind, slot);
        if (RegisterHotKey(_source.Handle, Id(kind, slot), fsModifiers, vk)) { _registered.Add((kind, slot)); return HotkeyStatus.Active; }
        return Marshal.GetLastWin32Error() == ErrorHotkeyAlreadyRegistered ? HotkeyStatus.InUse : HotkeyStatus.Invalid;
    }

    public void Unregister(HotkeyKind kind)
    {
        foreach (var (registered, slot) in _registered.Where(entry => entry.Kind == kind).ToList()) Unregister(registered, slot);
    }

    private void Unregister(HotkeyKind kind, int slot)
    {
        if (_registered.Remove((kind, slot))) UnregisterHotKey(_source.Handle, Id(kind, slot));
    }

    public bool WatchKey(int vk)
    {
        if (vk == 0) return false;
        int was = _watchedKey;
        _watchedKey = vk;
        if (UpdateKeyboard()) return true;
        _watchedKey = was;
        return false;
    }

    public void StopWatching()
    {
        if (_watchedKey == 0) return;
        _watchedKey = 0;
        UpdateKeyboard();
    }

    private void FollowDeviceUse()
    {
        if (_deviceUse == DeviceUse.On) return;
        _deviceUse = DeviceUse.On;
        UpdateKeyboard();
    }

    private bool UpdateKeyboard()
    {
        bool wanted = _watchedKey != 0 || _deviceUse;
        if (wanted && !_keyboard) _keyboard = RegisterKeyboard(RidevInputSink, _source.Handle);
        else if (!wanted && _keyboard) { RegisterKeyboard(RidevRemove, IntPtr.Zero); _keyboard = false; }
        DeviceUse.HearsKeys(_keyboard && _deviceUse);
        return _keyboard;
    }

    private static bool RegisterKeyboard(uint flags, IntPtr target)
    {
        var device = new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x06, Flags = flags, Target = target };
        return RegisterRawInputDevices([device], 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
    }

    private static int PressedKey(IntPtr input)
    {
        int header = Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        if (GetRawInputData(input, RidInput, null, ref size, (uint)header) != 0 || size < header + Marshal.SizeOf<RAWKEYBOARD>()) return 0;
        var buffer = new byte[size];
        if (GetRawInputData(input, RidInput, buffer, ref size, (uint)header) == uint.MaxValue) return 0;
        if (BitConverter.ToUInt32(buffer, 0) != RimTypeKeyboard) return 0;
        ushort flags = BitConverter.ToUInt16(buffer, header + 2), vk = BitConverter.ToUInt16(buffer, header + 6);
        return (flags & RiKeyBreak) != 0 ? 0 : vk;
    }

    public static IntPtr CursorMonitor() { GetCursorPos(out var point); return MonitorFromPoint(point, 2); }

    public void Dispose()
    {
        DeviceUse.Changed -= FollowDeviceUse;
        _deviceUse = false;
        StopWatching();
        UpdateKeyboard();
        foreach (var (kind, slot) in _registered.ToList()) Unregister(kind, slot);
        _source.RemoveHook(Hook); _source.Dispose();
    }

    private static int Id(HotkeyKind kind, int slot) => 0xB100 + (int)kind * Slots + slot;

    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmInput)
        {
            if (_deviceUse) DeviceUse.KeyFrom(lParam);
            if (_watchedKey != 0 && PressedKey(lParam) == _watchedKey) WatchedKeyDown?.Invoke();
            return IntPtr.Zero;
        }
        if (message != WmHotkey) return IntPtr.Zero;
        foreach (var (kind, slot) in _registered)
            if (wParam.ToInt32() == Id(kind, slot)) { handled = true; Pressed?.Invoke(kind, slot); break; }
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)] private struct RAWINPUTHEADER { public uint Type, Size; public IntPtr Device, WParam; }
    [StructLayout(LayoutKind.Sequential)] private struct RAWKEYBOARD { public ushort MakeCode, Flags, Reserved, VKey; public uint Message, ExtraInformation; }
    [DllImport("user32", SetLastError = true)] private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32")] private static extern uint GetRawInputData(IntPtr input, uint command, byte[]? data, ref uint size, uint headerSize);
    [DllImport("user32", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32")] private static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32")] private static extern IntPtr MonitorFromPoint(POINT point, uint flags);
}
