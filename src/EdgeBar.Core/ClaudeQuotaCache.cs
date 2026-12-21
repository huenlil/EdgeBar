using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EdgeBar.Core;

public static class ClaudeQuotaCache
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);
    public const string FileName = "claude-quota.json";
    public static readonly TimeSpan RewriteAfter = TimeSpan.FromMinutes(10);

    private sealed record Stored(string? Account, DateTimeOffset Time, string? Plan, ClaudePlanOrigin PlanFrom, ClaudeSignIn SignIn, List<Quota>? Quotas, string? Organization = null);
    private static readonly JsonSerializerOptions Options = new() { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public static string AccountHash(string account) => Hash("EdgeBar Claude account ", account);
    public static string OrganizationHash(string organization) => Hash("EdgeBar Claude organization ", organization);
    private static string Hash(string purpose, string id) => string.IsNullOrWhiteSpace(id) ? ""
        : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(purpose + id.Trim().ToLowerInvariant())))[..32];

    public static string Serialize(ClaudeQuotaSnapshot snapshot, string account, ClaudeSignIn signIn, ClaudePlanOrigin planFrom, string organization = "") =>
        JsonSerializer.Serialize(Entry(snapshot, account, signIn, planFrom, organization), Options);

    private static Stored Entry(ClaudeQuotaSnapshot snapshot, string account, ClaudeSignIn signIn, ClaudePlanOrigin planFrom, string organization) =>
        new(AccountHash(account), snapshot.Time, snapshot.Plan, planFrom, signIn, snapshot.Quotas, OrganizationHash(organization));

    private static List<Stored> Entries(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind switch
            {
                JsonValueKind.Array => doc.RootElement.Deserialize<List<Stored?>>(Options)?.OfType<Stored>().ToList() ?? [],
                JsonValueKind.Object => doc.RootElement.Deserialize<Stored>(Options) is { } single ? [single] : [],
                _ => []
            };
        }
        catch (JsonException) { return []; }
    }

    public static ClaudeQuotaSnapshot? Parse(string json, DateTimeOffset now, string account, string organization = "", bool earlierReading = false)
    {
        var expected = AccountHash(account);
        var wanted = OrganizationHash(organization);
        var entries = Entries(json);
        var stored = entries.FirstOrDefault(entry => (entry.Organization ?? "") == wanted)
            ?? (earlierReading ? entries.FirstOrDefault(entry => entry.Organization is null) : null);
        if (stored is null || expected.Length == 0 || stored.Account != expected) return null;
        if (stored.Quotas is null || stored.Time > now.AddMinutes(5) || now - stored.Time > MaxAge) return null;
        var quotas = stored.Quotas.Where(quota => quota is not null && !string.IsNullOrWhiteSpace(quota.Label)
            && double.IsFinite(quota.UsedPercent) && (quota.ResetAt is not { } reset || reset > now)).ToList();
        if (quotas.Count == 0) return null;
        var plan = stored.Plan ?? "";
        return new(stored.Time, plan, plan.Length > 0 ? ClaudeSources.Plan(stored.PlanFrom, stored.SignIn) : "", ClaudeSources.Quota(stored.SignIn), quotas);
    }

    private static readonly object Sync = new();

    public static ClaudeQuotaSnapshot? Load(string path, DateTimeOffset now, string account, string organization = "", bool earlierReading = false)
    {
        lock (Sync)
        try { return File.Exists(path) ? Parse(File.ReadAllText(path), now, account, organization, earlierReading) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public static void Save(string path, ClaudeQuotaSnapshot snapshot, string account, ClaudeSignIn signIn, ClaudePlanOrigin planFrom, string organization = "", bool primary = false)
    {
        lock (Sync)
        try
        {
            var entry = Entry(snapshot, account, signIn, planFrom, organization);
            var entries = File.Exists(path) ? Entries(File.ReadAllText(path)) : [];
            entries = [.. entries.Where(old => old.Account == entry.Account && !Replaced(old, entry.Organization ?? "", primary) && snapshot.Time - old.Time <= MaxAge), entry];
            Write(path, entries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool Replaced(Stored stored, string hash, bool primary) =>
        (stored.Organization ?? "") == hash || (primary && stored.Organization is null);

    private static void Write(string path, List<Stored> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(entries, Options));
        File.Move(temporary, path, true);
    }

    public static void Delete(string path, string? organization = null, bool primary = false)
    {
        lock (Sync)
        try
        {
            var entries = organization is null || !File.Exists(path) ? [] : Entries(File.ReadAllText(path));
            var hash = OrganizationHash(organization ?? "");
            var kept = entries.Where(entry => !Replaced(entry, hash, primary)).ToList();
            if (kept.Count == 0) File.Delete(path);
            else if (kept.Count < entries.Count) Write(path, kept);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
