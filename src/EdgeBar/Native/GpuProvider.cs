using System.Diagnostics;
using System.Runtime.InteropServices;
using EdgeBar.Core;

namespace EdgeBar.Native;

internal sealed class GpuProvider
{
    private const string EnginePath = @"\GPU Engine(*)\Utilization Percentage";
    private const string MemoryPath = @"\GPU Adapter Memory(*)\Dedicated Usage";
    private const string SharedPath = @"\GPU Adapter Memory(*)\Shared Usage";
    private readonly PdhQuery? _pdh;
    private bool _wanted, _engines, _memory, _shared;
    private readonly GpuCounters _counters = new();
    private GpuDescriptions? _descriptions;

    public GpuProvider(PdhQuery? pdh) => _pdh = pdh;

    public void Describe() => _descriptions ??= new GpuDescriptions(GpuAdapters.Read, Now());

    public GpuProcessUsage? ProcessUsage => _counters.ProcessUsage;

    public bool ProcessUsageReadable => _pdh is not null && !_enginesMissing;
    private bool _enginesMissing;

    public bool Want(bool wanted)
    {
        if (wanted == _wanted || _pdh is null) return false;
        _wanted = wanted;
        if (wanted) { _engines = _pdh.Add(EnginePath); _enginesMissing = !_engines; _memory = _pdh.Add(MemoryPath); _shared = _pdh.Add(SharedPath); }
        else { _pdh.Remove(EnginePath); _pdh.Remove(MemoryPath); _pdh.Remove(SharedPath); ForgetProcessUsage(); }
        return wanted;
    }
    private static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public Reading<IReadOnlyList<GpuSample>> Sample(bool collected, bool includeProcesses = true)
    {
        if (!_wanted && _pdh is not null) { ForgetProcessUsage(); return Reading<IReadOnlyList<GpuSample>>.Unavailable(Why.Waiting); }
        if (!_engines) { ForgetProcessUsage(); return Reading<IReadOnlyList<GpuSample>>.Unavailable(_pdh?.IsOpen == true ? Why.NoGpu : Why.NoCounters); }
        if (!collected) { ForgetProcessUsage(); return Reading<IReadOnlyList<GpuSample>>.Unavailable(Why.NoCounters); }
        var engines = _pdh!.Read(EnginePath);
        if (engines.Count == 0) { ForgetProcessUsage(); return Reading<IReadOnlyList<GpuSample>>.Unavailable(Why.Waiting); }
        var totals = _counters.Sum(engines, _memory ? _pdh.Read(MemoryPath) : [], _shared ? _pdh.Read(SharedPath) : [], includeProcesses);
        Describe();
        var descriptions = _descriptions!;
        var adapters = descriptions.For(totals.Keys, Now());
        var samples = GpuReadings.Samples(totals, adapters, descriptions.Described, Why.NoGpuMemory);
        return samples.Count > 0 ? samples : Reading<IReadOnlyList<GpuSample>>.Unavailable(Why.NoGpu);
    }

    private void ForgetProcessUsage() => _counters.ForgetProcessUsage();
}

