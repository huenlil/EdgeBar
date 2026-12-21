using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using EdgeBar.Core;
using EdgeBar.Native;
using Path = System.Windows.Shapes.Path;

namespace EdgeBar;

public partial class MainWindow
{
    private bool _editCommitting;
    private System.Windows.Threading.DispatcherTimer? _searchDebounce;

    private void RenderShelfToolbar(double width)
    {
        ShelfToolbar.Children.Clear();
        ShelfToolbar.Visibility = Visibility.Visible;
        double right = _header.RightMargin + PanelHeader.SettingsWidth + 6;
        if (_shelfDetail is { } detail)
        {
            ClockLabel.Visibility = Visibility.Collapsed; ShelfSearchButton.Visibility = Visibility.Collapsed;
            var list = DetailList(detail.Side);
            int at = list.IndexOf(detail.Id);
            var left = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(_header.Side - 6, 0, 0, 0) };
            var back = ToolbarGlyph("M 5,0 L 0,5 L 5,10", Loc.S("mainwindow_shelfdetail.back"), CloseDetail);
            left.Children.Add(back);
            left.Children.Add(Label(DetailKind(detail.Side, detail.Id), 13, Look.Primary, HorizontalAlignment.Left, left: 4));
            if (at >= 0) left.Children.Add(Label($"{at + 1} / {list.Count}", 11.5, Look.Tertiary, HorizontalAlignment.Left, left: 8));
            var arrows = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, right, 0) };
            var up = ToolbarGlyph("M 0,5 L 5,0 L 10,5", Loc.S("mainwindow_shelfdetail.previous"), () => StepDetail(-1));
            var down = ToolbarGlyph("M 0,0 L 5,5 L 10,0", Loc.S("mainwindow_shelfdetail.next"), () => StepDetail(1));
            up.IsEnabled = at > 0; down.IsEnabled = at >= 0 && at < list.Count - 1;
            arrows.Children.Add(up); arrows.Children.Add(down);
            ShelfToolbar.Children.Add(left); ShelfToolbar.Children.Add(arrows);
            return;
        }
        if (_shelfSearching)
        {
            ShelfSearchButton.Visibility = Visibility.Collapsed;
            double clock = ClockLabel.Text.Length > 0 ? TextWidth(ClockLabel.Text, 12, FontWeights.Normal) : 34;
            double room = width - right - (width + clock) / 2 - 12;
            double boxWidth = Math.Min(ShelfLayout.SearchWidth(width), Math.Max(room, 140)), height = _header.SwitchHeight;
            var box = _searchBox ??= NewSearchBox();
            (box.Parent as Panel)?.Children.Remove(box);
            var host = new Grid { Width = boxWidth, Height = height, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, right, 0) };
            box.FontSize = 12.5; box.Padding = new Thickness(26, 0, 28, 0); box.VerticalContentAlignment = VerticalAlignment.Center;
            host.Children.Add(box);
            var cross = new Path { Data = CachedGeometry("M 6.5,6.5 L 13.5,13.5 M 13.5,6.5 L 6.5,13.5"), Stroke = UI.Brush(Look.Tertiary), StrokeThickness = 1.4,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            var clear = new Border { Width = 20, Height = 20, Background = Brushes.Transparent, Child = cross, Cursor = Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            AutomationProperties.SetName(clear, Loc.S("mainwindow_noticefilter.clear_search"));
            clear.MouseEnter += (_, _) => cross.Stroke = UI.Brush(Look.Primary);
            clear.MouseLeave += (_, _) => cross.Stroke = UI.Brush(Look.Tertiary);
            clear.MouseLeftButtonDown += (_, e) => e.Handled = true;
            clear.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (box.Text.Length == 0) { CloseSearch(); return; }
                box.Text = ""; box.Focus();
            };
            host.Children.Add(clear);
            host.Children.Add(new Path { Data = CachedGeometry("M 10.5,3.5 A 7,7 0 1 1 10.5,17.5 A 7,7 0 1 1 10.5,3.5 Z M 15.6,15.6 L 21,21"), Stroke = UI.Brush(Look.Tertiary), StrokeThickness = 2,
                Stretch = Stretch.Uniform, Width = 12, Height = 12, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0), IsHitTestVisible = false });
            var page = Settings.ShelfShown == ShelfShown.Files ? null : PickerShown;
            bool alone = Settings.ShelfShown == ShelfShown.Clipboard;
            string what = page is PickerPage.Emoji ? (alone ? Loc.S("mainwindow_shelfdetail.search_emoji") : Loc.S("mainwindow_shelfdetail.search_emoji_and_files"))
                : page is PickerPage.Symbols ? (alone ? Loc.S("mainwindow_shelfdetail.search_symbols") : Loc.S("mainwindow_shelfdetail.search_symbols_and_files"))
                : Settings.ShelfShown switch
            {
                ShelfShown.Clipboard => Loc.S("mainwindow_shelfdetail.search_clipboard"),
                ShelfShown.Files => Loc.S("mainwindow_shelfdetail.search_files"),
                _ => Loc.S("mainwindow_shelfdetail.search_clipboard_and_files")
            };
            AutomationProperties.SetName(box, what);
            var hint = Label(what, 12.5, Look.Tertiary, HorizontalAlignment.Left, left: 30);
            hint.IsHitTestVisible = false; hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; hint.Tag = "hint";
            host.Children.Add(hint);
            ShelfToolbar.Children.Add(host);
            ClockLabel.Visibility = boxWidth > room ? Visibility.Collapsed : Visibility.Visible;
            return;
        }
        ShelfSearchButton.Visibility = Visibility.Visible;
        ClockLabel.Visibility = Visibility.Visible;
    }
    private Button ToolbarGlyph(string data, string name, Action click)
    {
        var path = new Path { Data = CachedGeometry(data), StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        path.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding(nameof(Button.Foreground)) { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        var button = new Button { Style = (Style)FindResource("PanelIconButton"), Width = 28, Height = _header.ButtonHeight, Content = path, ToolTip = name, Margin = new Thickness(1, 0, 0, 0) };
        button.IsEnabledChanged += (_, _) => button.Opacity = button.IsEnabled ? 1 : .35;
        AutomationProperties.SetName(button, name);
        button.Click += (_, e) => { e.Handled = true; click(); };
        button.MouseRightButtonUp += (_, e) => e.Handled = true;
        return button;
    }
    private TextBox NewSearchBox()
    {
        var box = new TextBox { Style = (Style)FindResource("ShelfTextBox") };
        TakeKeyboardOnClick(box);
        box.TextChanged += (_, _) =>
        {
            _shelfQuery = box.Text;
            if (box.Parent is Grid host) foreach (var hint in host.Children.OfType<TextBlock>().Where(t => Equals(t.Tag, "hint"))) hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!_shelfSearching || !IsShelfPage) return;
            if (box.Text.Length == 0) { _searchDebounce?.Stop(); RenderShelf(); return; }
            if (_searchDebounce is null)
            {
                _searchDebounce = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(150) };
                _searchDebounce.Tick += (_, _) => { _searchDebounce.Stop(); if (_shelfSearching && IsShelfPage) RenderShelf(); };
            }
            _searchDebounce.Stop(); _searchDebounce.Start();
        };
        return box;
    }
    private void ShelfSearch_Click(object sender, RoutedEventArgs e)
    {
        _searchDebounce?.Stop();
        _shelfSearching = true; _shelfDetail = null; _shelfQuery = _searchBox?.Text ?? "";
        RenderShelf();
        BeginTyping(_searchBox);
    }
    private void CloseSearch()
    {
        _searchDebounce?.Stop();
        _shelfSearching = false; _shelfQuery = "";
        if (_searchBox is not null) _searchBox.Text = "";
        EndTyping();
        RenderShelf();
    }

    internal bool ShelfEscape()
    {
        if (!_expanded || !IsShelfPage) return false;
        if (_shelfMenu?.IsOpen == true) { _shelfMenu.IsOpen = false; return true; }
        if (_shelfEdit is not null) { LeaveEdit(); EndTyping(); RenderShelf(); return true; }
        if (_shelfSearching) { CloseSearch(); return true; }
        if (_shelfDetail is not null) { CloseDetail(); return true; }
        return false;
    }
    private void ResetShelf()
    {
        _searchDebounce?.Stop();
        bool ended = _shelfEdit is not null || _shelfDetail is not null || _shelfSearching || _shelfQuery.Length > 0 || _picked.Count > 0;
        if (_shelfEdit is not null || _shelfSearching) EndTyping();
        _shelfEdit = null; _editingNote = false; _editReturn = null; _shelfDetail = null; _shelfSearching = false; _shelfQuery = ""; _picked.Clear();
        if (_searchBox is not null) _searchBox.Text = "";
        _shelfMenu?.SetCurrentValue(ContextMenu.IsOpenProperty, false);
        if (ended && IsShelfPage) _shelfStale = true;
    }

    private void RefocusTyping()
    {
        if (!IsActive) return;
        Control? box = _shelfEdit is not null ? _editBox : _shelfSearching ? _searchBox : null;
        if (box is not null) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => { if (box.IsVisible) { box.Focus(); Keyboard.Focus(box); } });
    }
    private void BeginEdit(Guid id)
    {
        _shelfEdit = id; _editingNote = false; _editReturn = null; _shelfDetail = null;
        _editBox = NewEditBox();
        _editBox.Text = ShelfData.Clips.FirstOrDefault(c => c.Id == id)?.Text ?? "";
        RenderShelf();
        BeginTyping(_editBox);
    }
    private TextBox NewEditBox()
    {
        var box = new TextBox { Style = (Style)FindResource("ShelfTextBox"), AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(8, 6, 8, 6), VerticalContentAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(box, Loc.S("mainwindow_shelfdetail.text"));
        TakeKeyboardOnClick(box);
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { e.Handled = true; CommitText(); } };
        return box;
    }
    private void LeaveEdit()
    {
        _shelfEdit = null; _editingNote = false;
        if (_editReturn is { } back && Find(back.Side, back.Id) is not null) _shelfDetail = back;
        _editReturn = null;
    }

    private void BeginNote(Guid id)
    {
        if (ShelfData.Clips.FirstOrDefault(c => c.Id == id) is not { } clip) return;
        CloseMenu();
        _editReturn = _shelfDetail; _shelfDetail = null;
        _shelfEdit = id; _editingNote = true;
        _editBox = NewNoteBox();
        _editBox.Text = clip.Note;
        RenderShelf();
        BeginTyping(_editBox);
    }
    private TextBox NewNoteBox()
    {
        var box = new TextBox { Style = (Style)FindResource("ShelfTextBox"), AcceptsReturn = false, TextWrapping = TextWrapping.NoWrap, MaxLength = Shelf.MaxNote,
            Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, Loc.S("mainwindow_shelfdetail.note"));
        TakeKeyboardOnClick(box);
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; CommitNote(); } };
        return box;
    }
    private FrameworkElement NoteEditor(ShelfLayout layout)
    {
        var box = _editBox ??= NewNoteBox();
        (box.Parent as Panel)?.Children.Remove(box);
        box.FontSize = layout.Body; box.Height = layout.Row + 6;
        var panel = new StackPanel();
        var clip = ShelfData.Clips.FirstOrDefault(c => c.Id == _shelfEdit);
        string what = clip is null ? "" : clip.Kind == ClipKind.Image ? Loc.S("common.picture") + $"  {clip.PixelWidth}×{clip.PixelHeight}" : Shelf.FirstLine(clip.Text).First;
        panel.Children.Add(Label(Loc.S("mainwindow_shelfdetail.note_2") + Shelf.Shown(what, layout.ClipColumn, layout.Aux), layout.Aux, Look.Tertiary, HorizontalAlignment.Left));
        box.Margin = new Thickness(0, 6, 0, 0);
        panel.Children.Add(box);
        var bar = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        bar.ColumnDefinitions.Add(new ColumnDefinition()); bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.Children.Add(Label(Loc.S("mainwindow_shelfdetail.enter_saves_esc_cancels_empty_removes"), layout.Aux, Look.Tertiary, HorizontalAlignment.Left));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var cancel = PillButton(Loc.S("common.cancel"), false, () => { LeaveEdit(); EndTyping(); RenderShelf(); });
        var save = PillButton(Loc.S("common.save"), true, CommitNote); save.Margin = new Thickness(6, 0, 0, 0);
        buttons.Children.Add(cancel); buttons.Children.Add(save);
        Grid.SetColumn(buttons, 1); bar.Children.Add(buttons);
        panel.Children.Add(bar);
        return panel;
    }
    private void CommitNote()
    {
        if (_shelfEdit is not { } id || !_editingNote || _editBox is null) return;
        string note = Shelf.CleanNote(_editBox.Text);
        _editCommitting = true;
        LeaveEdit();
        if (ShelfData.Clips.FirstOrDefault(c => c.Id == id) is { } clip) clip.Note = note;
        EndTyping();
        _editCommitting = false;
        _app.Shelf.Edited();
        RenderShelf();
    }

    private FrameworkElement TextEditor(ShelfLayout layout)
    {
        if (_editingNote) return NoteEditor(layout);
        var box = _editBox ??= NewEditBox();
        (box.Parent as Panel)?.Children.Remove(box);
        box.FontSize = layout.Body;
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 0) };
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(box);
        var bar = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        bar.ColumnDefinitions.Add(new ColumnDefinition()); bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.Children.Add(Label(Loc.S("mainwindow_shelfdetail.edit_ctrl_enter_saves_esc_cancels"), layout.Aux, Look.Tertiary, HorizontalAlignment.Left));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var cancel = PillButton(Loc.S("common.cancel"), false, () => { _shelfEdit = null; EndTyping(); RenderShelf(); });
        var save = PillButton(Loc.S("common.save"), true, CommitText); save.Margin = new Thickness(6, 0, 0, 0);
        buttons.Children.Add(cancel); buttons.Children.Add(save);
        Grid.SetColumn(buttons, 1); bar.Children.Add(buttons);
        Grid.SetRow(bar, 1); grid.Children.Add(bar);
        return grid;
    }
    private void CommitText()
    {
        if (_shelfEdit is not { } id || _editBox is null) return;
        string text = _editBox.Text;
        _editCommitting = true;
        _shelfEdit = null;
        if (text.Trim().Length > 0 && ShelfData.Clips.FirstOrDefault(c => c.Id == id) is { } clip) { clip.Text = text; clip.Kind = Shelf.Classify(text); _app.Shelf.DropRich(clip.Id); }
        EndTyping();
        _editCommitting = false;
        _app.Shelf.Edited();
        RenderShelf();
    }

    private List<Guid> DetailList(ShelfSide side) => side == ShelfSide.Clipboard ? VisibleClips().Select(c => c.Id).ToList() : VisibleFiles().Select(f => f.Id).ToList();
    private void OpenDetail(ShelfSide side, Guid id) { CloseMenu(); _shelfDetail = (side, id); RenderShelf(); }
    private void CloseDetail() { _shelfDetail = null; RenderShelf(); }
    private void StepDetail(int step)
    {
        if (_shelfDetail is not { } detail) return;
        var list = DetailList(detail.Side);
        int at = list.IndexOf(detail.Id) + step;
        if (at < 0 || at >= list.Count) return;
        _shelfDetail = (detail.Side, list[at]); RenderShelf();
    }
    private string DetailKind(ShelfSide side, Guid id)
    {
        if (side == ShelfSide.Files) return Loc.S("mainwindow_shelfdetail.file_details");
        return (Find(side, id) as ClipEntry)?.Kind switch
        {
            ClipKind.Link => Loc.S("common.link"), ClipKind.Image => Loc.S("common.picture"), ClipKind.Code => Loc.S("common.code"), ClipKind.Color => Loc.S("common.color"), _ => Loc.S("mainwindow_shelfdetail.text_2")
        };
    }

    private FrameworkElement DetailView(ShelfSide side, Guid id, double width, ShelfLayout layout)
    {
        bool wide = ShelfLayout.DetailSide(ContentCanvas.Width);
        var grid = new Grid();
        var entry = Find(side, id)!;
        FrameworkElement content = side == ShelfSide.Clipboard ? ClipDetail((ClipEntry)entry, layout) : FileDetail((TransferFile)entry, layout);
        var facts = side == ShelfSide.Clipboard ? ClipFacts((ClipEntry)entry) : FileFacts((TransferFile)entry);
        var actions = side == ShelfSide.Clipboard ? ClipActions((ClipEntry)entry) : FileActions((TransferFile)entry);
        if (wide)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(layout.Gap) });
            actions.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(200, Math.Ceiling(actions.DesiredSize.Width) + 2)) });
            grid.Children.Add(content);
            var divider = new Border { Width = 1, Background = UI.Brush(Look.Hairline), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
            Grid.SetColumn(divider, 1); grid.Children.Add(divider);
            var info = new DockPanel { LastChildFill = false };
            actions.Margin = new Thickness(0, 8, 0, 0);
            DockPanel.SetDock(actions, System.Windows.Controls.Dock.Bottom); info.Children.Add(actions);
            var list = new StackPanel();
            foreach (var (label, value, change) in facts)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, layout.Tier == ShelfTier.Compact ? 2 : 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) }); row.ColumnDefinitions.Add(new ColumnDefinition());
                row.Children.Add(Label(label, layout.Aux, Look.Tertiary, HorizontalAlignment.Left));
                FrameworkElement shown = Label(value, layout.Aux, Look.Secondary, HorizontalAlignment.Left);
                if (change is not null) shown = LinkText(value, layout.Aux, change);
                Grid.SetColumn(shown, 1); row.Children.Add(shown);
                list.Children.Add(row);
            }
            DockPanel.SetDock(list, System.Windows.Controls.Dock.Top); info.Children.Add(list);
            Grid.SetColumn(info, 2); grid.Children.Add(info);
            return grid;
        }
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(content);
        var bottom = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        bottom.ColumnDefinitions.Add(new ColumnDefinition()); bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var line = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        bool first = true;
        foreach (var (_, value, change) in facts)
        {
            if (value.Length == 0) continue;
            if (!first) line.Children.Add(Label("  ·  ", layout.Aux, Look.Tertiary, HorizontalAlignment.Left));
            line.Children.Add(change is not null ? LinkText(value, layout.Aux, change) : Label(value, layout.Aux, Look.Tertiary, HorizontalAlignment.Left));
            first = false;
        }
        bottom.Children.Add(line);
        Grid.SetColumn(actions, 1); bottom.Children.Add(actions);
        Grid.SetRow(bottom, 1); grid.Children.Add(bottom);
        return grid;
    }
    private FrameworkElement LinkText(string text, double size, Action<FrameworkElement> click)
    {
        var label = Label(text, size, Look.Secondary, HorizontalAlignment.Left);
        var chevron = SettingsWindow.Chevron();
        chevron.FontSize = size; chevron.Foreground = UI.Brush(Look.Secondary);
        chevron.Margin = new Thickness(4, SettingsWindow.ChevronDrop.Top, 0, SettingsWindow.ChevronDrop.Bottom);
        var link = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        link.Children.Add(label); link.Children.Add(chevron);
        void Paint(string color) { label.Foreground = UI.Brush(color); chevron.Foreground = UI.Brush(color); }
        link.MouseEnter += (_, _) => Paint(Look.Primary);
        link.MouseLeave += (_, _) => Paint(Look.Secondary);
        link.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(link); };
        return link;
    }
    private TextBox ReadOnlyText(string text, double size, FontFamily font) => new()
    {
        Text = text, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = UI.Brush(Look.Primary), CaretBrush = Brushes.Transparent,
        FontFamily = font, FontSize = size, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(0), SelectionBrush = UI.Brush(Look.Accent), FocusVisualStyle = null,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
    private FrameworkElement ClipDetail(ClipEntry clip, ShelfLayout layout)
    {
        double size = layout.DetailBody;
        switch (clip.Kind)
        {
            case ClipKind.Image:
            {
                var image = new Image { Source = _app.Shelf.CachedThumb(clip.Id), Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                CancellationTokenSource? reading = null;
                async void LoadPicture(object sender, DependencyPropertyChangedEventArgs args)
                {
                    if (!image.IsVisible) { reading?.Cancel(); return; }
                    using var request = new CancellationTokenSource();
                    reading = request;
                    try
                    {
                        var picture = await _app.Shelf.ReadDetailPicture(clip.Id, request.Token);
                        if (!request.IsCancellationRequested)
                        {
                            image.IsVisibleChanged -= LoadPicture;
                            image.StretchDirection = StretchDirection.DownOnly;
                            image.Source = picture;
                        }
                    }
                    catch (OperationCanceledException) when (request.IsCancellationRequested) { }
                    finally { if (ReferenceEquals(reading, request)) reading = null; }
                }
                image.IsVisibleChanged += LoadPicture;
                return new Border { Child = image, Margin = new Thickness(0, 2, 0, 2) };
            }
            case ClipKind.Color when Shelf.TryColor(clip.Text, out var c):
            {
                var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                double swatch = Math.Min(96, Math.Max(48, ContentCanvas.Height - _header.Row - 60));
                panel.Children.Add(new Border { Width = swatch, Height = swatch, CornerRadius = new CornerRadius(Look.Corner(10)), Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)),
                    BorderBrush = UI.Brush(Look.Hairline), BorderThickness = new Thickness(1) });
                var forms = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                var (hex, rgb, hsl) = Shelf.ColorForms(c);
                foreach (var (name, value) in new[] { ("HEX", hex), ("RGB", rgb), ("HSL", hsl) })
                {
                    bool copyOnly = Settings.ClipboardClickCopyOnly;
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2), Cursor = Cursors.Hand, Background = Brushes.Transparent,
                        ToolTip = copyOnly ? Loc.S("mainwindow_shelfdetail.click_to_copy_this_form") : Loc.S("mainwindow_shelfdetail.click_to_paste_this_form") };
                    row.Children.Add(new BrowserLabel { Text = name, Width = 40, FontFamily = UI.PanelFont, FontSize = layout.Aux, Foreground = UI.Brush(Look.Tertiary), VerticalAlignment = VerticalAlignment.Center });
                    var text = new BrowserLabel { Text = value, FontFamily = MonoAsciiFont, FontSize = size - 1, Foreground = UI.Brush(Look.Primary), VerticalAlignment = VerticalAlignment.Center };
                    row.Children.Add(text);
                    row.MouseEnter += (_, _) => text.Foreground = UI.Brush(Look.Accent);
                    row.MouseLeave += (_, _) => text.Foreground = UI.Brush(Look.Primary);
                    row.MouseLeftButtonUp += (_, e) =>
                    {
                        e.Handled = true;
                        if (!copyOnly) _app.Shelf.Paste(ShelfService.TextData(value), result => text.Text = value + "  " + PasteWord(result));
                        else text.Text = value + "  " + (_app.Shelf.Put(ShelfService.TextData(value)) ? Loc.S("common.copied") : ClipboardBusyWord);
                    };
                    forms.Children.Add(row);
                }
                panel.Children.Add(forms);
                return panel;
            }
            case ClipKind.Link:
            {
                var (host, _) = Shelf.SplitLink(clip.Text);
                var panel = new StackPanel();
                panel.Children.Add(Label(host, size + 2, Look.Primary, HorizontalAlignment.Left));
                var url = ReadOnlyText(clip.Text.Trim(), size - 1, UI.PanelFont); url.Foreground = UI.Brush(Look.Secondary); url.Margin = new Thickness(0, 6, 0, 10);
                panel.Children.Add(url);
                var open = PillButton(Loc.S("mainwindow_shelfdetail.open_in_browser"), false, () => { if (Shelf.IsLink(clip.Text.Trim())) OpenFile(clip.Text.Trim()); });
                open.HorizontalAlignment = HorizontalAlignment.Left; panel.Children.Add(open);
                return PassWheel(new ScrollViewer { Content = panel, Focusable = false });
            }
            case ClipKind.Code:
            {
                var lines = clip.Text.Replace("\r\n", "\n").Split('\n');
                var font = MonoFont;
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new ColumnDefinition());
                var numbers = new BrowserLabel { Text = string.Join("\n", Enumerable.Range(1, lines.Length)), FontFamily = font, FontSize = size - 1.5, Foreground = UI.Brush(Look.Tertiary),
                    TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 12, 0) };
                var code = ReadOnlyText(string.Join("\n", lines), size - 1.5, font); code.TextWrapping = TextWrapping.NoWrap;
                Grid.SetColumn(code, 1); grid.Children.Add(numbers); grid.Children.Add(code);
                return PassWheel(new ScrollViewer { Content = grid, Focusable = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto });
            }
            default:
                return PassWheel(new ScrollViewer { Content = ReadOnlyText(clip.Text, size, UI.PanelFont), Focusable = false });
        }
    }
    private FrameworkElement FileDetail(TransferFile file, ShelfLayout layout)
    {
        bool exists = ShelfFiles.Exists(file.Path);
        var grid = new Grid { VerticalAlignment = VerticalAlignment.Top };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new ColumnDefinition());
        double icon = layout.Tier == ShelfTier.Compact ? 32 : 48;
        int pixels = (int)Math.Ceiling(icon * VisualTreeHelper.GetDpi(this).DpiScaleX * Math.Max(1, _scale));
        var source = (exists ? ShelfFiles.Large(file.Path, pixels) : null) ?? ShelfFiles.Icon(file.Path);
        var image = new Image { Source = source, Width = icon, Height = icon, VerticalAlignment = VerticalAlignment.Top, Opacity = exists ? 1 : .45, Margin = new Thickness(0, 2, 14, 0) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        grid.Children.Add(image);
        var text = new StackPanel();
        var name = ReadOnlyText(file.Name, layout.DetailBody + 1, UI.PanelFont); name.FontWeight = FontWeights.SemiBold; name.Opacity = exists ? 1 : .55;
        text.Children.Add(name);
        string type = ShelfFiles.TypeName(file.Path);
        text.Children.Add(Label(exists ? type : Loc.S("mainwindow_shelfdetail.the_original_is_gone_moved_or"), layout.Aux, exists ? Look.Secondary : "#E5C890", HorizontalAlignment.Left, top: 4));
        var folder = ReadOnlyText(System.IO.Path.GetDirectoryName(file.Path) ?? "", layout.Aux, UI.PanelFont); folder.Foreground = UI.Brush(Look.Tertiary); folder.Margin = new Thickness(0, 4, 0, 0);
        text.Children.Add(folder);
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        return PassWheel(new ScrollViewer { Content = grid, Focusable = false });
    }

    private List<(string Label, string Value, Action<FrameworkElement>? Change)> ClipFacts(ClipEntry clip)
    {
        var facts = new List<(string, string, Action<FrameworkElement>?)>();
        facts.Add((Loc.S("common.source"), clip.Manual ? Loc.S("common.phrase") : clip.Source.Length > 0 ? clip.Source : Loc.S("mainwindow_shelfdetail.unknown"), null));
        facts.Add((Loc.S("mainwindow_shelfdetail.time"), clip.Copied.ToLocalTime().ToString(Loc.S("mainwindow_shelfdetail.mmm_d_hh_mm"), CultureInfo.CurrentCulture), null));
        facts.Add(clip.Kind == ClipKind.Image ? (Loc.S("mainwindow_shelfdetail.size_2"), $"{clip.PixelWidth} × {clip.PixelHeight}", null)
            : (Loc.S("mainwindow_shelfdetail.length"), Loc.S("mainwindow_shelfdetail.chars_lines", clip.Text.Length, Shelf.LineCount(clip.Text)), null));
        facts.Add((Loc.S("mainwindow_shelfdetail.category"), CategoryNames(ShelfSide.Clipboard, clip.Categories), target => OpenMenu(CategoryChoices(ShelfSide.Clipboard, [clip.Id]), target)));
        string note = clip.Note.Length == 0 ? Loc.S("mainwindow_shelfdetail.add_note") : clip.Note.Length > NoteFact ? Shelf.Cut(clip.Note, NoteFact).TrimEnd() + "…" : clip.Note;
        facts.Add((Loc.S("mainwindow_shelfdetail.note"), note, _ => BeginNote(clip.Id)));
        return facts;
    }
    private List<(string Label, string Value, Action<FrameworkElement>? Change)> FileFacts(TransferFile file)
    {
        bool exists = ShelfFiles.Exists(file.Path);
        string size = !exists ? Loc.S("common.missing") : ShelfFiles.IsFolder(file.Path) ? FolderFacts(file.Path) : ShelfFiles.FileSize(file.Path) is { } bytes ? Shelf.Size(bytes) : "";
        var facts = new List<(string, string, Action<FrameworkElement>?)> { (Loc.S("mainwindow_shelfdetail.size"), size, null) };
        if (exists && ShelfFiles.Modified(file.Path) is { } modified) facts.Add((Loc.S("mainwindow_shelfdetail.modified"), modified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), null));
        facts.Add((Loc.S("mainwindow_shelfdetail.added"), Shelf.When(file.Added, DateTimeOffset.Now), null));
        facts.Add((Loc.S("mainwindow_shelfdetail.category"), CategoryNames(ShelfSide.Files, file.Categories), target => OpenMenu(CategoryChoices(ShelfSide.Files, [file.Id]), target)));
        return facts;
    }
    private const int NoteFact = 16;
    private string CategoryNames(ShelfSide side, List<Guid> ids) => ShelfData.Categories(side).Where(c => ids.Contains(c.Id)).Select(Shelf.CategoryName).ToList() is { Count: > 0 } names
        ? string.Join(Loc.S("common.text_4"), names) : Loc.S("common.none");

    private StackPanel ClipActions(ClipEntry clip)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
        panel.Children.Add(PillButton(Loc.S("mainwindow_shelfdetail.paste"), true, () => PasteClip(clip)));
        if (clip.Kind != ClipKind.Image)
        {
            var plain = PillButton(Loc.S("mainwindow_shelfdetail.paste_as_plain_text"), false, () => PasteClip(clip, plain: true)); plain.Margin = new Thickness(6, 0, 0, 0);
            panel.Children.Add(plain);
        }
        Button more = null!;
        more = PillButton("⋯", false, () =>
        {
            var menu = NewMenu();
            menu.Items.Add(Item(Loc.S("mainwindow_shelfdetail.copy_only"), () => CopyClip(clip), MenuIcons.Copy));
            if (clip.Kind != ClipKind.Image) menu.Items.Add(Item(Loc.S("mainwindow_shelfdetail.edit"), () => BeginEdit(clip.Id), MenuIcons.Edit));
            menu.Items.Add(NoteItem(clip));
            AddFiling(menu, clip);
            menu.Items.Add(Separator());
            menu.Items.Add(Item(Loc.S("common.delete"), () => DeleteClips([clip]), MenuIcons.Delete, danger: true));
            OpenMenu(menu, more);
        });
        more.Margin = new Thickness(6, 0, 0, 0);
        panel.Children.Add(more);
        return panel;
    }
    private StackPanel FileActions(TransferFile file)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
        if (!ShelfFiles.Exists(file.Path)) { panel.Children.Add(PillButton(Loc.S("common.remove"), false, () => RemoveFiles([file]))); return panel; }
        panel.Children.Add(PillButton(Loc.S("common.open"), true, () => OpenFile(file.Path)));
        var show = PillButton(Loc.S("common.show_in_folder"), false, () => ShowInFolder(file.Path)); show.Margin = new Thickness(6, 0, 0, 0);
        panel.Children.Add(show);
        if (FileShareTargets([file]).Count > 0)
        {
            Button share = null!;
            share = PillButton(Loc.S("mainwindow_shelfdetail.share"), false, () => ShowShareChoices(file, share)); share.Margin = new Thickness(6, 0, 0, 0);
            panel.Children.Add(share);
        }
        Button more = null!;
        more = PillButton("⋯", false, () =>
        {
            var menu = NewMenu();
            menu.Items.Add(Item(Loc.S("mainwindow_shelfdetail.paste"), () => PasteFiles([file]), MenuIcons.Paste));
            menu.Items.Add(Item(Loc.S("mainwindow_shelfdetail.copy_path"), () => CopyPath(file), MenuIcons.FilePath));
            if (FilingMenu(ShelfSide.Files, [file.Id]) is { } filing) { menu.Items.Add(Separator()); menu.Items.Add(filing); }
            menu.Items.Add(Separator());
            AddRemoval(menu, [file]);
            OpenMenu(menu, more);
        });
        more.Margin = new Thickness(6, 0, 0, 0);
        panel.Children.Add(more);
        return panel;
    }

    private static List<TransferFile> Shareable(IEnumerable<TransferFile> files) =>
        files.Where(file => ShelfFiles.Exists(file.Path) && !ShelfFiles.IsFolder(file.Path)
            && !string.Equals(System.IO.Path.GetExtension(file.Path), ".lnk", StringComparison.OrdinalIgnoreCase)).ToList();
    private void ShareFiles(IReadOnlyList<TransferFile> files)
    {
        string title = files.Count == 1 ? files[0].Name : Loc.S("mainwindow_shelfdetail.files", files.Count);
        ShareSheet.Show(MonitorHandle, CapsuleScreenRect(), files.Select(file => file.Path).ToList(), title,
            opened: () => SetExpanded(false),
            failed: () => ShowShelfNotice(Loc.S("mainwindow_shelfdetail.could_not_open_the_windows_share")));
    }
    private Rect? CapsuleScreenRect()
    {
        if (!(_pixelsPerDip > 0) || !(Collapsed.Surface.Width > 0) || !(Collapsed.Surface.Height > 0)) return null;
        var r = _frame.ToScreen(Collapsed.Surface);
        return new Rect((MonitorBoundsDip.X + r.X) * _pixelsPerDip, (MonitorBoundsDip.Y + r.Y) * _pixelsPerDip, r.Width * _pixelsPerDip, r.Height * _pixelsPerDip);
    }

    private void DeleteClips(IReadOnlyList<ClipEntry> clips)
    {
        if (_shelfDetail is { Side: ShelfSide.Clipboard } detail && clips.Any(c => c.Id == detail.Id)) _shelfDetail = null;
        foreach (var clip in clips) _picked.Remove(clip.Id);
        _app.Shelf.Remove(clips);
    }
    private void RemoveFiles(IReadOnlyList<TransferFile> files)
    {
        if (_shelfDetail is { Side: ShelfSide.Files } detail && files.Any(f => f.Id == detail.Id)) _shelfDetail = null;
        foreach (var file in files) _picked.Remove(file.Id);
        _app.Shelf.RemoveFiles(files);
    }
    private void AddRemoval(ContextMenu menu, IReadOnlyList<TransferFile> files)
    {
        bool many = files.Count > 1;
        menu.Items.Add(Item(many ? Loc.S("mainwindow_shelfdetail.remove_files", files.Count) : Loc.S("common.remove"), () => RemoveFiles(files), MenuIcons.Remove));
        menu.Items.Add(Item(many ? Loc.S("mainwindow_shelfdetail.delete_original_files", files.Count) : Loc.S("mainwindow_shelfdetail.delete_the_original"), () => DeleteOriginals(files), MenuIcons.Delete, danger: true));
    }
    private void DeleteOriginals(IReadOnlyList<TransferFile> files)
    {
        var gone = new List<TransferFile>();
        foreach (var file in files)
        {
            if (ShelfFiles.Exists(file.Path) && !Native.RecycleBin.Send(file.Path)) { Flash(file.Id, Loc.S("mainwindow_shelfdetail.not_deleted")); continue; }
            ShelfFiles.Forget(file.Path); gone.Add(file);
        }
        if (gone.Count > 0) RemoveFiles(gone);
    }
    private void CopyPath(TransferFile file) => Flash(file.Id, _app.Shelf.Put(ShelfService.TextData(file.Path)) ? Loc.S("mainwindow_shelfdetail.path_copied") : ClipboardBusyWord);

    private ContextMenu ClipMenu(ClipEntry clip)
    {
        if (_picked.Contains(clip.Id) && ShelfData.Clips.Where(c => _picked.Contains(c.Id)).ToList() is { Count: > 1 } chosen) return ClipsMenu(chosen);
        var menu = NewMenu();
        bool textual = clip.Kind != ClipKind.Image;
        menu.Items.Add(Item(Loc.S("mainwindow_shelfdetail.paste"), () => PasteClip(clip), MenuIcons.Paste));
        if (textual) menu.Items.Add(Item(Loc.S("mainwindow_shelfdetail.paste_as_plain_text"), () => PasteClip(clip, plain: true), MenuIcons.PlainText));
        menu.Items.Add(Item(Loc.S("mainwindow_shelfdetail.copy_only"), () => CopyClip(clip), MenuIcons.Copy));
        menu.Items.Add(Separator());
        menu.Items.Add(Item(Loc.S("common.details"), () => OpenDetail(ShelfSide.Clipboard, clip.Id), MenuIcons.Details));
        if (textual) menu.Items.Add(Item(Loc.S("mainwindow_shelfdetail.edit"), () => BeginEdit(clip.Id), MenuIcons.Edit));
        menu.Items.Add(NoteItem(clip));
        AddFiling(menu, clip);
        menu.Items.Add(Separator());
        menu.Items.Add(Item(Loc.S("common.delete"), () => DeleteClips([clip]), MenuIcons.Delete, danger: true));
        return menu;
    }
    private MenuItem NoteItem(ClipEntry clip) => Item(clip.Note.Length > 0 ? Loc.S("mainwindow_shelfdetail.edit_note") : Loc.S("mainwindow_shelfdetail.add_note_2"), () => BeginNote(clip.Id), NoteData);
    private void AddFiling(ContextMenu menu, ClipEntry clip)
    {
        menu.Items.Add(Separator());
        bool favorite = clip.Categories.Contains(ShelfData.Favorites);
        menu.Items.Add(Item(favorite ? Loc.S("common.remove_from_favorites") : Loc.S("common.add_to_favorites"),
            () => SetCategory(ShelfSide.Clipboard, [clip.Id], ShelfData.Favorites, add: !favorite), StarData));
        if (FilingMenu(ShelfSide.Clipboard, [clip.Id]) is { } filing) menu.Items.Add(filing);
    }
    private MenuItem? FilingMenu(ShelfSide side, IReadOnlyList<Guid> ids)
    {
        var own = ShelfData.OwnCategories(side).ToList();
        if (own.Count == 0) return null;
        var lists = CategoriesOf(side, ids);
        bool All(Guid id) => lists.Count > 0 && lists.All(list => list.Contains(id));
        bool inOwn = own.Any(category => All(category.Id));
        var items = own.Select(category => (object)Item(category.Name, () => SetCategory(side, ids, category.Id, add: !All(category.Id)),
            check: inOwn ? All(category.Id) : null, dot: category.Color)).ToList();
        return Submenu(Loc.S("mainwindow_shelfdetail.add_to_category"), MenuIcons.Category, items);
    }
    private ContextMenu FileMenu(TransferFile file)
    {
        var menu = NewMenu();
        if (!ShelfFiles.Exists(file.Path))
        {
            menu.Items.Add(Item(Loc.S("common.details"), () => OpenDetail(ShelfSide.Files, file.Id), MenuIcons.Details));
            if (FilingMenu(ShelfSide.Files, [file.Id]) is { } lost) menu.Items.Add(lost);
            menu.Items.Add(Separator());
            menu.Items.Add(Item(Loc.S("common.remove"), () => RemoveFiles([file]), MenuIcons.Remove));
            return menu;
        }
        var files = _picked.Contains(file.Id) && _picked.Count > 1 ? ShelfData.Files.Where(f => _picked.Contains(f.Id)).ToList() : [file];
        bool many = files.Count > 1;
        menu.Items.Add(Item(many ? Loc.S("mainwindow_shelfdetail.paste_files", files.Count) : Loc.S("mainwindow_shelfdetail.paste"),
            () => PasteFiles(files), MenuIcons.Paste));
        AddShareMenu(menu, files);
        if (!many)
        {
            menu.Items.Add(Item(Loc.S("common.open"), () => OpenFile(file.Path), MenuIcons.Open));
            menu.Items.Add(Item(Loc.S("common.show_in_folder"), () => ShowInFolder(file.Path), MenuIcons.Folder));
            menu.Items.Add(Item(Loc.S("mainwindow_shelfdetail.copy_path"), () => CopyPath(file), MenuIcons.FilePath));
            menu.Items.Add(Separator());
            menu.Items.Add(Item(Loc.S("common.details"), () => OpenDetail(ShelfSide.Files, file.Id), MenuIcons.Details));
        }
        if (FilingMenu(ShelfSide.Files, files.Select(f => f.Id).ToList()) is { } filing) { if (many) menu.Items.Add(Separator()); menu.Items.Add(filing); }
        menu.Items.Add(Separator());
        AddRemoval(menu, files);
        return menu;
    }
    private ContextMenu CategoryChoices(ShelfSide side, IReadOnlyList<Guid> ids)
    {
        var menu = NewMenu();
        var lists = CategoriesOf(side, ids);
        bool In(Guid id) => lists.Count > 0 && lists.All(list => list.Contains(id));
        menu.Items.Add(Item(Loc.S("common.none"), () => { foreach (var list in lists) list.Clear(); _app.Shelf.Edited(); }, check: lists.All(list => list.Count == 0)));
        foreach (var category in ShelfData.Categories(side))
            menu.Items.Add(category.Id == ShelfData.Favorites
                ? Item(Shelf.CategoryName(category), () => SetCategory(side, ids, category.Id, add: !In(category.Id)), check: In(category.Id), star: true)
                : Item(category.Name, () => SetCategory(side, ids, category.Id, add: !In(category.Id)), check: In(category.Id), dot: category.Color));
        return menu;
    }
    private ContextMenu CategoryListMenu(ShelfSide side, bool all = false)
    {
        var menu = NewMenu();
        var selected = side == ShelfSide.Clipboard ? _clipTab : _fileTab;
        string Number(Guid id) => (side == ShelfSide.Clipboard ? ShelfData.Clips.Count(c => c.Categories.Contains(id)) : ShelfData.Files.Count(f => f.Categories.Contains(id))).ToString(CultureInfo.InvariantCulture);
        void Choose(Guid? id) => ChooseShelfTab(side, id);
        var own = ShelfData.OwnCategories(side).ToList();
        bool chosen = all || own.Any(category => category.Id == selected);
        if (all) menu.Items.Add(Item(Loc.S("common.all"), () => Choose(null), check: selected is null));
        foreach (var category in own)
            menu.Items.Add(Item(category.Name, () => Choose(category.Id), hint: Number(category.Id), check: chosen ? selected == category.Id : null, dot: category.Color));
        return menu;
    }
}
