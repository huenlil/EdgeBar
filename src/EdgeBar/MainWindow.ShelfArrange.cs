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
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Native;
using Path = System.Windows.Shapes.Path;

namespace EdgeBar;

public partial class MainWindow
{
    private ShelfSide _shelfFront = ShelfSide.Clipboard;
    private ShelfSide? _shelfBuiltFront;
    private double? _shareDrag;
    private double _shareGrab;
    private bool _shareWatching;
    private (Border Grip, Action<bool> Show)? _divider;

    private ShelfLayout ShelfLayoutFor(double width, double height) =>
        ShelfLayout.For(width, height, _shareDrag ?? Settings.ShelfFileShare, Settings.ShelfStacked(), Settings.ShelfShown, Settings.ShelfClipView, Settings.ShelfFileView);

    private ShelfSide ShelfFront => _shelfEdit is not null ? ShelfSide.Clipboard : _dropping ? ShelfSide.Files : _shelfFront;

    private bool OpensOnTransfer()
    {
        if (!PointerOnTransfer()) return false;
        _shelfFront = ShelfSide.Files;
        return true;
    }

    private FrameworkElement ShelfColumns(ShelfLayout layout, List<ClipEntry> visibleClips, List<TransferFile> visibleFiles)
    {
        if (layout.Stacked) return StackedColumns(layout, visibleClips, visibleFiles);
        _deck = null; _shelfBuiltFront = null;
        if (Settings.ShelfShown == ShelfShown.Clipboard) return ClipColumn(layout, visibleClips);
        if (Settings.ShelfShown == ShelfShown.Files) return FileColumn(layout, visibleFiles);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(layout.Gap) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(layout.FileColumn) });
        var clips = ClipColumn(layout, visibleClips);
        var files = FileColumn(layout, visibleFiles);
        Grid.SetColumn(files, 2);
        var divider = ShelfDivider();
        Grid.SetColumn(divider, 1);
        grid.Children.Add(clips); grid.Children.Add(files); grid.Children.Add(divider);
        return grid;
    }

    private Border ShelfDivider()
    {
        var line = new Border { Width = 1, Background = UI.Brush(Look.Hairline), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 4), CornerRadius = new CornerRadius(1), IsHitTestVisible = false };
        var grip = new Border { Width = DividerGrip, Background = Brushes.Transparent, Cursor = Cursors.SizeWE, HorizontalAlignment = HorizontalAlignment.Center, Child = line };
        AutomationProperties.SetName(grip, Loc.S("common.column_widths"));
        void Show(bool lit) { line.Width = lit ? 2 : 1; line.Background = UI.Brush(_shareDrag is not null ? Look.Hex("accent") : lit ? Look.Hex("track") : Look.Hairline); }
        _divider = (grip, Show);
        grip.MouseEnter += (_, _) => Show(true);
        grip.MouseLeave += (_, _) => { if (_shareDrag is null) Show(false); };
        grip.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (e.ClickCount == 2) { ResetShare(); return; }
            WatchShareDrag();
            _shareGrab = e.GetPosition(grip).X - grip.ActualWidth / 2;
            _shareDrag = Settings.ShelfFileShare;
            Show(true);
            ShelfContent.CaptureMouse();
        };
        return grip;
    }
    private void WatchShareDrag()
    {
        if (_shareWatching) return;
        _shareWatching = true;
        ShelfContent.MouseMove += (_, e) =>
        {
            if (_shareDrag is null || !ShelfContent.IsMouseCaptured) return;
            e.Handled = true;
            if (ShelfContent.Children.Count != 1 || ShelfContent.Children[0] is not Grid { ColumnDefinitions.Count: 3 } grid) return;
            double gap = grid.ColumnDefinitions[1].ActualWidth, inner = grid.ActualWidth - gap;
            double middle = e.GetPosition(grid).X - _shareGrab;
            var view = Settings.ShelfFileView;
            double files = ShelfLayout.FileWidth(inner, ShelfLayout.ClampShare((grid.ActualWidth - middle - gap / 2) / Math.Max(1, inner) * 100, view), view);
            double share = Math.Round(files / Math.Max(1, inner) * 100, 1);
            if (Math.Abs(share - _shareDrag.Value) < .05) return;
            _shareDrag = share;
            StretchShelf();
        };
        ShelfContent.MouseLeftButtonUp += (_, e) =>
        {
            if (_shareDrag is null) return;
            e.Handled = true;
            ShelfContent.ReleaseMouseCapture();
        };
        ShelfContent.LostMouseCapture += (_, _) =>
        {
            if (_shareDrag is not { } share) return;
            _shareDrag = null;
            if (Math.Abs(share - Settings.ShelfFileShare) >= .05) SaveShare(share);
            else
            {
                StretchShelf();
                if (_divider is { } divider) divider.Show(divider.Grip.IsMouseOver);
            }
            if (_expanded && !_pointerInside && !ShelfHolds) PointerChanged(false);
        };
    }
    private DispatcherTimer? _shareSettle;
    private void SettleShare()
    {
        if (_shareSettle is null)
        {
            _shareSettle = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(160) };
            _shareSettle.Tick += (_, _) =>
            {
                _shareSettle.Stop();
                if (_shareDrag is null || !IsShelfPage || _shelfDetail is not null) return;
                double width = ContentCanvas.Width, height = ContentCanvas.Height;
                if (!double.IsFinite(width) || !double.IsFinite(height)) return;
                if (ShelfLayoutFor(width, height) with { FileColumn = 0, ClipColumn = 0 } != _shelfLayout with { FileColumn = 0, ClipColumn = 0 }) RenderShelf();
            };
        }
        _shareSettle.Stop(); _shareSettle.Start();
    }
    internal void PreviewShelfShare(double? share)
    {
        _shareDrag = share is { } value && Settings.ShelfShown == ShelfShown.Both && Settings.ShelfArrangement == ShelfArrangement.Split ? ShelfLayout.ClampShare(Math.Round(value, 1), Settings.ShelfFileView) : null;
        if (IsShelfPage && (_expanded || _preview)) StretchShelf();
    }
    private void ResetShare() { _shareDrag = null; SaveShare(ShelfLayout.DefaultShare); }
    private void SaveShare(double share)
    {
        share = ShelfLayout.ClampShare(Math.Round(share, 1), Settings.ShelfFileView);
        if (Math.Abs(share - Settings.ShelfFileShare) < .05) { RenderShelf(); return; }
        _app.UpdateSettingsFor(Profile, SettingsWith(s => s.ShelfFileShare = share));
        _app.ShelfShareChanged();
    }

    private sealed class DeckSide
    {
        public required ShelfSide Side;
        public required Border Body, Strip;
        public required FrameworkElement IconBox, Count;
        public required SolidColorBrush Fill, Ink, Faint;
        public required double BottomPad, Gap, IconBoxHeight, NameLength, CountSize;
        public required bool Counted;
        public Func<FrameworkElement>? BuildBody;
    }
    private sealed class Deck
    {
        public required Grid Host;
        public required DeckSide Clips, Files;
        public required Border Divider, SweepLine, Hit;
        public required TranslateTransform DividerShift, SweepShift;
        public required Color RestFill, HoverFill, PressedFill, Ink, InkLit, Faint, FaintLit;
        public ShelfSide Front;
        public int Slide;
        public bool Moving;
        public DeckSide Behind => Front == ShelfSide.Clipboard ? Files : Clips;
        public DeckSide SideOf(ShelfSide side) => side == ShelfSide.Clipboard ? Clips : Files;
    }
    private Deck? _deck;
    private readonly HorizontalSwipe _shelfSwipe = new(), _stripScroll = new();
    private long _stripTouchpadUntil;
    private static readonly IEasingFunction DeckEase = FrozenEase(.22, 1, .36, 1), DeckFade = FrozenEase(.25, .1, .25, 1);
    private static IEasingFunction FrozenEase(double x1, double y1, double x2, double y2) { var ease = new BezierEase(x1, y1, x2, y2); ease.Freeze(); return ease; }

    private static readonly Geometry ClipboardPageIcon = FrozenGeometry(
        "M 8.5,4.5 H 6.5 A 2,2 0 0 0 4.5,6.5 V 19.5 A 2,2 0 0 0 6.5,21.5 H 17.5 A 2,2 0 0 0 19.5,19.5 V 6.5 A 2,2 0 0 0 17.5,4.5 H 15.5 M 9.5,2.5 H 14.5 A 1,1 0 0 1 15.5,3.5 V 5.5 A 1,1 0 0 1 14.5,6.5 H 9.5 A 1,1 0 0 1 8.5,5.5 V 3.5 A 1,1 0 0 1 9.5,2.5 Z M 8.5,11.5 H 15.5 M 8.5,15.5 H 13");
    private static readonly Geometry TrayPageIcon = FrozenGeometry(
        "M 3,13 L 6,5 H 18 L 21,13 V 18 A 1.5,1.5 0 0 1 19.5,19.5 H 4.5 A 1.5,1.5 0 0 1 3,18 Z M 3,13 H 8.5 L 10,15 H 14 L 15.5,13 H 21");

    internal void UpdateShelfPageButton()
    {
        AutomationProperties.SetName(ShelfSearchButton, ShelfSearchName);
        if (IsShelfPage && Settings.ShelfStacked() && !ShelfHidesSwitch)
        {
            bool filesFront = ShelfFront == ShelfSide.Files;
            ShelfPageIcon.Data = filesFront ? TrayPageIcon : ClipboardPageIcon;
            string label = filesFront ? Loc.S("mainwindow_shelfarrange.switch_to_clipboard") : Loc.S("mainwindow_shelfarrange.switch_to_file_transfer");
            AutomationProperties.SetName(ShelfPageButton, label);
            ShelfPageButton.ToolTip = label;
            return;
        }
        ShelfPageIcon.Data = Settings.ShelfShown == ShelfShown.Files ? TrayPageIcon : ClipboardPageIcon;
        AutomationProperties.SetName(ShelfPageButton, Settings.ShelfShown switch
        {
            ShelfShown.Clipboard => Loc.S("common.clipboard"),
            ShelfShown.Files => Loc.S("common.file_transfer"),
            _ => Loc.S("mainwindow_shelfarrange.clipboard_and_file_transfer")
        });
        ShelfPageButton.ToolTip = null;
    }

    private string ShelfSearchName => Settings.ShelfShown switch
    {
        ShelfShown.Clipboard => Loc.S("mainwindow_shelfarrange.search_the_clipboard"),
        ShelfShown.Files => Loc.S("mainwindow_shelfarrange.search_the_file_transfer"),
        _ => Loc.S("mainwindow_shelfarrange.search_the_clipboard_and_file_transfer")
    };

    private bool CanQuickSwitchShelf => _expanded && !_preview && IsShelfPage && Settings.ShelfStacked()
        && _shelfDetail is null && _shelfEdit is null && !_dropping && _shelfMenu?.IsOpen != true;

    private FrameworkElement StackedColumns(ShelfLayout layout, List<ClipEntry> visibleClips, List<TransferFile> visibleFiles)
    {
        var front = ShelfFront;
        var shown = _shelfBuiltFront is { } was && _deck is not null && _expanded && !_preview && Animates ? was : front;
        var hover = Look.ColorOf("hover");
        var pressed = Look.ColorOf("pressed");
        var restFill = Color.FromArgb(0, hover.R, hover.G, hover.B);
        var ink = Look.ColorOf("textSecondary");
        var inkLit = Look.ColorOf("textPrimary");
        var faint = Look.ColorOf("textTertiary");
        var faintLit = Look.ColorOf("textSecondary");

        var host = new Grid();
        bool buildClipsNow = shown == ShelfSide.Clipboard || front == ShelfSide.Clipboard;
        bool buildFilesNow = shown == ShelfSide.Files || front == ShelfSide.Files;
        var clips = DeckSideFor(ShelfSide.Clipboard, buildClipsNow ? ClipColumn(layout, visibleClips) : null,
            buildClipsNow ? null : () => ClipColumn(layout, visibleClips), visibleClips.Count, layout, restFill, ink, faint);
        var files = DeckSideFor(ShelfSide.Files, buildFilesNow ? FileColumn(layout, visibleFiles) : null,
            buildFilesNow ? null : () => FileColumn(layout, visibleFiles), visibleFiles.Count, layout, restFill, ink, faint);
        var dividerShift = new TranslateTransform();
        var divider = new Border
        {
            Width = 1, Background = UI.Brush(Look.Hairline), HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 4), CornerRadius = new CornerRadius(1), IsHitTestVisible = false,
            RenderTransform = dividerShift
        };
        var sweepShift = new TranslateTransform();
        var sweepLine = new Border
        {
            Width = 1, Background = UI.Brush(Look.Hairline), HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 4), CornerRadius = new CornerRadius(1), IsHitTestVisible = false,
            Visibility = Visibility.Collapsed, RenderTransform = sweepShift
        };
        host.Children.Add(clips.Body); host.Children.Add(files.Body);
        host.Children.Add(clips.Strip); host.Children.Add(files.Strip);
        host.Children.Add(divider); host.Children.Add(sweepLine);

        var hit = new Border
        {
            Background = Brushes.Transparent, Cursor = Cursors.Hand,
            Width = Math.Max(0, layout.Side - layout.StripOutset + layout.Strip + layout.StripGap)
        };
        var root = new Grid();
        root.Children.Add(host); root.Children.Add(hit);
        var deck = _deck = new Deck
        {
            Host = host, Clips = clips, Files = files, Divider = divider, SweepLine = sweepLine, Hit = hit,
            DividerShift = dividerShift, SweepShift = sweepShift,
            RestFill = restFill, HoverFill = hover, PressedFill = pressed,
            Ink = ink, InkLit = inkLit, Faint = faint, FaintLit = faintLit, Front = shown
        };
        _shelfBuiltFront = front;
        WireDeckHit(deck);
        host.SizeChanged += (_, _) => { if (ReferenceEquals(_deck, deck)) PlaceDeck(); };
        PlaceDeck();
        if (shown != front) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (ReferenceEquals(_deck, deck)) SlideDeck(deck, ShelfFront, Animates); });
        return root;
    }

    private DeckSide DeckSideFor(ShelfSide side, FrameworkElement? column, Func<FrameworkElement>? buildBody, int count, ShelfLayout layout, Color restFill, Color ink, Color faint)
    {
        bool left = side == ShelfSide.Clipboard, compact = layout.Tier == ShelfTier.Compact;
        string name = left ? Loc.S("common.clipboard") : Loc.S("mainwindow_shelfarrange.files");
        string full = left ? Loc.S("common.clipboard") : Loc.S("common.file_transfer");
        double iconSize = compact ? 15 : 16, nameSize = layout.Tier switch { ShelfTier.Compact => 11.5, ShelfTier.Standard => 12, _ => 12.5 };
        double countSize = layout.Aux, gap = compact ? 2 : 4, bottomPad = compact ? 4 : 6;
        var fillBrush = new SolidColorBrush(restFill);
        var inkBrush = new SolidColorBrush(ink);
        var faintBrush = new SolidColorBrush(faint);

        var iconGlyph = new Viewbox
        {
            Width = iconSize, Height = iconSize, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = new Canvas { Width = 24, Height = 24, Children = { new Path { Data = left ? ClipboardPageIcon : TrayPageIcon, Stroke = inkBrush, StrokeThickness = 1.7,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round } } }
        };
        var iconBox = new Grid { Height = layout.Header, HorizontalAlignment = HorizontalAlignment.Center, Children = { iconGlyph } };

        FrameworkElement label; double length;
        if (name.Any(letter => letter >= 0x2E80))
        {
            double step = nameSize + (compact ? 1 : 2);
            var letters = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            foreach (char letter in name)
                letters.Children.Add(new BrowserLabel { Text = letter.ToString(), FontFamily = UI.PanelFont, FontSize = nameSize, FontWeight = FontWeights.SemiBold, Foreground = inkBrush,
                    TextAlignment = TextAlignment.Center, Height = step, LineHeight = step, LineStackingStrategy = LineStackingStrategy.BlockLineHeight });
            label = letters; length = step * name.Length;
        }
        else
        {
            label = new BrowserLabel { Text = name, FontFamily = UI.PanelFont, FontSize = nameSize, FontWeight = FontWeights.SemiBold, Foreground = inkBrush,
                HorizontalAlignment = HorizontalAlignment.Center, LayoutTransform = new RotateTransform(90) };
            length = Math.Ceiling(TextWidth(name, nameSize, FontWeights.SemiBold));
        }
        label.Margin = new Thickness(0, gap, 0, 0); label.VerticalAlignment = VerticalAlignment.Top;

        var number = new BrowserLabel { Text = count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture), FontFamily = UI.PanelFont, FontSize = countSize, Foreground = faintBrush,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, compact ? 4 : 6, 0, 0) };
        Typography.SetNumeralAlignment(number, FontNumeralAlignment.Tabular);

        var parts = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(iconBox, System.Windows.Controls.Dock.Top);
        DockPanel.SetDock(number, System.Windows.Controls.Dock.Bottom);
        parts.Children.Add(iconBox); parts.Children.Add(number); parts.Children.Add(label);

        bool onLeft = left || Settings.ShelfSameSideStack;
        var strip = new Border
        {
            Width = layout.Strip, CornerRadius = new CornerRadius(Look.Corner(8)), Background = fillBrush,
            Padding = new Thickness(0, 0, 0, bottomPad), Child = parts, IsHitTestVisible = false,
            HorizontalAlignment = onLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            Margin = onLeft ? new Thickness(-layout.StripOutset, 0, 0, 0) : new Thickness(0, 0, -layout.StripOutset, 0)
        };
        var body = new Border { Child = column, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(strip, Loc.S("mainwindow_shelfarrange.switch_to", full));
        return new DeckSide
        {
            Side = side, Body = body, Strip = strip, IconBox = iconBox, Count = number,
            Fill = fillBrush, Ink = inkBrush, Faint = faintBrush,
            BottomPad = bottomPad, Gap = gap, IconBoxHeight = layout.Header, NameLength = length, CountSize = Math.Ceiling(countSize * 1.35), Counted = count > 0,
            BuildBody = buildBody
        };
    }

    private static void EnsureDeckSideBuilt(DeckSide side)
    {
        if (side.Body.Child is null && side.BuildBody is { } build)
        {
            side.BuildBody = null;
            side.Body.Child = build();
        }
    }

    private void ShowStrip(Deck deck, DeckSide side, bool lit, bool down = false)
    {
        Tone(side.Fill, down ? deck.PressedFill : lit ? deck.HoverFill : deck.RestFill, 120);
        Tone(side.Ink, lit ? deck.InkLit : deck.Ink, 120);
        Tone(side.Faint, lit ? deck.FaintLit : deck.Faint, 120);
    }
    private void Tone(SolidColorBrush brush, Color to, double milliseconds)
    {
        if (Animates) brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = DeckFade });
        else { brush.BeginAnimation(SolidColorBrush.ColorProperty, null); brush.Color = to; }
    }

    private void WireDeckHit(Deck deck)
    {
        var hit = deck.Hit;
        bool pressed = false;
        bool Live() => ReferenceEquals(_deck, deck) && !_dropping && _shelfEdit is null;
        ShelfSide Other() => deck.Front == ShelfSide.Clipboard ? ShelfSide.Files : ShelfSide.Clipboard;
        hit.MouseEnter += (_, _) => { if (Live()) ShowStrip(deck, deck.Behind, true); };
        hit.MouseLeave += (_, _) => { pressed = false; if (ReferenceEquals(_deck, deck)) ShowStrip(deck, deck.Behind, false); };
        hit.MouseWheel += (_, e) =>
        {
            if (!Settings.ShelfStripWheelSwitch || !Live() || !_expanded || _preview) return;
            e.Handled = true;
            if (StripWheel(e.Delta)) BringForward(ShelfFront == ShelfSide.Clipboard ? ShelfSide.Files : ShelfSide.Clipboard);
        };
        hit.MouseLeftButtonDown += (_, e) =>
        {
            if (!Live()) return;
            e.Handled = true; pressed = true;
            ShowStrip(deck, deck.Behind, true, down: true);
        };
        hit.MouseLeftButtonUp += (_, e) =>
        {
            if (!pressed) return;
            e.Handled = true; pressed = false;
            if (Live()) BringForward(Other());
        };
        hit.MouseRightButtonUp += (_, e) => e.Handled = true;
    }

    private void SwitchTitle(TextBlock title, ShelfSide side)
    {
        string other = side == ShelfSide.Clipboard ? Loc.S("common.file_transfer") : Loc.S("common.clipboard");
        title.Cursor = Cursors.Hand;
        AutomationProperties.SetName(title, Loc.S("mainwindow_shelfarrange.switch_to", other));
        title.MouseLeftButtonDown += (_, e) => e.Handled = true;
        title.MouseLeftButtonUp += (_, e) => { e.Handled = true; BringForward(side == ShelfSide.Clipboard ? ShelfSide.Files : ShelfSide.Clipboard); };
    }

    private bool StripWheel(int delta)
    {
        long now = Environment.TickCount64;
        int step = _stripScroll.Feed(delta, DateTimeOffset.UtcNow);
        if (delta % Mouse.MouseWheelDeltaForOneLine != 0) _stripTouchpadUntil = now + (long)HorizontalSwipe.Quiet.TotalMilliseconds;
        return now < _stripTouchpadUntil ? step != 0 : delta != 0;
    }

    private void BringForward(ShelfSide side)
    {
        if (ShelfFront == side) return;
        CloseMenu();
        _shelfFront = side; _picked.Clear();
        UpdateShelfPageButton();
        if (_deck is { } deck && _expanded && !_preview) { _shelfBuiltFront = side; SlideDeck(deck, side, Animates); }
        else RenderShelf();
    }

    private bool IsOverShelfTextInput(DependencyObject? source)
    {
        for (var at = source; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is TextBoxBase) return true;
        return false;
    }

    private void ShelfPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || !CanQuickSwitchShelf || !Settings.ShelfMiddleSwitch) return;
        if (e.OriginalSource is DependencyObject source && (IsOverShelfTextInput(source) || Toolbar.IsAncestorOf(source))) return;
        e.Handled = true;
        BringForward(ShelfFront == ShelfSide.Clipboard ? ShelfSide.Files : ShelfSide.Clipboard);
    }

    private void ShelfPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || !CanQuickSwitchShelf || !Settings.ShelfMiddleSwitch) return;
        if (e.OriginalSource is DependencyObject source && (IsOverShelfTextInput(source) || Toolbar.IsAncestorOf(source))) return;
        e.Handled = true;
    }

    private bool ShelfWheelSwipe(int delta)
    {
        if (!CanQuickSwitchShelf || !Settings.ShelfSwipeSwitch || !ScreenBounds(Island).Contains(WindowsHost.Cursor())) return false;
        if (_shelfSwipe.Feed(delta, DateTimeOffset.UtcNow) != 0) BringForward(ShelfFront == ShelfSide.Clipboard ? ShelfSide.Files : ShelfSide.Clipboard);
        return true;
    }

    private void PlaceDeck()
    {
        if (_deck is not { } deck) return;
        EnsureDeckSideBuilt(deck.SideOf(deck.Front));
        var layout = _shelfLayout;
        bool sameSide = Settings.ShelfSameSideStack;
        double inner = deck.Host.ActualWidth > 0 ? deck.Host.ActualWidth : Math.Max(0, ContentCanvas.Width - 2 * layout.Side);
        double height = deck.Host.ActualHeight;
        double contentWidth = Math.Max(0, inner - layout.Peek);
        var (leftDivX, rightDivX) = ShelfDeck.Dividers(inner, layout.Strip, layout.StripOutset, layout.StripGap);

        foreach (var side in new[] { deck.Clips, deck.Files })
        {
            bool front = side.Side == deck.Front;
            side.Body.Width = contentWidth;
            side.Body.HorizontalAlignment = sameSide || side.Side == ShelfSide.Files ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            side.Body.IsHitTestVisible = front;
            Panel.SetZIndex(side.Body, front ? 1 : 0);
            if (height > 0)
            {
                var (icon, count) = ShelfDeck.StripParts(height, side.BottomPad, side.Gap, side.IconBoxHeight, side.NameLength, side.CountSize);
                side.IconBox.Visibility = icon ? Visibility.Visible : Visibility.Collapsed;
                side.Count.Visibility = count && side.Counted ? Visibility.Visible : Visibility.Collapsed;
            }
            if (deck.Moving) continue;
            side.Body.Clip = null;
            side.Body.Visibility = front ? Visibility.Visible : Visibility.Collapsed;
            side.Strip.BeginAnimation(UIElement.OpacityProperty, null);
            side.Strip.Opacity = front ? 0 : 1;
            side.Strip.Visibility = front ? Visibility.Collapsed : Visibility.Visible;
            if (front)
            {
                side.Fill.BeginAnimation(SolidColorBrush.ColorProperty, null); side.Fill.Color = deck.RestFill;
                side.Ink.BeginAnimation(SolidColorBrush.ColorProperty, null); side.Ink.Color = deck.Ink;
                side.Faint.BeginAnimation(SolidColorBrush.ColorProperty, null); side.Faint.Color = deck.Faint;
            }
        }
        bool right = !sameSide && deck.Front == ShelfSide.Clipboard;
        if (!deck.Moving)
        {
            deck.DividerShift.BeginAnimation(TranslateTransform.XProperty, null);
            deck.DividerShift.X = right ? rightDivX : leftDivX;
            deck.SweepShift.BeginAnimation(TranslateTransform.XProperty, null);
            deck.SweepLine.BeginAnimation(UIElement.OpacityProperty, null);
            deck.SweepLine.Visibility = Visibility.Collapsed;
        }
        var margin = ShelfContent.Margin;
        deck.Hit.Width = Math.Max(0, layout.Side - layout.StripOutset + layout.Strip + layout.StripGap);
        deck.Hit.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        deck.Hit.Margin = new Thickness(right ? 0 : -margin.Left, -margin.Top, right ? -margin.Right : 0, -margin.Bottom);
        AutomationProperties.SetName(deck.Hit, AutomationProperties.GetName(deck.Behind.Strip));
    }

    private void SlideDeck(Deck deck, ShelfSide front, bool animate)
    {
        var previous = deck.Front;
        deck.Front = front;
        EnsureDeckSideBuilt(deck.SideOf(front));
        int slide = ++deck.Slide;
        if (!animate || !_expanded || _preview) { deck.Moving = false; PlaceDeck(); return; }
        deck.Moving = true;
        PlaceDeck();

        var layout = _shelfLayout;
        bool sameSide = Settings.ShelfSameSideStack;
        double inner = deck.Host.ActualWidth > 0 ? deck.Host.ActualWidth : Math.Max(0, ContentCanvas.Width - 2 * layout.Side);
        double clipH = (deck.Host.ActualHeight > 0 ? deck.Host.ActualHeight : Math.Max(140, ContentCanvas.Height)) + 24;
        double contentWidth = Math.Max(0, inner - layout.Peek);
        var (leftDivX, rightDivX) = ShelfDeck.Dividers(inner, layout.Strip, layout.StripOutset, layout.StripGap);
        TimeSpan swap = TimeSpan.FromSeconds(ShelfDeck.SwapSeconds), fade = TimeSpan.FromSeconds(ShelfDeck.FadeSeconds);

        var incoming = deck.SideOf(front);
        var outgoing = deck.SideOf(previous == front ? (front == ShelfSide.Clipboard ? ShelfSide.Files : ShelfSide.Clipboard) : previous);
        incoming.Body.Visibility = Visibility.Visible;
        outgoing.Body.Visibility = Visibility.Visible;

        ShowStrip(deck, incoming, false);
        ShowStrip(deck, outgoing, false);

        void Finish()
        {
            if (!ReferenceEquals(_deck, deck) || deck.Slide != slide) return;
            deck.Moving = false;
            PlaceDeck();
            if (deck.Hit.IsMouseOver) ShowStrip(deck, deck.Behind, true);
        }

        if (sameSide)
        {
            double leftPad = layout.StripGap + 1;
            double totalSweep = contentWidth + leftPad + 8;
            var inClip = new RectangleGeometry(new Rect(-leftPad, -12, 0, clipH));
            var outClip = new RectangleGeometry(new Rect(-leftPad, -12, totalSweep, clipH));
            incoming.Body.Clip = inClip;
            outgoing.Body.Clip = outClip;

            var inAnim = new RectAnimation(new Rect(-leftPad, -12, 0, clipH), new Rect(-leftPad, -12, totalSweep, clipH), swap) { EasingFunction = DeckEase };
            var outAnim = new RectAnimation(new Rect(-leftPad, -12, totalSweep, clipH), new Rect(contentWidth + 8, -12, 0, clipH), swap) { EasingFunction = DeckEase };
            inAnim.Completed += (_, _) => Finish();
            inClip.BeginAnimation(RectangleGeometry.RectProperty, inAnim);
            outClip.BeginAnimation(RectangleGeometry.RectProperty, outAnim);

            deck.DividerShift.BeginAnimation(TranslateTransform.XProperty, null);
            deck.DividerShift.X = leftDivX;
            deck.SweepLine.Visibility = Visibility.Visible;
            deck.SweepLine.BeginAnimation(UIElement.OpacityProperty, null);
            deck.SweepLine.Opacity = 1;
            deck.SweepShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(leftDivX, inner + 8, swap) { EasingFunction = DeckEase });
            deck.SweepLine.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(80)) { BeginTime = TimeSpan.FromMilliseconds(200), EasingFunction = DeckFade });

            incoming.Strip.Visibility = Visibility.Visible;
            outgoing.Strip.Visibility = Visibility.Visible;
            incoming.Strip.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, fade) { EasingFunction = DeckFade });
            outgoing.Strip.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, fade) { EasingFunction = DeckFade });
        }
        else
        {
            double fromX = front == ShelfSide.Clipboard ? leftDivX : rightDivX;
            double toX = front == ShelfSide.Clipboard ? rightDivX : leftDivX;
            double startX = deck.DividerShift.X is >= 0 and <= 20000 && Math.Abs(deck.DividerShift.X - toX) > 1 ? Math.Clamp(deck.DividerShift.X, leftDivX, rightDivX) : fromX;

            deck.SweepLine.Visibility = Visibility.Collapsed;
            var divAnim = new DoubleAnimation(startX, toX, swap) { EasingFunction = DeckEase };
            divAnim.Completed += (_, _) => Finish();
            deck.DividerShift.BeginAnimation(TranslateTransform.XProperty, divAnim);

            Rect clipFrom, clipTo, fileFrom, fileTo;
            if (front == ShelfSide.Clipboard)
            {
                clipFrom = new Rect(startX, -12, 0, clipH);
                clipTo = new Rect(-8, -12, rightDivX + 8, clipH);
                fileFrom = new Rect(startX - layout.Peek, -12, Math.Max(0, contentWidth + 8 - (startX - layout.Peek)), clipH);
                fileTo = new Rect(rightDivX - layout.Peek, -12, 0, clipH);
            }
            else
            {
                clipFrom = new Rect(-8, -12, Math.Max(0, startX + 8), clipH);
                clipTo = new Rect(leftDivX, -12, 0, clipH);
                fileFrom = new Rect(startX - layout.Peek, -12, 0, clipH);
                fileTo = new Rect(leftDivX - layout.Peek, -12, Math.Max(0, contentWidth + 8 - (leftDivX - layout.Peek)), clipH);
            }
            var clipsClip = new RectangleGeometry(clipFrom);
            var filesClip = new RectangleGeometry(fileFrom);
            deck.Clips.Body.Clip = clipsClip;
            deck.Files.Body.Clip = filesClip;
            clipsClip.BeginAnimation(RectangleGeometry.RectProperty, new RectAnimation(clipFrom, clipTo, swap) { EasingFunction = DeckEase });
            filesClip.BeginAnimation(RectangleGeometry.RectProperty, new RectAnimation(fileFrom, fileTo, swap) { EasingFunction = DeckEase });

            incoming.Strip.Visibility = Visibility.Visible;
            outgoing.Strip.Visibility = Visibility.Visible;
            incoming.Strip.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, fade) { EasingFunction = DeckFade });
            outgoing.Strip.Opacity = 0;
            outgoing.Strip.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, fade) { BeginTime = swap - fade, EasingFunction = DeckFade });
        }
    }
}
