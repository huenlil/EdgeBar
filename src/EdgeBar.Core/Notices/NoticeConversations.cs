using System.Collections.Concurrent;

namespace EdgeBar.Core.Notices;

public static class NoticeConversations
{
    private static readonly ConcurrentDictionary<(string Key, string Name, NoticeOrigin Origin), bool> Chats = new();

    public static bool IsChat(string appKey, string appName, NoticeOrigin origin) =>
        Chats.GetOrAdd((appKey, appName, origin), app => NoticeGlyphs.App(app.Key, app.Name, app.Origin) == NoticeGlyph.Chat);

    public static string Key(Notice notice) =>
        notice.Title.Length > 0 && IsChat(notice.AppKey, notice.AppName, notice.Origin)
            ? notice.AppKey + "\u0001" + notice.Title : "\u0001" + notice.Id;
}
