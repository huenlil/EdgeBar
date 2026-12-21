using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using EdgeBar.Native;

namespace EdgeBar;

internal static class PlannerTrace
{
#if PLANNER_TRACE
    private const long Limit = 1048576;
    private static bool _headed;

    public static bool Watching => true;
#else
    public static bool Watching => false;
#endif

    [Conditional("PLANNER_TRACE")]
    public static void FormOpened(string what) => Note("editor opened: " + what);

    [Conditional("PLANNER_TRACE")]
    public static void FormClosed(string why) => Note("editor closed: " + why, stack: true);

    [Conditional("PLANNER_TRACE")]
    public static void Note(string what, bool stack = false)
    {
#if PLANNER_TRACE
        try
        {
            var line = new StringBuilder();
            line.Append(DateTime.Now.ToString("HH:mm:ss.fff")).Append("  ").Append(what);
            var foreground = GetForegroundWindow();
            line.Append(" | fg=").Append(Window(foreground));
            var focus = ThreadFocus.Current;
            line.Append(" | focus=").Append(focus == IntPtr.Zero ? "none" : focus == foreground ? "foreground" : Window(focus));
            var cursor = WindowsHost.Cursor();
            line.Append(" | cursor=").Append((int)cursor.X).Append(',').Append((int)cursor.Y);
            if (stack) line.Append(" | by ").Append(Calls());
            Write(line.ToString());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
#endif
    }

#if PLANNER_TRACE
    public static string Window(IntPtr window)
    {
        if (window == IntPtr.Zero) return "none";
        GetWindowThreadProcessId(window, out var pid);
        bool own = pid == Environment.ProcessId;
        string name = own ? "EdgeBar" : AppIdentity.NameAndPath((int)pid).Name is { Length: > 0 } found ? found : "pid " + pid;
        var type = new StringBuilder(64);
        GetClassName(window, type, type.Capacity);
        return $"{name} ({type})" + (own ? $" 0x{window.ToInt64():x}" : "") + (IsZoomed(window) ? " maximized" : "");
    }

    private static string Calls()
    {
        var frames = new StackTrace(2, false).GetFrames();
        var names = new List<string>();
        foreach (var frame in frames)
        {
            if (frame.GetMethod() is not { DeclaringType: { } type } method || type.Namespace?.StartsWith("EdgeBar", StringComparison.Ordinal) != true) continue;
            if (type == typeof(PlannerTrace)) continue;
            names.Add(type.Name + "." + method.Name);
            if (names.Count == 14) break;
        }
        return string.Join(" < ", names);
    }

    private static void Write(string line)
    {
        var folder = Core.DataHome.Root;
        var file = Path.Combine(folder, "planner-trace.log");
        try
        {
            Directory.CreateDirectory(folder);
            if (File.Exists(file) && new FileInfo(file).Length >= Limit) File.Move(file, Path.Combine(folder, "planner-trace.1.log"), true);
            if (!_headed)
            {
                _headed = true;
                var version = typeof(PlannerTrace).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
                File.AppendAllText(file, $"---- EdgeBar {version}, Windows {Environment.OSVersion.Version}, {DateTime.Now:yyyy-MM-dd} ----" + Environment.NewLine);
            }
            File.AppendAllText(file, line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int size);
    [DllImport("user32")] private static extern bool IsZoomed(IntPtr window);
#endif
}
