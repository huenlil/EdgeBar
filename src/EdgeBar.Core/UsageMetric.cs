using System.Globalization;
using System.Text.Json;

namespace EdgeBar.Core;

public enum MetricKind { Percent, Balance, Spend, Count, Text }
public sealed record UsageMetric(MetricKind Kind, string Label)
{
    public string Id { get; init; } = "";
    public int? Window { get; init; }
    public double? Percent { get; init; }
    public decimal? Amount { get; init; }
    public decimal? Total { get; init; }
    public decimal? Used { get; init; }
    public string Currency { get; init; } = "";
    public string Unit { get; init; } = "";
    public bool Unlimited { get; init; }
    public DateTimeOffset? ResetAt { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
    public bool AtLeast { get; init; }
    public bool TotalIsTarget { get; init; }
    public string LeftText { get; init; } = "";
    public string Value { get; init; } = "";
    public string Suffix { get; init; } = "";
    public string Note { get; init; } = "";
    public string ResetText { get; init; } = "";
    public double? UsedPercent => Kind switch
    {
        MetricKind.Percent or MetricKind.Text => Percent,
        MetricKind.Balance when Total is > 0 && Amount is { } amount => (double)((Total.Value - amount) / Total.Value * 100),
        MetricKind.Balance when Total is null or 0 && Amount <= 0 => 100,
        MetricKind.Count when Total is > 0 && Used is { } used => (double)(used / Total.Value * 100),
        MetricKind.Spend when Total is > 0 && Amount is { } spent => (double)(spent / Total.Value * 100),
        _ => null
    };
    public string ValueText => Kind == MetricKind.Text ? Value : Kind is MetricKind.Balance or MetricKind.Spend ? Amount is not { } amount ? "—" : (AtLeast ? "≥" : "") + (Currency.Length == 0 && Unit.Length > 0 ? Number(amount) : Money(amount, Currency)) : UsedPercent is { } p ? $"{p:0.#}%" : "—";
    public string ValueSuffix => Kind switch { MetricKind.Text => Value.Length > 0 ? Suffix : "", MetricKind.Balance => Loc.S("usagemetric.left"), _ => Loc.S("usagemetric.used") };
    public decimal CountLeft => Math.Max(0, (Total ?? 0) - (Used ?? 0));
    public string CountText => CountFigure(false);
    public string CountFigure(bool remaining) => Kind == MetricKind.Count && Total is not null
        ? $"{(remaining ? CountLeft : Used ?? 0):N0} / {Total:N0}" : "";
    public string Description => string.Join("\n", new[] { Kind == MetricKind.Text ? Label : Loc.Label(Label), (ValueText + " " + ValueSuffix).Trim(), Note, ResetText,
        Total is { } total ? (TotalIsTarget ? Kind == MetricKind.Spend ? Loc.S("usagemetric.target") : Loc.S("usagemetric.target_balance") : Loc.S("usagemetric.total")) + (Kind == MetricKind.Count ? total.ToString("N0") + " " + Loc.Label(Unit) : AmountText(total)) : "",
        CountText, Unlimited ? Loc.S("usagemetric.no_limit") : "", ResetAt is { } reset ? Loc.S("usagemetric.resets") + $"{reset.LocalDateTime:yyyy-MM-dd HH:mm:ss}" : "",
        ExpiresAt is { } expiry ? Loc.S("usagemetric.expires") + $"{expiry.LocalDateTime:yyyy-MM-dd HH:mm:ss}" : "" }.Where(x => x.Length > 0));
    public string AmountText(decimal amount) => Currency.Length == 0 && Unit.Length > 0 ? Number(amount) + " " + Loc.Label(Unit) : Money(amount, Currency);
    private static string Number(decimal amount) => (amount < 0 ? "−" : "") + Math.Abs(amount).ToString("#,0.##", CultureInfo.InvariantCulture);
    public static string Money(decimal amount, string currency) => (amount < 0 ? "−" : "") + (currency switch { "USD" => "$", "CNY" => "¥", "" => "", _ => currency + " " }) + Math.Abs(amount).ToString("N2", CultureInfo.InvariantCulture);
    public static UsageMetric FromQuota(Quota quota) => new(MetricKind.Percent, quota.Label)
    { Id = quota.Label, Percent = quota.UsedPercent, ResetAt = quota.ResetAt, Window = quota.Minutes };
}

public sealed record ProviderResult(List<UsageMetric> Metrics, string Plan, string Scope, Dictionary<string, string> Details, List<string> Warnings)
{
    public string? Memory { get; init; }
    public string Source { get; init; } = "";
}

public static class MetricParser
{
    public static ProviderResult Parse(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array) return ParseText(root, "");
        if (root.ValueKind == JsonValueKind.Object && root.Get("items").ValueKind == JsonValueKind.Array) return ParseText(root.Get("items"), PlanText(root.Get("plan")));
        if (root.Get("metrics").ValueKind != JsonValueKind.Array) throw new InvalidDataException(Loc.S("usagemetric.fetchusage_must_return_an_array_or"));
        var metrics = new List<UsageMetric>(); var warnings = new List<string>();
        int index = 0;
        foreach (var item in root.Get("metrics").EnumerateArray())
        {
            if (index >= 100) { warnings.Add(Loc.S("usagemetric.at_most_100_metrics_are_shown")); break; }
            try { metrics.Add(ParseMetric(item, index)); }
            catch (InvalidDataException ex) { warnings.Add($"metrics[{index}].{ex.Message}"); }
            index++;
        }
        if (metrics.Count == 0) throw new InvalidDataException(warnings.FirstOrDefault() ?? Loc.S("usagemetric.metrics_is_empty_no_quota_to"));
        var details = new Dictionary<string, string>();
        if (root.Get("details").ValueKind == JsonValueKind.Object)
            foreach (var field in root.Get("details").EnumerateObject().Take(30)) details[Short(field.Name)] = Short(field.Value.ToString());
        if (root.Get("warnings").ValueKind == JsonValueKind.Array)
            warnings.AddRange(root.Get("warnings").EnumerateArray().Where(w => w.ValueKind == JsonValueKind.String).Take(10).Select(w => Short(w.GetString()!)));
        return new(metrics, Short(root.Get("plan").Text()), root.Get("scope").Text(), details, warnings);
    }
    private static string PlanText(JsonElement plan)
    {
        if (plan.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return "";
        if (plan.ValueKind != JsonValueKind.String) throw new InvalidDataException(Loc.S("usagemetric.plan_must_be_a_string"));
        return Short(plan.GetString()!.Trim());
    }
    private static ProviderResult ParseText(JsonElement root, string plan)
    {
        if (root.GetArrayLength() == 0) throw new InvalidDataException(Loc.S("usagemetric.the_returned_array_is_empty_at"));
        var metrics = new List<UsageMetric>(); var warnings = new List<string>();
        int index = 0;
        foreach (var item in root.EnumerateArray())
        {
            if (index >= 100) { warnings.Add(Loc.S("usagemetric.at_most_100_items_are_shown")); break; }
            try { metrics.Add(ParseTextItem(item, index)); }
            catch (InvalidDataException ex) { warnings.Add(Loc.S("usagemetric.item", index + 1, ex.Message)); }
            index++;
        }
        if (metrics.Count == 0) throw new InvalidDataException(warnings[0]);
        return new(metrics, plan, "", [], warnings);
    }
    private static UsageMetric ParseTextItem(JsonElement item, int index)
    {
        if (item.ValueKind != JsonValueKind.Object) throw new InvalidDataException(Loc.S("usagemetric.it_must_be_an_object"));
        string Text(string key, bool required = false)
        {
            var value = item.Get(key);
            if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                return required ? throw new InvalidDataException(key + Loc.S("usagemetric.is_required")) : "";
            if (value.ValueKind != JsonValueKind.String) throw new InvalidDataException(key + Loc.S("usagemetric.must_be_a_string"));
            var text = value.GetString()!.Trim();
            if (required && text.Length == 0) throw new InvalidDataException(key + Loc.S("usagemetric.is_required_and_cannot_be_empty"));
            return Short(text);
        }
        var title = Text("title", true);
        double? percent = null;
        var number = item.Get("percent");
        if (number.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            if (number.ValueKind != JsonValueKind.Number || !number.TryGetDouble(out var value) || !double.IsFinite(value))
                throw new InvalidDataException(Loc.S("usagemetric.percent_must_be_a_number"));
            if (value is < 0 or > 100) throw new InvalidDataException(Loc.S("usagemetric.percent_must_be_between_0_and"));
            percent = value;
        }
        return new(MetricKind.Text, title) { Id = index.ToString(CultureInfo.InvariantCulture), Percent = percent,
            Value = Text("value"), Suffix = Text("suffix"), Note = Text("note"), ResetText = Text("resetAt") };
    }
    private static string Short(string text) => text.Length > 500 ? text[..500] : text;
    private static UsageMetric ParseMetric(JsonElement item, int index)
    {
        var kind = item.Get("kind").Text() switch
        { "percent" => MetricKind.Percent, "balance" => MetricKind.Balance, "spend" => MetricKind.Spend, "count" => MetricKind.Count, _ => throw new InvalidDataException(Loc.S("usagemetric.kind_must_be_percent_balance_spend")) };
        var label = item.Get("label").Text();
        if (string.IsNullOrWhiteSpace(label)) throw new InvalidDataException(Loc.S("usagemetric.label_is_missing"));
        decimal? Number(string key, bool required = false)
        {
            var value = item.Get(key);
            if (!required && value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var number) || Math.Abs(number) > 1_000_000_000_000_000_000m)
                throw new InvalidDataException(key + Loc.S("usagemetric.is_missing_or_not_a_valid"));
            return number;
        }
        DateTimeOffset? Date(string key)
        {
            var value = item.Get(key);
            if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var millis))
            { try { return DateTimeOffset.FromUnixTimeMilliseconds(millis); } catch (ArgumentOutOfRangeException) { } }
            else if (value.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)) return date;
            throw new InvalidDataException(key + Loc.S("usagemetric.must_be_an_iso_time_or"));
        }
        bool Flag(string key)
        {
            var value = item.Get(key);
            if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.False) return false;
            if (value.ValueKind == JsonValueKind.True) return true;
            throw new InvalidDataException(key + Loc.S("usagemetric.must_be_a_boolean_value"));
        }
        var percent = Number("percent", kind == MetricKind.Percent);
        var amount = Number("amount", kind is MetricKind.Balance or MetricKind.Spend);
        var total = Number("total", kind == MetricKind.Count); var used = Number("used", kind == MetricKind.Count);
        var window = Number("window");
        if (window is { } w && (w <= 0 || w > 5256000 || decimal.Truncate(w) != w)) throw new InvalidDataException(Loc.S("usagemetric.window_must_be_a_positive_whole"));
        if (percent < 0 || total < 0 || used < 0 || (kind == MetricKind.Spend && amount < 0)) throw new InvalidDataException(Loc.S("usagemetric.quotas_and_used_amounts_cannot_be"));
        if (kind == MetricKind.Count && total == 0) throw new InvalidDataException(Loc.S("usagemetric.total_must_be_greater_than_0"));
        return new(kind, Short(label)) { Id = item.Get("id").Text() is { Length: > 0 } id ? Short(id) : index.ToString(CultureInfo.InvariantCulture),
            Window = window is { } win ? (int)win : null, Percent = (double?)percent, Amount = amount, Total = total, Used = used,
            Currency = Short(item.Get("currency").Text()), Unit = Short(item.Get("unit").Text()), Unlimited = Flag("unlimited"), AtLeast = Flag("atLeast"), ResetAt = Date("resetAt"), ExpiresAt = Date("expiresAt") };
    }
}
