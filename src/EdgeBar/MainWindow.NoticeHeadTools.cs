using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EdgeBar.Core;
using EdgeBar.Core.Agents;
using EdgeBar.Core.Notices;
using EdgeBar.Native;

namespace EdgeBar;

public partial class MainWindow
{
    private Action? _refreshAllRead;

    private StackPanel HeadTools(NoticeCenter center, bool sessionsHead)
    {
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        tools.Children.Add(UnreadToggle());
        tools.Children.Add(AllReadButton(center, sessionsHead));
        tools.Children.Add(HeadMoreButton(center, sessionsHead));
        return tools;
    }

    private sealed record NoticeScope(List<Notice> Notices, int Unread, List<Notice> Clearable, List<AgentSession> Ended, int Kept)
    {
        public int Cleared => Clearable.Count + Ended.Count;
    }

    private NoticeScope PageScope(NoticeCenter center)
    {
        var filter = NoticeFilter with { UnreadOnly = false };
        var terms = filter.Terms;
        var sessions = PageSessions();
        var chosen = new List<AgentSession>();
        if (filter.Family is NoticeFamily.All or NoticeFamily.Agents)
            foreach (var session in sessions.Values)
                if (ShownRank(session) && (terms.Count == 0 || NoticeSearch.Matches(SessionNotice(session), terms, filter.CodesHidden))) chosen.Add(session);
        var chosenKeys = chosen.Select(SessionNoticeKey).ToHashSet(StringComparer.Ordinal);
        var notices = new List<Notice>();
        var own = new List<Notice>();
        var unreadSessions = new HashSet<string>(StringComparer.Ordinal);
        int unread = 0;
        foreach (var notice in center.Hub.Notices)
        {
            bool fresh = !notice.Viewed || Fresh(notice);
            if (SessionOfHook(notice, sessions) is { } owner)
            {
                string key = SessionNoticeKey(owner);
                if (!chosenKeys.Contains(key)) continue;
                notices.Add(notice);
                if (fresh && unreadSessions.Add(key)) unread++;
                continue;
            }
            if (StatesChosen || !NoticePageFocus.Listed(notice, filter, _freshNotices, terms)) continue;
            notices.Add(notice); own.Add(notice);
            if (fresh) unread++;
        }
        var now = DateTimeOffset.UtcNow;
        var clearable = own.Where(notice => !NoticeHub.KeptByClearing(notice, now)).ToList();
        var ended = chosen.Where(session => session.State is AgentState.Done or AgentState.Idle or AgentState.Ended).ToList();
        return new(notices, unread, clearable, ended, own.Count - clearable.Count + chosen.Count - ended.Count);
    }

