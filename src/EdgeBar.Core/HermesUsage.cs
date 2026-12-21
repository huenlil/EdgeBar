using System.Globalization;

namespace EdgeBar.Core;

public static class HermesUsage
{
    public static string Root(string local, string? hermesHome)
    {
        var native = Path.IsPathFullyQualified(local) ? Path.Combine(local, "hermes") : "";
        var value = Environment.ExpandEnvironmentVariables(hermesHome?.Trim() ?? "");
        if (value.Length == 0 || !Path.IsPathFullyQualified(value)) return native;
        var home = Path.GetFullPath(value).TrimEnd(Path.DirectorySeparatorChar);
        if (native.Length > 0 && (home.Equals(native, StringComparison.OrdinalIgnoreCase) || home.StartsWith(native + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))) return native;
        var parent = Path.GetDirectoryName(home);
        return parent is not null && Path.GetFileName(parent).Equals("profiles", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(parent) is { } root ? root : home;
    }

    public static IReadOnlyList<(string Profile, string Database)> Databases(string root)
    {
        var found = new List<(string, string)>();
        if (!Path.IsPathFullyQualified(root)) return found;
        if (File.Exists(Path.Combine(root, "state.db"))) found.Add(("default", Path.Combine(root, "state.db")));
        var profiles = Path.Combine(root, "profiles");
        try
        {
            foreach (var folder in Directory.EnumerateDirectories(profiles).Order(StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(folder);
                if (name.StartsWith('.') || Path.Exists(Path.Combine(profiles, ".deleted", name))) continue;
                if (File.Exists(Path.Combine(folder, "state.db"))) found.Add((name, Path.Combine(folder, "state.db")));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return found;
    }

    private sealed record CachedProfile(List<TokenEntry> Entries, HashSet<string> Sessions, long Requests, DateTimeOffset? NextFuture);

    public static void Read(ProviderSnapshot snapshot, IDesktopSources desktop, string root, DateTimeOffset start, DateTimeOffset now)
        => Read(snapshot, desktop, root, start, now, null);

    internal static void Read(ProviderSnapshot snapshot, IDesktopSources desktop, string root, DateTimeOffset start, DateTimeOffset now, SqliteUsageCache? cache)
    {
        var databases = Databases(root);
        snapshot.UsageAvailable = databases.Count > 0;
        if (!snapshot.UsageAvailable) { snapshot.UsageNote = Loc.S("hermesusage.no_local_hermes_records_were_found"); return; }
        var since = start.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var entries = new List<TokenEntry>();
        var sessions = new HashSet<string>();
        long requests = 0; int unread = 0;
        foreach (var (profile, database) in databases)
        {
            var stamp = cache is not null ? SqliteUsageCache.ReadDbStamp(database) : null;
            var slot = "hermes:tokens:" + database;
            if (cache is not null && stamp is { } s && cache.TryGet(slot, (s, start), out CachedProfile cached)
                && (cached.NextFuture is null || now < cached.NextFuture))
            {
                entries.AddRange(cached.Entries);
                sessions.UnionWith(cached.Sessions);
                requests += cached.Requests;
                continue;
            }
            var rows = desktop.QueryDatabase(database, "SELECT session_id, model, billing_provider, billing_base_url, billing_mode, task, input_tokens, output_tokens, " +
                "cache_read_tokens, cache_write_tokens, estimated_cost_usd, actual_cost_usd, cost_status, COALESCE(last_seen, first_seen), api_call_count " +
                $"FROM session_model_usage WHERE COALESCE(last_seen, first_seen) >= {since}");
            if (rows is null) { unread++; continue; }
            var profEntries = new List<TokenEntry>();
            var profSessions = new HashSet<string>();
            long profRequests = 0;
            DateTimeOffset? nextFuture = null;
            foreach (var row in rows)
            {
                if (Parse(profile, row) is not { } entry || entry.Total == 0) continue;
                if (entry.Time > now) { if (nextFuture is null || entry.Time < nextFuture) nextFuture = entry.Time; continue; }
                if (entry.Time < start) continue;
                profEntries.Add(entry);
                profSessions.Add(profile + "\n" + row[0]);
                profRequests += row.Length > 14 && long.TryParse(row[14], NumberStyles.Integer, CultureInfo.InvariantCulture, out var calls) && calls > 0 ? calls : 0;
            }
            if (cache is not null && stamp is { } st)
                cache.Set(ProviderId.Hermes, slot, (st, start), new CachedProfile(profEntries, profSessions, profRequests, nextFuture));
            entries.AddRange(profEntries);
            sessions.UnionWith(profSessions);
            requests += profRequests;
        }
        entries.Sort((a, b) => a.Time.CompareTo(b.Time));
        snapshot.Entries = entries;
        snapshot.UsageComplete = unread == 0;
        if (unread == databases.Count) { snapshot.UsageNote = Loc.S("hermesusage.the_hermes_records_cannot_be_read"); return; }
        snapshot.UsageNote = Loc.T($"本机 Hermes {start.LocalDateTime:yyyy-MM-dd} 起 · {sessions.Count} 个会话 · {requests} 次模型请求",
            $"Local Hermes since {start.LocalDateTime:yyyy-MM-dd} · " + Loc.Count(sessions.Count, "session", "sessions") + " · " + Loc.Count((int)Math.Min(requests, int.MaxValue), "model request", "model requests"));
        if (unread > 0) snapshot.UsageNote += Loc.S("hermesusage.some_records_could_not_be_read");
    }

    public static IEnumerable<TokenEntry> Parse(string profile, IEnumerable<string?[]> rows) => rows.Select(row => Parse(profile, row)).OfType<TokenEntry>();

    public static TokenEntry? Parse(string profile, string?[] row)
    {
        if (row.Length < 14 || string.IsNullOrEmpty(row[0]) || Time(row[13]) is not { } time) return null;
        long Count(int i) => double.TryParse(row[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? (long)Math.Clamp(value, 0, 1e15) : 0;
        decimal? Cost(int i) => decimal.TryParse(row[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var amount) && amount >= 0 ? amount : null;
        decimal? cost = row[12] switch
        {
            "actual" => Cost(11) is > 0m and var actual ? actual : Cost(10),
            "estimated" => Cost(10),
            "included" => 0m,
            _ => null
        };
        var key = string.Join('\n', ["hermes:" + profile, row[0], row[1], row[2], row[3], row[4], row[5]]);
        return new TokenEntry(key, time, row[1] ?? "", Count(6), Count(8), Count(9), 0, Count(7), cost);
    }

    private static DateTimeOffset? Time(string? seconds)
    {
        if (!double.TryParse(seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value)) return null;
        try { return DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(value * 1000)).ToLocalTime(); }
        catch (ArgumentOutOfRangeException) { return null; }
    }
}
