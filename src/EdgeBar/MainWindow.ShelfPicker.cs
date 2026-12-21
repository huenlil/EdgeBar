using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private PickerPage? PickerShown => ShelfData.PickerPageOf(_clipTab);

    private sealed record PickerSizes(double Cell, double Emoji, double Symbol, double Head, double Nav, double NavWidth, double NavGap, double Top)
    {
        public double MinNavWidth => NavWidth - 4;
    }
    private static PickerSizes PickerSizesFor(ShelfLayout layout) => layout.Tier switch
    {
        ShelfTier.Compact => new(28, 19, 15, 0, 24, 24, 2, 2),
        ShelfTier.Standard => new(32, 22, 16, 20, 26, 28, 6, 4),
        _ => new(36, 25, 17, 22, 28, 30, 6, 4)
    };

    private static readonly Dictionary<PickerPage, List<PickerGroup>> PickerGroupCache = [];
    private static Task? _emojiWarmup;
    private static async Task WarmEmoji(FontFamily font, double size, DpiScale dpi)
    {
        var groups = await Task.Run(() => PickerCatalog.EmojiGroups);
        var slice = System.Diagnostics.Stopwatch.StartNew();
        foreach (var item in groups.SelectMany(group => group.Items).Concat(PickerCatalog.Kaomoji))
        {
            if (slice.ElapsedMilliseconds >= 2)
            {
                await Dispatcher.Yield(DispatcherPriority.Background);
                if (PickerGroupCache.ContainsKey(PickerPage.Emoji)) return;
                slice.Restart();
            }
            if (item.Kind == PickerKind.Kaomoji) PickerSheet.KaomojiWidth(font, size, dpi, item.Text);
            else PickerGlyphs.Drawable(item.Text);
        }
    }
    private static List<PickerGroup> PickerGroups(PickerPage page)
    {
        if (!PickerGroupCache.TryGetValue(page, out var groups)) PickerGroupCache[page] = groups = PickerCatalog.Groups(page, PickerGlyphs.Drawable);
        return groups;
    }
    private (PickerPage Page, string Query, List<PickerItem> Found)? _pickerFound;
    private List<PickerItem> PickerResults(PickerPage page)
    {
        if (_pickerFound is { } found && found.Page == page && found.Query == _shelfQuery) return found.Found;
        var list = PickerCatalog.Search(PickerGroups(page), _shelfQuery);
        _pickerFound = (page, _shelfQuery, list);
        return list;
    }
    private List<PickerItem> PickerRecent(PickerPage page) => [.. ShelfData.Recent(page).Select(text => PickerCatalog.Find(page, text)).OfType<PickerItem>()
        .Where(item => item.Kind != PickerKind.Emoji || PickerGlyphs.Drawable(item.Text))];

    // The page's icons for the groups: Lucide's (ISC), drawn on a 24 grid. The symbols' groups show a symbol of each instead.
    private static readonly Dictionary<string, string> PickerIcons = new()
    {
        ["clock"] = "M2 12a10 10 0 1 0 20 0a10 10 0 1 0 -20 0M12 6v6l4 2",
        ["smileys"] = "M15 10V9M16.472 15a6 6 0 0 1 -8.943 0M9 10V9M2 12a10 10 0 1 0 20 0a10 10 0 1 0 -20 0",
        ["people"] = "M19 21v-2a4 4 0 0 0 -4 -4H9a4 4 0 0 0 -4 4v2M8 7a4 4 0 1 0 8 0a4 4 0 1 0 -8 0",
        ["nature"] = "M9 4a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M16 8a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M18 16a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M9 10a5 5 0 0 1 5 5v3.5a3.5 3.5 0 0 1 -6.84 1.045q-.64 -2.065 -2.7 -2.705A3.5 3.5 0 0 1 5.5 10Z",
        ["food"] = "M12 6.528V3a1 1 0 0 1 1 -1M18.237 21A15 15 0 0 0 22 11a6 6 0 0 0 -10 -4.472A6 6 0 0 0 2 11a15.1 15.1 0 0 0 3.763 10 3 3 0 0 0 3.648 .648 5.5 5.5 0 0 1 5.178 0A3 3 0 0 0 18.237 21",
        ["travel"] = "M19 17h2c.6 0 1 -.4 1 -1v-3c0 -.9 -.7 -1.7 -1.5 -1.9C18.7 10.6 16 10 16 10s-1.3 -1.4 -2.2 -2.3c-.5 -.4 -1.1 -.7 -1.8 -.7H5c-.6 0 -1.1 .4 -1.4 .9l-1.4 2.9A3.7 3.7 0 0 0 2 12v4c0 .6 .4 1 1 1h2M5 17a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M9 17h6M15 17a2 2 0 1 0 4 0a2 2 0 1 0 -4 0",
        ["activities"] = "M10 2.015a3 3 0 0 1 .836 3.216M14.53 8.849c0 -.798 .37 -1.596 1.755 -1.596 1.126 0 1.855 -.515 1.855 -1.684C18.153 2.948 20.6 2 22 2M15 2h.01M21 16h.01M22 11.764a3 3 0 0 0 -4.246 .247M22 7h.01M3.828 15.828 8.13 20.13M5.46 11.462 12.461 18.462M6 3h.01M6.591 8.465a1 1 0 0 1 1.585 -.249l7.595 7.454a1 1 0 0 1 -.341 1.646l-12.134 4.68A1 1 0 0 1 2 20.713L6.54 8.579z",
        ["objects"] = "M15 14c.2 -1 .7 -1.7 1.5 -2.5 1 -.9 1.5 -2.2 1.5 -3.5A6 6 0 0 0 6 8c0 1 .2 2.2 1.5 3.5 .7 .7 1.3 1.5 1.5 2.5M9 18h6M10 22h4",
        ["signs"] = "M8.3 10a.7 .7 0 0 1 -.626 -1.079L11.4 3a.7 .7 0 0 1 1.198 -.043L16.3 8.9a.7 .7 0 0 1 -.572 1.1ZM4 14h5a1 1 0 0 1 1 1v5a1 1 0 0 1 -1 1H4a1 1 0 0 1 -1 -1v-5a1 1 0 0 1 1 -1zM14 17.5a3.5 3.5 0 1 0 7 0a3.5 3.5 0 1 0 -7 0",
        [PickerCatalog.KaomojiGroup] = "M12 4v16M4 7V5a1 1 0 0 1 1 -1h14a1 1 0 0 1 1 1v2M9 20h6",
    };
    private static readonly Dictionary<string, string> PickerMarks = new()
    {
        ["punctuation"] = "？", ["numbering"] = "①", ["math"] = "±", ["scripts"] = "x²", ["arrows"] = "→",
        ["units"] = "℃", ["shapes"] = "△", ["greek"] = "α", ["pinyin"] = "ā", ["other"] = "※"
    };

    private (PickerPage, string?)? _pickerBuiltFor;
    private double PickerPixels => VisualTreeHelper.GetDpi(this).PixelsPerDip * _scale;

    private FrameworkElement PickerBody(PickerPage page, ShelfLayout layout)
    {
        var sizes = PickerSizesFor(layout);
        bool searching = Searching;
        var results = searching ? PickerResults(page) : null;
        if (results is { Count: 0 })
        {
            var empty = Label(page == PickerPage.Emoji ? Loc.S("mainwindow_shelfpicker.no_emoji_found") : Loc.S("mainwindow_shelfpicker.no_symbols_found"), layout.Body, Look.Tertiary, HorizontalAlignment.Center);
            empty.VerticalAlignment = VerticalAlignment.Center; empty.Margin = new Thickness(0, 0, 0, layout.Header / 2);
            return empty;
        }
        var groups = PickerGroups(page);
        var palette = new PickerSheet.Palette(Look.ColorOf("textPrimary"), Look.ColorOf("textTertiary"), Look.ColorOf("hairline"), Look.ColorOf("fill"),
            Look.ColorOf("hover"), Look.ColorOf("pressed"), Look.Corner(6), UI.PanelFont);
        var sheet = new PickerSheet(new PickerSheet.Sizes(sizes.Cell, sizes.Emoji, sizes.Symbol, sizes.Head, layout.Body), palette,
            [.. groups.Select(group => new PickerSheet.Section(group.Id, group.Name, group.Items))], searching ? [] : PickerRecent(page), results, () => PickerPixels);
        var viewer = new ScrollViewer { Content = sheet, Focusable = false, UseLayoutRounding = true };
        var glide = new WheelGlide(viewer, WheelStep(sizes.Cell));
        var shownFor = (page, searching ? _shelfQuery.Trim() : null);
        if (_pickerBuiltFor != shownFor) _clipOffset = 0;
        _pickerBuiltFor = shownFor;
        Fade(PassWheel(viewer), ShelfSide.Clipboard, _clipOffset);
        sheet.Picked += cell => UsePicked(page, cell, sheet);
        sheet.Menu += cell => PickerMenu(page, cell, sheet);
        PickerTip(sheet);

        var body = searching ? viewer : FavoritesBody(layout, viewer, PickerNav(page, sizes, sheet, viewer, glide));
        body.Resources[SystemParameters.ToolTipPopupAnimationKey] = PopupAnimation.None;
        return body;
    }

    private void SwitchFavorite(DockPanel body, Guid id)
    {
        if (body.Parent is not Grid column || _shelfLayout.Stacked || _picked.Count != 0 || _shelfSearching || _shelfStale)
        {
            ChooseShelfTab(ShelfSide.Clipboard, id);
            return;
        }
        if (_clipTab == ShelfData.Favorites)
            foreach (var clip in ShelfData.Clips)
            {
                _shelfRows.Remove(clip.Id);
                _rowRules.Remove(clip.Id);
                _shelfTimes.Remove(clip.Id);
            }
        _clipTab = id;
        _clipOffset = 0;
        if (id == ShelfData.Favorites) EndPickerNote(null, EventArgs.Empty);
        column.Children.Remove(body);
        AddClipBody(column, _shelfLayout, VisibleClips());
        _shelfStale = false;
    }

    private Rect? _favoritesFrom;

    private FrameworkElement FavoritesBody(ShelfLayout layout, FrameworkElement content, FrameworkElement? groups = null)
    {
        var sizes = PickerSizesFor(layout);
        var body = new DockPanel { Margin = new Thickness(0, sizes.Top - ListGap, 0, 0) };
        if (_emojiWarmup is null && !PickerGroupCache.ContainsKey(PickerPage.Emoji))
            body.Loaded += (_, _) => _emojiWarmup ??= WarmEmoji(UI.PanelFont, layout.Body, VisualTreeHelper.GetDpi(body));
        var strip = new DockPanel { Height = sizes.Nav, Margin = new Thickness(0, 0, 0, sizes.NavGap) };
        DockPanel.SetDock(strip, System.Windows.Controls.Dock.Top);
        body.Children.Add(strip);
        body.Children.Add(content);

        var pages = new (Guid Id, string Name)[]
        {
            (ShelfData.Favorites, Loc.S("mainwindow_shelfpicker.saved")),
            (ShelfData.EmojiPage, Loc.S("mainwindow_shelfpicker.emoji")),
            (ShelfData.SymbolPage, Loc.S("mainwindow_shelfpicker.symbols"))
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var track = new Grid();
        track.Children.Add(buttons);
        var segment = new Border { Child = track, Background = UI.Brush(Look.Fill), CornerRadius = new CornerRadius(Look.Corner(8)),
            Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Left };
        strip.Children.Add(segment);
        double font = layout.Body;
        Border? active = null, moving = null;
        var parts = new List<(Border Button, BrowserLabel Label, double TextWidth)>();
        foreach (var (id, name) in pages)
        {
            bool selected = id == _clipTab;
            var label = new BrowserLabel { Text = name, FontFamily = UI.PanelFont, FontSize = font, TextAlignment = TextAlignment.Center,
                Foreground = UI.Brush(selected ? Look.Primary : Look.Secondary) };
            var words = new InkCentredText(label) { HorizontalAlignment = HorizontalAlignment.Center };
            var button = new Border { Child = words, Cursor = Cursors.Hand, CornerRadius = new CornerRadius(Look.Corner(6)),
                Background = selected ? UI.Brush(Look.FillSelected) : Brushes.Transparent };
            AutomationProperties.SetName(button, name);
            if (selected)
            {
                active = button;
                AutomationProperties.SetItemStatus(button, Loc.S("common.selected"));
            }
            button.MouseEnter += (_, _) => { if (!selected) button.Background = UI.Brush(Look.Hex("hover")); };
            button.MouseLeave += (_, _) => { if (!selected) button.Background = Brushes.Transparent; };
            button.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (selected) return;
                if (Animates && (moving ?? active) is { } face)
                    _favoritesFrom = face.TransformToAncestor(track).TransformBounds(new Rect(face.RenderSize));
                try { SwitchFavorite(body, id); }
                finally { _favoritesFrom = null; }
            };
            button.MouseRightButtonUp += (_, e) => e.Handled = true;
            buttons.Children.Add(button);
            parts.Add((button, label, Math.Ceiling(TextWidth(name, font, FontWeights.Normal))));
        }
        double textWidth = parts.Sum(part => part.TextWidth);
        void Fit(double width)
        {
            double room = width - 4 - 13 - 2 * sizes.MinNavWidth;
            double padding = Math.Clamp(Math.Floor((room - textWidth) / parts.Count), 4, 16);
            double scale = Math.Clamp((room - padding * parts.Count) / textWidth, .8, 1);
            foreach (var part in parts)
            {
                part.Button.Width = Math.Ceiling(part.TextWidth * scale) + padding;
                part.Label.FontSize = font * scale;
            }
        }
        Fit(layout.ClipColumn);
        strip.SizeChanged += (_, e) => Fit(e.NewSize.Width);
        if (_favoritesFrom is { Width: > 0 } from && active is { } destination)
        {
            var slide = new TranslateTransform();
            var stretch = new ScaleTransform();
            var plate = new Border { IsHitTestVisible = false, CornerRadius = destination.CornerRadius,
                Background = destination.Background, HorizontalAlignment = HorizontalAlignment.Left,
                RenderTransform = new TransformGroup { Children = { stretch, slide } } };
            moving = plate;
            destination.Background = Brushes.Transparent;
            track.Children.Insert(0, plate);
            track.Loaded += Start;
            void Start(object sender, RoutedEventArgs e)
            {
                track.Loaded -= Start;
                double x = destination.TranslatePoint(new Point(), track).X;
                double width = destination.ActualWidth;
                if (width <= 0) { Finish(); return; }
                plate.Width = width;
                stretch.ScaleX = from.Width / width;
                Soft.Glide(stretch, ScaleTransform.ScaleXProperty, 1, true, Soft.Choose);
                slide.X = x;
                var motion = new DoubleAnimation(from.X, x, TimeSpan.FromMilliseconds(Soft.Choose))
                    { EasingFunction = Soft.Follow, FillBehavior = FillBehavior.Stop };
                motion.Completed += (_, _) => Finish();
                slide.BeginAnimation(TranslateTransform.XProperty, motion);
                if (groups is not null)
                {
                    var enter = new TranslateTransform(Math.Sign(x - from.X) * sizes.NavWidth, 0);
                    groups.RenderTransform = enter;
                    Soft.Glide(enter, TranslateTransform.XProperty, 0, true, Soft.Choose);
                }
            }
            void Finish()
            {
                track.Children.Remove(plate);
                moving = null;
                destination.Background = plate.Background;
                foreach (var part in parts) part.Label.InvalidateVisual();
            }
        }
        if (groups is not null)
        {
            strip.Children.Add(new Border { Width = 1, Height = 14, Margin = new Thickness(6, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center, Background = UI.Brush(Look.Hairline) });
            strip.Children.Add(new Border { Child = groups, ClipToBounds = true });
        }
        return body;
    }

    private FrameworkElement PickerNav(PickerPage page, PickerSizes sizes, PickerSheet sheet, ScrollViewer viewer, WheelGlide glide)
    {
        var host = new Canvas { Height = sizes.Nav, ClipToBounds = true, Background = Brushes.Transparent };
        var pan = new TranslateTransform();
        var slide = new TranslateTransform();
        var band = new Grid { Height = sizes.Nav, UseLayoutRounding = false, RenderTransform = pan };
        var selection = new Border { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = slide,
            Background = UI.Brush(Look.FillSelected), CornerRadius = new CornerRadius(Look.Corner(6)) };
        var row = new UniformGrid { Rows = 1 };
        band.Children.Add(selection);
        band.Children.Add(row);
        host.Children.Add(band);
        int Slots(double width) => Math.Max(1, (int)Math.Floor(width / sizes.MinNavWidth));
        int? browsed = null;
        (string Current, int Start, double Width, int Count)? shown = null;
        List<(string Id, string Name)> Entries()
        {
            var list = new List<(string, string)>();
            if (sheet.Anchors.FirstOrDefault().Id == PickerSheet.RecentId) list.Add((PickerSheet.RecentId, Loc.S("mainwindow_shelfpicker.recently_used")));
            list.AddRange(PickerGroups(page).Select(group => (group.Id, group.Name)));
            return list;
        }
        string Current()
        {
            var anchors = sheet.Anchors;
            if (anchors.Count == 0) return "";
            string current = anchors[0].Id;
            if (viewer.ScrollableHeight > 0 && glide.Place >= viewer.ScrollableHeight - 2) return anchors[^1].Id;
            foreach (var (id, y) in anchors) if (y <= glide.Place + 8) current = id;
            return current;
        }
        void Refresh(bool force = false)
        {
            var entries = Entries();
            double width = host.ActualWidth;
            if (entries.Count == 0 || width <= 0) return;
            string current = Current();
            int at = Math.Max(0, entries.FindIndex(entry => entry.Id == current));
            int slots = Math.Min(entries.Count, Slots(width));
            bool fits = slots == entries.Count;
            int start = Math.Clamp(browsed ?? (at - (slots - 1) / 2), 0, entries.Count - slots);
            if (!force && shown == (current, start, width, entries.Count)) return;
            bool rebuild = shown?.Count != entries.Count;
            bool resize = rebuild || shown?.Width != width;
            bool animate = !resize && host.IsLoaded && Animates;
            double step = fits ? Math.Min(width / slots, sizes.NavWidth) : width / slots;
            if (resize)
            {
                band.Width = step * entries.Count;
                selection.Width = step;
            }
            if (rebuild)
            {
                row.Children.Clear();
                foreach (var (id, name) in entries)
                {
                    var item = new Border { CornerRadius = selection.CornerRadius, Cursor = Cursors.Hand, Background = Brushes.Transparent };
                    HoverTip(item, name);
                    AutomationProperties.SetName(item, name);
                    item.MouseEnter += (_, _) => { if (shown?.Current != id) item.Background = UI.Brush(Look.Hex("hover")); };
                    item.MouseLeave += (_, _) => item.Background = Brushes.Transparent;
                    item.MouseLeftButtonUp += (_, e) =>
                    {
                        e.Handled = true;
                        browsed = null;
                        if (sheet.Anchors.FirstOrDefault(anchor => anchor.Id == id) is { Id: not null } anchor)
                        {
                            glide.To(anchor.Y);
                            Refresh();
                        }
                    };
                    item.MouseRightButtonUp += (_, e) => e.Handled = true;
                    row.Children.Add(item);
                }
            }
            if (rebuild || shown?.Current != current)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    var id = entries[i].Id;
                    bool on = id == current;
                    if (!rebuild && !on && id != shown?.Current) continue;
                    var item = (Border)row.Children[i];
                    item.Child = PickerNavMark(page, id, Look.ColorOf(on ? "textPrimary" : "textSecondary"), PickerPixels);
                    item.Background = !on && item.IsMouseOver ? UI.Brush(Look.Hex("hover")) : Brushes.Transparent;
                    AutomationProperties.SetItemStatus(item, on ? Loc.S("mainwindow_shelfpicker.current_group") : "");
                }
            }
            bool changed = shown?.Current != current;
            if (resize || shown?.Start != start) Soft.Glide(pan, TranslateTransform.XProperty, -start * step, animate, changed ? Soft.Quick : Soft.Choose);
            if (resize || changed) Soft.Glide(slide, TranslateTransform.XProperty, at * step, animate, Soft.Quick);
            shown = (current, start, width, entries.Count);
            bool left = !fits && start > 0, right = !fits && start + slots < entries.Count;
            host.OpacityMask = left || right ? EdgeFade(width, width / slots, left, right) : null;
        }
        viewer.ScrollChanged += (_, e) => { if (e.VerticalChange != 0) browsed = null; Refresh(); };
        host.SizeChanged += (_, _) => { browsed = null; Refresh(); };
        sheet.LaidOut += () => Refresh(force: true);
        host.PreviewMouseWheel += (_, e) =>
        {
            if (shown is not { } visible || visible.Count <= Slots(host.ActualWidth) || e.Delta == 0) return;
            e.Handled = true;
            browsed = visible.Start - Math.Sign(e.Delta);
            Refresh();
        };
        return host;
    }
    private static LinearGradientBrush EdgeFade(double width, double edge, bool left, bool right)
    {
        double part = width > 0 ? Math.Min(.5, edge / width) : 0;
        var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        fade.GradientStops.Add(new GradientStop(left ? Colors.Transparent : Colors.Black, 0));
        fade.GradientStops.Add(new GradientStop(Colors.Black, left ? part : 0));
        fade.GradientStops.Add(new GradientStop(Colors.Black, right ? 1 - part : 1));
        fade.GradientStops.Add(new GradientStop(right ? Colors.Transparent : Colors.Black, 1));
        return fade;
    }
    private sealed class PickerMark(Drawing drawing) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            var ink = drawing.Bounds;
            double x = (RenderSize.Width - ink.Left - ink.Right) / 2;
            double y = (RenderSize.Height - ink.Top - ink.Bottom) / 2;
            dc.PushTransform(new TranslateTransform(x, y));
            dc.DrawDrawing(drawing);
            dc.Pop();
        }
    }

    internal static FrameworkElement PickerNavMark(PickerPage page, string id, Color color, double pixels)
    {
        if (page == PickerPage.Symbols && PickerMarks.TryGetValue(id, out var text))
        {
            var glyph = PickerGlyphs.Get(text, false, 13, pixels, color);
            if (glyph is null) return new Border();
            return new PickerMark(new ImageDrawing(glyph.Image, new Rect(0, 0, glyph.Width, glyph.Height)));
        }
        var key = id == PickerSheet.RecentId || !PickerOutlines.ContainsKey(id) ? "clock" : id;
        return new PickerMark(new GeometryDrawing(new SolidColorBrush(color), null, PickerOutlines[key]));
    }

    private static readonly Dictionary<string, Geometry> PickerOutlines = PickerIcons.ToDictionary(pair => pair.Key, pair =>
    {
        var pen = new Pen(Brushes.Transparent, 1.75) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        Geometry outline = Geometry.Parse(pair.Value).GetWidenedPathGeometry(pen, .001, ToleranceType.Absolute);
        outline.Transform = new ScaleTransform(2.0 / 3, 2.0 / 3);
        outline.Freeze();
        return outline;
    });

    private void UsePicked(PickerPage page, PickerSheet.Cell cell, PickerSheet sheet)
    {
        string text = cell.Item.Text;
        _app.Shelf.Type(text, result =>
        {
            if (result == PasteResult.Copied) PickerNote(Loc.S("common.copied"));
            else if (result == PasteResult.Busy) PickerNote(ClipboardBusyWord);
            else if (result == PasteResult.Elevated)
            {
                PickerNote(Loc.S("common.copied"));
                ShowShelfNotice(Loc.S("mainwindow_shelf.copied_target_runs_as_administrator_past"));
            }
        });
        ShelfData.SetRecent(page, PickerCatalog.Used(ShelfData.Recent(page), text));
        _app.Shelf.QueueSave();
        if (!Searching) sheet.SetRecent(PickerRecent(page));
    }
    private void PickerMenu(PickerPage page, PickerSheet.Cell cell, PickerSheet sheet)
    {
        string text = cell.Item.Text;
        var menu = NewMenu();
        menu.Items.Add(Item(Loc.S("common.copy"), () => PickerNote(_app.Shelf.Put(ShelfService.TextData(text)) ? Loc.S("common.copied") : ClipboardBusyWord), MenuIcons.Copy));
        if (cell.Recent)
            menu.Items.Add(Item(Loc.S("mainwindow_shelfpicker.remove_from_recently_used"), () =>
            {
                ShelfData.SetRecent(page, [.. ShelfData.Recent(page).Where(t => t != text)]);
                _app.Shelf.QueueSave();
                sheet.SetRecent(PickerRecent(page));
            }, MenuIcons.Remove));
        sheet.Hold(cell);
        menu.Closed += (_, _) => sheet.Hold(null);
        OpenMenu(menu, sheet, atPointer: true);
    }
    private static void PickerTip(PickerSheet sheet)
    {
        var tip = new ToolTip { PlacementTarget = sheet, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 4 };
        sheet.Hovered += cell =>
        {
            tip.IsOpen = false;
            if (cell is null || cell.Item.Kind == PickerKind.Kaomoji || cell.Item.Name.Length == 0) return;
            tip.Content = cell.Item.Name;
            tip.PlacementRectangle = cell.Box;
            tip.IsOpen = true;
        };
        sheet.Unloaded += (_, _) => tip.IsOpen = false;
    }

    private TextBlock? _pickerNote;
    private DispatcherTimer? _pickerNoteTimer;
    private TextBlock PickerNoteLabel(ShelfLayout layout)
    {
        var label = Label("", layout.Aux, Look.Tertiary, HorizontalAlignment.Right);
        label.Margin = new Thickness(0, 0, 4, 0);
        label.Visibility = Visibility.Collapsed;
        _pickerNote = label;
        if (_pickerNoteText is { } text) { label.Text = text; label.Visibility = Visibility.Visible; }
        return label;
    }
    private string? _pickerNoteText;
    private void PickerNote(string text)
    {
        _pickerNoteText = text;
        if (_pickerNote is { } label) { label.Text = text; label.Visibility = Visibility.Visible; }
        _pickerNoteTimer ??= new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(1.5) };
        _pickerNoteTimer.Tick -= EndPickerNote; _pickerNoteTimer.Tick += EndPickerNote;
        _pickerNoteTimer.Stop(); _pickerNoteTimer.Start();
    }
    private void EndPickerNote(object? sender, EventArgs e)
    {
        _pickerNoteTimer?.Stop(); _pickerNoteText = null;
        if (_pickerNote is { } label) label.Visibility = Visibility.Collapsed;
    }
}
