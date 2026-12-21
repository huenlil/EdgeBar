using EdgeBar.Protocol;

namespace EdgeBar.Core.Notices;

// The notices as "edgebar-cli notify list" gives them, and which ones a sender may list or remove. The pipe and the WSL link admit
public static class NoticeEntries
{
    public static bool Reachable(Notice notice, bool all) => all || notice.Origin == NoticeOrigin.Cli;

    public static List<NoticeEntry> Of(IEnumerable<Notice> notices, bool all, string? source, bool codes, Func<Notice, bool> shown, Func<Notice, bool> waiting)
    {
        string? name = string.IsNullOrWhiteSpace(source) ? null : source.Trim();
        var entries = notices.Where(n => Reachable(n, all) && (name is null || string.Equals(n.AppName, name, StringComparison.OrdinalIgnoreCase)))
            .Select(n => Entry(n, codes, shown(n), waiting(n))).ToList();
        entries.Sort(NoticeProtocol.ListOrder);
        return entries;
    }

    private static NoticeEntry Entry(Notice notice, bool codes, bool shown, bool waiting)
    {
        var words = NoticeCodes.Words(notice, codes);
        return new()
        {
            Id = notice.Id, Origin = Origin(notice), Source = notice.AppName, Distro = notice.Distro, Key = notice.ReplaceKey,
            Title = words.Title, Body = words.Body, Context = notice.Context.Length > 0 ? notice.Context : null,
            Category = notice.Category.ToString().ToLowerInvariant(), Kind = notice.TimeKind == NoticeTimeKind.None ? null : notice.TimeKind.ToString().ToLowerInvariant(),
            ReceivedAt = notice.ReceivedAt, Unread = !notice.Viewed, Shown = shown, Waiting = waiting, Closed = !notice.SourcePresent
        };
    }

    private static string Origin(Notice notice) => notice.Origin switch
    {
        NoticeOrigin.Internal => "edgebar",
        var origin => origin.ToString().ToLowerInvariant()
    };
}
