using EdgeBar.Core.Agents;

namespace EdgeBar.Core.Notices;

public enum NoticeFamily { All, Apps, Agents, Mail }

public static class NoticeFamilies
{
    private static readonly string MailPrefix = NoticeKeys.Internal("mail:");

    public static NoticeFamily Of(Notice notice)
    {
        if (AgentKeys.Harness(notice.ReplaceKey) is not null) return NoticeFamily.Agents;
        if (notice.TimeKind == NoticeTimeKind.Mail || notice.Origin == NoticeOrigin.Internal && notice.AppKey.StartsWith(MailPrefix, StringComparison.Ordinal)) return NoticeFamily.Mail;
        return NoticeFamily.Apps;
    }

    public static bool In(Notice notice, NoticeFamily family) => family == NoticeFamily.All || Of(notice) == family;

    public static IReadOnlyList<NoticeFamily> Shown(IEnumerable<Notice> notices, bool agentHooks, bool mailboxes)
    {
        bool agents = agentHooks, mail = mailboxes;
        foreach (var notice in notices)
        {
            if (agents && mail) break;
            switch (Of(notice))
            {
                case NoticeFamily.Agents: agents = true; break;
                case NoticeFamily.Mail: mail = true; break;
            }
        }
        if (!agents && !mail) return [];
        var shown = new List<NoticeFamily> { NoticeFamily.All, NoticeFamily.Apps };
        if (agents) shown.Add(NoticeFamily.Agents);
        if (mail) shown.Add(NoticeFamily.Mail);
        return shown;
    }

    public static NoticeFamily Settle(NoticeFamily chosen, IReadOnlyList<NoticeFamily> shown) => shown.Contains(chosen) ? chosen : NoticeFamily.All;

    public static string Label(NoticeFamily family) => family switch
    {
        NoticeFamily.Apps => Loc.S("noticefamilies.apps"),
        NoticeFamily.Agents => Loc.S("noticefamilies.agents"),
        NoticeFamily.Mail => Loc.S("noticefamilies.mail"),
        _ => Loc.S("common.all")
    };
}
