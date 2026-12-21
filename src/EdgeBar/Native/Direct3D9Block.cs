using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace EdgeBar.Native;

internal static unsafe class Direct3D9Block
{
    private static nint _loadLibraryW, _loadLibraryExW;

    public static int Refused { get; private set; }

    private static Func<bool>? _decide;
    private static int _decision;
    private static readonly Lock Deciding = new();

    public static bool Install(Func<bool>? decide = null)
    {
        _decide = decide;
        try
        {
            var folder = Path.GetDirectoryName(typeof(System.Windows.Media.Visual).Assembly.Location);
            if (string.IsNullOrEmpty(folder)) return false;
            var module = NativeLibrary.Load(Path.Combine(folder, "wpfgfx_cor3.dll"));
            return Patch(module);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or IOException) { return false; }
    }

    private static bool Patch(nint module)
    {
        var image = (byte*)module;
        if (*(ushort*)image != 0x5A4D) return false;
        var header = image + *(int*)(image + 0x3C);
        if (*(uint*)header != 0x4550) return false;
        var optional = header + 24;
        if (*(ushort*)optional != 0x20B) return false;
        var importRva = *(uint*)(optional + 112 + 8);
        if (importRva == 0) return false;
        var patched = 0;
        for (var entry = image + importRva; *(uint*)(entry + 12) != 0; entry += 20)
        {
            var library = Marshal.PtrToStringAnsi((nint)(image + *(uint*)(entry + 12)));
            if (!string.Equals(library, "KERNEL32.dll", StringComparison.OrdinalIgnoreCase)) continue;
            var names = (ulong*)(image + (*(uint*)entry != 0 ? *(uint*)entry : *(uint*)(entry + 16)));
            var slots = (nint*)(image + *(uint*)(entry + 16));
            for (var i = 0; names[i] != 0; i++)
            {
                if ((names[i] >> 63) != 0) continue;
                var name = Marshal.PtrToStringAnsi((nint)(image + (uint)names[i] + 2));
                nint replacement;
                if (name == "LoadLibraryW") { _loadLibraryW = slots[i]; replacement = (nint)(delegate* unmanaged[Stdcall]<char*, nint>)&LoadW; }
                else if (name == "LoadLibraryExW") { _loadLibraryExW = slots[i]; replacement = (nint)(delegate* unmanaged[Stdcall]<char*, nint, uint, nint>)&LoadExW; }
                else continue;
                if (!VirtualProtect((nint)(slots + i), (nuint)sizeof(nint), PageReadWrite, out var old)) continue;
                slots[i] = replacement;
                VirtualProtect((nint)(slots + i), (nuint)sizeof(nint), old, out _);
                patched++;
            }
        }
        return patched > 0;
    }

    private static bool Refuse(char* path)
    {
        if (!IsDirect3D9(path)) return false;
        if (Volatile.Read(ref _decision) == 0)
        {
            lock (Deciding)
            {
                if (_decision == 0)
                {
                    bool refuse;
                    try { refuse = _decide?.Invoke() ?? true; }
                    catch (Exception) { refuse = false; }
                    Volatile.Write(ref _decision, refuse ? 1 : 2);
                }
            }
        }
        return _decision == 1;
    }

    private static bool IsDirect3D9(char* path)
    {
        if (path == null) return false;
        var name = Path.GetFileName(new string(path));
        return name.Equals("d3d9.dll", StringComparison.OrdinalIgnoreCase) || name.Equals("d3d9", StringComparison.OrdinalIgnoreCase);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint LoadW(char* path)
    {
        if (Refuse(path)) { Refused++; SetLastError(ErrorModNotFound); return 0; }
        return ((delegate* unmanaged[Stdcall]<char*, nint>)_loadLibraryW)(path);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint LoadExW(char* path, nint file, uint flags)
    {
        if (Refuse(path)) { Refused++; SetLastError(ErrorModNotFound); return 0; }
        return ((delegate* unmanaged[Stdcall]<char*, nint, uint, nint>)_loadLibraryExW)(path, file, flags);
    }

    private const uint PageReadWrite = 0x04, ErrorModNotFound = 126;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualProtect(nint address, nuint size, uint protect, out uint old);

    [DllImport("kernel32.dll")]
    private static extern void SetLastError(uint error);
}
