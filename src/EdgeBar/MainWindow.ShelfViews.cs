using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using EdgeBar.Core;
using EdgeBar.Native;
using Path = System.Windows.Shapes.Path;

namespace EdgeBar;

public partial class MainWindow
{
    private void ForgetRow(Guid id, FrameworkElement row)
    {
        if (_shelfRows.TryGetValue(id, out var kept) && (kept.Row == row || kept.Row.Parent == row)) _shelfRows.Remove(id);
        if (_rowRules.TryGetValue(id, out var rule) && row.IsAncestorOf(rule)) _rowRules.Remove(id);
        if (_shelfTimes.TryGetValue(id, out var time) && (time.Anchor == row || row.IsAncestorOf(time.Anchor))) _shelfTimes.Remove(id);
    }

    private sealed record ShelfTime(DateTimeOffset Copied, bool Exact, string Shown, FrameworkElement Anchor, TextBlock? Label);
    private readonly Dictionary<Guid, ShelfTime> _shelfTimes = [];

    private void TrackTime(ClipEntry clip, bool exact, FrameworkElement anchor, TextBlock? label)
    {
        if (clip.Manual) { _shelfTimes.Remove(clip.Id); return; }
        _shelfTimes[clip.Id] = new ShelfTime(clip.Copied, exact, ShelfWhen(clip.Copied, exact, DateTimeOffset.Now), anchor, label);
    }

    private static string ShelfWhen(DateTimeOffset copied, bool exact, DateTimeOffset now) => exact ? Shelf.WhenExact(copied, now) : Shelf.When(copied, now);

    private readonly Dictionary<Guid, (string Path, ShelfFiles.PathFacts Facts)> _shelfFacts = [];
    private void KeepFacts(TransferFile file) => _shelfFacts[file.Id] = (file.Path, ShelfFiles.Facts(file.Path));

    private int _shelfFileCheckGen;

