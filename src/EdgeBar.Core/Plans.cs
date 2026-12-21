using System.Text.Json;
using System.Text.RegularExpressions;

namespace EdgeBar.Core;

public static class PlanParser
{
    public static string Cursor(JsonElement root) => root.Get("membershipType").Text().Trim();

    public static string Antigravity(JsonElement root)
    {
        var status = root.Get("userStatus");
        var tier = status.Get("userTier").Get("name").Text().Trim();
        return tier.Length > 0 ? tier : status.Get("planStatus").Get("planInfo").Get("planName").Text().Trim();
    }

    public static string ClaudeProfile(JsonElement root)
    {
        var account = root.Get("oauthAccount");
        var type = account.Get("organizationType").Text();
        if (ClaudeOrganizationType(type, account.Get("seatTier").Text(), account.Get("userRateLimitTier").Text()) is { Length: > 0 } organization) return organization;
        var plan = ClaudeTier(account.Get("organizationRateLimitTier").Text());
        return plan.Length > 0 ? plan : ClaudePersonalType(type);
    }

    public static string ClaudeTier(string tier, string subscription = "")
    {
        if (ClaudeOrganizationType("claude_" + subscription.Trim().ToLowerInvariant(), "", tier) is { Length: > 0 } organization) return organization;
        if (Regex.IsMatch(tier, @"(?:^|_)claude_(?:max_20x|ultra)$", RegexOptions.CultureInvariant)) return "Ultra";
        var max = Regex.Match(tier, @"(?:^|_)claude_max_(\d+x)$", RegexOptions.CultureInvariant);
        if (!max.Success) return subscription.Trim();
        return max.Groups[1].Value == "5x" ? "Max" : "Max " + max.Groups[1].Value;
    }

    private static string ClaudeOrganizationType(string type, string seat, string tier) => type switch
    {
        "claude_team" => seat switch
        {
            "team_standard" => "Team Standard",
            "team_tier_1" => "Team Premium",
            _ => Regex.IsMatch(tier, @"(?:^|_)claude_max_5x$", RegexOptions.CultureInvariant) ? "Team Premium" : "Team"
        },
        "claude_enterprise" => "Enterprise",
        _ => ""
    };

    public static string ClaudeOrganization(JsonElement root)
    {
        var organization = root.Get("organization");
        var type = organization.Get("organization_type").Text();
        if (ClaudeOrganizationType(type, organization.Get("seat_tier").Text(), organization.Get("rate_limit_tier").Text()) is { Length: > 0 } shared) return shared;
        if (organization.Get("plan_display_name").Text().Trim() is { Length: > 0 } shown) return shown;
        var plan = ClaudeTier(organization.Get("rate_limit_tier").Text());
        return plan.Length > 0 ? plan : ClaudePersonalType(type);
    }

    private static string ClaudePersonalType(string type) => type switch
    {
        "claude_max" => "Max",
        "claude_pro" => "Pro",
        _ => ""
    };

    public static string ReconcileClaude(string signIn, string local)
    {
        signIn = signIn.Trim(); local = local.Trim();
        if (local.Length == 0) return signIn;
        return local;
    }
}
