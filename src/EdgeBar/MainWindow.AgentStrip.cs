using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Core.Agents;

namespace EdgeBar;

public partial class MainWindow
{
    private FrameworkElement? _compactAgents;
    private string _agentStripShown = "";
    private bool _agentsSubscribed;
    private CompactWords? _agentElapsed;
    private DateTimeOffset _agentSince;
    private string _agentElapsedPattern = "";
    private DispatcherTimer? _agentClock;

    private IReadOnlyList<AgentSession> AgentStripContent()
        => _app.Agents is { } agents && Settings.ShowsAgents(EffectiveStyle) ? agents.Active : [];

    private static string AgentStripKey(IReadOnlyList<AgentSession> sessions)
        => string.Join('|', sessions.Select(s => s.Key + "/" + s.State + "/" + s.Since.UtcTicks + "/" + s.Icon));

    private void SubscribeAgents()
    {
        if (_agentsSubscribed || _app.Agents is null) return;
        _agentsSubscribed = true;
        _app.Agents.Changed += AgentStripChanged;
    }

    private void UnsubscribeAgents()
    {
        if (_agentsSubscribed && _app.Agents is not null) _app.Agents.Changed -= AgentStripChanged;
        _agentsSubscribed = false;
        StopAgentClock();
    }

    private void AgentStripChanged()
    {
        if (_expanded || _islandCovered) return;
        if (AgentStripKey(AgentStripContent()) != _agentStripShown) RenderCompact();
    }

    internal static string AgentStateName(AgentState state) => state switch
    {
        AgentState.Approval => Loc.S("common.approval"),
        AgentState.Question => Loc.S("common.question"),
        AgentState.Working => Loc.S("mainwindow_agentstrip.working"),
        AgentState.Started => Loc.S("mainwindow_agentstrip.started"),
        AgentState.Done => Loc.S("common.done_2"),
        AgentState.Idle => Loc.S("mainwindow_agentstrip.idle"),
        _ => Loc.S("mainwindow_agentstrip.history")
    };

    private FrameworkElement? AgentStrip(double scale, bool words = true, bool single = false)
    {
        _agentStripIcons.Clear();
        var sessions = AgentStripContent();
        _agentStripShown = AgentStripKey(sessions); _compactAgents = null; _agentElapsed = null;
        if (AgentStacks.Of(sessions) is not { } stack) { StopAgentClock(); return null; }
        double s = CompactMusicLayout.SafeScale(scale), dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        IReadOnlyList<AgentStackGroup> shown = single ? [stack.Shown[^1]] : stack.Shown;
        var stacked = CompactStacks.Stack([.. shown.Select(group => (CompactStacks.State(AgentIcon(group.Session, s), group.Session.State, s, Look, Animates, group.Count), CompactStacks.RingPad(s)))], s);
        CompactWords? text = null;
        string? reserve = null;
        bool waits = stack.Label is AgentLabel.Approval or AgentLabel.Question or AgentLabel.Waiting;
        if (words)
        {
            string said = stack.Label switch
            {
                AgentLabel.Approval => Loc.S("common.approval"),
                AgentLabel.Question => Loc.S("common.question"),
                AgentLabel.Waiting => Loc.S("mainwindow_agentstrip.waiting", stack.Count),
                AgentLabel.Working => Loc.S("mainwindow_agentstrip.working_2", stack.Count),
                AgentLabel.Elapsed => AgentStacks.Elapsed(DateTimeOffset.UtcNow - stack.Front.Since),
                _ => Loc.S("common.done_2")
            };
            text = CompactStacks.Words(said, s, waits ? Look.Hex("caution") : Look.Secondary);
            if (stack.Label == AgentLabel.Elapsed)
            {
                _agentElapsed = text; _agentSince = stack.Front.Since;
                reserve = _agentElapsedPattern = AgentStacks.ElapsedPattern(DateTimeOffset.UtcNow - _agentSince);
            }
        }
        if (_agentElapsed is null) StopAgentClock(); else StartAgentClock();
        var badge = CompactStacks.Row(stacked, text, s, dpi, reserve);
        string tip = string.Join("\n", sessions.Select(session => session.Name + (session.Project.Length > 0 ? " · " + session.Project : "") + " · " + AgentStateName(session.State)));
        AutomationProperties.SetName(badge, tip.Replace("\n", Loc.S("common.text_8")));
        _compactAgents = badge;
        return badge;
    }

    private void StartAgentClock()
    {
        if (_expanded || !SurfaceOnScreen) return;
        if (_agentClock is null)
        {
            _agentClock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            _agentClock.Tick += (_, _) =>
            {
                if (_agentElapsed is not { } shown || _expanded) { StopAgentClock(); return; }
                var time = DateTimeOffset.UtcNow - _agentSince;
                if (AgentStacks.ElapsedPattern(time) != _agentElapsedPattern) { RenderCompact(); return; }
                shown.SetTextInPlace(AgentStacks.Elapsed(time));
            };
        }
        if (!_agentClock.IsEnabled) _agentClock.Start();
    }

    private void StopAgentClock() => _agentClock?.Stop();

    private void ResumeAgentClock()
    {
        if (_agentElapsed is not { } shown || _expanded || !SurfaceOnScreen) { StopAgentClock(); return; }
        var time = DateTimeOffset.UtcNow - _agentSince;
        if (AgentStacks.ElapsedPattern(time) != _agentElapsedPattern) { RenderCompact(); return; }
        shown.Text = AgentStacks.Elapsed(time);
        StartAgentClock();
    }

    private FrameworkElement AgentIcon(AgentSession session, double s)
    {
        double size = CompactStacks.Diameter(s);
        var color = PanelTheme.Readable(AgentColor(session.Harness));
        if (_app.Notices?.Icons is not { } icons || (session.Icon ?? AgentIcons.Ref(session.Harness)) is not { } iconRef) return CompactStacks.Icon(null, size, s, Look, session.Name, color);
        _agentStripIcons.Add(iconRef);
        return CompactStacks.Icon(icons.Get(iconRef, out _), size, s, Look, session.Name, color);
    }

    private static Color AgentColor(string harness)
    {
        var provider = harness switch
        {
            "claude" => ProviderId.Claude, "codex" => ProviderId.Codex, "cursor" => ProviderId.Cursor, "antigravity" => ProviderId.Antigravity,
            "opencode" => ProviderId.OpenCode, "commandcode" => ProviderId.CommandCode,
            _ => (ProviderId?)null
        };
        try { return (Color)ColorConverter.ConvertFromString(provider is { } id ? AppPresets.ThemeColor(id) : "#8E8E93"); }
        catch (FormatException) { return Colors.Gray; }
    }

    private bool PointerOnAgents() => PointerOnPart(_compactAgents);
}
