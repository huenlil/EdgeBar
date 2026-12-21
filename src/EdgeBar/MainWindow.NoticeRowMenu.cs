using System.Windows;
using System.Windows.Controls;
using EdgeBar.Core;
using EdgeBar.Core.Agents;
using EdgeBar.Core.Notices;

namespace EdgeBar;

public partial class MainWindow
{
    private string? _keptUnread;

    private ContextMenu? RowMenu(Notice notice)
    {
        var center = _app.Notices;
        var menu = NewMenu();
        if (IsSession(notice))
        {
            if (SessionOf(notice) is not { } session) return null;
            menu.Items.Add(Item(Loc.S("mainwindow_noticerowmenu.show_the_turns"), () => ShowTurnsOf(notice, session), RowMenuIcons.Turns));
            menu.Items.Add(Separator());
            menu.Items.Add(Item(RowDeleteName(notice), () => ForgetSession(session, center), MenuIcons.Delete, danger: true));
            return menu;
        }
        var members = RowMembers(notice);

        if (center.CanOpen(notice))
            menu.Items.Add(Item(Loc.S("mainwindow_noticerowmenu.open_app"), () => _ = OpenFromPage(notice), MenuIcons.Open));
        if (CopyText(notice, members) is { Length: > 0 } text)
            menu.Items.Add(Item(Loc.S("mainwindow_noticerowmenu.copy_text"), () => CopyWords(text), MenuIcons.Copy));
        if (!ConversationOf(notice).Fresh)
            menu.Items.Add(Item(Loc.S("mainwindow_noticerowmenu.mark_as_unread"), () => MarkRowUnread(notice), RowMenuIcons.Unread));
        if (NoticeTodoOffer(notice) is { } todo)
        {
            menu.Items.Add(Item(Loc.S("common.add_event"), () => AddEventFromRow(notice), RowMenuIcons.AddEvent));
            menu.Items.Add(Item(Loc.S("mainwindow_noticeagenda.add_to_to_dos"), () => AddNoticeTodo(notice, todo), RowMenuIcons.AddTodo));
        }

        var source = SourceItems(notice, center);
        if (source.Count > 0)
        {
            if (menu.Items.Count > 0) menu.Items.Add(Separator());
            foreach (var item in source) menu.Items.Add(item);
        }

        if (menu.Items.Count > 0) menu.Items.Add(Separator());
        menu.Items.Add(Item(RowDeleteName(notice), () => DeleteRow(members), MenuIcons.Delete, danger: true));
        return menu;
    }

    private void ShowTurnsOf(Notice notice, AgentSession session)
    {
        _noticeFocus = notice.Id;
        _turnsOf = SessionNoticeKey(session); _turnShown = 0;
        RenderNotices();
    }

    private List<Notice> RowMembers(Notice notice)
    {
        string conversation = Conversation(notice);
        var members = _app.Notices.Hub.Notices.Where(n => Conversation(n) == conversation).ToList();
        return members.Count == 0 ? [notice] : members;
    }

    private string RowDeleteName(Notice notice)
    {
        if (IsSession(notice)) return Loc.S("mainwindow_noticerowmenu.delete_this_session_from_the_list");
        int count = RowMembers(notice).Count;
        return count > 1 ? Loc.S("mainwindow_noticerowmenu.delete_this_conversation_s_notices", count) : Loc.S("mainwindow_noticerowmenu.delete_this_notice");
    }

    private void DeleteFromRow(Notice notice)
    {
        if (IsSession(notice)) { if (SessionOf(notice) is { } session) ForgetSession(session, _app.Notices); return; }
        DeleteRow(RowMembers(notice));
    }

    private void DeleteRow(List<Notice> members)
    {
        var center = _app.Notices;
        bool focused = _noticeFocus is { } id && members.Any(member => member.Id == id);
        center.Delete(members);
        if (focused) _noticeFocus = null;
        RenderNotices();
    }

