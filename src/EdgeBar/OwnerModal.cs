using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace EdgeBar;

internal static class OwnerModal
{
    private static readonly HashSet<IntPtr> Open = [];

    public static bool? ShowModal(this Window dialog)
    {
        IntPtr owner = dialog.Owner is { } window ? new WindowInteropHelper(window).Handle : new WindowInteropHelper(dialog).Owner;
        if (owner == IntPtr.Zero) owner = GetActiveWindow();
        var others = owner == IntPtr.Zero ? [] : Others(owner);
        IntPtr self = IntPtr.Zero;
        dialog.Dispatcher.InvokeAsync(() =>
        {
            if (!dialog.IsVisible) return;
            self = new WindowInteropHelper(dialog).Handle;
            Open.Add(self);
            foreach (var handle in others) if (IsWindow(handle)) EnableWindow(handle, true);
        }, DispatcherPriority.Send);
        try { return dialog.ShowDialog(); }
        finally { Open.Remove(self); }
    }

    private static List<IntPtr> Others(IntPtr owner)
    {
        var blocked = new HashSet<IntPtr>();
        for (var handle = owner; handle != IntPtr.Zero && blocked.Add(handle); handle = GetWindow(handle, GwOwner)) { }
        var others = new List<IntPtr>();
        EnumThreadWindows(GetCurrentThreadId(), (handle, _) =>
        {
            if (IsWindowVisible(handle) && IsWindowEnabled(handle) && !blocked.Contains(handle) && !Open.Contains(handle)) others.Add(handle);
            return true;
        }, IntPtr.Zero);
        return others;
    }

    private const uint GwOwner = 4;
    private delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);
    [DllImport("user32")] private static extern bool EnumThreadWindows(uint thread, EnumWindowsProc callback, IntPtr parameter);
    [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
    [DllImport("user32")] private static extern IntPtr GetActiveWindow();
    [DllImport("user32")] private static extern IntPtr GetWindow(IntPtr handle, uint command);
    [DllImport("user32")] private static extern bool IsWindow(IntPtr handle);
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32")] private static extern bool IsWindowEnabled(IntPtr handle);
    [DllImport("user32")] private static extern bool EnableWindow(IntPtr handle, bool enable);
}
