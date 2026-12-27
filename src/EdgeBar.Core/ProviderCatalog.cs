using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdgeBar.Core;

public static class ProviderCatalog
{
    public static readonly ProviderId[] BuiltIns = [ProviderId.Claude, ProviderId.Codex, ProviderId.Antigravity, ProviderId.Cursor];
    public static readonly ProviderId[] AutomaticSources = [.. BuiltIns, ProviderId.GrokBot, ProviderId.OpenCode, ProviderId.CommandCode, ProviderId.Muse];
    public static readonly ProviderId[] Sources = [.. AutomaticSources, ProviderId.OpenCodeGo, ProviderId.CommandCodeApi, ProviderId.OpenRouter, ProviderId.Custom];
    public static readonly ProviderId[] UsageSources = [.. BuiltIns, ProviderId.OpenCode, ProviderId.Pi, ProviderId.Hermes, ProviderId.CommandCode];
    public static bool IsBuiltIn(ProviderId id) => AutomaticSources.Contains(id);
    public static bool IsUsageSource(ProviderId id) => UsageSources.Contains(id);
    public static string UsageTip(ProviderId? id) => id is { } some ? UsageTip(some) : Loc.S("providercatalog.no_usage_tip");
    public static string UsageTip(ProviderId id) => id switch
    {
        ProviderId.Pi => Loc.S("providercatalog.local_pi_sessions_all_providers"),
        ProviderId.Hermes => Loc.S("providercatalog.hermes_agent_cli_desktop_app_all"),
        ProviderId.Claude => Loc.S("providercatalog.claude_code_claude_desktop_app"),
        ProviderId.Codex => Loc.S("providercatalog.codex_desktop_app_codex_cli"),
        ProviderId.Antigravity => Loc.S("providercatalog.antigravity_desktop_app_antigravity_cli"),
        ProviderId.OpenCode => Loc.S("providercatalog.opencode_cli_desktop_app"),
        ProviderId.CommandCode => Loc.S("providercatalog.command_code_cli_desktop_app"),
        ProviderId.Cursor => Loc.S("providercatalog.cursor_account_usage_including_other_dev"),
        _ => Name(id)
    };
    public static string QuotaDescription(ProviderId id) => id switch
    {
        ProviderId.Antigravity => Loc.S("providercatalog.read_from_the_running_antigravity_deskto"),
        ProviderId.GrokBot => Loc.S("providercatalog.only_the_weekly_allowance_of_the"),
        ProviderId.OpenCode => Loc.S("providercatalog.the_opencode_go_allowance_of_the"),
        ProviderId.CommandCode => Loc.S("providercatalog.the_plan_quota_of_the_account"),
        ProviderId.CommandCodeApi => Loc.S("providercatalog.the_command_code_plan_quota_of"),
        ProviderId.OpenCodeGo => Loc.S("providercatalog.the_opencode_go_allowance_of_the_2"),
        ProviderId.OpenRouter => Loc.S("providercatalog.the_balance_of_the_account_the"),
        ProviderId.Muse => Loc.S("providercatalog.muse_description"),
        _ => ""
    };
    public static string UsageName(ProviderId? id) => id is { } some ? Name(some) : Loc.S("providercatalog.no_usage");
    public static string UsageName(ProviderId id) => Name(id);
    public static string QuotaTip(ProviderId id) => Loc.S("providercatalog.quota_source") + Name(id) + (QuotaDescription(id) is { Length: > 0 } text ? "\n" + text : "");
    public static string Group(ProviderId id) => IsBuiltIn(id) ? Loc.S("providercatalog.read_automatically") : Loc.S("providercatalog.entered_by_hand");
    public static string Name(ProviderId id) => id switch
    {
        ProviderId.GrokBot => "Grok Bot", ProviderId.OpenCode => "OpenCode", ProviderId.OpenCodeGo => "OpenCode Go",
        ProviderId.CommandCode => "Command Code", ProviderId.CommandCodeApi => "Command Code API",
        ProviderId.OpenRouter => "OpenRouter", ProviderId.Custom => Loc.S("common.custom"),
        _ => id.ToString()
    };
    public static string Key(ProviderId id) => id switch
    {
        ProviderId.OpenCodeGo => "opencode-go", ProviderId.CommandCodeApi => "commandcode-api",
        _ => id.ToString().ToLowerInvariant()
    };
    public static bool HasOnlineSwitch(ProviderId id) => id is ProviderId.Claude or ProviderId.Codex or ProviderId.GrokBot;
    public const string LocalQuota = "local";
    public static bool ReadsLocalQuota(AppEntry entry) => HasOnlineSwitch(entry.QuotaSource) && !entry.QuotaOnline;
    public static bool HasAccountBalance(ProviderId id) => id is ProviderId.OpenRouter;
    public static bool HasLogin(ProviderId id) => id is ProviderId.Muse;
    public static bool NeedsAkSk(ProviderId id) => false;
    public static bool IsAccountBalance(UsageMetric metric) => metric is { Kind: MetricKind.Balance, Label: "账户余额", Total: null };
    public static string ConfigurationKey(AppEntry entry) => Hash(JsonSerializer.Serialize(new { entry.QuotaSource, entry.Site, entry.Script, entry.SecretRevision }))
        + (ReadsLocalQuota(entry) ? ":" + LocalQuota : "") + (entry.AllowHttp ? ":" + HttpAllowed : "");
    public static string RequestKey(AppEntry entry, string secret) => Hash(JsonSerializer.Serialize(new { entry.QuotaSource, entry.Site, entry.Script, secret }))
        + (entry.AllowHttp ? ":" + HttpAllowed : "");
    private const string HttpAllowed = "http";
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static readonly string[] FrontendPages = ["console", "dashboard", "panel", "login", "pricing", "keys"];
    public static string NormalizeSite(string site, bool removeV1 = true)
    {
        site = site.Trim().TrimEnd('/');
        if (removeV1 && Uri.TryCreate(site, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            int page = Array.FindIndex(segments, s => FrontendPages.Contains(s, StringComparer.OrdinalIgnoreCase));
            if (page >= 0) site = uri.GetLeftPart(UriPartial.Authority) + string.Concat(segments[..page].Select(s => "/" + s));
        }
        if (removeV1 && site.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) site = site[..^3].TrimEnd('/');
        return site;
    }
    public static bool NeedsSite(ProviderId id) => id is ProviderId.Custom;
    public static Uri ValidateUrl(string url, bool allowHttp = false)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") ||
            uri.UserInfo.Length > 0 || uri.Fragment.Length > 0 || string.IsNullOrEmpty(uri.Host))
            throw new InvalidDataException(allowHttp
                ? Loc.S("providercatalog.enter_a_valid_http_or_https")
                : Loc.S("providercatalog.enter_a_valid_https_site_address"));
        if (NeedsHttps(uri, allowHttp)) throw new InvalidDataException(HttpsRequired);
        return uri;
    }
    public static bool NeedsHttps(Uri uri, bool allowHttp = false) => !allowHttp && uri.Scheme == Uri.UriSchemeHttp && !IsLoopback(uri);
    private static bool IsLoopback(Uri uri) => uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
    public static string HttpsRequired => Loc.S("providercatalog.use_https_http_is_only_for");
}

public sealed class QuotaSourceConverter : JsonConverter<ProviderId>
{
    public override ProviderId Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var id) && Enum.IsDefined((ProviderId)id)) return (ProviderId)id;
        if (reader.TokenType == JsonTokenType.String)
        {
            var key = reader.GetString();
            foreach (var source in ProviderCatalog.Sources)
                if (string.Equals(key, ProviderCatalog.Key(source), StringComparison.OrdinalIgnoreCase) || string.Equals(key, source.ToString(), StringComparison.OrdinalIgnoreCase)) return source;
        }
        return (ProviderId)(-1);
    }
    public override void Write(Utf8JsonWriter writer, ProviderId value, JsonSerializerOptions options) => writer.WriteStringValue(ProviderCatalog.Key(value));
}
