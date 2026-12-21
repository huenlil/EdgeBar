using System.Globalization;
using System.Text.Json;

namespace EdgeBar.Core;

public sealed record Quota(string Label, double UsedPercent, DateTimeOffset? ResetAt, int? Minutes = null)
{
    public double Remaining => Math.Clamp(100 - UsedPercent, 0, 100);
}

public sealed record TokenEntry(string Key, DateTimeOffset Time, string Model,
    long Input, long CacheRead, long CacheWrite, long CacheWriteHour, long Output, decimal? ReportedCostUsd = null, bool FittedCost = false)
{
    public long Total => Input + CacheRead + CacheWrite + CacheWriteHour + Output;
    public string? PriceModel { get; init; }
}

public sealed record ClaudeQuotaSnapshot(DateTimeOffset Time, string Plan, string PlanSource, string Source, List<Quota> Quotas, bool Local = false, DateTimeOffset? ScopedTime = null);

public sealed class ProviderSnapshot(ProviderId id)
{
    public ProviderId Id { get; } = id;
    public string Name => AppPresets.Name(Id);
    public HashSet<string> Configurations { get; set; } = [];
    public string Scope { get; set; } = "";
    public Dictionary<string, string> Details { get; set; } = [];
    public bool IsStale { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    private List<UsageMetric>? _metrics;
    private List<Quota>? _metricsQuotas;
    private int _metricsQuotasCount = -1;
    private List<UsageMetric>? _derivedMetrics;
    private List<Quota> _quotas = [];
    public List<UsageMetric> Metrics
    {
        get
        {
            if (_metrics is not null) return _metrics;
            var quotas = _quotas;
            if (_derivedMetrics is not null && ReferenceEquals(_metricsQuotas, quotas) && _metricsQuotasCount == quotas.Count)
                return _derivedMetrics;
            var built = new List<UsageMetric>(quotas.Count);
            for (int i = 0; i < quotas.Count; i++) built.Add(UsageMetric.FromQuota(quotas[i]));
            _metricsQuotas = quotas;
            _metricsQuotasCount = quotas.Count;
            return _derivedMetrics = built;
        }
        set { _metrics = value; _derivedMetrics = null; _metricsQuotas = null; _metricsQuotasCount = -1; }
    }
    public string Plan { get; set; } = "";
    public string PlanSource { get; set; } = "";
    public string Status { get; set; } = Loc.S("usage.waiting_for_update");
    public string StatusLabel { get; set; } = Loc.S("usage.waiting_for_update");
    public string Source { get; set; } = "";
    public string UsageNote { get; set; } = "";
    public DateTimeOffset? QuotaTime { get; set; }
    public bool LiveQuota { get; set; }
    public bool UsageAvailable { get; set; }
    public bool UsageComplete { get; set; } = true;
    public DateTime? UsageStart { get; set; }
    public List<Quota> Quotas
    {
        get => _quotas;
        set { _quotas = value; _derivedMetrics = null; _metricsQuotas = null; _metricsQuotasCount = -1; }
    }
    public List<TokenEntry> Entries { get; set; } = [];
    public bool WeeklyShares { get; set; }
    public TokenPrices? WeeklyPrices { get; set; }
    public IReadOnlyDictionary<string, ModelPrice>? ListedPrices { get; set; }
    public ProviderSnapshot Copy() => (ProviderSnapshot)MemberwiseClone();
}

public static class JsonValue
{
    public static JsonElement Get(this JsonElement obj, string name) => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) ? v : default;
    public static string Text(this JsonElement obj) => obj.ValueKind == JsonValueKind.String ? obj.GetString() ?? "" : "";
    public static double? Number(this JsonElement obj)
    {
        if (obj.ValueKind == JsonValueKind.Number && obj.TryGetDouble(out var value) && double.IsFinite(value)) return value;
        if (obj.ValueKind == JsonValueKind.String && double.TryParse(obj.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value)) return value;
        return null;
    }
    public static long Count(this JsonElement obj) => (long)Math.Clamp(obj.Number() ?? 0, 0, 1e15);
    public static DateTimeOffset? Date(this JsonElement obj)
    {
        if (obj.Number() is { } epoch)
        {
            try { return DateTimeOffset.FromUnixTimeMilliseconds((long)(epoch > 100_000_000_000 ? epoch : epoch * 1000)); }
            catch (ArgumentOutOfRangeException) { return null; }
        }
        return DateTimeOffset.TryParse(obj.Text(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt) ? dt : null;
    }
    public static IEnumerable<JsonElement> Items(this JsonElement obj) => obj.ValueKind == JsonValueKind.Array ? obj.EnumerateArray() : [];
}