    private Button UnreadToggle()
    {
        bool on = NoticeUnread;
        string name = Loc.S("mainwindow_noticeheadtools.unread");
        string? rest = on ? Look.FillSelected : null;
        var words = AgendaDraw.Label(name, 11, on ? Look.Primary : Look.Secondary);
        words.HorizontalAlignment = HorizontalAlignment.Center;
        var face = new Border { CornerRadius = new CornerRadius(6), Background = rest is null ? Brushes.Transparent : UI.Brush(rest), Padding = new Thickness(8, 0, 8, 0), Height = NoticeLines.HeadLine, Child = words };
        words.FitHeight(face, NoticeLines.HeadLine, name);
        var button = new Button { Content = face, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 2, 0), FocusVisualStyle = (Style)Application.Current.FindResource("PanelKeyboardFocus"), Template = NoticeButtonTemplate };
        Feel(button, (over, down) =>
        {
            face.Background = down ? UI.Brush(Look.Hex("pressed")) : rest is not null ? UI.Brush(rest) : over ? UI.Brush(Look.Hex("hover")) : Brushes.Transparent;
            words.Text.Foreground = UI.Brush(on || over ? Look.Primary : Look.Secondary);
        });
        button.Click += (_, _) => { if (on) { NoticeUnread = false; RenderNotices(); } else ShowUnreadOnly(); };
        AutomationProperties.SetName(button, name);
        if (on) AutomationProperties.SetItemStatus(button, Loc.S("mainwindow_noticeheadtools.on"));
        return button;
    }

    private static readonly Geometry AllReadMark = FrozenGeometry("M 18,6 L 7,17 L 2,12 M 22,10 L 14.5,17.5 L 13,16");

    private Button AllReadButton(NoticeCenter center, bool sessions)
    {
        var mark = new Path { Data = AllReadMark, Stroke = UI.Brush(Look.Secondary), StrokeThickness = 2.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        var icon = new Viewbox { Width = 12, Height = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = new Canvas { Width = 24, Height = 24, Children = { mark } } };
        var (button, _) = HeadButton(icon, () => false);
        ToolTipService.SetShowOnDisabled(button, true);
        void Refresh()
        {
            int count = PageScope(center).Unread;
            string name = count == 0 ? (sessions ? Loc.S("mainwindow_noticeheadtools.no_unread_sessions") : Loc.S("mainwindow_noticeheadtools.no_unread_notices"))
                : sessions ? Loc.S("mainwindow_noticeheadtools.mark_all_as_read", count) : Loc.S("mainwindow_noticeheadtools.mark_all_as_read_2", count);
            button.IsEnabled = count > 0;
            button.Opacity = count > 0 ? 1 : .4;
            button.Cursor = count > 0 ? Cursors.Hand : null;
            button.ToolTip = name;
            AutomationProperties.SetName(button, name);
        }
        Refresh();
        _refreshAllRead = Refresh;
        button.Click += (_, _) => MarkScopeRead(center);
        return button;
    }

    private void MarkScopeRead(NoticeCenter center)
    {
        var ids = new List<string>();
        foreach (var notice in PageScope(center).Notices)
        {
            if (_freshNotices.Contains(notice.Id)) _readOnPage[notice.Id] = notice.ReceivedAt;
            if (!notice.Viewed) ids.Add(notice.Id);
        }
        center.Hub.MarkViewed(ids);
        if (NoticeUnread) ShowUnreadOnly(); else RenderNotices();
    }

    private Button HeadMoreButton(NoticeCenter center, bool sessions)
    {
        string name = Loc.S("mainwindow_noticeheadtools.more");
        var glyph = new BrowserLabel { Text = "", FontFamily = NoticeIconFont, FontSize = 12, Foreground = UI.Brush(UI.Secondary), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Button? self = null;
        bool Open() => self is not null && _shelfMenu is { IsOpen: true } open && ReferenceEquals(open.PlacementTarget, self);
        var (button, face) = HeadButton(glyph, Open);
        self = button;
        button.ToolTip = name;
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) =>
        {
            if (Open()) { CloseMenu(); return; }
            var menu = HeadMenu(center, sessions);
            menu.Opened += (_, _) => face.Background = UI.Brush(Look.Hex("pressed"));
            menu.Closed += (_, _) => face.Background = button.IsMouseOver ? UI.Brush(Look.Hex("hover")) : Brushes.Transparent;
            OpenMenu(menu, button, alignRight: true);
        };
        return button;
    }

    internal ContextMenu HeadMenu(NoticeCenter center, bool sessions)
    {
        var menu = NewMenu();
        menu.Items.Add(center.Paused
            ? Item(Loc.S("mainwindow_noticeheadtools.resume_reminders"), () => { center.Pause(null); RenderNotices(); }, HeadMenuIcons.Resume)
            : Item(Loc.S("mainwindow_noticeheadtools.pause_reminders_for_1_hour"), () => { center.Pause(TimeSpan.FromHours(1)); RenderNotices(); }, HeadMenuIcons.Pause));
        if (center.WindowsState != NoticeSourceState.Off && !sessions)
            menu.Items.Add(Item(Loc.S("mainwindow_noticeheadtools.sync_windows_notifications"), () => _ = SyncWindowsNotices(), HeadMenuIcons.Sync));
        menu.Items.Add(Separator());
        var scope = PageScope(center);
        int cleared = scope.Cleared;
        string count = SessionsOnly(sessions, scope) ? Loc.T($"{cleared} 个", cleared.ToString()) : Loc.T($"{cleared} 条", cleared.ToString());
        menu.Items.Add(Item(ClearLabel(sessions, scope), () => ClearScope(center), MenuIcons.Delete, hint: count, danger: true, enabled: cleared > 0));
        return menu;
    }

    private static bool SessionsOnly(bool sessions, NoticeScope scope) => sessions && scope.Clearable.Count == 0;

    private string ClearLabel(bool sessions, NoticeScope scope)
    {
        if (NoticeFilter.Terms.Count > 0) return Loc.S("mainwindow_noticeheadtools.clear_the_notices_found");
        if (SessionsOnly(sessions, scope)) return Loc.S("mainwindow_noticeheadtools.clear_ended_sessions");
        return _noticeFamily switch
        {
            NoticeFamily.Apps => Loc.S("mainwindow_noticeheadtools.clear_app_notices"),
            NoticeFamily.Agents => Loc.S("mainwindow_noticeheadtools.clear_agent_notices"),
            NoticeFamily.Mail => Loc.S("mainwindow_noticeheadtools.clear_mail"),
            _ => Loc.S("mainwindow_noticeheadtools.clear_all_notices")
        };
    }

    private void ClearScope(NoticeCenter center)
    {
        var scope = PageScope(center);
        if (scope.Cleared == 0) return;
        var gone = new List<Notice>(scope.Clearable);
        foreach (var session in scope.Ended)
        {
            center.CloseAsk(AgentKeys.For(session.Harness, session.Id));
            gone.AddRange(SessionHookNotices(session, center.Hub.Notices));
        }
        center.Delete(gone.DistinctBy(notice => notice.Id).ToList());
        foreach (var session in scope.Ended) _app.Agents?.Forget(session);
        _noticeFocus = null; _turnsOf = null; _turnShown = 0;
        int cleared = scope.Cleared, kept = scope.Kept;
        bool sessions = SessionsOnly(_noticeFamily == NoticeFamily.Agents, scope);
        string said = sessions
            ? kept > 0 ? Loc.S("mainwindow_noticeheadtools.cleared_kept_in_progress", cleared, kept) : Loc.S("mainwindow_noticeheadtools.cleared", cleared)
            : kept > 0 ? Loc.S("mainwindow_noticeheadtools.cleared_kept_pending", cleared, kept) : Loc.S("mainwindow_noticeheadtools.cleared_2", cleared);
        ShowNoticeSync(said);
        HoldNoticeSaid();
    }

    private (Button Button, Border Face) HeadButton(UIElement content, Func<bool> held)
    {
        var face = new Border { CornerRadius = new CornerRadius(6), Width = 24, Height = NoticeLines.HeadLine, Background = Brushes.Transparent, Child = content };
        var button = new Button { Content = face, Cursor = Cursors.Hand, FocusVisualStyle = (Style)Application.Current.FindResource("PanelKeyboardFocus"), Template = NoticeButtonTemplate };
        Feel(button, (over, down) => face.Background = down || held() ? UI.Brush(Look.Hex("pressed")) : over ? UI.Brush(Look.Hex("hover")) : Brushes.Transparent);
        return (button, face);
    }

    private static class HeadMenuIcons
    {
        public const string Pause = "M 8,2 A 4,4 0 0 0 14,8 A 6,6 0 1 1 8,2 Z";
        public const string Resume = "M 5,3 V 13 L 13,8 Z";
        public const string Sync = "M 2,8 A 6,6 0 0 1 8,2 A 6.5,6.5 0 0 1 12.5,3.8 L 14,5.3 M 14,2 V 5.3 H 10.7 M 14,8 A 6,6 0 0 1 8,14 A 6.5,6.5 0 0 1 3.5,12.2 L 2,10.7 M 5.3,10.7 H 2 V 14";
    }
}
