namespace EdgeBar.Core;

public static class GpuDriverReadings
{
    public const uint Nvidia = 0x10DE, Amd = 0x1002, Intel = 0x8086;

    public static string? SourceName(uint vendor) => vendor switch
    {
        Nvidia => Loc.S("gpudriverreadings.nvidia_driver"), Amd => Loc.S("gpudriverreadings.amd_driver"), Intel => Loc.S("gpudriverreadings.intel_driver"), _ => null
    };

    public static GpuSample Apply(GpuSample gpu, double? percent, double? watts, double? celsius = null, GpuUsageSource source = GpuUsageSource.Driver, bool power = true)
    {
        if (source == GpuUsageSource.Driver && percent is { } usage && double.IsFinite(usage))
            gpu = gpu with { Usage = Math.Clamp(usage / 100, 0, 1), UsageSource = SourceName(gpu.VendorId) };
        if (power && watts is { } board && PowerResolver.Plausible(board) && gpu.Kind != GpuKind.Integrated) gpu = gpu with { DriverWatts = board };
        if (celsius is { } heat && heat > 0 && Temperatures.Plausible(heat) is { } temperature) gpu = gpu with { DriverTemperature = temperature };
        return gpu;
    }

    public static double? Rate(double previous, double previousAt, double current, double currentAt)
    {
        double seconds = currentAt - previousAt, delta = current - previous;
        return double.IsFinite(seconds) && double.IsFinite(delta) && seconds > 0 && delta >= 0 ? delta / seconds : null;
    }

    public static uint? Bus(string? location) =>
        location is { Length: > 0 } && location.IndexOf(':') is var colon and > 0 && uint.TryParse(location.AsSpan(0, colon), out uint bus) ? bus : null;
}

public sealed class GpuDriverGate
{
    public const double AwakeSeconds = 8;
    private readonly Dictionary<ulong, double> _busyAt = [];

    public bool Awake(GpuSample gpu, double now)
    {
        if (gpu.NoReadings) return false;
        if (gpu.EngineUsage > 0) _busyAt[gpu.Luid] = now;
        return _busyAt.TryGetValue(gpu.Luid, out var at) && now - at <= AwakeSeconds;
    }

    public void Keep(IEnumerable<ulong> luids)
    {
        var kept = luids.ToHashSet();
        foreach (var luid in _busyAt.Keys.Where(luid => !kept.Contains(luid)).ToList()) _busyAt.Remove(luid);
    }
}

public enum GpuUsageSource { Driver, Windows }
