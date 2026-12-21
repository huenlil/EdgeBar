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
using EdgeBar.Core.Notices;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private string? _agentStyleShown;
    private bool _agentStyleRenaming;

    private static readonly AgentMoment[] AgentMoments = [AgentMoment.Start, AgentMoment.Done, AgentMoment.Approval, AgentMoment.Question];

    private static double MomentNameWidth => Loc.IsEnglish ? 120 : 88;
    private const double MomentGap = 14, MomentSampleWidth = 28, LookSliderWidth = 220;
    private static double EffectWidth => Loc.IsEnglish ? 312 : 280;

    private static string MomentName(AgentMoment moment) => moment switch
    {
        AgentMoment.Start => Loc.S("settingsagents_styles.new_prompt"),
        AgentMoment.Done => Loc.S("settingsagents_styles.turn_finished"),
        AgentMoment.Approval => Loc.S("settingsagents_styles.needs_approval"),
        _ => Loc.S("settingsagents_styles.asks_a_question")
    };

    private static string MomentText(AgentMoment moment) => moment switch
    {
        AgentMoment.Start => Loc.S("settingsagents_styles.when_the_tool_starts_on_a"),
        AgentMoment.Done => Loc.S("settingsagents_styles.when_the_tool_finishes_a_turn"),
        AgentMoment.Approval => Loc.S("settingsagents_styles.when_the_tool_asks_for_permission"),
        _ => Loc.S("settingsagents_styles.when_the_tool_asks_you_a")
    };

    private static string[] MomentModes =>
    [
        Loc.S("settingsagents_styles.none"), Loc.S("settingsagents_styles.text_only"), Loc.S("settingsagents_styles.general_flash"), Loc.S("settingsagents_styles.general_stay"),
        Loc.S("settingsagents_styles.its_own_flash"), Loc.S("settingsagents_styles.its_own_stay")
    ];

    private static int MomentMode(AgentMomentLook look) => look.Show switch
    {
        AgentShow.None => 0, AgentShow.Text => 1,
        AgentShow.Flash => look.Own ? 4 : 2,
        _ => look.Own ? 5 : 3
    };

    private static string StyleName(AgentStyle style) => style.IsDefault ? Loc.S("settingsagents_styles.default") : style.Name;

    private static string StayText(double seconds) => seconds < 60
        ? Loc.S("settingsagents_styles.s", seconds)
        : Loc.S("settingsagents_styles.min", seconds / 60);

    private void AgentStylesSection(IReadOnlyList<AgentHarness> on)
    {
        var styles = S.AgentStyles is { Count: > 0 } kept ? kept : [AgentStyle.Default()];
        var style = styles.FirstOrDefault(known => known.Id == _agentStyleShown) ?? styles[0];
        _agentStyleShown = style.Id;

        var add = TextAction(Loc.S("settingsagents_styles.new_style"), NewStyle, 11.5);
        add.Margin = new Thickness(0, 0, -7, 0);
        SectionTitle(Loc.S("settingsagents_styles.notice_styles"), add, () => Loc.S("settingsagents_styles.each_tool_uses_one_style_a"));

        var body = new Grid();
        void Refresh()
        {
            if (StyleShown() is { } now) SlideStyleBody(body, StyleBody(now, on, Refresh), 0);
        }
        body.Children.Add(StyleBody(style, on, Refresh));
        if (styles.Count > 1)
        {
            var tabs = StyleTabs(styles, style, on, id =>
            {
                var all = S.AgentStyles ?? [];
                int from = all.FindIndex(known => known.Id == _agentStyleShown), to = all.FindIndex(known => known.Id == id);
                if (to < 0) return false;
                _agentStyleShown = id;
                SlideStyleBody(body, StyleBody(all[to], on, Refresh), to > from ? 1 : -1);
                return true;
            });
            Panel.SetZIndex(tabs, 1);
            Group(tabs, body);
        }
        else Group(body);
    }

    private AgentStyle? StyleShown() => S.AgentStyles?.FirstOrDefault(known => known.Id == _agentStyleShown);

    private StackPanel StyleBody(AgentStyle style, IReadOnlyList<AgentHarness> on, Action refresh)
    {
        var users = on.Where(harness => S.AgentStyleFor(harness.Id).Id == style.Id).ToList();
        var rows = new List<FrameworkElement>();
        if ((S.AgentStyles?.Count ?? 1) > 1) rows.Add(StyleUsers(style, on, users, refresh));
        foreach (var moment in AgentMoments) rows.Add(MomentRow(style, moment, users.FirstOrDefault()));
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        foreach (var row in rows)
        {
            if (panel.Children.Count > 0) panel.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            panel.Children.Add(row);
        }
        return panel;
    }

    private static void SlideStyleBody(Grid body, StackPanel fresh, int direction)
    {
        foreach (var moving in body.Children.OfType<FrameworkElement>())
            if (moving.RenderTransform is TranslateTransform { IsFrozen: false } shift) shift.BeginAnimation(TranslateTransform.XProperty, null);
        body.BeginAnimation(FrameworkElement.HeightProperty, null);
        while (body.Children.Count > 1) body.Children.RemoveAt(0);
        var old = (FrameworkElement)body.Children[0];
        double width = body.ActualWidth, height = body.ActualHeight;
        if (direction == 0 || !Soft.Enabled || width <= 0)
        {
            body.Children.Clear(); body.Children.Add(fresh); body.Height = double.NaN; body.ClipToBounds = false;
            return;
        }
        fresh.Measure(new Size(width, double.PositiveInfinity));
        double next = fresh.DesiredSize.Height;
        var leaving = new TranslateTransform();
        old.RenderTransform = leaving; old.VerticalAlignment = VerticalAlignment.Top; old.IsHitTestVisible = false;
        var arriving = new TranslateTransform(direction * width, 0);
        fresh.RenderTransform = arriving;
        body.Children.Add(fresh);
        body.ClipToBounds = true;
        const int Duration = 280;
        var come = Soft.Fade(direction * width, 0, Duration, Soft.Out);
        come.Completed += (_, _) =>
        {
            if (!body.Children.Contains(fresh)) return;
            body.Children.Remove(old);
            arriving.BeginAnimation(TranslateTransform.XProperty, null); arriving.X = 0;
            body.BeginAnimation(FrameworkElement.HeightProperty, null); body.Height = double.NaN;
            body.ClipToBounds = false;
        };
        leaving.BeginAnimation(TranslateTransform.XProperty, Soft.Fade(0, -direction * width, Duration, Soft.Out));
        arriving.BeginAnimation(TranslateTransform.XProperty, come);
        body.BeginAnimation(FrameworkElement.HeightProperty, Soft.Fade(height, next, Duration, Soft.Out));
    }

    private Button TextAction(string text, Action action, double size = 12)
    {
        var button = ActionButton(text, action);
        button.Padding = new Thickness(7, 4, 7, 4); button.FontSize = size; button.VerticalAlignment = VerticalAlignment.Center;
        return button;
    }

    private void EditStyle(string id, Action<AgentStyle> edit) => Change(s =>
    {
        if (s.AgentStyles?.FirstOrDefault(style => style.Id == id) is { } style) edit(style);
    });

    private FrameworkElement StyleTabs(IReadOnlyList<AgentStyle> styles, AgentStyle shown, IReadOnlyList<AgentHarness> on, Func<string, bool> chosen)
    {
        var row = new DockPanel { MinHeight = 40 };
        var strip = new WrapPanel { VerticalAlignment = VerticalAlignment.Bottom };
        var tabs = new Dictionary<string, (Grid Place, Button Tab, TextBlock[] Words, Border Line)>(StringComparer.Ordinal);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var renameButton = TextAction(Loc.S("settingsagents_styles.rename"), () =>
        {
            if (StyleShown() is { IsDefault: false } now && tabs.TryGetValue(now.Id, out var tab))
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => RenameField(tab.Place, tab.Tab, tab.Words, now, strip, true));
        });
        renameButton.Margin = new Thickness(0, 0, 2, 0);
        var delete = TextAction(Loc.S("common.delete"), () =>
        {
            if (StyleShown() is { IsDefault: false } now) DeleteStyle(now, [.. on.Where(harness => S.AgentStyleFor(harness.Id).Id == now.Id)]);
        });
        delete.Margin = new Thickness(0, 0, -7, 0);
        actions.Children.Add(renameButton); actions.Children.Add(delete);
        DockPanel.SetDock(actions, Dock.Right); row.Children.Add(actions);

        void Select(string id)
        {
            foreach (var (known, (_, tab, _, line)) in tabs)
            {
                bool selected = known == id;
                tab.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
                if (selected) tab.SetResourceReference(Control.ForegroundProperty, "SettingsTextPrimary"); else tab.ClearValue(Control.ForegroundProperty);
                AutomationProperties.SetItemStatus(tab, selected ? Loc.S("settingsagents_styles.selected") : "");
                line.Visibility = selected ? Visibility.Visible : Visibility.Hidden;
            }
            actions.Visibility = id == AgentStyle.DefaultId ? Visibility.Hidden : Visibility.Visible;
        }
        foreach (var style in styles)
        {
            string id = style.Id, name = StyleName(style);
            TextBlock Words() => new BrowserLabel() { Text = name, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 240 };
            var sizer = Words(); sizer.FontWeight = FontWeights.SemiBold; sizer.Visibility = Visibility.Hidden;
            var words = Words();
            var content = new Grid(); content.Children.Add(sizer); content.Children.Add(words);
            var tab = new Button { Content = content, Style = (Style)FindResource("SettingsGlyphButton"), FontSize = 13, Height = 40 };
            AutomationProperties.SetName(tab, name);
            if (name.Length > 16) tab.ToolTip = name;
            tab.Click += (_, _) => { if (_agentStyleShown != id && chosen(id)) Select(id); };
            var place = new Grid { Margin = new Thickness(0, 0, 22, 0) };
            place.Children.Add(tab);
            var line = new Border { Height = 2, CornerRadius = new CornerRadius(1), Background = UI.Brush(_palette.Accent), VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, -1), IsHitTestVisible = false };
            place.Children.Add(line);
            strip.Children.Add(place);
            tabs[id] = (place, tab, [sizer, words], line);
        }
        row.Children.Add(strip);
        Select(shown.Id);
        if (_agentStyleRenaming && !shown.IsDefault && tabs.TryGetValue(shown.Id, out var renamed))
        {
            _agentStyleRenaming = false;
            RenameField(renamed.Place, renamed.Tab, renamed.Words, shown, strip, false);
        }
        return row;
    }

    private void RenameField(Grid place, Button tab, TextBlock[] words, AgentStyle style, Panel strip, bool focus)
    {
        if (place.Visibility != Visibility.Visible) return;
        string id = style.Id, name = style.Name;
        var box = new TextBox { Style = (Style)FindResource("SettingsField"), Height = 28, FontSize = 12.5, Padding = new Thickness(6, 0, 6, 0), Width = 220,
            MaxLength = AgentStyle.MaxName, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 22, 6), Text = name };
        AutomationProperties.SetName(box, Loc.S("settingsagents_styles.style_name"));
        strip.Children.Insert(strip.Children.IndexOf(place) + 1, box);
        place.Visibility = Visibility.Collapsed;
        bool editing = true;
        void Finish(bool keep)
        {
            if (!editing) return;
            editing = false;
            string text = box.Text.Trim();
            if (text.Length > AgentStyle.MaxName) text = text[..AgentStyle.MaxName];
            strip.Children.Remove(box); place.Visibility = Visibility.Visible;
            if (!keep || text.Length == 0 || text == name) return;
            foreach (var line in words) line.Text = text;
            AutomationProperties.SetName(tab, text);
            tab.ToolTip = text.Length > 16 ? text : null;
            EditStyle(id, found => found.Name = text);
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Finish(true); tab.Focus(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Finish(false); tab.Focus(); e.Handled = true; }
        };
        box.LostKeyboardFocus += (_, _) => Finish(true);
        if (focus) { box.Focus(); box.SelectAll(); }
        else
        {
            box.CaretIndex = box.Text.Length;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { if (box.IsVisible) { box.Focus(); box.SelectAll(); } });
        }
    }

    private void NewStyle()
    {
        var styles = S.AgentStyles ?? [];
        int n = Math.Max(1, styles.Count);
        while (styles.Any(style => style.Name == Loc.S("settingsagents_styles.style", n))) n++;
        var made = AgentStyle.Default();
        made.Id = Guid.NewGuid().ToString("N"); made.Name = Loc.S("settingsagents_styles.style", n);
        Change(s => s.AgentStyles.Add(made.Copy()));
        _agentStyleShown = made.Id;
        ShowPage(_page);
    }

    private void DeleteStyle(AgentStyle style, IReadOnlyList<AgentHarness> users)
    {
        string text = Loc.S("settingsagents_styles.delete", style.Name);
        if (users.Count > 0)
            text += Environment.NewLine + Loc.T($"使用它的工具（{string.Join("、", users.Select(user => user.Name))}）将改用“默认”。",
                $"The tools that use it ({string.Join(", ", users.Select(user => user.Name))}) will use “Default”.");
        if (!Confirm(Loc.S("settingsagents_styles.delete_style"), text, Loc.S("common.delete"))) return;
        string id = style.Id;
        Change(s =>
        {
            s.AgentStyles.RemoveAll(known => known.Id == id);
            foreach (var tool in s.AgentStyleOf.Where(pair => pair.Value == id).Select(pair => pair.Key).ToList()) s.AgentStyleOf.Remove(tool);
        });
        _agentStyleShown = AgentStyle.DefaultId;
        ShowPage(_page);
    }

    private FrameworkElement StyleUsers(AgentStyle style, IReadOnlyList<AgentHarness> on, IReadOnlyList<AgentHarness> users, Action refresh)
    {
        var row = new DockPanel { Margin = new Thickness(0, 12, 0, 12) };
        var others = on.Where(harness => !users.Contains(harness)).ToList();
        if (others.Count > 0)
        {
            var add = AddToolButton(style, others, refresh);
            add.VerticalAlignment = VerticalAlignment.Top; add.Margin = new Thickness(16, -3, -7, 0);
            DockPanel.SetDock(add, Dock.Right); row.Children.Add(add);
        }
        var left = new StackPanel();
        left.Children.Add(TextLine(Loc.S("settingsagents_styles.tools_using_this_style"), 13, TextPrimary, FontWeights.SemiBold));
        if (users.Count == 0)
        {
            var none = TextLine(on.Count == 0 ? Loc.S("settingsagents_styles.no_tool_is_turned_on_yet") : Loc.S("settingsagents_styles.no_tool_uses_this_style_yet"), 12, TextTertiary);
            none.Margin = new Thickness(0, 6, 0, 0);
            left.Children.Add(none);
        }
        else
        {
            var items = new WrapPanel { Margin = new Thickness(0, 6, 0, -6) };
            foreach (var user in users)
            {
                var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 6) };
                var icon = NoticeAppIcon(user.Name, _app.Agents?.ToolIcon(user.Id) ?? AgentIcons.Ref(user.Id), 16, _app.Notices);
                icon.Margin = IconBesideWords(6); icon.VerticalAlignment = VerticalAlignment.Center;
                item.Children.Add(icon);
                var name = TextLine(user.Name, 12, TextPrimary); name.VerticalAlignment = VerticalAlignment.Center;
                item.Children.Add(name);
                if (!style.IsDefault)
                {
                    string tool = user.Id;
                    var drop = GlyphButton("M 0.5,0.5 L 7.5,7.5 M 7.5,0.5 L 0.5,7.5", 8, 8, Loc.S("common.remove_2") + user.Name, () =>
                    {
                        Change(s => s.AgentStyleOf.Remove(tool));
                        refresh();
                    });
                    drop.Width = 18; drop.Height = 18; drop.Margin = new Thickness(3, 1, -5, 0); drop.VerticalAlignment = VerticalAlignment.Center;
                    drop.ToolTip = Loc.S("settingsagents_styles.remove_it_uses_default_again");
                    if (drop.Content is Shape cross) cross.StrokeThickness = 1.2;
                    item.Children.Add(drop);
                }
                items.Children.Add(item);
            }
            left.Children.Add(items);
        }
        row.Children.Add(left);
        return row;
    }

    private static Thickness IconBesideWords(double gap) => new(0, 1.5, gap, 0);

    private Button AddToolButton(AgentStyle style, IReadOnlyList<AgentHarness> others, Action refresh)
    {
        Button? add = null;
        add = TextAction(Loc.S("settingsagents_styles.add_a_tool_2"), () =>
        {
            var popup = new Popup
            {
                PlacementTarget = add, Placement = PlacementMode.Custom, StaysOpen = false, AllowsTransparency = true,
                CustomPopupPlacementCallback = (size, target, _) => [new CustomPopupPlacement(new Point(target.Width - size.Width, target.Height + 4), PopupPrimaryAxis.Horizontal)]
            };
            popup.Child = AgentStyleMenu(others, tool =>
            {
                popup.IsOpen = false;
                string id = tool.Id, chosen = style.Id;
                Change(s => { if (chosen == AgentStyle.DefaultId) s.AgentStyleOf.Remove(id); else s.AgentStyleOf[id] = chosen; });
                refresh();
            });
            popup.IsOpen = true;
        });
        AutomationProperties.SetName(add, Loc.S("settingsagents_styles.add_a_tool")); AutomationProperties.SetAutomationId(add, "AgentStyleAdd");
        return add;
    }

    private Border AgentStyleMenu(IReadOnlyList<AgentHarness> others, Action<AgentHarness> chosen)
    {
        var items = new StackPanel();
        foreach (var tool in others)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = NoticeAppIcon(tool.Name, _app.Agents?.ToolIcon(tool.Id) ?? AgentIcons.Ref(tool.Id), 16, _app.Notices); icon.Margin = IconBesideWords(8); icon.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(icon);
            var name = TextLine(tool.Name, 12.5, TextPrimary); name.VerticalAlignment = VerticalAlignment.Center; name.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(name, 1); grid.Children.Add(name);
            string now = StyleName(S.AgentStyleFor(tool.Id));
            var uses = TextLine(now, 11.5, TextTertiary); uses.VerticalAlignment = VerticalAlignment.Center; uses.Margin = new Thickness(18, 0, 0, 0);
            uses.TextTrimming = TextTrimming.CharacterEllipsis; uses.MaxWidth = 160;
            Grid.SetColumn(uses, 2); grid.Children.Add(uses);
            var item = ActionButton("", () => chosen(tool)); item.Content = grid;
            item.HorizontalContentAlignment = HorizontalAlignment.Stretch; item.Height = 32; item.Padding = new Thickness(8, 0, 8, 0);
            AutomationProperties.SetName(item, tool.Name + Loc.S("common.text") + now + Loc.S("common.text_3"));
            items.Children.Add(item);
        }
        return new Border { Child = items, MinWidth = 236, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(5) };
    }

    private FrameworkElement MomentRow(AgentStyle style, AgentMoment moment, AgentHarness? sample)
    {
        var holder = new Border();
        holder.Child = MomentBody(holder, style, moment, sample, false);
        return holder;
    }

    private FrameworkElement MomentBody(Border holder, AgentStyle style, AgentMoment moment, AgentHarness? sample, bool focus)
    {
        var look = style.Of(moment);
        string name = MomentName(moment), id = style.Id;
        var row = new Grid { MinHeight = 46 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MomentNameWidth + MomentGap) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MomentSampleWidth + MomentGap) });

        var title = TextLine(name, 13, TextPrimary, FontWeights.SemiBold); title.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(title);
        var about = TextLine(MomentText(moment), 12, TextSecondary);
        about.TextWrapping = TextWrapping.Wrap; about.VerticalAlignment = VerticalAlignment.Center; about.Margin = new Thickness(0, 6, MomentGap, 6);
        Grid.SetColumn(about, 1); row.Children.Add(about);
        ComboBox? combo = null;
        combo = ProfileCombo(name, MomentModes, MomentMode(look), mode =>
        {
            ChooseMode(id, moment, mode);
            bool focused = combo!.IsKeyboardFocusWithin;
            if (S.AgentStyles?.FirstOrDefault(known => known.Id == id) is not { } now) return;
            Dispatcher.BeginInvoke(() => holder.Child = MomentBody(holder, now, moment, sample, focused));
        }, 160);
        combo.VerticalAlignment = VerticalAlignment.Center;
        if (focus) combo.Loaded += (_, _) => combo.Focus();
        Grid.SetColumn(combo, 2); row.Children.Add(combo);

        var send = SampleButton(name, () =>
        {
            if (S.AgentStyles?.FirstOrDefault(known => known.Id == id) is { } now) _app.Notices.SendAgentSample(now, moment, sample);
        });
        send.Visibility = look.Show == AgentShow.None ? Visibility.Hidden : Visibility.Visible;
        Grid.SetColumn(send, 3); row.Children.Add(send);

        if (look.Show is AgentShow.None or AgentShow.Text || !look.Own) return row;
        var both = new StackPanel();
        both.Children.Add(row); both.Children.Add(OwnLookForm(id, moment, look, name));
        return both;
    }

    private Button SampleButton(string name, Action send)
    {
        var button = GlyphButton("M 1.5,1 L 10.5,6.5 L 1.5,12 Z", 12, 13, Loc.S("settingsagents_styles.send_an_example_2") + name, send);
        if (button.Content is Shape mark) mark.StrokeLineJoin = PenLineJoin.Round;
        button.Width = MomentSampleWidth; button.Height = MomentSampleWidth; button.HorizontalAlignment = HorizontalAlignment.Right; button.VerticalAlignment = VerticalAlignment.Center;
        button.ToolTip = Loc.S("settingsagents_styles.send_an_example");
        return button;
    }

    private Grid LookKindRow(string name, string about, Action send)
    {
        var row = new Grid { MinHeight = 46 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MomentNameWidth + MomentGap) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MomentSampleWidth + MomentGap) });
        var title = TextLine(name, 13, TextPrimary, FontWeights.SemiBold); title.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(title);
        var words = TextLine(about, 12, TextSecondary);
        words.TextWrapping = TextWrapping.Wrap; words.VerticalAlignment = VerticalAlignment.Center; words.Margin = new Thickness(0, 6, MomentGap, 6);
        Grid.SetColumn(words, 1); row.Children.Add(words);
        var button = SampleButton(name, send);
        Grid.SetColumn(button, 2); row.Children.Add(button);
        return row;
    }

    private void ChooseMode(string id, AgentMoment moment, int mode) => EditStyle(id, style =>
    {
        var look = style.Of(moment);
        switch (mode)
        {
            case 0: look.Show = AgentShow.None; break;
            case 1: look.Show = AgentShow.Text; look.Own = false; break;
            case 2: look.Show = AgentShow.Flash; look.Own = false; break;
            case 3: look.Show = AgentShow.Stay; look.Own = false; break;
            default:
                var show = mode == 4 ? AgentShow.Flash : AgentShow.Stay;
                if (look.Show != show) { look.Show = show; KindOf(look, moment); }
                if (Untouched(look.Look)) look.Look = AgentMomentLook.Fresh(moment, look.Show);
                look.Own = true;
                break;
        }
    });

    private static bool Untouched(NoticeStyle look)
    {
        var made = new NoticeStyle();
        return look.Seconds == made.Seconds && look.Liquid == made.Liquid && look.Light == made.Light && look.Color == made.Color && look.Sound == made.Sound;
    }

    private static void KindOf(AgentMomentLook look, AgentMoment moment)
    {
        var fresh = AgentMomentLook.Fresh(moment, look.Show);
        look.Look.Liquid = fresh.Liquid; look.Look.Light = fresh.Light; look.Look.Sound = fresh.Sound;
    }

    private FrameworkElement OwnLookForm(string id, AgentMoment moment, AgentMomentLook look, string name)
    {
        void Edit(Action<AgentMomentLook> edit) => EditStyle(id, style => edit(style.Of(moment)));
        void EditLook(Action<NoticeStyle> edit) => Edit(own => edit(own.Look));
        FrameworkElement time;
        if (look.Show == AgentShow.Flash)
        {
            string title = Loc.S("settingsagents_styles.shown_for");
            time = LookCell(title, LookSlider(name + " " + title, look.Look.Seconds, NoticeStyle.SecondsSteps,
                seconds => seconds.ToString("0.#", CultureInfo.InvariantCulture) + Loc.S("common.s"), seconds => EditLook(own => own.Seconds = seconds)));
        }
        else
        {
            string title = Loc.S("settingsagents_styles.stays_at_most");
            string hint = Loc.S("settingsagents_styles.not_handled_by_then_the_notice");
            time = LookCell(title, LookSlider(name + " " + title, look.StaySeconds, [.. AgentMomentLook.StaySteps.Select(step => (double)step)],
                StayText, seconds => Edit(own => own.StaySeconds = (int)seconds)), hint);
        }
        return LookForm(time, look.Look, look.Show == AgentShow.Stay ? NoticeLevel.Persistent : NoticeLevel.Glow, EditLook, "AgentLook" + id + moment, name,
            Loc.S("settingsagents_styles.the_tool_s_color"));
    }

    private UniformGrid LookForm(FrameworkElement? time, NoticeStyle look, NoticeLevel level, Action<Action<NoticeStyle>> edit, string group, string name, string appColor)
    {
        var form = new UniformGrid { Columns = 2, Margin = new Thickness(MomentNameWidth + MomentGap, 2, MomentSampleWidth + MomentGap - 40, 4) };
        if (time is not null) form.Children.Add(time);
        string colorTitle = Loc.S("settingsagents_styles.glow_color");
        var colors = LookCell(colorTitle, LightSwatches(look, edit, group, name + " " + colorTitle, appColor));
        string effect = Loc.S("settingsagents_styles.motion"), glowTitle = Loc.S("settingsagents_styles.glow");
        double motionWidth = Loc.IsEnglish ? 260 : 230;
        var (motion, glow) = MotionAndGlow(level, look, edit, name + " " + effect, group + "Motion", name + " " + glowTitle, colors, motionWidth);

        form.Children.Add(LookCell(effect, motion));
        form.Children.Add(LookCell(glowTitle, glow));
        form.Children.Add(colors);
        string sound = Loc.S("settingsagents_styles.sound");
        form.Children.Add(LookCell(sound, SoundCombo(level, look, edit, name + " " + sound, 160)));
        double need = Math.Max(Math.Max(motionWidth, LookSliderWidth + 12 + 56), 8 * 32 + 7 * 6);
        form.SizeChanged += (_, e) =>
        {
            int columns = e.NewSize.Width / 2 - 40 >= need ? 2 : 1;
            if (form.Columns != columns) form.Columns = columns;
        };
        return form;
    }

    private FrameworkElement LookCell(string title, FrameworkElement control, string? help = null)
    {
        var cell = new StackPanel { Margin = new Thickness(0, 0, 40, 14) };
        var label = TextLine(title, 11.5, TextSecondary);
        cell.Children.Add(help is null ? label : new HelpHeading(label, HelpIcon(title, () => help, 12)) { LabelHeight = true, HorizontalAlignment = HorizontalAlignment.Left });
        control.HorizontalAlignment = HorizontalAlignment.Left; control.VerticalAlignment = VerticalAlignment.Center;
        cell.Children.Add(new Border { Child = control, MinHeight = 30, Margin = new Thickness(0, 6, 0, 0) });
        return cell;
    }

    private FrameworkElement LookSlider(string title, double value, double[] steps, Func<double, string> text, Action<double> changed)
    {
        var shown = TextLine(text(steps.MinBy(step => Math.Abs(step - value))), 12.5, TextPrimary);
        shown.VerticalAlignment = VerticalAlignment.Center; shown.MinWidth = 56; shown.Margin = new Thickness(12, 0, 0, 0);
        var (slider, _) = NumericControls(title, value, 0, 0, 1, "", number => { shown.Text = text(number); changed(number); }, steps);
        slider.Width = LookSliderWidth; slider.VerticalAlignment = VerticalAlignment.Center;
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(slider); line.Children.Add(shown);
        return line;
    }
}
