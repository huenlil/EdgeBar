using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace EdgeBar.Native;

internal static class NoticeSenderIds
{
    internal sealed record Sender(string AppId, string Name, string Path);

    public static IReadOnlyList<Sender> Running()
    {
        var found = new Dictionary<string, Sender>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<uint>();
        uint own = (uint)Environment.ProcessId;
        var titleProbe = new System.Text.StringBuilder(2);
        EnumWindows((window, _) =>
        {
            titleProbe.Clear();
            if (!IsWindowVisible(window) || InternalGetWindowText(window, titleProbe, 2) == 0) return true;
            GetWindowThreadProcessId(window, out var pid);
            if (pid == 0 || pid == own || !seen.Add(pid)) return true;
            var described = AppIdentity.Describe((int)pid);
            if (described.AppId.Length == 0 || found.ContainsKey(described.AppId)) return true;
            string path = AppIdentity.ImagePath((int)pid);
            string name = AppIdentity.RegisteredName(described.AppId) ?? (described.ProcessName.Length > 0 ? described.ProcessName : described.AppId);
            found[described.AppId] = new Sender(described.AppId, name, path);
            return true;
        }, IntPtr.Zero);
        return found.Values.OrderBy(sender => sender.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static async Task<Sender?> ForExecutableAsync(string path)
    {
        string full = Path.GetFullPath(path);
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(full)))
            using (process)
            {
                if (!string.Equals(AppIdentity.ImagePath(process.Id), full, StringComparison.OrdinalIgnoreCase)) continue;
                var described = AppIdentity.Describe(process.Id);
                if (described.AppId.Length > 0)
                    return new Sender(described.AppId, AppIdentity.RegisteredName(described.AppId) ?? described.ProcessName, full);
            }
        return await ShellAppIcon.RunOnStaAsync(() =>
        {
            try { return FromStartMenu(full); }
            catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException or InvalidOperationException
                                       or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return null; }
        });
    }

    private static Sender? FromStartMenu(string full)
    {
        if (Type.GetTypeFromProgID("Shell.Application") is not { } type) return null;
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic? folder = shell.NameSpace("shell:AppsFolder");
            if (folder is null) return null;
            foreach (dynamic item in folder.Items())
            {
                if (item.ExtendedProperty("System.Link.TargetParsingPath") is not string target
                    || !string.Equals(target, full, StringComparison.OrdinalIgnoreCase)) continue;
                if (item.Path is string { Length: > 0 } appId) return new Sender(appId, item.Name as string ?? Path.GetFileNameWithoutExtension(full), full);
            }
            return null;
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);
    [DllImport("user32")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int InternalGetWindowText(IntPtr window, System.Text.StringBuilder text, int capacity);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
}
