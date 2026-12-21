using System.Runtime.InteropServices;

namespace EdgeBar;

internal static class HeapPages
{
    internal static long Trim()
    {
        if (Interlocked.Exchange(ref _trimming, 1) != 0) return 0;
        try
        {
            long taken = Visit(trim: true);
            Volatile.Write(ref _out, taken > 0);
            return taken;
        }
        finally { Volatile.Write(ref _trimming, 0); }
    }
    private static int _trimming;

    internal static bool Out => Volatile.Read(ref _out);

    internal static void Prefetch()
    {
        if (!Interlocked.Exchange(ref _out, false)) return;
        Visit(trim: false);
    }

    private static bool _out;

    private static HashSet<nint> HeapAddresses()
    {
        var set = new HashSet<nint>();
        nint def = GetProcessHeap();
        if (def != 0) set.Add(def);
        uint count = GetProcessHeaps(0, null);
        if (count > 0 && count <= 256)
        {
            var heaps = new nint[count];
            uint read = GetProcessHeaps(count, heaps);
            for (uint i = 0; i < read && i < heaps.Length; i++)
                if (heaps[i] != 0) set.Add(heaps[i]);
        }
        return set;
    }

    // A null heap asks Windows to optimize all low-fragmentation heaps and decommit unused memory.
    internal static bool OptimizeHeaps()
    {
        var options = new HeapOptimizeResourcesInformation { Version = 1 };
        return HeapSetInformation(0, HeapOptimizeResources, ref options, (nuint)Marshal.SizeOf<HeapOptimizeResourcesInformation>());
    }

    private static long Visit(bool trim)
    {
        var heaps = HeapAddresses();
        var ranges = trim ? null : new List<MemoryRange>();
        long taken = 0;
        nint address = 0;
        var info = default(MemoryInfo);
        nint size = Marshal.SizeOf<MemoryInfo>();
        var pending = new List<MemoryRange>();
        void Take(MemoryRange range)
        {
            if (ranges is null) VirtualUnlock(range.Address, range.Size);
            else ranges.Add(range);
            taken += range.Size;
        }
        nint segment = 0;
        bool ours = false;
        while (VirtualQuery(address, out info, size) != 0)
        {
            nint next = info.BaseAddress + info.RegionSize;
            if (next <= address) break;
            if (info.Type == MemPrivate && info.State != MemFree)
            {
                if (info.AllocationBase != segment)
                {
                    pending.Clear();
                    segment = info.AllocationBase;
                    ours = heaps.Contains(segment)
                        || info.State == MemCommit && info.BaseAddress == segment && Readable(info.Protect) && info.RegionSize >= HeaderSize
                        && IsHeapSegment(segment, heaps);
                }
                if (!ours && next - segment >= ManagedReservation)
                {
                    ours = true;
                    foreach (var range in pending) Take(range);
                    pending.Clear();
                }
                if (info.State == MemCommit && Readable(info.Protect))
                {
                    var range = new MemoryRange { Address = info.BaseAddress, Size = info.RegionSize };
                    if (ours) Take(range);
                    else pending.Add(range);
                }
            }
            address = next;
        }
        if (ranges is { Count: > 0 }) PrefetchVirtualMemory(GetCurrentProcess(), (nuint)ranges.Count, [.. ranges], 0);
        return taken;
    }

    private const int HeaderSize = 0x30;
    [StructLayout(LayoutKind.Explicit, Size = HeaderSize)]
    private struct SegmentHeader
    {
        [FieldOffset(0x10)] public uint Signature;
        [FieldOffset(0x28)] public nint Heap;
    }

    internal static bool IsHeapSegment(nint address, HashSet<nint> heaps) =>
        ReadProcessMemory(GetCurrentProcess(), address, out var header, HeaderSize, out var read)
        && read == HeaderSize && header.Signature == 0xFFEEFFEE && heaps.Contains(header.Heap);

    private static bool Readable(uint protect) => (protect & 0x100) == 0 && (protect & 0x66) != 0;

    private const uint MemCommit = 0x1000, MemFree = 0x10000, MemPrivate = 0x20000;
    private const long ManagedReservation = 16L << 30;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo
    {
        public nint BaseAddress, AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public nint RegionSize;
        public uint State, Protect, Type;
    }

    [DllImport("kernel32.dll")] private static extern nint VirtualQuery(nint address, out MemoryInfo info, nint length);
    [DllImport("kernel32.dll")] private static extern bool VirtualUnlock(nint address, nint size);
    [DllImport("kernel32.dll")] private static extern nint GetProcessHeap();
    [DllImport("kernel32.dll")] private static extern uint GetProcessHeaps(uint count, [Out] nint[]? heaps);
    private const int HeapOptimizeResources = 3;
    [StructLayout(LayoutKind.Sequential)] private struct HeapOptimizeResourcesInformation { public uint Version, Flags; }
    [DllImport("kernel32.dll")] private static extern bool HeapSetInformation(nint heap, int informationClass, ref HeapOptimizeResourcesInformation information, nuint size);
    [DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(nint process, nint address, out SegmentHeader header, nuint size, out nuint read);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
    [StructLayout(LayoutKind.Sequential)] private struct MemoryRange { public nint Address, Size; }
    [DllImport("kernel32.dll")] private static extern bool PrefetchVirtualMemory(nint process, nuint count, MemoryRange[] ranges, uint flags);
}
