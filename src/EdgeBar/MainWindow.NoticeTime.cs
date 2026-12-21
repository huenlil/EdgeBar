using System.Windows.Controls;
using EdgeBar.Core;
using EdgeBar.Core.Notices;

namespace EdgeBar;

public partial class MainWindow
{
    private readonly List<(TextBlock Line, Notice Notice)> _liveRows = [];
    private bool _pageLive;

    private TextBlock? NoticeTimeLine(Notice notice, DateTimeOffset now)
    {
        if (NoticeClock.Live(notice.Timing, now, TimeZoneInfo.Local) is not { } words) return null;
        var line = UI.Line(words, 11.5, UI.Reminder);
        line.FontFamily = UI.PanelFont;
        if (NoticeClock.IsLive(notice.Timing, now)) _liveRows.Add((line, notice));
        return line;
    }

    private void WatchPageLive()
    {
        bool live = _liveRows.Count > 0 && _expanded && CurrentPage == PanelPage.Notices;
        if (live == _pageLive) return;
        _pageLive = live;
        if (live) _app.Notices.LiveTick += PageLiveStep; else _app.Notices.LiveTick -= PageLiveStep;
    }

    private void PageLiveStep()
    {
        if (_expanded && CurrentPage == PanelPage.Notices) UpdateLiveLines(DateTimeOffset.UtcNow);
        WatchPageLive();
    }

    private void UpdateLiveLines(DateTimeOffset now)
    {
        foreach (var (line, notice) in _liveRows.ToList())
        {
            if (NoticeClock.Live(notice.Timing, now, TimeZoneInfo.Local) is { } words && line.Text != words) line.Text = words;
            if (!NoticeClock.IsLive(notice.Timing, now)) _liveRows.RemoveAll(row => ReferenceEquals(row.Line, line));
        }
    }
}
