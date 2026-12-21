using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using EdgeBar.Core;
using EdgeBar.Core.Notices;
using EdgeBar.Native;

namespace EdgeBar;

public partial class MainWindow
{
    private const int NoticeStripApps = 5;
    private const double NoticeSummaryMost = 220;
    private FrameworkElement? _compactNotices;
    private string _noticeStripShown = "";
    private readonly HashSet<string> _noticeStripIcons = new(StringComparer.Ordinal);
    private readonly HashSet<string> _agentStripIcons = new(StringComparer.Ordinal);

    private (int Count, List<Notice> Apps) NoticeStripContent(int? knownCount = null)
    {
        if (_app.Notices is not { } center || !Settings.ShowsNotices(EffectiveStyle)) return (0, []);
        var hub = center.Hub;
        int count = knownCount ?? UnreadCount(hub);
        if (count == 0) return (0, []);
        var apps = Settings.NoticeStripIcons
            ? hub.Notices.Where(notice => !notice.Viewed).DistinctBy(notice => notice.Call ? "call:" + notice.Id : notice.AppKey, StringComparer.Ordinal)
                .OrderByDescending(notice => notice.Call).Take(NoticeStripApps).ToList()
            : [];
        return (count, apps);
    }

    private string NoticeStripKey(int count, List<Notice> apps)
        => count + "|" + string.Join('|', apps.Select(notice => notice.AppKey + "/" + notice.IconRef + (notice.Call ? "/call" + notice.SourcePresent : "")))
            + (count > 0 && NewestUnread() is { } newest ? "|" + newest.Id + "/" + newest.Title + "/" + newest.Body + "/" + newest.SourcePresent + "/" + Settings.CodesHidden : "");

    private Notice? NewestUnread()
    {
        if (!Settings.NoticeStripSummary || _app.Notices is not { } center) return null;
        var notices = center.Hub.Notices;
        return notices.FirstOrDefault(notice => !notice.Viewed && notice.Call) ?? notices.FirstOrDefault(notice => !notice.Viewed);
    }

    private CompactWords? NoticeSummary(Notice notice, double s, double most)
    {
        var (title, body) = NoticeText.Presented(notice, Settings.CodesHidden ? CodeMask.Dots : CodeMask.Off);
        string bodyColor = Look.Secondary;
        if (notice.Call)
        {
            body = notice.SourcePresent ? Loc.S("mainwindow_noticestrip.calling") : Loc.S("mainwindow_noticestrip.missed_call");
            bodyColor = Look.Hex(notice.SourcePresent ? "success" : "danger");
        }
        if (body.Length > 0 && string.Equals(title.Trim(), notice.AppName.Trim(), StringComparison.OrdinalIgnoreCase)) title = "";
        if (title.Length == 0 && body.Length == 0) return null;
        double size = CompactMusicLayout.Half(11.5 * s);
        var words = new CompactWords(title, size, Look.Primary, FontWeights.SemiBold);
        words.Add(title.Length > 0 && body.Length > 0 ? "  " : "", size, Look.Primary);
        words.Add(body, size, bodyColor);
        if (words.WordsWidth > most)
        {
            words.TrimRun(0, Math.Max(most * .45, most - words.RunWidth(1) - words.RunWidth(2)));
            words.TrimRun(2, most - words.RunWidth(0) - words.RunWidth(1));
            if (words.RunWidth(2) == 0) words.TrimRun(1, 0);
        }
        return words;
    }

    private CompactWords? NoticeNumber(int count, CompactWords? summary, double s)
    {
        string number = count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);
        if (summary is null) return CompactStacks.Words(number, s, Look.Primary);
        if (count > 1) summary.Add("  " + number, CompactMusicLayout.Half(11.5 * s), Look.Primary, FontWeights.SemiBold);
        return summary;
    }

    private string NoticeSummaryTip(Notice? notice)
    {
        if (notice is null) return "";
        var (title, body) = NoticeText.Presented(notice, Settings.CodesHidden ? CodeMask.Spoken : CodeMask.Off);
        return Loc.S("mainwindow_noticestrip.newest") + title + (body.Length > 0 ? Loc.S("common.text_5") + body : "");
    }

    private void NoticeStripChanged(int? knownCount = null)
    {
        UpdateLineDot();
        if (_expanded || _islandCovered || !Settings.ShowsNotices(EffectiveStyle)) return;
        var (count, apps) = NoticeStripContent(knownCount);
        if (NoticeStripKey(count, apps) != _noticeStripShown) RenderCompact();
    }

    private void NoticeStripIconLoaded(string iconRef)
    {
        if (!_expanded && (_compactNotices is not null && _noticeStripIcons.Contains(iconRef)
            || _compactAgents is not null && _agentStripIcons.Contains(iconRef)))
            RenderCompact();
    }

    private FrameworkElement? NoticeStrip(double scale, bool single = false, double summary = 0)
    {
        _noticeStripIcons.Clear();
        var (count, apps) = NoticeStripContent();
        _noticeStripShown = NoticeStripKey(count, apps); _compactNotices = null;
        if (count == 0) return null;
        double s = CompactMusicLayout.SafeScale(scale), dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var marks = new List<FrameworkElement>();
        if (apps.Count == 0) marks.Add(CompactStacks.Bell(CompactStacks.Diameter(s), s, Look));
        else foreach (var notice in (single ? apps.Take(1) : apps).Reverse()) marks.Add(NoticeStripIcon(notice, s));
        var stack = CompactStacks.Stack([.. marks.Select(mark => (mark, 0.0))], s);
        var newest = summary > 0 ? NewestUnread() : null;
        var number = NoticeNumber(count, newest is null ? null : NoticeSummary(newest, s, summary), s);
        var badge = CompactStacks.Row(stack, number, s, dpi);
        string tip = Loc.T($"{count} 条未读通知", Loc.Count(count, "unread notice", "unread notices")) + (apps.Count > 0 ? Loc.S("common.text_7") + string.Join(Loc.S("common.text_4"), apps.Select(notice => notice.AppName)) : "")
            + NoticeSummaryTip(newest);
        AutomationProperties.SetName(badge, tip);
        _compactNotices = badge;
        return badge;
    }

    private FrameworkElement NoticeStripIcon(Notice notice, double s)
    {
        double size = CompactStacks.Diameter(s);
        if (notice.Call)
        {
            return CompactStacks.Call(size, s, Look, notice.SourcePresent, animate: false);
        }
        if (QuotaNotices.IslandMark(notice, Settings, Look, size) is { } quota) return quota;
        if (notice.IconRef is { } iconRef) _noticeStripIcons.Add(iconRef);
        var image = _app.Notices.Icons.Get(notice.IconRef, out _);
        var accent = PanelTheme.Readable(_app.Notices.Icons.AccentFor(notice, Settings.NoticeRule(notice.AppKey)));
        return CompactStacks.Icon(image, size, s, Look, notice.AppName, accent, notice.IconRef);
    }

    private bool PointerOnNotices() => PointerOnPart(_compactNotices);

    private static bool PointerOnPart(FrameworkElement? part)
    {
        if (part is not { IsVisible: true } || PresentationSource.FromVisual(part) is null) return false;
        var rect = new Rect(part.PointToScreen(new Point()), part.PointToScreen(new Point(part.ActualWidth, part.ActualHeight)));
        rect.Inflate(4, 6);
        return rect.Contains(WindowsHost.Cursor());
    }
}
