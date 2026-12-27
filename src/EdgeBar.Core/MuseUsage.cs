using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EdgeBar.Core;

public static partial class MuseUsage
{
    public const string Origin = "https://muse.ai";
    public const string Host = "muse.ai";
    public const string ActionName = "fetchSubscriptionAction";
    private const int TokensPerUnit = 25;
    private const int WeekMinutes = 7 * 24 * 60;
    private const int MaximumScripts = 800;
    private const long MaximumCharacters = 200_000_000;
    private const int ScriptsAtOnce = 24;

    [GeneratedRegex(@"static/(?:immutable/)?chunks/[A-Za-z0-9_~.\-]+\.js")] private static partial Regex ScriptRegex();
    [GeneratedRegex("\"([0-9a-f]{40,64})\"[^\"]{0,200}\"" + ActionName + "\"")] private static partial Regex ActionRegex();
    [GeneratedRegex(@"^[0-9a-f]+:(\{.*\})\s*$")] private static partial Regex RowRegex();
    [GeneratedRegex(@"(\d[\d.,]*\s?[KMBT]?)\s+tokens?\s+left", RegexOptions.IgnoreCase)] private static partial Regex TokensLeftRegex();

    public sealed record Session(string Cookie, string Agent = "", string Action = "")
    {
        public override string ToString() => nameof(Session);
        public string Serialize() => JsonSerializer.Serialize(new { cookie = Cookie, agent = Agent, action = Action });
        public static Session? Parse(string? json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var session = new Session(doc.RootElement.Get("cookie").Text(), doc.RootElement.Get("agent").Text(), doc.RootElement.Get("action").Text());
                return session.Cookie.Length > 0 ? session : null;
            }
            catch (JsonException) { return null; }
        }
    }

    public sealed class RejectedException() : Exception("Sign-in rejected");
    public sealed class StaleActionException() : Exception("Unknown server function");

    public sealed record Reading(List<UsageMetric> Metrics, string Plan)
    {
        public bool UsedUp => Metrics.Count > 0 && Metrics.All(metric => !metric.Unlimited && metric.UsedPercent >= 100);
    }

    public static HttpClient CreateClient() => new(new HttpClientHandler
    { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20) };

    public static string CookieHeader(IEnumerable<(string Name, string Value, string Domain)> cookies, string host) => string.Join("; ", cookies
        .Where(c => Applies(c.Domain, host) && Valid(c.Name, c.Value))
        .GroupBy(c => c.Name, StringComparer.Ordinal).Select(g => g.OrderByDescending(c => c.Domain.TrimStart('.').Length).First()).Select(c => c.Name + "=" + c.Value));

    internal static string Merge(string header, IEnumerable<string> setCookies)
    {
        var pairs = header.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2)).Select(parts => (Name: parts[0], Value: parts.Length > 1 ? parts[1] : "")).ToList();
        foreach (var line in setCookies)
        {
            var parts = line.Split(';', StringSplitOptions.TrimEntries);
            var first = parts[0].Split('=', 2);
            if (first.Length < 2 || first[0].Trim().Length == 0) continue;
            string name = first[0].Trim(), value = first[1].Trim();
            bool expired = parts.Skip(1).Any(attribute =>
                attribute.StartsWith("Max-Age=", StringComparison.OrdinalIgnoreCase) && long.TryParse(attribute[8..], out var age) && age <= 0 ||
                attribute.StartsWith("Expires=", StringComparison.OrdinalIgnoreCase) && DateTimeOffset.TryParse(attribute[8..], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) && at < DateTimeOffset.UtcNow);
            int index = pairs.FindIndex(pair => pair.Name == name);
            var kept = !expired && value.Length > 0 && Valid(name, value);
            if (index >= 0) { if (kept) pairs[index] = (name, value); else pairs.RemoveAt(index); }
            else if (kept) pairs.Add((name, value));
        }
        return string.Join("; ", pairs.Select(pair => pair.Name + "=" + pair.Value));
    }

    internal static IEnumerable<string> SetCookies(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [];

    private static bool Applies(string domain, string host)
    {
        var bare = domain.TrimStart('.');
        return bare.Length > 0 && (host.Equals(bare, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + bare, StringComparison.OrdinalIgnoreCase));
    }

    private static bool Valid(string name, string value) =>
        name.Length > 0 && value.Length > 0 && !name.Any(ch => ch is ';' or '=' or ',' || char.IsWhiteSpace(ch) || char.IsControl(ch)) && !value.Any(ch => ch is ';' || char.IsControl(ch));

    private static HttpRequestMessage Request(HttpMethod method, string path, Session session, bool signedIn)
    {
        var request = new HttpRequestMessage(method, Origin + path);
        if (signedIn) request.Headers.TryAddWithoutValidation("Cookie", session.Cookie);
        if (session.Agent.Length > 0) request.Headers.TryAddWithoutValidation("User-Agent", session.Agent);
        request.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
        return request;
    }

    private static void CheckSignedIn(HttpResponseMessage response)
    {
        bool challenge = response.Headers.TryGetValues("cf-mitigated", out var mitigated) && mitigated.Contains("challenge");
        bool loggedOut = response.Headers.TryGetValues("x-matched-path", out var matched) && matched.Any(path => path.Contains("logged-out", StringComparison.Ordinal));
        if (loggedOut || (int)response.StatusCode is >= 300 and < 400
            || response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden && !challenge) throw new RejectedException();
    }

    private static Session Renewed(Session session, HttpResponseMessage response) =>
        Merge(session.Cookie, SetCookies(response)) is { Length: > 0 } cookie ? session with { Cookie = cookie } : session;

    public static async Task<(Reading Reading, Session Session)> ReadAsync(HttpClient http, Session session, CancellationToken cancellation)
    {
        if (session.Action.Length == 0) throw new StaleActionException();
        using var request = Request(HttpMethod.Post, "/", session, signedIn: true);
        request.Headers.TryAddWithoutValidation("Accept", "text/x-component");
        request.Headers.TryAddWithoutValidation("Origin", Origin);
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "same-origin");
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "cors");
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Dest", "empty");
        request.Headers.TryAddWithoutValidation("Next-Action", session.Action);
        request.Content = new StringContent("[{}]", Encoding.UTF8, "text/plain");
        using var response = await http.SendAsync(request, cancellation);
        CheckSignedIn(response);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.Conflict) throw new StaleActionException();
        if (response.StatusCode == HttpStatusCode.TooManyRequests) throw RateLimitedException.From(response);
        response.EnsureSuccessStatusCode();
        return (Parse(await response.Content.ReadAsStringAsync(cancellation)), Renewed(session, response));
    }

    private static async Task<(string Page, Session Session)> PageAsync(HttpClient http, Session session, CancellationToken cancellation)
    {
        using var request = Request(HttpMethod.Get, "/", session, signedIn: true);
        request.Headers.TryAddWithoutValidation("Accept", "text/html");
        using var response = await http.SendAsync(request, cancellation);
        CheckSignedIn(response);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadAsStringAsync(cancellation), Renewed(session, response));
    }

    public static async Task<Session> CheckAsync(HttpClient http, Session session, CancellationToken cancellation) =>
        (await PageAsync(http, session, cancellation)).Session;

    public static async Task<Session> FindActionAsync(HttpClient http, Session session, CancellationToken cancellation)
    {
        (var page, session) = await PageAsync(http, session, cancellation);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var waiting = new Queue<string>();
        void Add(string text) { foreach (Match match in ScriptRegex().Matches(text)) if (seen.Add(match.Value)) waiting.Enqueue(match.Value); }
        Add(page);
        using var search = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var reading = new HashSet<Task<string>>();
        long characters = 0;
        int read = 0;
        try
        {
            while (true)
            {
                while (reading.Count < ScriptsAtOnce && waiting.Count > 0 && read < MaximumScripts && characters < MaximumCharacters)
                {
                    reading.Add(ScriptAsync(http, session, waiting.Dequeue(), search.Token));
                    read++;
                }
                if (reading.Count == 0) throw new InvalidDataException();
                var done = await Task.WhenAny(reading);
                reading.Remove(done);
                var script = await done;
                if (ActionRegex().Match(script) is { Success: true } found) return session with { Action = found.Groups[1].Value };
                characters += script.Length;
                Add(script);
            }
        }
        finally { search.Cancel(); }
    }

    private static async Task<string> ScriptAsync(HttpClient http, Session session, string path, CancellationToken cancellation)
    {
        try
        {
            using var request = Request(HttpMethod.Get, "/_next/" + path, session, signedIn: false);
            using var response = await http.SendAsync(request, cancellation);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(cancellation) : "";
        }
        catch (HttpRequestException) { return ""; }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { return ""; }
    }

    public static Reading Parse(string answer)
    {
        foreach (var line in answer.Split('\n'))
        {
            if (RowRegex().Match(line) is not { Success: true } row) continue;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(row.Groups[1].Value); }
            catch (JsonException) { continue; }
            using (doc)
                if (doc.RootElement.Get("success").ValueKind == JsonValueKind.True && doc.RootElement.Get("subscription") is { ValueKind: JsonValueKind.Object } subscription)
                    return ParseSubscription(subscription);
        }
        throw new InvalidDataException();
    }

    private static Reading ParseSubscription(JsonElement subscription)
    {
        var metrics = new List<UsageMetric>();
        var usage = subscription.Get("usage");
        DateTimeOffset? reset = usage.Get("resetsAt").Number() is > 0 and < 100_000_000_000 and var seconds ? DateTimeOffset.FromUnixTimeSeconds((long)seconds) : null;
        switch (usage.Get("state").Text())
        {
            case "METERED":
                metrics.Add(new(MetricKind.Percent, "每周额度")
                {
                    Id = "weekly", Window = WeekMinutes, Percent = Math.Clamp(usage.Get("percentUsed").Number() ?? 0, 0, 100), ResetAt = reset,
                    LeftText = TokensLeftRegex().Match(subscription.Get("usageRowValueLabel").Text()) is { Success: true } left
                        ? Loc.S("museusage.tokens_left", left.Groups[1].Value) : ""
                });
                break;
            case "UNLIMITED":
                metrics.Add(new(MetricKind.Percent, "每周额度") { Id = "weekly", Window = WeekMinutes, Percent = 0, Unlimited = true, ResetAt = reset });
                break;
        }
        if (subscription.Get("topupRowValueLabel").Text().Trim().Length > 0
            && subscription.Get("topupTotal").Number() is > 0 and < 1e15 and var total && subscription.Get("topupBalance").Number() is { } balance)
        {
            decimal bought = (decimal)total * TokensPerUnit, kept = (decimal)Math.Clamp(balance, 0, total) * TokensPerUnit;
            metrics.Add(new(MetricKind.Count, "额外 Token") { Id = "topup", Total = bought, Used = bought - kept, Unit = "令牌" });
        }
        return new(metrics, subscription.Get("tier").Get("name").Text().Trim());
    }
}
