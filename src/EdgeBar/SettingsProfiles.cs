using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    internal const int ProfilesPage = 16;

    private void ChangeShared(Action<AppSettings> edit, bool rebuild = false)
    {
        var settings = _app.Settings.Copy(); edit(settings); _app.UpdateSettings(settings);
        if (rebuild && IsLoaded && _page == ProfilesPage) ShowPage(ProfilesPage);
    }

    internal void ProfilesChanged()
    {
        if (!IsLoaded) return;
        if (_preview) EndPreview();
        ShowPage(_page);
    }

    private void ProfilesSettings()
    {
        var shared = _app.Settings;
        if (_app.HoldingRule is { } holding)
        {
            string app = AppName(holding.Name, holding.Path);
            ProfileNotice(_palette.Accent, holding.Trigger == ProfileTrigger.Foreground
                ? Loc.S("settingsprofiles.an_automatic_switch_rule_applies_is", app)
                : Loc.S("settingsprofiles.an_automatic_switch_rule_applies_is_2", app));
        }
        var create = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), IsEnabled = shared.Profiles.Count < Profiles.Maximum,
            Opacity = shared.Profiles.Count < Profiles.Maximum ? 1 : .4 };
        create.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        create.SetResourceReference(Border.BackgroundProperty, "SettingsInput");
        var pair = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, blank, corners) in new[] { (Loc.S("settingsprofiles.new_from_current"), false, new CornerRadius(5, 0, 0, 5)),
            (Loc.S("settingsprofiles.new_with_defaults"), true, new CornerRadius(0, 5, 5, 0)) })
        {
            if (pair.Children.Count > 0)
            {
                var rule = new Border { Width = 1 };
                rule.SetResourceReference(Border.BackgroundProperty, "SettingsBorder");
                pair.Children.Add(rule);
            }
            var button = new Button { Content = label, Style = (Style)FindResource("SettingsJoinedButton"), Tag = corners };
            button.Click += (_, _) => { var id = Guid.NewGuid(); _renamingProfile = id; _app.CreateProfile(id, blank); };
            pair.Children.Add(button);
        }
        create.Child = pair;
        SectionTitle(Loc.S("settingsprofiles.profiles"), create);
        Group([.. shared.Profiles.Select(profile => ProfileRow(shared, profile))]);
        DisplayProfiles(shared);
        ProfileRules(shared);
        BackupSettings();
    }

    private void ProfileNotice(string color, string text)
    {
        var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = UI.Brush(color) };
        var words = new MarkedLine(dot, TextLine(text, 12.5, TextPrimary), 10) { MinHeight = 36 };
        var frame = new Border { Child = words, CornerRadius = new CornerRadius(10), BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 0, 20) };
        frame.SetResourceReference(Border.BackgroundProperty, "SettingsInset");
        _content.Children.Add(frame);
    }

    private Guid? _renamingProfile;

    private FrameworkElement ProfileRow(AppSettings shared, AppProfile profile)
    {
        string name = Profiles.Name(profile);
        var id = profile.Id;
        bool current = id == shared.CurrentProfile;
        var row = new Grid { MinHeight = 52 };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 12, 6) };
        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        var title = new Button { Content = name, Style = (Style)FindResource("SettingsCardName"), FontSize = 13, FontWeight = FontWeights.SemiBold,
            Foreground = UI.Brush(TextPrimary), Margin = new Thickness(-4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = Loc.S("common.click_to_rename") };
        AutomationProperties.SetName(title, Loc.S("settingsdevices.rename") + name);
        var box = new TextBox { Style = (Style)FindResource("SettingsField"), Height = 26, FontSize = 12.5, Padding = new Thickness(6, 0, 6, 0), Width = 220,
            Visibility = Visibility.Collapsed, MaxLength = Profiles.MaximumName };
        AutomationProperties.SetName(box, Loc.S("settingsprofiles.profile_name"));
        heading.Children.Add(title); heading.Children.Add(box);
        if (current)
        {
            var mark = TextLine(Loc.S("settingsprofiles.in_use"), 11, _palette.Accent);
            heading.Children.Add(new Border { Child = mark, BorderBrush = UI.Brush(_palette.Accent), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9),
                Padding = new Thickness(7, 0, 7, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        labels.Children.Add(heading);
        row.Children.Add(labels);
        bool editing = false;
        void Edit() { editing = true; box.Text = name; title.Visibility = Visibility.Collapsed; box.Visibility = Visibility.Visible; box.Focus(); box.SelectAll(); }
        void Finish(bool keep)
        {
            if (!editing) return;
            editing = false;
            string text = Profiles.Clean(box.Text);
            box.Visibility = Visibility.Collapsed; title.Visibility = Visibility.Visible;
            if (!keep || text.Length == 0 || text == name) return;
            Dispatcher.BeginInvoke(() => ChangeShared(s => { if (Profiles.Find(s, id) is { } found) found.Name = Profiles.FreeName(s, text, id); }));
        }
        title.Click += (_, _) => Edit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Finish(true); e.Handled = true; }
            else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; }
        };
        box.LostKeyboardFocus += (_, _) => Finish(true);
        if (_renamingProfile == id) { _renamingProfile = null; Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, Edit); }

        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (!current)
        {
            var use = ActionButton(Loc.S("settingsprofiles.use"), () => _app.ChooseProfile(id)); use.Style = (Style)FindResource("SettingsOutlineButton");
            AutomationProperties.SetName(use, Loc.S("settingsprofiles.use_2") + name); use.Margin = new Thickness(0, 0, 4, 0);
            controls.Children.Add(use);
        }
        Button? more = null;
        more = GlyphButton("M 1.9,2 L 2.1,2 M 6.9,2 L 7.1,2 M 11.9,2 L 12.1,2", 14, 4, Loc.S("settingsprofiles.more") + name, () =>
        {
            var menu = AppMenu(more!);
            var rename = new MenuItem { Header = Loc.S("settingsagents_styles.rename") }; rename.Click += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, Edit);
            var copy = new MenuItem { Header = Loc.S("common.copy"), IsEnabled = _app.Settings.Profiles.Count < Profiles.Maximum };
            copy.Click += (_, _) => ChangeShared(s => s.Profiles.Add(Profiles.Duplicate(s, id, Profiles.NextName(s))));
            var delete = new MenuItem { Header = Loc.S("common.delete"), IsEnabled = !current };
            delete.Click += (_, _) =>
            {
                var now = _app.Settings;
                var lines = new List<string> { Loc.S("settingsagents_styles.delete", name) };
                if (now.Display == DisplayPlacement.Chosen && now.DisplayMonitors.Any(d => d.Profile == id))
                    lines.Add(Loc.S("settingsprofiles.displays_that_use_it_will_change"));
                string Apps(IEnumerable<ProfileRule> rules) => string.Join(Loc.S("common.text_4"), rules.Select(r => AppName(r.Name, r.Path)).Distinct());
                if (now.ProfileRules.Where(r => r.Profile == id).ToList() is { Count: > 0 } switching)
                    lines.Add(Loc.S("settingsprofiles.the_automatic_switch_rules_for_will", Apps(switching)));
                if (now.ProfileRules.Where(r => r.Displays.Any(d => d.Profile == id)).ToList() is { Count: > 0 } showing)
                    lines.Add(Loc.S("settingsprofiles.in_the_rules_for_displays_that", Apps(showing)));
                string text = string.Join(Environment.NewLine, lines);
                if (!Confirm(Loc.S("settingsprofiles.delete_profile"), text, Loc.S("common.delete"))) return;
                ChangeShared(s => s.Profiles.RemoveAll(p => p.Id == id));
            };
            menu.Items.Add(rename); menu.Items.Add(copy); menu.Items.Add(new Separator()); menu.Items.Add(delete);
            menu.IsOpen = true;
        });
        if (more.Content is System.Windows.Shapes.Path dots) dots.StrokeThickness = 2.2;
        more.Width = 28; more.Height = 28;
        controls.Children.Add(more);
        Grid.SetColumn(controls, 1); row.Children.Add(controls);
        return row;
    }

    private ComboBox ProfileCombo(string name, IReadOnlyList<string> options, int selected, Action<int> chosen, double width = 200)
    {
        var combo = new ComboBox { Width = width, Style = (Style)FindResource("SettingsCombo"), ItemsSource = options.ToList(), SelectedIndex = Math.Clamp(selected, 0, options.Count - 1) };
        AutomationProperties.SetName(combo, name); PopupMotion.Attach(combo);
        int last = combo.SelectedIndex;
        combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex < 0 || combo.SelectedIndex == last) return; last = combo.SelectedIndex; chosen(last); };
        return combo;
    }

    private static string InUseLabel => Loc.S("settingsprofiles.follow_the_profile_in_use");
    private static string NoPanelLabel => Loc.S("settingsprofiles.no_panel");

    private static string DisplayUsually(AppSettings shared, DisplayInfo display, IReadOnlyList<DisplayInfo> displays)
    {
        if (shared.Display != DisplayPlacement.Chosen)
            return display.Primary || (!displays.Any(d => d.Primary) && displays[0] == display) ? Loc.S("settingsprofiles.profile_in_use") : Loc.S("settingsprofiles.no_panel_2");
        if (shared.DisplayMonitors.FirstOrDefault(c => c.Id == display.Id) is not { } own) return Loc.S("settingsprofiles.no_panel_2");
        return own.Profile is { } id && Profiles.Find(shared, id) is { } profile ? Profiles.Name(profile) : Loc.S("settingsprofiles.profile_in_use");
    }

    private void DisplayProfiles(AppSettings shared)
    {
        var displays = Displays.Current();
        bool chosenMode = shared.Display == DisplayPlacement.Chosen;
        var missing = chosenMode ? shared.DisplayMonitors.Where(c => displays.All(d => d.Id != c.Id)).ToList() : [];
        if (displays.Count < 2 && missing.Count == 0) return;
        SectionTitle(Loc.S("settingsbackup.displays"));
        var modes = new UniformGrid { Columns = 2, Width = 240 };
        foreach (var (placement, name) in new[] { (DisplayPlacement.Primary, Loc.S("settingsprofiles.primary_only")), (DisplayPlacement.Chosen, Loc.S("settingsprofiles.choose_displays")) })
        {
            var option = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = name, IsChecked = shared.Display == placement, GroupName = "Display" };
            AutomationProperties.SetName(option, Loc.S("settingsprofiles.show_on_2") + name);
            option.Checked += (_, _) =>
            {
                if (_app.Settings.Display == placement) return;
                var start = displays.FirstOrDefault(d => d.Primary) ?? displays.FirstOrDefault();
                ChangeShared(s =>
                {
                    s.Display = placement;
                    if (placement == DisplayPlacement.Chosen && s.DisplayMonitors.Count == 0 && start is not null) s.DisplayMonitors.Add(new ChosenDisplay(start.Id, start.Name));
                });
                ShowPage(ProfilesPage);
            };
            modes.Children.Add(option);
        }
        var rows = new List<FrameworkElement> { Row(Loc.S("settingsprofiles.show_on"), SegmentBorder(modes)) };
        if (chosenMode)
        {
            var options = new List<string> { InUseLabel };
            options.AddRange(shared.Profiles.Select(Profiles.Name));
            options.Add(NoPanelLabel);
            int hidden = options.Count - 1;
            foreach (var display in displays)
            {
                var own = shared.DisplayMonitors.FirstOrDefault(c => c.Id == display.Id);
                int selected = own is null ? hidden : own.Profile is { } id && shared.Profiles.FindIndex(p => p.Id == id) is >= 0 and var at ? at + 1 : 0;
                string label = Displays.Label(display, displays) + (display.Primary ? Loc.S("settingsbackup.primary") : "");
                var combo = ProfileCombo(label, options, selected, index =>
                {
                    if (index == hidden && _app.Settings.DisplayMonitors.All(c => c.Id == display.Id))
                    { SaveStatus(Loc.S("settingsprofiles.at_least_one_display_must_show"), true); ShowPage(ProfilesPage); return; }
                    SaveStatus("");
                    Guid? profile = index > 0 && index < hidden ? _app.Settings.Profiles[index - 1].Id : null;
                    ChangeShared(s =>
                    {
                        s.DisplayMonitors.RemoveAll(c => c.Id == display.Id);
                        if (index != hidden) s.DisplayMonitors.Add(new ChosenDisplay(display.Id, display.Name) { Profile = profile });
                    });
                });
                rows.Add(DisplayLine(Row(label, combo)));
            }
            foreach (var gone in missing)
            {
                string label = (gone.Name.Length > 0 ? gone.Name : Loc.S("common.display")) + Loc.S("settingsmonitor.not_connected");
                rows.Add(DisplayLine(Row(label, RemoveButton(label, () => ChangeShared(s => s.DisplayMonitors.RemoveAll(c => c.Id == gone.Id))))));
            }
        }
        Group([.. rows]);
    }

    private static Grid DisplayLine(Grid line)
    {
        if (line.Children[0] is StackPanel { Children: [HelpHeading or TextBlock] } labels && labels.Children[0] is TextBlock plain) plain.FontWeight = FontWeights.Normal;
        return line;
    }

    private void ProfileRules(AppSettings shared)
    {
        SectionTitle(Loc.S("settingsprofiles.switch_automatically"));
        PlayerNote(Loc.S("settingsprofiles.while_the_app_runs_or_is"));
        var head = new Grid { MinHeight = 44 };
        head.ColumnDefinitions.Add(new ColumnDefinition()); head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = TextLine(Loc.S("settingsprofiles.rules"), 13, TextPrimary, FontWeights.SemiBold); label.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(label);
        int n = shared.ProfileRules.Count;
        var count = TextLine(n == 0 ? Loc.S("common.none_2") : Loc.T($"{n} 条", n == 1 ? "1 rule" : $"{n} rules"), 12, TextTertiary);
        count.VerticalAlignment = VerticalAlignment.Center; count.Margin = new Thickness(0, 0, 12, 0);
        var add = AddAppButton(Loc.S("settingsprofiles.add_an_automatic_switch_rule"), RuleMenu);
        add.IsEnabled = n < Profiles.MaximumRules;
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(count); controls.Children.Add(add);
        Grid.SetColumn(controls, 1); head.Children.Add(controls);
        var displays = Displays.Current();
        _ruleOptions.Clear();
        if (n == 0) { Group(head); return; }
        var rows = new StackPanel();
        foreach (var rule in shared.ProfileRules) rows.Children.Add(RuleRow(shared, rule, rows, displays));
        UpdateDividers(rows);
        Group(head, rows);
    }

    private const double RuleRowHeight = 44;
    private readonly HashSet<Guid> _openRules = [];
    private readonly List<(Border Row, FrameworkElement Picks, Button Arrow, Guid Id)> _ruleOptions = [];
    private void CloseRuleOptions()
    {
        _openRules.Clear();
        foreach (var (row, picks, arrow, _) in _ruleOptions) { picks.Visibility = Visibility.Collapsed; PointArrow(arrow, false); row.Height = RuleRowHeight; }
    }

    private Border RuleRow(AppSettings shared, ProfileRule rule, StackPanel rows, IReadOnlyList<DisplayInfo> displays)
    {
        var id = rule.Id;
        void Edit(Action<ProfileRule> edit) => ChangeShared(s => { if (s.ProfileRules.FirstOrDefault(r => r.Id == id) is { } found) edit(found); });
        string name = AppName(rule.Name, rule.Path);

        var picks = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        void Enable(bool on) { picks.IsEnabled = on; picks.Opacity = on ? 1 : .5; }
        Enable(rule.Enabled);
        var triggers = new UniformGrid { Columns = 2, Width = 240 };
        foreach (var (trigger, text) in new[] { (ProfileTrigger.Running, Loc.S("settingsprofiles.while_it_runs")), (ProfileTrigger.Foreground, Loc.S("settingsprofiles.while_in_front")) })
        {
            var option = new RadioButton { Content = text, Style = (Style)FindResource("SettingsSegment"), GroupName = "Trigger" + id.ToString("N"), IsChecked = rule.Trigger == trigger };
            AutomationProperties.SetName(option, name + " · " + text);
            option.Checked += (_, _) => Edit(r => r.Trigger = trigger);
            triggers.Children.Add(option);
        }
        picks.Children.Add(Row(Loc.S("settingsprofiles.when"), SegmentBorder(triggers)));
        var profiles = new List<string> { Loc.S("settingsprofiles.keep_the_profile_in_use") };
        profiles.AddRange(shared.Profiles.Select(Profiles.Name));
        int selected = rule.Profile is { } wanted && shared.Profiles.FindIndex(p => p.Id == wanted) is >= 0 and var at ? at + 1 : 0;
        picks.Children.Add(Row(Loc.S("settingsprofiles.switch_to"), ProfileCombo(name + " · " + Loc.S("settingsprofiles.switch_to"), profiles, selected,
            choice => Edit(r => r.Profile = choice == 0 ? null : shared.Profiles[choice - 1].Id))));
        var through = new UniformGrid { Columns = 2, Width = 240 };
        foreach (var (on, text) in new[] { (true, Loc.S("settingsprofiles.turn_on")), (false, Loc.S("settingsprofiles.leave_as_is")) })
        {
            var option = new RadioButton { Content = text, Style = (Style)FindResource("SettingsSegment"), GroupName = "Through" + id.ToString("N"), IsChecked = rule.ClickThrough == on };
            AutomationProperties.SetName(option, name + " · " + Loc.S("settingsprofiles.mouse_pass_through") + " · " + text);
            option.Checked += (_, _) => Edit(r => r.ClickThrough = on);
            through.Children.Add(option);
        }
        picks.Children.Add(Row(Loc.S("settingsprofiles.mouse_pass_through"), SegmentBorder(through)));
        foreach (var display in displays)
        {
            string label = displays.Count == 1 ? Loc.S("settingsmusic.panel") : Displays.Label(display, displays) + (display.Primary ? Loc.S("settingsbackup.primary") : "");
            var options = new List<string> { Loc.S("settingsprofiles.as_the_display_is_set", DisplayUsually(shared, display, displays)), InUseLabel };
            options.AddRange(shared.Profiles.Select(Profiles.Name));
            options.Add(NoPanelLabel);
            int hidden = options.Count - 1;
            var own = rule.Displays.FirstOrDefault(d => d.Id == display.Id);
            int pick = own is null ? 0 : own.Hidden ? hidden : own.Profile is { } shown && shared.Profiles.FindIndex(p => p.Id == shown) is >= 0 and var place ? 2 + place : 1;
            picks.Children.Add(DisplayLine(Row(label, ProfileCombo(name + " · " + label, options, pick, choice => Edit(r =>
            {
                r.Displays.RemoveAll(d => d.Id == display.Id);
                if (choice == 0) return;
                r.Displays.Add(new ProfileRuleDisplay { Id = display.Id, Name = display.Name, Hidden = choice == hidden, Profile = choice >= 2 && choice < hidden ? shared.Profiles[choice - 2].Id : null });
            }), 260))));
        }

        Button arrow = null!;
        Border item = null!;
        void Show(bool open)
        {
            if (open) _openRules.Add(id); else _openRules.Remove(id);
            picks.Visibility = open ? Visibility.Visible : Visibility.Collapsed; PointArrow(arrow, open);
            item.Height = open ? double.NaN : RuleRowHeight;
        }
        arrow = ChevronButton(Loc.S("settingsprofiles.show_the_rule", name), () => Show(!_openRules.Contains(id)));
        arrow.Margin = new Thickness(2, 0, 0, 0);
        var heading = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        heading.Children.Add(AppIcon(rule.Path));
        var title = TextLine(name, 13, TextPrimary, FontWeights.SemiBold); title.TextTrimming = TextTrimming.CharacterEllipsis; title.VerticalAlignment = VerticalAlignment.Center;
        heading.Children.Add(title);
        var file = TextLine(FileName(rule.Name, rule.Path), 11.5, TextTertiary); file.Margin = new Thickness(8, 1, 0, 0); file.VerticalAlignment = VerticalAlignment.Center;
        if (rule.Path.Length > 0) file.ToolTip = rule.Path;
        heading.Children.Add(file);
        heading.Children.Add(arrow);
        if (_app.HoldingRule?.Id == id)
        {
            var on = TextLine(Loc.S("settingsprofiles.active"), 11.5, _palette.Accent); on.Margin = new Thickness(8, 1, 0, 0); on.VerticalAlignment = VerticalAlignment.Center;
            heading.Children.Add(on);
        }
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var enabled = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = rule.Enabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        AutomationProperties.SetName(enabled, Loc.S("settingsprofiles.enable_the_rule", name));
        enabled.Checked += (_, _) => { Edit(r => r.Enabled = true); Enable(true); };
        enabled.Unchecked += (_, _) => { Edit(r => r.Enabled = false); Enable(false); };
        controls.Children.Add(enabled);
        controls.Children.Add(RemoveButton(name, () => { _openRules.Remove(id); ChangeShared(s => s.ProfileRules.RemoveAll(r => r.Id == id), rebuild: true); }));

        var row = new Grid { Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PartHandleWidth) }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RuleRowHeight) }); row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var handle = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
        row.Children.Add(handle);
        Grid.SetColumn(heading, 1); row.Children.Add(heading);
        Grid.SetColumn(controls, 2); row.Children.Add(controls);
        Grid.SetRow(picks, 1); Grid.SetColumn(picks, 1); Grid.SetColumnSpan(picks, 2); row.Children.Add(picks);
        row.MouseLeftButtonDown += (_, e) => { if (e.GetPosition(row).Y >= RuleRowHeight) return; Show(!_openRules.Contains(id)); e.Handled = true; };
        AttachDrag(handle, name, () => rows, RuleRowHeight, list =>
        {
            var order = list.Children.OfType<Border>().Where(b => b.Tag is Guid).Select(b => (Guid)b.Tag).ToList();
            ChangeShared(s => s.ProfileRules = [.. order.Select(rid => s.ProfileRules.FirstOrDefault(r => r.Id == rid)).OfType<ProfileRule>()]);
        }, CloseRuleOptions);
        item = new Border { Child = row, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0), Tag = id, RenderTransform = new TranslateTransform() };
        _ruleOptions.Add((item, picks, arrow, id));
        Show(_openRules.Contains(id));
        return item;
    }

    private void RuleMenu(Button anchor)
    {
        var menu = AppMenu(anchor);
        var apps = RunningApps.WithWindows()
            .Where(app => !string.Equals(app.Name, "EdgeBar", StringComparison.OrdinalIgnoreCase))
            .Select(app => (App: app, Name: AppName(app.Name, app.Path)))
            .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var (app, name) in apps)
            menu.Items.Add(AppMenuItem(name, FileName(app.Name, app.Path), app.Path, () => AddRule(app.Name, app.Path)));
        if (apps.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.S("common.no_apps_to_add"), IsEnabled = false });
        AddBrowseItem(menu, Loc.S("settingsprofiles.choose_an_app"), path => AddRule(System.IO.Path.GetFileNameWithoutExtension(path), path));
        menu.IsOpen = true;
    }

    private void AddRule(string name, string path) => ChangeShared(s =>
    {
        var other = s.Profiles.FirstOrDefault(p => p.Id != s.CurrentProfile);
        var made = new ProfileRule { Name = name, Path = path, Profile = other?.Id };
        s.ProfileRules.Add(made);
        _openRules.Add(made.Id);
    }, rebuild: true);
}