    private void MarkRowUnread(Notice notice)
    {
        var center = _app.Notices;
        string conversation = Conversation(notice);
        var newest = center.Hub.Notices.FirstOrDefault(n => Conversation(n) == conversation) ?? notice;
        _readOnPage.Remove(newest.Id);
        _freshNotices.Add(newest.Id);
        if (FocusedNotice(center) is { } focus && Conversation(focus) == conversation) _keptUnread = conversation;
        center.Hub.MarkUnviewed(newest.Id);
        RenderNotices();
    }

    private void AddEventFromRow(Notice notice)
    {
        if (FocusedNotice(_app.Notices) is not { } focus || Conversation(focus) != Conversation(notice)) PickNotice(notice);
        OpenNoticeForm(notice);
    }

    private List<MenuItem> SourceItems(Notice notice, NoticeCenter center)
    {
        var settings = _app.Settings;
        string key = notice.AppKey;
        var page = NoticeSourceRules.PageOf(settings, key, NoticeSourceRules.AgentSource(center.Hub.KnownApps, key));
        if (page == NoticeSourcePage.None) return [];
#if !ENABLE_MAIL
        if (page == NoticeSourcePage.Mail) return [];
#endif
        bool mail = page == NoticeSourcePage.Mail;
        string name = SourceName(notice, center);
        string shown = Cut(name);
        bool receives = NoticeSourceRules.Receives(settings, key), island = NoticeSourceRules.OnIsland(settings, key);
        var items = new List<MenuItem>();
        if (receives)
            items.Add(island
                ? Item(mail ? Loc.S("mainwindow_noticerowmenu.keep_this_mailbox_s_mail_off") : Loc.S("mainwindow_noticerowmenu.keep_off_the_island", shown),
                    () => ChangeSource(key, s => NoticeSourceRules.SetOnIsland(s, key, name, false),
                        mail ? Loc.S("mainwindow_noticerowmenu.this_mailbox_s_mail_no_longer") : Loc.S("mainwindow_noticerowmenu.no_longer_shows_on_the_island", shown)),
                    RowMenuIcons.IslandOff)
                : Item(mail ? Loc.S("mainwindow_noticerowmenu.show_this_mailbox_s_mail_on") : Loc.S("mainwindow_noticerowmenu.show_on_the_island", shown),
                    () => ChangeSource(key, s => NoticeSourceRules.SetOnIsland(s, key, name, true),
                        mail ? Loc.S("mainwindow_noticerowmenu.this_mailbox_s_mail_shows_on") : Loc.S("mainwindow_noticerowmenu.shows_on_the_island_again", shown)),
                    RowMenuIcons.Island));
        items.Add(receives
            ? Item(mail ? Loc.S("mainwindow_noticerowmenu.stop_receiving_this_mailbox") : Loc.S("mainwindow_noticerowmenu.stop_receiving", shown),
                () => ChangeSource(key, s => NoticeSourceRules.SetReceives(s, key, name, false),
                    mail ? Loc.S("mainwindow_noticerowmenu.stopped_receiving_this_mailbox") : Loc.S("mainwindow_noticerowmenu.stopped_receiving", shown)),
                RowMenuIcons.Stop)
            : Item(mail ? Loc.S("mainwindow_noticerowmenu.receive_this_mailbox_again") : Loc.S("mainwindow_noticerowmenu.receive_again", shown),
                () => ChangeSource(key, s => NoticeSourceRules.SetReceives(s, key, name, true),
                    mail ? Loc.S("mainwindow_noticerowmenu.receiving_this_mailbox_again") : Loc.S("mainwindow_noticerowmenu.receiving_again", shown)),
                RowMenuIcons.Receive));
        items.Add(Item(mail ? Loc.S("mainwindow_noticerowmenu.mailbox_settings") : Loc.S("mainwindow_noticerowmenu.notice_settings", shown), () => OpenSourceSettings(key, name, mail), RowMenuIcons.Settings));
        return items;
    }

    private static string SourceName(Notice notice, NoticeCenter center)
    {
        var settings = center.Settings;
        if (settings.NoticeRule(notice.AppKey) is { Name.Length: > 0 } rule) return rule.Name;
        if (center.Hub.KnownApps.FirstOrDefault(app => app.Key == notice.AppKey) is { Name.Length: > 0 } known) return known.Name;
        return notice.AppName.Length > 0 ? notice.AppName : notice.AppKey;
    }

