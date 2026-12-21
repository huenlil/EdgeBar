using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EdgeBar.Core;
using EdgeBar.Core.Agents;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private string? _agentFlyout;
    private FrameworkElement? _agentFlyoutCard, _agentFlyoutAnchor;
    private bool _agentFlyoutHooked;

    private const double AgentAnswerWidth = 134, AgentNameWidth = 150;
    private static double AgentStatusWidth => Loc.IsEnglish ? 184 : 158;
    private readonly List<Grid> _agentGrids = [];
    private Grid AgentGrid(double minHeight)
    {
        var grid = new Grid { MinHeight = minHeight };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AgentAnswerWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AgentAnswerWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AgentStatusWidth) });
        _agentGrids.Add(grid);
        return grid;
    }

    private void FitAgentColumns(double width)
    {
        double answers = Math.Clamp((width - 38 - AgentStatusWidth - AgentNameWidth) / 2, AgentAnswerWidth - 22, AgentAnswerWidth);
        foreach (var grid in _agentGrids)
            for (int i = 2; i <= 3; i++)
                if (Math.Abs(grid.ColumnDefinitions[i].Width.Value - answers) > .01) grid.ColumnDefinitions[i].Width = new GridLength(answers);
    }

    private static T At<T>(T element, int column) where T : UIElement { Grid.SetColumn(element, column); return element; }

    private void AgentToolsGroup(List<AgentTarget> found, Dictionary<string, HookState> states, bool cliPresent)
    {
        HookFlyouts();
        _agentGrids.Clear();
        var top = new StackPanel();
        if (!cliPresent)
        {
            var missing = TextLine(Loc.S("settingsagents_tools.edgebar_cli_exe_is_missing_from"), 12, _palette.Negative);
            missing.TextWrapping = TextWrapping.Wrap;
            top.Children.Add(new Border { Child = missing, Padding = new Thickness(0, 13, 0, 13) });
        }
        if (found.Count == 0 && !_agentsLooked)
        {
            top.Children.Add(AgentsEmpty());
            Group(top);
            return;
        }
        top.Children.Add(AgentHead(found, states, cliPresent));
        var rows = new List<FrameworkElement> { top };
        bool showWslUser = found.Where(t => t.Wsl is not null).GroupBy(t => (t.Wsl!.Distro, t.Harness.Id)).Any(g => g.Count() > 1);
        rows.Add(AgentPlace("Windows"));
        var windows = found.Where(t => !t.IsWsl).ToList();
        foreach (var target in windows) rows.Add(AgentToolRow(target, states[target.Key], cliPresent, showWslUser));
        if (windows.Count == 0) rows.Add(AgentPlaceLine(Loc.S("settingsagents_tools.no_supported_tool_was_found_any")));
        var distros = AgentWslDistros().Concat(found.Where(t => t.IsWsl).Select(t => t.Wsl!.Distro)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (distros.Count == 0)
        {
            rows.Add(AgentPlace("WSL"));
            rows.Add(AgentPlaceLine(Loc.S("settingsagents_tools.no_wsl_distribution_was_found")));
        }
        foreach (var distro in distros)
        {
            var tools = found.Where(t => t.Wsl is { } wsl && string.Equals(wsl.Distro, distro, StringComparison.OrdinalIgnoreCase)).ToList();
            bool noticesOn = S.NoticeWslDistros.Contains(distro, StringComparer.OrdinalIgnoreCase);
            bool looking = _agentsLooking && (_agentsLookingDistro is null ? noticesOn : string.Equals(_agentsLookingDistro, distro, StringComparison.OrdinalIgnoreCase));
            rows.Add(AgentDistroPlace(distro, noticesOn, looking, tools.Any(t => _agentWslStopped.Contains(t.Key))));
            foreach (var target in tools) rows.Add(AgentToolRow(target, states[target.Key], cliPresent, showWslUser));
            if (tools.Count > 0 || looking) continue;
            rows.Add(AgentPlaceLine(noticesOn ? Loc.S("settingsagents_tools.no_supported_tool_was_found")
                : Loc.S("settingsagents_tools.once_on_edgebar_sets_edgebar_cli")));
        }
        Group([.. rows]);
        if (Target.Children[^1] is Border group)
        {
            Panel.SetZIndex(group, 1);
            group.SizeChanged += (_, e) => FitAgentColumns(e.NewSize.Width);
        }
    }

    private FrameworkElement AgentsEmpty()
    {
        var panel = new StackPanel { Margin = new Thickness(16, 34, 16, 38), HorizontalAlignment = HorizontalAlignment.Center };
        var title = TextLine(Loc.S("settingsagents_tools.find_the_agents_on_this_pc"), 13, TextPrimary, FontWeights.SemiBold);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var text = TextLine(Loc.S("settingsagents_tools.supported_now") + SupportedAgents()
            + Loc.S("settingsagents_tools.any_other_tool_can_be_connected"), 12, TextSecondary);
        text.TextWrapping = TextWrapping.Wrap; text.TextAlignment = TextAlignment.Center; text.MaxWidth = 330; text.Margin = new Thickness(0, 6, 0, 0);
        text.LineHeight = 17.5; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        panel.Children.Add(title); panel.Children.Add(text);
        var find = ActionButton(_agentsLooking ? Loc.S("settingsagents_tools.looking") : Loc.S("settingsagents_tools.find_installed_tools"), () => FindAgents(), primary: true);
        find.Padding = new Thickness(14, 6, 14, 6); find.Margin = new Thickness(0, 18, 0, 0); find.HorizontalAlignment = HorizontalAlignment.Center;
        find.IsEnabled = !_agentsLooking;
        panel.Children.Add(find);
        return panel;
    }

    private Grid AgentPlace(string title, FrameworkElement? state = null, FrameworkElement? action = null)
    {
        var row = new Grid { MinHeight = 38, Margin = new Thickness(0, 14, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = TextLine(title, 12, TextPrimary, FontWeights.SemiBold); name.VerticalAlignment = VerticalAlignment.Center; name.TextTrimming = TextTrimming.CharacterEllipsis;
        row.Children.Add(name);
        if (state is not null) { state.Margin = new Thickness(12, 0, 12, 0); row.Children.Add(At(state, 1)); }
        if (action is not null) { action.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(At(action, 3)); }
        static double Whole(FrameworkElement? element)
        {
            if (element is null) return 0;
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return element.DesiredSize.Width;
        }
        row.SizeChanged += (_, e) => name.MaxWidth = Math.Max(40, e.NewSize.Width - Whole(state) - Whole(action) - 12);
        return row;
    }

    private Border AgentPlaceLine(string words)
    {
        var text = TextLine(words, 12, TextSecondary); text.TextWrapping = TextWrapping.Wrap;
        return new Border { Child = text, MinHeight = 44, Padding = new Thickness(0, 13, 0, 13) };
    }

    private Grid AgentDistroPlace(string distro, bool noticesOn, bool looking, bool stopped)
    {
        FrameworkElement State(string words) => StatusLabel(words, AnswerDot(false, _palette.InputBorder), TextTertiary, null);
        if (looking) return AgentPlace("WSL · " + distro, State(Loc.S("settingsagents_tools.looking")));
        if (!noticesOn)
        {
            var look = ActionButton(Loc.S("settingsagents_tools.turn_on_and_look"), () => { EnableWslDistro(distro); FindAgents(distro); });
            look.Style = (Style)FindResource("SettingsOutlineButton");
            look.IsEnabled = !_agentsLooking;
            AutomationProperties.SetName(look, Loc.S("settingsagents_tools.turn_on_notices_and_look", distro));
            return AgentPlace("WSL · " + distro, State(Loc.S("settingsagents_tools.wsl_notices_are_off")), look);
        }
        if (!stopped) return AgentPlace("WSL · " + distro);
        var state = State(Loc.S("settingsagents_tools.not_running"));
        state.ToolTip = Loc.S("settingsagents_tools.this_page_does_not_read_its");
        return AgentPlace("WSL · " + distro, state);
    }

    private FrameworkElement AgentHead(List<AgentTarget> found, Dictionary<string, HookState> states, bool cliPresent)
    {
        var head = AgentGrid(34);
        static InkCentredText Title(TextBlock text, HorizontalAlignment across) => new(text) { HorizontalAlignment = across, VerticalAlignment = VerticalAlignment.Stretch };
        var all = new StackPanel { Orientation = Orientation.Horizontal };
        all.Children.Add(Title(TextLine(Loc.T($"{found.Count} 个工具", Loc.Count(found.Count, "tool", "tools")), 11, TextTertiary), HorizontalAlignment.Left));
        var off = found.Where(t => !IsOn(states[t.Key]) && (t.IsWsl || cliPresent) && !_agentWslBusy.Contains(t.Key)).ToList();
        var on = found.Where(t => IsOn(states[t.Key]) && (t.IsWsl || cliPresent) && !_agentWslBusy.Contains(t.Key)).ToList();
        all.Children.Add(TextAction(Loc.S("settingsagents_tools.turn_all_on"), () => TurnAgents(off, on: true), off.Count > 0));
        all.Children.Add(TextAction(Loc.S("settingsagents_tools.turn_all_off"), () => TurnAgents(on, on: false), on.Count > 0));
        Grid.SetColumnSpan(all, 3); head.Children.Add(all);
        head.Children.Add(At(Title(TextLine(Loc.S("settingsagents_tools.approvals"), 11, TextTertiary), HorizontalAlignment.Center), 2));
        string questions = Loc.S("settingsagents_tools.questions");
        head.Children.Add(At(new HelpHeading(TextLine(questions, 11, TextTertiary), HelpIcon(questions, AnswersHelp, 13))
            { InkCentred = true, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch }, 3));
        head.Children.Add(At(Title(TextLine(Loc.S("settingsagents_tools.on"), 11, TextTertiary), HorizontalAlignment.Right), 4));
        return head;
    }

    private static bool IsOn(HookState state) => state is HookState.Installed or HookState.Outdated;

    private static string AnswersHelp() => Loc.S("settingsagents_tools.on_the_island_answer_on_the");

    private Button TextAction(string text, Action action, bool enabled)
    {
        var button = ActionButton(text, action);
        button.FontSize = 11; button.Padding = new Thickness(7, 4, 7, 4); button.Margin = new Thickness(11, 0, -7, 0);
        button.VerticalAlignment = VerticalAlignment.Center; button.IsEnabled = enabled;
        return button;
    }

    private FrameworkElement AgentToolRow(AgentTarget target, HookState state, bool cliPresent, bool showWslUser)
    {
        var harness = target.Harness;
        bool on = IsOn(state);
        var forms = harness.Rows;
        bool apart = forms[0].Name is not null;
        var row = AgentGrid(44);
        var icon = NoticeAppIcon(harness.Name, _app.Agents?.ToolIcon(harness.Id) ?? AgentIcons.Ref(harness.Id), 26, _app.Notices);
        icon.HorizontalAlignment = HorizontalAlignment.Left; icon.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(icon);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var name = TextLine(harness.Name, 13, TextPrimary, on ? FontWeights.SemiBold : FontWeights.Normal); name.TextTrimming = TextTrimming.CharacterEllipsis;
        string? subtitleText = harness.Components();
        if (target.Wsl is { } wsl)
            subtitleText = wsl.Home == "/root" ? Loc.S("settingsagents_tools.user_root")
                : showWslUser ? Loc.S("settingsagents_tools.user") + System.IO.Path.GetFileName(wsl.Home) : null;
        labels.Children.Add(name);
        if (subtitleText is not null)
        {
            var covers = TextLine(subtitleText, 11.5, TextTertiary); covers.TextWrapping = TextWrapping.Wrap;
            labels.Children.Add(covers);
        }
        row.Children.Add(At(labels, 1));
        if (!apart)
        {
            row.Children.Add(At(AnswerCell(harness, forms[0].Approvals, false, on, harness.Name + " " + Loc.S("settingsagents_tools.approvals"), null), 2));
            row.Children.Add(At(AnswerCell(harness, forms[0].Questions, true, on, harness.Name + " " + Loc.S("settingsagents_tools.questions"), forms[0].QuestionsNote), 3));
        }
        var (status, card) = AgentStatus(target, state);
        var end = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        if (status is not null) { status.Margin = new Thickness(0, 0, 10, 0); end.Children.Add(status); }
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0), IsChecked = on, IsEnabled = (target.IsWsl || cliPresent) && !_agentWslBusy.Contains(target.Key), VerticalAlignment = VerticalAlignment.Center };
        string toggleLabel = target.Wsl is { } wslLabel ? $"{harness.Name} (WSL · {wslLabel.Distro})" : harness.Name;
        AutomationProperties.SetName(toggle, Loc.S("settingsagents_tools.turn_on") + toggleLabel);
        toggle.Checked += (_, _) => TurnAgents([target], on: true, one: true);
        toggle.Unchecked += (_, _) => TurnAgents([target], on: false);
        end.Children.Add(toggle);
        row.Children.Add(At(end, 4));
        var lines = new StackPanel();
        lines.Children.Add(row);
        if (apart)
            foreach (var form in forms)
            {
                string app = form.Name!();
                var line = AgentGrid(32);
                var title = TextLine(app, 12, TextSecondary); title.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(At(title, 1));
                line.Children.Add(At(AnswerCell(harness, form.Approvals, false, on, harness.Name + " " + app + " " + Loc.S("settingsagents_tools.approvals"), null), 2));
                line.Children.Add(At(AnswerCell(harness, form.Questions, true, on, harness.Name + " " + app + " " + Loc.S("settingsagents_tools.questions"), form.QuestionsNote), 3));
                lines.Children.Add(line);
            }
        var host = new Grid();
        host.Children.Add(new Border { Child = lines, Padding = new Thickness(0, 5, 0, apart ? 9 : 5) });
        if (card is null) return host;
        var layer = new Canvas { Height = 0, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 46, 0, 0) };
        Canvas.SetRight(card, 0); Canvas.SetTop(card, 0);
        layer.Children.Add(card);
        host.Children.Add(layer);
        var statusButton = status?.Tag as Button;
        void Show(bool open)
        {
            card.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            Panel.SetZIndex(host, open ? 1 : 0);
            if (statusButton is not null) AutomationProperties.SetItemStatus(statusButton, open ? Loc.S("common.expanded") : Loc.S("common.collapsed"));
            if (open) { _agentFlyout = target.Key; _agentFlyoutCard = card; _agentFlyoutAnchor = statusButton; }
            else if (_agentFlyoutCard == card) { _agentFlyout = null; _agentFlyoutCard = null; _agentFlyoutAnchor = null; }
        }
        card.Tag = (Action<bool>)Show;
        if (statusButton is not null) statusButton.Click += (_, _) =>
        {
            bool open = card.Visibility != Visibility.Visible;
            CloseAgentFlyout(false);
            Show(open);
            if (open) FocusAgentFlyout(card);
        };
        Show(_agentFlyout == target.Key);
        if (_agentFlyout == target.Key) card.Loaded += (_, _) => { if (card.IsKeyboardFocusWithin || _agentFlyoutCard != card) return; FocusAgentFlyout(card); };
        return host;
    }

    private FrameworkElement AnswerCell(AgentHarness harness, AgentAnswer answer, bool question, bool on, string label, Func<string>? note)
    {
        bool held = answer == AgentAnswer.Choice && (question ? S.AgentQuestionsHeld : S.AgentApprovalsHeld).Contains(harness.Id);
        string both = question ? Loc.S("settingsagents_tools.on_the_island") : Loc.S("settingsagents_tools.on_the_island_2");
        string island = question ? Loc.S("settingsagents_tools.island_only") : Loc.S("settingsagents_tools.island_only_2");
        string tell = Loc.S("settingsagents_tools.notice_only"), none = Loc.S("settingsagents_tools.no_notice");
        (string words, bool? dot, string color) = answer switch
        {
            AgentAnswer.Both => (both, true, TextPrimary),
            AgentAnswer.Notice => (tell, false, TextSecondary),
            AgentAnswer.Choice when held => (island, true, TextPrimary),
            AgentAnswer.Choice => (tell, false, TextSecondary),
            _ => (none, (bool?)null, TextTertiary)
        };
        if (!on) color = TextTertiary;
        var text = TextLine(words, 12, color); text.LineHeight = 18; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        FrameworkElement content;
        if (dot is { } filled)
        {
            var mark = AnswerDot(filled, filled ? _palette.Positive : _palette.InputBorder);
            if (!on) mark.Opacity = .55;
            var arrow = answer == AgentAnswer.Choice ? SmallChevron(color) : null;
            content = new AgentMark(new StepLine(mark, text, 7), mark, arrow, 5, hang: true);
        }
        else content = text;
        content.HorizontalAlignment = HorizontalAlignment.Center; content.VerticalAlignment = VerticalAlignment.Center;
        if (note is not null) content.ToolTip = note();
        if (answer != AgentAnswer.Choice || !on) return content;
        return AnswerChoice(harness, question, held, content, label, tell, island);
    }

    private FrameworkElement AnswerChoice(AgentHarness harness, bool question, bool held, FrameworkElement content, string label, string tell, string island)
    {
        var button = new Button { Style = (Style)FindResource("SettingsButton"), ToolTip = content.ToolTip };
        content.ToolTip = null;
        var holder = new InkFill(button, (AgentMark)content, new Thickness(8, 3, 22, 3));
        holder.Margin = new Thickness(-8, 0, -22, 0); holder.HorizontalAlignment = HorizontalAlignment.Center; holder.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetItemStatus(button, held ? island : tell);
        var menu = new Popup { PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        var items = new StackPanel { MinWidth = 150 };
        foreach (var (choice, words) in new[] { (false, tell), (true, island) })
        {
            var item = MenuEntry(words, "", true, choice == held);
            AutomationProperties.SetName(item, words);
            item.Click += (_, _) =>
            {
                menu.IsOpen = false;
                PopupMotion.AfterClose(() =>
                {
                    if (choice != held) Change(s =>
                    {
                        var list = question ? s.AgentQuestionsHeld : s.AgentApprovalsHeld;
                        list.Remove(harness.Id);
                        if (choice) list.Add(harness.Id);
                    });
                    ShowPage(AgentsSettingsPage);
                });
            };
            items.Children.Add(item);
        }
        menu.Child = new Border { Child = items, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(5) };
        TogglePopup(button, menu);
        return holder;
    }

    private static Grid OverButton(Button button, FrameworkElement mark, Thickness inset)
    {
        button.Padding = new Thickness(0);
        mark.IsHitTestVisible = false; mark.Margin = inset; mark.HorizontalAlignment = HorizontalAlignment.Left; mark.VerticalAlignment = VerticalAlignment.Center;
        var holder = new Grid { Tag = button };
        holder.Children.Add(button); holder.Children.Add(mark);
        return holder;
    }

    private static Ellipse AnswerDot(bool filled, string color) => filled
        ? new Ellipse { Width = 7, Height = 7, Fill = UI.Brush(color) }
        : new Ellipse { Width = 7, Height = 7, Stroke = UI.Brush(color), StrokeThickness = 1.5, Fill = Brushes.Transparent };

    private static FrameworkElement SmallChevron(string color)
    {
        var path = Stroke("M 1.5,3 L 4.5,6 L 7.5,3", 9, 9, color); path.StrokeThickness = 1.3;
        return new Border { Width = 9, Height = 9, Child = path, UseLayoutRounding = false };
    }

    private (FrameworkElement? Status, FrameworkElement? Card) AgentStatus(AgentTarget target, HookState state)
    {
        var harness = target.Harness;
        string file = target.Wsl is { } wsl ? WslAgentHarnesses.DisplayFile(wsl, harness) : AgentFilePath(harness);
        if (_agentProblems.TryGetValue(target.Key, out var problem))
        {
            string title = problem.On ? Loc.S("settingsagents_tools.could_not_turn_on") : Loc.S("settingsagents_tools.could_not_turn_off");
            return StatusWithCard(harness, title, true, title, [Paragraph(problem.Reason), PathLine(file)]);
        }
        switch (state)
        {
            case HookState.Unreadable:
                return StatusWithCard(harness, Loc.S("settingsagents_tools.settings_unreadable"), true, Loc.S("settingsagents_tools.the_settings_file_cannot_be_read"),
                    [Paragraph(Loc.S("settingsagents_tools.edgebar_left_the_file_as_it")), PathLine(file)]);
            case HookState.Outdated:
                var update = ActionButton(Loc.S("settingsagents_tools.update_the_hooks"), () => TurnAgents([target], on: true), primary: true);
                update.Padding = new Thickness(14, 6, 14, 6); update.HorizontalAlignment = HorizontalAlignment.Left; update.Margin = new Thickness(0, 2, 0, 0);
                return StatusWithCard(harness, Loc.S("settingsagents_tools.needs_update"), true, Loc.S("settingsagents_tools.the_hooks_need_an_update"),
                    [Paragraph(Loc.S("settingsagents_tools.edgebar_moved_or_the_hooks_changed")), update]);
            case HookState.Installed when target.NeedsWslNotices(S):
                return (null, null);
            case HookState.Installed when target.Wsl is { } wslTarget
                && WslAgentHarnesses.InstalledStatus(
                    s_agentWslHasCli.TryGetValue(target.Key, out var present) ? present : null,
                    S.AgentHarnessesSeen.Contains(target.SeenKey)) is var wslStatus
                && wslStatus != WslInstalledState.Ready:
                if (wslStatus == WslInstalledState.MissingRuntime)
                    return StatusWithCard(harness, Loc.S("settingsagents_tools.edgebar_cli_missing"), true, Loc.S("settingsagents_tools.edgebar_cli_runtime_not_found_for"),
                        [Paragraph(Loc.S("settingsagents_tools.hooks_invoke_but_this_user_s", wslTarget.CliPath)), PathLine(wslTarget.CliPath), PathLine(wslTarget.AgentPath)]);
                return (StatusLabel(Loc.S("common.connected"), AnswerDot(true, _palette.Positive), TextSecondary, null), null);
            case HookState.Installed when !target.IsWsl && S.AgentHarnessesSeen.Contains(target.SeenKey):
                return (StatusLabel(Loc.S("common.connected"), AnswerDot(true, _palette.Positive), TextSecondary, null), null);
            case HookState.Installed when harness.Steps.Count > 0:
                string steps = harness.Steps.Count == 1 ? Loc.S("settingsagents_tools.one_more_step") : Loc.S("settingsagents_tools.two_more_steps");
                var body = new List<FrameworkElement>();
                if (harness.Steps.Count == 1) body.Add(Paragraph(harness.Steps[0]()));
                else for (int i = 0; i < harness.Steps.Count; i++) body.Add(NumberedStep(i + 1, harness.Steps[i]()));
                var after = TextLine(Loc.S("settingsagents_tools.then_start_a_turn_in_once", harness.Name), 11.5, TextSecondary);
                after.TextWrapping = TextWrapping.Wrap; after.LineHeight = 18; after.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                var line = new Border { Child = after, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 9, 0, 0) };
                body.Add(line);
                return StatusWithCard(harness, steps, false, Loc.S("settingsagents_tools.after_turning_it_on") + (Loc.IsEnglish ? steps.ToLower(CultureInfo.InvariantCulture) : steps), body);
            case HookState.Installed:
                return (StatusLabel(Loc.S("settingsagents_tools.no_session_yet"), AnswerDot(false, _palette.Caution), TextSecondary, null), null);
            default:
                return (null, null);
        }
    }

    private static string AgentFilePath(AgentHarness harness)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), file = harness.SettingsFile(AgentPaths.Current());
        return home.Length > 0 && file.StartsWith(home + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? "%USERPROFILE%" + file[home.Length..] : file;
    }

    private (FrameworkElement Status, FrameworkElement Card) StatusWithCard(AgentHarness harness, string status, bool problem, string title, IReadOnlyList<FrameworkElement> body)
    {
        string color = problem ? _palette.Negative : TextSecondary;
        var label = StatusLabel(status, AnswerDot(problem, problem ? _palette.Negative : _palette.Caution), color, SmallChevron(color));
        var button = new Button { Style = (Style)FindResource("SettingsGlyphButton") };
        AutomationProperties.SetName(button, harness.Name + " " + status);
        var holder = OverButton(button, label, new Thickness(0));
        holder.VerticalAlignment = VerticalAlignment.Center;
        var card = AgentFlyout(title, body);
        return (holder, card);
    }

    private FrameworkElement StatusLabel(string words, Ellipse dot, string color, FrameworkElement? arrow)
    {
        var text = TextLine(words, 11.5, color);
        var mark = new AgentMark(new StepLine(dot, text, 6), dot, arrow ?? new Border { Width = 9, Height = 9 }, 5, hang: false) { VerticalAlignment = VerticalAlignment.Center };
        if (arrow is null) AutomationProperties.SetName(mark, words);
        return mark;
    }

    private TextBlock Paragraph(string words)
    {
        var text = TextLine(words, 12, TextPrimary);
        text.TextWrapping = TextWrapping.Wrap; text.LineHeight = 18.5; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        return text;
    }

    private TextBlock PathLine(string file)
    {
        var path = TextLine(file, 11, TextSecondary);
        path.FontFamily = new FontFamily("Cascadia Mono, Consolas"); path.TextWrapping = TextWrapping.Wrap;
        return path;
    }

    private FrameworkElement NumberedStep(int number, string words)
    {
        var digit = new BrowserLabel { Text = number.ToString(CultureInfo.InvariantCulture), FontSize = 10.5, FontFamily = SettingsFont(UiFontRole.Panel) };
        digit.SetResourceReference(TextBlock.ForegroundProperty, "SettingsTextSecondary");
        var circle = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), BorderBrush = UI.Brush(_palette.InputBorder) };
        return new StepLine(circle, Paragraph(words), 9, digit);
    }

    private FrameworkElement AgentFlyout(string title, IReadOnlyList<FrameworkElement> body)
    {
        var content = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, -4, -6, -2) };
        var close = GlyphButton("M 1,1 L 10,10 M 10,1 L 1,10", 11, 11, Loc.S("common.close"), () => CloseAgentFlyout(true));
        close.Width = 26; close.Height = 26; close.ToolTip = null;
        DockPanel.SetDock(close, Dock.Right); head.Children.Add(close);
        var heading = TextLine(title, 13, TextPrimary, FontWeights.SemiBold); heading.VerticalAlignment = VerticalAlignment.Center; heading.TextWrapping = TextWrapping.Wrap;
        head.Children.Add(heading);
        content.Children.Add(head);
        foreach (var part in body) { part.Margin = new Thickness(part.Margin.Left, part.Margin.Top + 9, part.Margin.Right, part.Margin.Bottom); content.Children.Add(part); }
        var card = new Border { Child = content, Width = 348, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12, 14, 14) };
        var stack = new Grid { Width = 348 };
        stack.Children.Add(card);
        AutomationProperties.SetName(stack, title);
        return stack;
    }

    private void CloseAgentFlyout(bool focus)
    {
        if (_agentFlyoutCard is not { Tag: Action<bool> show } card) return;
        var anchor = _agentFlyoutAnchor;
        show(false);
        if (focus && anchor is { Focusable: true }) anchor.Focus();
        _ = card;
    }

    private static void FocusAgentFlyout(FrameworkElement card)
        => card.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            if (card.IsVisible && Descendants(card).OfType<Button>().FirstOrDefault() is { } first) first.Focus();
        });

    private void HookFlyouts()
    {
        if (_agentFlyoutHooked) return;
        _agentFlyoutHooked = true;
        PreviewMouseDown += (_, e) =>
        {
            if (_agentFlyoutCard is not { IsVisible: true } card) return;
            var source = e.OriginalSource as DependencyObject;
            while (source is not null and not Visual) source = LogicalTreeHelper.GetParent(source);
            if (source is not null && (card.IsAncestorOf(source) || _agentFlyoutAnchor?.IsAncestorOf(source) == true)) return;
            CloseAgentFlyout(false);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _agentFlyoutCard is not { IsVisible: true }) return;
            CloseAgentFlyout(true);
            e.Handled = true;
        };
    }
}

