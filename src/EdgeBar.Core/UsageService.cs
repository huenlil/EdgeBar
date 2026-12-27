using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace EdgeBar.Core;

public sealed record LocalEndpoint(int Port, string Scheme, string Token);
public interface IDesktopSources
{
    string? UserDataDirectory(string application) => null;
    ClaudeDesktopState ReadClaudeDesktop(DataLocations locations) => new(false, []);
    GrokBotSignIn ReadGrokBotDesktop(DataLocations locations) => new(false, "");
    string? ReadCursorToken(string database);
    Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation);
    Task<string?> ReadAntigravityCliAsync(CancellationToken cancellation) => Task.FromResult<string?>(null);
    async Task<AntigravityCliResult> ReadAntigravityCliResultAsync(CancellationToken cancellation)
    {
        var report = await ReadAntigravityCliAsync(cancellation).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(report) ? new(AntigravityCliStatus.Failed) : new(AntigravityCliStatus.Ok, report);
    }
    bool AntigravityUnreadable => false;
    IReadOnlyList<string?[]>? QueryDatabase(string database, string sql) => null;
    bool ReadBlobs(string database, string sql, Action<ReadOnlySpan<byte>> visit) => false;
    string? ReadMuseSession(Guid login) => null;
    void SaveMuseSession(Guid login, string session) { }
}

