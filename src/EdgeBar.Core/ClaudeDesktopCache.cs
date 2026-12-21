using System.Text.Json;

namespace EdgeBar.Core;

public enum ClaudeSignIn { Code, Desktop }
public enum ClaudePlanOrigin { None, Account, SignIn, LocalRecord }

public static class ClaudeSources
{
    public static string Name(ClaudeSignIn signIn) => signIn == ClaudeSignIn.Code ? "Claude Code" : Loc.S("claudedesktopcache.claude_desktop_app");
    public static string Quota(ClaudeSignIn signIn) => Name(signIn) + Loc.S("claudedesktopcache.account_quota");
    public static string Plan(ClaudePlanOrigin origin, ClaudeSignIn signIn) => origin switch
    {
        ClaudePlanOrigin.Account => Loc.S("claudedesktopcache.claude_account"),
        ClaudePlanOrigin.SignIn => Name(signIn) + Loc.S("claudedesktopcache.sign_in_record"),
        ClaudePlanOrigin.LocalRecord => Loc.S("claudedesktopcache.claude_local_account_record"),
        _ => ""
    };
}

public sealed class ClaudeCredential(string token, string plan, ClaudeSignIn signIn, string account = "", string organization = "")
{
    public string Token { get; } = token;
    public string Plan { get; } = plan;
    public ClaudeSignIn SignIn { get; } = signIn;
    public string Source => ClaudeSources.Name(SignIn);
    public string Account { get; } = account;
    public string Organization { get; } = organization;
}

public sealed record ClaudeDesktopState(bool Detected, IReadOnlyList<ClaudeCredential> Credentials, bool ReadFailed = false);

public static class ClaudeDesktopCache
{
    public static IReadOnlyList<ClaudeCredential> Parse(JsonElement cache, string account, DateTimeOffset now)
    {
        if (cache.ValueKind != JsonValueKind.Object) return [];
        var credentials = new List<(ClaudeCredential Credential, int ScopeCount)>();
        foreach (var item in cache.EnumerateObject())
        {
            if (item.Name.StartsWith("acct:", StringComparison.Ordinal) &&
                (account.Length == 0 || !item.Name.StartsWith("acct:" + account + "|", StringComparison.Ordinal))) continue;
            const string host = ":https://api.anthropic.com:";
            var index = item.Name.IndexOf(host, StringComparison.Ordinal);
            if (index < 0) continue;
            var scopes = item.Name[(index + host.Length)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var owner = item.Name[..index];
            var parts = owner[(owner.IndexOf('|') + 1)..].Split(':');
            var organization = parts.Length >= 2 ? parts[^1] : "";
            if (!scopes.Contains("user:profile", StringComparer.Ordinal)) continue;
            var token = item.Value.Get("token").Text();
            var expires = item.Value.Get("expiresAt").Number();
            if (token.Length == 0 || expires is null || expires <= now.ToUnixTimeMilliseconds()) continue;
            credentials.Add((new(token, PlanParser.ClaudeTier(item.Value.Get("rateLimitTier").Text(),
                item.Value.Get("subscriptionType").Text()), ClaudeSignIn.Desktop, account, organization), scopes.Length));
        }
        return credentials.OrderBy(item => item.ScopeCount).Select(item => item.Credential)
            .DistinctBy(item => item.Token).ToList();
    }
}
