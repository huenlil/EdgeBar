using System.Globalization;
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
using EdgeBar.Native;
using Path = System.Windows.Shapes.Path;

namespace EdgeBar;

public partial class MainWindow
{
    private Guid? _clipTab { get => _app.Shelf.ClipTab; set => _app.Shelf.ShowTab(ShelfSide.Clipboard, value); }
    private Guid? _fileTab { get => _app.Shelf.FileTab; set => _app.Shelf.ShowTab(ShelfSide.Files, value); }
    private string _shelfQuery = "";
    private bool _shelfSearching;
    private (ShelfSide Side, Guid Id)? _shelfDetail;
    private Guid? _shelfEdit;
    private bool _editingNote;
    private (ShelfSide Side, Guid Id)? _editReturn;
    private readonly HashSet<Guid> _picked = [];
    private Guid? _pickAnchor;
    private (Guid Id, string Text, long Until)? _flash;
    private DispatcherTimer? _flashTimer;
    private bool _dropping, _dropOpened, _draggingOut;
    private PanelPage? _dropReturn;
    private DispatcherTimer? _dropLeave;
    private TextBox? _searchBox, _editBox;
    private double _clipOffset, _fileOffset;
    private Rectangle? _fileFrame;
    private readonly List<(Border Tab, Guid? Id, ShelfSide Side)> _shelfTabs = [];
    private readonly Dictionary<Guid, (Border Row, Grid Aux)> _shelfRows = [];
    private ShelfLayout _shelfLayout = ShelfLayout.For(ShelfSizes.Default.Width, ShelfSizes.Default.Height);
    private int _transferShown = -1;

    internal bool ShelfHidesSwitch => _shelfDetail is not null;
    internal bool ShelfHolds => _shelfMenu?.IsOpen == true || _shelfEdit is not null || _dropping || _draggingOut || _shareDrag is not null || _listShareDrag is not null || _banding
        || IsActive && _searchBox?.IsKeyboardFocusWithin == true || AgendaHolds;
    private ShelfData ShelfData => _app.Shelf.Data;