public sealed partial class UsageService(IDesktopSources desktop, DataLocations? locations = null, HttpClient? http = null, Func<DateTimeOffset>? clock = null, IProviderSecrets? secrets = null, Func<IReadOnlyList<WslHome>>? wsl = null, TimeSpan? wslTimeout = null, string? quotaCache = null, Func<double>? jitter = null, string? cursorPriceCache = null) : IDisposable
{
    private static string ClaudeUsageNote => Loc.S("usageservice.token_statistics_come_from_local_claude");
    private readonly HttpClient _http = http ?? new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(12) };
    private readonly HttpClient _museHttp = http ?? MuseUsage.CreateClient();
    private readonly DataLocations _locations = locations ?? DataLocations.Detect();
    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.Now);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<ProviderId, LogReader> _logs = new();
    public TimeSpan SlowProviderLog { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan Deadline { get; init; } = TimeSpan.FromSeconds(90);
    private bool _published;
    public static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(250);
    private readonly Dictionary<ProviderId, LogReader> _wslLogs = new() { [ProviderId.Claude] = new(), [ProviderId.Codex] = new() };
    private readonly System.Collections.Concurrent.ConcurrentDictionary<ProviderId, WslRead> _wslReads = [];
    private readonly object _wslGate = new();
    private (DateTimeOffset Time, IReadOnlyList<WslHome> Homes)? _wsl;
    private bool _includeWsl;
    private readonly AntigravityUsage _antigravity = new();
    private readonly SqliteUsageCache _sqliteCache = new();
    private HttpClient? _antigravityHttp;
    private volatile HashSet<int> _antigravityPorts = [];
    private readonly object _antigravityHttpGate = new();
    private readonly CancellationTokenSource _disposed = new();
    private int _isDisposed;
    private sealed record AntigravityReading(DateTimeOffset Time, List<UsageMetric> Metrics, string Plan, string PlanSource, string Source, bool FromCli, bool Restored = false);
    private sealed class AntigravityState
    {
        public AntigravityReading? Reading;
        public Task? PendingCli;
        public CancellationTokenSource? CliCancel;
        public bool CliRunning;
        public bool Unshown;
        public DateTimeOffset? LastAttempt;
        public AntigravityCliStatus? LastFailure;

    }
    private bool _backgroundCompletion;
    private readonly AntigravityState _antigravityState = new();
    private volatile bool _antigravityCli;
    public TimeSpan AntigravityCliWait { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan AntigravityCliTimeout { get; init; } = TimeSpan.FromSeconds(30);

    private readonly Dictionary<DateTime, (List<TokenEntry> Entries, DateTimeOffset ReadAt)> _cursorDays = [];
    private string _cursorAccount = "";
    private readonly CursorPrices _cursorPrices = new(cursorPriceCache);
    private readonly SemaphoreSlim _gate = new(1);
    private ClaudeQuotaSnapshot? _grokBotRetained;
    private string? _grokBotProfile;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<ProviderId, string> _quotaProfiles = new();

    private sealed class ClaudeKept
    {
        public ClaudeQuotaSnapshot? Retained;
        public string Account = "", Saved = "";
        public bool CacheRead;
        public DateTimeOffset SavedTime;
    }
    private readonly Dictionary<string, ClaudeKept> _claudeKept = new(StringComparer.OrdinalIgnoreCase);
    private ClaudeKept Kept(string organization) { lock (_claudeKept) return _claudeKept.TryGetValue(organization, out var kept) ? kept : _claudeKept[organization] = new(); }
    private ClaudeQuotaSnapshot? ClaudeRetained(string account, string organization, bool primary)
    {
        var kept = Kept(organization);
        var hash = ClaudeQuotaCache.AccountHash(account);
        if (kept.Retained is not null && hash.Length > 0 && kept.Account.Length > 0 && hash != kept.Account) { kept.Retained = null; kept.Account = hash; }
        if (kept.Retained is null && !kept.CacheRead && quotaCache is not null && hash.Length > 0)
        {
            kept.CacheRead = true;
            kept.Retained = ClaudeQuotaCache.Load(quotaCache, _clock(), account, organization, earlierReading: primary);
            kept.Account = hash;
        }
        return kept.Retained;
    }
    private void KeepOnline(ClaudeQuotaSnapshot snapshot, ClaudeCredential credential, string organization, ClaudePlanOrigin planFrom, bool primary)
    {
        var kept = Kept(organization);
        kept.Retained = snapshot; kept.Account = ClaudeQuotaCache.AccountHash(credential.Account); kept.CacheRead = true;
        if (quotaCache is null || kept.Account.Length == 0) return;
        var key = string.Join("|", kept.Account, snapshot.Plan, planFrom, credential.SignIn, string.Join(";", snapshot.Quotas));
        if (key == kept.Saved && snapshot.Time - kept.SavedTime < ClaudeQuotaCache.RewriteAfter) return;
        kept.Saved = key; kept.SavedTime = snapshot.Time;
        ClaudeQuotaCache.Save(quotaCache, snapshot, credential.Account, credential.SignIn, planFrom, organization, primary);
    }
    private void ForgetClaude(string? organization, bool signedOut = true, bool primary = false)
    {
        if (organization is null) { lock (_claudeKept) _claudeKept.Clear(); }
        else
        {
            var kept = Kept(organization);
            kept.Retained = null; kept.Account = ""; kept.Saved = "";
            kept.CacheRead = signedOut;
        }
        if (signedOut && quotaCache is not null) ClaudeQuotaCache.Delete(quotaCache, organization, primary);
    }
    private readonly Dictionary<string, RateLimitBackoff> _claudeLimits = [];
    private RateLimitBackoff ClaudeLimit(ClaudeCredential credential, DateTimeOffset now)
    {
        var token = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(credential.Token)));
        var key = string.Join("|", credential.SignIn, ClaudeQuotaCache.AccountHash(credential.Account), token);
        lock (_claudeLimits)
        {
            if (_claudeLimits.TryGetValue(key, out var limit)) return limit;
            if (_claudeLimits.Count >= 16)
                foreach (var old in _claudeLimits.Where(pair => pair.Value.RetryAt(now) is null).Select(pair => pair.Key).ToList()) _claudeLimits.Remove(old);
            return _claudeLimits[key] = new();
        }
    }
    private static string Clock(DateTimeOffset time, DateTimeOffset now) => time.LocalDateTime.ToString(time.LocalDateTime.Date == now.LocalDateTime.Date ? "HH:mm" : "MM-dd HH:mm");
    private readonly ConfiguredProviders _configured = new(secrets, http, clock);
    public Task<ProviderTestResult> TestProviderAsync(AppEntry entry, CancellationToken ct = default) => _configured.TestAsync(entry, ct);

    public async Task<List<ProviderSnapshot>> RefreshAsync(AppSettings settings, CancellationToken cancellation = default, DateTime? usageStart = null,
        Action<IReadOnlyList<ProviderSnapshot>>? progress = null, bool backgroundCompletion = false)
    {
        await _gate.WaitAsync(cancellation);
        try
        {
            _backgroundCompletion = backgroundCompletion;
            var required = settings.RequiredProviders;
            _includeWsl = settings.IncludeWsl;
            bool claudeOnline = settings.EnabledApps.Any(app => app.QuotaSource == ProviderId.Claude && app.QuotaOnline);
            bool claudeLocal = settings.EnabledApps.Any(app => app.QuotaSource == ProviderId.Claude && ProviderCatalog.ReadsLocalQuota(app));
            bool codexOnline = settings.EnabledApps.Any(app => app.QuotaSource == ProviderId.Codex && app.QuotaOnline);
            bool codexLocal = settings.EnabledApps.Any(app => app.QuotaSource == ProviderId.Codex && ProviderCatalog.ReadsLocalQuota(app));
            bool grokBotOnline = settings.EnabledApps.Any(app => app.QuotaSource == ProviderId.GrokBot && app.QuotaOnline);
            bool grokBotLocal = settings.EnabledApps.Any(app => app.QuotaSource == ProviderId.GrokBot && ProviderCatalog.ReadsLocalQuota(app));
            var antigravityCli = settings.EnabledApps.Any(app => app.QuotaSource == ProviderId.Antigravity && app.AntigravityCli);
            CancellationTokenSource? cancelAntigravityCli = null;
            lock (_antigravityState)
            {
                _antigravityCli = antigravityCli;

                if (!antigravityCli)
                {
                    cancelAntigravityCli = _antigravityState.CliCancel;
                    _antigravityState.CliCancel = null;
                    _antigravityState.CliRunning = false;
                    _antigravityState.Unshown = false;
                    if (_antigravityState.Reading is { FromCli: true }) _antigravityState.Reading = null;
                    _antigravityState.LastAttempt = null;
                    _antigravityState.LastFailure = null;
                }
            }
            try { cancelAntigravityCli?.Cancel(); } catch (ObjectDisposedException) { }
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(Deadline);
            var sources = ProviderCatalog.UsageSources.Where(required.Contains);
            if (grokBotOnline) sources = sources.Append(ProviderId.GrokBot);
            if (required.Contains(ProviderId.Muse)) sources = sources.Append(ProviderId.Muse);
            using var publisher = progress is not null && !_published ? new SnapshotPublisher(progress, ProgressInterval) : null;
            var finished = new Dictionary<string, ProviderSnapshot>();
            void Finished(string key, ProviderSnapshot snapshot)
            {
                if (publisher is null) return;
                lock (finished) { finished[key] = snapshot; publisher.Publish([.. finished.Values]); }
            }
            var tasks = sources.Select(id => FetchAsync(id, usageStart, claudeOnline, codexOnline, deadline.Token, cancellation, snapshot => Finished("source:" + id, snapshot))).ToList();
            var configured = Task.Run(async () =>
            {
                List<ProviderSnapshot> read;
                try { read = await _configured.RefreshAsync(settings.EnabledApps, deadline.Token); }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                {
                    read = [.. settings.EnabledApps.Where(app => !ProviderCatalog.IsBuiltIn(app.QuotaSource)).Select(app => new ProviderSnapshot(app.QuotaSource)
                    {
                        Configurations = [app.ConfigurationKey], Source = ProviderCatalog.Name(app.QuotaSource), UsageStart = usageStart?.Date ?? _clock().LocalDateTime.Date.AddDays(-29),
                        StatusLabel = Loc.S("scriptprovider.timed_out"), Status = Loc.S("usageservice.reading_timed_out_retrying_later")
                    })];
                }
                for (int i = 0; i < read.Count; i++) Finished("configured:" + i, read[i]);
                return read;
            });
            var locals = new List<Task<ProviderSnapshot>>();
            if (claudeLocal) locals.Add(Task.Run(() => { var local = ReadClaudeLocal(usageStart); Finished("local:claude", local); return local; }));
            if (codexLocal) locals.Add(Task.Run(() => { var local = ReadCodexLocal(usageStart); Finished("local:codex", local); return local; }));
            if (grokBotLocal) locals.Add(Task.Run(() => { var local = ReadGrokBotLocal(usageStart); Finished("local:grokbot", local); return local; }));
            await Task.WhenAll([.. tasks, configured, .. locals]);
            List<ProviderSnapshot> results = [.. tasks.Select(t => t.Result), .. configured.Result, .. locals.Select(t => t.Result)];
            _published = true;
            return results;
        }
        finally { _gate.Release(); }
    }

    private async Task<ProviderSnapshot> FetchAsync(ProviderId id, DateTime? usageStart, bool claudeOnline, bool codexOnline, CancellationToken ct, CancellationToken lifetime,
        Action<ProviderSnapshot>? finished = null)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        ProviderSnapshot result;
        try { result = await Task.Run(() => FetchCoreAsync(id, usageStart, claudeOnline, codexOnline, ct, lifetime, finished), CancellationToken.None); }
        catch (Exception ex) when (!lifetime.IsCancellationRequested)
        {
            bool timedOut = ex is OperationCanceledException;
            result = new ProviderSnapshot(id)
            {
                UsageStart = usageStart?.Date ?? _clock().LocalDateTime.Date.AddDays(-29),
                StatusLabel = timedOut ? Loc.S("scriptprovider.timed_out") : Loc.S("scriptprovider.read_failed"),
                Status = timedOut ? Loc.S("usageservice.reading_timed_out_retrying_later") : Loc.S("usageservice.the_data_cannot_be_read_right")
            };
            if (KeepsLastReading(id)) ShowLastReading(result, _clock(), retrying: true);
        }
        if (timer.Elapsed >= SlowProviderLog) System.Diagnostics.Trace.WriteLine($"EdgeBar usage: {id} took {(long)timer.Elapsed.TotalMilliseconds} ms");
        finished?.Invoke(result);
        return result;
    }

    private IReadOnlyList<WslHome> WslHomes(DateTimeOffset now)
    {
        lock (_wslGate)
        {
            if (_wsl is not { } found || now - found.Time > TimeSpan.FromMinutes(3) || now < found.Time - TimeSpan.FromSeconds(5)) _wsl = found = (now, wsl is null ? WslLocations.Discover() : wsl());
            return found.Homes;
        }
    }

    private sealed class WslRead(Task<ProviderSnapshot?> task, string localNote, bool localAvailable)
    {
        public readonly Task<ProviderSnapshot?> Task = task;
        public readonly System.Diagnostics.Stopwatch Elapsed = System.Diagnostics.Stopwatch.StartNew();
        public readonly string LocalNote = localNote;
        public readonly bool LocalAvailable = localAvailable;
        public bool TimedOut;
    }

    private WslRead StartWsl(ProviderSnapshot snapshot, DateTimeOffset now, DateTime start)
    {
        var id = snapshot.Id;
        var read = _wslReads.GetOrAdd(id, _ => new(Task.FromResult<ProviderSnapshot?>(null), "", false));
        if (!read.Task.IsCompleted) return _wslReads[id] = new(read.Task, snapshot.UsageNote, snapshot.UsageAvailable) { TimedOut = read.TimedOut };
        return _wslReads[id] = new(Task.Run(() =>
        {
            var roots = WslHomes(now).Select(home => id == ProviderId.Codex ? home.Codex : home.Claude).Where(root => root.Length > 0).ToList();
            return roots.Count == 0 ? null : _wslLogs[id].Read(id, roots, now, start, "WSL");
        }, CancellationToken.None), snapshot.UsageNote, snapshot.UsageAvailable);
    }

    private async Task MergeWslAsync(ProviderSnapshot snapshot, WslRead read, CancellationToken ct)
    {
        void Skipped() { snapshot.UsageNote += Loc.S("usageservice.reading_wsl_timed_out_this_round"); snapshot.UsageComplete = false; }
        if (read.TimedOut && !read.Task.IsCompleted) { Skipped(); return; }
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var remaining = (wslTimeout ?? TimeSpan.FromSeconds(8)) - read.Elapsed.Elapsed;
        var finished = await Task.WhenAny(read.Task, Task.Delay(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero, wait.Token));
        wait.Cancel();
        ct.ThrowIfCancellationRequested();
        if (finished != read.Task) { read.TimedOut = true; Skipped(); return; }
        ProviderSnapshot? result;
        try { result = await read.Task; }
        catch (Exception ex) when (ex is not OperationCanceledException) { snapshot.UsageComplete = false; return; }
        if (result is null) return;
        var merged = new Dictionary<string, TokenEntry>();
        foreach (var entry in snapshot.Entries.Concat(result.Entries))
            if (!merged.TryGetValue(entry.Key, out var old) || entry.Total >= old.Total) merged[entry.Key] = entry;
        snapshot.Entries = merged.Values.OrderBy(entry => entry.Time).ToList();
        snapshot.UsageAvailable |= result.UsageAvailable;
        snapshot.UsageComplete &= result.UsageComplete;
        if (!result.UsageAvailable) return;
        var tail = snapshot.UsageNote.StartsWith(read.LocalNote, StringComparison.Ordinal) ? snapshot.UsageNote[read.LocalNote.Length..] : "";
        snapshot.UsageNote = (read.LocalAvailable ? read.LocalNote + " · " : "") + result.UsageNote + tail;
    }

    private async Task<ProviderSnapshot> FetchCoreAsync(ProviderId id, DateTime? usageStart, bool claudeOnline, bool codexOnline, CancellationToken ct, CancellationToken lifetime, Action<ProviderSnapshot>? finished)
    {
        var now = _clock();
        var start = new DateTimeOffset(usageStart?.Date ?? now.LocalDateTime.Date.AddDays(-29));
        var snapshot = id is ProviderId.Claude or ProviderId.Codex or ProviderId.Pi or ProviderId.CommandCode
            ? _logs.GetOrAdd(id, _ => new()).Read(id, id switch { ProviderId.Pi => _locations.PiSessions, ProviderId.Codex => _locations.CodexHome,
                ProviderId.CommandCode => _locations.CommandCodeHome, _ => _locations.ClaudeHome },
                now, start.LocalDateTime) : new ProviderSnapshot(id) { UsageStart = start.LocalDateTime.Date };
        var claudeAccount = id == ProviderId.Claude ? ReadClaudeProfile(snapshot) : ("", "");
        var wslRead = _includeWsl && id is ProviderId.Claude or ProviderId.Codex ? StartWsl(snapshot, now, start.LocalDateTime) : null;
        if (id == ProviderId.Antigravity) _antigravity.Read(snapshot, desktop, _locations.AntigravityConversations, start, now);
        if (id == ProviderId.OpenCode) OpenCodeUsage.Read(snapshot, desktop, _locations.OpenCodeDatabase, start, now, _sqliteCache);
        if (id == ProviderId.Hermes) HermesUsage.Read(snapshot, desktop, _locations.HermesRoot, start, now, _sqliteCache);
        bool failed = false, retrying = true;
        try
        {
            switch (id)
            {
                case ProviderId.CommandCode:
                    await ReadCommandCodeAsync(snapshot, now, ct);
                    break;
                case ProviderId.Pi:
                    snapshot.UsageNote += Loc.S("usageservice.costs_recorded_by_pi_not_subscription");
                    snapshot.StatusLabel = Loc.S("usageservice.local_usage_only");
                    snapshot.Status = Loc.S("usageservice.pi_tracks_local_session_tokens_and");
                    break;
                case ProviderId.Hermes:
                    snapshot.UsageNote += Loc.S("usageservice.a_session_used_across_days_counts");
                    snapshot.StatusLabel = Loc.S("usageservice.local_usage_only");
                    snapshot.Status = Loc.S("usageservice.hermes_tracks_local_session_tokens_and");
                    break;
                case ProviderId.Codex:
                {
                    if (!codexOnline) break;
                    using var auth = ReadJson(Path.Combine(_locations.CodexHome, "auth.json"));
                    var tokens = auth?.RootElement.Get("tokens") ?? default;
                    var token = tokens.Get("access_token").Text();
                    if (token.Length == 0) { snapshot.StatusLabel = Loc.S("common.not_connected"); snapshot.Status = Loc.S("usageservice.sign_in_to_codex_first"); break; }
                    using var request = Bearer(HttpMethod.Get, "https://chatgpt.com/backend-api/wham/usage", token);
                    var account = tokens.Get("account_id").Text();
                    if (account.Length > 0) request.Headers.TryAddWithoutValidation("ChatGPT-Account-Id", account);
                    using var doc = await SendAsync(_http, request, ct);
                    var quotas = QuotaParser.Codex(doc.RootElement, now, true);
                    var personalLimit = QuotaParser.CodexPersonalLimit(doc.RootElement, now);
                    if (quotas.Count == 0 && personalLimit is null) throw new InvalidDataException();
                    snapshot.Quotas = quotas;
                    if (personalLimit is not null)
                        snapshot.Metrics = [.. quotas.Select(UsageMetric.FromQuota), personalLimit];
                    snapshot.Plan = doc.RootElement.Get("plan_type").Text();
                    snapshot.PlanSource = Loc.S("usageservice.codex_account");
                    Connected(snapshot, Loc.S("usageservice.codex_account"), now);
                    break;
                }
                case ProviderId.Claude:
                    if (claudeOnline) await ReadClaudeAsync(snapshot, claudeAccount, now, ct);
                    break;
                case ProviderId.Cursor:
                    await ReadCursorAsync(snapshot, now, start, ct);
                    break;
                case ProviderId.Antigravity:
                    await ReadAntigravityAsync(snapshot, now, start, ct, lifetime);
                    break;
                case ProviderId.GrokBot:
                    await ReadGrokBotAsync(snapshot, now, ct);
                    break;
                case ProviderId.OpenCode:
                    await ReadOpenCodeAsync(snapshot, now, ct);
                    break;
                case ProviderId.Muse:
                    await ReadMuseAsync(snapshot, now, ct);
                    break;
            }
        }
        catch (HttpRequestException ex)
        {
            failed = true; retrying = ex.StatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);
            snapshot.StatusLabel = ex.StatusCode switch
            { HttpStatusCode.Unauthorized => Loc.S("usageservice.sign_in_expired"), HttpStatusCode.Forbidden => Loc.S("scriptprovider.access_denied"), _ => Loc.S("usageservice.unavailable") };
            snapshot.Status = ex.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => Loc.S("usageservice.the_sign_in_has_expired_or"),
                HttpStatusCode.TooManyRequests => ex is RateLimitedException { RetryAt: { } at }
                    ? Loc.S("usageservice.too_many_requests_retrying_automatically", Clock(at, now))
                    : Loc.S("usageservice.too_many_requests_retrying_automatically_2"),
                _ => Loc.S("usageservice.the_account_api_is_temporarily_unavailab")
            };
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException && !lifetime.IsCancellationRequested)
        { failed = true; snapshot.StatusLabel = Loc.S("scriptprovider.timed_out"); snapshot.Status = Loc.S("usageservice.reading_timed_out_retrying_later"); }
        catch (InvalidDataException)
        { failed = true; snapshot.StatusLabel = Loc.S("scriptprovider.data_unavailable"); snapshot.Status = Loc.S("usageservice.the_data_format_has_changed_so"); }
        catch (System.Runtime.InteropServices.COMException)
        { failed = true; snapshot.StatusLabel = Loc.S("usageservice.detection_failed"); snapshot.Status = Loc.S("usageservice.detecting_the_local_service_failed_retry"); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or FormatException)
        { failed = true; snapshot.StatusLabel = Loc.S("scriptprovider.read_failed"); snapshot.Status = Loc.S("usageservice.the_data_cannot_be_read_right"); }
        if (failed && KeepsLastReading(id)) ShowLastReading(snapshot, now, retrying);
        else if (failed && id == ProviderId.Antigravity) TryShowRetainedAntigravity(snapshot, now, snapshot.StatusLabel, snapshot.Status);
        if (wslRead is not null)
        {
            if (!wslRead.Task.IsCompleted) finished?.Invoke(snapshot.Copy());
            try { await MergeWslAsync(snapshot, wslRead, ct); }
            catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
            { snapshot.UsageNote += Loc.S("usageservice.reading_wsl_timed_out_this_round"); snapshot.UsageComplete = false; }
        }
        if (!snapshot.LiveQuota && snapshot.Quotas.Count > 0) snapshot.Source = Loc.S("usageservice.local_quota_snapshot_may_be_outdated");
        return snapshot;
    }

    private (string Account, string Organization) ReadClaudeProfile(ProviderSnapshot snapshot)
    {
        try
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var profile = Path.Combine(_locations.ClaudeHome, ".claude.json");
            if (!File.Exists(profile) && Path.GetFullPath(_locations.ClaudeHome).TrimEnd(Path.DirectorySeparatorChar)
                .Equals(Path.Combine(home, ".claude"), StringComparison.OrdinalIgnoreCase)) profile = Path.Combine(home, ".claude.json");
            using var doc = ReadJson(profile);
            snapshot.Plan = PlanParser.ClaudeProfile(doc?.RootElement ?? default);
            if (snapshot.Plan.Length > 0) snapshot.PlanSource = ClaudeSources.Plan(ClaudePlanOrigin.LocalRecord, ClaudeSignIn.Code);
            var account = doc?.RootElement.Get("oauthAccount") ?? default;
            return (account.Get("accountUuid").Text(), account.Get("organizationUuid").Text());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { return ("", ""); }
    }

    private sealed record ClaudeOrganizationInfo(string Plan, string Id, string Name);

    private async Task<ClaudeOrganizationInfo> ReadClaudePlanAsync(string token, CancellationToken ct)
    {
        try
        {
            using var request = Bearer(HttpMethod.Get, "https://api.anthropic.com/api/oauth/profile", token);
            request.Headers.TryAddWithoutValidation("anthropic-beta", "oauth-2025-04-20");
            using var doc = await SendAsync(_http, request, ct);
            var organization = doc.RootElement.Get("organization");
            return new(PlanParser.ClaudeOrganization(doc.RootElement), organization.Get("uuid").Text(), organization.Get("name").Text().Trim());
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or IOException or InvalidDataException or JsonException or FormatException)
        { return new("", "", ""); }
    }

    private sealed record ClaudeUnit(ProviderSnapshot Snapshot, string Organization, string Plan, string Name, Exception? Failure, bool Attempted);

    private async Task ReadClaudeAsync(ProviderSnapshot snapshot, (string Account, string Organization) code, DateTimeOffset now, CancellationToken ct)
    {
        var pristine = snapshot.Copy();
        var attempted = new HashSet<string>(StringComparer.Ordinal);
        bool codeReadFailed = false;
        ClaudeCredential? codeCredential = null;
        try
        {
            using var auth = ReadJson(Path.Combine(_locations.ClaudeHome, ".credentials.json"));
            var oauth = auth?.RootElement.Get("claudeAiOauth") ?? default;
            var token = oauth.Get("accessToken").Text();
            var plan = PlanParser.ClaudeTier(oauth.Get("rateLimitTier").Text(), oauth.Get("subscriptionType").Text());
            if (plan.Equals("max", StringComparison.OrdinalIgnoreCase) && (snapshot.Plan is "Ultra" or "Max" || snapshot.Plan.StartsWith("Max ", StringComparison.Ordinal))) plan = snapshot.Plan;
            if (token.Length > 0) codeCredential = new(token, plan, ClaudeSignIn.Code, code.Account, code.Organization);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { codeReadFailed = true; }

        ClaudeDesktopState? desktopState = null;
        ClaudeDesktopState Desktop()
        {
            if (desktopState is not null) return desktopState;
            ct.ThrowIfCancellationRequested();
            try { return desktopState = desktop.ReadClaudeDesktop(_locations); }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or FormatException or
                ArgumentException or System.Security.Cryptography.CryptographicException or System.Runtime.InteropServices.COMException)
            { return desktopState = new(true, [], true); }
        }
        static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
        IEnumerable<ClaudeCredential> First()
        {
            if (codeCredential is not null) yield return codeCredential;
            var credentials = Desktop().Credentials;
            var same = code.Organization.Length > 0 ? credentials.Where(c => Same(c.Organization, code.Organization)).ToList() : [];
            foreach (var credential in same.Count > 0 ? same : credentials) yield return credential;
        }
        var firstKey = codeCredential is not null || code.Organization.Length > 0 ? code.Organization : Desktop().Credentials.FirstOrDefault()?.Organization ?? "";
        var units = new List<ClaudeUnit> { await ReadClaudeUnitAsync(snapshot, First(), firstKey, primary: true, attempted, now, ct) };
        var first = units[0];
        if (first.Organization.Length > 0)
        {
            var others = Desktop().Credentials.Where(c => c.Organization.Length > 0 && !Same(c.Organization, first.Organization))
                .GroupBy(c => c.Organization, StringComparer.OrdinalIgnoreCase).ToList();
            using var slots = new SemaphoreSlim(3);
            units.AddRange(await Task.WhenAll(others.Select(async group =>
            {
                await slots.WaitAsync(ct);
                try
                {
                    var part = pristine.Copy();
                    part.Plan = ""; part.PlanSource = "";
                    return await ReadClaudeUnitAsync(part, group, group.Key, primary: false, attempted, now, ct);
                }
                finally { slots.Release(); }
            })));
        }

        if (units.Count > 1) { MergeClaude(snapshot, units); return; }
        if (first.Failure is { } failure) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        if (first.Attempted) return;
        var desktopRead = Desktop();
        ForgetClaude(null, signedOut: !desktopRead.ReadFailed && !codeReadFailed);
        snapshot.StatusLabel = desktopRead.ReadFailed || codeReadFailed ? Loc.S("scriptprovider.read_failed")
            : desktopRead.Detected ? Loc.S("usageservice.waiting_for_sign_in") : Loc.S("common.not_connected");
        snapshot.Status = desktopRead.ReadFailed ? Loc.S("usageservice.the_claude_desktop_app_was_found")
            : codeReadFailed ? Loc.S("usageservice.the_claude_code_sign_in_cannot")
            : Loc.S("usageservice.sign_in_to_claude_code_or");
    }

    private async Task<ClaudeUnit> ReadClaudeUnitAsync(ProviderSnapshot snapshot, IEnumerable<ClaudeCredential> candidates, string key, bool primary,
        HashSet<string> attempted, DateTimeOffset now, CancellationToken ct)
    {
        Exception? failure = null;
        Exception? lastFailure = null;
        ClaudeCredential? login = null;
        Task<ClaudeOrganizationInfo>? loginPlan = null;
        async Task<bool> TryCredential(ClaudeCredential credential)
        {
            ct.ThrowIfCancellationRequested();
            lastFailure = null;
            bool fresh;
            lock (attempted) fresh = attempted.Add(credential.Token);
            if (string.IsNullOrWhiteSpace(credential.Token) || !fresh) return false;
            login = credential;
            var planRequest = loginPlan = ReadClaudePlanAsync(credential.Token, ct);
            var limit = ClaudeLimit(credential, now);
            try
            {
                if (limit.RetryAt(_clock()) is { } wait) throw RateLimitedException.Held(wait);
                using var request = Bearer(HttpMethod.Get, "https://api.anthropic.com/api/oauth/usage", credential.Token);
                request.Headers.TryAddWithoutValidation("anthropic-beta", "oauth-2025-04-20");
                using var doc = await SendAsync(_http, request, ct);
                limit.Reset();
                var quotas = QuotaParser.Claude(doc.RootElement);
                if (quotas.Count == 0) throw new InvalidDataException();
                snapshot.Quotas = quotas;
                var live = (await planRequest).Plan;
                ClaudePlanOrigin planFrom;
                if (live.Length > 0) { snapshot.Plan = live; planFrom = ClaudePlanOrigin.Account; }
                else
                {
                    var plan = PlanParser.ReconcileClaude(credential.Plan, snapshot.Plan);
                    planFrom = plan == credential.Plan || snapshot.PlanSource.Length == 0
                        ? plan.Length > 0 ? ClaudePlanOrigin.SignIn : ClaudePlanOrigin.None : ClaudePlanOrigin.LocalRecord;
                    snapshot.Plan = plan;
                }
                snapshot.PlanSource = ClaudeSources.Plan(planFrom, credential.SignIn);
                Connected(snapshot, ClaudeSources.Quota(credential.SignIn), now);
                snapshot.UsageNote += ClaudeUsageNote;
                KeepOnline(new(now, snapshot.Plan, snapshot.PlanSource, snapshot.Source, quotas.ToList()), credential, key, planFrom, primary);
                return true;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is
                HttpRequestException or OperationCanceledException or IOException or InvalidDataException or JsonException or FormatException)
            {
                lastFailure = ex;
                if (ex is RateLimitedException { Sent: true } limited) { var received = _clock(); limited.RetryAt = limit.Fail(received, limited.RetryAfter(received), (jitter ?? Random.Shared.NextDouble)()); }
                if (failure is null || ex is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } ||
                    failure is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }) failure = ex;
                return false;
            }
        }

        bool read = false;
        foreach (var credential in candidates)
        {
            if (read = await TryCredential(credential)) break;
            if (credential.SignIn == ClaudeSignIn.Desktop && lastFailure is not null &&
                lastFailure is not HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }) break;
        }
        var info = loginPlan is null ? new("", "", "") : await loginPlan;
        var organization = login is { Organization.Length: > 0 } ? login.Organization : info.Id.Length > 0 ? info.Id : key;
        ClaudeUnit Unit(Exception? left) => new(snapshot, organization,
            snapshot.Plan.Length > 0 ? snapshot.Plan : info.Plan.Length > 0 ? info.Plan : login?.Plan ?? "", info.Name, left, login is not null);
        if (read || failure is null) return Unit(null);
        if (failure is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }) ForgetClaude(key, primary: primary);
        else if (Freshest(now, login?.Account ?? "", key, primary) is { } local)
        {
            if (login is not null)
            {
                var plan = info.Plan.Length > 0 ? info.Plan : PlanParser.ReconcileClaude(login.Plan, snapshot.Plan);
                var source = info.Plan.Length > 0 ? ClaudeSources.Plan(ClaudePlanOrigin.Account, login.SignIn)
                    : plan == snapshot.Plan && snapshot.PlanSource.Length > 0 ? snapshot.PlanSource : ClaudeSources.Plan(ClaudePlanOrigin.SignIn, login.SignIn);
                if (plan.Length > 0) Kept(key).Retained = local = local with { Plan = plan, PlanSource = source };
            }
            Retain(snapshot, local, failure, now);
            return Unit(null);
        }
        return Unit(failure);
    }

    private static void MergeClaude(ProviderSnapshot snapshot, List<ClaudeUnit> units)
    {
        static bool Shared(string name) => name is "Team" or "Enterprise";
        var names = units.Select(unit => unit.Plan.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() is { } word
            ? char.ToUpperInvariant(word[0]) + word[1..] : unit.Name).ToList();
        for (int i = 0; i < units.Count; i++)
            if (names[i].Length == 0 || names.Count(name => name == names[i]) > 1)
                names[i] = units[i].Name.Length > 0 && units[i].Name != names[i] ? units[i].Name : (names[i].Length > 0 ? names[i] + " " : "Claude ") + (i + 1);
        var ordered = units.Select((unit, i) => (Unit: unit, Name: names[i], Plan: unit.Plan.Length > 0 ? char.ToUpperInvariant(unit.Plan[0]) + unit.Plan[1..] : names[i]))
            .OrderBy(item => Shared(item.Name) ? 1 : 0).ToList();
        var shown = ordered.Where(item => item.Unit.Snapshot.Quotas.Count > 0).ToList();
        if (shown.Count == 0)
        {
            if (units[0].Failure is { } failure) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            return;
        }
        var missing = string.Join(Loc.S("common.text_4"), ordered.Where(item => item.Unit.Snapshot.Quotas.Count == 0).Select(item => item.Name));
        var lead = units[0].Snapshot.Quotas.Count > 0 ? units[0].Snapshot : shown[0].Unit.Snapshot;
        if (lead != snapshot)
        {
            snapshot.Status = lead.Status; snapshot.StatusLabel = lead.StatusLabel; snapshot.Source = lead.Source; snapshot.PlanSource = lead.PlanSource;
            snapshot.LiveQuota = lead.LiveQuota; snapshot.QuotaTime = lead.QuotaTime; snapshot.UsageNote = lead.UsageNote;
        }
        snapshot.Quotas = [.. shown.SelectMany(item => item.Unit.Snapshot.Quotas.Select(quota => quota with { Label = item.Name + " · " + quota.Label }))];
        snapshot.Plan = string.Join(" + ", shown.Select(item => item.Plan));
        snapshot.IsStale = shown.Any(item => item.Unit.Snapshot.IsStale);
        if (missing.Length > 0) snapshot.Status += Loc.S("usageservice.cannot_be_read_right_now", missing);
    }

    private ProviderSnapshot ReadClaudeLocal(DateTime? usageStart)
    {
        var now = _clock();
        var snapshot = new ProviderSnapshot(ProviderId.Claude) { Configurations = [ProviderCatalog.LocalQuota], UsageStart = usageStart?.Date ?? now.LocalDateTime.Date.AddDays(-29) };
        ReadClaudeProfile(snapshot);
        if (ClaudeUsageHistory.Latest(_locations) is not { } sample || sample.Time > now.AddMinutes(5))
        {
            snapshot.StatusLabel = Loc.S("usageservice.no_local_record");
            snapshot.Status = Loc.S("usageservice.the_claude_desktop_app_has_not");
            return snapshot;
        }
        snapshot.Quotas = [new Quota("5 小时额度", sample.FiveHour, null, 300), new Quota("每周额度", sample.SevenDay, null, 10080)];
        snapshot.IsStale = true;
        snapshot.LiveQuota = true; snapshot.QuotaTime = now;
        snapshot.Source = Loc.S("usageservice.claude_desktop_app_local_usage_records");
        var time = sample.Time.LocalDateTime.ToString(sample.Time.LocalDateTime.Date == now.LocalDateTime.Date ? "HH:mm" : "MM-dd HH:mm");
        snapshot.StatusLabel = Loc.S("usageservice.local_record");
        snapshot.Status = Loc.S("usageservice.from_the_claude_desktop_app_latest", time);
        return snapshot;
    }

    private readonly LogReader _codexLocalLogs = new();
    private ProviderSnapshot ReadCodexLocal(DateTime? usageStart)
    {
        var now = _clock();
        var local = _codexLocalLogs.Read(ProviderId.Codex, _locations.CodexHome, now, usageStart?.Date ?? now.LocalDateTime.Date.AddDays(-29));
        local.Configurations = [ProviderCatalog.LocalQuota];
        local.Entries = [];
        if (local.Quotas.Count == 0)
        {
            local.StatusLabel = Loc.S("usageservice.no_local_record");
            local.Status = Loc.S("usageservice.codex_has_not_recorded_a_quota");
            return local;
        }
        local.IsStale = true;
        local.LiveQuota = true;
        local.Source = Loc.S("usageservice.codex_local_session_records");
        local.StatusLabel = Loc.S("usageservice.local_record");
        var time = (local.QuotaTime ?? now).LocalDateTime.ToString((local.QuotaTime ?? now).LocalDateTime.Date == now.LocalDateTime.Date ? "HH:mm" : "MM-dd HH:mm");
        local.Status = Loc.S("usageservice.from_local_codex_sessions_latest_record", time);
        return local;
    }

    private ClaudeQuotaSnapshot? Freshest(DateTimeOffset now, string account, string organization, bool primary)
    {
        var kept = ClaudeRetained(account, organization, primary);
        var sample = ClaudeUsageHistory.Latest(_locations, organization);
        if (sample is not null && sample.Time <= now.AddMinutes(5) && (kept is null || sample.Time > kept.Time))
        {
            DateTimeOffset? Reset(int minutes) => kept?.Quotas.FirstOrDefault(quota => quota.Minutes == minutes)?.ResetAt is { } reset && reset > sample.Time ? reset : null;
            var scoped = kept?.Quotas.Where(q => q.Label is not ("5 小时额度" or "每周额度")).ToList() ?? [];
            var scopedTime = scoped.Count == 0 ? null : kept!.Local ? kept.ScopedTime : kept.Time;
            kept = new(sample.Time, kept?.Plan ?? "", kept?.PlanSource ?? "", Loc.S("usageservice.claude_desktop_app_local_usage_records"),
                [new Quota("5 小时额度", sample.FiveHour, Reset(300), 300), new Quota("每周额度", sample.SevenDay, Reset(10080), 10080), .. scoped], true, scopedTime);
            Kept(organization).Retained = kept;
        }
        return kept;
    }

    private static void Retain(ProviderSnapshot snapshot, ClaudeQuotaSnapshot kept, Exception? failure, DateTimeOffset now)
    {
        snapshot.IsStale = true;
        snapshot.Quotas = kept.Quotas.ToList();
        if (kept.Plan.Length > 0) { snapshot.Plan = kept.Plan; snapshot.PlanSource = kept.PlanSource; }
        snapshot.LiveQuota = true; snapshot.QuotaTime = kept.Time; snapshot.Source = kept.Source;
        var time = Clock(kept.Time, now);
        var shown = kept.Local ? Loc.S("usageservice.showing_the_quota_the_claude_desktop", time)
            : Loc.S("usageservice.showing_the_quota_read_at", time);
        if (kept.Local && kept.ScopedTime is { } scoped && kept.Time - scoped > TimeSpan.FromMinutes(1))
        {
            var at = Clock(scoped, now);
            shown += Loc.S("usageservice.per_model_quotas_read_at", at);
        }
        snapshot.Status = failure switch
        {
            null => kept.Local ? Loc.S("usageservice.connected", shown) : Loc.S("common.connected"),
            RateLimitedException { RetryAt: { } retry } => Loc.S("usageservice.too_many_requests_retrying_automatically_3", shown, Clock(retry, now)),
            HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => Loc.S("usageservice.too_many_requests_retrying_automatically_4", shown),
            OperationCanceledException => Loc.S("usageservice.reading_timed_out_retrying_automatically", shown),
            _ => Loc.S("usageservice.the_account_api_is_temporarily_unavailab_2", shown)
        };
        snapshot.StatusLabel = failure is null ? Loc.S("common.connected") : Loc.S("usageservice_lastreadings.retrying_later");
        snapshot.UsageNote += ClaudeUsageNote;
    }

    private async Task ReadGrokBotAsync(ProviderSnapshot snapshot, DateTimeOffset now, CancellationToken ct)
    {
        GrokBotSignIn signIn;
        var folder = GrokBotFolder();
        if (!string.Equals(folder, _grokBotProfile, StringComparison.OrdinalIgnoreCase)) _grokBotRetained = null;
        _grokBotProfile = folder;
        try { signIn = desktop.ReadGrokBotDesktop(_locations with { GrokBotDirectory = folder }); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or FormatException or
            ArgumentException or System.Security.Cryptography.CryptographicException)
        { signIn = new(true, "", true); }
        Exception? failure = null;
        if (signIn.Token.Length > 0)
        {
            try
            {
                using var request = Bearer(HttpMethod.Post, GrokBotUsage.StatusUri, signIn.Token);
                request.Content = JsonBody(new { });
                using var doc = await SendAsync(_http, request, ct);
                var reading = GrokBotUsage.Status(doc.RootElement) ?? throw new InvalidDataException();
                snapshot.Quotas = reading.Quotas;
                snapshot.Plan = reading.Plan;
                snapshot.PlanSource = reading.Plan.Length > 0 ? Loc.S("usageservice.grok_bot_account") : "";
                Connected(snapshot, Loc.S("usageservice.grok_bot_account_weekly_allowance"), now);
                if (reading.UsedPercent is null) snapshot.Status += PooledNote;
                _grokBotRetained = new(now, snapshot.Plan, snapshot.PlanSource, snapshot.Source, reading.Quotas);
                return;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is
                HttpRequestException or OperationCanceledException or IOException or InvalidDataException or JsonException or FormatException)
            { failure = ex; }
            if (failure is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }) _grokBotRetained = null;
        }
        else if (!signIn.ReadFailed)
        {
            _grokBotRetained = null;
            snapshot.StatusLabel = signIn.Detected ? Loc.S("usageservice.waiting_for_sign_in") : Loc.S("common.not_connected");
            snapshot.Status = Loc.S("usageservice.sign_in_to_the_grok_bot");
            return;
        }
        if (GrokBotFreshest(now, folder) is { } kept) { RetainGrokBot(snapshot, kept, failure, now); return; }
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        snapshot.StatusLabel = Loc.S("scriptprovider.read_failed");
        snapshot.Status = Loc.S("usageservice.the_grok_bot_desktop_app_was");
    }

    private string GrokBotFolder() => desktop.UserDataDirectory("Grok Bot") ?? _locations.GrokBotDirectory ?? GrokBotUsage.Folder(_locations.Roaming);

    private static GrokBotReading? ReadGrokBotCache(DateTimeOffset now, string folder)
        => GrokBotUsage.ReadCache(folder) is { } reading && reading.ReadAt <= now.AddMinutes(5) ? reading : null;
    private static string PooledNote => Loc.S("usageservice.the_account_uses_a_pooled_enterprise");
    private static string GrokBotCacheSource => Loc.S("usageservice.grok_bot_desktop_app_local_cache_2");
    private static string GrokBotCachePlanSource => Loc.S("usageservice.grok_bot_desktop_app_local_cache");

    private ClaudeQuotaSnapshot? GrokBotFreshest(DateTimeOffset now, string folder)
    {
        var kept = _grokBotRetained;
        if (ReadGrokBotCache(now, folder) is { ReadAt: { } time } cached && (kept is null || time > kept.Time))
            _grokBotRetained = kept = new(time, cached.Plan, cached.Plan.Length > 0 ? GrokBotCachePlanSource : "", GrokBotCacheSource, cached.Quotas, true);
        return kept;
    }

    private static void RetainGrokBot(ProviderSnapshot snapshot, ClaudeQuotaSnapshot kept, Exception? failure, DateTimeOffset now)
    {
        snapshot.IsStale = true;
        snapshot.Quotas = kept.Quotas.ToList();
        if (kept.Plan.Length > 0) { snapshot.Plan = kept.Plan; snapshot.PlanSource = kept.PlanSource; }
        snapshot.LiveQuota = true; snapshot.QuotaTime = kept.Time; snapshot.Source = kept.Source;
        var time = kept.Time.LocalDateTime.ToString(kept.Time.LocalDateTime.Date == now.LocalDateTime.Date ? "HH:mm" : "MM-dd HH:mm");
        var shown = kept.Local ? Loc.S("usageservice.showing_the_allowance_the_grok_bot", time)
            : Loc.S("usageservice.showing_the_allowance_read_at", time);
        (snapshot.StatusLabel, snapshot.Status) = failure switch
        {
            null => (Loc.S("scriptprovider.read_failed"), Loc.S("usageservice.the_grok_bot_desktop_app_sign", shown)),
            HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } => (Loc.S("usageservice.sign_in_expired"),
                Loc.S("usageservice.the_grok_bot_desktop_app_sign_2", shown)),
            HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => (Loc.S("usageservice_lastreadings.retrying_later"), Loc.S("usageservice.too_many_requests_retrying_automatically_4", shown)),
            OperationCanceledException => (Loc.S("usageservice_lastreadings.retrying_later"), Loc.S("usageservice.reading_timed_out_retrying_automatically", shown)),
            InvalidDataException or JsonException or FormatException => (Loc.S("usageservice_lastreadings.retrying_later"), Loc.S("usageservice.the_data_format_has_changed", shown)),
            _ => (Loc.S("usageservice_lastreadings.retrying_later"), Loc.S("usageservice.the_account_api_is_temporarily_unavailab_2", shown))
        };
    }

    private ProviderSnapshot ReadGrokBotLocal(DateTime? usageStart)
    {
        var now = _clock();
        var snapshot = new ProviderSnapshot(ProviderId.GrokBot) { Configurations = [ProviderCatalog.LocalQuota], UsageStart = usageStart?.Date ?? now.LocalDateTime.Date.AddDays(-29) };
        if (ReadGrokBotCache(now, GrokBotFolder()) is not { ReadAt: { } readAt } reading)
        {
            snapshot.StatusLabel = Loc.S("usageservice.no_local_record");
            snapshot.Status = Loc.S("usageservice.the_grok_bot_desktop_app_has");
            return snapshot;
        }
        snapshot.Quotas = reading.Quotas;
        snapshot.Plan = reading.Plan;
        if (reading.Plan.Length > 0) snapshot.PlanSource = GrokBotCachePlanSource;
        snapshot.IsStale = true;
        snapshot.LiveQuota = true; snapshot.QuotaTime = now;
        snapshot.Source = GrokBotCacheSource;
        var time = readAt.LocalDateTime.ToString(readAt.LocalDateTime.Date == now.LocalDateTime.Date ? "HH:mm" : "MM-dd HH:mm");
        snapshot.StatusLabel = Loc.S("usageservice.local_record");
        snapshot.Status = reading.UsedPercent is null ? Loc.S("usageservice.from_the_grok_bot_desktop_app", time) + PooledNote
            : Loc.S("usageservice.from_the_grok_bot_desktop_app_2", time);
        return snapshot;
    }

    private async Task ReadCursorAsync(ProviderSnapshot snapshot, DateTimeOffset now, DateTimeOffset start, CancellationToken ct)
    {
        var folder = desktop.UserDataDirectory("Cursor") ?? (_locations.EditorAppData is { } root ? Path.Combine(root, "Cursor") : null);
        var token = desktop.ReadCursorToken(folder is null ? _locations.CursorDatabase : Path.Combine(folder, "User", "globalStorage", "state.vscdb"));
        snapshot.UsageNote = Loc.S("usageservice.cursor_token_details_come_from_the_2");
        if (string.IsNullOrWhiteSpace(token))
        { snapshot.StatusLabel = Loc.S("common.not_connected"); snapshot.Status = Loc.S("usageservice.open_cursor_and_make_sure_you"); return; }
        bool unified = false;
        Quota? grokBot = null;
        try
        {
            using var request = Bearer(HttpMethod.Post, GrokBotUsage.StatusUri, token);
            request.Content = JsonBody(new { });
            using var doc = await SendAsync(_http, request, ct);
            unified = doc.RootElement.Get("isUnified").ValueKind == JsonValueKind.True;
            grokBot = QuotaParser.SandUsage(doc.RootElement);
            if (unified) snapshot.Plan = doc.RootElement.Get("cursorPlanName").Text().Trim();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidDataException or TaskCanceledException && !ct.IsCancellationRequested) { }
        try
        {
            using var request = Bearer(HttpMethod.Post, "https://api2.cursor.sh/aiserver.v1.DashboardService/GetCurrentPeriodUsage", token);
            request.Content = JsonBody(new { });
            using var doc = await SendAsync(_http, request, ct);
            snapshot.Quotas = QuotaParser.Cursor(doc.RootElement, unified);
            if (!unified) snapshot.Plan = PlanParser.Cursor(doc.RootElement);
        }
        catch (HttpRequestException) {  }
        if (unified && snapshot.Quotas.Count == 0 && grokBot is not null) snapshot.Quotas = [grokBot with { Label = "每周额度", Minutes = 10080 }];
        if (snapshot.Quotas.Count == 0 || snapshot.Plan.Length == 0)
        {
            try
            {
                var subject = CursorAccount(token);
                if (subject.Length == 0) throw new InvalidDataException();
                using var request = new HttpRequestMessage(HttpMethod.Get, "https://cursor.com/api/usage-summary");
                request.Headers.TryAddWithoutValidation("Cookie", CursorSession(subject, token));
                using var doc = await SendAsync(_http, request, ct);
                if (snapshot.Quotas.Count == 0 && !unified) snapshot.Quotas = QuotaParser.Cursor(doc.RootElement);
                snapshot.Plan = PlanParser.Cursor(doc.RootElement);
            }
            catch (Exception ex) when (snapshot.Quotas.Count > 0 && !ct.IsCancellationRequested &&
                ex is HttpRequestException or JsonException or InvalidDataException or FormatException or TaskCanceledException) { }
        }
        if (snapshot.Plan.Length > 0) snapshot.PlanSource = Loc.S("usageservice.cursor_account");
        if (snapshot.Quotas.Count == 0) throw new InvalidDataException();
        if (!unified && grokBot is not null) snapshot.Quotas.Add(grokBot);
        if (unified) snapshot.UsageNote = Loc.S("usageservice.cursor_token_details_come_from_the");
        Connected(snapshot, unified ? Loc.S("usageservice.cursor_account_weekly_allowance") : Loc.S("usageservice.cursor_current_billing_period"), now);
        (DateTimeOffset Start, long Cents)? spend = null;
        if (unified)
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "https://cursor.com/api/dashboard/v2/usage-status?scope=user");
                request.Headers.TryAddWithoutValidation("Cookie", CursorSession(CursorAccount(token), token));
                using var doc = await SendAsync(_http, request, ct);
                var weekly = doc.RootElement.Get("weeklyIncludedUsage");
                if (weekly.Get("usedCents").Number() is { } cents && cents >= 0 && weekly.Get("periodStart").Date() is { } begin) spend = (begin, (long)Math.Round(cents));
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidDataException or TaskCanceledException && !ct.IsCancellationRequested) { }
        await ReadCursorEvents(snapshot, token, unified, spend, now, start, ct);
    }

    private async Task ReadCursorEvents(ProviderSnapshot snapshot, string token, bool unified, (DateTimeOffset Start, long Cents)? spend, DateTimeOffset now, DateTimeOffset start, CancellationToken ct)
    {
        var account = CursorAccount(token);
        if (account.Length > 0 && unified) account += " unified";
        if (account.Length == 0 || account != _cursorAccount) { _cursorDays.Clear(); _cursorAccount = account; }
        DateTime shown = start.LocalDateTime.Date, first = shown, last = now.LocalDateTime.Date;
        if (unified)
        {
            _cursorPrices.Use(CursorAccount(token));
            if (spend is { } reading) _cursorPrices.Add(reading.Start, reading.Cents, now);
            foreach (var sample in _cursorPrices.Samples.Where(sample => !sample.Checked))
                if (sample.PeriodStart.LocalDateTime.Date < first) first = sample.PeriodStart.LocalDateTime.Date;
        }
        foreach (var day in _cursorDays.Keys.Where(day => day < first || day > last).ToList()) _cursorDays.Remove(day);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(20));
        bool Settled(DateTime day) => _cursorDays.TryGetValue(day, out var kept) && kept.ReadAt >= new DateTimeOffset(day.AddDays(1)).AddHours(1);
        try
        {
            for (var day = last; day >= first; day = day.AddDays(-1))
            {
                if (Settled(day)) continue;
                if (!unified) { _cursorDays[day] = (await ReadCursorDay(token, new DateTimeOffset(day), new DateTimeOffset(day.AddDays(1)), budget.Token), now); continue; }
                var newest = day;
                while (day > first && !Settled(day.AddDays(-1))) day = day.AddDays(-1);
                await ReadCursorBillingDays(token, day, newest, now, budget.Token);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or InvalidDataException ||
            ex is OperationCanceledException && !ct.IsCancellationRequested) { }
        Dictionary<string, decimal>? costs = null;
        if (unified)
        {
            bool Covered(DateTimeOffset from, DateTimeOffset to)
            {
                for (var day = from.LocalDateTime.Date; day <= to.LocalDateTime.Date; day = day.AddDays(1))
                {
                    var settled = new DateTimeOffset(day.AddDays(1)).AddHours(1);
                    var needed = to + CursorPrices.RecordsLate < settled ? to + CursorPrices.RecordsLate : settled;
                    if (!_cursorDays.TryGetValue(day, out var read) || read.ReadAt < needed) return false;
                }
                return true;
            }
            var included = _cursorDays.Values.SelectMany(read => read.Entries).Where(entry => entry.ReportedCostUsd is null).ToList();
            _cursorPrices.Update(included, Covered, now);
            _cursorPrices.Save();
            costs = _cursorPrices.Costs(included);
            snapshot.WeeklyShares = true;
            snapshot.WeeklyPrices = _cursorPrices.Prices;
        }
        int days = (int)(last - shown).TotalDays + 1, missing = Enumerable.Range(0, days).Count(i => !_cursorDays.ContainsKey(shown.AddDays(i)));
        if (missing == days)
        { snapshot.UsageAvailable = false; snapshot.UsageNote = Loc.S("usageservice.the_quota_was_read_but_the"); return; }
        snapshot.Entries = _cursorDays.Values.SelectMany(read => read.Entries).Where(entry => entry.Time >= start && entry.Time <= now).OrderBy(entry => entry.Time)
            .Select(entry => costs is not null && entry.ReportedCostUsd is null && costs.TryGetValue(entry.Key, out var cost) ? entry with { ReportedCostUsd = cost, FittedCost = true } : entry).ToList();
        if (unified) snapshot.UsageNote += Loc.S("usageservice.costs_share_out_the_weekly_amount");
        snapshot.UsageAvailable = true;
        snapshot.UsageComplete = missing == 0;
        if (missing > 0) snapshot.UsageNote += Loc.T($"其中 {missing} 天的明细尚未读取，将在之后的刷新中补全。", " " + Loc.Count(missing, "day", "days") + " not read yet; later refreshes fill them in.");
    }

    private async Task<List<TokenEntry>> ReadCursorDay(string token, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var entries = new Dictionary<string, TokenEntry>();
        long rowsRead = 0;
        for (int page = 1; page <= 100; page++)
        {
            using var request = Bearer(HttpMethod.Post, "https://api2.cursor.sh/aiserver.v1.DashboardService/GetFilteredUsageEvents", token);
            request.Headers.TryAddWithoutValidation("Connect-Protocol-Version", "1");
            request.Content = JsonBody(new { startDate = from.ToUnixTimeMilliseconds().ToString(), endDate = (to.ToUnixTimeMilliseconds() - 1).ToString(), page, pageSize = 1000 });
            using var response = await SendAsync(_http, request, ct);
            var events = response.RootElement.Get("usageEventsDisplay");
            if (events.ValueKind is not (JsonValueKind.Array or JsonValueKind.Undefined)) throw new InvalidDataException();
            int rows = events.ValueKind == JsonValueKind.Array ? events.GetArrayLength() : 0;
            if (rows > 0)
                foreach (var item in events.EnumerateArray())
                    if (ParseCursorEvent(item) is { } entry && entry.Time >= from && entry.Time < to) entries.TryAdd(entry.Key, entry);
            rowsRead += rows;
            var total = response.RootElement.Get("totalUsageEventsCount").Number();
            if (rows == 0 || (total is { } expected && rowsRead >= expected) || (total is null && rows < 1000)) return entries.Values.ToList();
        }
        throw new InvalidDataException();
    }

    private async Task ReadCursorBillingDays(string token, DateTime oldest, DateTime newest, DateTimeOffset now, CancellationToken ct)
    {
        DateTimeOffset from = new(oldest), to = new(newest.AddDays(1));
        var found = new Dictionary<DateTime, Dictionary<string, TokenEntry>>();
        DateTimeOffset? earliest = null;
        var pending = newest;
        var next = "";
        for (int page = 1; page <= 100; page++)
        {
            using var response = await ReadCursorBillingPage(token, from, to, next, ct);
            bool ordered = true;
            foreach (var item in response.RootElement.Get("data").EnumerateArray())
            {
                if (item.Get("eventTime").Date() is { } time) { if (time > earliest) ordered = false; earliest = time; }
                if (ParseCursorBillingItem(item) is { } entry && entry.Time >= from && entry.Time < to)
                {
                    var day = entry.Time.LocalDateTime.Date;
                    if (!found.TryGetValue(day, out var entries)) found[day] = entries = [];
                    entries.TryAdd(entry.Key, entry);
                }
            }
            var pagination = response.RootElement.Get("pagination");
            bool more = pagination.Get("hasMore").ValueKind == JsonValueKind.True;
            if (more && !ordered)
            {
                for (; pending >= oldest; pending = pending.AddDays(-1))
                    _cursorDays[pending] = (await ReadCursorBillingDay(token, new DateTimeOffset(pending), new DateTimeOffset(pending.AddDays(1)), ct), now);
                return;
            }
            var complete = !more ? oldest : earliest is { } reached ? reached.LocalDateTime.Date.AddDays(1) : DateTime.MaxValue;
            for (; pending >= oldest && pending >= complete; pending = pending.AddDays(-1))
                _cursorDays[pending] = (found.TryGetValue(pending, out var entries) ? [.. entries.Values] : [], now);
            if (!more) return;
            next = pagination.Get("nextCursor").Text();
            if (next.Length == 0) throw new InvalidDataException();
        }
        throw new InvalidDataException();
    }

    private async Task<List<TokenEntry>> ReadCursorBillingDay(string token, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var entries = new Dictionary<string, TokenEntry>();
        var next = "";
        for (int page = 1; page <= 100; page++)
        {
            using var response = await ReadCursorBillingPage(token, from, to, next, ct);
            foreach (var item in response.RootElement.Get("data").EnumerateArray())
                if (ParseCursorBillingItem(item) is { } entry && entry.Time >= from && entry.Time < to) entries.TryAdd(entry.Key, entry);
            var pagination = response.RootElement.Get("pagination");
            if (pagination.Get("hasMore").ValueKind != JsonValueKind.True) return entries.Values.ToList();
            next = pagination.Get("nextCursor").Text();
            if (next.Length == 0) throw new InvalidDataException();
        }
        throw new InvalidDataException();
    }

    private async Task<JsonDocument> ReadCursorBillingPage(string token, DateTimeOffset from, DateTimeOffset to, string next, CancellationToken ct)
    {
        var subject = CursorAccount(token);
        if (subject.Length == 0) throw new InvalidDataException();
        static string Time(DateTimeOffset time) => Uri.EscapeDataString(time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture));
        var uri = $"https://cursor.com/api/dashboard/v2/query-billing-items?scope=user&startTime={Time(from)}&endTime={Time(to)}&pageSize=500";
        if (next.Length > 0) uri += "&cursor=" + Uri.EscapeDataString(next);
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("Cookie", CursorSession(subject, token));
        var response = await SendAsync(_http, request, ct);
        if (response.RootElement.Get("data").ValueKind != JsonValueKind.Array) { response.Dispose(); throw new InvalidDataException(); }
        return response;
    }

    private static string CursorSession(string subject, string token) => "WorkosCursorSessionToken=" + Uri.EscapeDataString(subject + "::" + token);

    private static string CursorAccount(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2) return "";
        var payload = parts[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight((payload.Length + 3) / 4 * 4, '=');
        try { using var jwt = JsonDocument.Parse(Convert.FromBase64String(payload)); return jwt.RootElement.Get("sub").Text(); }
        catch (Exception ex) when (ex is FormatException or JsonException) { return ""; }
    }

    public static TokenEntry? ParseCursorEvent(JsonElement item)
    {
        var usage = item.Get("tokenUsage");
        if (usage.ValueKind != JsonValueKind.Object || item.Get("timestamp").Date() is not { } time) return null;
        var model = item.Get("model").Text();
        var identity = item.Get("usageEventId").Text();
        if (identity.Length == 0) identity = item.Get("id").Text();
        if (identity.Length == 0) identity = time.ToString("O") + ":" + model + ":" + item.Get("conversationId").Text() + ":" + usage.GetRawText();
        decimal? cost = usage.Get("totalCents").Number() is { } cents && cents >= 0 ? (decimal)cents / 100m : null;
        return new("cursor:" + identity, time, model, usage.Get("inputTokens").Count(), usage.Get("cacheReadTokens").Count(),
            usage.Get("cacheWriteTokens").Count(), 0, usage.Get("outputTokens").Count(), cost);
    }

    public static TokenEntry? ParseCursorBillingItem(JsonElement item)
    {
        if (item.Get("chargeCategory").Text() != "usage" || item.Get("eventTime").Date() is not { } time) return null;
        var identity = item.Get("billingItemId").Text();
        var product = item.Get("product").Text();
        var model = item.Get("displayExtras").Get("model").Text();
        if (model.Length == 0) model = string.Join(' ', product.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(word => word == "api" ? "API" : char.ToUpperInvariant(word[0]) + word[1..]));
        long input = 0, cacheRead = 0, cacheWrite = 0, output = 0;
        var usage = item.Get("usage");
        if (usage.ValueKind == JsonValueKind.Object)
            foreach (var meter in usage.EnumerateObject())
            {
                if (!meter.Name.EndsWith("-tokens", StringComparison.Ordinal)) continue;
                var count = meter.Value.Count();
                if (meter.Name.StartsWith("cached-", StringComparison.Ordinal)) cacheRead += count;
                else if (meter.Name.StartsWith("cache-write", StringComparison.Ordinal)) cacheWrite += count;
                else if (meter.Name.StartsWith("completion", StringComparison.Ordinal) || meter.Name.StartsWith("reasoning", StringComparison.Ordinal)) output += count;
                else input += count;
            }
        if (identity.Length == 0) identity = time.ToString("O") + ":" + product + ":" + usage.GetRawText();
        decimal? cost = item.Get("usageType").Text() != "included" && item.Get("pricing").Get("contracted").Number() is { } usd && usd >= 0 ? (decimal)usd : null;
        return new("cursor:" + identity, time, model.Length > 0 ? model : "Cursor", input, cacheRead, cacheWrite, 0, output, cost);
    }

    private static bool ShowAntigravityReading(ProviderSnapshot snapshot, AntigravityReading reading, DateTimeOffset now,
        bool stale, string? statusLabel = null, string? reason = null)
    {
        if (stale && !Recent(reading.Time, now)) return false;
        var metrics = reading.Metrics.Where(m => StillHolds(m, now)).ToList();
        if (metrics.Count == 0) return false;
        snapshot.Quotas = [.. metrics.Where(m => m.Kind == MetricKind.Percent && m.Percent is not null)
            .Select(m => new Quota(m.Label, m.Percent!.Value, m.ResetAt, m.Window))];
        snapshot.Metrics = metrics;
        snapshot.Plan = reading.Plan;
        snapshot.PlanSource = reading.PlanSource;
        Connected(snapshot, reading.Source, reading.Time);
        if (stale)
        {
            snapshot.IsStale = true;
            snapshot.StatusLabel = statusLabel ?? Loc.S("usageservice.last_reading");
            var time = Clock(reading.Time, now);
            var prefix = (reason ?? "").TrimEnd('。', '.', ' ');
            snapshot.Status = prefix.Length > 0
                ? Loc.S("usageservice.showing_quota_read_at_2", prefix, time)
                : Loc.S("usageservice.showing_quota_read_at", time);
        }
        return true;
    }

    private bool TryShowRetainedAntigravity(ProviderSnapshot snapshot, DateTimeOffset now, string statusLabel, string reason)
    {
        AntigravityReading? reading;
        lock (_antigravityState) reading = _antigravityState.Reading;
        return reading is not null && ShowAntigravityReading(snapshot, reading, now, stale: true, statusLabel, reason);
    }

    private static (string Label, string Reason) AntigravityCliFailureText(AntigravityCliStatus? failure) => failure switch
    {
        AntigravityCliStatus.AuthRequired => (
            Loc.S("usageservice.sign_in_required"),
            Loc.S("usageservice.antigravity_cli_needs_sign_in_sign")),
        AntigravityCliStatus.TimedOut => (
            Loc.S("scriptprovider.timed_out"),
            Loc.S("usageservice.antigravity_cli_timed_out_retrying_later")),
        AntigravityCliStatus.NetworkUnavailable => (
            Loc.S("usageservice.network_unavailable"),
            Loc.S("usageservice.antigravity_cli_could_not_reach_the")),
        AntigravityCliStatus.NotInstalled => (
            Loc.S("usageservice.cli_not_installed"),
            Loc.S("usageservice.no_local_service_of_the_antigravity")),
        _ => (
            Loc.S("usageservice.service_not_ready"),
            Loc.S("usageservice.no_local_service_of_the_antigravity_2"))
    };

    private void CleanupAntigravityCliCancel(CancellationTokenSource cliCts)
    {
        lock (_antigravityState)
        {
            if (ReferenceEquals(_antigravityState.CliCancel, cliCts))
            {
                _antigravityState.CliCancel = null;
                _antigravityState.CliRunning = false;
                _antigravityState.Unshown = false;
            }
        }
        cliCts.Dispose();
    }

    private HttpClient AntigravityClient()
    {
        if (_antigravityHttp is { } existing) return existing;
        lock (_antigravityHttpGate)
        {
            return _antigravityHttp ??= new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false, UseProxy = false,
                ServerCertificateCustomValidationCallback = (request, _, _, _) =>
                    request.RequestUri?.Host == "127.0.0.1" && _antigravityPorts.Contains(request.RequestUri.Port)
            }) { Timeout = TimeSpan.FromSeconds(3) };
        }
    }

    private async Task ReadAntigravityAsync(ProviderSnapshot snapshot, DateTimeOffset now, DateTimeOffset start, CancellationToken ct, CancellationToken lifetime)
    {
        var endpoints = await desktop.FindAntigravityAsync(ct);
        if (endpoints.Count > 0)
        {
            var ports = new HashSet<int>();
            foreach (var ep in endpoints) ports.Add(ep.Port);
            _antigravityPorts = ports;
        }
        var local = endpoints.Count > 0 ? AntigravityClient() : null;
        foreach (var endpoint in endpoints)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var status = await LocalCall(local!, endpoint, "GetUserStatus", new { }, ct);
                var plan = PlanParser.Antigravity(status.RootElement);
                var planSource = plan.Length > 0 ? Loc.S("usageservice_lastreadings.antigravity_local_account_service") : "";
                var quotas = QuotaParser.Antigravity(status.RootElement);
                try
                {
                    using var summary = await LocalCall(local!, endpoint, "RetrieveUserQuotaSummary", new { }, ct);
                    var authoritative = QuotaParser.Antigravity(summary.RootElement);
                    if (authoritative.Count > 0) quotas = authoritative;
                }
                catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException) { }
                if (quotas.Count == 0) continue;
                snapshot.Plan = plan;
                snapshot.PlanSource = planSource;
                snapshot.Quotas = quotas;
                Connected(snapshot, Loc.S("usageservice.antigravity_local_service"), now);
                var metrics = snapshot.Metrics.ToList();
                CancellationTokenSource? running;
                lock (_antigravityState)
                {
                    running = _antigravityState.CliCancel;
                    _antigravityState.CliCancel = null;
                    _antigravityState.CliRunning = false;
                    _antigravityState.Unshown = false;
                    _antigravityState.Reading = new(now, metrics, plan, planSource, snapshot.Source, FromCli: false);
                    _antigravityState.LastFailure = null;
                }
                try { running?.Cancel(); } catch (ObjectDisposedException) { }
                return;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException) { }
        }
        ct.ThrowIfCancellationRequested();

        if (endpoints.Count > 0)
        {
            var label = Loc.S("usageservice.service_unavailable");
            var reason = Loc.S("usageservice.antigravity_was_found_but_its_local");
            if (!TryShowRetainedAntigravity(snapshot, now, label, reason))
            { snapshot.StatusLabel = label; snapshot.Status = reason; }
            return;
        }

        if (_antigravityCli && await ReadAntigravityCliAsync(snapshot, now, ct, lifetime)) return;

        if (desktop.AntigravityUnreadable)
        {
            var label = Loc.S("usageservice.cannot_read");
            var reason = Loc.S("usageservice.antigravity_runs_as_administrator_so_edg");
            if (!TryShowRetainedAntigravity(snapshot, now, label, reason))
            { snapshot.StatusLabel = label; snapshot.Status = reason; }
            return;
        }

        var missing = Loc.S("usageservice.the_local_usage_service_of_the");
        if (!TryShowRetainedAntigravity(snapshot, now, Loc.S("usageservice.last_reading"), missing))
        { snapshot.StatusLabel = Loc.S("usageservice.service_not_ready"); snapshot.Status = missing; }
    }

    private async Task<bool> ReadAntigravityCliAsync(ProviderSnapshot snapshot, DateTimeOffset now, CancellationToken ct, CancellationToken lifetime)
    {
        var attemptTime = _clock();
        Task? pending = null;
        lock (_antigravityState)
        {
            if (_antigravityState.CliRunning && _antigravityState.PendingCli is { IsCompleted: false } running)
            {
                pending = running;
            }
            else
            {
                if (!_backgroundCompletion)
                {
                    _antigravityState.LastAttempt = attemptTime;
                    _antigravityState.CliRunning = true;
                    _antigravityState.Unshown = false;
                    var cliCts = CancellationTokenSource.CreateLinkedTokenSource(lifetime, _disposed.Token);
                    cliCts.CancelAfter(AntigravityCliTimeout);
                    _antigravityState.CliCancel = cliCts;
                    pending = _antigravityState.PendingCli = Task.Run(
                        () => RunAntigravityCliInBackgroundAsync(attemptTime, lifetime, cliCts), CancellationToken.None);
                }
            }
        }

        if (pending is not null && !pending.IsCompleted)
        {
            try { await pending.WaitAsync(AntigravityCliWait, ct); }
            catch (TimeoutException) { }
            catch (OperationCanceledException) when (!lifetime.IsCancellationRequested) { }
        }
        lifetime.ThrowIfCancellationRequested();

        bool inFlight;
        AntigravityReading? reading;
        AntigravityCliStatus? failure;
        DateTimeOffset? lastAttempt;
        lock (_antigravityState)
        {
            inFlight = _antigravityState.CliRunning;
            if (inFlight) _antigravityState.Unshown = true;
            reading = _antigravityState.Reading;
            failure = _antigravityState.LastFailure;
            lastAttempt = _antigravityState.LastAttempt;
        }

        if (inFlight)
        {
            var reason = Loc.S("usageservice.refreshing_quota_via_antigravity_cli");
            if (reading is not null && ShowAntigravityReading(snapshot, reading, now, stale: true, Loc.S("usageservice.last_reading"), reason))
                return true;
            snapshot.StatusLabel = Loc.S("usage.waiting_for_update");
            snapshot.Status = Loc.S("usageservice.reading_quota_via_antigravity_cli");
            return true;
        }

        now = _clock();
        if (reading is { FromCli: true, Restored: false } && failure is null && lastAttempt == reading.Time && Recent(reading.Time, now))
        {
            if (ShowAntigravityReading(snapshot, reading, now, stale: false)) return true;
        }

        var (failLabel, failReason) = AntigravityCliFailureText(failure);
        var retainedLabel = failure is AntigravityCliStatus.AuthRequired or AntigravityCliStatus.TimedOut or AntigravityCliStatus.NetworkUnavailable
            ? failLabel : Loc.S("usageservice.last_reading");
        if (reading is not null && ShowAntigravityReading(snapshot, reading, now, stale: true, retainedLabel, failReason))
            return true;

        if (desktop.AntigravityUnreadable && failure is null or AntigravityCliStatus.NotInstalled or AntigravityCliStatus.Failed)
            return false;

        snapshot.StatusLabel = failLabel;
        snapshot.Status = failReason;
        return true;
    }

    private async Task RunAntigravityCliInBackgroundAsync(DateTimeOffset attemptTime, CancellationToken lifetime, CancellationTokenSource cliCts)
    {
        AntigravityCliResult result;
        try
        {
            bool first;
            lock (_antigravityState)
            {
                if (!ReferenceEquals(_antigravityState.CliCancel, cliCts) || cliCts.IsCancellationRequested) return;
                first = _antigravityState.Reading is null || _antigravityState.Reading.Restored;
            }
            try
            {
                result = await desktop.ReadAntigravityCliResultAsync(cliCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!lifetime.IsCancellationRequested && Volatile.Read(ref _isDisposed) == 0)
            {
                bool stillWanted;
                lock (_antigravityState) stillWanted = _antigravityCli && ReferenceEquals(_antigravityState.CliCancel, cliCts);
                if (!stillWanted) return;
                result = new(AntigravityCliStatus.TimedOut);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException or AggregateException or HttpRequestException)
            {
                result = new(AntigravityCliStatus.Failed);
            }

            bool notify = false, succeeded = false;
            lock (_antigravityState)
            {
                if (!ReferenceEquals(_antigravityState.CliCancel, cliCts)) return;
                _antigravityState.CliCancel = null;
                _antigravityState.CliRunning = false;
                if (!_antigravityCli || Volatile.Read(ref _isDisposed) != 0)
                {
                    _antigravityState.Unshown = false;
                    return;
                }
                var quotas = result.Status == AntigravityCliStatus.Ok ? QuotaParser.AntigravityCli(result.Report) : [];
                if (quotas.Count > 0)
                {
                    var metrics = quotas.Select(UsageMetric.FromQuota).ToList();
                    _antigravityState.Reading = new(attemptTime, metrics, "", "", "Antigravity CLI", FromCli: true);
                    _antigravityState.LastFailure = null;
                    succeeded = true;
                }
                else
                {
                    var status = result.Status == AntigravityCliStatus.Ok ? AntigravityCliStatus.Failed : result.Status;
                    _antigravityState.LastFailure = status;

                }
                notify = _antigravityState.Unshown;
                _antigravityState.Unshown = false;
            }
            if (notify) BackgroundReadFinished?.Invoke(first && succeeded);
        }
        finally
        {
            CleanupAntigravityCliCancel(cliCts);
        }
    }

    private async Task ReadCommandCodeAsync(ProviderSnapshot snapshot, DateTimeOffset now, CancellationToken ct)
    {
        if (snapshot.UsageAvailable) snapshot.UsageNote += Loc.S("usageservice.costs_recorded_by_command_code_at");
        snapshot.ListedPrices = CommandCodeUsage.ReadPrices(_locations.CommandCodeHome) is { Count: > 0 } listed ? listed : null;
        var key = CommandCodeUsage.ReadKey(_locations.CommandCodeHome);
        if (key is null) { snapshot.StatusLabel = Loc.S("common.not_connected"); snapshot.Status = Loc.S("usageservice.sign_in_to_command_code_first"); return; }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(TimeSpan.FromSeconds(20));
        async Task<(int Status, string Body)> Get(string path)
        {
            using var request = Bearer(HttpMethod.Get, CommandCodeUsage.Api + path, key);
            using var response = await _http.SendAsync(request, deadline.Token);
            if (response.StatusCode == HttpStatusCode.TooManyRequests) throw RateLimitedException.From(response);
            return ((int)response.StatusCode, await response.Content.ReadAsStringAsync(deadline.Token));
        }
        CommandCodeUsage.Reading reading;
        try { reading = await CommandCodeUsage.ReadAsync(Get); }
        catch (CommandCodeUsage.RejectedException)
        {
            snapshot.StatusLabel = Loc.S("usageservice.sign_in_expired");
            snapshot.Status = Loc.S("usageservice.command_code_refused_the_sign_in");
            return;
        }
        snapshot.Metrics = reading.Metrics;
        snapshot.Plan = reading.Plan;
        snapshot.PlanSource = Loc.S("usageservice.command_code_account");
        snapshot.Scope = "account";
        Connected(snapshot, Loc.S("usageservice.command_code_account"), now);
        if (reading.Warnings.Count > 0) snapshot.Status = string.Join(Loc.S("common.text_8"), reading.Warnings);
    }

    private async Task ReadOpenCodeAsync(ProviderSnapshot snapshot, DateTimeOffset now, CancellationToken ct)
    {
        var credential = OpenCodeUsage.ReadCredential(desktop, _locations.OpenCodeDatabase, _locations.OpenCodeData, _sqliteCache);
        if (credential is null)
        {
            snapshot.StatusLabel = Loc.S("common.not_connected");
            snapshot.Status = Loc.S("usageservice.sign_in_to_opencode_console_in");
            return;
        }
        if (credential.Expired(now))
        {
            snapshot.StatusLabel = Loc.S("usageservice.sign_in_expired_2");
            snapshot.Status = Loc.S("usageservice.the_opencode_sign_in_has_expired");
            return;
        }
        if (OpenCodeUsage.UsageAddress(credential.Server) is not { } address) throw new InvalidDataException();
        snapshot.Scope = "account";
        using var request = Bearer(HttpMethod.Get, address.AbsoluteUri, credential.Token);
        if (credential.Workspace.Length > 0) request.Headers.TryAddWithoutValidation("x-opencode-org-id", credential.Workspace);
        using var response = await _http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            if ((await response.Content.ReadAsStringAsync(ct)).Contains("\"cloudflare_error\"", StringComparison.Ordinal)) throw new HttpRequestException(null, null, HttpStatusCode.ServiceUnavailable);
            snapshot.StatusLabel = Loc.S("usageservice.no_go_plan");
            snapshot.Status = Loc.S("usageservice.the_workspace_opencode_signed_in_to");
            return;
        }
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var quotas = OpenCodeUsage.Allowance(doc.RootElement, out bool limited);
        if (quotas.Count == 0) throw new InvalidDataException();
        snapshot.Quotas = quotas;
        Connected(snapshot, "OpenCode Go", now);
        if (limited) snapshot.Status = Loc.S("usageservice.the_opencode_go_limit_is_reached");
    }

    public event Action<bool>? BackgroundReadFinished;

    private static HttpRequestMessage Bearer(HttpMethod method, string uri, string token)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd("EdgeBar/0.1");
        return request;
    }
    private static StringContent JsonBody(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
    private static async Task<JsonDocument> LocalCall(HttpClient client, LocalEndpoint endpoint, string method, object body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{endpoint.Scheme}://127.0.0.1:{endpoint.Port}/exa.language_server_pb.LanguageServerService/{method}") { Content = JsonBody(body) };
        request.Headers.TryAddWithoutValidation("x-codeium-csrf-token", endpoint.Token);
        request.Headers.TryAddWithoutValidation("Connect-Protocol-Version", "1");
        return await SendAsync(client, request, ct);
    }
    private static async Task<JsonDocument> SendAsync(HttpClient client, HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await client.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.TooManyRequests) throw RateLimitedException.From(response);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }
    private static JsonDocument? ReadJson(string path) => SharedFile.ReadJson(path);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (Task<MuseUsage.Session> Task, DateTimeOffset Start, string Cookie)> _museLookups = new();
    private async Task<MuseUsage.Session> FindMuseActionAsync(MuseUsage.Session session, Guid login, DateTimeOffset now, CancellationToken ct)
    {
        async Task<MuseUsage.Session> Find()
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            try { return await MuseUsage.FindActionAsync(_museHttp, session, limit.Token); }
            catch (OperationCanceledException) { throw new InvalidDataException(); }
        }
        if (!_museLookups.TryGetValue(login, out var lookup) || lookup.Task.IsFaulted && (now < lookup.Start || now - lookup.Start >= TimeSpan.FromHours(1)))
            _museLookups[login] = lookup = (Find(), now, session.Cookie);
        var found = await lookup.Task.WaitAsync(ct);
        _museLookups.TryRemove(login, out _);
        return lookup.Cookie == session.Cookie ? found : session with { Action = found.Action };
    }

    private async Task ReadMuseAsync(ProviderSnapshot snapshot, DateTimeOffset now, CancellationToken ct)
    {
        var login = Guid.Empty;
        if (MuseUsage.Session.Parse(desktop.ReadMuseSession(login)) is not { } session)
        {
            ForgetReading(snapshot.Id);
            snapshot.StatusLabel = Loc.S("common.not_connected");
            snapshot.Status = Loc.S("museusage.sign_in_prompt");
            return;
        }
        var kept = session;
        MuseUsage.Reading reading;
        try
        {
            try { (reading, session) = await MuseUsage.ReadAsync(_museHttp, session, ct); }
            catch (MuseUsage.StaleActionException)
            {
                session = await FindMuseActionAsync(session, login, now, ct);
                desktop.SaveMuseSession(login, session.Serialize());
                kept = session;
                (reading, session) = await MuseUsage.ReadAsync(_museHttp, session, ct);
            }
        }
        catch (MuseUsage.RejectedException)
        {
            _museLookups.TryRemove(login, out _);
            snapshot.StatusLabel = Loc.S("usageservice.sign_in_expired");
            snapshot.Status = Loc.S("museusage.sign_in_expired");
            ShowLastReading(snapshot, now, retrying: false);
            return;
        }
        catch (MuseUsage.StaleActionException) { throw new InvalidDataException(); }
        if (session != kept) desktop.SaveMuseSession(login, session.Serialize());
        snapshot.Scope = "account";
        snapshot.Plan = reading.Plan;
        snapshot.PlanSource = Loc.S("museusage.account");
        if (reading.Metrics.Count == 0)
        {
            ForgetReading(snapshot.Id);
            snapshot.StatusLabel = Loc.S("museusage.no_quota");
            snapshot.Status = Loc.S("museusage.no_quota_detail");
            return;
        }
        snapshot.Metrics = reading.Metrics;
        Connected(snapshot, snapshot.PlanSource, now);
        KeepReading(snapshot, null, now);
        if (reading.UsedUp) snapshot.Status = Loc.S("museusage.used_up");
    }

    private static void Connected(ProviderSnapshot snapshot, string source, DateTimeOffset now)
    { snapshot.LiveQuota = true; snapshot.QuotaTime = now; snapshot.Source = source; snapshot.Status = Loc.S("common.connected"); snapshot.StatusLabel = Loc.S("common.connected"); }
    public void PruneDisabled(AppSettings settings)
    {
        var required = settings.RequiredProviders;
        foreach (var id in _logs.Keys)
            if (!required.Contains(id)) _logs.TryRemove(id, out _);
        foreach (var id in Enum.GetValues<ProviderId>())
            if (!required.Contains(id)) _sqliteCache.Remove(id);
        if (Volatile.Read(ref _isDisposed) == 0 && _gate.Wait(0))
        {
            try
            {
                if (!required.Contains(ProviderId.Antigravity)) _antigravity.Clear();
                if (!required.Contains(ProviderId.Cursor)) { _cursorDays.Clear(); _cursorAccount = ""; }
                if (!required.Contains(ProviderId.Claude)) _wslLogs[ProviderId.Claude].Clear();
                if (!required.Contains(ProviderId.Codex)) _wslLogs[ProviderId.Codex].Clear();
            }
            finally { _gate.Release(); }
        }
    }

    public void ReleaseAll()
    {
        _logs.Clear();
        _codexLocalLogs.Clear();
        _sqliteCache.Clear();
        if (Volatile.Read(ref _isDisposed) == 0 && _gate.Wait(0))
        {
            try
            {
                _antigravity.Clear();
                _cursorDays.Clear();
                _cursorAccount = "";
                foreach (var reader in _wslLogs.Values) reader.Clear();
                lock (_claudeKept) _claudeKept.Clear();
            }
            finally { _gate.Release(); }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0) return;
        try { _disposed.Cancel(); } catch (ObjectDisposedException) { }
        CancellationTokenSource? running;
        lock (_antigravityState)
        {
            running = _antigravityState.CliCancel;
            _antigravityState.CliCancel = null;
            _antigravityState.CliRunning = false;
            _antigravityState.Unshown = false;
        }
        try { running?.Cancel(); } catch (ObjectDisposedException) { }
        _disposed.Dispose();
        _configured.Dispose();
        _antigravityHttp?.Dispose();
        if (http is null) { _http.Dispose(); _museHttp.Dispose(); }
        _gate.Dispose();
    }
}
