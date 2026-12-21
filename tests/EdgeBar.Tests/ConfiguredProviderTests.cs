using System.Net;
using System.Text.Json;
using EdgeBar.Core;

internal static class ConfiguredProviderTests
{
    private static JsonElement Json(string json) { using var doc = JsonDocument.Parse(json); return doc.RootElement.Clone(); }
    public static async Task Run(Action<string, bool> check)
    {
        // MetricParser & Claude scoped limits & NormalizeSite / Money formatting.
        var metrics = MetricParser.Parse(Json("""{"metrics":[{"kind":"balance","label":"余额","amount":75,"total":100,"currency":"CNY"},{"kind":"balance","label":"钱包","amount":0,"currency":"USD"},{"kind":"spend","label":"消费","amount":0,"unlimited":true},{"kind":"count","label":"MCP","used":1860,"total":2000,"unit":"次"}]}""")).Metrics;
        var partial = MetricParser.Parse(Json("""{"metrics":[{"kind":"percent","label":"有效","percent":0},{"kind":"percent","label":"缺失"}]}"""));
        var texts = MetricParser.Parse(Json("""[{"title":"5 小时","percent":35,"value":"$12.50","suffix":"已用","note":"无上限","resetAt":"2 时 13 分后"},{"title":"余额","percent":null,"value":"","suffix":"可用"},{"percent":10},{"title":"每周","value":12},{"title":"每月","percent":101}]"""));
        var planned = MetricParser.Parse(Json("""{"plan":" Google AI Pro ","items":[{"title":"Gemini Weekly","percent":28.6},{"percent":5}]}"""));
        var unplanned = MetricParser.Parse(Json("""{"plan":null,"items":[{"title":"Week"}]}"""));
        static string Failure(string json) { try { MetricParser.Parse(Json(json)); return ""; } catch (InvalidDataException ex) { return ex.Message; } }
        check("MetricParser parses balance/spend/count/custom arrays, keeps zero, and reports invalid items",
            metrics[0].UsedPercent == 25 && (metrics[0] with { Amount = 150 }).UsedPercent == -50 && metrics[1].UsedPercent == 100
            && metrics[2] is { Unlimited: true, UsedPercent: null } && metrics[3].UsedPercent == 93
            && partial.Metrics.Single().Percent == 0 && partial.Warnings.Single().Contains("metrics[1].percent")
            && texts.Metrics.Count == 2 && texts.Metrics[0] is { Kind: MetricKind.Text, UsedPercent: 35, ValueText: "$12.50" } && texts.Metrics[1] is { UsedPercent: null, ValueText: "", ValueSuffix: "" }
            && texts.Warnings.Count == 3 && Failure("[]") != "" && Failure("""{"title":"x"}""").Contains("fetchUsage"));
        check("Custom scripts may return { plan, items }: the plan is trimmed, items are read like the array, and a non-string plan is refused",
            texts.Plan == "" && planned.Plan == "Google AI Pro" && planned.Metrics.Single() is { Kind: MetricKind.Text, Label: "Gemini Weekly" } && planned.Warnings.Count == 1
            && unplanned is { Plan: "" } && unplanned.Metrics.Count == 1
            && Failure("""{"plan":3,"items":[{"title":"x"}]}""").Contains("plan") && Failure("""{"plan":"Pro","items":[]}""") != "");

        var claude = QuotaParser.Claude(Json("""{"five_hour":{"utilization":45},"seven_day":{"utilization":9},"seven_day_opus":null,"limits":[{"kind":"weekly_all","group":"weekly","percent":9},{"kind":"weekly_scoped","group":"weekly","percent":18,"resets_at":"2026-09-25T10:00:00Z","scope":{"model":{"display_name":"Fable"}}}]}"""));
        var blank = new AppEntry { QuotaSource = ProviderId.Custom, Script = " " }; blank.Normalize();
        check("Claude scoped limits, custom script default template, site normalization, and negative money sign work",
            claude.Count == 3 && claude[2] is { UsedPercent: 18, Minutes: 10080, ResetAt: not null }
            && QuotaParser.Claude(Json("""{"five_hour":{"utilization":0},"seven_day":{"utilization":0},"limits":[]}""")).Count == 2
            && blank.Script == ProviderScripts.Example
            && ProviderCatalog.NormalizeSite(" https://example.test/deploy/v1/// ") == "https://example.test/deploy"
            && ProviderCatalog.NormalizeSite("https://example.test/deploy/dashboard/models?x=1") == "https://example.test/deploy"
            && UsageMetric.Money(-0.05m, "USD") == "−$0.05");

        var now = DateTimeOffset.Parse("2026-09-20T12:00:00Z");
        var entry = new AppEntry { QuotaSource = ProviderId.OpenRouter, SecretRevision = Guid.NewGuid() };
        var secrets = new MemorySecrets(); secrets.Write(entry.InstanceId, "fixture-key-a");
        var copy = entry.Copy(); copy.InstanceId = Guid.NewGuid(); secrets.Write(copy.InstanceId, "fixture-key-a");
        using var handler = new Handler(); using var http = new HttpClient(handler);
        using var providers = new ConfiguredProviders(secrets, http, () => now);
        string initialKey = """{"data":{"limit":null,"limit_reset":null,"limit_remaining":null,"effective_budget":null,"usage":82.47,"usage_daily":1.5,"usage_monthly":12.25}}""";
        string initialCredits = """{"data":{"total_credits":95,"total_usage":82.47}}""";
        handler.Respond = request => request.RequestUri!.AbsolutePath.EndsWith("/credits", StringComparison.Ordinal)
            ? Reply(initialCredits)
            : Reply(initialKey);
        var snapshots = await providers.RefreshAsync([entry, copy], default);
        check("Identical connections deduplicate requests and send Bearer auth",
            snapshots.Count == 1 && handler.Calls.Count == 2 && snapshots[0].Configurations.Contains(copy.ConfigurationKey)
            && snapshots[0].LiveQuota && snapshots[0].Metrics[0] is { ValueText: "$12.53", Currency: "USD" }
            && handler.Calls.All(c => c.Authorization == "Bearer fixture-key-a"));

        // URL HTTPS policy and per-row AllowHttp opt-in for scripts.
        static bool Accepted(string url, bool allowHttp = false) { try { ProviderCatalog.ValidateUrl(url, allowHttp); return true; } catch (InvalidDataException) { return false; } }
        int before = handler.Calls.Count;
        var plainScript = new AppEntry { QuotaSource = ProviderId.Custom, Script = """async function fetchUsage(ctx) { await ctx.http.get("http://example.test/usage"); return [{ title: "x", percent: 1 }]; }""" };
        var scriptedPlain = await providers.TestAsync(plainScript);
        bool blockedBeforeOptIn = handler.Calls.Count == before && scriptedPlain.Snapshot.Status.Contains("HTTPS");
        var lanScript = new AppEntry { QuotaSource = ProviderId.Custom, AllowHttp = true, Script = plainScript.Script };
        handler.Respond = _ => Reply("""{"ok":true}""");
        var lanScripted = await providers.TestAsync(lanScript);
        var strict = lanScript.Copy(); strict.AllowHttp = false;
        check("HTTPS is enforced by default while per-row AllowHttp enables LAN HTTP for scripts with separate cache keys",
            Accepted("https://example.test/deploy") && Accepted("http://127.0.0.1:8080/api") && !Accepted("http://192.168.1.20:3000")
            && Accepted("http://192.168.1.20:3000", true) && !Accepted("http://user:pass@192.168.1.20", true) && !Accepted("http://192.168.1.20/#x", true)
            && blockedBeforeOptIn && lanScripted.Snapshot.LiveQuota
            && strict.ConfigurationKey != lanScript.ConfigurationKey && ProviderCatalog.RequestKey(strict, "k") != ProviderCatalog.RequestKey(lanScript, "k")
            && !JsonSerializer.Deserialize<AppSettings>("""{"Apps":[{"QuotaSource":"openrouter"}]}""")!.Apps.Single().AllowHttp);

        // Secret rotation isolates snapshots and requests.
        copy.SecretRevision = Guid.NewGuid(); secrets.Write(copy.InstanceId, "fixture-key-b");
        bool oldHidden = DashboardUsage.Quota(copy, snapshots).Metrics.Count == 0;
        handler.Respond = request => request.RequestUri!.AbsolutePath.EndsWith("/credits", StringComparison.Ordinal)
            ? Reply(initialCredits)
            : Reply(initialKey);
        handler.Calls.Clear(); await providers.RefreshAsync([entry, copy], default);
        check("Replacing credentials hides stale snapshots and fetches independently", oldHidden && handler.Calls.Count == 4);

        // Retry-After & clock step-back regressions (delta, mid-request clock back, site Date header, >7d cap).
        handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{}"), Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(180)) } };
        var stale = await providers.TestAsync(entry);
        int calls = handler.Calls.Count; now = now.AddSeconds(60); await providers.TestAsync(entry);
        bool heldNormal = handler.Calls.Count == calls;
        var setBack = now; now = now.AddHours(-8); await providers.TestAsync(entry);
        bool heldBack = handler.Calls.Count == calls;
        now = now.AddSeconds(181); await providers.TestAsync(entry);
        bool releasedAfterBack = handler.Calls.Count > calls;
        handler.Respond = _ => { now = now.AddHours(-8); return new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{}"), Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(now.AddSeconds(180)) } }; };
        now = now.AddSeconds(181); await providers.TestAsync(entry); int midCalls = handler.Calls.Count;
        now = now.AddSeconds(60); await providers.TestAsync(entry); bool heldMid = handler.Calls.Count == midCalls;
        now = now.AddSeconds(121);
        TimeSpan siteAhead = TimeSpan.FromHours(8), dateIn = TimeSpan.FromSeconds(180);
        handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{}"), Headers = { Date = now + siteAhead, RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(now + siteAhead + dateIn) } };
        await providers.TestAsync(entry); int aheadCalls = handler.Calls.Count;
        now = now.AddSeconds(60); await providers.TestAsync(entry); bool heldAhead = handler.Calls.Count == aheadCalls;
        now = now.AddSeconds(121);
        siteAhead = TimeSpan.Zero; dateIn = TimeSpan.FromDays(30);
        await providers.TestAsync(entry); int farCalls = handler.Calls.Count;
        now = now.AddSeconds(30); await providers.TestAsync(entry); bool heldFar = handler.Calls.Count == farCalls;
        now = now.AddSeconds(31); await providers.TestAsync(entry);
        check("429 preserves stale amounts and Retry-After honors clock step-back, site Date header, and absurd-date cap",
            stale.Snapshot.IsStale && !stale.Snapshot.LiveQuota && stale.Snapshot.Metrics[0].ValueText == "$12.53"
            && heldNormal && heldBack && releasedAfterBack && heldMid && heldAhead && aheadCalls > midCalls && heldFar && handler.Calls.Count > farCalls);
        now = setBack.AddSeconds(121);

        HttpResponseMessage Rejected() => new(HttpStatusCode.Unauthorized) { Content = new StringContent("""{"error":"unauthorized"}""") };

        // OpenCode Go.
        entry.QuotaSource = ProviderId.OpenCodeGo;
        string agent = "";
        HttpResponseMessage GoReply(HttpRequestMessage req, Func<HttpResponseMessage> ans) { agent = req.Headers.UserAgent.ToString(); return req.RequestUri!.AbsoluteUri == "https://opencode.ai/zen/go/v1/usage" ? ans() : new(HttpStatusCode.NotFound); }
        handler.Respond = req => GoReply(req, () => Reply("""{"usage":{"rolling":{"status":"rate-limited","percent":100,"resetsAt":"2026-09-20T15:00:00.000Z"},"weekly":{"percent":30},"monthly":{"percent":10}}}"""));
        var go = (await providers.TestAsync(entry)).Snapshot;
        handler.Respond = req => GoReply(req, () => new(HttpStatusCode.Forbidden) { Content = new StringContent("""{"type":"error","error":{"type":"AuthError","message":"No subscription"}}""") });
        var noGo = (await providers.TestAsync(entry)).Snapshot;
        handler.Respond = req => GoReply(req, () => new(HttpStatusCode.Forbidden) { Content = new StringContent("""{"cloudflare_error":true,"error_code":1010}""") });
        var cfBlocked = (await providers.TestAsync(entry)).Snapshot;
        handler.Respond = req => GoReply(req, () => Rejected());
        var goBad = (await providers.TestAsync(entry)).Snapshot;
        check("OpenCode Go sends EdgeBar UA, parses 3 windows & limit status, distinguishes OpenCode 403 from Cloudflare 403, and redacts 401",
            agent.StartsWith("EdgeBar/", StringComparison.Ordinal) && go.LiveQuota && go.Metrics.Select(m => m.Window).SequenceEqual(new int?[] { 300, 10080, null }) && go.Status.Contains("上限")
            && !noGo.LiveQuota && noGo.Status.Contains(Loc.T("没有订阅 OpenCode Go", "no OpenCode Go plan"))
            && !cfBlocked.LiveQuota && !cfBlocked.Status.Contains(Loc.T("没有订阅", "no OpenCode Go"))
            && goBad.StatusLabel == Loc.T("密钥无效", "Invalid key") && !goBad.Status.Contains("fixture-key"));

        // OpenRouter.
        entry.QuotaSource = ProviderId.OpenRouter;
        string routerKey = """{"data":{"limit":null,"limit_reset":null,"limit_remaining":null,"effective_budget":null,"usage":82.47,"usage_daily":1.5,"usage_monthly":12.25}}""";
        string routerCredits = """{"data":{"total_credits":95,"total_usage":82.47}}""";
        handler.Respond = req => req.RequestUri!.AbsoluteUri switch
        {
            "https://openrouter.ai/api/v1/key" => Reply(routerKey),
            "https://openrouter.ai/api/v1/credits" => routerCredits.Length > 0 ? Reply(routerCredits) : new(HttpStatusCode.Forbidden) { Content = new StringContent("{}") },
            _ => new(HttpStatusCode.NotFound)
        };
        var router = (await providers.TestAsync(entry)).Snapshot;
        routerKey = """{"data":{"limit":20,"limit_reset":"weekly","limit_remaining":15,"effective_budget":{"scope":"member","limit_usd":50,"remaining_usd":5,"reset_interval":"monthly","resets_at":"2026-10-01T00:00:00.000Z"},"usage_daily":0,"usage_monthly":5,"expires_at":"2027-01-01T00:00:00Z"}}""";
        routerCredits = "";
        var routerBudget = (await providers.TestAsync(entry)).Snapshot;
        handler.Respond = _ => Rejected();
        var routerBad = (await providers.TestAsync(entry)).Snapshot;
        check("OpenRouter reads credits + UTC daily/monthly spend, applies tighter effective_budget when /credits is 403, and reports 401",
            router is { LiveQuota: true, Scope: "account", Metrics.Count: 3 } && router.Metrics[0].ValueText == "$12.53"
            && router.Metrics[1].ResetAt == DateTimeOffset.Parse("2026-09-21T00:00:00Z") && router.Metrics[2].ResetAt == DateTimeOffset.Parse("2026-10-01T00:00:00Z")
            && routerBudget.Metrics[0] is { Label: "预算余额", Amount: 5, Total: 50, UsedPercent: 90 }
            && routerBad.StatusLabel == Loc.T("密钥无效", "Invalid key"));

        // Custom JS sandbox: async/POST/redaction, no CLR access, example template, escaped secret, loop timeout, redirect refusal.
        entry.QuotaSource = ProviderId.Custom;
        entry.Script = """async function fetchUsage(ctx) { const [a,b] = await Promise.all([ctx.http.get("https://example.test/a"),ctx.http.post("https://example.test/b",{body:{value:1}})]); ctx.log(ctx.secrets.key); return {metrics:[{kind:"balance",label:"余额",amount:a.json().balance+b.json().balance,currency:"USD"}]}; }""";
        handler.Respond = _ => Reply("""{"balance":2}""");
        var customOk = await providers.TestAsync(entry);
        entry.Script = """function fetchUsage(ctx) { if (typeof require !== "undefined" || typeof System !== "undefined" || typeof importNamespace !== "undefined" || typeof ctx.http.get.GetType !== "undefined") throw new Error("CLR exposed"); return {metrics:[{kind:"percent",label:"safe",percent:1}]}; }""";
        var customSafe = (await providers.TestAsync(entry)).Snapshot;
        entry.Script = ProviderScripts.Example;
        var customExample = (await providers.TestAsync(entry)).Snapshot;
        secrets.Write(entry.InstanceId, "SCRIPT\"\\CONTEXT");
        entry.Script = """function fetchUsage(ctx) { return {metrics:[{kind:"percent",label:"context",percent:ctx.secrets.key === 'SCRIPT"\\CONTEXT' ? 1 : 0}]}; }""";
        var customEscaped = (await providers.TestAsync(entry)).Snapshot;
        secrets.Write(entry.InstanceId, "fixture-key-a");
        entry.Script = """function fetchUsage(ctx) { throw new Error(ctx.secrets.key); }""";
        var customErr = (await providers.TestAsync(entry)).Snapshot;
        entry.Script = """function fetchUsage() { while (true) {} }""";
        var customLoop = await providers.TestAsync(entry);
        entry.Script = """async function fetchUsage(ctx) { await ctx.http.get("https://example.test/redirect"); return {metrics:[{kind:"percent",label:"bad",percent:0}]}; }""";
        handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://other.test") } };
        var customRedirect = (await providers.TestAsync(entry)).Snapshot;
        check("Custom JS sandbox supports async HTTP, example template, secret escaping/redaction, CLR isolation, loop timeout, and redirect refusal",
            customOk.Snapshot.LiveQuota && customOk.Snapshot.Metrics[0].Amount == 4 && !string.Join("", customOk.Logs).Contains("fixture-key")
            && customSafe.LiveQuota && customExample.LiveQuota && customExample.Metrics.Count > 0 && customEscaped.Metrics.Single().Percent == 1
            && !customErr.LiveQuota && !customErr.Status.Contains("fixture-key-a")
            && !customLoop.Snapshot.LiveQuota && customLoop.Seconds < 12 && !customRedirect.LiveQuota);
    }

    private static HttpResponseMessage Reply(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };
    private sealed class MemorySecrets : IProviderSecrets
    {
        private readonly Dictionary<Guid, string> _keys = [];
        public string Read(Guid id) => _keys.GetValueOrDefault(id, "");
        public void Write(Guid id, string key) => _keys[id] = key;
        public void Delete(Guid id) => _keys.Remove(id);
    }
    private sealed class Handler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => Reply("{}");
        public List<(string Path, string? Authorization)> Calls { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Calls) Calls.Add((request.RequestUri!.AbsolutePath, request.Headers.TryGetValues("Authorization", out var values) ? values.Single() : null));
            return Task.FromResult(Respond(request));
        }
    }
}
