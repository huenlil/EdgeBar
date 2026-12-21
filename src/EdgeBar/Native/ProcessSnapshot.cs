using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace EdgeBar.Native;

internal static class ProcessSnapshot
{
    public delegate bool NameMatch(ReadOnlySpan<char> file);

    public static Dictionary<int, (int Parent, string File)> Read()
    {
        var processes = new Dictionary<int, (int, string)>();
        Walk((in PROCESSENTRY32W entry) => { processes[entry.th32ProcessID] = (entry.th32ParentProcessID, Name(entry).ToString()); return true; });
        return processes;
    }

    public static HashSet<int> Ids(string file)
    {
        var ids = new HashSet<int>();
        Walk((in PROCESSENTRY32W entry) => { if (Name(entry).Equals(file, StringComparison.OrdinalIgnoreCase)) ids.Add(entry.th32ProcessID); return true; });
        return ids;
    }

    public delegate void Visitor(ReadOnlySpan<char> file, int id, int parent);

    public static void ForEach(Visitor visit) =>
        Walk((in PROCESSENTRY32W entry) => { visit(Name(entry), entry.th32ProcessID, entry.th32ParentProcessID); return true; });

    public static bool Any(string file) => Any(name => name.Equals(file, StringComparison.OrdinalIgnoreCase));
    public static bool Any(NameMatch match)
    {
        bool found = false;
        Walk((in PROCESSENTRY32W entry) => !(found = match(Name(entry))));
        return found;
    }

    private const long Recent = 3000;
    private static readonly object Gate = new();
    private static readonly Dictionary<string, bool> Asked = new(StringComparer.OrdinalIgnoreCase);
    private static long _askedAt = long.MinValue / 2;
    public static bool AnyRecent(string file)
    {
        lock (Gate)
        {
            long now = Environment.TickCount64;
            if (!Asked.ContainsKey(file) || now - Volatile.Read(ref _askedAt) >= Recent)
            {
                Asked[file] = false;
                string[] names = [.. Asked.Keys];
                var runs = new bool[names.Length];
                Walk((in PROCESSENTRY32W entry) =>
                {
                    var name = Name(entry);
                    for (int i = 0; i < names.Length; i++) if (!runs[i] && name.Equals(names[i], StringComparison.OrdinalIgnoreCase)) runs[i] = true;
                    return true;
                });
                for (int i = 0; i < names.Length; i++) Asked[names[i]] = runs[i];
                Volatile.Write(ref _askedAt, now);
            }
            return Asked[file];
        }
    }
    public static void Expire() => Volatile.Write(ref _askedAt, long.MinValue / 2);

    private static ReadOnlySpan<char> Name(in PROCESSENTRY32W entry)
    {
        ReadOnlySpan<char> name = MemoryMarshal.Cast<ushort, char>((ReadOnlySpan<ushort>)entry.szExeFile);
        int end = name.IndexOf('\0');
        return end < 0 ? name : name[..end];
    }

    private delegate bool Each(in PROCESSENTRY32W entry);

    private static void Walk(Each each)
    {
        IntPtr snapshot = CreateToolhelp32Snapshot(2 , 0);
        if (snapshot == new IntPtr(-1)) return;
        try
        {
            var entry = new PROCESSENTRY32W { dwSize = Unsafe.SizeOf<PROCESSENTRY32W>() };
            for (bool more = Process32FirstW(snapshot, ref entry); more && each(entry); more = Process32NextW(snapshot, ref entry)) { }
        }
        finally { CloseHandle(snapshot); }
    }

    [InlineArray(260)]
    private struct ExeFile { private ushort _first; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESSENTRY32W
    {
        public int dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID; public int th32ModuleID, cntThreads, th32ParentProcessID, pcPriClassBase, dwFlags;
        public ExeFile szExeFile;
    }
    [DllImport("kernel32.dll")] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, int pid);
    [DllImport("kernel32.dll")] private static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);
    [DllImport("kernel32.dll")] private static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
