using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace EdgeBar.Native;

internal static class HelperRights
{
    private const int Administrator = 0x3000;

    public static int Level(uint pid)
    {
        if (pid == Environment.ProcessId) return PasteInput.IntegrityLevel(GetCurrentProcess(), out _);
        IntPtr process = OpenProcess(0x1000, false, pid);
        if (process == IntPtr.Zero) return -1;
        try { return PasteInput.IntegrityLevel(process, out _); }
        finally { CloseHandle(process); }
    }

    public static bool Elevated => Level((uint)Environment.ProcessId) >= Administrator;

    public static bool AboveShell()
    {
        var shell = GetShellWindow();
        if (shell == IntPtr.Zero) return false;
        GetWindowThreadProcessId(shell, out uint pid);
        int own = Level((uint)Environment.ProcessId), theirs = Level(pid);
        return own >= 0 && theirs >= 0 && own > theirs;
    }

    public static bool IsThisProgram(uint pid)
    {
        IntPtr process = OpenProcess(0x1000, false, pid);
        if (process == IntPtr.Zero) return false;
        try
        {
            var path = new StringBuilder(32768);
            int length = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref length)
                && string.Equals(Path.GetFullPath(path.ToString(0, length)), Path.GetFullPath(Environment.ProcessPath!), StringComparison.OrdinalIgnoreCase);
        }
        finally { CloseHandle(process); }
    }

    public static uint? ServerOf(PipeStream pipe) => GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out uint pid) ? pid : null;
    public static uint? ClientOf(PipeStream pipe) => GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out uint pid) ? pid : null;

    public static string PipeName(string kind) => "EdgeBar." + kind + "." + Environment.ProcessId + "." + Guid.NewGuid().ToString("N");

    [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int length);
    [DllImport("kernel32", SetLastError = true)] private static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out uint pid);
    [DllImport("kernel32", SetLastError = true)] private static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint pid);
    [DllImport("user32")] private static extern IntPtr GetShellWindow();
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
}

internal static class ShellLaunch
{
    public static bool Start(string file, string arguments, string directory)
    {
        try
        {
            var windows = (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"), true)!)!;
            object location = 0, root = null!;
            var desktop = windows.FindWindowSW(ref location, ref root, 8, out _, 1);
            if (desktop is not IServiceProvider services) return false;
            Guid topBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837"), browserId = typeof(IShellBrowser).GUID;
            services.QueryService(ref topBrowser, ref browserId, out object found);
            if (found is not IShellBrowser browser || browser.QueryActiveShellView() is not { } view) return false;
            Guid dispatch = new("00020400-0000-0000-C000-000000000046");
            view.GetItemObject(0, ref dispatch, out object folderView);
            var application = folderView.GetType().InvokeMember("Application", BindingFlags.GetProperty, null, folderView, null);
            if (application is null) return false;
            application.GetType().InvokeMember("ShellExecute", BindingFlags.InvokeMethod, null, application, [file, arguments, directory, "open", 0]);
            return true;
        }
        catch (Exception error) when (error is COMException or InvalidCastException or TargetInvocationException or MissingMethodException or ArgumentException)
        {
            return false;
        }
    }

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        void _0(); void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7();
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object FindWindowSW([In, MarshalAs(UnmanagedType.Struct)] ref object location, [In, MarshalAs(UnmanagedType.Struct)] ref object root, int kind, out int window, int options);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        void QueryService(ref Guid service, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out object found);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void _0(); void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11();
        IShellView QueryActiveShellView();
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        void _0(); void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11();
        void GetItemObject(uint item, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out object found);
    }
}
