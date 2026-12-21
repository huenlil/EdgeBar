using System.IO;
using System.Runtime.InteropServices;

namespace EdgeBar.Native;

internal static class AppleMusicInstall
{
    private const string KnownFamily = "AppleInc.AppleMusicWin_nzyj5cx40ttqa";
    private const string NamePrefix = "AppleInc.AppleMusic";

    private static readonly object Gate = new();
    private static string? _cached;
    private static long _cachedAt = long.MinValue / 2;
    private static bool _checked;
    private const long CacheFor = 300_000;

    public static Task<string?> FindAppUserModelIdAsync()
    {
        lock (Gate)
            if (_checked && Environment.TickCount64 - _cachedAt < CacheFor) return Task.FromResult(_cached);
        string? found = null;
        try
        {
            foreach (var family in Families())
                if (FirstApplication(family) is { } application) { found = application; break; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or EntryPointNotFoundException or DllNotFoundException) { }
        lock (Gate) { _checked = true; _cachedAt = Environment.TickCount64; _cached = found; }
        return Task.FromResult(found);
    }

    private static IEnumerable<string> Families()
    {
        yield return KnownFamily;
        string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        IEnumerable<string> folders;
        try { folders = Directory.EnumerateDirectories(packages, NamePrefix + "*").Select(Path.GetFileName).OfType<string>().ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { folders = []; }
        foreach (var folder in folders)
            if (!folder.Equals(KnownFamily, StringComparison.OrdinalIgnoreCase)) yield return folder;
    }

    private static unsafe string? FirstApplication(string family)
    {
        uint count = 0, length = 0;
        if (GetPackagesByPackageFamily(family, ref count, null, ref length, null) != ErrorInsufficientBuffer || count == 0) return null;
        var names = new IntPtr[count];
        var buffer = new char[length];
        fixed (char* text = buffer)
        {
            if (GetPackagesByPackageFamily(family, ref count, names, ref length, text) != 0) return null;
            for (int i = 0; i < count; i++)
                if (Applications(new string((char*)names[i])) is { } application) return application;
        }
        return null;
    }

    private static unsafe string? Applications(string fullName)
    {
        if (OpenPackageInfoByFullName(fullName, 0, out var info) != 0) return null;
        try
        {
            uint length = 0, count = 0;
            if (GetPackageApplicationIds(info, ref length, null, out count) != ErrorInsufficientBuffer || count == 0) return null;
            var buffer = new byte[length];
            fixed (byte* bytes = buffer)
            {
                if (GetPackageApplicationIds(info, ref length, bytes, out count) != 0 || count == 0) return null;
                var first = ((IntPtr*)bytes)[0];
                return first == IntPtr.Zero ? null : new string((char*)first);
            }
        }
        finally { ClosePackageInfo(info); }
    }

    private const int ErrorInsufficientBuffer = 122;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern unsafe int GetPackagesByPackageFamily(string packageFamilyName, ref uint count, IntPtr[]? packageFullNames, ref uint bufferLength, char* buffer);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int OpenPackageInfoByFullName(string packageFullName, uint reserved, out IntPtr packageInfoReference);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern unsafe int GetPackageApplicationIds(IntPtr packageInfoReference, ref uint bufferLength, byte* buffer, out uint count);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int ClosePackageInfo(IntPtr packageInfoReference);
}
