using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    internal const int ThemePage = 8, MonitorSettingsPage = 9;
    private FileSystemWatcher? _themeWatcher;
    private DispatcherTimer? _themeReload;
    private string _themeStamp = "";
    private const string UnknownStamp = "?";
    private bool _themesFresh;
    private StackPanel? _themeDetails;
    private readonly Dictionary<(string Card, string Language), (PanelPalette Palette, FrameworkElement Preview)> _themePreviews = [];

    private void ThemesPage()
    {
        WatchThemeFolder(true);
        if (!_themesFresh) { _themeStamp = ThemeFolderStamp(); _app.ApplyPanelTheme(reload: true); }
        _themesFresh = false;
        var chosen = PanelThemes.NormalizeId(S.PanelTheme);
        var users = PanelTheme.UserThemes;
        ThemeSection(Loc.S("settingsthemes.basics"));
        ThemeCards([(PanelThemes.SystemId, Loc.S("settingsthemes.system"), PanelTheme.Find(PanelThemes.SystemId)),
            .. PanelThemes.BuiltIns.Where(t => t.Kind == PanelThemeKind.Basic).Select(Card)], chosen);
        ThemeSection(Loc.S("settingsthemes.more_themes"));
        ThemeCards([.. PanelThemes.BuiltIns.Where(t => t.Kind == PanelThemeKind.Extension).Select(Card)], chosen);
        CustomSection(users, chosen);
        _themeDetails = Collect(() => ThemeDetails(chosen, users)); _content.Children.Add(_themeDetails);
        var cards = new[] { PanelThemes.SystemId }.Concat(PanelThemes.BuiltIns.Select(t => t.Id)).Concat(users.Where(t => t.Usable).Select(t => t.Id)).ToHashSet();
        foreach (var key in _themePreviews.Keys.Where(key => !cards.Contains(key.Card) || key.Language != Loc.Language).ToList()) _themePreviews.Remove(key);
        static (string Id, string Name, PanelThemeInfo Theme) Card(PanelThemeInfo theme) => (theme.Id, theme.DisplayName, theme);
    }

    private void ThemeSection(string title)
    {
        SectionTitle(title);
        Target.Children.Add(new Border { Height = 1, Background = UI.Brush(Divider), Margin = new Thickness(0, 0, 0, 12) });
    }

    private void Note(string text, double size, string color, Thickness margin)
    {
        var note = TextLine(text, size, color);
        note.TextWrapping = TextWrapping.Wrap; note.Margin = margin; _content.Children.Add(note);
    }

    private void ThemeCards(IReadOnlyList<(string Id, string Name, PanelThemeInfo Theme)> themes, string chosen, FrameworkElement? tile = null)
    {
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(-6, 0, -6, 18) };
        foreach (var (id, name, theme) in themes)
        {
            bool own = theme.Path is not null;
            if (own && id == chosen && !PanelTheme.KeptLastGood && PanelTheme.DraftOf(id) is not null) { grid.Children.Add(OverwriteCard(theme)); continue; }
            var card = KeepPreview(new RadioButton { Style = (Style)FindResource("SettingsChoice"), Content = ThemePreview(id, theme),
                Margin = new Thickness(6, 3, 6, 6), Tag = own ? "" : name, GroupName = "PanelTheme", IsChecked = id == chosen });
            AutomationProperties.SetName(card, Loc.S("settingsthemes.panel_theme") + name);
            AutomationProperties.SetAutomationId(card, "panel-theme-" + id);
            card.Checked += (_, _) =>
            {
                if (PanelThemes.NormalizeId(S.PanelTheme) == id) return;
                Change(s => ChooseTheme(s, id));
                _preview = true; _app.PreviewPanel.Preview(true);
                if (PanelThemes.NormalizeId(S.PanelTheme) != id || _themeDetails is null || !_content.Children.Contains(_themeDetails)) { _themesFresh = true; ShowPage(ThemePage); return; }
                int at = _content.Children.IndexOf(_themeDetails);
                _themeDetails = Collect(() => ThemeDetails(id, PanelTheme.UserThemes));
                _content.Children.RemoveAt(at); _content.Children.Insert(at, _themeDetails);
            };
            grid.Children.Add(own ? OwnThemeCard(card, theme) : card);
        }
        if (tile is not null) grid.Children.Add(tile);
        _content.Children.Add(grid);
    }

    private static void ChooseTheme(AppSettings settings, string id)
        => PanelThemes.SwitchTheme(settings, settings.PanelTheme, PanelTheme.Current, id, PanelThemes.Resolve(PanelTheme.Find(id)));

    private FrameworkElement ThemePreview(string card, PanelThemeInfo theme)
    {
        var palette = PanelThemes.Resolve(theme);
        var key = (card, Loc.Language);
        if (_themePreviews.TryGetValue(key, out var kept) && ReferenceEquals(kept.Palette, palette))
        {
            if (kept.Preview.Parent is ContentControl previous) previous.Content = null;
            return kept.Preview;
        }
        var preview = CompactStylePreview.Theme(palette);
        _themePreviews[key] = (palette, preview);
        return preview;
    }

    private void ThemeDetails(string chosen, IReadOnlyList<PanelThemeInfo> users)
    {
        bool kept = PanelTheme.KeptLastGood;
        var theme = kept ? PanelTheme.ShownTheme : PanelTheme.Find(chosen);
        bool missing = !kept && chosen != PanelThemes.SystemId && !PanelThemes.IsBuiltIn(chosen) && users.All(t => !t.Usable || t.Id != chosen);
        SectionTitle(Loc.S("settingsthemes.current_theme"));
        var rows = new List<FrameworkElement>();
        string title = chosen == PanelThemes.SystemId ? Loc.S("settingsthemes.system_now") + theme.DisplayName + Loc.S("common.text_3") : theme.DisplayName;
        rows.Add(Row(Loc.S("common.name"), TextLine(title, 12, TextSecondary)));
        string description = chosen == PanelThemes.SystemId ? Loc.S("settingsthemes.follows_the_windows_app_theme_switching") : theme.DisplayDescription;
        if (description.Length > 0) rows.Add(Row(Loc.S("settingsthemes.about"), Wrapped(description, false)));
        if (theme.File.Night is not null) rows.AddRange(DaylightRows(theme.File));
        bool broken = missing && users.Any(t => !t.Usable && (PanelThemes.NormalizeId(t.File.Id) == chosen || t.Path is { } file && PanelThemes.NormalizeId(PanelThemes.FileName(file)) == chosen));
        if (missing)
            rows.Add(Row(Loc.S("settingsthemes.note"), Wrapped(broken
                ? Loc.S("settingsthemes.the_theme_file_has_an_error")
                : Loc.S("settingsthemes.the_theme_was_not_found_and", chosen), true)));
        if (kept)
            rows.Add(Row(Loc.S("settingsthemes.note"), Wrapped(Loc.S("settingsthemes.the_theme_file_has_an_error_2"), true)));
        if (!theme.BuiltIn)
        {
            if (theme.File.Author.Length > 0) rows.Add(Row(Loc.S("settingsthemes.author"), TextLine(theme.File.Author, 12, TextSecondary)));
            if (theme.File.Homepage.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) rows.Add(Row(Loc.S("common.source"), Link(Loc.S("settingsthemes.homepage"), theme.File.Homepage)));
        }
        if (theme.Path is { } path)
        {
            var open = ActionButton(Path.GetFileName(path) + " ↗", () => OpenThemeFile(path)); open.Style = (Style)FindResource("SettingsLink"); open.ToolTip = path;
            rows.Add(Row(Loc.S("settingsthemes.file"), open));
        }
        foreach (var warning in PanelThemes.Warnings(theme.File)) rows.Add(Row(Loc.S("common.warning"), Wrapped(warning, true)));
        rows.AddRange(ReadabilityRows(PanelTheme.PaletteOf(theme).Adjustments));
        Group([.. rows]);
        if (!missing && !kept) ThemeEditor(theme);
    }

    private IEnumerable<FrameworkElement> DaylightRows(PanelThemeFile file)
    {
        var (day, night) = PanelThemes.DaylightHours(file, S.ThemeDaylight);
        bool ownSystem = PanelThemes.DaylightModeOf(file) == DaylightMode.System;
        var steps = Enumerable.Range(0, 48).Select(i => TimeSpan.FromMinutes(30 * i)).ToList();
        (ComboBox Box, List<TimeSpan> Times) Pick(TimeSpan value, string name)
        {
            var times = steps.Contains(value) ? steps : [.. steps.Append(value).Order()];
            var box = new ComboBox { Width = 84, Style = (Style)FindResource("SettingsCombo"), ItemsSource = times.Select(PanelThemes.FormatTimeOfDay).ToList(),
                SelectedIndex = times.IndexOf(value) is var at and >= 0 ? at : 0, HorizontalContentAlignment = HorizontalAlignment.Center };
            box.DropDownOpened += (_, _) => box.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => ShowChosen(box));
            AutomationProperties.SetName(box, name); PopupMotion.Attach(box);
            return (box, times);
        }
        var (from, fromTimes) = Pick(day, Loc.S("settingsthemes.day_begins"));
        var (to, toTimes) = Pick(night, Loc.S("settingsthemes.night_begins"));
        int shownFrom = from.SelectedIndex, shownTo = to.SelectedIndex;
        bool reverting = false;
        void Save(ComboBox changed)
        {
            if (reverting) return;
            var (d, n) = (fromTimes[Math.Max(0, from.SelectedIndex)], toTimes[Math.Max(0, to.SelectedIndex)]);
            if (d == n)
            {
                reverting = true;
                changed.SelectedIndex = ReferenceEquals(changed, from) ? shownFrom : shownTo;
                reverting = false;
                return;
            }
            shownFrom = from.SelectedIndex; shownTo = to.SelectedIndex;
            Change(s => s.ThemeDaylight = !ownSystem && (d, n) == PanelThemes.DaylightHours(file) ? "" : PanelThemes.FormatDaylight(d, n));
        }
        from.SelectionChanged += (_, _) => Save(from); to.SelectionChanged += (_, _) => Save(to);
        var dash = TextLine("–", 12, TextSecondary);
        dash.Margin = new Thickness(8, 0, 8, 0); dash.VerticalAlignment = VerticalAlignment.Center;
        var pair = new StackPanel { Orientation = Orientation.Horizontal, IsEnabled = PanelThemes.DaylightModeOf(file, S.ThemeDaylight) == DaylightMode.Clock };
        pair.Children.Add(from); pair.Children.Add(dash); pair.Children.Add(to);
        yield return Toggle(Loc.S("settingsthemes.follow_windows"), !pair.IsEnabled, follow =>
        {
            pair.IsEnabled = !follow;
            var (d, n) = (fromTimes[Math.Max(0, from.SelectedIndex)], toTimes[Math.Max(0, to.SelectedIndex)]);
            Change(s => s.ThemeDaylight = follow ? (ownSystem ? "" : PanelThemes.SystemDaylight)
                : !ownSystem && (d, n) == PanelThemes.DaylightHours(file) ? "" : PanelThemes.FormatDaylight(d, n));
        }, help: Loc.S("settingsthemes.the_night_look_is_shown_while"));
        yield return Row(Loc.S("settingsthemes.daytime"), pair, help: () => Loc.S("settingsthemes.the_day_look_is_shown_between"));
    }

    private static void ShowChosen(ComboBox box)
    {
        if (box.ItemContainerGenerator.ContainerFromIndex(box.SelectedIndex) is not FrameworkElement item
            || FindParent<ScrollViewer>(item) is not { } scroll) return;
        double top = item.TransformToAncestor(scroll).Transform(new Point()).Y + scroll.VerticalOffset;
        scroll.ScrollToVerticalOffset(Math.Max(0, top - (scroll.ViewportHeight - item.ActualHeight) / 3));
    }

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        for (var node = System.Windows.Media.VisualTreeHelper.GetParent(child); node is not null; node = System.Windows.Media.VisualTreeHelper.GetParent(node))
            if (node is T found) return found;
        return null;
    }

    private TextBlock Wrapped(string text, bool error)
    {
        var block = TextLine(text, 11.5, error ? (_palette.Dark ? "#F0A6AA" : "#B12E3A") : TextSecondary);
        block.TextWrapping = TextWrapping.Wrap; block.TextTrimming = TextTrimming.None; block.MaxWidth = 460; block.TextAlignment = TextAlignment.Right;
        return block;
    }

    private void CustomSection(IReadOnlyList<PanelThemeInfo> users, string chosen)
    {
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var guide = Link(Loc.S("settingsthemes.theme_guide"), Updates.GitHubUpdates.RepositoryUrl + Loc.S("settingsthemes.blob_main_docs_en_us_themes"));
        guide.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(guide, Dock.Right); head.Children.Add(guide);
        var folder = ActionButton(Loc.S("settingsthemes.open_themes_folder"), () =>
        {
            try { Directory.CreateDirectory(PanelTheme.Folder); Process.Start(new ProcessStartInfo("explorer.exe", "\"" + PanelTheme.Folder + "\"") { UseShellExecute = true }); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception) { SaveStatus(ex.Message, true); }
        });
        folder.Style = (Style)FindResource("SettingsLink");
        folder.ToolTip = Loc.S("settingsthemes.theme_files_live_here_json_or");
        folder.VerticalAlignment = VerticalAlignment.Center; folder.Margin = new Thickness(0, 0, 16, 0);
        DockPanel.SetDock(folder, Dock.Right); head.Children.Add(folder);
        var title = TextLine(Loc.S("common.custom"), 11, TextSecondary); title.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(title);
        var reload = GlyphButton("M 12.5,4.5 A 5.5,5.5 0 1 0 13,9 M 12.5,1.5 V 4.5 H 9.5", 14, 14, Loc.S("settingsthemes.reload_theme_files"), () => ShowPage(ThemePage));
        reload.Width = 22; reload.Height = 22; reload.Margin = new Thickness(4, 0, 0, 0); reload.VerticalAlignment = VerticalAlignment.Center;
        reload.HorizontalAlignment = HorizontalAlignment.Left;
        reload.RenderTransform = new System.Windows.Media.TranslateTransform(0, 1);
        head.Children.Add(reload);
        Target.Children.Add(head);
        Target.Children.Add(new Border { Height = 1, Background = UI.Brush(Divider), Margin = new Thickness(0, 0, 0, 12) });
        var own = PanelThemes.InAddedOrder(users.Where(t => t.Usable)).ToList();
        ThemeCards([.. own.Select(t => (t.Id, t.DisplayName, t))], chosen, CustomTile());
        var broken = users.Where(t => !t.Usable).ToList();
        if (broken.Count > 0)
            Group([.. broken.Select(t => (FrameworkElement)Row(t.Path is { } file ? PanelThemes.DisplayFileName(file) : t.Id, Wrapped(Loc.S("settingsthemes.cannot_be_used") + t.Error, true)))]);
    }

    private FrameworkElement CustomTile()
    {
        if (!PanelTheme.KeptLastGood && PanelTheme.DraftOf(PanelTheme.ShownTheme.Id) is not null)
        {
            var save = SaveCard(Loc.S("settingsthemes.save_current_theme"), null, SaveThemeDraftAsNew);
            save.ToolTip = Loc.S("settingsthemes.saves_the_current_theme_with_its");
            AutomationProperties.SetName(save, Loc.S("settingsthemes.save_current_theme_as_a_new"));
            return save;
        }
        var create = ActionButton(Loc.S("settingsthemes.new_from_current_theme"), () =>
        {
            try
            {
                var current = PanelTheme.ShownTheme;
                var path = PanelThemes.CreateFromTemplate(PanelTheme.Folder, current.File.Night is null ? PanelTheme.Current : PanelThemes.Resolve(current), current.BuiltIn ? current.Id : null, current.File);
                PanelTheme.Reload();
                ChooseOwnTheme(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SaveStatus(Loc.S("settingsthemes.could_not_create_the_theme_file") + ex.Message, true); }
            _themesFresh = true; ShowPage(ThemePage);
        });
        create.ToolTip = Loc.S("settingsthemes.writes_every_color_of_the_current");
        create.Style = (Style)FindResource("SettingsAddCard"); create.Content = null;
        create.Tag = Loc.S("settingsthemes.new_from_current_theme"); create.Margin = new Thickness(6, 3, 6, 6);
        AutomationProperties.SetName(create, Loc.S("settingsthemes.new_theme_from_current_theme"));
        return create;
    }

    private FrameworkElement OwnThemeCard(RadioButton card, PanelThemeInfo theme)
    {
        var path = theme.Path!;
        var cell = new Grid(); cell.Children.Add(card);
        var row = new Grid { Height = 30, Margin = new Thickness(6 + 8 + 18, 0, 6 + 8 + 18, 6), VerticalAlignment = VerticalAlignment.Bottom };
        var name = new Button { Content = theme.DisplayName, Style = (Style)FindResource("SettingsCardName"), HorizontalAlignment = HorizontalAlignment.Center,
            ToolTip = Loc.S("common.click_to_rename") };
        name.SetBinding(ForegroundProperty, new System.Windows.Data.Binding(nameof(Foreground)) { Source = card });
        name.SetBinding(FontWeightProperty, new System.Windows.Data.Binding(nameof(FontWeight)) { Source = card });
        name.SetBinding(FontSizeProperty, new System.Windows.Data.Binding(nameof(FontSize)) { Source = card });
        AutomationProperties.SetName(name, Loc.S("settingsthemes.rename_theme") + theme.DisplayName);
        var box = new TextBox { Style = (Style)FindResource("SettingsField"), Height = 26, FontSize = 12, Padding = new Thickness(6, 0, 6, 0),
            TextAlignment = TextAlignment.Center, Visibility = Visibility.Collapsed, MaxLength = 60 };
        AutomationProperties.SetName(box, Loc.S("settingsthemes.theme_name"));
        bool editing = false;
        void Finish(bool keep)
        {
            if (!editing) return;
            editing = false;
            string text = box.Text.Trim();
            box.Visibility = Visibility.Collapsed; name.Visibility = Visibility.Visible;
            if (!keep || text.Length == 0 || text == theme.DisplayName) return;
            try { PanelThemes.RenameFile(path, text); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SaveStatus(Loc.S("settingsthemes.could_not_rename_the_theme") + ex.Message, true); return; }
            name.Content = text;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (IsLoaded && _page == ThemePage) { _themesFresh = false; ShowPage(ThemePage); } });
        }
        name.Click += (_, _) =>
        {
            editing = true; box.Text = theme.DisplayName;
            name.Visibility = Visibility.Collapsed; box.Visibility = Visibility.Visible;
            box.Focus(); box.SelectAll();
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) { Finish(true); card.Focus(); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.Escape) { Finish(false); card.Focus(); e.Handled = true; }
        };
        box.LostKeyboardFocus += (_, _) => Finish(true);
        row.Children.Add(name); row.Children.Add(box);
        cell.Children.Add(row);

        var delete = new Button { Style = (Style)FindResource("SettingsCardDelete"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 3 + 8, 6 + 8, 0), Opacity = 0, ToolTip = Loc.S("settingsthemes.delete_theme") };
        AutomationProperties.SetName(delete, Loc.S("settingsthemes.delete_theme_2") + theme.DisplayName);
        void Show() => delete.Opacity = cell.IsMouseOver || delete.IsKeyboardFocused ? 1 : 0;
        cell.MouseEnter += (_, _) => Show(); cell.MouseLeave += (_, _) => Show();
        delete.GotKeyboardFocus += (_, _) => Show(); delete.LostKeyboardFocus += (_, _) => Show();
        delete.Click += (_, _) =>
        {
            if (Confirm(Loc.S("settingsthemes.delete_theme"),
                Loc.S("settingsthemes.delete_the_theme_file_goes_to", theme.DisplayName),
                Loc.S("common.delete")))
                DeleteOwnTheme(theme);
        };
        cell.Children.Add(delete);
        return cell;
    }

    private void DeleteOwnTheme(PanelThemeInfo theme)
    {
        var path = theme.Path!;
        var target = string.Equals(Path.GetFileName(path), "theme.json", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(path)! : path;
        if (!Native.RecycleBin.Send(target)) { SaveStatus(Loc.S("settingsthemes.could_not_delete_the_theme_file") + target, true); return; }
        string id = theme.Id;
        PanelTheme.Discard(id);
        Change(s =>
        {
            if (PanelThemes.NormalizeId(s.PanelTheme) == id) ChooseTheme(s, PanelThemes.Dark);
            PanelThemes.ForgetTheme(s, id);
        });
        _themesFresh = false; ShowPage(ThemePage);
    }

    private void OpenThemeFile(string path)
    {
        if (!File.Exists(path)) { SaveStatus(Loc.S("settingsthemes.the_theme_file_does_not_exist") + path, true); return; }
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            try { Process.Start(new ProcessStartInfo("notepad.exe", "\"" + path + "\"") { UseShellExecute = true }); }
            catch (Win32Exception error) { SaveStatus(error.Message, true); }
        }
    }

    internal void PanelThemeChanged(bool onlyThemePage = false)
    {
        if (!IsLoaded || (onlyThemePage ? _page != ThemePage : _page is not (1 or 3 or ThemePage or MonitorSettingsPage or WeatherSettingsPage))) return;
        _themesFresh = _page == ThemePage; ShowPage(_page);
    }

    private static string ThemeFolderStamp()
    {
        try
        {
            var folder = new DirectoryInfo(PanelTheme.Folder);
            if (!folder.Exists) return "";
            return string.Join("|", folder.EnumerateFiles("*.json").Concat(folder.EnumerateDirectories().Select(dir => new FileInfo(Path.Combine(dir.FullName, "theme.json"))).Where(file => file.Exists))
                .OrderBy(file => file.FullName, StringComparer.OrdinalIgnoreCase).Select(file => $"{file.FullName}:{file.Length}:{file.LastWriteTimeUtc.Ticks}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Guid.NewGuid().ToString(); }
    }

    private void WatchThemeFolder(bool on)
    {
        if (!on) { _themeWatcher?.Dispose(); _themeWatcher = null; _themeReload?.Stop(); return; }
        if (_themeWatcher is not null) return;
        try
        {
            Directory.CreateDirectory(PanelTheme.Folder);
            if (_themeReload is null)
            {
                _themeReload = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(400) };
                _themeReload.Tick += (_, _) =>
                {
                    _themeReload.Stop();
                    if (IsLoaded && _page == ThemePage && ThemeFolderStamp() != _themeStamp) ShowPage(ThemePage);
                };
            }
            void Restart() { _themeReload.Stop(); _themeReload.Start(); }
            var watcher = new FileSystemWatcher(PanelTheme.Folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
            void Changed(object? _, FileSystemEventArgs e)
            {
                if (!e.FullPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && e.ChangeType != WatcherChangeTypes.Deleted && e.ChangeType != WatcherChangeTypes.Renamed) return;
                Dispatcher.BeginInvoke(Restart);
            }
            watcher.Changed += Changed; watcher.Created += Changed; watcher.Deleted += Changed; watcher.Renamed += Changed;
            watcher.Error += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (!ReferenceEquals(_themeWatcher, watcher)) return;
                _themeWatcher = null; watcher.Dispose(); _themeStamp = UnknownStamp;
                Restart();
            });
            watcher.EnableRaisingEvents = true;
            _themeWatcher = watcher;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { _themeWatcher = null; }
    }
}
