using System.Runtime.InteropServices;

namespace EdgeBar.Native;

internal static class RecycleBin
{
    public static bool Send(string path)
    {
        var operation = new FileOperation
        {
            Function = 3,
            From = path + "\0\0",
            Flags = 0x0040 | 0x0010 | 0x0004 | 0x0400
        };
        return SHFileOperationW(ref operation) == 0 && !operation.Aborted;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public IntPtr Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public IntPtr NameMappings;
        public string? Title;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHFileOperationW(ref FileOperation operation);
}
