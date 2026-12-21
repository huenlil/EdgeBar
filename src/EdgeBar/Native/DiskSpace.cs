using System.IO;
using System.Runtime.InteropServices;

namespace EdgeBar.Native;

internal static class DiskSpace
{
    public static long? FreeFor(string folder)
    {
        for (var at = folder; !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at))
        {
            bool there;
            try { there = Directory.Exists(at); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { there = false; }
            if (!there) continue;
            return GetDiskFreeSpaceEx(Path.TrimEndingDirectorySeparator(at) + Path.DirectorySeparatorChar, out ulong free, out _, out _) ? (long)Math.Min(free, long.MaxValue) : null;
        }
        return null;
    }

    public static string? Existing(string folder)
    {
        for (var at = folder; !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at))
            try { if (Directory.Exists(at)) return at; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string directory, out ulong freeToCaller, out ulong total, out ulong totalFree);
}
