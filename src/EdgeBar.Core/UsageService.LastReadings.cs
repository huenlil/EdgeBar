using System.Collections.Concurrent;

namespace EdgeBar.Core;

public sealed partial class UsageService
{
    private static bool KeepsLastReading(ProviderId id) => id == ProviderId.Muse;

    private void KeepReading(ProviderSnapshot snapshot, string? account, DateTimeOffset now)
    {
        if (snapshot.Metrics.Count == 0) return;
        _lastReadings[snapshot.Id] = new(now, account, snapshot.Metrics.ToList(), snapshot.Plan, snapshot.PlanSource, snapshot.Source, snapshot.Scope);
    }

    private void ForgetReading(ProviderId id) => _lastReadings.TryRemove(id, out _);

    private sealed record LastReading(DateTimeOffset Time, string? Account, List<UsageMetric> Metrics, string Plan, string PlanSource, string Source, string Scope);
    private readonly ConcurrentDictionary<ProviderId, LastReading> _lastReadings = new();

    private static bool StillHolds(UsageMetric metric, DateTimeOffset now) =>
        (metric.ResetAt is not { } reset || reset > now) && (metric.ExpiresAt is not { } end || end > now);
    private static bool Recent(DateTimeOffset time, DateTimeOffset now) => time <= now.AddMinutes(5) && now - time <= UsageLastSeen.MaxAge;

    public void RestoreLastReadings(IEnumerable<ProviderSnapshot> restored)
    {
        foreach (var snapshot in restored)
        {
            if (snapshot.Id == ProviderId.Antigravity && !snapshot.Configurations.Contains(ProviderCatalog.LocalQuota)
                && snapshot.Metrics.Count > 0 && snapshot.QuotaTime is { } agReadAt)
            {
                lock (_antigravityState)
                    if (_antigravityState.Reading is null)
                    {
                        var planSource = snapshot.Plan.Length > 0 ? Loc.S("usageservice_lastreadings.antigravity_local_account_service") : "";
                        _antigravityState.Reading = new(agReadAt, snapshot.Metrics.ToList(), snapshot.Plan, planSource,
                            snapshot.Source == "Antigravity CLI" ? snapshot.Source : "Antigravity", FromCli: snapshot.Source == "Antigravity CLI", Restored: true);
                    }
            }
        }
    }

    private bool ShowLastReading(ProviderSnapshot snapshot, DateTimeOffset now, bool retrying)
    {
        if (!_lastReadings.TryGetValue(snapshot.Id, out var kept)) return false;
        if (!Recent(kept.Time, now)) return false;
        var live = kept.Metrics.Where(metric => StillHolds(metric, now)).ToList();
        if (live.Count == 0) return false;
        snapshot.IsStale = true;
        snapshot.Metrics = live;
        if (kept.Plan.Length > 0) { snapshot.Plan = kept.Plan; snapshot.PlanSource = kept.PlanSource; }
        snapshot.Scope = kept.Scope;
        snapshot.LiveQuota = true; snapshot.QuotaTime = kept.Time; snapshot.Source = kept.Source;
        if (retrying) snapshot.StatusLabel = Loc.S("usageservice_lastreadings.retrying_later");
        var time = Clock(kept.Time, now);
        snapshot.Status += Loc.S("usageservice_lastreadings.showing_the_figures_read_at", time);
        return true;
    }
}