    private const double SourceNameWidth = 120;

    private string Cut(string text)
    {
        const double size = 12;
        if (TextWidth(text, size, FontWeights.Normal) <= SourceNameWidth) return text;
        var starts = System.Globalization.StringInfo.ParseCombiningCharacters(text);
        for (int count = starts.Length - 1; count > 0; count--)
        {
            string kept = text[..starts[count]] + NoticeSearch.Ellipsis;
            if (TextWidth(kept, size, FontWeights.Normal) <= SourceNameWidth) return kept;
        }
        return NoticeSearch.Ellipsis;
    }

    private void ChangeSource(string key, Action<AppSettings> change, string said)
    {
        var settings = _app.Settings.Copy();
        change(settings);
        _app.UpdateSettings(settings);
        _app.NoticeSourcesChanged();
        ShowNoticeSync(said);
        HoldNoticeSaid();
    }

    private void OpenSourceSettings(string key, string name, bool mail)
    {
        if (!mail && _app.Settings.NoticeRule(key) is null)
        {
            var settings = _app.Settings.Copy();
            NoticeSourceRules.List(settings, key, name);
            _app.UpdateSettings(settings);
        }
        _app.OpenNoticeSource(key, mail ? SettingsWindow.MailSettingsPage : SettingsWindow.NoticeAppsSettingsPage);
    }

    private static class RowMenuIcons
    {
        public const string Unread = "M 13.5,7.5 V 12 A 1.5,1.5 0 0 1 12,13.5 H 3.5 A 1.5,1.5 0 0 1 2,12 V 5 A 1.5,1.5 0 0 1 3.5,3.5 H 9 M 2,5 L 7.75,9 L 10.5,7.1 M 11,4 A 2,2 0 1 0 15,4 A 2,2 0 1 0 11,4 Z";
        public const string AddEvent = "M 5,1.5 V 3.5 M 11,1.5 V 3.5 M 8,13.5 H 4 A 1.5,1.5 0 0 1 2.5,12 V 4 A 1.5,1.5 0 0 1 4,2.5 H 12 A 1.5,1.5 0 0 1 13.5,4 V 8 M 2.5,6.5 H 13.5 M 12,10 V 15 M 9.5,12.5 H 14.5";
        public const string AddTodo = "M 2.5,4 H 11.5 M 2.5,8 H 11.5 M 2.5,12 H 7.5 M 12,10 V 15 M 9.5,12.5 H 14.5";
        public const string Island = "M 2.3,12.3 H 13.7 M 3.5,12.3 V 6 A 4.5,4.5 0 0 1 12.5,6 V 12.3 M 6.4,13 A 1.6,1.6 0 0 0 9.6,13";
        public const string IslandOff = "M 2.3,12.3 H 13.7 M 3.5,12.3 V 6 A 4.5,4.5 0 0 1 12.5,6 V 12.3 M 6.4,13 A 1.6,1.6 0 0 0 9.6,13 M 1.5,1.5 L 14.5,14.5";
        public const string Stop = "M 2.5,8 A 5.5,5.5 0 1 1 13.5,8 A 5.5,5.5 0 1 1 2.5,8 Z M 4.1,4.1 L 11.9,11.9";
        public const string Receive = "M 2.5,8 A 5.5,5.5 0 1 1 13.5,8 A 5.5,5.5 0 1 1 2.5,8 Z M 5.5,8.2 L 7.2,9.9 L 10.6,6.3";
        public const string Settings = "M 2,4.5 H 7 M 10,4.5 H 14 M 7,3 V 6 M 2,11.5 H 5 M 8,11.5 H 14 M 5,10 V 13";
        public const string Turns = "M 2.5,8 A 5.5,5.5 0 1 0 4.1,4.1 L 2.5,5.7 M 2.5,2.5 V 5.7 H 5.7 M 8,5 V 8 L 10,9.5";
    }
}
