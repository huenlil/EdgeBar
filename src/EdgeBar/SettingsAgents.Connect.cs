using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Core.Agents;
using EdgeBar.Native;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private const double ConnectCodeSize = 11.5;
    private static readonly FontFamily ConnectMono = new("Cascadia Mono, Consolas, Microsoft YaHei UI");

    private void OtherToolsSection()
    {
        SectionTitle(Loc.S("settingsagents_connect.other_tools"));
        var open = ActionButton(Loc.S("settingsagents_connect.how_to_connect"), () => ConnectToolDialog().ShowModal());
        open.Style = (Style)FindResource("SettingsOutlineButton");
        var about = TextLine(Loc.S("settingsagents_connect.point_its_hooks_at_edgebar_with"), 11.5, TextSecondary);
        about.TextWrapping = TextWrapping.Wrap; about.Margin = new Thickness(0, 1, 0, 0);
        Group(Row(Loc.S("settingsagents_connect.a_tool_that_is_not_listed"), open, about));
    }

    internal Window ConnectToolDialog(bool script = false, string? typed = null)
    {
        var shell = SyncDialog(Loc.S("settingsagents_connect.connect_another_tool"), 580);
        string placeholder = Loc.S("settingsagents_connect.tool_name");
        string cliPath = File.Exists(CliFile) ? CliFile : "edgebar-cli.exe";
        string program = AgentConnect.HookProgram(cliPath);
        typed ??= "My Agent";
        string state = EdgeBar.Protocol.AgentSessionStates.Working;
        var since = DateTimeOffset.UtcNow;
        bool connected = false;
        Action refresh = () => { };

        string Name() => AgentConnect.Name(typed, placeholder);
        bool Arrived() => connected = connected || _app.Agents is { } agents && agents.All.Any(s => s.UpdatedAt >= since && string.Equals(s.Name, Name(), StringComparison.Ordinal));

        var host = new Border();
        var scroller = new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = host, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height - 150) };
        void Show(bool second)
        {
            var steps = new StackPanel();
            var parts = new List<Action>();
            refresh = () => { foreach (var part in parts) part(); };
            steps.Children.Add(ConnectFits(second
                ? Loc.S("settingsagents_connect.for_a_tool_with_hooks_or")
                : Loc.S("settingsagents_connect.for_a_tool_whose_documentation_says"), 12));
            steps.Children.Add(ConnectStep(1, Loc.S("settingsagents_connect.name_the_tool"), ConnectNameBox(typed, placeholder, text =>
            {
                typed = text; since = DateTimeOffset.UtcNow; connected = false; refresh();
            }), ConnectHint(Loc.S("settingsagents_connect.its_sessions_and_notices_show_under"))));
            if (!second)
            {
                var hooks = ConnectCode(() => AgentConnect.HooksJson(program, Name()), parts, Loc.S("settingsagents_connect.hooks_settings"));
                steps.Children.Add(ConnectStep(2, Loc.S("settingsagents_connect.add_this_to_the_tool_s"), hooks,
                    ConnectHint(Loc.S("settingsagents_connect.where_the_file_already_has_hooks", AgentHarnesses.WaitingTimeoutSeconds))));
                steps.Children.Add(ConnectStep(3, Loc.S("settingsagents_connect.start_a_turn_in_the_tool"), ConnectLive(Name, Arrived, parts),
                    ConnectHint(Loc.S("settingsagents_connect.whether_approvals_and_questions_can_be"))));
            }
            else
            {
                var report = ConnectCode(() => AgentConnect.ReportCommand(cliPath, Name(), Loc.S("settingsagents_connect.session"), state), parts, Loc.S("settingsagents_connect.the_report_command"), wrap: true);
                steps.Children.Add(ConnectStep(2, Loc.S("settingsagents_connect.run_the_command_at_each_of"), report,
                    ConnectStates(() => state, value => { state = value; refresh(); }, parts),
                    ConnectHint(Loc.S("settingsagents_connect.give_session_the_tool_s_own"))));
                var ask = ConnectCode(() => AgentConnect.AskCommand(cliPath, Name(), Loc.S("noticecenter.wants_to_run_a_command"), "npm test", Loc.S("noticecenter.allow"), Loc.S("noticecenter.deny")),
                    parts, Loc.S("settingsagents_connect.the_notice_command"), wrap: true);
                steps.Children.Add(ConnectStep(3, Loc.S("settingsagents_connect.to_approve_on_the_island_send"), ask,
                    ConnectHint(Loc.S("settingsagents_connect.the_command_prints_the_button_you"))));
                steps.Children.Add(ConnectStep(4, Loc.S("settingsagents_connect.run_it_once"), ConnectLive(Name, Arrived, parts)));
            }
            for (int i = 1; i < steps.Children.Count; i++) ((FrameworkElement)steps.Children[i]).Margin = new Thickness(0, 16, 0, 0);
            host.Child = steps;
            refresh();
        }

        var modes = SyncModes(Loc.S("settingsagents_connect.hooks_like_claude_code_s"), Loc.S("settingsagents_connect.report_from_a_script"), Show);
        modes.Margin = new Thickness(0, 0, 0, 16);
        shell.Body.Children.Add(modes);
        shell.Body.Children.Add(scroller);
        if (script) ((Panel)((Grid)((Border)modes).Child).Children[1]).Children.OfType<RadioButton>().Last().IsChecked = true;
        else Show(false);

        void Changed() => refresh();
        if (_app.Agents is { } center)
        {
            center.Changed += Changed;
            shell.Window.Closed += (_, _) => center.Changed -= Changed;
        }
        return shell.Window;
    }

    private TextBlock ConnectWords(string text, double size, string color)
    {
        var block = TextLine("", size, color);
        block.TextWrapping = TextWrapping.Wrap;
        int at = 0;
        while (at < text.Length)
        {
            int open = text.IndexOf('{', at), close = open < 0 ? -1 : text.IndexOf('}', open);
            if (open < 0 || close < 0) { block.Inlines.Add(new Run(text[at..])); break; }
            if (open > at) block.Inlines.Add(new Run(text[at..open]));
            var code = new Run(text[(open + 1)..close]) { FontFamily = ConnectMono, FontSize = size - 0.5 };
            code.SetResourceReference(TextElement.ForegroundProperty, "SettingsTextPrimary");
            block.Inlines.Add(code);
            at = close + 1;
        }
        return block;
    }

    private TextBlock ConnectFits(string text, double size) => ConnectWords(text, size, TextSecondary);
    private TextBlock ConnectHint(string text) => ConnectWords(text, 11.5, TextSecondary);

    private FrameworkElement ConnectStep(int number, string title, params FrameworkElement[] content)
    {
        var step = new Grid();
        step.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        step.ColumnDefinitions.Add(new ColumnDefinition());
        var ring = new Grid { Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        ring.Children.Add(new Ellipse { Stroke = UI.Brush(_palette.InputBorder), StrokeThickness = 1 });
        var digit = TextLine(number.ToString(System.Globalization.CultureInfo.InvariantCulture), 11, TextSecondary);
        digit.HorizontalAlignment = HorizontalAlignment.Center; digit.VerticalAlignment = VerticalAlignment.Center;
        ring.Children.Add(digit);
        AutomationProperties.SetName(ring, number.ToString(System.Globalization.CultureInfo.InvariantCulture));
        step.Children.Add(ring);
        var body = new StackPanel();
        var heading = TextLine(title, 13, TextPrimary, FontWeights.SemiBold);
        heading.TextWrapping = TextWrapping.Wrap; heading.LineHeight = 20; heading.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        body.Children.Add(heading);
        foreach (var part in content) { part.Margin = new Thickness(0, 7, 0, 0); body.Children.Add(part); }
        Grid.SetColumn(body, 1); step.Children.Add(body);
        return step;
    }

    private FrameworkElement ConnectNameBox(string text, string placeholder, Action<string> changed)
    {
        var input = new TextBox { MaxLength = 64, Text = text };
        MailInput(input);
        AutomationProperties.SetName(input, placeholder);
        var words = MailPlaceholder(placeholder);
        var content = new Grid(); content.Children.Add(words); content.Children.Add(input);
        void Follow() => words.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        input.TextChanged += (_, _) => { Follow(); changed(input.Text); };
        Follow();
        var frame = MailInputFrame(content);
        frame.Height = 32; frame.Width = 240; frame.HorizontalAlignment = HorizontalAlignment.Left;
        return frame;
    }

    private FrameworkElement ConnectCode(Func<string> text, List<Action> parts, string what, bool wrap = false)
    {
        var code = new TextBox { IsReadOnly = true, IsReadOnlyCaretVisible = false, FontFamily = ConnectMono, FontSize = ConnectCodeSize, TextWrapping = TextWrapping.Wrap };
        code.Style = (Style)FindResource("SettingsNumber");
        code.TextAlignment = TextAlignment.Left; code.FontSize = ConnectCodeSize; code.VerticalContentAlignment = VerticalAlignment.Top;
        TextBlock.SetLineHeight(code, 17); TextBlock.SetLineStackingStrategy(code, LineStackingStrategy.BlockLineHeight);
        AutomationProperties.SetName(code, what);
        var view = new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = code, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = wrap ? double.PositiveInfinity : 166, Margin = new Thickness(12, 10, 0, 10) };
        view.PreviewMouseWheel += (_, e) =>
        {
            if (view.ScrollableHeight <= 0 || e.Delta > 0 && view.VerticalOffset <= 0 || e.Delta < 0 && view.VerticalOffset >= view.ScrollableHeight) return;
            view.ScrollToVerticalOffset(view.VerticalOffset - e.Delta / 3.0); e.Handled = true;
        };
        string copyName = Loc.S("common.copy");
        Button? copy = null;
        DispatcherTimer? back = null;
        copy = ActionButton(copyName, () =>
        {
            copy!.Content = NoticeCenter.Copy(code.Text) ? Loc.S("common.copied") : Loc.S("settingsagents_connect.copy_failed");
            back?.Stop();
            back = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            back.Tick += (_, _) => { back.Stop(); copy.Content = copyName; };
            back.Start();
        });
        copy.Style = (Style)FindResource("SettingsOutlineButton");
        copy.Padding = new Thickness(10, 3, 10, 3); copy.FontSize = 11.5;
        copy.HorizontalAlignment = HorizontalAlignment.Right; copy.VerticalAlignment = VerticalAlignment.Top; copy.Margin = new Thickness(0, 7, 7, 0);
        AutomationProperties.SetName(copy, copyName + " " + what);
        var block = new Grid();
        block.ColumnDefinitions.Add(new ColumnDefinition()); block.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
        block.Children.Add(view);
        Grid.SetColumnSpan(copy, 2); block.Children.Add(copy);
        var frame = new Border { Child = block, CornerRadius = new CornerRadius(8) };
        frame.SetResourceReference(Border.BackgroundProperty, "SettingsInset");
        parts.Add(() => { string now = text(); if (code.Text != now) code.Text = now; });
        return frame;
    }

    private FrameworkElement ConnectStates(Func<string> chosen, Action<string> choose, List<Action> parts)
    {
        var list = new StackPanel();
        var top = new Border { Height = 1 }; top.Background = UI.Brush(_palette.RowDivider);
        list.Children.Add(top);
        string[] words =
        [
            Loc.S("settingsagents_connect.the_session_starts"), Loc.S("settingsagents_connect.it_starts_on_a_prompt"), Loc.S("settingsagents_connect.it_waits_for_your_approval"),
            Loc.S("settingsagents_connect.it_waits_for_your_answer"), Loc.S("settingsagents_connect.the_turn_is_finished"), Loc.S("settingsagents_connect.idle_waiting_for_the_next_prompt"),
            Loc.S("settingsagents_connect.the_session_ends")
        ];
        for (int i = 0; i < AgentConnect.States.Count; i++)
        {
            string value = AgentConnect.States[i];
            var label = TextLine(words[i], 12, TextPrimary); label.VerticalAlignment = VerticalAlignment.Center; label.TextTrimming = TextTrimming.CharacterEllipsis;
            var code = TextLine(value, 11.5, TextSecondary); code.FontFamily = ConnectMono; code.VerticalAlignment = VerticalAlignment.Center;
            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            line.Children.Add(label); Grid.SetColumn(code, 1); line.Children.Add(code);
            var face = new Border { Child = line, Padding = new Thickness(8, 5, 8, 5), MinHeight = 28, BorderThickness = new Thickness(0, 0, 0, 1),
                BorderBrush = UI.Brush(_palette.RowDivider), Background = Brushes.Transparent };
            var row = new Button { Content = face, Cursor = Cursors.Hand, FocusVisualStyle = (Style)FindResource("SettingsFocus"),
                Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) } };
            AutomationProperties.SetName(row, words[i] + " " + value);
            void Paint()
            {
                bool on = chosen() == value;
                if (on) face.SetResourceReference(Border.BackgroundProperty, "SettingsAccentTint");
                else if (row.IsMouseOver) face.SetResourceReference(Border.BackgroundProperty, "SettingsFillHover");
                else face.Background = Brushes.Transparent;
                code.SetResourceReference(TextBlock.ForegroundProperty, on ? "SettingsTextPrimary" : "SettingsTextSecondary");
            }
            row.MouseEnter += (_, _) => Paint(); row.MouseLeave += (_, _) => Paint();
            row.Click += (_, _) => choose(value);
            parts.Add(Paint);
            list.Children.Add(row);
        }
        return list;
    }

    private FrameworkElement ConnectLive(Func<string> name, Func<bool> arrived, List<Action> parts)
    {
        var dot = new Ellipse { Width = 7, Height = 7 };
        var words = TextLine("", 12, TextSecondary); words.TextWrapping = TextWrapping.Wrap;
        var line = new MarkedLine(dot, words, 8) { MinHeight = 18 };
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        parts.Add(() =>
        {
            bool on = arrived();
            dot.Fill = on ? UI.Brush(_palette.Positive) : Brushes.Transparent;
            dot.Stroke = on ? null : UI.Brush(_palette.Caution);
            dot.StrokeThickness = on ? 0 : 1.5;
            words.Text = on ? Loc.S("settingsagents_connect.is_connected", name()) : Loc.S("settingsagents_connect.waiting_for_the_first_session_of", name());
        });
        return line;
    }
}
