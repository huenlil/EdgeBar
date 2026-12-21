using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public partial class SettingsWindow
{
    internal const int ClipboardSettingsPage = 13, TransferSettingsPage = 14;

    private void ShelfSizeControls()
    {
        var dimensions = new Grid { Margin = new Thickness(0, 8, 0, 0) }; dimensions.ColumnDefinitions.Add(new()); dimensions.ColumnDefinitions.Add(new());
        var width = Dimension(Loc.S("common.width"), S.ClipboardWidth, 440, 1200, value => Resize(s => s.ClipboardWidth = value, PanelPage.Clipboard), out var showWidth); width.Margin = new Thickness(0, 0, 20, 0); dimensions.Children.Add(width);
        var height = Dimension(Loc.S("common.height"), S.ClipboardHeight, 140, 400, value => Resize(s => s.ClipboardHeight = value, PanelPage.Clipboard), out var showHeight); height.Margin = new Thickness(20, 0, 0, 0); Grid.SetColumn(height, 1); dimensions.Children.Add(height);
        Target.Children.Add(dimensions);
        var sizes = KeepPreview(new UniformGrid { Columns = 3, Width = 292 });
        foreach (var size in Enum.GetValues<PanelSize>())
        {
            var (w, h) = ShelfSizes.For(size);
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = PanelSizes.Name(size), GroupName = "ShelfSize", IsChecked = (S.ClipboardWidth, S.ClipboardHeight) == (w, h) };
            AutomationProperties.SetName(choice, Loc.S("settingsshelf.clipboard_and_file_transfer_quick_size") + PanelSizes.Name(size));
            choice.Checked += (_, _) => { Resize(s => { s.ClipboardWidth = w; s.ClipboardHeight = h; }, PanelPage.Clipboard); showWidth(S.ClipboardWidth); showHeight(S.ClipboardHeight); };
            sizes.Children.Add(choice);
        }
        QuickSizeRow(sizes);
    }

    private void ClipboardSettings()
    {
        WatchShelf();
        var notice = Toggle(Loc.S("settingsshelf.notify_on_the_island_when_copying"), S.ClipboardCopyNotice, value => Change(s => s.ClipboardCopyNotice = value, PanelRefresh.None),
            help: Loc.S("settingsshelf.briefly_shows_a_summary_on_the"));
        notice.IsEnabled = S.ClipboardRecord;
        var length = MusicChoice(Loc.S("settingsshelf.keep_for"), S.ClipboardKeepFor, [.. Enum.GetValues<HistoryLength>().Select(value => (value, LengthName(value)))],
            value => { Change(s => s.ClipboardKeepFor = value, PanelRefresh.None); RefreshCategories(); }, width: 216,
            help: Loc.S("settingsshelf.counted_from_the_last_copy"));
        var record = Toggle(Loc.S("settingsshelf.record_the_clipboard"), S.ClipboardRecord, value => { Change(s => s.ClipboardRecord = value, PanelRefresh.Clipboard); notice.IsEnabled = value; RefreshExcludedApps(); },
            help: Loc.S("settingsshelf.keeps_the_text_and_pictures_you"));
        var keep = Toggle(Loc.S("settingsshelf.keep_history_after_exit"), S.ClipboardKeepHistory, value => { Change(s => s.ClipboardKeepHistory = value, PanelRefresh.None); length.IsEnabled = value; RefreshCategories(); },
            help: Loc.S("settingsshelf.on_the_history_stays_after_exit"));
        length.IsEnabled = S.ClipboardKeepHistory;
        Group(record, _excludedHost = new Border { Child = ExcludedAppsContent() }, keep, length);
        Group(notice);
        Group(Toggle(Loc.S("settingsshelf.click_copies_only"), S.ClipboardClickCopyOnly, value => Change(s => s.ClipboardClickCopyOnly = value, PanelRefresh.None),
            help: Loc.S("settingsshelf.on_clicking_an_entry_only_copies")));
        SectionTitle(Loc.S("mainwindow_shelf.categories"), help: () => Loc.S("settingsshelf.an_entry_can_be_in_several"));
        ShowShelfLists(ShelfSide.Clipboard);
    }

    private static string LengthName(HistoryLength length) => length switch
    {
        HistoryLength.Day => Loc.S("settingsshelf.1_day"), HistoryLength.Week => Loc.S("settingsshelf.7_days"), _ => Loc.S("settingsshelf.30_days")
    };
    private string HistoryFate() => !S.ClipboardKeepHistory ? Loc.S("settingsshelf.cleared_on_exit") : S.ClipboardKeepFor switch
    {
        HistoryLength.Day => Loc.S("settingsshelf.kept_1_day"), HistoryLength.Week => Loc.S("settingsshelf.kept_7_days"), _ => Loc.S("settingsshelf.kept_30_days")
    };

    private bool _excludedOpen;
    private Border? _excludedHost;
    private void RefreshExcludedApps() { if (_excludedHost is not null) _excludedHost.Child = ExcludedAppsContent(); }

    private FrameworkElement ExcludedAppsContent() => AppListRow(Loc.S("settingsshelf.apps_not_recorded"),
        () => Loc.S("settingsshelf.what_you_copy_from_these_apps"),
        Loc.S("settingsshelf.show_apps_not_recorded"), Loc.S("settingsshelf.add_an_app_not_to_record"),
        [.. S.ClipboardExcluded.Select(ExcludedAppLine)], ExcludedAppMenu, _excludedOpen, open => _excludedOpen = open, S.ClipboardRecord);

    private FrameworkElement ExcludedAppLine(string entry)
    {
        string process = ClipboardExclusions.ProcessName(entry), path = ClipboardExclusions.IsPath(entry) ? entry : "";
        string name = AppName(process, path);
        return AppLine(name, FileName(process, path), path, path, () =>
        {
            Change(s => s.ClipboardExcluded.RemoveAll(other => string.Equals(ClipboardExclusions.ProcessName(other), process, StringComparison.OrdinalIgnoreCase)), PanelRefresh.None);
            RefreshExcludedApps();
        });
    }

    private void ExcludedAppMenu(Button anchor)
    {
        var menu = AppMenu(anchor);
        var apps = RunningApps.WithWindows()
            .Where(app => !ClipboardExclusions.Excludes(S.ClipboardExcluded, app.Name))
            .Select(app => (App: app, Name: AppName(app.Name, app.Path)))
            .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        foreach (var (app, name) in apps)
            menu.Items.Add(AppMenuItem(name, FileName(app.Name, app.Path), app.Path, () => AddExcludedApp(app.Path.Length > 0 ? app.Path : app.Name)));
        if (apps.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.S("common.no_apps_to_add"), IsEnabled = false });
        AddBrowseItem(menu, Loc.S("settingsshelf.choose_an_app_not_to_record"), AddExcludedApp);
        menu.IsOpen = true;
    }

    private void AddExcludedApp(string entry)
    {
        if (ClipboardExclusions.Excludes(S.ClipboardExcluded, ClipboardExclusions.ProcessName(entry))) return;
        Change(s => s.ClipboardExcluded.Add(entry), PanelRefresh.None);
        RefreshExcludedApps();
    }

    private void TransferSettings()
    {
        WatchShelf();
        Group(MusicChoice(Loc.S("settingsshelf.drag_files_out"), S.TransferDragOut,
                [(TransferDragOut.Copy, Loc.S("settingsshelf.left_copies_right_moves")), (TransferDragOut.Move, Loc.S("settingsshelf.left_moves_right_copies"))],
                value => Change(s => s.TransferDragOut = value, PanelRefresh.None), width: Loc.IsEnglish ? 344 : 292,
                help: Loc.S("settingsshelf.copy_the_original_stays_where_it")),
            Toggle(Loc.S("settingsshelf.remove_from_transfer_after_a_move"),
                S.TransferRemoveAfterCopyDrop, value => Change(s => s.TransferRemoveAfterCopyDrop = value, PanelRefresh.None)));
        SectionTitle(Loc.S("mainwindow_shelf.categories"), help: () => Loc.S("settingsshelf.a_file_can_be_in_several"));
        ShowShelfLists(ShelfSide.Files);
    }

    private Border? _categories, _favorites;
    private void ShowShelfLists(ShelfSide side)
    {
        Target.Children.Add(_categories = new Border { Child = Collect(() => CategoryList(side)) });
        if (side == ShelfSide.Files) return;
        SectionTitle(Loc.S("common.favorites"));
        Target.Children.Add(_favorites = new Border { Child = Collect(FavoritesList) });
    }

    private void RefreshCategories()
    {
        if (_categories is null) return;
        using (OwnFonts()) _categories.Child = Collect(() => CategoryList(_page == ClipboardSettingsPage ? ShelfSide.Clipboard : ShelfSide.Files));
    }

    private const double CategoryRowHeight = 44;
    private Guid? _phraseEdit;
    private Guid? _namingCategory;
    private bool _shelfWatching, _shelfOwnEdit;
    private ShelfData ShelfData => _app.Shelf.Data;

    private void WatchShelf()
    {
        if (_shelfWatching) return;
        _shelfWatching = true;
        _app.Shelf.Changed += ShelfDataChanged;
        Closed += (_, _) => _app.Shelf.Changed -= ShelfDataChanged;
    }
    private void ShelfDataChanged()
    {
        if (_page is not (ClipboardSettingsPage or TransferSettingsPage) || _shelfOwnEdit || _phraseEdit is not null || _appDrag is not null || Keyboard.FocusedElement is TextBox) return;
        RefreshShelfLists();
    }
    private void RefreshShelfLists()
    {
        RefreshCategories();
        if (_favorites is not null) { using (OwnFonts()) _favorites.Child = Collect(FavoritesList); }
    }
    private void ShelfEdited()
    {
        _shelfOwnEdit = true;
        try { _app.Shelf.Edited(); } finally { _shelfOwnEdit = false; }
    }

    private void CategoryList(ShelfSide side)
    {
        var list = new StackPanel();
        if (side == ShelfSide.Clipboard)
        {
            list.Children.Add(FavoritesRow());
            list.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
        }
        var rows = new StackPanel();
        foreach (var category in ShelfData.OwnCategories(side)) rows.Children.Add(CategoryRow(side, category, rows));
        UpdateDividers(rows);
        list.Children.Add(rows);
        if (side == ShelfSide.Files && rows.Children.Count == 0)
        {
            var empty = TextLine(Loc.S("settingsshelf.no_categories_yet"), 12.5, TextTertiary); empty.Margin = new Thickness(0, 13, 0, 13);
            list.Children.Add(empty);
        }
        Target.Children.Add(new Border { Child = list, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0, 1, 0, 0) });
        var add = AddLink(Loc.S("settingsshelf.new_category_2"), () => AddCategory(side));
        add.Margin = new Thickness(0, 6, 0, 26);
        AutomationProperties.SetName(add, side == ShelfSide.Clipboard ? Loc.S("settingsshelf.new_clipboard_category") : Loc.S("settingsshelf.new_file_transfer_category"));
        Target.Children.Add(add);
    }
    private const int CountShown = 999;
    private Grid CountCell(ShelfSide side, Guid id)
    {
        int count = side == ShelfSide.Clipboard ? ShelfData.Clips.Count(clip => clip.Categories.Contains(id)) : ShelfData.Files.Count(file => file.Categories.Contains(id));
        string Words(string number, bool one) => side == ShelfSide.Clipboard ? Loc.T($"{number} 条", one ? "1 entry" : $"{number} entries") : Loc.T($"{number} 个", one ? "1 file" : $"{number} files");
        string most = CountShown.ToString(CultureInfo.InvariantCulture) + "+";
        var shown = TextLine(count > CountShown ? Words(most, false) : Words(count.ToString(CultureInfo.InvariantCulture), count == 1), 12, TextTertiary);
        shown.HorizontalAlignment = HorizontalAlignment.Right;
        if (count > CountShown) shown.ToolTip = Words(count.ToString("N0", CultureInfo.CurrentCulture), false);
        var widest = TextLine(Words(most, false), 12, TextTertiary); widest.Visibility = Visibility.Hidden;
        return new Grid { Children = { widest, shown }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    }
    private Grid FavoritesRow()
    {
        var row = CategoryColumns();
        var star = Stroke("M 8,1.3 L 10,5.4 L 14.5,6 L 11.2,9.2 L 12,13.7 L 8,11.6 L 4,13.7 L 4.8,9.2 L 1.5,6 L 6,5.4 Z", 14, 14, TextSecondary);
        star.Fill = UI.Brush(TextSecondary); star.HorizontalAlignment = HorizontalAlignment.Center; star.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(star, 1); row.Children.Add(star);
        var name = TextLine(Loc.S("common.favorites"), 13, TextPrimary); name.VerticalAlignment = VerticalAlignment.Center; name.Margin = new Thickness(4, 0, 0, 0);
        Grid.SetColumn(name, 2); Grid.SetColumnSpan(name, 2); row.Children.Add(name);
        var always = AlwaysKept();
        Grid.SetColumn(always, 4); row.Children.Add(always);
        var count = CountCell(ShelfSide.Clipboard, ShelfData.Favorites);
        Grid.SetColumn(count, 5); row.Children.Add(count);
        return row;
    }
    private const double CategoryNameWidth = 180, KeepColumnWidth = 116;
    private static Grid CategoryColumns()
    {
        var row = new Grid { Height = CategoryRowHeight, Background = Brushes.Transparent };
        foreach (var width in new[] { new GridLength(22), new GridLength(44), new GridLength(CategoryNameWidth), new GridLength(1, GridUnitType.Star), new GridLength(KeepColumnWidth), GridLength.Auto, new GridLength(36), new GridLength(36) })
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return row;
    }
    private Border CategoryRow(ShelfSide side, ShelfCategory category, StackPanel rows)
    {
        var row = CategoryColumns();
        var handle = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
        row.Children.Add(handle);
        var color = new Button { Style = (Style)FindResource("SettingsColorButton"), Foreground = UI.Brush(category.Color) };
        AutomationProperties.SetName(color, Loc.S("settingsmonitor.color", category.Name));
        var popup = new Popup { PlacementTarget = color, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        popup.Child = ColorPicker(category.Color, true, value =>
        {
            popup.IsOpen = false;
            PopupMotion.AfterClose(() => { if (value.Length == 0) return; category.Color = value; ShelfEdited(); RefreshCategories(); });
        });
        TogglePopup(color, popup);
        Grid.SetColumn(color, 1); row.Children.Add(color);
        var name = new TextBox { Style = (Style)FindResource("SettingsField"), Height = 30, Padding = new Thickness(10, 0, 10, 0), FontSize = 12.5, MaxLength = 24, Text = category.Name, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(name, Loc.S("settingsshelf.category_name"));
        void Commit()
        {
            string value = name.Text.Trim();
            if (value.Length == 0) { name.Text = category.Name; return; }
            if (value == category.Name) return;
            category.Name = value; ShelfEdited();
        }
        name.LostKeyboardFocus += (_, _) => Commit();
        name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); Keyboard.ClearFocus(); e.Handled = true; }
            else if (e.Key == Key.Escape) { name.Text = category.Name; Keyboard.ClearFocus(); e.Handled = true; }
        };
        if (_namingCategory == category.Id)
        {
            _namingCategory = null;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { name.Focus(); name.SelectAll(); name.BringIntoView(); });
        }
        Grid.SetColumn(name, 2); row.Children.Add(name);
        var summary = CategorySummary(side, category);
        Grid.SetColumn(summary, 3); row.Children.Add(summary);
        if (side == ShelfSide.Clipboard)
        {
            var keep = KeepSwitch(category);
            Grid.SetColumn(keep, 4); row.Children.Add(keep);
        }
        var count = CountCell(side, category.Id);
        Grid.SetColumn(count, 5); row.Children.Add(count);
        bool open = _openCategory == category.Id;
        var options = CategoryOptionsButton(side, category, open);
        Grid.SetColumn(options, 6); row.Children.Add(options);
        var remove = GlyphButton("M 0,0 L 8,8 M 8,0 L 0,8", 8, 8, Loc.S("settingsshelf.delete") + category.Name, () =>
        {
            bool Alone(List<Guid> ids) => ids.Count == 1 && ids[0] == category.Id;
            int alone = side == ShelfSide.Clipboard ? ShelfData.Clips.Count(clip => Alone(clip.Categories)) : ShelfData.Files.Count(file => Alone(file.Categories));
            string what = side == ShelfSide.Clipboard
                ? Loc.S("settingsshelf.this_deletes_the_entries_only_in", category.Name, alone)
                : Loc.S("settingsshelf.this_deletes_the_files_only_in", category.Name, alone);
            if (alone > 0 && !Confirm(Loc.S("settingsshelf.delete_category"), what, Loc.S("common.delete"))) return;
            Shelf.DeleteCategory(ShelfData, side, category.Id);
            ShelfEdited(); RefreshCategories();
        });
        remove.ToolTip = null;
        remove.Width = 24; remove.Height = 26; remove.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(remove, 7); row.Children.Add(remove);
        var body = new StackPanel(); body.Children.Add(row);
        if (open) body.Children.Add(CategoryOptions(side, category));
        var border = new Border { Child = body, Height = open ? double.NaN : CategoryRowHeight, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0), Tag = category.Id, RenderTransform = new TranslateTransform() };
        AttachDrag(handle, category.Name, () => rows, CategoryRowHeight, list =>
        {
            Shelf.Reorder(ShelfData, side, [.. list.Children.OfType<Border>().Where(b => b.Tag is Guid).Select(b => (Guid)b.Tag)]);
            ShelfEdited();
        }, () => CloseCategoryOptions(rows));
        return border;
    }
    private void AddCategory(ShelfSide side)
    {
        string baseName = Loc.S("settingsshelf.new_category"), name = baseName;
        for (int n = 2; ShelfData.Categories(side).Any(category => category.Name == name); n++) name = baseName + " " + n.ToString(CultureInfo.InvariantCulture);
        var colors = PanelTheme.Current.Swatches.Take(8).Select(swatch => swatch.WithAlpha(255).ToString()).ToList();
        _namingCategory = Shelf.AddCategory(ShelfData, side, name, colors).Id;
        ShelfEdited(); RefreshCategories();
    }

    private void FavoritesList()
    {
        var list = new StackPanel();
        void Add(FrameworkElement row)
        {
            if (list.Children.Count > 0) list.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            list.Children.Add(row);
        }
        if (_phraseEdit == Guid.Empty) Add(PhraseEditor(null));
        foreach (var entry in ShelfData.Clips.Where(clip => clip.Categories.Contains(ShelfData.Favorites)))
            Add(_phraseEdit == entry.Id ? PhraseEditor(entry) : FavoriteRow(entry));
        if (list.Children.Count == 0)
        {
            var empty = TextLine(Loc.S("settingsshelf.nothing_here_yet"), 12.5, TextTertiary); empty.Margin = new Thickness(0, 13, 0, 13);
            list.Children.Add(empty);
        }
        Target.Children.Add(new Border { Child = list, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0, 1, 0, 0) });
        var add = AddLink(Loc.S("settingsshelf.new_phrase"), () => { _phraseEdit = Guid.Empty; RefreshShelfLists(); });
        add.Margin = new Thickness(0, 6, 0, 26); add.IsEnabled = _phraseEdit is null;
        Target.Children.Add(add);
    }
    private Grid FavoriteRow(ClipEntry entry)
    {
        var row = new Grid { Height = 40, Background = Brushes.Transparent };
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(36), new GridLength(36) })
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        string label;
        if (entry.Kind == ClipKind.Image)
        {
            label = Loc.S("common.picture");
            var thumb = new Border { Width = 48, Height = 28, CornerRadius = new CornerRadius(4), ClipToBounds = true, Background = UI.Brush(_palette.Inset),
                Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new Image { Source = _app.Shelf.Picture(entry.Id, 96), Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            row.Children.Add(thumb);
            var size = TextLine($"{entry.PixelWidth} × {entry.PixelHeight}", 13, TextPrimary); size.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(size, 1); row.Children.Add(size);
        }
        else
        {
            var (first, more) = Shelf.FirstLine(entry.Text);
            label = first;
            var text = TextLine(more > 0 ? first + Loc.S("settingsshelf.lines", more) : first, 13, TextPrimary);
            text.VerticalAlignment = VerticalAlignment.Center; text.TextTrimming = TextTrimming.CharacterEllipsis; text.Margin = new Thickness(0, 0, 12, 0);
            Grid.SetColumn(text, 1); row.Children.Add(text);
        }
        var from = TextLine(entry.Manual ? Loc.S("common.phrase") : Shelf.When(entry.Copied, DateTimeOffset.Now), 12, TextTertiary);
        from.VerticalAlignment = VerticalAlignment.Center; from.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(from, 2); row.Children.Add(from);
        if (entry.Kind != ClipKind.Image)
        {
            var edit = GlyphButton("M 10.5,2.5 L 13.5,5.5 L 6,13 H 3 V 10 Z", 12, 12, Loc.S("settingspricing.edit"), () => { _phraseEdit = entry.Id; RefreshShelfLists(); });
            edit.ToolTip = null; edit.Width = 28; edit.Height = 28; edit.IsEnabled = _phraseEdit is null; edit.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(edit, 3); row.Children.Add(edit);
        }
        var remove = GlyphButton("M 0,0 L 8,8 M 8,0 L 0,8", 8, 8, entry.Manual ? Loc.S("settingsshelf.delete_phrase") : Loc.S("common.remove_from_favorites"), () =>
        {
            if (entry.Manual)
            {
                if (!Confirm(Loc.S("settingsshelf.delete_phrase"), Loc.S("settingsshelf.this_deletes_the_phrase", label), Loc.S("common.delete"))) return;
                _shelfOwnEdit = true;
                try { _app.Shelf.Remove([entry]); } finally { _shelfOwnEdit = false; }
            }
            else { entry.Categories.Remove(ShelfData.Favorites); ShelfEdited(); }
            RefreshShelfLists();
        });
        remove.ToolTip = null; remove.Width = 24; remove.Height = 26; remove.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(remove, 4); row.Children.Add(remove);
        return row;
    }
    private StackPanel PhraseEditor(ClipEntry? phrase)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 10, 0, 10) };
        var box = new TextBox { Style = (Style)FindResource("SettingsField"), Height = double.NaN, MinHeight = 72, MaxHeight = 200, AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(10, 7, 10, 7), FontSize = 12.5, Text = phrase?.Text ?? "" };
        box.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        AutomationProperties.SetName(box, Loc.S("settingsshelf.phrase_text"));
        panel.Children.Add(box);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        void Close() { _phraseEdit = null; RefreshShelfLists(); }
        void Save()
        {
            string text = box.Text;
            if (text.Trim().Length > 0)
            {
                if (phrase is null) Shelf.AddPhrase(ShelfData, text, DateTimeOffset.Now);
                else { phrase.Text = text; phrase.Kind = Shelf.Classify(text); _app.Shelf.DropRich(phrase.Id); }
                ShelfEdited();
            }
            Close();
        }
        var cancel = ActionButton(Loc.S("common.cancel"), Close);
        var save = ActionButton(Loc.S("common.save"), Save, primary: true); save.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(cancel); buttons.Children.Add(save);
        panel.Children.Add(buttons);
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { Save(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        };
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { box.Focus(); box.CaretIndex = box.Text.Length; box.BringIntoView(); });
        return panel;
    }
}
