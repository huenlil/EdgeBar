using System.Runtime.InteropServices;

namespace EdgeBar.Native;

internal static class RunningApps
{
    internal sealed record App(string Name, string Path);

    public static IReadOnlyList<App> WithWindows()
    {
        var apps = new Dictionary<string, App>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<uint>();
        var titleProbe = new System.Text.StringBuilder(2);
        EnumWindows((window, _) =>
        {
            titleProbe.Clear();
            if (!IsWindowVisible(window) || InternalGetWindowText(window, titleProbe, 2) == 0) return true;
            GetWindowThreadProcessId(window, out var pid);
            if (pid == 0 || !seen.Add(pid)) return true;
            var (name, path) = AppIdentity.NameAndPath((int)pid);
            if (name.Length > 0 && !apps.ContainsKey(name)) apps[name] = new App(name, path);
            return true;
        }, IntPtr.Zero);
        return apps.Values.OrderBy(app => app.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);
    [DllImport("user32")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int InternalGetWindowText(IntPtr window, System.Text.StringBuilder text, int capacity);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
}
