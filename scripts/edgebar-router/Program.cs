using System.Diagnostics;
using System.Runtime.InteropServices;

namespace EdgeBarRouter;

internal static partial class Program
{
    private const int NotRunning = 3;

    private static int Main()
    {
        string own = Environment.ProcessPath ?? "";
        string? target = RunningCli(own);
        string arguments = ArgumentsOf(Marshal.PtrToStringUni(GetCommandLineW()) ?? "");

        if (arguments.Trim() == "--router-target")
        {
            Console.WriteLine(target ?? "(EdgeBar is not running)");
            return target is null ? NotRunning : 0;
        }
        if (target is null)
        {
            Console.Error.WriteLine("edgebar-cli: EdgeBar is not running, or the running EdgeBar has no edgebar-cli.exe in its folder.");
            return NotRunning;
        }

        // Ctrl+C reaches edgebar-cli.exe through the shared console; this program waits for its exit code instead of ending first.
        Console.CancelKeyPress += (_, e) => e.Cancel = true;
        using var child = Process.Start(new ProcessStartInfo(target, arguments) { UseShellExecute = false })!;
        child.WaitForExit();
        return child.ExitCode;
    }

    // The command line after the program's name, as Windows reads that name: up to the first space or tab outside quotes.
    internal static string ArgumentsOf(string commandLine)
    {
        int at = 0;
        bool quoted = false;
        for (; at < commandLine.Length; at++)
        {
            char c = commandLine[at];
            if (c == '"') quoted = !quoted;
            else if (!quoted && c is ' ' or '\t') break;
        }
        return commandLine[at..].TrimStart(' ', '\t');
    }

    private static string? RunningCli(string own)
    {
        int session = Process.GetCurrentProcess().SessionId;
        string? best = null;
        long bestStart = long.MinValue;
        foreach (var process in Process.GetProcessesByName("EdgeBar"))
        {
            using (process)
            {
                if (process.SessionId != session) continue;
                if (ImageAndStart(process.Id) is not (string image, long start)) continue;
                string cliPath = Path.Combine(Path.GetDirectoryName(image)!, "edgebar-cli.exe");
                if (!File.Exists(cliPath) || string.Equals(Path.GetFullPath(cliPath), Path.GetFullPath(own), StringComparison.OrdinalIgnoreCase)) continue;
                if (start > bestStart) { best = cliPath; bestStart = start; }
            }
        }
        return best;
    }

    // Use limited query access so elevated app instances can be inspected.
    private static unsafe (string, long)? ImageAndStart(int id)
    {
        nint handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)id);
        if (handle == 0) return null;
        try
        {
            char* buffer = stackalloc char[1024];
            uint length = 1024;
            if (!QueryFullProcessImageNameW(handle, 0, buffer, ref length)) return null;
            if (!GetProcessTimes(handle, out long created, out _, out _, out _)) return null;
            return (new string(buffer, 0, (int)length), created);
        }
        finally { CloseHandle(handle); }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCommandLineW();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint id);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageNameW(nint process, uint flags, char* name, ref uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(nint process, out long creation, out long exit, out long kernel, out long user);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
