using System.Runtime.InteropServices;

namespace EdgeBar.Native;

internal static class ThreadFocus
{
    public static IntPtr Current => GetFocus();

    public static bool Restore(IntPtr window)
    {
        if (window == IntPtr.Zero || GetForegroundWindow() != window || GetFocus() != IntPtr.Zero) return false;
        SetFocus(window);
        return GetFocus() == window;
    }

    [DllImport("user32")] private static extern IntPtr GetFocus();
    [DllImport("user32")] private static extern IntPtr SetFocus(IntPtr window);
    [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
}
