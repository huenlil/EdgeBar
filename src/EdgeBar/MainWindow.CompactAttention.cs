using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using EdgeBar.Core;
using EdgeBar.Core.Agents;
using EdgeBar.Core.Notices;

namespace EdgeBar;

public partial class MainWindow
{
    private const int AttentionLevels = 4;

    private FrameworkElement? CompactAttention(double scale, int level)
    {
        double summary = level == 0 ? NoticeSummaryMost * CompactMusicLayout.SafeScale(scale) : 0;
        if (Settings.NoticeAgentsMerged) return MergedAttention(scale, level, summary);
        var agents = AgentStrip(scale, words: level <= 1, single: level >= 3);
        var notices = NoticeStrip(scale, single: level >= 3, summary);
        if (agents is null || notices is null) return agents ?? notices;
        double s = CompactMusicLayout.SafeScale(scale), gap = CompactMusicLayout.Whole(8 * s);
        var both = new Grid { Width = agents.Width + gap + notices.Width, Height = Math.Max(agents.Height, notices.Height), Background = Brushes.Transparent };
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        agents.HorizontalAlignment = HorizontalAlignment.Left; agents.VerticalAlignment = VerticalAlignment.Top; agents.Margin = new Thickness(0, CompactLine.Top(both.Height, agents.Height, dpi), 0, 0);
        notices.HorizontalAlignment = HorizontalAlignment.Left; notices.VerticalAlignment = VerticalAlignment.Top; notices.Margin = new Thickness(agents.Width + gap, CompactLine.Top(both.Height, notices.Height, dpi), 0, 0);
        both.Children.Add(agents); both.Children.Add(notices);
        return both;
    }

    private FrameworkElement? MergedAttention(double scale, int level, double summary)
    {
        var sessions = AgentStripContent();
        var (count, apps) = NoticeStripContent();
        _agentStripShown = AgentStripKey(sessions); _noticeStripShown = NoticeStripKey(count, apps);
        _compactAgents = null; _compactNotices = null; _agentElapsed = null;
        var stack = AgentStacks.Of(sessions);
        if (stack is null && count == 0) { StopAgentClock(); return null; }
        double s = CompactMusicLayout.SafeScale(scale), dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var groups = AgentStacks.Group(sessions);
        var items = new List<Func<(FrameworkElement, double)>>();
        void Group(AgentStackGroup group) => items.Add(() => (CompactStacks.State(AgentIcon(group.Session, s), group.Session.State, s, Look, Animates, group.Count), CompactStacks.RingPad(s)));
        foreach (var group in groups.Where(g => AgentStacks.Waits(g.Session))) Group(group);
        if (count > 0)
        {
            if (apps.Count == 0) items.Add(() => (CompactStacks.Bell(CompactStacks.Diameter(s), s, Look), 0));
            foreach (var notice in apps) items.Add(() => (NoticeStripIcon(notice, s), 0));
        }
        foreach (var group in groups.Where(g => !AgentStacks.Waits(g.Session))) Group(group);
        var icons = items.Take(level >= 3 ? 1 : AgentStacks.MaxShown).Select(make => make()).Reverse().ToList();
        var stacked = CompactStacks.Stack(icons, s);
        CompactWords? words = null;
        void Say(string text, string color)
        {
            if (words is null) words = CompactStacks.Words(text, s, color);
            else words.Add(text, CompactMusicLayout.Half(11.5 * s), color, FontWeights.SemiBold);
        }
        string? reserve = null;
        bool waits = stack is { Label: AgentLabel.Approval or AgentLabel.Question or AgentLabel.Waiting };
        var newest = !waits && count > 0 && summary > 0 ? NewestUnread() : null;
        if (waits && level <= 1) Say(AgentWords(stack!), Look.Hex("caution"));
        if (newest is not null && NoticeSummary(newest, s, summary) is { } said) words = NoticeNumber(count, said, s);
        else if (count > 0) Say((words is not null ? "  " : "") + (count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture)), Look.Primary);
        else if (!waits && stack is not null && level <= 1)
        {
            Say(AgentWords(stack), Look.Secondary);
            if (stack.Label == AgentLabel.Elapsed)
            {
                _agentElapsed = words; _agentSince = stack.Front.Since;
                reserve = _agentElapsedPattern = AgentStacks.ElapsedPattern(DateTimeOffset.UtcNow - _agentSince);
            }
        }
        if (_agentElapsed is null) StopAgentClock(); else StartAgentClock();
        var badge = CompactStacks.Row(stacked, words, s, dpi, reserve);
        var lines = new List<string>();
        if (count > 0) lines.Add(Loc.T($"{count} 条未读通知", Loc.Count(count, "unread notice", "unread notices")) + (apps.Count > 0 ? Loc.S("common.text_7") + string.Join(Loc.S("common.text_4"), apps.Select(notice => notice.AppName)) : "") + NoticeSummaryTip(newest));
        lines.AddRange(sessions.Select(session => session.Name + (session.Project.Length > 0 ? " · " + session.Project : "") + " · " + AgentStateName(session.State)));
        string tip = string.Join("\n", lines);
        AutomationProperties.SetName(badge, tip.Replace("\n", Loc.S("common.text_8")));
        _compactNotices = badge;
        return badge;
    }

    private static string AgentWords(AgentStack stack) => stack.Label switch
    {
        AgentLabel.Approval => Loc.S("common.approval"),
        AgentLabel.Question => Loc.S("common.question"),
        AgentLabel.Waiting => Loc.S("mainwindow_agentstrip.waiting", stack.Count),
        AgentLabel.Working => Loc.S("mainwindow_agentstrip.working_2", stack.Count),
        AgentLabel.Elapsed => AgentStacks.Elapsed(DateTimeOffset.UtcNow - stack.Front.Since),
        _ => Loc.S("common.done_2")
    };

    private static double[] ShrinkShares(double lack, IReadOnlyList<(double Whole, double Least)> parts)
    {
        var gives = new double[parts.Count];
        var open = Enumerable.Range(0, parts.Count).Where(i => parts[i].Whole - parts[i].Least > 0).ToList();
        double left = Math.Max(0, lack);
        while (left > 1e-9 && open.Count > 0)
        {
            double whole = open.Sum(i => parts[i].Whole);
            var full = open.Where(i => left * parts[i].Whole / whole >= parts[i].Whole - parts[i].Least - gives[i]).ToList();
            if (full.Count == 0)
            {
                foreach (int i in open) gives[i] += left * parts[i].Whole / whole;
                break;
            }
            foreach (int i in full) { left -= parts[i].Whole - parts[i].Least - gives[i]; gives[i] = parts[i].Whole - parts[i].Least; open.Remove(i); }
        }
        return gives;
    }

    private readonly HashSet<string> _scrollsDone = new(StringComparer.Ordinal);

    private CompactScroll Scrolled(FrameworkElement part, double whole, double height, double window, double scale, string key)
    {
        string kind = key[..(key.IndexOf('|') + 1)];
        _scrollsDone.RemoveWhere(done => done.StartsWith(kind, StringComparison.Ordinal) && done != key);
        var scroll = new CompactScroll(part, whole, height, window, MusicMarquee.Edge * CompactMusicLayout.SafeScale(scale), Animates, _scrollsDone.Contains(key));
        scroll.Finished += () => _scrollsDone.Add(key);
        return scroll;
    }

    private double GivenContentWidth()
        => CompactContentWidth(CollapsedGeometry.Resolve(Settings, EffectiveStyle, MonitorBoundsDip, WorkDip, _pixelsPerDip, null, 0, _scale));
}