    private bool ShelfRowsCurrent(bool files)
    {
        if (files && _shelfFacts.Count > 0)
        {
            var checks = new List<(Guid Id, string Path, ShelfFiles.PathFacts Facts)>();
            foreach (var (id, (path, facts)) in _shelfFacts.ToList())
            {
                if (!_shelfRows.ContainsKey(id)) { _shelfFacts.Remove(id); continue; }
                checks.Add((id, path, facts));
            }
            if (checks.Count > 0)
            {
                int gen = ++_shelfFileCheckGen;
                Task.Run(() =>
                {
                    foreach (var (_, path, facts) in checks)
                    {
                        if (Volatile.Read(ref _shelfFileCheckGen) != gen) return;
                        if (ShelfFiles.Facts(path) != facts)
                        {
                            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
                            {
                                if (gen == _shelfFileCheckGen && IsShelfPage && _expanded && !_preview) RenderShelf();
                            });
                            return;
                        }
                    }
                });
            }
        }
        var now = DateTimeOffset.Now;
        foreach (var (id, time) in _shelfTimes.ToList())
        {
            string words = ShelfWhen(time.Copied, time.Exact, now);
            if (words == time.Shown) continue;
            if (time.Label is not { } label) return false;
            if (label.Tag is string) label.Tag = words; else label.Text = words;
            _shelfTimes[id] = time with { Shown = words };
        }
        return true;
    }
    private FrameworkElement ClipList(List<ClipEntry> clips, ShelfLayout layout)
    {
        ShelfRowList list;
        if (layout.ClipView == ClipView.Blocks)
            list = new ShelfRowList(item => BlockRow((ClipEntry[])item, layout), (item, row) => { foreach (var clip in (ClipEntry[])item) ForgetRow(clip.Id, row); })
            { ItemsSource = clips.Chunk(layout.ClipColumns).ToList(), Margin = new Thickness(-8, 0, 0, 0) };
        else
        {
            list = new ShelfRowList(
                (item, at) =>
                {
                    var clip = (ClipEntry)item;
                    if (at < 0 || at >= clips.Count || !ReferenceEquals(clips[at], clip)) at = clips.IndexOf(clip);
                    Guid? prev = at > 0 ? clips[at - 1].Id : null;
                    Guid? next = at >= 0 && at < clips.Count - 1 ? clips[at + 1].Id : null;
                    var row = layout.ClipView == ClipView.Three ? ClipRowThree(clip, layout, prev, next) : ClipRow(clip, layout);
                    row.Margin = new Thickness(0);
                    JoinPicked(row, clip.Id, prev, next);
                    return row;
                },
                (item, row) => ForgetRow(((ClipEntry)item).Id, row))
            { ItemsSource = clips, Margin = new Thickness(-8, 0, 0, 0) };
        }
        _ = new WheelGlide(list.Viewer, WheelStep(layout.ClipView switch { ClipView.Blocks => layout.BlockHeight + layout.BlockGap, ClipView.Three => layout.ThreeRow, _ => layout.Row }));
        Fade(PassWheel(list.Viewer), ShelfSide.Clipboard, _clipOffset);
        return list;
    }
    private FrameworkElement FileList(List<TransferFile> files, ShelfLayout layout)
    {
        var view = layout.FileView;
        int pixels = LargePixels(layout);
        foreach (var file in files.Take(28)) { if (view == FileView.Single) ShelfFiles.Icon(file.Path); else ShelfFiles.Large(file.Path, pixels); }
        if (view == FileView.Row)
        {
            var row = new ShelfRowList(
                item => FileTile((TransferFile)item, layout, layout.TileAcross, across: true),
                (item, tile) => ForgetRow(((TransferFile)item).Id, tile), across: true)
            { ItemsSource = files };
            return AcrossList(row.Viewer, row, layout.TileAcross);
        }
        ShelfRowList list;
        if (view == FileView.Grid)
            list = new ShelfRowList(item => TileRow((TransferFile[])item, layout), (item, row) => { foreach (var file in (TransferFile[])item) ForgetRow(file.Id, row); })
            { ItemsSource = files.Chunk(layout.FileColumns).ToList(), Margin = new Thickness(-8, 0, 0, 0) };
        else
            list = new ShelfRowList(
                (item, at) =>
                {
                    var file = (TransferFile)item;
                    if (view == FileView.Column) { var tile = FileTile(file, layout, layout.FileColumn, across: false); tile.Margin = new Thickness(9, 1, 1, 1); return tile; }
                    if (at < 0 || at >= files.Count || !ReferenceEquals(files[at], file)) at = files.IndexOf(file);
                    Guid? prev = at > 0 ? files[at - 1].Id : null;
                    Guid? next = at >= 0 && at < files.Count - 1 ? files[at + 1].Id : null;
                    var row = view == FileView.Two ? FileRowTwo(file, layout) : FileRow(file, layout);
                    row.Margin = new Thickness(0);
                    JoinPicked(row, file.Id, prev, next);
                    return row;
                },
                (item, row) => ForgetRow(((TransferFile)item).Id, row))
            { ItemsSource = files, Margin = new Thickness(-8, 0, 0, 0) };
        _ = new WheelGlide(list.Viewer, WheelStep(view switch { FileView.Grid or FileView.Column => layout.TileHeight, FileView.Two => layout.TwoRow, _ => layout.Row }));
        Fade(PassWheel(list.Viewer), ShelfSide.Files, _fileOffset);
        return list;
    }

    private static double WheelStep(double entry) => entry >= 56 ? entry : 2 * entry;

    private readonly record struct RowDeed(string Icon, string Note, Action Act, bool Solid = false);
    private List<RowDeed> FileDeeds(TransferFile file, bool exists, int room = 3)
    {
        var deeds = new List<RowDeed>();
        if (exists && room >= 3) deeds.Add(new(MenuIcons.Folder, Loc.S("common.show_in_folder"), () => ShowInFolder(file.Path)));
        deeds.Add(new(BinIcon, Loc.S("mainwindow_shelfviews.remove_from_the_file_transfer"), () => RemoveFiles([file])));
        return deeds;
    }
    private List<RowDeed> ClipDeeds(ClipEntry clip)
    {
        bool favorite = clip.Categories.Contains(ShelfData.Favorites);
        var deeds = new List<RowDeed>
        {
            new(StarData, favorite ? Loc.S("common.remove_from_favorites") : Loc.S("common.add_to_favorites"),
                () => SetCategory(ShelfSide.Clipboard, [clip.Id], ShelfData.Favorites, add: !favorite), favorite)
        };
        if (clip.Kind != ClipKind.Image) deeds.Add(new(MenuIcons.PlainText, Loc.S("mainwindow_shelfdetail.paste_as_plain_text"), () => PasteClip(clip, plain: true)));
        deeds.Add(new(BinIcon, Loc.S("common.delete"), () => DeleteClips([clip])));
        return deeds;
    }
    private StackPanel DeedStrip(IReadOnlyList<RowDeed> deeds, Action detail, double width, double height, double icon = 12)
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var deed in deeds)
        {
            var glyph = MenuGlyph(deed.Icon, Look.Secondary);
            glyph.Margin = new Thickness(0); glyph.HorizontalAlignment = HorizontalAlignment.Center; glyph.LayoutTransform = new ScaleTransform(icon / 16, icon / 16);
            if (deed.Solid) glyph.Fill = glyph.Stroke;
            var button = DeedButton(glyph, width, height, deed.Act);
            HoverTip(button, deed.Note);
            AutomationProperties.SetName(button, deed.Note);
            button.Visibility = Visibility.Collapsed;
            strip.Children.Add(button);
        }
        var chevron = SettingsWindow.Chevron(); chevron.FontSize = icon > 12 ? 11 : 10; chevron.Margin = new Thickness(0); chevron.Foreground = UI.Brush(Look.Secondary);
        chevron.HorizontalAlignment = HorizontalAlignment.Center; chevron.VerticalAlignment = VerticalAlignment.Center;
        chevron.RenderTransformOrigin = new Point(.5, .5); chevron.RenderTransform = new RotateTransform(-90);
        var open = DeedButton(chevron, width, height, detail);
        AutomationProperties.SetName(open, Loc.S("common.details"));
        strip.Children.Add(open);
        return strip;
    }
    private Border DeedButton(FrameworkElement icon, double width, double height, Action act)
    {
        var button = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(Look.Corner(4)), Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = icon };
        void Paint(string color) { if (icon is Shape shape) { shape.Stroke = UI.Brush(color); if (shape.Fill is not null) shape.Fill = shape.Stroke; } else if (icon is TextBlock text) text.Foreground = UI.Brush(color); }
        button.MouseEnter += (_, _) => { button.Background = UI.Brush(Look.Hex("pressed")); Paint(Look.Primary); };
        button.MouseLeave += (_, _) => { button.Background = Brushes.Transparent; Paint(Look.Secondary); };
        button.MouseLeftButtonDown += (_, e) => e.Handled = true;
        button.MouseLeftButtonUp += (_, e) => { e.Handled = true; act(); };
        button.MouseRightButtonUp += (_, e) => e.Handled = true;
        return button;
    }
    private static Grid DeedLine(TextBlock label, StackPanel strip, double height, HorizontalAlignment side)
    {
        var more = new Border { Child = strip, HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Hidden };
        var line = new Grid { Height = height };
        label.HorizontalAlignment = side;
        line.Children.Add(label); line.Children.Add(more);
        line.Tag = new RowEnd(label, more);
        return line;
    }

    private Border FileTile(TransferFile file, ShelfLayout layout, double width, bool across)
    {
        bool exists = ShelfFiles.Exists(file.Path), picked = _picked.Contains(file.Id);
        double line = layout.TileLine, size = layout.TileText;
        var frame = new Border
        {
            Height = layout.TileHeight - 2, Margin = new Thickness(1), CornerRadius = new CornerRadius(Look.Corner(6)), Cursor = Cursors.Hand,
            VerticalAlignment = across ? VerticalAlignment.Center : VerticalAlignment.Top,
            Background = picked ? PickedFill : Brushes.Transparent
        };
        if (across) frame.Width = width - 2;
        var (icon, picture) = LargeIcon(file, layout, exists);
        icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Top; icon.Margin = new Thickness(0, layout.TileTop - 1, 0, 0);

        TextBlock Line() => new BrowserLabel()
        {
            FontFamily = UI.PanelFont, FontSize = size, Foreground = UI.Brush(Look.Primary), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.NoWrap,
            Height = line, LineHeight = line, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Opacity = exists ? 1 : .45
        };
        var first = Line(); var second = Line();
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent };
        names.Children.Add(first); names.Children.Add(second);
        var label = Label(exists ? "" : Loc.S("common.missing"), layout.Aux, exists ? Look.Tertiary : WarnColor, HorizontalAlignment.Center);
        label.TextAlignment = TextAlignment.Center;
        double room = width - 6;
        int count = (int)Math.Clamp(Math.Floor(room / 16), 2, 3);
        double each = Math.Min(layout.Tier == ShelfTier.Compact ? 16 : 18, Math.Floor(room / count));
        var slot = DeedLine(label, DeedStrip(FileDeeds(file, exists, count), () => OpenDetail(ShelfSide.Files, file.Id), each, line), line, HorizontalAlignment.Center);
        var end = (RowEnd)slot.Tag;
        slot.VerticalAlignment = VerticalAlignment.Bottom;
        var text = new Grid { Height = 2 * line, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, layout.TileTop - 1 + layout.TileIcon + layout.TileGap, 2, 0) };
        text.Children.Add(names); text.Children.Add(slot);

        int lines = exists ? 2 : 1; double laid = -1;
        bool cut = false;
        WholeNameTip(names, () => cut ? file.Name : null);
        void Lay()
        {
            if (laid <= 0) return;
            var split = Shelf.TileName(file.Name, laid - 1, lines, value => TextWidth(value, size, FontWeights.Normal));
            first.Inlines.Clear(); second.Inlines.Clear();
            AddHighlighted(first.Inlines, split.Two ? split.First : split.First + split.Extension, Look.Primary);
            if (split.Two) AddHighlighted(second.Inlines, split.Second + split.Extension, Look.Primary);
            second.Visibility = split.Two ? Visibility.Visible : Visibility.Collapsed;
            cut = split.Cut;
        }
        text.SizeChanged += (_, e) => { if (Math.Abs(e.NewSize.Width - laid) > .5) { laid = e.NewSize.Width; Lay(); } };
        end.Narrow = narrow => { int now = narrow || !exists ? 1 : 2; if (now != lines) { lines = now; Lay(); } };
        end.RefreshIcon = () => { var source = LargeSource(file, layout, exists); if (!ReferenceEquals(picture.Source, source)) picture.Source = source; };

        var body = new Grid();
        body.Children.Add(icon); body.Children.Add(new Unsized { Child = text });
        frame.Child = body;
        AutomationProperties.SetName(frame, file.Name);
        _shelfRows[file.Id] = (frame, slot);
        KeepFacts(file);
        AttachFile(frame, slot, file, exists);
        return frame;
    }
    private sealed class Unsized : Decorator
    {
        protected override Size MeasureOverride(Size constraint)
        {
            if (Child is null) return default;
            Child.Measure(constraint);
            return new Size(0, Child.DesiredSize.Height);
        }
    }
    private FrameworkElement TileRow(TransferFile[] files, ShelfLayout layout)
    {
        var row = new UniformGrid { Rows = 1, Columns = layout.FileColumns, Margin = new Thickness(8, 0, 0, 0) };
        double width = layout.FileColumn / Math.Max(1, layout.FileColumns);
        foreach (var file in files) row.Children.Add(FileTile(file, layout, width, across: false));
        return row;
    }
    private ImageSource? LargeSource(TransferFile file, ShelfLayout layout, bool exists) =>
        (exists ? ShelfFiles.Large(file.Path, LargePixels(layout)) : null) ?? ShelfFiles.Icon(file.Path);
    private int LargePixels(ShelfLayout layout) => (int)Math.Ceiling(layout.TileIcon * VisualTreeHelper.GetDpi(this).DpiScaleX * Math.Max(1, _scale));
    private (Grid Box, Image Picture) LargeIcon(TransferFile file, ShelfLayout layout, bool exists)
    {
        var picture = new Image { Source = LargeSource(file, layout, exists), Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = exists ? 1 : .45 };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        return (new Grid { Width = layout.TileIcon, Height = layout.TileIcon, Children = { picture } }, picture);
    }
    private ToolTip? _wholeNameTip;
    private System.Windows.Threading.DispatcherTimer? _wholeNameTimer;
    private (FrameworkElement Owner, Func<string?> Whole)? _wholeNameTarget;
    private void WholeNameTip(FrameworkElement owner, Func<string?> whole)
    {
        owner.MouseEnter += (_, _) =>
        {
            _wholeNameTarget = (owner, whole);
            if (_wholeNameTimer is null)
            {
                _wholeNameTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                _wholeNameTimer.Tick += (_, _) =>
                {
                    _wholeNameTimer!.Stop();
                    if (_wholeNameTarget is not { } target || !target.Owner.IsMouseOver || target.Whole() is not { } name) return;
                    _wholeNameTip ??= new ToolTip { Placement = PlacementMode.Mouse };
                    _wholeNameTip.PlacementTarget = target.Owner;
                    _wholeNameTip.Content = name;
                    _wholeNameTip.IsOpen = true;
                };
            }
            _wholeNameTimer.Stop();
            _wholeNameTimer.Start();
        };
        void Cancel(object? s, RoutedEventArgs e)
        {
            if (_wholeNameTarget is { } target && ReferenceEquals(target.Owner, owner))
            {
                _wholeNameTimer?.Stop();
                _wholeNameTarget = null;
                if (_wholeNameTip is not null) _wholeNameTip.IsOpen = false;
            }
        }
        owner.MouseLeave += Cancel;
        owner.Unloaded += Cancel;
    }
    private void AttachFile(Border frame, Grid aux, TransferFile file, bool exists)
    {
        AttachFileDrag(frame, () => _picked.Contains(file.Id) && _picked.Count > 1 ? ShelfData.Files.Where(f => _picked.Contains(f.Id) && ShelfFiles.Exists(f.Path)).ToList() : exists ? [file] : [], file);
        AttachRow(frame, aux, ShelfSide.Files, file.Id, picked: _picked.Contains(file.Id),
            click: () => ClickFile(file),
            menu: () => FileMenu(file),
            drag: null);
        if (_flash is { } flash && flash.Id == file.Id && flash.Until > Environment.TickCount64) ShowFlash(frame, aux, flash.Text);
    }

    private Border FileRowTwo(TransferFile file, ShelfLayout layout)
    {
        bool exists = ShelfFiles.Exists(file.Path), folder = exists && ShelfFiles.IsFolder(file.Path);
        var frame = RowFrame(layout, layout.TwoRow, _picked.Contains(file.Id));
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(layout.TileIcon + 10) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var (icon, picture) = LargeIcon(file, layout, exists);
        icon.HorizontalAlignment = HorizontalAlignment.Left; icon.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(icon);
        string Facts()
        {
            if (!exists) return Loc.S("common.missing");
            string facts = folder ? FolderFacts(file.Path) : ShelfFiles.FileSize(file.Path) is { } bytes ? Shelf.Size(bytes) : "";
            if (ShelfFiles.Modified(file.Path) is { } modified) facts += (facts.Length > 0 ? " · " : "") + modified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return facts;
        }
        var (stemText, extension) = Shelf.SplitName(file.Name);
        var stem = Label(stemText, layout.Body, Look.Primary, HorizontalAlignment.Left);
        var ext = Label(extension, layout.Body, Look.Primary, HorizontalAlignment.Left);
        ext.ClipToBounds = true;
        if (Searching)
        {
            stem.Inlines.Clear(); AddHighlighted(stem.Inlines, stemText, Look.Primary);
            ext.Inlines.Clear(); AddHighlighted(ext.Inlines, extension, Look.Primary);
        }
        var name = new DockPanel { ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left, Opacity = exists ? 1 : .45 };
        DockPanel.SetDock(ext, System.Windows.Controls.Dock.Right);
        name.Children.Add(ext); name.Children.Add(stem);
        double room = Math.Max(20, layout.FileColumn - layout.TileIcon - 10 - 34);
        if (TextWidth(file.Name, layout.Body, FontWeights.Normal) > room) WholeNameTip(name, () => file.Name);
        var facts = Label(Facts(), layout.Aux, exists ? Look.Tertiary : WarnColor, HorizontalAlignment.Left);
        Typography.SetNumeralAlignment(facts, FontNumeralAlignment.Tabular);
        var aux = AuxSlot("", layout, () => OpenDetail(ShelfSide.Files, file.Id), extras: FileDeeds(file, exists));
        var end = (RowEnd)aux.Tag;
        end.RefreshIcon = () => { var source = LargeSource(file, layout, exists); if (!ReferenceEquals(picture.Source, source)) picture.Source = source; };
        if (folder) end.RefreshFolder = () => facts.Text = Facts();
        var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        lines.Children.Add(name); lines.Children.Add(facts);
        Grid.SetColumn(lines, 1); grid.Children.Add(lines);
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(aux, 2); grid.Children.Add(aux);
        frame.Child = grid;
        AutomationProperties.SetName(frame, file.Name);
        _shelfRows[file.Id] = (frame, aux);
        KeepFacts(file);
        AttachFile(frame, aux, file, exists);
        return frame;
    }

    private ScrollViewer? _acrossViewer;
    private WheelGlide? _acrossGlide;
    private FrameworkElement AcrossList(ScrollViewer viewer, FrameworkElement list, double step)
    {
        _acrossViewer = viewer; _acrossGlide = new WheelGlide(viewer, step, across: true);
        viewer.Tag = ShelfSide.Files;
        var bar = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = UI.Brush(Look.Hex("scrollThumb")), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom, Opacity = 0, IsHitTestVisible = false };
        var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        var rest = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        rest.Tick += (_, _) => { rest.Stop(); bar.BeginAnimation(OpacityProperty, Soft.Enabled ? new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)) : null); if (!Soft.Enabled) bar.Opacity = 0; };
        void Mask()
        {
            bool before = viewer.HorizontalOffset > 1, after = viewer.ScrollableWidth > 1 && viewer.HorizontalOffset < viewer.ScrollableWidth - 1;
            if (!before && !after) { viewer.OpacityMask = null; return; }
            fade.GradientStops.Clear();
            fade.GradientStops.Add(new GradientStop(before ? Colors.Transparent : Colors.Black, 0));
            fade.GradientStops.Add(new GradientStop(Colors.Black, before ? .08 : 0));
            fade.GradientStops.Add(new GradientStop(Colors.Black, after ? .9 : 1));
            fade.GradientStops.Add(new GradientStop(after ? Colors.Transparent : Colors.Black, 1));
            viewer.OpacityMask = fade;
        }
        viewer.ScrollChanged += (_, e) =>
        {
            Mask();
            if (viewer.ScrollableWidth < 1 || viewer.ExtentWidth <= 0 || e.HorizontalChange == 0) return;
            double view = viewer.ViewportWidth;
            bar.Width = Math.Max(24, view * view / viewer.ExtentWidth);
            bar.Margin = new Thickness((view - bar.Width) * viewer.HorizontalOffset / viewer.ScrollableWidth, 0, 0, 0);
            bar.BeginAnimation(OpacityProperty, null); bar.Opacity = 1;
            rest.Stop(); rest.Start();
        };
        double offset = _fileOffset;
        viewer.Loaded += (_, _) => { if (offset > 0) viewer.ScrollToHorizontalOffset(offset); Mask(); };
        viewer.Unloaded += (_, _) => { rest.Stop(); if (_acrossViewer == viewer) { _acrossViewer = null; _acrossGlide = null; } };
        viewer.AddHandler(MouseWheelEvent, new MouseWheelEventHandler((_, e) => { if (viewer.ScrollableWidth < 1) e.Handled = false; }), true);
        var host = new Grid();
        host.Children.Add(list); host.Children.Add(bar);
        return host;
    }
    private long _sideAt;
    private int _sideWay;
    private bool _sideRow;
    private bool ShelfSideWheel(int delta)
    {
        if (delta == 0) return false;
        long now = Environment.TickCount64;
        if (now - _sideAt >= HorizontalSwipe.Quiet.TotalMilliseconds || Math.Sign(delta) != _sideWay)
            _sideRow = _acrossViewer is { IsVisible: true } viewer && _acrossGlide is { } row && IsShelfPage && _expanded && row.Reaches(delta)
                && PresentationSource.FromVisual(viewer) is not null && ScreenBounds(viewer).Contains(WindowsHost.Cursor());
        _sideAt = now; _sideWay = Math.Sign(delta);
        if (!_sideRow) return ShelfWheelSwipe(delta);
        _acrossGlide?.Swipe(delta);
        return true;
    }

    private TextBlock ClipLines(ClipEntry clip, double size, double line, int lines, double width, out int lineCount)
    {
        bool code = clip.Kind == ClipKind.Code, color = clip.Kind == ClipKind.Color;
        lineCount = 1;
        var block = new BrowserLabel
        {
            FontFamily = code || color ? MonoFont : UI.PanelFont, FontSize = code || color ? size - .5 : size, Foreground = UI.Brush(Look.Primary),
            VerticalAlignment = VerticalAlignment.Top, TextWrapping = code ? TextWrapping.NoWrap : TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
            LineHeight = line, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, MaxHeight = lines * line
        };
        if (clip.Kind == ClipKind.Link && !Searching)
        {
            var (host, rest) = Shelf.SplitLink(clip.Text);
            block.Inlines.Add(new Run(Shelf.Shown(host, width, size, lines))); block.Inlines.Add(new Run(Shelf.Shown(rest, width, size, lines)) { Foreground = UI.Brush(Look.Tertiary) });
            return block;
        }
        var kept = ClipPreviewLines(clip.Text, lines, out lineCount);
        string shown = string.Join("\n", kept.Select(text => code ? Shelf.Shown(text.Replace("\t", "  "), width, size) : text.Trim()));
        AddHighlighted(block.Inlines, code ? shown : Shelf.Shown(shown, width, size, lines), Look.Primary);
        return block;
    }
    private static List<string> ClipPreviewLines(string text, int limit, out int count)
    {
        var kept = new List<string>(limit);
        count = 0;
        foreach (var range in text.AsSpan().Split('\n'))
        {
            var line = text.AsSpan(range).TrimEnd();
            if (line.IsEmpty) continue;
            if (++count <= limit) kept.Add(line.ToString());
        }
        return kept;
    }
    private Border ClipThumb(ClipEntry clip, double height, double room)
    {
        double shape = clip.PixelHeight > 0 ? (double)clip.PixelWidth / clip.PixelHeight : 1.6;
        double width = Math.Round(Math.Clamp(height * shape, height * .75, Math.Max(height * .75, Math.Min(room, height * 3.2))));
        var thumb = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(Look.Corner(4)), Background = UI.Brush(Look.Fill), ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        ShowThumb(thumb, clip, width, height);
        return thumb;
    }
    private const string NoteData = "M 9.5,2.5 L 12,5 L 5.5,11.5 H 3 V 9 Z M 8.5,13.5 H 13.5";
    private FrameworkElement? NoteTag(ClipEntry clip, double size, double most, string? color = null)
    {
        if (clip.Note.Length == 0 || !(most > 0)) return null;
        var glyph = MenuGlyph(NoteData, color ?? Look.Tertiary);
        double icon = Math.Round(size);
        glyph.LayoutTransform = new ScaleTransform(icon / 16, icon / 16); glyph.Margin = new Thickness(0, 0, 3, 0);
        var text = Highlighted(Shelf.Shown(clip.Note, most, size), size, color ?? Look.Secondary);
        var tag = new DockPanel { MaxWidth = most, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, ToolTip = clip.Note };
        DockPanel.SetDock(glyph, System.Windows.Controls.Dock.Left);
        tag.Children.Add(glyph); tag.Children.Add(text);
        tag.ToolTipOpening += (_, e) => { if (!UI.IsCut(text)) e.Handled = true; };
        AutomationProperties.SetName(tag, Loc.S("mainwindow_shelfviews.note_2") + clip.Note);
        return tag;
    }
    private static string ClipName(ClipEntry clip, string first)
    {
        string name = clip.Kind == ClipKind.Image ? Loc.S("common.picture") : first;
        return clip.Note.Length > 0 ? name + Loc.S("mainwindow_shelfviews.note") + clip.Note : name;
    }
    private List<ShelfCategory> ClipMarks(ClipEntry clip) => _clipTab is null ? ShelfData.ClipCategories.Where(category => clip.Categories.Contains(category.Id)).ToList() : [];
    private StackPanel? ClipMarkStrip(ClipEntry clip, TextBlock when, Thickness margin)
    {
        var marked = ClipMarks(clip);
        if (marked.Count == 0) return null;
        var shift = new TranslateTransform(0, InkShift(when.FontSize));
        var marks = new StackPanel { Orientation = Orientation.Horizontal, Margin = margin, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent,
            ToolTip = string.Join(Loc.S("common.text_4"), marked.Select(Shelf.CategoryName)), RenderTransform = shift };
        foreach (var category in marked.Take(3))
        {
            FrameworkElement glyph = category.Id == ShelfData.Favorites ? StarGlyph(9, Look.Tertiary, filled: true) : new Ellipse { Width = 6, Height = 6, Fill = UI.Brush(category.Color) };
            glyph.VerticalAlignment = VerticalAlignment.Center;
            if (marks.Children.Count > 0) glyph.Margin = new Thickness(3, 0, 0, 0);
            marks.Children.Add(glyph);
        }
        CentreOnInk(marks, when, shift);
        return marks;
    }
    private static void CentreOnInk(FrameworkElement mark, TextBlock text, TranslateTransform shift, bool ownWords = false)
    {
        void Align()
        {
            if (PresentationSource.FromVisual(mark) is null || PresentationSource.FromVisual(text) is null || mark.ActualHeight <= 0 || !text.IsVisible) return;
            var (inkTop, inkBottom) = InkCentredText.InkSpan(text, ownWords ? text.Text : "0", UI.PixelsPerDip(text));
            double top = text.TranslatePoint(new Point(0, 0), mark).Y + shift.Y;
            double y = top + (inkTop + inkBottom) / 2 - mark.ActualHeight / 2;
            if (Math.Abs(y - shift.Y) > .01) shift.Y = y;
        }
        mark.Loaded += (_, _) => Align();
        mark.SizeChanged += (_, _) => Align();
        text.SizeChanged += (_, _) => Align();
    }
    private readonly Dictionary<Guid, FrameworkElement> _rowRules = [];
    private Border ClipRowThree(ClipEntry clip, ShelfLayout layout, Guid? previous, Guid? next)
    {
        double line = layout.ThreeLine, pad = layout.ThreePad;
        var frame = RowFrame(layout, layout.ThreeRow, _picked.Contains(clip.Id));
        frame.Padding = new Thickness(8, pad, 8, pad);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(layout.ThreeSide) });
        double room = Math.Max(40, layout.ClipColumn - layout.ThreeSide - 10 - 8);
        FrameworkElement content;
        bool noted = clip.Note.Length > 0;
        if (clip.Kind == ClipKind.Image) content = ClipThumb(clip, noted ? Math.Min(layout.ThreeThumb, 2 * line - 2) : layout.ThreeThumb, room);
        else if (clip.Kind == ClipKind.Color && Shelf.TryColor(clip.Text, out var c))
        {
            var swatch = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(Look.Corner(3)), Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)),
                BorderBrush = UI.Brush(Look.Hairline), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, Math.Round((line - 12) / 2), 8, 0) };
            var panel = new DockPanel { VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(swatch, System.Windows.Controls.Dock.Left);
            panel.Children.Add(swatch); panel.Children.Add(ClipLines(clip, layout.Body, line, 1, room, out _));
            content = panel;
        }
        else content = ClipLines(clip, layout.Body, line, noted ? 2 : 3, room, out _);
        if (NoteTag(clip, layout.Aux, room) is { } note)
        {
            var left = new Grid();
            left.RowDefinitions.Add(new RowDefinition()); left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(line) });
            left.Children.Add(content);
            Grid.SetRow(note, 1); left.Children.Add(note);
            content = left;
        }
        grid.Children.Add(content);

        TextBlock Fact(string text)
        {
            var fact = Label(text, layout.Aux, Look.Tertiary, HorizontalAlignment.Right);
            Typography.SetNumeralAlignment(fact, FontNumeralAlignment.Tabular);
            return fact;
        }
        var when = Fact(clip.Manual ? Loc.S("common.phrase") : Shelf.WhenExact(clip.Copied, DateTimeOffset.Now));
        var deeds = ClipDeeds(clip);
        var strip = DeedStrip(deeds, () => OpenDetail(ShelfSide.Clipboard, clip.Id), Math.Min(26, Math.Floor((layout.ThreeSide + 4) / (deeds.Count + 1))), 24, 14);
        strip.Margin = new Thickness(0, 0, -4, 0);
        var more = new Border { Child = strip, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Hidden };
        var side = new StackPanel();
        string holds = clip.Kind == ClipKind.Image ? $"{clip.PixelWidth}×{clip.PixelHeight}" : clip.Kind == ClipKind.Color ? Loc.S("common.color") : Shelf.Count(clip.Text);
        side.Children.Add(new Grid { Height = line, Children = { Fact(holds) } });
        if (!clip.Manual && clip.Source.Length > 0) side.Children.Add(new Grid { Height = line, Children = { Fact(clip.Source) } });
        var first = new DockPanel { Height = line, HorizontalAlignment = HorizontalAlignment.Right };
        var mark = ClipMarkStrip(clip, when, new Thickness(0, 0, 6, 0));
        if (mark is not null) { DockPanel.SetDock(mark, System.Windows.Controls.Dock.Left); first.Children.Add(mark); }
        first.Children.Add(when);
        var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        lines.Children.Add(first);
        lines.Children.Add(side);
        var slot = new Grid { Tag = new RowEnd(when, more) { Others = side, Mark = mark } };
        TrackTime(clip, exact: true, when, when);
        slot.Children.Add(lines); slot.Children.Add(more);
        Grid.SetColumn(slot, 2); grid.Children.Add(slot);
        var body = new Grid();
        body.Children.Add(grid);
        bool Parted(Guid? above, Guid below) => above is { } id && !_picked.Contains(id) && !_picked.Contains(below);
        if (previous is not null)
        {
            var rule = new Border { Height = 1, Background = UI.Brush(Look.Hairline), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -pad, 0, 0), IsHitTestVisible = false,
                Opacity = Parted(previous, clip.Id) ? 1 : 0 };
            body.Children.Add(rule);
            _rowRules[clip.Id] = rule;
        }
        void Rules(bool lit)
        {
            if (_rowRules.TryGetValue(clip.Id, out var own)) own.Opacity = !lit && Parted(previous, clip.Id) ? 1 : 0;
            if (next is { } after && _rowRules.TryGetValue(after, out var below)) below.Opacity = !lit && Parted(clip.Id, after) ? 1 : 0;
        }
        frame.MouseEnter += (_, _) => Rules(true);
        frame.MouseLeave += (_, _) => Rules(false);
        frame.Child = body;
        AutomationProperties.SetName(frame, ClipName(clip, Shelf.FirstLine(clip.Text).First));
        _shelfRows[clip.Id] = (frame, slot);
        AttachRow(frame, slot, ShelfSide.Clipboard, clip.Id, picked: _picked.Contains(clip.Id), click: () => ClickClip(clip), menu: () => ClipMenu(clip), drag: () => ClipDrag(clip));
        if (_flash is { } flash && flash.Id == clip.Id && flash.Until > Environment.TickCount64) ShowFlash(frame, slot, flash.Text);
        return frame;
    }

    private Border ClipBlock(ClipEntry clip, ShelfLayout layout, double width)
    {
        double corner = Look.Corner(8), side = layout.BlockSide;
        var rest = UI.Brush(Look.Fill);
        bool picked = _picked.Contains(clip.Id);
        var frame = new Border { Height = layout.BlockHeight, CornerRadius = new CornerRadius(corner), Background = picked ? PickedFill : rest, Cursor = Cursors.Hand, Tag = rest };
        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition());
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(layout.BlockFoot) });
        bool picture = clip.Kind == ClipKind.Image;
        string left = "";
        if (picture)
        {
            var art = new Border { CornerRadius = new CornerRadius(corner), Background = UI.Brush(Look.Fill), IsHitTestVisible = false };
            ShowThumb(art, clip, width, layout.BlockHeight);
            Grid.SetRowSpan(art, 2); body.Children.Add(art);
            var shade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0)); shade.GradientStops.Add(new GradientStop(Color.FromArgb(200, 0, 0, 0), 1));
            var foot = new Border { Height = layout.BlockFoot + 12, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(0, 0, corner, corner), Background = shade, IsHitTestVisible = false };
            Grid.SetRowSpan(foot, 2); body.Children.Add(foot);
        }
        else if (clip.Kind == ClipKind.Color && Shelf.TryColor(clip.Text, out var c))
        {
            body.Children.Add(new Border { CornerRadius = new CornerRadius(Look.Corner(5)), Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)), Margin = new Thickness(side, layout.BlockPad, side, 2) });
            left = clip.Text.Trim();
        }
        else
        {
            var text = ClipLines(clip, layout.BlockText, layout.BlockLine, layout.BlockLines, Math.Max(0, width - 2 * side), out int lineCount);
            text.Margin = new Thickness(side, layout.BlockPad, side, 0);
            body.Children.Add(text);
            int more = lineCount - layout.BlockLines;
            if (more > 0) left = "+" + more + Loc.T(" 行", more == 1 ? " line" : " lines");
        }
        string time = clip.Manual ? Loc.S("common.phrase") : Shelf.When(clip.Copied, DateTimeOffset.Now);
        var marked = ClipMarks(clip);
        var noteTag = NoteTag(clip, layout.Aux, Math.Max(0, width - 2 * side - 6 - TextWidth(time, layout.Aux, FontWeights.Normal)), picture ? "#EBFFFFFF" : null);
        if (noteTag is not null) left = "";
        if (left.Length > 0)
        {
            bool value = clip.Kind == ClipKind.Color;
            double note = TextWidth(left, layout.Aux, FontWeights.Normal, value ? MonoFont : null);
            double marks = marked.Count == 0 ? 0 : 6 + Math.Min(3, marked.Count) * 9 + (Math.Min(3, marked.Count) - 1) * 3;
            if (note + 6 + marks + TextWidth(time, layout.Aux, FontWeights.Normal) > width - 2 * side) { if (value) time = ""; else left = ""; }
        }
        var bottom = new Grid { Margin = new Thickness(side, 0, side, 0) };
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (noteTag is not null) bottom.Children.Add(noteTag);
        if (left.Length > 0)
        {
            bool value = clip.Kind == ClipKind.Color;
            var note = Label(left, layout.Aux, value ? Look.Primary : Look.Tertiary, HorizontalAlignment.Left);
            if (value) note.FontFamily = MonoFont;
            bottom.Children.Add(note);
        }
        var when = Label(time, layout.Aux, picture ? "#EBFFFFFF" : Look.Tertiary, HorizontalAlignment.Right);
        Typography.SetNumeralAlignment(when, FontNumeralAlignment.Tabular);
        if (time.Length > 0) TrackTime(clip, exact: false, when, when);
        var mark = ClipMarkStrip(clip, when, new Thickness(6, 0, 0, 0));
        if (mark is not null) { Grid.SetColumn(mark, 1); bottom.Children.Add(mark); }
        var deeds = ClipDeeds(clip);
        var strip = DeedStrip(deeds, () => OpenDetail(ShelfSide.Clipboard, clip.Id), Math.Min(20, Math.Floor((width - 2 * side - 2) / (deeds.Count + 1))), Math.Min(layout.BlockFoot - 2, 18));
        strip.Margin = new Thickness(0, 0, -4, 0);
        var slot = DeedLine(when, strip, layout.BlockFoot, HorizontalAlignment.Right);
        slot.Margin = new Thickness(6, 0, 0, 0); slot.MinWidth = 22;
        ((RowEnd)slot.Tag).Mark = mark;
        Grid.SetColumn(slot, 2); bottom.Children.Add(slot);
        Grid.SetRow(bottom, 1); body.Children.Add(bottom);
        frame.Child = body;
        AutomationProperties.SetName(frame, ClipName(clip, Shelf.FirstLine(clip.Text).First));
        _shelfRows[clip.Id] = (frame, slot);
        AttachRow(frame, slot, ShelfSide.Clipboard, clip.Id, picked: picked, click: () => ClickClip(clip), menu: () => ClipMenu(clip), drag: () => ClipDrag(clip), rest: rest);
        if (_flash is { } flash && flash.Id == clip.Id && flash.Until > Environment.TickCount64) ShowFlash(frame, slot, flash.Text);
        return frame;
    }
    private FrameworkElement BlockRow(ClipEntry[] clips, ShelfLayout layout)
    {
        int columns = layout.ClipColumns;
        var row = new Grid { Margin = new Thickness(8, 0, 0, layout.BlockGap) };
        double width = Math.Max(0, (layout.ClipColumn - (columns - 1) * layout.BlockGap) / columns);
        for (int i = 0; i < columns; i++)
        {
            if (i > 0) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(layout.BlockGap) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
        }
        for (int i = 0; i < clips.Length; i++)
        {
            var block = ClipBlock(clips[i], layout, width);
            Grid.SetColumn(block, 2 * i); row.Children.Add(block);
        }
        return row;
    }

    private const string KindPicture = "M 5,4 H 19 A 1,1 0 0 1 20,5 V 19 A 1,1 0 0 1 19,20 H 5 A 1,1 0 0 1 4,19 V 5 A 1,1 0 0 1 5,4 Z M 4,16 L 9,11 L 13,15 L 16,12 L 20,16 M 15.4,8.5 H 15.6";
    private const string KindDocument = "M 7,3 H 14 L 19,8 V 20 A 1,1 0 0 1 18,21 H 7 A 1,1 0 0 1 6,20 V 4 A 1,1 0 0 1 7,3 Z M 14,3 V 8 H 19 M 9,13 H 15 M 9,17 H 13";
    private const string KindFolder = "M 3,7 A 2,2 0 0 1 5,5 H 9 L 11,7.5 H 19 A 2,2 0 0 1 21,9.5 V 17 A 2,2 0 0 1 19,19 H 5 A 2,2 0 0 1 3,17 Z";
    private const string KindText = "M 5,6 H 19 M 5,10 H 19 M 5,14 H 19 M 5,18 H 13";
    private const string KindLink = "M 10,14 A 4,4 0 0 0 15.7,14 L 18.7,11 A 4,4 0 0 0 13,5.3 L 12,6.3 M 14,10 A 4,4 0 0 0 8.3,10 L 5.3,13 A 4,4 0 0 0 11,18.7 L 12,17.7";
    private FrameworkElement EmptyKinds(ShelfSide side, ShelfLayout layout)
    {
        double scale = layout.Tier switch { ShelfTier.Compact => .72, ShelfTier.Standard => 1, _ => 1.2 };
        var field = new Canvas { Width = 104, Height = 52, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
            LayoutTransform = new ScaleTransform(scale, scale), Margin = new Thickness(0, 0, 0, Math.Round(8 * scale)) };
        var surface = Look.ColorOf("surface"); var ink = Look.ColorOf("textPrimary");
        Color Mix(double share) => Color.FromRgb((byte)(surface.R + (ink.R - surface.R) * share), (byte)(surface.G + (ink.G - surface.G) * share), (byte)(surface.B + (ink.B - surface.B) * share));
        void Card(string data, string color, double left, double angle, bool front)
        {
            double width = front ? 38 : 32, height = front ? 46 : 38, icon = front ? 21 : 17;
            var glyph = new Path { Data = CachedGeometry(data), Stroke = UI.Brush(color), StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            var drawing = new Canvas { Width = 24, Height = 24, Children = { glyph }, LayoutTransform = new ScaleTransform(icon / 24, icon / 24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var card = new Border
            {
                Width = width, Height = height, CornerRadius = new CornerRadius(Look.Corner(5)), BorderThickness = new Thickness(1), BorderBrush = UI.Brush(Look.Hex("outline")),
                Background = new SolidColorBrush(Mix(front ? .12 : .08)), Child = drawing, RenderTransformOrigin = new Point(.5, .5), RenderTransform = new RotateTransform(angle)
            };
            Canvas.SetLeft(card, left); Canvas.SetTop(card, front ? 2 : 10);
            field.Children.Add(card);
        }
        Card(KindPicture, Look.Readable("#D5AA7D"), 12, -14, false);
        Card(side == ShelfSide.Files ? KindDocument : KindLink, Look.Readable("#91AED5"), 60, 14, false);
        Card(side == ShelfSide.Files ? KindFolder : KindText, Look.Primary, 33, 0, true);
        return field;
    }
}
