using EdgeBar.Core.Mail;

namespace EdgeBar.Core.Notices;

public enum NoticeSourcePage { None, Apps, Mail }

public static class NoticeSourceRules
{
    public static NoticeSourcePage PageOf(AppSettings settings, string appKey, bool agent)
    {
        if (MailAccountOf(settings, appKey) is not null) return NoticeSourcePage.Mail;
        if (agent) return NoticeSourcePage.None;
        return NoticeKeys.OnAppList(appKey) || ProgramSource(appKey) ? NoticeSourcePage.Apps : NoticeSourcePage.None;
    }

    public static bool AgentSource(IEnumerable<NoticeKnownApp> known, string appKey)
        => known.Any(app => app.Key == appKey && app.Agent) || Agents.AgentHarnesses.All.Any(harness => appKey == NoticeKeys.Cli(null, harness.Name));

    public static bool ProgramSource(string appKey) => appKey.StartsWith("cli:", StringComparison.Ordinal) || appKey.StartsWith("wsl:", StringComparison.Ordinal);

    public static MailAccount? MailAccountOf(AppSettings settings, string appKey) => settings.MailAccounts.FirstOrDefault(account => account.AppKey == appKey);

    public static void Edit(AppSettings settings, string appKey, string name, Action<NoticeAppRule> edit)
    {
        var rule = settings.NoticeRule(appKey);
        if (rule is null) { rule = new NoticeAppRule { Key = appKey, Name = name }; settings.NoticeApps.Add(rule); }
        edit(rule);
        if (!NoticeKeys.OnAppList(appKey) && !ProgramSource(appKey) && rule.Enabled && rule.Level == NoticeLevel.Auto && rule.Styles is null && rule.SavedStyles is null)
            settings.NoticeApps.Remove(rule);
    }

    public static bool Receives(AppSettings settings, string appKey)
        => MailAccountOf(settings, appKey) is { } account ? account.Enabled : settings.NoticeReceives(appKey);

    public static void SetReceives(AppSettings settings, string appKey, string name, bool receives)
    {
        if (MailAccountOf(settings, appKey) is { } account) account.Enabled = receives;
        else Edit(settings, appKey, name, rule => rule.Enabled = receives);
    }

    public static bool OnIsland(AppSettings settings, string appKey) => settings.NoticeRule(appKey)?.Level != NoticeLevel.Silent;

    public static void SetOnIsland(AppSettings settings, string appKey, string name, bool onIsland)
        => Edit(settings, appKey, name, rule => rule.Level = onIsland ? NoticeLevel.Auto : NoticeLevel.Silent);

    public static void List(AppSettings settings, string appKey, string name)
    {
        if (settings.NoticeRule(appKey) is null && (NoticeKeys.OnAppList(appKey) || ProgramSource(appKey)))
            settings.NoticeApps.Add(new NoticeAppRule { Key = appKey, Name = name });
    }
}