internal static class GpuAdapters
{
    public static (IReadOnlyDictionary<ulong, GpuAdapter> Adapters, bool Described, bool Complete) Read()
    {
        var adapters = new List<GpuAdapter>();
        bool complete = true;
        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        IntPtr factory = IntPtr.Zero, description = Marshal.AllocHGlobal(512);
        try
        {
            if (CreateDXGIFactory1(ref iid, out factory) < 0 || factory == IntPtr.Zero) return (new Dictionary<ulong, GpuAdapter>(), false, false);
            var enumerate = Method<EnumAdapters1>(factory, 12);
            for (uint index = 0; index < 16 && enumerate(factory, index, out var adapter) >= 0 && adapter != IntPtr.Zero; index++)
            {
                try
                {
                    if (Method<GetDesc1>(adapter, 10)(adapter, description) < 0) { complete = false; continue; }
                    string name = Marshal.PtrToStringUni(description, 128).TrimEnd('\0').Trim();
                    uint vendor = (uint)Marshal.ReadInt32(description, 256), device = (uint)Marshal.ReadInt32(description, 260), subsystem = (uint)Marshal.ReadInt32(description, 264);
                    ulong dedicated = (ulong)Marshal.ReadInt64(description, 272);
                    ulong luid = (ulong)(uint)Marshal.ReadInt32(description, 300) << 32 | (uint)Marshal.ReadInt32(description, 296);
                    uint flags = (uint)Marshal.ReadInt32(description, 304);
                    var (integrated, hardware) = DxCore(luid);
                    adapters.Add(new GpuAdapter(luid, name, vendor, device, subsystem, dedicated, GpuReadings.KindOf(integrated, dedicated), (flags & 3) != 0 || hardware == false)
                    {
                        Location = Address(luid)
                    });
                }
                finally { Method<Release>(adapter, 2)(adapter); }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException) { MonitorLog.Note("gpu adapters", ex); complete = false; }
        finally
        {
            if (factory != IntPtr.Zero) Method<Release>(factory, 2)(factory);
            Marshal.FreeHGlobal(description);
        }
        return (GpuReadings.Keyed(adapters).ToDictionary(adapter => adapter.Luid), adapters.Count > 0, complete);
    }

    private static string? Address(ulong luid)
    {
        var open = new OpenAdapterFromLuid { Low = (uint)luid, High = (int)(luid >> 32) };
        var data = Marshal.AllocHGlobal(12);
        try
        {
            if (D3DKMTOpenAdapterFromLuid(ref open) != 0) return null;
            try
            {
                for (int i = 0; i < 12; i += 4) Marshal.WriteInt32(data, i, -1);
                var query = new QueryAdapterInfo { Adapter = open.Adapter, Type = 6, Data = data, Size = 12 };
                return D3DKMTQueryAdapterInfo(ref query) == 0
                    ? GpuReadings.Location((uint)Marshal.ReadInt32(data), (uint)Marshal.ReadInt32(data, 4), (uint)Marshal.ReadInt32(data, 8)) : null;
            }
            finally { var close = new CloseAdapter { Adapter = open.Adapter }; D3DKMTCloseAdapter(ref close); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { MonitorLog.Note("gpu adapters", ex); return null; }
        finally { Marshal.FreeHGlobal(data); }
    }
    [StructLayout(LayoutKind.Sequential)] private struct OpenAdapterFromLuid { public uint Low; public int High; public uint Adapter; }
    [StructLayout(LayoutKind.Sequential)] private struct CloseAdapter { public uint Adapter; }
    [StructLayout(LayoutKind.Sequential)] private struct QueryAdapterInfo { public uint Adapter; public int Type; public IntPtr Data; public uint Size; }
    [DllImport("gdi32.dll")] private static extern int D3DKMTOpenAdapterFromLuid(ref OpenAdapterFromLuid open);
    [DllImport("gdi32.dll")] private static extern int D3DKMTCloseAdapter(ref CloseAdapter close);
    [DllImport("gdi32.dll")] private static extern int D3DKMTQueryAdapterInfo(ref QueryAdapterInfo query);

    private static (bool? Integrated, bool? Hardware) DxCore(ulong luid)
    {
        IntPtr factory = IntPtr.Zero, adapter = IntPtr.Zero;
        try
        {
            var factoryId = new Guid("78ee5945-c36e-4b13-a669-005dd11c0f06");
            if (DXCoreCreateAdapterFactory(ref factoryId, out factory) < 0 || factory == IntPtr.Zero) return (null, null);
            var adapterId = new Guid("f0db4c7f-fe5a-42a2-bd62-f2a6cf6fc83e");
            if (Method<GetAdapterByLuid>(factory, 4)(factory, ref luid, ref adapterId, out adapter) < 0 || adapter == IntPtr.Zero) return (null, null);
            var property = Method<GetProperty>(adapter, 6);
            byte integrated = 0, hardware = 0;
            return (property(adapter, 12, 1, ref integrated) >= 0 ? integrated != 0 : null, property(adapter, 11, 1, ref hardware) >= 0 ? hardware != 0 : null);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException) { MonitorLog.Note("gpu adapters", ex); return (null, null); }
        finally
        {
            if (adapter != IntPtr.Zero) Method<Release>(adapter, 2)(adapter);
            if (factory != IntPtr.Zero) Method<Release>(factory, 2)(factory);
        }
    }

    private static T Method<T>(IntPtr instance, int slot) where T : Delegate
        => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int EnumAdapters1(IntPtr factory, uint index, out IntPtr adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetDesc1(IntPtr adapter, IntPtr description);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate uint Release(IntPtr instance);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetAdapterByLuid(IntPtr factory, ref ulong luid, ref Guid riid, out IntPtr adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetProperty(IntPtr adapter, uint property, nuint size, ref byte value);
    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);
    [DllImport("dxcore.dll")] private static extern int DXCoreCreateAdapterFactory(ref Guid riid, out IntPtr factory);
}
