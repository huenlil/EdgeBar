using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EdgeBar.Core;
using EdgeBar.Core.Notices;
using EdgeBar.Native;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private void NoticeAppsPage()
    {
        var center = _app.Notices;
        _noticeStatusLines.Clear();
        _bannerSwitches.Clear();
        _noticeSourceRows.Clear();
        NoticesOffRow();
        WindowsAccessSection(center);
        OtherAppsSection(center);
        WslSection(center);
        ProgramSourcesSection(center);
        WatchNotices(center);
    }

    private void WindowsAccessSection(NoticeCenter center)
    {
        var access = AccessRow(center);
        var block = new Border { Child = access, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0, 1, 0, 1), Margin = new Thickness(0, 0, 0, 28) };
        void Follow() => block.Visibility = access.Visibility;
        Follow(); _noticeStatusLines.Add(Follow);
        Target.Children.Add(block);
    }

    private readonly Dictionary<string, FrameworkElement> _noticeSourceRows = new(StringComparer.Ordinal);

    internal void RevealNoticeSource(string key)
    {
        if (!_noticeSourceRows.TryGetValue(key, out var row)) return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { if (row.IsLoaded) row.BringIntoView(); });
    }

    internal void NoticeSourcesChanged() { if (IsLoaded && _page is NoticeAppsSettingsPage or MailSettingsPage) ShowPage(_page); }

    private void OtherAppsSection(NoticeCenter center)
    {
        var add = AddAppButton(Loc.S("common.add_app"), AddNoticeAppMenu, Loc.S("common.add_app"));
        SectionTitle(Loc.S("settingsnotices_apps.windows_apps"), add, () => Loc.S("settingsnotices_apps.while_notices_are_on_edgebar_receives"));
        var listed = S.NoticeApps.Where(rule => NoticeKeys.OnAppList(rule.Key)).ToList();
        var rows = new List<FrameworkElement>();
        if (listed.Count == 0)
        {
            var none = TextLine(Loc.S("settingsnotices_apps.the_windows_notifications_other_apps_sen"), 12, TextSecondary);
            none.TextWrapping = TextWrapping.Wrap;
            rows.Add(new Border { Child = none, Padding = new Thickness(0, 13, 0, 13) });
        }
        else
        {
            rows.Add(AppColumns(windows: true));
            foreach (var rule in listed) rows.Add(NoticeAppRow(center, rule.Key, AppName(center, rule), windows: true));
        }
        if (_noticeAddNote is { } note)
        {
            _noticeAddNote = null;
            var said = StatusLine(() => (note, true));
            rows.Add(new Border { Child = said, Padding = new Thickness(0, 10, 0, 10) });
        }
        GroupShown([.. rows]);
    }

    private FrameworkElement AppColumns(bool windows)
    {
        var row = AppGrid();
        row.MinHeight = 28;
        row.Children.Add(Heading(2, Loc.S("settingsmail.island"), () => Loc.S("settingsnotices_apps.when_off_notices_only_go_to")));
        row.Children.Add(Heading(3, Loc.S("settingsmail.receive"), () => windows
            ? Loc.S("settingsnotices_apps.when_off_edgebar_no_longer_shows")
            : Loc.S("settingsnotices_apps.when_off_edgebar_no_longer_shows_2")));
        if (windows)
        {
            row.Children.Add(Heading(4, Loc.S("settingsnotices_apps.system_banner"), () => Loc.S("settingsnotices_apps.the_same_switch_as_this_app")));
        }
        return row;

        FrameworkElement Heading(int column, string title, Func<string> help)
        {
            var info = HelpIcon(title, help, 12);
            info.Margin = new Thickness(0, 0, -4, 0);
            var heading = new HelpHeading(TextLine(title, 11, TextTertiary), info) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(heading, column);
            return heading;
        }
    }

    private static Grid AppGrid()
    {
        var row = new Grid { MinHeight = 44, Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        return row;
    }

    private static string AppName(NoticeCenter center, NoticeAppRule rule)
        => rule.Name.Length > 0 ? rule.Name : center.Hub.KnownApps.FirstOrDefault(app => app.Key == rule.Key)?.Name ?? rule.Key;

    private FrameworkElement NoticeAppRow(NoticeCenter center, string key, string name, bool windows)
    {
        var rule = S.NoticeRule(key);
        var known = center.Hub.KnownApps.FirstOrDefault(app => app.Key == key);
        bool receives = S.NoticeReceives(key);
        var row = AppGrid();
        _noticeSourceRows[key] = row;
        var icon = NoticeAppIcon(name, known?.IconRef ?? AppBrandIcons.Fallback(key), 20, center); icon.Margin = new Thickness(0, 0, 12, 0); icon.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(icon);
        bool open = _noticeAppsOpen.Contains(key);
        var stack = new StackPanel(); stack.Children.Add(row);
        var title = TextLine(name, 13, receives ? TextPrimary : TextSecondary); title.TextTrimming = TextTrimming.CharacterEllipsis; title.VerticalAlignment = VerticalAlignment.Center; title.ToolTip = name;
        var heading = new DockPanel { LastChildFill = false };
        var looks = new Border();
        stack.Children.Add(looks);
        Button arrow = null!;
        arrow = ChevronButton(Loc.S("settingsnotices_apps.notice_style") + name, Flip);
        PointArrow(arrow, open); arrow.Margin = new Thickness(2, 0, 0, 0);
        void RefreshLooks()
        {
            if (!open) return;
            using (OwnFonts()) looks.Child = OwnLooks(key, name, known?.IconRef ?? AppBrandIcons.Fallback(key));
        }
        void ShowDetails()
        {
            looks.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            RefreshLooks();
        }
        void Flip()
        {
            open = !open;
            if (open) _noticeAppsOpen.Add(key); else _noticeAppsOpen.Remove(key);
            PointArrow(arrow, open);
            ShowDetails();
            foreach (var line in _noticeStatusLines.ToList()) line();
        }
        title.MaxWidth = 200;
        heading.Children.Add(title); heading.Children.Add(arrow);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 7, 12, 7) };
        labels.Children.Add(heading);
        labels.Children.Add(StatusLine(() => AppNote(center, key, S.NoticeRule(key))));
        Grid.SetColumn(labels, 1); row.Children.Add(labels);
        var island = IslandSwitch(key, name, rule, RefreshLooks);
        island.IsEnabled = receives;
        Grid.SetColumn(island, 2); row.Children.Add(island);
        var receive = NoticeToggle(name + " · " + Loc.S("settingsmail.receive"), receives, value =>
        {
            EditRule(key, name, r => r.Enabled = value); island.IsEnabled = value;
            title.SetResourceReference(TextBlock.ForegroundProperty, value ? "SettingsTextPrimary" : "SettingsTextSecondary");
            foreach (var line in _noticeStatusLines.ToList()) line();
            RefreshLooks();
        });
        CenterInColumn(receive);
        Grid.SetColumn(receive, 3); row.Children.Add(receive);
        if (windows && key.StartsWith("windows:", StringComparison.Ordinal) && BannerSwitch(center, key["windows:".Length..], name) is { } banner)
        {
            Grid.SetColumn(banner, 4); row.Children.Add(banner);
        }
        var cross = RemoveButton(name, () => { Change(s => s.NoticeApps.RemoveAll(r => r.Key == key)); _noticeAppsOpen.Remove(key); ShowPage(_page); });
        Grid.SetColumn(cross, 5); row.Children.Add(cross);
        ShowDetails();
        return stack;
    }

    private (string, bool) AppNote(NoticeCenter center, string key, NoticeAppRule? rule)
    {
        string appId = key.StartsWith("windows:", StringComparison.Ordinal) ? key["windows:".Length..] : "";
        if (appId.Length > 0 && _bannerNotes.TryGetValue(appId, out var problem)) return (problem, true);
        var known = center.Hub.KnownApps.FirstOrDefault(app => app.Key == key);
        string last = known is null ? "" : Loc.S("settingsnotices_apps.last_notice") + NoticeText.Relative(known.LastSeen, DateTimeOffset.UtcNow);
        string Joined(string first) => last.Length > 0 ? first + " · " + last : first;
        if (!S.NoticeReceives(key)) return (Joined(Loc.S("settingsmail.receiving_is_off")), false);
        if (appId.Length > 0 && NoticeTimeSources.ForApp(appId) is { Role: NoticeTimeRole.Clock }) return (Loc.S("settingsnotices_apps.alarms_and_finished_timers"), false);
        if (rule?.Styles is not null) return (Joined(Loc.S("settingsnotices_apps.custom_style")), false);
        return (last, false);
    }

    private void AddNoticeAppMenu(Button anchor)
    {
        var popup = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        var (content, search) = NoticeAppPicker(() => popup.IsOpen = false);
        popup.Child = content;
        popup.Opened += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => { search.Focus(); Keyboard.Focus(search); });
        popup.IsOpen = true;
    }

    internal Func<IReadOnlyList<(string AppId, string Name, string Path)>> RunningSenders =
        () => [.. NoticeSenderIds.Running().Select(sender => (sender.AppId, sender.Name, sender.Path))];
    private string? _noticeAddNote;

    private (Border Content, TextBox Search) NoticeAppPicker(Action close)
    {
        var center = _app.Notices;
        var search = new TextBox { Style = (Style)FindResource("SettingsField"), Height = 28, FontSize = 12.5, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(2, 2, 2, 6) };
        AutomationProperties.SetName(search, Loc.S("settingsnotices_apps.search_apps"));
        var items = new StackPanel { Width = 340 };
        var list = new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = items, Focusable = false, MaxHeight = 340,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var browse = ActionButton(Loc.S("settingsapplists.browse_for_an_executable"), Browse);
        browse.HorizontalAlignment = HorizontalAlignment.Left; browse.Margin = new Thickness(4, 4, 4, 0);
        var footer = TextLine(Loc.S("settingsnotices_apps.sent_notices_lately_lists_the_apps"), 11, TextTertiary);
        footer.TextWrapping = TextWrapping.Wrap; footer.Width = 324;
        var foot = new Border { Child = footer, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(4, 5, 4, 0), Padding = new Thickness(6, 7, 6, 3) };
        var body = new StackPanel(); body.Children.Add(search); body.Children.Add(list); body.Children.Add(browse); body.Children.Add(foot);
        var menu = new Border { Child = body, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(5) };
        var now = DateTimeOffset.UtcNow;
        var sent = center.Hub.KnownApps.Where(app => NoticeKeys.OnAppList(app.Key)).ToList();
        var sentKeys = sent.Select(app => app.Key).ToHashSet(StringComparer.Ordinal);
        var running = new List<(NoticeKnownApp App, string File)>();
        foreach (var sender in RunningSenders())
        {
            string key = NoticeKeys.Windows(sender.AppId);
            if (sentKeys.Contains(key)) continue;
            string? icon = sender.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? "exe:" + sender.Path : null;
            running.Add((new NoticeKnownApp { Key = key, Name = sender.Name, Origin = NoticeOrigin.Windows, IconRef = icon }, System.IO.Path.GetFileName(sender.Path)));
        }
        var lastTitles = LastTitles(center);
        void Add(string key, string name)
        {
            close();
            Change(s => { if (s.NoticeRule(key) is null) s.NoticeApps.Add(new NoticeAppRule { Key = key, Name = name }); });
            ShowPage(_page);
        }
        async void Browse()
        {
            close();
            if (BrowseExecutable(Loc.S("settingsnotices_apps.choose_an_app_to_add")) is not { } path) return;
            if (await NoticeSenderIds.ForExecutableAsync(path) is { } chosen) { Add(NoticeKeys.Windows(chosen.AppId), chosen.Name); return; }
            _noticeAddNote = Loc.S("settingsnotices_apps.the_app_id_this_program_sends");
            ShowPage(_page);
        }
        bool Added(string key) => S.NoticeRule(key) is not null;
        void Header(string text)
        {
            var header = TextLine(text, 10.5, TextTertiary); header.Margin = new Thickness(10, items.Children.Count == 0 ? 4 : 10, 10, 3);
            items.Children.Add(header);
        }
        void Note(string text)
        {
            var none = TextLine(text, 12, TextTertiary);
            none.TextWrapping = TextWrapping.Wrap; none.Margin = new Thickness(10, 4, 10, 6);
            items.Children.Add(none);
        }
        void Fill()
        {
            items.Children.Clear();
            string filter = search.Text.Trim();
            bool Matches(NoticeKnownApp app) => filter.Length == 0 || app.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase);
            var shownSent = sent.Where(Matches).ToList();
            var shownRunning = running.Where(entry => Matches(entry.App)).ToList();
            if (filter.Length > 0 && shownSent.Count == 0 && shownRunning.Count == 0)
            {
                Note(Loc.S("settingsnotices_apps.nothing_called", filter));
                return;
            }
            if (filter.Length == 0 || shownSent.Count > 0)
            {
                Header(Loc.S("settingsnotices_apps.sent_notices_lately"));
                foreach (var app in shownSent)
                    items.Children.Add(SentEntry(app, lastTitles.GetValueOrDefault(app.Key, ""), NoticeText.Relative(app.LastSeen, now), Added(app.Key), () => Add(app.Key, app.Name)));
                if (shownSent.Count == 0) Note(Loc.S("settingsnotices_apps.no_other_app_has_sent_a"));
            }
            if (filter.Length == 0 || shownRunning.Count > 0)
            {
                Header(Loc.S("settingsnotices_apps.running_apps"));
                foreach (var (app, file) in shownRunning)
                    items.Children.Add(SentEntry(app, file, "", Added(app.Key), () => Add(app.Key, app.Name)));
                if (shownRunning.Count == 0) Note(Loc.S("common.no_apps_to_add"));
            }
        }
        search.TextChanged += (_, _) => Fill();
        Fill();
        return (menu, search);
    }

    private static Dictionary<string, string> LastTitles(NoticeCenter center)
    {
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var notice in center.Hub.Notices.OrderByDescending(notice => notice.CreatedAt))
        {
            if (titles.ContainsKey(notice.AppKey)) continue;
            var (title, summary) = NoticeText.Presented(notice, CodeMask.Dots);
            string words = (notice.Title.Length > 0 ? title : summary).Split('\n')[0].Trim();
            if (words.Length > 0) titles[notice.AppKey] = words;
        }
        return titles;
    }

    private void ProgramSourceMenu(Button anchor)
    {
        var popup = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Custom, StaysOpen = false, AllowsTransparency = true };
        popup.CustomPopupPlacementCallback = (size, target, _) => [new CustomPopupPlacement(new Point(target.Width - size.Width, target.Height + 4), PopupPrimaryAxis.Horizontal)];
        var (content, search) = ProgramSourcePicker(() => popup.IsOpen = false);
        popup.Child = content;
        popup.Opened += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => { search.Focus(); Keyboard.Focus(search); });
        popup.IsOpen = true;
    }

    private (Border Content, TextBox Search) ProgramSourcePicker(Action close)
    {
        var center = _app.Notices;
        var search = new TextBox { Style = (Style)FindResource("SettingsField"), Height = 28, FontSize = 12.5, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(2, 2, 2, 6) };
        AutomationProperties.SetName(search, Loc.S("settingsnotices_apps.search_sources"));
        var items = new StackPanel { Width = 340 };
        var list = new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = items, Focusable = false, MaxHeight = 340,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var footer = TextLine(Loc.S("settingsnotices_apps.a_program_shows_here_once_it"), 11, TextTertiary);
        footer.TextWrapping = TextWrapping.Wrap; footer.Width = 324;
        var foot = new Border { Child = footer, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(4, 5, 4, 0), Padding = new Thickness(6, 7, 6, 3) };
        var body = new StackPanel(); body.Children.Add(search); body.Children.Add(list); body.Children.Add(foot);
        var menu = new Border { Child = body, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(5) };
        var now = DateTimeOffset.UtcNow;
        var sent = center.Hub.KnownApps.Where(app => ProgramSource(app.Key) && !AgentSource(center, app.Key)).ToList();
        var lastTitles = LastTitles(center);
        void Flip(NoticeKnownApp app)
        {
            close();
            Change(s =>
            {
                if (s.NoticeApps.RemoveAll(rule => rule.Key == app.Key) == 0) s.NoticeApps.Add(new NoticeAppRule { Key = app.Key, Name = app.Name });
            });
            _noticeAppsOpen.Remove(app.Key);
            ShowPage(_page);
        }
        void Note(string text)
        {
            var none = TextLine(text, 12, TextTertiary);
            none.TextWrapping = TextWrapping.Wrap; none.Margin = new Thickness(10, 4, 10, 6);
            items.Children.Add(none);
        }
        void Fill()
        {
            items.Children.Clear();
            string filter = search.Text.Trim();
            var shown = sent.Where(app => filter.Length == 0 || SourceName(app.Key, app.Name).Contains(filter, StringComparison.CurrentCultureIgnoreCase)).ToList();
            if (filter.Length > 0 && shown.Count == 0) { Note(Loc.S("settingsnotices_apps.nothing_called", filter)); return; }
            var header = TextLine(Loc.S("settingsnotices_apps.sources_that_have_sent_notices"), 10.5, TextTertiary); header.Margin = new Thickness(10, 4, 10, 3);
            items.Children.Add(header);
            if (shown.Count == 0) { Note(Loc.S("settingsnotices_apps.no_program_has_sent_a_notice")); return; }
            foreach (var app in shown)
                items.Children.Add(SourceEntry(app, SourceName(app.Key, app.Name), lastTitles.GetValueOrDefault(app.Key, ""), NoticeText.Relative(app.LastSeen, now), S.NoticeRule(app.Key) is not null, () => Flip(app)));
        }
        search.TextChanged += (_, _) => Fill();
        Fill();
        return (menu, search);
    }

    private Button SourceEntry(NoticeKnownApp app, string name, string words, string when, bool listed, Action flip)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        grid.RowDefinitions.Add(new RowDefinition()); grid.RowDefinitions.Add(new RowDefinition());
        var icon = NoticeAppIcon(app.Name, app.IconRef ?? AppBrandIcons.Fallback(app.Key), 16, _app.Notices); icon.Margin = new Thickness(0, 1, 9, 0); icon.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetRowSpan(icon, 2); grid.Children.Add(icon);
        var title = TextLine(name, 12.5, TextPrimary); title.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(title, 1); grid.Children.Add(title);
        var time = TextLine(when, 11, TextTertiary); time.Margin = new Thickness(12, 0, 0, 0); time.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(time, 2); grid.Children.Add(time);
        if (words.Length > 0)
        {
            var sample = TextLine(words, 11, TextTertiary); sample.TextTrimming = TextTrimming.CharacterEllipsis; sample.Margin = new Thickness(0, 1, 0, 0);
            Grid.SetColumn(sample, 1); Grid.SetColumnSpan(sample, 2); Grid.SetRow(sample, 1); grid.Children.Add(sample);
        }
        if (listed)
        {
            var tick = new System.Windows.Shapes.Path { Data = Geometry.Parse("M3.5,8.2 L6.6,11.2 L12.5,5"), Stroke = UI.Brush(_palette.Accent), StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 16, Height = 16, Stretch = Stretch.None,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(tick, 3); Grid.SetRowSpan(tick, 2); grid.Children.Add(tick);
        }
        var item = ActionButton("", flip); item.Content = grid;
        item.HorizontalContentAlignment = HorizontalAlignment.Stretch; item.Padding = new Thickness(10, 6, 6, 6); item.Margin = new Thickness(0, 1, 0, 1);
        item.ToolTip = words.Length > 0 ? name + "\n" + words : name;
        AutomationProperties.SetName(item, (listed ? Loc.S("settingsnotices_apps.take_off") : Loc.S("settingsnotices_apps.choose")) + name);
        return item;
    }

    private Button SentEntry(NoticeKnownApp app, string words, string when, bool added, Action add)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition()); grid.RowDefinitions.Add(new RowDefinition());
        var icon = NoticeAppIcon(app.Name, app.IconRef ?? AppBrandIcons.Fallback(app.Key), 16, _app.Notices); icon.Margin = new Thickness(0, 1, 9, 0); icon.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetRowSpan(icon, 2); grid.Children.Add(icon);
        var name = TextLine(app.Name, 12.5, added ? TextSecondary : TextPrimary); name.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(name, 1); grid.Children.Add(name);
        var time = TextLine(when, 11, TextTertiary); time.Margin = new Thickness(12, 0, 0, 0); time.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(time, 2); grid.Children.Add(time);
        if (words.Length > 0)
        {
            var sample = TextLine(words, 11, TextTertiary); sample.TextTrimming = TextTrimming.CharacterEllipsis; sample.Margin = new Thickness(0, 1, 0, 0);
            Grid.SetColumn(sample, 1); Grid.SetRow(sample, 1); grid.Children.Add(sample);
        }
        if (added)
        {
            var tag = new Border { BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(12, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, Child = TextLine(Loc.S("settingsnotices_apps.added"), 10.5, TextTertiary) };
            Grid.SetColumn(tag, 2); Grid.SetRow(tag, 1); grid.Children.Add(tag);
        }
        var item = ActionButton("", add); item.Content = grid;
        item.HorizontalContentAlignment = HorizontalAlignment.Stretch; item.Padding = new Thickness(10, 6, 10, 6); item.Margin = new Thickness(0, 1, 0, 1);
        item.ToolTip = words.Length > 0 ? app.Name + "\n" + words : app.Name;
        AutomationProperties.SetName(item, (added ? Loc.S("settingsnotices_apps.added_2") : Loc.S("settingsnotices_apps.add")) + app.Name);
        if (added) { item.IsHitTestVisible = false; item.Focusable = false; }
        return item;
    }
}
