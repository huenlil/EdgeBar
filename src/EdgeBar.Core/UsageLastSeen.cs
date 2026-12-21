using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdgeBar.Core;

public sealed class UsageLastSeen(string path, Func<DateTimeOffset>? clock = null)
{
    public const string FileName = "usage-last-seen.json";
    public const int Version = 1;
    public const int MaxFileBytes = 512 * 1024;
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);
    public static readonly TimeSpan RewriteAfter = TimeSpan.FromMinutes(10);
    private const int MaxTextLength = 200, MaxMetrics = 100, MaxGroups = 400;
    public const double Dimmed = .55;

    private sealed record StoredMetric(MetricKind Kind, string Label, string? Id, int? Window, double? Percent, decimal? Amount, decimal? Total, decimal? Used,
        string? Currency, string? Unit, bool Unlimited, DateTimeOffset? ResetAt, DateTimeOffset? ExpiresAt, bool AtLeast, bool TotalIsTarget);
    private sealed record StoredDay(DateTime Day, string Model, string? PriceModel, long Input, long CacheRead, long CacheWrite, long CacheWriteHour, long Output, decimal? Cost, bool Fitted);
    private sealed record StoredProvider(ProviderId Id, List<string>? Configurations, DateTimeOffset ReadAt, string? Plan, List<StoredMetric>? Metrics,
        bool UsageAvailable, bool UsageComplete, DateTime? UsageStart, List<StoredDay>? Days)
    {
        public bool AntigravityCli { get; init; }
        public DateTimeOffset? QuotaAt { get; init; }
    }
    private sealed record StoredFile(int Version, List<StoredProvider?>? Providers);
    private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };

    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.Now);
    private readonly object _sync = new();
    private List<StoredProvider> _current = [];
    private byte[]? _writtenHash;
    private DateTimeOffset _writtenAt;

    private static bool Persistable(ProviderId id) => ProviderCatalog.IsBuiltIn(id) || ProviderCatalog.IsUsageSource(id);
    private static bool Local(IEnumerable<string>? configurations) => configurations?.Contains(ProviderCatalog.LocalQuota) == true;
    private static (ProviderId, bool) KeyOf(StoredProvider stored) => (stored.Id, Local(stored.Configurations));
    private static (ProviderId, bool) KeyOf(ProviderSnapshot snapshot) => (snapshot.Id, Local(snapshot.Configurations));

    public List<ProviderSnapshot> Load(AppSettings settings)
    {
        var now = _clock();
        lock (_sync)
        {
            var kept = Read(now).Select(stored => Live(FilterCli(stored, settings), now)).OfType<StoredProvider>().Where(stored => Relevant(settings, stored)).ToList();
            _current = kept; _writtenHash = HashSame(kept); _writtenAt = default;
            return kept.Select(stored => Restore(stored, now)).ToList();
        }
    }

    public static IReadOnlyList<ProviderSnapshot> Overlay(IReadOnlyList<ProviderSnapshot> fresh, IReadOnlyList<ProviderSnapshot> restored)
    {
        if (restored.Count == 0) return fresh;
        var have = fresh.Select(KeyOf).ToHashSet();
        return [.. fresh, .. restored.Where(snapshot => !have.Contains(KeyOf(snapshot)))];
    }

    public static IReadOnlyList<ProviderSnapshot> Display(IReadOnlyList<ProviderSnapshot> round, IReadOnlyList<ProviderSnapshot> restored, bool whole)
        => whole ? round : Overlay(round, restored);

    public void Clear()
    {
        lock (_sync)
        {
            _current = []; _writtenHash = null; _writtenAt = default;
            try { File.Delete(path); File.Delete(path + ".tmp"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public static string Label(DateTimeOffset read, DateTimeOffset now) => Loc.S("usagelastseen.last_read", Clock(read, now));

    public bool Save(IReadOnlyList<ProviderSnapshot> round, AppSettings settings)
    {
        var now = _clock();
        lock (_sync)
        {
            byte[] sameHash;
            List<StoredProvider> all;
            try
            {
                var fresh = round.Select(snapshot => Slim(snapshot, now)).OfType<StoredProvider>().Where(stored => Relevant(settings, stored)).ToList();
                fresh = [.. fresh.Select(stored => _current.FirstOrDefault(old => KeyOf(old) == KeyOf(stored)) is { } old ? Merge(stored, old, now) : stored)];
                var have = fresh.Select(KeyOf).ToHashSet();
                all = new List<StoredProvider>(fresh);
                all.AddRange(_current.Where(old => !have.Contains(KeyOf(old)) && Relevant(settings, old)).Select(old => Live(old, now)).OfType<StoredProvider>());
                all = [.. all.Select(stored => FilterCli(stored, settings))];
                sameHash = HashSame(all);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return false; }
            _current = all;
            if (all.Count == 0)
            {
                try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                _writtenHash = null; return false;
            }
            if (_writtenHash is not null && sameHash.AsSpan().SequenceEqual(_writtenHash) && now >= _writtenAt && now - _writtenAt < RewriteAfter) return false;
            byte[] payload;
            try
            {
                payload = SerializeUtf8(all, false);
                // Over the size limit the token totals go first, and the sources then show no totals rather than zero ones.
                if (payload.Length > MaxFileBytes) payload = SerializeUtf8([.. all.Select(stored => stored with { Days = [], UsageAvailable = false })], false);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return false; }
            if (payload.Length > MaxFileBytes) return false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                var temporary = path + ".tmp";
                File.WriteAllBytes(temporary, payload);
                File.Move(temporary, path, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
            _writtenHash = sameHash; _writtenAt = now;
            return true;
        }
    }

    private static StoredProvider FilterCli(StoredProvider stored, AppSettings settings)
        => stored.AntigravityCli && !settings.EnabledApps.Any(app => app.QuotaSource == ProviderId.Antigravity && app.AntigravityCli)
            ? stored with { Metrics = [], Plan = "", AntigravityCli = false } : stored;

    private static StoredProvider Merge(StoredProvider fresh, StoredProvider old, DateTimeOffset now)
    {
        var merged = fresh;
        var quotaAt = old.QuotaAt ?? old.ReadAt;
        if ((fresh.Metrics ?? []).Count == 0 && (old.Metrics ?? []).Count > 0 && InRange(quotaAt, now))
            merged = merged with { Metrics = old.Metrics, AntigravityCli = old.AntigravityCli, Plan = string.IsNullOrEmpty(fresh.Plan) ? old.Plan : fresh.Plan, QuotaAt = quotaAt };
        if (!fresh.UsageAvailable && old.UsageAvailable && InRange(old.ReadAt, now))
            merged = merged with { UsageAvailable = true, UsageComplete = old.UsageComplete, UsageStart = old.UsageStart, Days = old.Days, ReadAt = old.ReadAt };
        return merged;
    }

    private static StoredProvider? Live(StoredProvider stored, DateTimeOffset now)
    {
        var metrics = !InRange(stored.QuotaAt ?? stored.ReadAt, now) ? []
            : (stored.Metrics ?? []).Where(metric => metric is not null && (metric.ResetAt is not { } reset || reset > now)).ToList();
        bool usage = stored.UsageAvailable && InRange(stored.ReadAt, now);
        if (metrics.Count == 0 && !usage) return null;
        return usage ? stored with { Metrics = metrics } : stored with { Metrics = metrics, UsageAvailable = false, UsageStart = null, Days = [] };
    }

    private static bool Relevant(AppSettings settings, StoredProvider stored) => settings.RequiredProviders.Contains(stored.Id);
    private static bool InRange(DateTimeOffset at, DateTimeOffset now) => at <= now.AddMinutes(5) && now - at <= MaxAge;
    private static bool Fresh(StoredProvider stored, DateTimeOffset now) => InRange(stored.ReadAt, now) || InRange(stored.QuotaAt ?? stored.ReadAt, now);

    private static byte[] SerializeUtf8(List<StoredProvider> providers, bool sameValues)
        => JsonSerializer.SerializeToUtf8Bytes(new StoredFile(Version, sameValues ? [.. providers.Select(stored => stored with { ReadAt = default, QuotaAt = null })] : [.. providers]), Options);

    private static byte[] HashSame(List<StoredProvider> providers)
        => SHA256.HashData(SerializeUtf8(providers, true));

    private List<StoredProvider> Read(DateTimeOffset now)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxFileBytes) return [];
            var file = JsonSerializer.Deserialize<StoredFile>(File.ReadAllText(path), Options);
            if (file is null || file.Version != Version || file.Providers is null) return [];
            var seen = new HashSet<(ProviderId, bool)>();
            return [.. file.Providers.OfType<StoredProvider>().Where(stored => Persistable(stored.Id) && Fresh(stored, now) && seen.Add(KeyOf(stored)))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return []; }
    }

    private static string Text(string? text) => text is null ? "" : text.Length > MaxTextLength ? text[..MaxTextLength] : text;

    private static StoredProvider? Slim(ProviderSnapshot snapshot, DateTimeOffset now)
    {
        if (snapshot.LastSeenAt is not null || !Persistable(snapshot.Id)) return null;
        var metrics = snapshot.Metrics.Where(metric => metric.Kind != MetricKind.Text && metric.Label.Length > 0 && (metric.Percent is not { } percent || double.IsFinite(percent))).Take(MaxMetrics).Select(metric => new StoredMetric(
            metric.Kind, Text(metric.Label), Text(metric.Id), metric.Window, metric.Percent, metric.Amount, metric.Total, metric.Used, Text(metric.Currency), Text(metric.Unit),
            metric.Unlimited, metric.ResetAt, metric.ExpiresAt, metric.AtLeast, metric.TotalIsTarget)).ToList();
        if (metrics.Count == 0 && !snapshot.UsageAvailable) return null;
        var groups = snapshot.Entries.GroupBy(entry => (Day: entry.Time.LocalDateTime.Date, entry.Model, entry.PriceModel, entry.FittedCost, Reported: entry.ReportedCostUsd is not null))
            .Select(group => new StoredDay(group.Key.Day, Text(group.Key.Model), group.Key.PriceModel is null ? null : Text(group.Key.PriceModel), group.Sum(entry => entry.Input), group.Sum(entry => entry.CacheRead),
                group.Sum(entry => entry.CacheWrite), group.Sum(entry => entry.CacheWriteHour), group.Sum(entry => entry.Output),
                group.Key.Reported ? group.Sum(entry => entry.ReportedCostUsd ?? 0) : null, group.Key.FittedCost))
            .GroupBy(day => day.Day).OrderByDescending(day => day.Key);
        // start the day after it. A single day over the limit leaves the source with no totals rather than a part of that day's.
        var days = new List<StoredDay>();
        bool usage = snapshot.UsageAvailable;
        var usageStart = snapshot.UsageStart;
        foreach (var day in groups)
        {
            if (days.Count + day.Count() > MaxGroups)
            {
                if (days.Count == 0) usage = false;
                else usageStart = day.Key.AddDays(1);
                break;
            }
            days.AddRange(day);
        }
        if (!usage) { days = []; usageStart = null; if (metrics.Count == 0) return null; }
        var quotaAt = snapshot.IsStale && snapshot.QuotaTime is { } quotaTime ? quotaTime : now;
        return new StoredProvider(snapshot.Id, Local(snapshot.Configurations) ? [ProviderCatalog.LocalQuota] : [], usage ? now : quotaAt, Text(snapshot.Plan), metrics,
            usage, snapshot.UsageComplete, usageStart, days) { QuotaAt = quotaAt, AntigravityCli = snapshot.Id == ProviderId.Antigravity && snapshot.Source == "Antigravity CLI" };
    }

    private static ProviderSnapshot Restore(StoredProvider stored, DateTimeOffset now)
    {
        var read = stored.ReadAt;
        var shown = stored.Metrics is { Count: > 0 } ? stored.QuotaAt ?? read : read;
        var label = Label(shown, now);
        var metrics = (stored.Metrics ?? []).OfType<StoredMetric>().Where(metric => !string.IsNullOrWhiteSpace(metric.Label)
            && (metric.Percent is not { } percent || double.IsFinite(percent))).Take(MaxMetrics).Select(metric => new UsageMetric(metric.Kind == MetricKind.Text ? MetricKind.Percent : metric.Kind, Text(metric.Label))
            {
                Id = Text(metric.Id), Window = metric.Window, Percent = metric.Percent, Amount = metric.Amount, Total = metric.Total, Used = metric.Used,
                Currency = Text(metric.Currency), Unit = Text(metric.Unit), Unlimited = metric.Unlimited, ResetAt = metric.ResetAt, ExpiresAt = metric.ExpiresAt,
                AtLeast = metric.AtLeast, TotalIsTarget = metric.TotalIsTarget
            }).ToList();
        var entries = (stored.Days ?? []).OfType<StoredDay>().Where(day => day.Input >= 0 && day.CacheRead >= 0 && day.CacheWrite >= 0 && day.CacheWriteHour >= 0 && day.Output >= 0)
            .Select(day => new TokenEntry("last-seen", new DateTimeOffset(DateTime.SpecifyKind(day.Day.Date, DateTimeKind.Local)),
                Text(day.Model), day.Input, day.CacheRead, day.CacheWrite, day.CacheWriteHour, day.Output, day.Cost, day.Fitted) { PriceModel = day.PriceModel }).ToList();
        return new ProviderSnapshot(stored.Id)
        {
            Configurations = [.. stored.Configurations ?? []],
            Source = stored.AntigravityCli ? "Antigravity CLI" : "", Metrics = metrics, Quotas = [], Plan = Text(stored.Plan), Entries = entries,
            UsageAvailable = stored.UsageAvailable, UsageComplete = stored.UsageComplete, UsageStart = stored.UsageStart,
            LastSeenAt = shown, IsStale = true, LiveQuota = false, QuotaTime = stored.QuotaAt ?? read,
            StatusLabel = label, Status = Loc.S("usagelastseen.showing_the_data_read_at_new", Clock(shown, now)),
            UsageNote = stored.UsageAvailable ? Loc.S("usagelastseen.showing_the_data_read_at", Clock(read, now)) : ""
        };
    }

    public static string Clock(DateTimeOffset time, DateTimeOffset now)
        => time.LocalDateTime.ToString(time.LocalDateTime.Date == now.LocalDateTime.Date ? "HH:mm" : "MM-dd HH:mm");
}

public sealed class QuotaLevels
{
    public sealed record Rise(AppEntry Entry, UsageMetric Metric, double Used);
    private readonly Dictionary<string, int> _levels = [];
    private bool _seeded;

    public Rise? Update(AppSettings settings, IReadOnlyList<ProviderSnapshot> snapshots)
    {
        Rise? risen = null;
        bool fresh = false;
        foreach (var entry in settings.EnabledApps)
        {
            var snapshot = DashboardUsage.Quota(entry, snapshots);
            if (snapshot.IsStale || snapshot.LastSeenAt is not null || !snapshot.LiveQuota) continue;
            foreach (var quota in snapshot.Metrics)
            {
                if (quota.UsedPercent is not { } used) continue;
                fresh = true;
                var key = $"{entry.InstanceId}:{entry.ConfigurationKey}:{quota.Id}";
                int level = AppPresets.Level(used);
                bool rose = _seeded && _levels.TryGetValue(key, out var previous) && level > previous;
                _levels[key] = level;
                if (rose && level > 0 && (risen is null || used > risen.Used)) risen = new Rise(entry, quota, used);
            }
        }
        if (fresh) _seeded = true;
        return risen;
    }
}