    private void InitializeShelf()
    {
        Action changed = ShelfChanged, icons = FileIconsChanged, folders = FolderFiguresChanged;
        _app.Shelf.Changed += changed;
        Action tab = () =>
        {
            _shelfStale = true;
            if (IsShelfPage && _expanded && !_preview)
                Dispatcher.BeginInvoke(() => { if (_shelfStale && IsShelfPage) RenderShelf(lazy: true); });
        };
        _app.Shelf.TabChanged += tab;
        ShelfFiles.IconsChanged += icons;
        ShelfFiles.FoldersChanged += folders;
        Closed += (_, _) =>
        {
            _app.Shelf.Changed -= changed; _app.Shelf.TabChanged -= tab;
            ShelfFiles.IconsChanged -= icons; ShelfFiles.FoldersChanged -= folders;
            ReleaseShelfPageState();
        };
        HoverZone.AllowDrop = true;
        HoverZone.PreviewDragEnter += ShelfDragEnter;
        HoverZone.PreviewDragOver += ShelfDragOver;
        HoverZone.PreviewDragLeave += ShelfDragLeave;
        HoverZone.PreviewDrop += ShelfDrop;
        ShelfContent.Background = Brushes.Transparent;
        ExpandedContent.PreviewMouseDown += ShelfPreviewMouseDown;
        ExpandedContent.PreviewMouseUp += ShelfPreviewMouseUp;
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (PanelKeys.Holding) return;
            if (_searchBox is not { IsKeyboardFocusWithin: true } box || box.Parent is not Visual host) return;
            if (e.OriginalSource is Visual pressed && (host == pressed || host.IsAncestorOf(pressed))) return;
            EndTyping(); Keyboard.ClearFocus();
        };
        Deactivated += (_, _) =>
        {
            if (_shelfEdit is not null && !_editCommitting) { LeaveEdit(); if (IsShelfPage) RenderShelf(); }
            if (_expanded && !_pointerInside && !ShelfHolds) PointerChanged(false);
        };
    }

    private bool _shelfStale;
    private void ShelfChanged()
    {
        if (IsShelfPage && _expanded && !_preview) RenderShelf(); else _shelfStale = true;
        int count = Settings.ShowsTransfer(EffectiveStyle) ? ShelfData.Files.Count : 0;
        if (count != _transferShown && !_expanded) RenderCompact();
    }
    private bool NeedsShelfApproachPrebuild =>
        _shelfStale && !_expanded && !_preview && IsShelfPage && !_dropping && _app.MemoryPlan.WarmAtStart && PanelPages.Shown(Settings, PanelPage.Clipboard);

    internal void ReleaseShelfPageState()
    {
        _shareSettle?.Stop(); _shareSettle = null;
        _flashTimer?.Stop(); _flashTimer = null; _flash = null;
        _fileClickWait?.Stop(); _fileClickWait = null; _fileClickPending = null;
        _dropLeave?.Stop(); _dropLeave = null;
        _movingTimer?.Stop(); _movingTimer = null; _movingOut.Clear(); _movingChecking = false;
        _searchDebounce?.Stop(); _searchDebounce = null;
        _shelfNoticeTimer?.Stop(); _shelfNoticeTimer = null;
        _pickerNoteTimer?.Stop(); _pickerNoteTimer = null; _pickerNoteText = null; _pickerNote = null;
        _wholeNameTimer?.Stop(); _wholeNameTimer = null; _wholeNameTarget = null;
        if (_wholeNameTip is not null) { _wholeNameTip.IsOpen = false; _wholeNameTip = null; }
        _picked.Clear(); _pickAnchor = null; _clipAnchor = null;
        CloseMenu();
    }

    private void FileIconsChanged()
    {
        if (_shelfDetail is { Side: ShelfSide.Files }) { ShelfChanged(); return; }
        if (ShelfContent.Children.Count == 0) return;
        foreach (var (_, aux) in _shelfRows.Values) if (aux.Tag is RowEnd { RefreshIcon: { } refresh }) refresh();
    }

    private void FolderFiguresChanged()
    {
        if (_shelfDetail is { Side: ShelfSide.Files }) { ShelfChanged(); return; }
        if (ShelfContent.Children.Count == 0) return;
        foreach (var (_, aux) in _shelfRows.Values) if (aux.Tag is RowEnd { RefreshFolder: { } refresh }) refresh();
        ShowFilesTotal();
    }

    private FrameworkElement? _compactTransfer;
    private FrameworkElement? TransferBadge(double scale)
    {
        int count = Settings.ShowsTransfer(EffectiveStyle) ? ShelfData.Files.Count : 0;
        _transferShown = count; _compactTransfer = null;
        if (count == 0) return null;
        var badge = CompactStacks.Tray(count, scale, VisualTreeHelper.GetDpi(this).DpiScaleX, Look);
        string tip = Loc.T($"文件中转：{count} 个文件", count == 1 ? "File transfer: 1 file" : $"File transfer: {count} files");
        AutomationProperties.SetName(badge, tip);
        _compactTransfer = badge;
        return badge;
    }
    private bool PointerOnTransfer() => PointerOnPart(_compactTransfer);

    private sealed record ShelfBuild(double Width, double Height, object Settings, int Theme, string Language, DateTime Day, long DetailMinute, double Dpi, double Scale);
    private ShelfBuild? _shelfBuilt;

    private void RenderShelf(bool lazy = false) => BuildShelf(lazy, null);
    private void BuildShelf(bool lazy, ShelfSide? resetScroll)
    {
        RefreshStatus();
        ShowPageContent(PanelPage.Clipboard);
        ModelToolbar.Visibility = Visibility.Collapsed; ApplicationPages.Visibility = Visibility.Collapsed;
        double width = ContentCanvas.Width, height = ContentCanvas.Height;
        if (!double.IsFinite(width) || !double.IsFinite(height)) return;
        var layout = _shelfLayout = ShelfLayoutFor(width, height);
        ApplyPageHeader(PanelHeader.For(PanelHeader.ToolbarFor(height), layout.Side));
        bool showingDetail = _shelfDetail is { } open && Find(open.Side, open.Id) is not null;
        ShelfContent.Margin = new Thickness(layout.Side, height < 150 ? 4 : 0, layout.Side, layout.Tier == ShelfTier.Compact ? 8 : 12);
        var build = new ShelfBuild(width, height, Settings, Look.Generation, Loc.Language, DateTime.Today, showingDetail ? DateTime.Now.Ticks / TimeSpan.TicksPerMinute : 0,
            VisualTreeHelper.GetDpi(this).DpiScaleY, _scale);
        bool keep = lazy && !_shelfStale && build == _shelfBuilt && ShelfContent.Children.Count > 0 && (showingDetail || ShelfRowsCurrent(files: _expanded || _preview));
        if (lazy && !keep && !_expanded && !_preview) { _shelfStale = true; return; }
        if (!keep)
        {
            _shelfStale = false; _shelfBuilt = build;
            RememberShelfScroll();
            if (resetScroll == ShelfSide.Clipboard) _clipOffset = 0;
            if (resetScroll == ShelfSide.Files) _fileOffset = 0;
            ShelfContent.Children.Clear();
            ClearShelfRows();
        }
        RenderShelfToolbar(width);
        if (showingDetail) { _panel = null; if (!keep) ShelfContent.Children.Add(DetailView(_shelfDetail!.Value.Side, _shelfDetail.Value.Id, width - 2 * layout.Side, layout)); return; }
        _shelfDetail = null;
        RenderPageSwitch();
        if (keep) return;

        List<ClipEntry> visibleClips = Settings.ShelfShown == ShelfShown.Files ? [] : VisibleClips();
        List<TransferFile> visibleFiles = Settings.ShelfShown == ShelfShown.Clipboard ? [] : VisibleFiles();
        ShelfContent.Children.Add(ShelfColumns(layout, visibleClips, visibleFiles));
        RefocusTyping();
    }

    private void ClearShelfRows()
    {
        _shelfRows.Clear(); _rowRules.Clear(); _shelfTimes.Clear(); _shelfFacts.Clear(); _shelfTabs.Clear();
        _fileFrame = null; _fileTotal = null; _divider = null; _acrossViewer = null; _acrossGlide = null;
    }
    private void StretchShelf()
    {
        if (_shelfDetail is not null) return;
        double width = ContentCanvas.Width, height = ContentCanvas.Height;
        if (!double.IsFinite(width) || !double.IsFinite(height)) return;
        var layout = ShelfLayoutFor(width, height);
        bool stepped = layout with { FileColumn = 0, ClipColumn = 0 } != _shelfLayout with { FileColumn = 0, ClipColumn = 0 };
        bool dragged = _shareDrag is not null && !layout.Stacked && !_shelfLayout.Stacked && layout.Tier == _shelfLayout.Tier;
        if (stepped && !dragged) { RenderShelf(); return; }
        if (stepped) SettleShare(); else _shelfLayout = layout;
        if (layout.Stacked) { PlaceDeck(); return; }
        if (ShelfContent.Children.Count == 1 && ShelfContent.Children[0] is Grid { ColumnDefinitions.Count: 3 } grid)
            grid.ColumnDefinitions[2].Width = new GridLength(layout.FileColumn);
    }
    private void RememberShelfScroll()
    {
        foreach (var viewer in ShelfContent.Children.OfType<Grid>().SelectMany(grid => FindScrolls(grid)))
        {
            if (Equals(viewer.Tag, ShelfSide.Clipboard)) _clipOffset = viewer.VerticalOffset;
            else if (Equals(viewer.Tag, ShelfSide.Files)) _fileOffset = viewer == _acrossViewer ? _acrossGlide?.Place ?? viewer.HorizontalOffset : viewer.VerticalOffset;
        }
        static IEnumerable<ScrollViewer> FindScrolls(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is ScrollViewer viewer && viewer.Tag is ShelfSide) yield return viewer;
                else foreach (var inner in FindScrolls(child)) yield return inner;
            }
        }
    }

    private object? Find(ShelfSide side, Guid id) => side == ShelfSide.Clipboard ? ShelfData.Clips.FirstOrDefault(clip => clip.Id == id) : ShelfData.Files.FirstOrDefault(file => file.Id == id);
    private bool Searching => _shelfSearching && _shelfQuery.Trim().Length > 0;
    private List<ClipEntry> VisibleClips() => PickerShown is not null ? []
        : Searching
        ? ShelfData.Clips.Where(clip => Shelf.Matches(clip, _shelfQuery)).ToList()
        : ShelfData.Clips.Where(clip => _clipTab is not { } id || clip.Categories.Contains(id)).ToList();
    private List<TransferFile> VisibleFiles() => Searching
        ? ShelfData.Files.Where(file => Shelf.Matches(file.Name, _shelfQuery)).ToList()
        : ShelfData.Files.Where(file => _fileTab is not { } id || file.Categories.Contains(id)).ToList();

    private const double ListGap = 4;
    private Grid ClipColumn(ShelfLayout layout, List<ClipEntry> clips)
    {
        var column = new Grid();
        column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(layout.Header + ListGap) });
        column.RowDefinitions.Add(new RowDefinition());
        column.Children.Add(ColumnHeader(ShelfSide.Clipboard, layout.ClipColumn, layout, clips, null));
        AddClipBody(column, layout, clips);
        return column;
    }
    private void AddClipBody(Grid column, ShelfLayout layout, List<ClipEntry> clips)
    {
        FrameworkElement body;
        if (_shelfEdit is not null) body = TextEditor(layout);
        else if (PickerShown is { } page) body = PickerBody(page, layout);
        else
        {
            body = clips.Count == 0 ? ClipEmpty(layout) : Banded(ClipList(clips, layout), ShelfSide.Clipboard);
            if (!Searching && _clipTab == ShelfData.Favorites) body = FavoritesBody(layout, body);
        }
        Grid.SetRow(body, 1); column.Children.Add(body);
    }
    private Grid FileColumn(ShelfLayout layout, List<TransferFile> files)
    {
        var column = new Grid();
        column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(layout.Header + ListGap) });
        column.RowDefinitions.Add(new RowDefinition());
        double corner = Look.Corner(8), left = layout.Stacked ? Math.Min(12, layout.StripGap - 4) : Math.Min(12, layout.Gap / 2 - 4);
        var frame = new Rectangle { RadiusX = corner, RadiusY = corner, StrokeThickness = 1, StrokeDashArray = [4, 3], Margin = new Thickness(-left, -ListGap, -(left - 4), -4), IsHitTestVisible = false };
        Grid.SetRow(frame, 1); column.Children.Add(frame); _fileFrame = frame; ShowDropFrame();
        column.Children.Add(ColumnHeader(ShelfSide.Files, layout.FileColumn, layout, null, files));
        var body = files.Count == 0 ? FileEmpty(layout) : Banded(FileList(files, layout), ShelfSide.Files);
        Grid.SetRow(body, 1); column.Children.Add(body);
        return column;
    }
    private void ShowDropFrame()
    {
        if (_fileFrame is null) return;
        _fileFrame.Visibility = _dropping ? Visibility.Visible : Visibility.Hidden;
        if (!_dropping) return;
        var accent = Look.ColorOf("accent");
        _fileFrame.Fill = new SolidColorBrush(Color.FromArgb(18, accent.R, accent.G, accent.B));
        _fileFrame.Stroke = new SolidColorBrush(Color.FromArgb(170, accent.R, accent.G, accent.B));
    }
    private static ScrollViewer Fade(ScrollViewer viewer, ShelfSide side, double offset)
    {
        viewer.Tag = side;
        var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        fade.GradientStops.Add(new GradientStop(Colors.Black, 0)); fade.GradientStops.Add(new GradientStop(Colors.Black, .9)); fade.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        void Mask() => viewer.OpacityMask = viewer.ScrollableHeight > 1 && viewer.VerticalOffset < viewer.ScrollableHeight - 1 ? fade : null;
        viewer.ScrollChanged += (_, _) => Mask();
        viewer.Loaded += (_, _) => { if (offset > 0) viewer.ScrollToVerticalOffset(offset); Mask(); };
        return viewer;
    }

    private FrameworkElement ClipEmpty(ShelfLayout layout)
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, layout.Header / 2) };
        bool favorites = _clipTab == ShelfData.Favorites;
        string text = Searching ? Loc.S("mainwindow_shelf.nothing_matches")
            : favorites ? Loc.S("mainwindow_shelf.favorites_are_kept_here_until_you")
            : _clipTab is not null ? Loc.S("mainwindow_shelf.this_category_is_empty")
            : !Settings.ClipboardRecord ? Loc.S("mainwindow_shelf.clipboard_history_is_off")
            : Loc.S("mainwindow_shelf.what_you_copy_appears_here");
        panel.Children.Add(Label(text, layout.Body, Look.Secondary, HorizontalAlignment.Center));
        if (!Searching && favorites)
        {
            panel.Children.Add(Label(Loc.S("mainwindow_shelf.right_click_an_entry_and_choose"), layout.Aux, Look.Tertiary, HorizontalAlignment.Center, top: 4));
            var add = PillButton(Loc.S("mainwindow_shelf.add_phrases_in_settings"), primary: false, () => _app.OpenSettingsPage(SettingsWindow.ClipboardSettingsPage));
            if (layout.Tier == ShelfTier.Compact)
            {
                add.ToolTip = Loc.S("mainwindow_shelf.right_click_an_entry_and_choose");
                add.HorizontalAlignment = HorizontalAlignment.Center;
                add.VerticalAlignment = VerticalAlignment.Center;
                return add;
            }
            add.Margin = new Thickness(0, 10, 0, 0); add.HorizontalAlignment = HorizontalAlignment.Center; panel.Children.Add(add);
        }
        else if (!Searching && _clipTab is null && !Settings.ClipboardRecord)
        {
            panel.Children.Add(Label(Loc.S("mainwindow_shelf.kept_only_on_this_computer"), layout.Aux, Look.Tertiary, HorizontalAlignment.Center, top: 4));
            var on = PillButton(Loc.S("mainwindow_shelf.turn_on"), primary: true, () => _app.UpdateSettingsFor(Profile, SettingsWith(s => s.ClipboardRecord = true)));
            on.Margin = new Thickness(0, 10, 0, 0); on.HorizontalAlignment = HorizontalAlignment.Center; panel.Children.Add(on);
        }
        return !Searching && (_clipTab is not null || Settings.ClipboardRecord) ? WithKinds(ShelfSide.Clipboard, panel, layout) : panel;
    }
    private FrameworkElement FileEmpty(ShelfLayout layout)
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, layout.Header / 2) };
        if (Searching) { panel.Children.Add(Label(Loc.S("mainwindow_shelf.no_files_match"), layout.Body, Look.Secondary, HorizontalAlignment.Center)); return panel; }
        panel.Children.Add(Label(_fileTab is null ? Loc.S("mainwindow_shelf.drag_files_here") : Loc.S("mainwindow_shelf.this_category_is_empty_2"), layout.Body, Look.Secondary, HorizontalAlignment.Center));
        return WithKinds(ShelfSide.Files, panel, layout);
    }
    private FrameworkElement WithKinds(ShelfSide side, StackPanel words, ShelfLayout layout)
    {
        var kinds = EmptyKinds(side, layout);
        words.Margin = new Thickness(0);
        words.Children.Insert(0, kinds);
        var host = new Grid();
        host.Children.Add(words);
        words.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double needed = words.DesiredSize.Height;
        host.SizeChanged += (_, e) => kinds.Visibility = e.NewSize.Height >= needed ? Visibility.Visible : Visibility.Collapsed;
        return host;
    }

    private FrameworkElement ColumnHeader(ShelfSide side, double width, ShelfLayout layout, List<ClipEntry>? clips, List<TransferFile>? files)
    {
        var row = new Grid { Height = layout.Header, VerticalAlignment = VerticalAlignment.Top };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        string name = side == ShelfSide.Clipboard ? Loc.S("common.clipboard") : Loc.S("common.file_transfer");
        var tabs = new DockPanel { LastChildFill = false, VerticalAlignment = VerticalAlignment.Center };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, -4, 0) };
        Grid.SetColumn(buttons, 1);
        row.Children.Add(tabs); row.Children.Add(buttons);
        var title = Label(name, layout.Title, Look.Primary, HorizontalAlignment.Left); title.FontWeight = FontWeights.SemiBold;
        if (layout.Stacked) SwitchTitle(title, side);
        tabs.Children.Add(title);
        if (Searching)
        {
            int found = side == ShelfSide.Clipboard ? PickerShown is { } shownPage ? PickerResults(shownPage).Count : (clips ?? VisibleClips()).Count : (files ?? VisibleFiles()).Count;
            tabs.Children.Add(Label(Loc.T($"{found} 个结果", found == 1 ? "1 result" : $"{found} results"), layout.Aux, Look.Tertiary, HorizontalAlignment.Left, left: 10));
            return row;
        }
        double buttonsWidth = 0;
        if (side == ShelfSide.Clipboard)
        {
            if (PickerShown is not null || _clipTab == ShelfData.Favorites) buttons.Children.Add(PickerNoteLabel(layout));
            else if (_clipTab != ShelfData.Favorites && (clips ?? VisibleClips()).Count > 0)
            {
                string tip = _clipTab is { } id && ShelfData.ClipCategories.FirstOrDefault(c => c.Id == id) is { } category
                    ? Loc.S("mainwindow_shelf.clear_everything_in", category.Name) : Loc.S("mainwindow_shelf.clear_everything_but_favorites_and_the");
                buttons.Children.Add(ClearButton(tip, () =>
                {
                    if (Shelf.Clearable(ShelfData, _clipTab).Count == 0) return;
                    var gone = Shelf.Clear(ShelfData, _clipTab);
                    if (gone.Count > 0) DeleteClips(gone); else _app.Shelf.Edited();
                }));
                buttonsWidth += ClearWidth;
            }
        }
        var categories = ShelfData.Categories(side);
        var own = ShelfData.OwnCategories(side).ToList();
        var selected = side == ShelfSide.Clipboard ? _clipTab : _fileTab;
        double titleWidth = TextWidth(name, layout.Title, FontWeights.SemiBold);
        bool strip = side == ShelfSide.Files && width < StripWidth;
        bool favorites = categories.Any(category => category.Id == ShelfData.Favorites);
        double fixedWidth = categories.Count == 0 ? 0 : BarWidth + TabWidth(Loc.S("common.all"), layout, false) + (favorites ? TabWidth(Loc.S("common.favorites"), layout, false) : 0);
        double ownWidth = own.Sum(category => TabWidth(category.Name, layout, true));
        if (side == ShelfSide.Files)
        {
            var visibleFiles = files ?? VisibleFiles();
            bool clearable = visibleFiles.Count > 0;
            double clear = clearable ? ClearWidth : 0;
            buttonsWidth = clear;
            if (!strip && visibleFiles.Any(file => ShelfFiles.Exists(file.Path)))
            {
                double free = width - clear - ButtonsMargin - titleWidth - 8;
                double least = fixedWidth + (own.Count == 0 ? 0 : Math.Min(ownWidth, PickerChrome));
                if (least + DragAllWidth <= free) { buttons.Children.Add(DragAllButton()); buttonsWidth += DragAllWidth; }
            }
            if (clearable)
            {
                string tip = _fileTab is { } id && ShelfData.FileCategories.FirstOrDefault(c => c.Id == id) is { } category
                    ? Loc.S("mainwindow_shelf.clear_the_files_listed_in", category.Name) : Loc.S("mainwindow_shelf.clear_every_file_listed");
                buttons.Children.Add(ClearButton(tip, () =>
                {
                    var gone = Shelf.ClearFiles(ShelfData, _fileTab);
                    if (gone.Count > 0) RemoveFiles(gone); else _app.Shelf.Edited();
                }));
            }
        }
        double room = width - buttonsWidth - ButtonsMargin - 4;
        bool fits = titleWidth + fixedWidth + ownWidth <= room;
        if (categories.Count > 0 && strip)
        {
            tabs.LastChildFill = true;
            tabs.Children.Add(FilterPicker(side, own.FirstOrDefault(category => category.Id == selected), layout, 0, all: true));
        }
        else if (categories.Count > 0)
        {
            tabs.Children.Add(new Border { Width = 1, Height = 12, Background = UI.Brush(Look.Hairline), Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
            tabs.Children.Add(Tab(side, null, Loc.S("common.all"), layout, selected is null));
            if (favorites) tabs.Children.Add(Tab(side, ShelfData.Favorites, Loc.S("common.favorites"), layout,
                selected == ShelfData.Favorites || ShelfData.PickerPageOf(selected) is not null));
            if (fits)
                foreach (var category in own) tabs.Children.Add(Tab(side, category.Id, category.Name, layout, selected == category.Id, category.Color));
            else if (own.Count > 0)
            {
                tabs.LastChildFill = true;
                tabs.Children.Add(FilterPicker(side, own.FirstOrDefault(category => category.Id == selected), layout,
                    width - buttonsWidth - ButtonsMargin - titleWidth - fixedWidth - PickerChrome));
            }
        }
        if (side == ShelfSide.Files && fits && layout.FileColumn >= 260 && ShelfData.Files.Count > 0 && room - titleWidth - fixedWidth - ownWidth > 70)
        {
            var size = Label("", layout.Aux, Look.Tertiary, HorizontalAlignment.Right);
            size.Margin = new Thickness(0, 0, 4, 0);
            buttons.Children.Insert(0, size);
            _fileTotal = size;
            ShowFilesTotal();
        }
        return row;
    }
    private TextBlock? _fileTotal;
    private long? _filesTotal;
    private bool _filesTotalRunning, _filesTotalAgain;
    private void ShowFilesTotal()
    {
        if (_fileTotal is not { } label) return;
        if (_filesTotal is { } known) label.Text = Shelf.Size(known);
        if (_filesTotalRunning) { _filesTotalAgain = true; return; }
        _filesTotalRunning = true;
        var paths = ShelfData.Files.Select(file => file.Path).ToList();
        Task.Run(() => FilesTotal(paths)).ContinueWith(task => Dispatcher.BeginInvoke(() =>
        {
            _filesTotalRunning = false;
            if (task.IsCompletedSuccessfully) { _filesTotal = task.Result; if (_fileTotal is { } shown) shown.Text = Shelf.Size(task.Result); }
            if (_filesTotalAgain) { _filesTotalAgain = false; ShowFilesTotal(); }
        }), TaskScheduler.Default);
    }
    private static long FilesTotal(List<string> paths) => paths.Sum(path => ShelfFiles.FileSize(path) ?? (ShelfFiles.IsFolder(path) ? ShelfFiles.Folder(path).Size ?? 0 : 0));
    private const double BarWidth = 13, ButtonsMargin = 0, PickerChrome = 25;
    private const double StripWidth = 150;
    private string WarnColor => Look.Readable("#E5C890");
    private double TabWidth(string text, ShelfLayout layout, bool dot) => Math.Min(140, TextWidth(text, layout.Body, FontWeights.Normal)) + 12 + (dot ? 11 : 0);
    private static double TabHeight(ShelfLayout layout) => Math.Min(28, layout.Header);
    private Border Underline(double left, double right) => new()
    {
        Height = 2, CornerRadius = new CornerRadius(1), Background = UI.Brush(Look.Accent), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(left, 0, right, 0)
    };
    private const double DotWidth = 11, DotReach = 2;
    private Ellipse CategoryDot(string color, ShelfLayout layout, TextBlock? name = null)
    {
        var shift = new TranslateTransform(0, InkShift(layout.Body));
        var dot = new Ellipse { Width = 6, Height = 6, Fill = UI.Brush(color), Margin = new Thickness(0, 0, DotWidth - 6, 0), VerticalAlignment = VerticalAlignment.Center, RenderTransform = shift };
        if (name is not null) CentreOnInk(dot, name, shift, ownWords: true);
        return dot;
    }
    private static readonly Dictionary<(string Font, double Size, double Dpi), double> InkShiftCache = [];
    private double InkShift(double size)
    {
        var face = Fonts.Face(UiFontRole.Panel);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var key = (face.FontFamily.Source ?? "", size, dpi);
        if (InkShiftCache.TryGetValue(key, out double shift)) return shift;
        if (InkShiftCache.Count > 128) InkShiftCache.Clear();
        var line = new FormattedText("0", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, Brushes.White, dpi);
        shift = line.Baseline - Fonts.InkRise * size - line.Height / 2;
        InkShiftCache[key] = shift;
        return shift;
    }
    private Border FilterPicker(ShelfSide side, ShelfCategory? shown, ShelfLayout layout, double labelRoom, bool all = false)
    {
        var content = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
        bool chosen = shown is not null;
        string text = shown?.Name ?? Loc.S("mainwindow_shelf.categories");
        var label = Label(text, layout.Body, chosen ? Look.Primary : Look.Tertiary, HorizontalAlignment.Left); label.MaxWidth = 110;
        if (shown is not null)
        {
            var dot = CategoryDot(shown.Color, layout, labelRoom >= 16 ? label : null);
            DockPanel.SetDock(dot, System.Windows.Controls.Dock.Left); content.Children.Add(dot);
        }
        var chevron = SettingsWindow.Chevron(); chevron.FontSize = 11; chevron.Foreground = UI.Brush(Look.Secondary);
        chevron.Margin = new Thickness(4, 0, 0, 0);
        DockPanel.SetDock(chevron, System.Windows.Controls.Dock.Right); content.Children.Add(chevron);
        if (labelRoom >= 16) content.Children.Add(label);
        if (!chosen)
        {
            double whole = TextWidth(text, layout.Body, FontWeights.Normal);
            label.SizeChanged += (_, e) => { if (e.NewSize.Width + .5 < whole) label.Visibility = Visibility.Collapsed; };
        }
        var face = new Grid();
        face.Children.Add(content);
        if (chosen) face.Children.Add(Underline(6, 6));
        var picker = new Border { Height = TabHeight(layout), CornerRadius = new CornerRadius(Look.Corner(6)), Child = face, Background = Brushes.Transparent, Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(picker, Loc.S("mainwindow_shelf.categories_2") + text);
        if (chosen)
        {
            if (label.Parent is null) picker.ToolTip = text;
            else CutTip(picker, label, text, layout);
        }
        picker.MouseEnter += (_, _) => { label.Foreground = UI.Brush(Look.Primary); chevron.Foreground = UI.Brush(Look.Primary); };
        picker.MouseLeave += (_, _) => { label.Foreground = UI.Brush(chosen ? Look.Primary : Look.Tertiary); chevron.Foreground = UI.Brush(Look.Secondary); };
        picker.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenMenu(CategoryListMenu(side, all), picker); };
        picker.MouseRightButtonUp += (_, e) => e.Handled = true;
        return picker;
    }
    private void CutTip(FrameworkElement owner, TextBlock label, string text, ShelfLayout layout)
    {
        double whole = TextWidth(text, layout.Body, FontWeights.Normal);
        label.SizeChanged += (_, e) => owner.ToolTip = e.NewSize.Width + .5 < whole ? text : null;
    }
    private static ToolTip HoverTip(FrameworkElement owner, string text)
    {
        var tip = new ToolTip { Content = text, PlacementTarget = owner, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 4 };
        owner.MouseEnter += (_, _) => tip.IsOpen = true;
        owner.MouseLeave += (_, _) => tip.IsOpen = false;
        owner.Unloaded += (_, _) => tip.IsOpen = false;
        return tip;
    }
    private const double ClearWidth = 24;
    private Border ClearButton(string tip, Action click)
    {
        var glyph = MenuGlyph(BinIcon, Look.Secondary); glyph.Margin = new Thickness(0); glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var button = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(Look.Corner(6)), Child = glyph, Background = Brushes.Transparent,
            Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0) };
        HoverTip(button, tip);
        AutomationProperties.SetName(button, tip);
        button.MouseEnter += (_, _) => { button.Background = UI.Brush(Look.Hex("hover")); glyph.Stroke = UI.Brush(Look.Primary); };
        button.MouseLeave += (_, _) => { button.Background = Brushes.Transparent; glyph.Stroke = UI.Brush(Look.Secondary); };
        button.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        button.MouseRightButtonUp += (_, e) => e.Handled = true;
        return button;
    }
    private const string DragOutIcon = "M 8,1.5 V 14.5 M 1.5,8 H 14.5 M 6,3.5 L 8,1.5 L 10,3.5 M 6,12.5 L 8,14.5 L 10,12.5 M 3.5,6 L 1.5,8 L 3.5,10 M 12.5,6 L 14.5,8 L 12.5,10";
    private const double DragAllWidth = 24;
    private Border DragAllButton()
    {
        var glyph = MenuGlyph(DragOutIcon, Look.Secondary); glyph.Margin = new Thickness(0); glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var button = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(Look.Corner(6)), Child = glyph, Background = Brushes.Transparent,
            Cursor = Cursors.SizeAll, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0) };
        var tip = HoverTip(button, Loc.S("mainwindow_shelf.drag_out_all_files"));
        AutomationProperties.SetName(button, Loc.S("mainwindow_shelf.drag_out_all_files"));
        button.MouseEnter += (_, _) => { button.Background = UI.Brush(Look.Hex("hover")); glyph.Stroke = UI.Brush(Look.Primary); };
        button.MouseLeave += (_, _) => { button.Background = Brushes.Transparent; glyph.Stroke = UI.Brush(Look.Secondary); };
        button.MouseLeftButtonUp += (_, e) => { e.Handled = true; tip.IsOpen = true; };
        button.MouseRightButtonUp += (_, e) => e.Handled = true;
        AttachFileDrag(button, () => VisibleFiles().Where(file => ShelfFiles.Exists(file.Path)).ToList());
        return button;
    }
    private void ChooseShelfTab(ShelfSide side, Guid? id)
    {
        if (side == ShelfSide.Clipboard) _clipTab = id; else _fileTab = id;
        _picked.Clear();
        BuildShelf(lazy: false, resetScroll: side);
    }

    private Border Tab(ShelfSide side, Guid? id, string text, ShelfLayout layout, bool selected, string? color = null)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
        var label = new BrowserLabel { Text = text, FontFamily = UI.PanelFont, FontSize = layout.Body, Foreground = UI.Brush(selected ? Look.Primary : Look.Tertiary),
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 140 };
        if (color is not null) content.Children.Add(CategoryDot(color, layout, label));
        content.Children.Add(label);
        var face = new Grid();
        face.Children.Add(content);
        if (selected) face.Children.Add(Underline(6, color is null ? 6 : 6 - DotReach));
        var tab = new Border
        {
            Height = TabHeight(layout), CornerRadius = new CornerRadius(Look.Corner(6)), Child = face, Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, AllowDrop = true
        };
        AutomationProperties.SetName(tab, text);
        CutTip(tab, label, text, layout);
        if (selected) AutomationProperties.SetItemStatus(tab, Loc.S("common.selected"));
        _shelfTabs.Add((tab, id, side));
        tab.MouseEnter += (_, _) => label.Foreground = UI.Brush(Look.Primary);
        tab.MouseLeave += (_, _) => { if (!selected) label.Foreground = UI.Brush(Look.Tertiary); };
        tab.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            ChooseShelfTab(side, id);
        };
        tab.MouseRightButtonUp += (_, e) => e.Handled = true;
        tab.DragOver += (_, e) => { e.Effects = TabAccepts(side, id, e.Data) ? DragDropEffects.Copy : DragDropEffects.None; HighlightTab(tab, e.Effects != DragDropEffects.None); e.Handled = true; };
        tab.DragLeave += (_, _) => HighlightTab(tab, false);
        tab.Drop += (_, e) => { e.Handled = true; HighlightTab(tab, false); DropOnTab(side, id, e.Data); };
        return tab;
    }
    private void HighlightTab(Border tab, bool on)
    {
        var accent = Look.ColorOf("accent");
        tab.BorderThickness = new Thickness(on ? 1 : 0);
        tab.BorderBrush = on ? new SolidColorBrush(accent) : null;
        if (on) tab.Background = new SolidColorBrush(Color.FromArgb(40, accent.R, accent.G, accent.B));
        else tab.Background = Brushes.Transparent;
    }
    private const string ShelfFormat = "EdgeBar.ShelfItems";
    private static bool TabAccepts(ShelfSide side, Guid? id, IDataObject data)
    {
        if (ShelfData.PickerPageOf(id) is not null) return false;
        if (data.GetDataPresent(ShelfFormat)) return id is not null && data.GetData(ShelfFormat) is string text && text.StartsWith(side + "|", StringComparison.Ordinal);
        return side == ShelfSide.Files && DroppedFiles.May(data);
    }
    private void DropOnTab(ShelfSide side, Guid? id, IDataObject data)
    {
        if (data.GetDataPresent(ShelfFormat) && data.GetData(ShelfFormat) is string text && text.StartsWith(side + "|", StringComparison.Ordinal))
        {
            var ids = text[(side.ToString().Length + 1)..].Split(',').Select(part => Guid.TryParse(part, out var g) ? g : Guid.Empty).ToHashSet();
            if (id is { } category) SetCategory(side, ids, category, add: true);
            return;
        }
        if (side == ShelfSide.Files && DroppedFiles.Paths(data) is { Length: > 0 } paths) { EndDrop(dropped: true); AddDropped(paths, id); }
    }
    private void SetCategory(ShelfSide side, IEnumerable<Guid> ids, Guid category, bool add)
    {
        var set = ids.ToHashSet();
        Shelf.SetCategory(side == ShelfSide.Clipboard ? ShelfData.Clips.Where(clip => set.Contains(clip.Id)).Select(clip => clip.Categories)
            : ShelfData.Files.Where(file => set.Contains(file.Id)).Select(file => file.Categories), category, add);
        _app.Shelf.Edited();
    }
    private List<List<Guid>> CategoriesOf(ShelfSide side, IReadOnlyList<Guid> ids) => side == ShelfSide.Clipboard
        ? [.. ShelfData.Clips.Where(clip => ids.Contains(clip.Id)).Select(clip => clip.Categories)]
        : [.. ShelfData.Files.Where(file => ids.Contains(file.Id)).Select(file => file.Categories)];

    private Border RowFrame(ShelfLayout layout, double height, bool picked)
    {
        var frame = new Border
        {
            Height = height, CornerRadius = new CornerRadius(Look.Corner(6)), Padding = new Thickness(8, 0, 4, 0), Margin = new Thickness(-8, 0, 0, 0),
            Background = picked ? PickedFill : Brushes.Transparent, Cursor = Cursors.Hand
        };
        return frame;
    }
    private Border ClipRow(ClipEntry clip, ShelfLayout layout)
    {
        bool two = layout.TwoLines && (clip.Kind == ClipKind.Image || clip.Kind is ClipKind.Text or ClipKind.Code && clip.Text.AsSpan().Trim().Contains('\n'));
        double height = two ? layout.Row + (clip.Kind == ClipKind.Image ? Math.Max(0, layout.ThumbHeight + 6 - layout.Row) : layout.Body * 1.45) : layout.Row;
        var frame = RowFrame(layout, height, _picked.Contains(clip.Id));
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var firstLine = Shelf.FirstLine(clip.Text);
        var content = ClipContent(clip, layout, two, firstLine);
        grid.Children.Add(content);
        if (NoteTag(clip, layout.Aux, Math.Min(160, Math.Round(layout.ClipColumn * .4))) is { } note)
        {
            note.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(note, 1); grid.Children.Add(note);
        }
        var aux = AuxSlot(clip.Manual ? Loc.S("common.phrase") : Shelf.When(clip.Copied, DateTimeOffset.Now), layout, () => OpenDetail(ShelfSide.Clipboard, clip.Id),
            extras: ClipDeeds(clip));
        var end = (RowEnd)aux.Tag;
        var mark = ClipMarkStrip(clip, end.Label, new Thickness(8, 0, 0, 0));
        if (mark is not null) { Grid.SetColumn(mark, 2); grid.Children.Add(mark); }
        end.Mark = mark; TrackTime(clip, exact: false, end.Label, end.Label);
        Grid.SetColumn(aux, 3); grid.Children.Add(aux);
        frame.Child = grid;
        AutomationProperties.SetName(frame, ClipName(clip, firstLine.First));
        _shelfRows[clip.Id] = (frame, aux);
        AttachRow(frame, aux, ShelfSide.Clipboard, clip.Id, picked: _picked.Contains(clip.Id),
            click: () => ClickClip(clip),
            menu: () => ClipMenu(clip),
            drag: () => ClipDrag(clip));
        if (_flash is { } flash && flash.Id == clip.Id && flash.Until > Environment.TickCount64) ShowFlash(frame, aux, flash.Text);
        return frame;
    }
    private void ShowThumb(Border frame, ClipEntry clip, double width, double height)
    {
        void Show(System.Windows.Media.Imaging.BitmapSource? picture) { if (picture is not null) frame.Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill }; }
        double shape = clip.PixelHeight > 0 ? (double)clip.PixelWidth / clip.PixelHeight : 0;
        double across = shape > 0 ? Math.Max(width, height * shape) : width;
        int pixels = (int)Math.Ceiling(across * VisualTreeHelper.GetDpi(this).DpiScaleX * Math.Max(1, _scale));
        if (clip.PixelWidth > 0) pixels = Math.Min(pixels, clip.PixelWidth);
        Show(_app.Shelf.Thumb(clip.Id, Math.Max(1, pixels), Show));
    }
    private FrameworkElement ClipContent(ClipEntry clip, ShelfLayout layout, bool two, (string First, int More) firstLine)
    {
        double room = layout.ClipColumn;
        switch (clip.Kind)
        {
            case ClipKind.Image:
            {
                var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var thumb = new Border { Width = layout.Thumb, Height = layout.ThumbHeight, CornerRadius = new CornerRadius(Look.Corner(3)), Background = UI.Brush(Look.Fill), ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
                ShowThumb(thumb, clip, layout.Thumb, layout.ThumbHeight);
                panel.Children.Add(thumb);
                panel.Children.Add(Label(Loc.S("common.picture") + $"  {clip.PixelWidth}×{clip.PixelHeight}", layout.Aux, Look.Secondary, HorizontalAlignment.Left, left: 8));
                return panel;
            }
            case ClipKind.Color when Shelf.TryColor(clip.Text, out var c):
            {
                var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                panel.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(Look.Corner(3)), Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)),
                    BorderBrush = UI.Brush(Look.Hairline), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center });
                var text = Highlighted(clip.Text.Trim(), layout.Body, Look.Primary, mono: true); text.Margin = new Thickness(8, 0, 0, 0);
                panel.Children.Add(text);
                return panel;
            }
            case ClipKind.Link:
            {
                var (host, rest) = Shelf.SplitLink(clip.Text);
                var block = new BrowserLabel { FontFamily = UI.PanelFont, FontSize = layout.Body, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
                if (Searching) AddHighlighted(block.Inlines, Shelf.Shown(clip.Text.Trim(), room, layout.Body), Look.Primary);
                else { block.Inlines.Add(new Run(Shelf.Shown(host, room, layout.Body)) { Foreground = UI.Brush(Look.Primary) }); block.Inlines.Add(new Run(Shelf.Shown(rest, room, layout.Body)) { Foreground = UI.Brush(Look.Tertiary) }); }
                return block;
            }
            default:
            {
                bool code = clip.Kind == ClipKind.Code;
                var (first, more) = firstLine;
                if (two)
                {
                    var lines = ClipPreviewLines(clip.Text, 2, out int count);
                    string shown = string.Join("\n", lines.Select(line => Shelf.Shown(code ? line.Replace("\t", "  ") : line.Trim(), room, layout.Body)));
                    var block = Highlighted(shown, layout.Body, Look.Primary, mono: code);
                    block.TextWrapping = TextWrapping.NoWrap;
                    if (count > 2) { block.Inlines.Add(new Run("  +" + (count - 2) + Loc.S("mainwindow_shelf.lines")) { Foreground = UI.Brush(Look.Tertiary), FontSize = layout.Aux }); }
                    return block;
                }
                var line = Highlighted(Shelf.Shown(first, room, layout.Body), layout.Body, Look.Primary, mono: code);
                if (more > 0) line.Inlines.Add(new Run("  +" + more + Loc.T(" 行", more == 1 ? " line" : " lines")) { Foreground = UI.Brush(Look.Tertiary), FontSize = layout.Aux, FontFamily = UI.PanelFont });
                return line;
            }
        }
    }
    private TextBlock Highlighted(string text, double size, string color, bool mono = false)
    {
        var block = new BrowserLabel { FontFamily = mono ? MonoFont : UI.PanelFont, FontSize = mono ? size - .5 : size, Foreground = UI.Brush(color),
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        AddHighlighted(block.Inlines, text, color);
        return block;
    }
    private void AddHighlighted(InlineCollection inlines, string text, string color)
    {
        if (!Searching) { inlines.Add(new Run(text)); return; }
        var accent = Look.ColorOf("accent");
        var mark = new SolidColorBrush(Color.FromArgb(90, accent.R, accent.G, accent.B));
        int at = 0;
        foreach (var (start, length) in Shelf.MatchesIn(text, _shelfQuery))
        {
            if (start > at) inlines.Add(new Run(text[at..start]));
            inlines.Add(new Run(text.Substring(start, length)) { Background = mark, Foreground = UI.Brush(Look.Primary) });
            at = start + length;
        }
        if (at < text.Length) inlines.Add(new Run(text[at..]));
    }

    private Border FileRow(TransferFile file, ShelfLayout layout)
    {
        bool exists = ShelfFiles.Exists(file.Path), folder = exists && ShelfFiles.IsFolder(file.Path);
        var frame = RowFrame(layout, layout.Row, _picked.Contains(file.Id));
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(layout.Icon + 8) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = new Image { Source = ShelfFiles.Icon(file.Path), Width = layout.Icon, Height = layout.Icon, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Opacity = exists ? 1 : .45 };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        grid.Children.Add(icon);
        string Facts()
        {
            string facts = !exists ? Loc.S("common.missing") : folder ? FolderFacts(file.Path) : ShelfFiles.FileSize(file.Path) is { } bytes ? Shelf.Size(bytes) : "";
            if (layout.FileDate && exists && ShelfFiles.Modified(file.Path) is { } modified) facts += "   " + modified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return facts;
        }
        string facts = Facts();
        bool showFacts = !exists || layout.FileSize;
        string extension = Shelf.SplitName(file.Name).Extension;
        var stem = Label(file.Name[..^extension.Length], layout.Body, Look.Primary, HorizontalAlignment.Left);
        var ext = Label(extension, layout.Body, Look.Primary, HorizontalAlignment.Left);
        ext.ClipToBounds = true;
        if (Searching)
        {
            stem.Inlines.Clear(); AddHighlighted(stem.Inlines, file.Name[..^extension.Length], Look.Primary);
            ext.Inlines.Clear(); AddHighlighted(ext.Inlines, extension, Look.Primary);
        }
        var name = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Opacity = exists ? 1 : .45 };
        DockPanel.SetDock(ext, System.Windows.Controls.Dock.Right);
        name.Children.Add(ext); name.Children.Add(stem);
        bool tipped = false;
        void NameTip(string shown)
        {
            double factsWidth = showFacts ? TextWidth(shown, layout.Aux, FontWeights.Normal) + 10 : 0;
            double nameRoom = Math.Max(20, layout.FileColumn - layout.Icon - 8 - 12 - Math.Max(factsWidth, 22));
            if (!tipped && TextWidth(file.Name, layout.Body, FontWeights.Normal) > nameRoom) { tipped = true; WholeNameTip(name, () => file.Name); }
        }
        NameTip(facts);
        Grid.SetColumn(name, 1); grid.Children.Add(name);
        var aux = AuxSlot(showFacts ? facts : "", layout, () => OpenDetail(ShelfSide.Files, file.Id), warn: !exists, extras: FileDeeds(file, exists));
        Grid.SetColumn(aux, 2); grid.Children.Add(aux);
        if (aux.Tag is RowEnd end)
        {
            end.RefreshIcon = () => { var source = ShelfFiles.Icon(file.Path); if (!ReferenceEquals(icon.Source, source)) icon.Source = source; };
            if (folder && showFacts)
                end.RefreshFolder = () =>
                {
                    string now = Facts();
                    if (end.Label.Tag is string) end.Label.Tag = now; else end.Label.Text = now;
                    NameTip(now);
                };
        }
        frame.Child = grid;
        AutomationProperties.SetName(frame, file.Name);
        _shelfRows[file.Id] = (frame, aux);
        KeepFacts(file);
        AttachFile(frame, aux, file, exists);
        return frame;
    }
    private static string FolderFacts(string path)
    {
        var stats = ShelfFiles.Folder(path);
        if (stats.Size is { } size) return Shelf.Size(size);
        return stats.Items is { } items ? Loc.T($"{items} 项", items == 1 ? "1 item" : $"{items} items") : "…";
    }

    private Grid AuxSlot(string text, ShelfLayout layout, Action open, bool warn = false, IReadOnlyList<RowDeed>? extras = null)
    {
        var slot = new Grid { VerticalAlignment = VerticalAlignment.Center, MinWidth = 22, Margin = new Thickness(8, 0, 0, 0) };
        var label = Label(text, layout.Aux, warn ? WarnColor : Look.Tertiary, HorizontalAlignment.Right);
        Typography.SetNumeralAlignment(label, FontNumeralAlignment.Tabular);
        var chevron = SettingsWindow.Chevron(); chevron.FontSize = 11; chevron.Margin = new Thickness(0); chevron.Foreground = UI.Brush(Look.Secondary);
        chevron.RenderTransform = new RotateTransform(-90);
        var detail = RowAction(chevron, extras is not { Count: > 0 } ? 36 : 28, new Thickness(0, 0, 4, 0), layout, open);
        AutomationProperties.SetName(detail, Loc.S("common.details"));
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var one in extras ?? [])
        {
            var glyph = MenuGlyph(one.Icon, Look.Secondary); glyph.Margin = new Thickness(0); glyph.HorizontalAlignment = HorizontalAlignment.Center;
            if (one.Solid) glyph.Fill = glyph.Stroke;
            var button = RowAction(glyph, 26, new Thickness(2, 0, 2, 0), layout, one.Act);
            HoverTip(button, one.Note);
            AutomationProperties.SetName(button, one.Note);
            button.Visibility = Visibility.Collapsed;
            actions.Children.Add(button);
        }
        actions.Children.Add(detail);
        var more = new Border { Child = actions, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, -4, 0), Visibility = Visibility.Hidden };
        slot.Children.Add(label); slot.Children.Add(more);
        slot.Tag = new RowEnd(label, more);
        return slot;
    }
    private Border RowAction(FrameworkElement icon, double width, Thickness faceMargin, ShelfLayout layout, Action act)
    {
        var face = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(Look.Corner(6)), Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Margin = faceMargin, Child = icon };
        var button = new Border { Width = width, Height = layout.Row, Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = face };
        void Paint(string color) { if (icon is Shape shape) { shape.Stroke = UI.Brush(color); if (shape.Fill is not null) shape.Fill = shape.Stroke; } else if (icon is TextBlock text) text.Foreground = UI.Brush(color); }
        button.MouseEnter += (_, _) => { face.Background = UI.Brush(Look.Hex("pressed")); Paint(Look.Primary); };
        button.MouseLeave += (_, _) => { face.Background = Brushes.Transparent; Paint(Look.Secondary); };
        button.MouseLeftButtonDown += (_, e) => e.Handled = true;
        button.MouseLeftButtonUp += (_, e) => { e.Handled = true; act(); };
        return button;
    }
    private sealed class RowEnd(TextBlock label, Border more)
    {
        public TextBlock Label { get; } = label;
        public Border More { get; } = more;
        public FrameworkElement? Mark { get; set; }
        public Action? RefreshIcon { get; set; }
        public Action? RefreshFolder { get; set; }
        public Action<bool>? Narrow { get; set; }
        public FrameworkElement? Others { get; set; }
    }
    private static void ShowMore(Grid aux, bool on)
    {
        if (aux.Tag is not RowEnd end) return;
        end.Label.Visibility = on ? Visibility.Hidden : Visibility.Visible;
        end.More.Visibility = on ? Visibility.Visible : Visibility.Hidden;
        if (end.Mark is not null) end.Mark.Visibility = on ? Visibility.Hidden : Visibility.Visible;
        if (end.Others is not null) end.Others.Visibility = on ? Visibility.Hidden : Visibility.Visible;
        if (end.More.Child is StackPanel { Children.Count: > 1 } actions)
            for (int i = 0; i < actions.Children.Count - 1; i++) actions.Children[i].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        end.Narrow?.Invoke(on);
    }

    private void AttachRow(Border frame, Grid aux, ShelfSide side, Guid id, bool picked, Action click, Func<ContextMenu> menu, Func<DataObject>? drag, Brush? rest = null)
    {
        rest = picked ? PickedFill : rest ?? Brushes.Transparent;
        Point? pressed = null;
        bool flashing() => _flash is { } flash && flash.Id == id && flash.Until > Environment.TickCount64;
        ContextMenu? heldBy = null;
        frame.MouseEnter += (_, _) => { if (!flashing()) frame.Background = picked ? rest : UI.Brush(Look.Hex("hover")); if (!flashing()) ShowMore(aux, true); };
        frame.MouseLeave += (_, _) => { pressed = null; if (!flashing() && heldBy is null) { frame.Background = rest; ShowMore(aux, false); } };
        frame.MouseLeftButtonDown += (_, e) => { pressed = e.GetPosition(frame); if (!flashing()) frame.Background = picked ? rest : UI.Brush(Look.Hex("pressed")); e.Handled = true; };
        frame.MouseLeftButtonUp += (_, e) =>
        {
            if (pressed is null) return;
            pressed = null; e.Handled = true;
            if (!flashing()) frame.Background = picked ? rest : UI.Brush(Look.Hex("hover"));
            click();
        };
        frame.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            var opened = menu();
            heldBy = opened;
            if (!flashing()) { frame.Background = picked ? rest : UI.Brush(Look.Hex("hover")); ShowMore(aux, true); }
            opened.Closed += (_, _) =>
            {
                if (!ReferenceEquals(heldBy, opened)) return;
                heldBy = null;
                if (!frame.IsMouseOver && !flashing()) { frame.Background = rest; ShowMore(aux, false); }
            };
            OpenMenu(opened, frame, atPointer: true);
        };
        if (drag is not null)
            frame.MouseMove += (_, e) =>
            {
                if (pressed is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
                var now = e.GetPosition(frame);
                if (Math.Abs(now.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(now.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                pressed = null; frame.Background = rest;
                var data = drag();
                data.SetData(ShelfFormat, side + "|" + id);
                DragOut(frame, data);
            };
    }
    private void AttachFileDrag(FrameworkElement source, Func<List<TransferFile>> files, TransferFile? rowFile = null)
    {
        Point? start = null;
        bool right = false, suppressMenu = false;
        void LeftDown(object sender, MouseButtonEventArgs e)
        {
            if (_draggingOut) return;
            right = false;
            if (rowFile is not null && e.ClickCount == 2 && _fileClickPending?.Id == rowFile.Id
                && !PasteInput.KeyDown(0x11) && !PasteInput.KeyDown(0x10))
            {
                start = null;
                _fileClickWait!.Stop();
                _fileClickPending = null;
                e.Handled = true;
                if (ShelfFiles.Exists(rowFile.Path)) OpenFile(rowFile.Path);
                return;
            }
            start = e.GetPosition(source);
        }
        if (rowFile is null) source.PreviewMouseLeftButtonDown += LeftDown;
        else source.MouseLeftButtonDown += LeftDown;
        source.PreviewMouseRightButtonDown += (_, e) => { if (_draggingOut) return; right = true; suppressMenu = false; start = e.GetPosition(source); };
        source.PreviewMouseRightButtonUp += (_, e) => { start = null; if (suppressMenu) { e.Handled = true; suppressMenu = false; } };
        source.PreviewMouseLeftButtonUp += (_, _) => start = null;
        source.MouseLeave += (_, e) => { if ((right ? e.RightButton : e.LeftButton) != MouseButtonState.Pressed) start = null; };
        source.PreviewMouseMove += (_, e) =>
        {
            if (_draggingOut || start is not { } from || (right ? e.RightButton : e.LeftButton) != MouseButtonState.Pressed) return;
            var now = e.GetPosition(source);
            if (Math.Abs(now.X - from.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(now.Y - from.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            start = null;
            var list = files();
            if (list.Count == 0) return;
            suppressMenu = right;
            bool move = (Settings.TransferDragOut == TransferDragOut.Move) != right;
            var data = ShelfService.FileData(list.Select(file => file.Path), move);
            data.SetData(ShelfFormat, ShelfSide.Files + "|" + string.Join(",", list.Select(file => file.Id)));
            if (source is Border row) row.Background = _picked.Count > 0 && list.Count > 1 ? PickedFill : row.Tag as Brush ?? Brushes.Transparent;
            bool removeCopy = move && Settings.TransferRemoveAfterCopyDrop;
            var allowed = move ? DragDropEffects.Copy | DragDropEffects.Move : DragDropEffects.Copy;
            if (removeCopy) allowed |= DragDropEffects.Link;
            var result = DragOut(source, data, allowed, right, move);
            if (move && removeCopy && (result is DragDropEffects.Copy or DragDropEffects.Link) && _externalFileDrop)
                RemoveFiles(list);
            else if (move) WatchMoved(list);
            e.Handled = true;
        };
    }
    private bool _externalFileDrop;
    private DragDropEffects DragOut(DependencyObject source, DataObject data, DragDropEffects allowed = DragDropEffects.Copy, bool right = false, bool? moving = null)
    {
        DragHint? hint = null;
        GiveFeedbackEventHandler? feedback = null;
        _draggingOut = true;
        CloseMenu();
        _externalFileDrop = false;
        QueryContinueDragEventHandler dropping = (_, e) =>
        {
            if (!e.EscapePressed && (e.KeyStates & (DragDropKeyStates.LeftMouseButton | DragDropKeyStates.RightMouseButton | DragDropKeyStates.MiddleMouseButton)) == 0)
                _externalFileDrop = FileDropTarget.IsExternalCopyTarget() && !PasteInput.KeyDown(0x11);
        };
        if (source is UIElement dragSource) dragSource.PreviewQueryContinueDrag += dropping;
        try
        {
            using var gesture = right && source is UIElement element ? RightFileDrag.Begin(element) : null;
            if (right && gesture is null) return DragDropEffects.None;
            if (moving is { } move && source is UIElement hinted)
            {
                var word = hint = new DragHint(Look);
                feedback = (_, e) => word.Say(DragWord(e.Effects, move));
                hinted.GiveFeedback += feedback;
                word.Say(DragWord(DragDropEffects.None, move));
            }
            return DragDrop.DoDragDrop(source, data, allowed);
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        finally
        {
            if (feedback is not null) ((UIElement)source).GiveFeedback -= feedback;
            hint?.Close();
            if (source is UIElement dragSourceEnd) dragSourceEnd.PreviewQueryContinueDrag -= dropping;
            _draggingOut = false;
            if (_expanded && !_pointerInside) PointerChanged(false);
        }
        return DragDropEffects.None;
    }
    private static string? DragWord(DragDropEffects effects, bool move)
    {
        if (WindowsHost.OwnWindowAt(WindowsHost.Cursor())) effects = move ? DragDropEffects.Move : DragDropEffects.Copy;
        return effects.HasFlag(DragDropEffects.Move) ? Loc.S("mainwindow_shelf.move")
            : effects.HasFlag(DragDropEffects.Copy) ? Loc.S("common.copy")
            : effects.HasFlag(DragDropEffects.Link) ? Loc.S("common.link") : null;
    }
    private readonly Dictionary<Guid, long> _movingOut = [];
    private DispatcherTimer? _movingTimer;
    private int _movingStep;
    private bool _movingChecking;
    private void WatchMoved(IReadOnlyList<TransferFile> files)
    {
        long until = Environment.TickCount64 + 5 * 60_000;
        foreach (var file in files) _movingOut[file.Id] = until;
        _movingStep = 0;
        CheckMoved(null, EventArgs.Empty);
        if (_movingOut.Count == 0) return;
        _movingTimer ??= new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        _movingTimer.Interval = TimeSpan.FromSeconds(1);
        _movingTimer.Tick -= CheckMoved; _movingTimer.Tick += CheckMoved;
        _movingTimer.Start();
    }
    private void CheckMoved(object? sender, EventArgs e)
    {
        if (_movingChecking) return;
        long now = Environment.TickCount64;
        var pending = new List<TransferFile>();
        foreach (var (id, until) in _movingOut.ToList())
        {
            var file = ShelfData.Files.FirstOrDefault(f => f.Id == id);
            if (file is null || now > until) { _movingOut.Remove(id); continue; }
            pending.Add(file);
        }
        if (pending.Count == 0) { _movingTimer?.Stop(); return; }
        _movingChecking = true;
        _ = Task.Run(() => pending.Where(file => !ShelfFiles.Exists(file.Path)).ToList()).ContinueWith(task => Dispatcher.BeginInvoke(() =>
        {
            _movingChecking = false;
            if (task.IsCompletedSuccessfully && task.Result is { Count: > 0 } gone)
            {
                foreach (var file in gone)
                {
                    _movingOut.Remove(file.Id);
                    ShelfFiles.Forget(file.Path);
                }
                RemoveFiles(gone);
            }
            if (_movingOut.Count == 0) { _movingTimer?.Stop(); return; }
            if (_movingTimer is not null)
            {
                _movingStep++;
                int sec = _movingStep < 10 ? 1 : _movingStep < 20 ? 2 : _movingStep < 30 ? 3 : 5;
                _movingTimer.Interval = TimeSpan.FromSeconds(sec);
            }
        }), TaskScheduler.Default);
    }
    private DataObject ClipDrag(ClipEntry clip)
    {
        var data = _app.Shelf.ClipData(clip);
        if (_app.Shelf.PictureFile(clip) is { } path) data.SetFileDropList([path]);
        return data;
    }

    private void PasteClip(ClipEntry clip, bool plain = false)
        => _app.Shelf.Paste(clip, plain, result => Flash(clip.Id, PasteWord(result)));
    private void CopyClip(ClipEntry clip)
    {
        if (!_app.Shelf.Copy(clip)) { Flash(clip.Id, ClipboardBusyWord); return; }
        Shelf.Recopied(ShelfData, clip, DateTimeOffset.Now);
        _clipOffset = 0;
        Flash(clip.Id, Loc.S("common.copied"));
        _app.Shelf.Edited();
    }
    private void ClickFile(TransferFile file)
    {
        bool ctrl = PasteInput.KeyDown(0x11), shift = PasteInput.KeyDown(0x10);
        if (ctrl || shift)
        {
            PickOnly(ShelfSide.Files);
            var visible = VisibleFiles();
            if (shift && _pickAnchor is { } anchor && visible.FindIndex(f => f.Id == anchor) is var from and >= 0)
            {
                int to = visible.FindIndex(f => f.Id == file.Id);
                if (!ctrl) _picked.Clear();
                for (int i = Math.Min(from, to); i <= Math.Max(from, to); i++) _picked.Add(visible[i].Id);
            }
            else if (!_picked.Remove(file.Id)) { _picked.Add(file.Id); _pickAnchor = file.Id; }
            RenderShelf();
            return;
        }
        if (_picked.Count > 0) { _picked.Clear(); RenderShelf(); }
        _pickAnchor = file.Id;
        if (!ShelfFiles.Exists(file.Path)) return;
        WaitForSecondClick(file);
    }
    private System.Windows.Threading.DispatcherTimer? _fileClickWait;
    private TransferFile? _fileClickPending;
    private void WaitForSecondClick(TransferFile file)
    {
        if (_fileClickWait is null)
        {
            _fileClickWait = new System.Windows.Threading.DispatcherTimer();
            _fileClickWait.Tick += (_, _) =>
            {
                _fileClickWait.Stop();
                if (_fileClickPending is not { } waiting) return;
                _fileClickPending = null;
                PasteFiles([waiting]);
            };
        }
        if (_fileClickWait.IsEnabled && _fileClickPending is { } earlier) { _fileClickWait.Stop(); _fileClickPending = null; PasteFiles([earlier]); }
        _fileClickPending = file;
        _fileClickWait.Interval = TimeSpan.FromMilliseconds(GetDoubleClickTime());
        _fileClickWait.Start();
    }
    private void PasteFiles(IReadOnlyList<TransferFile> files)
    {
        var present = files.Where(file => ShelfFiles.Exists(file.Path)).ToList();
        if (present.Count == 0) return;
        _app.Shelf.Paste(ShelfService.FileData(present.Select(file => file.Path)), result => { string word = PasteWord(result); foreach (var file in present) Flash(file.Id, word); });
    }
    private static string ClipboardBusyWord => Loc.S("mainwindow_shelf.clipboard_busy");
    private string PasteWord(PasteResult result)
    {
        if (result == PasteResult.Pasted) return Loc.S("mainwindow_shelf.pasted");
        if (result == PasteResult.Busy) return ClipboardBusyWord;
        if (result == PasteResult.Elevated)
        {
            ShowShelfNotice(Loc.S("mainwindow_shelf.copied_target_runs_as_administrator_past"));
            return Loc.S("common.copied");
        }
        return Loc.S("mainwindow_shelf.copied_paste_manually");
    }
    private Border? _shelfNotice;
    private DispatcherTimer? _shelfNoticeTimer;
    private void ShowShelfNotice(string text)
    {
        if (_shelfNotice is null)
        {
            _shelfNotice = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6, 12, 6), BorderThickness = new Thickness(1), IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 12, 10),
                Child = new BrowserLabel { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis } };
            Grid.SetRow(_shelfNotice, 1); Panel.SetZIndex(_shelfNotice, 10);
            ContentCanvas.Children.Add(_shelfNotice);
            _shelfNoticeTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(3) };
            _shelfNoticeTimer.Tick += (_, _) => { _shelfNoticeTimer!.Stop(); _shelfNotice!.Visibility = Visibility.Collapsed; };
        }
        _shelfNotice.Background = UI.Brush(Look.Glass("popup")); _shelfNotice.BorderBrush = UI.Brush(Look.Hex("popupBorder"));
        var line = (TextBlock)_shelfNotice.Child; line.Text = text; line.Foreground = UI.Brush(Look.Primary);
        AutomationProperties.SetLiveSetting(_shelfNotice, AutomationLiveSetting.Polite); AutomationProperties.SetName(_shelfNotice, text);
        _shelfNotice.Visibility = Visibility.Visible;
        _shelfNoticeTimer!.Stop(); _shelfNoticeTimer.Start();
    }
    private void Flash(Guid id, string text)
    {
        _flash = (id, text, Environment.TickCount64 + 1200);
        if (_shelfRows.TryGetValue(id, out var row)) ShowFlash(row.Row, row.Aux, text);
        _flashTimer ??= new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(1250) };
        _flashTimer.Tick -= FlashEnded; _flashTimer.Tick += FlashEnded;
        _flashTimer.Stop(); _flashTimer.Start();
    }
    private void FlashEnded(object? sender, EventArgs e)
    {
        _flashTimer?.Stop();
        if (_flash is not { } flash) return;
        _flash = null;
        if (_shelfRows.TryGetValue(flash.Id, out var row))
        {
            bool over = row.Row.IsMouseOver;
            row.Row.Background = _picked.Contains(flash.Id) ? PickedFill : over ? UI.Brush(Look.Hex("hover")) : row.Row.Tag as Brush ?? Brushes.Transparent;
            if (row.Aux.Tag is RowEnd { Label: var label } && label.Tag is string original) { label.Text = original; label.Tag = null; label.Foreground = UI.Brush(Look.Tertiary); label.Margin = new Thickness(0); }
            ShowMore(row.Aux, over);
        }
    }
    private void ShowFlash(Border row, Grid aux, string text)
    {
        var accent = Look.ColorOf("accent");
        row.Background = new SolidColorBrush(Color.FromArgb(51, accent.R, accent.G, accent.B));
        if (aux.Tag is RowEnd end)
        {
            if (row.ActualWidth > 0 && TextWidth(text, end.Label.FontSize, FontWeights.Normal) > row.ActualWidth - 16) text = text.Split('，', '.')[0];
            end.Label.Tag ??= end.Label.Text;
            end.Label.Text = text; end.Label.Foreground = UI.Brush(Look.Primary); end.Label.Margin = new Thickness(0, 0, 4, 0);
            end.Label.Visibility = Visibility.Visible; end.More.Visibility = Visibility.Hidden;
            end.Narrow?.Invoke(true);
        }
    }

    private static void OpenFile(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException) { }
    }
    private static void ShowInFolder(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    private bool DragArriving => !_islandPressed && (PasteInput.KeyDown(0x01) || PasteInput.KeyDown(0x02)) && TakesDrops;
    private void OpenForDrag()
    {
        _hoverPart = null;
        BeginDrop(opened: true);
        StartDropLeave(400);
    }
    private void BeginDrop(bool opened)
    {
        _dropping = true;
        _shelfDetail = null; _shelfEdit = null; _editingNote = false; _editReturn = null; _shelfSearching = false; _shelfQuery = "";
        if (opened)
        {
            _dropOpened = true; _dropReturn = null;
            _hover.Stop();
            if (!IsShelfPage) SelectPage(PanelPage.Clipboard, remember: false);
            SetExpanded(true);
        }
        else
        {
            _dropOpened = false;
            _dropReturn = IsShelfPage ? null : CurrentPage;
            if (!IsShelfPage) SelectPage(PanelPage.Clipboard, remember: false);
        }
        RenderShelf();
    }
    private void StartDropLeave(double milliseconds)
    {
        _dropLeave ??= new DispatcherTimer(DispatcherPriority.Input, Dispatcher);
        _dropLeave.Interval = TimeSpan.FromMilliseconds(milliseconds);
        _dropLeave.Tick -= DropLeft; _dropLeave.Tick += DropLeft;
        _dropLeave.Stop(); _dropLeave.Start();
    }
    private void ShelfDragEnter(object sender, DragEventArgs e)
    {
        _dropLeave?.Stop();
        if (_draggingOut || !Settings.ClipboardPage || Settings.ShelfShown == ShelfShown.Clipboard || DroppedFiles.Paths(e.Data).Length == 0) return;
        e.Effects = DragDropEffects.Copy; e.Handled = true;
        if (_dropping) return;
        BeginDrop(opened: !_expanded);
    }
    private void ShelfDragOver(object sender, DragEventArgs e)
    {
        _dropLeave?.Stop();
        if (_draggingOut || !_dropping) return;
        e.Effects = DragDropEffects.Copy;
        if (e.OriginalSource is DependencyObject over && _shelfTabs.Any(tab => tab.Side == ShelfSide.Files && tab.Tab.IsAncestorOf(over))) return;
        e.Handled = true;
    }
    private void ShelfDragLeave(object sender, DragEventArgs e)
    {
        if (!_dropping) return;
        StartDropLeave(120);
    }
    private void DropLeft(object? sender, EventArgs e) => EndDrop(dropped: false);
    private void ShelfDrop(object sender, DragEventArgs e)
    {
        _dropLeave?.Stop();
        if (_draggingOut || !_dropping) return;
        if (e.OriginalSource is DependencyObject over && _shelfTabs.FirstOrDefault(tab => tab.Side == ShelfSide.Files && tab.Tab.IsAncestorOf(over)) is { Tab: not null } tab)
        { HighlightTab(tab.Tab, false); EndDrop(dropped: true); AddDropped(DroppedFiles.Paths(e.Data), tab.Id); e.Handled = true; return; }
        e.Handled = true;
        EndDrop(dropped: true);
        AddDropped(DroppedFiles.Paths(e.Data), null);
    }
    private void AddDropped(string[] paths, Guid? category)
    {
        foreach (var path in paths) ShelfFiles.Forget(path);
        if (paths.Length == 0) return;
        _fileTab = category; _fileOffset = 0; _picked.Clear();
        _app.Shelf.AddFiles(paths, category);
    }
    private void EndDrop(bool dropped)
    {
        _dropLeave?.Stop();
        if (!_dropping) return;
        _dropping = false;
        if (dropped) _shelfFront = ShelfSide.Files;
        if (!dropped)
        {
            if (_dropOpened) { _dropOpened = false; if (!_pointerInside) SetExpanded(false); }
            else if (_dropReturn is { } back) SelectPage(back, remember: false);
            _dropReturn = null;
        }
        _dropOpened = false; _dropReturn = null;
        if (IsShelfPage && _expanded) RenderShelf();
    }

}