internal sealed class AgentMark : Panel
{
    private readonly StepLine _line;
    private readonly FrameworkElement _dot;
    private readonly FrameworkElement? _arrow;
    private readonly double _gap;
    private readonly bool _hang;

    public AgentMark(StepLine line, FrameworkElement dot, FrameworkElement? arrow, double gap, bool hang)
    {
        _line = line; _dot = dot; _arrow = arrow; _gap = gap; _hang = hang;
        Children.Add(line);
        if (arrow is not null) Children.Add(arrow);
    }

    protected override Size MeasureOverride(Size available)
    {
        _line.Measure(new Size(double.PositiveInfinity, available.Height));
        _arrow?.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double width = _line.DesiredSize.Width + (_arrow is null || _hang ? 0 : _gap + _arrow.DesiredSize.Width);
        return new Size(width, _line.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        _line.Arrange(new Rect(0, 0, _line.DesiredSize.Width, final.Height));
        if (_arrow is not null)
        {
            double middle = _dot.TranslatePoint(new Point(0, _dot.RenderSize.Height / 2), this).Y;
            _arrow.Arrange(new Rect(_line.DesiredSize.Width + _gap, middle - _arrow.DesiredSize.Height / 2, _arrow.DesiredSize.Width, _arrow.DesiredSize.Height));
        }
        return final;
    }

    public (double Top, double Height) MarkSpan => _line.MarkSpan;
}

internal sealed class InkFill : Panel
{
    private readonly Button _button;
    private readonly AgentMark _mark;
    private readonly Thickness _inset;

    public InkFill(Button button, AgentMark mark, Thickness inset)
    {
        _button = button; _mark = mark; _inset = inset;
        button.Padding = new Thickness(0);
        mark.IsHitTestVisible = false;
        Tag = button;
        Children.Add(button); Children.Add(mark);
    }

    protected override Size MeasureOverride(Size available)
    {
        _mark.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = new Size(_mark.DesiredSize.Width + _inset.Left + _inset.Right, _mark.DesiredSize.Height + _inset.Top + _inset.Bottom);
        _button.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size final)
    {
        double pixels = UI.PixelsPerDip(this);
        double top = Math.Round(_inset.Top * pixels) / pixels;
        _mark.Arrange(new Rect(_inset.Left, top, _mark.DesiredSize.Width, _mark.DesiredSize.Height));
        var (dotTop, dotHeight) = _mark.MarkSpan;
        int dot = (int)Math.Round(dotHeight * pixels), fill = (int)Math.Round(final.Height * pixels);
        if ((fill - dot) % 2 != 0) fill++;
        double middle = Math.Round((top + dotTop) * pixels) + dot / 2.0;
        _button.Arrange(new Rect(0, (middle - fill / 2.0) / pixels, final.Width, fill / pixels));
        return final;
    }
}
