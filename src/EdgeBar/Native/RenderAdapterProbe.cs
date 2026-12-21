using System.Diagnostics;
using System.Runtime.InteropServices;
using EdgeBar.Core;

namespace EdgeBar.Native;

internal static unsafe class RenderAdapterProbe
{
    public const string Switch = "--render-adapters";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(3);

    public static Process? Start()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (string.IsNullOrEmpty(path)) return null;
            return Process.Start(new ProcessStartInfo(path, Switch) { UseShellExecute = false, CreateNoWindow = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
    }

    public static RenderAdapters Result(Process? child)
    {
        if (child is null) return RenderAdapters.Unknown;
        using (child)
        {
            try
            {
                if (!child.WaitForExit(Wait)) { child.Kill(); return RenderAdapters.Unknown; }
                return Enum.IsDefined(typeof(RenderAdapters), child.ExitCode) ? (RenderAdapters)child.ExitCode : RenderAdapters.Unknown;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { return RenderAdapters.Unknown; }
        }
    }

    public static int Run()
    {
        try { return (int)RenderPath.Classify(Ask()); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or SEHException) { return (int)RenderAdapters.Unknown; }
    }

    private static List<bool?> Ask()
    {
        var answers = new List<bool?>();
        if (Direct3DCreate9Ex(D3DSdkVersion, out var d3d9) < 0 || d3d9 == 0) return answers;
        var luids = new List<long>();
        try
        {
            var count = ((delegate* unmanaged[Stdcall]<nint, uint>)Table(d3d9)[4])(d3d9);
            for (uint i = 0; i < count; i++)
            {
                long luid;
                if (((delegate* unmanaged[Stdcall]<nint, uint, long*, int>)Table(d3d9)[21])(d3d9, i, &luid) >= 0 && !luids.Contains(luid)) luids.Add(luid);
            }
        }
        finally { Release(d3d9); }
        if (luids.Count == 0) return answers;

        var factoryId = IidDxgiFactory4;
        if (CreateDXGIFactory1(&factoryId, out var factory) < 0 || factory == 0) { answers.Add(null); return answers; }
        try
        {
            foreach (var luid in luids) answers.Add(SharesMemory(factory, luid));
        }
        finally { Release(factory); }
        return answers;
    }

    private static bool? SharesMemory(nint factory, long luid)
    {
        var adapterId = IidDxgiAdapter;
        nint adapter;
        if (((delegate* unmanaged[Stdcall]<nint, long, Guid*, nint*, int>)Table(factory)[26])(factory, luid, &adapterId, &adapter) < 0 || adapter == 0) return null;
        try
        {
            if (D3D11CreateDevice(adapter, DriverTypeUnknown, 0, 0, null, 0, D3D11SdkVersion, out var device, out _, out var context) < 0 || device == 0) return null;
            try
            {
                var options = stackalloc int[8];
                if (((delegate* unmanaged[Stdcall]<nint, int, void*, uint, int>)Table(device)[33])(device, FeatureOptions2, options, 32) < 0) return null;
                return options[7] != 0;
            }
            finally { Release(context); Release(device); }
        }
        finally { Release(adapter); }
    }

    private static void** Table(nint unknown) => *(void***)unknown;
    private static void Release(nint unknown) { if (unknown != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Table(unknown)[2])(unknown); }

    private const uint D3DSdkVersion = 32, D3D11SdkVersion = 7;
    private const int DriverTypeUnknown = 0, FeatureOptions2 = 14;
    private static readonly Guid IidDxgiFactory4 = new("1bc6ea02-ef36-464f-bf0c-21ca39e5168a");
    private static readonly Guid IidDxgiAdapter = new("2411e7e1-12ac-4ccf-bd14-9798e8534dc0");

    [DllImport("d3d9.dll")] private static extern int Direct3DCreate9Ex(uint version, out nint d3d);
    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(Guid* riid, out nint factory);
    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(nint adapter, int driverType, nint software, uint flags, int* levels, uint count, uint sdk, out nint device, out int level, out nint context);
}
