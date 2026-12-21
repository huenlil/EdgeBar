using EdgeBar.Core;
using Windows.Networking.Connectivity;

namespace EdgeBar.Native;

internal sealed class TrafficRecord
{
    public const double RefreshSeconds = 30;
    private const uint Ethernet = 6;
    private sealed record Figures(TrafficPeriod Period, double Received, double Sent);
    private volatile Figures? _latest;
    private int _reading;
    private double _askedAt = double.NegativeInfinity;
    private TrafficPeriod _askedFor;

    public (double Received, double Sent)? For(TrafficPeriod period) => _latest is { } latest && latest.Period == period ? (latest.Received, latest.Sent) : null;

    public void Refresh(TrafficPeriod period, double now)
    {
        if (period == _askedFor && now - _askedAt < RefreshSeconds) return;
        if (Interlocked.CompareExchange(ref _reading, 1, 0) != 0) return;
        _askedFor = period; _askedAt = now;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { _latest = Read(period, DateTimeOffset.Now) is { } sums ? new Figures(period, sums.Received, sums.Sent) : null; }
            finally { Volatile.Write(ref _reading, 0); }
        });
    }

    private static (double Received, double Sent)? Read(TrafficPeriod period, DateTimeOffset now)
    {
        try
        {
            var states = new NetworkUsageStates { Roaming = TriStates.DoNotCare, Shared = TriStates.DoNotCare };
            var start = TrafficPeriods.Start(period, now);
            double received = 0, sent = 0;
            foreach (var profile in NetworkInformation.GetConnectionProfiles())
            {
                if (!Counts(profile)) continue;
                foreach (var usage in profile.GetNetworkUsageAsync(start, now, DataUsageGranularity.Total, states).AsTask().GetAwaiter().GetResult())
                { received += usage.BytesReceived; sent += usage.BytesSent; }
            }
            return (received, sent);
        }
        catch (Exception) { return null; }
    }

    private static bool Counts(ConnectionProfile profile)
    {
        try { return profile.IsWlanConnectionProfile || profile.IsWwanConnectionProfile || profile.NetworkAdapter?.IanaInterfaceType == Ethernet; }
        catch (Exception) { return false; }
    }
}
