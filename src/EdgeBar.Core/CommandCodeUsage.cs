using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EdgeBar.Core;

public static class CommandCodeUsage
{
    public const string Api = "https://api.commandcode.ai";

    public sealed class RejectedException() : Exception("HTTP 401");

    public sealed record Reading(List<UsageMetric> Metrics, string Plan, List<string> Warnings);

    public static string? ReadKey(string home)
    {
        try
        {
            using var doc = SharedFile.ReadJson(Path.Combine(home, "auth.json"));
            var key = doc?.RootElement.Get("apiKey").Text().Trim() ?? "";
            return key.Length > 0 ? key : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static IReadOnlyDictionary<string, ModelPrice> ReadPrices(string home)
    {
        var prices = new Dictionary<string, ModelPrice>(StringComparer.OrdinalIgnoreCase);
        var folder = Path.Combine(home, "cache", "model-catalog", "v1");
        JsonDocument? latest = null;
        try
        {
            if (!Directory.Exists(folder)) return prices;
            double newest = double.MinValue;
            foreach (var file in Directory.EnumerateFiles(folder, "catalog-*.json"))
            {
                JsonDocument? doc;
                try { doc = SharedFile.ReadJson(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { continue; }
                if (doc is null) continue;
                var fetched = doc.RootElement.Get("fetchedAt").Number() ?? doc.RootElement.Get("renderedAt").Number() ?? 0;
                if (latest is null || fetched > newest) { latest?.Dispose(); latest = doc; newest = fetched; }
                else doc.Dispose();
            }
            if (latest is null) return prices;
            static decimal? Rate(JsonElement rates, string name) => rates.Get(name).Number() is >= 0 and < 1e9 and var value ? (decimal)value / 1_000_000m : null;
            static TokenPrices? Rates(JsonElement rates)
            {
                if (Rate(rates, "inputCost") is not { } input || Rate(rates, "outputCost") is not { } output) return null;
                var write = Rate(rates, "cacheWriteCost");
                return new(input, output, Rate(rates, "cacheReadCost"), write, Rate(rates, "cacheWrite1hCost") ?? write);
            }
            foreach (var model in latest.RootElement.Get("body").Get("data").Items())
            {
                var id = model.Get("id").Text();
                var pricing = model.Get("pricing");
                if (id.Length == 0 || Rates(pricing) is not { } listed) continue;
                var tiers = new List<PriceTier>();
                long start = 0;
                foreach (var tier in pricing.Get("contextTiers").Items())
                {
                    if (Rates(tier.Get("rates")) is not { } rates) { tiers.Clear(); break; }
                    tiers.Add(new(start, rates));
                    if (tier.Get("maxContext").Number() is not (> 0 and var max)) break;
                    start = (long)max + 1;
                }
                var price = new ModelPrice(id, listed, tiers);
                foreach (var name in model.Get("aliases").Items().Select(alias => alias.Text()).Prepend(id))
                    if (name.Length > 0) prices.TryAdd(name, price);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally { latest?.Dispose(); }
        return prices;
    }

    public static async Task<Reading> ReadAsync(Func<string, Task<(int Status, string Body)>> get)
    {
        async Task<JsonElement> Read(string path, bool required)
        {
            var (status, body) = await get(path);
            if (status == 401) throw new RejectedException();
            if (status != 200)
            {
                if (!required) return default;
                throw new HttpRequestException("HTTP " + status, null, (HttpStatusCode)status);
            }
            try { using var doc = JsonDocument.Parse(body); return doc.RootElement.Clone(); }
            catch (JsonException) when (!required) { return default; }
            catch (JsonException) { throw new InvalidDataException(Loc.S("commandcodeusage.the_quota_command_code_returned_is")); }
        }
        static string Query(params (string Name, string Value)[] pairs) =>
            string.Join("&", pairs.Where(pair => pair.Value.Length > 0).Select(pair => pair.Name + "=" + Uri.EscapeDataString(pair.Value))) is { Length: > 0 } query ? "?" + query : "";
        var whoami = await Read("/alpha/whoami", true);
        var organization = whoami.Get("org").Get("id").Text();
        var creditsRead = Read("/alpha/billing/credits" + Query(("orgId", organization)), true);
        var subscriptionRead = Read("/alpha/billing/subscriptions" + Query(("orgId", organization)), false);
        await Task.WhenAll(creditsRead, subscriptionRead);
        var credits = await creditsRead;
        var subscription = await subscriptionRead;
        var start = subscription.Get("data").Get("currentPeriodStart").Text();
        var summary = await Read("/alpha/usage/summary" + Query(("orgId", organization), ("since", start)), false);
        return Parse(credits, subscription, summary);
    }

    // limit them; they are shown as extra credits when there are any.
    public static Reading Parse(JsonElement credits, JsonElement subscription, JsonElement summary)
    {
        if (credits.Get("credits").ValueKind != JsonValueKind.Object)
            throw new InvalidDataException(Loc.S("commandcodeusage.command_code_returned_no_quota"));
        var metrics = new List<UsageMetric>();
        var warnings = new List<string>();
        var limits = credits.Get("windowLimits");
        foreach (var (field, label, minutes) in new[] { ("fiveHour", "5 小时额度", 300), ("weekly", "每周额度", 10080) })
        {
            var window = limits.Get(field);
            if (window.Get("cap").Number() is not (> 0 and var cap)) continue;
            var used = Math.Max(0, window.Get("used").Number() ?? 0);
            metrics.Add(new(MetricKind.Percent, label)
            {
                Id = field, Window = minutes, Percent = Math.Clamp(used / cap * 100, 0, 100), ResetAt = window.Get("resetAt").Date(),
                Note = Dollars(used) + " / " + Dollars(cap)
            });
            if (window.Get("exceeded").ValueKind == JsonValueKind.True)
                warnings.Add(minutes == 300 ? Loc.S("commandcodeusage.the_5_hour_limit_is_used")
                    : Loc.S("commandcodeusage.the_weekly_limit_is_used_up"));
        }
        var balance = credits.Get("credits");
        double left = Math.Max(0, balance.Get("monthlyCredits").Number() ?? 0);
        double extra = Math.Max(0, balance.Get("purchasedCredits").Number() ?? 0) + Math.Max(0, balance.Get("freeCredits").Number() ?? 0);
        var period = subscription.Get("data");
        bool active = period.Get("status").Text() is "active" or "trialing" or "past_due";
        var periodEnd = active ? period.Get("currentPeriodEnd").Date() : null;
        if (summary.Get("totalMonthlyCredits").Number() is { } spent && Math.Max(0, spent) + left > 0)
        {
            spent = Math.Max(0, spent);
            metrics.Add(new(MetricKind.Percent, "每月额度")
            { Id = "monthly", Percent = Math.Clamp(spent / (spent + left) * 100, 0, 100), ResetAt = periodEnd, Note = Dollars(spent) + " / " + Dollars(spent + left) });
        }
        else if (left > 0)
            metrics.Add(new(MetricKind.Balance, "每月额度") { Id = "monthly", Amount = (decimal)left, Currency = "USD", ResetAt = periodEnd });
        if (extra > 0 || metrics.Count == 0)
            metrics.Add(new(MetricKind.Balance, "额外积分") { Id = "extra", Amount = (decimal)extra, Currency = "USD" });
        return new(metrics, active ? PlanName(period.Get("planId").Text()) : "", warnings);
    }

    public static string PlanName(string id)
    {
        var plan = Regex.Replace(id.Trim().ToLowerInvariant().Replace('_', '-'), @"-v\d+$", "");
        static string Title(string text) => string.Join(" ", text.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
        return plan switch
        {
            "" => "",
            "individual-goat" => "GOAT",
            _ when plan.StartsWith("individual-", StringComparison.Ordinal) => Title(plan["individual-".Length..]),
            _ => Title(plan)
        };
    }

    private static string Dollars(double amount) => "$" + amount.ToString("0.00", CultureInfo.InvariantCulture);
}
