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
    private const double DividerGrip = 12;
    private const string BinIcon = "M 2.5,4.5 H 13.5 M 6,4.5 V 3 H 10 V 4.5 M 4,4.5 L 4.7,13.5 H 11.3 L 12,4.5 M 6.8,7 V 11 M 9.2,7 V 11";
    private ContextMenu? _shelfMenu;
    private PointerPressObserver? _shelfMenuPress;
#if !ENABLE_CLIPBOARD
    private IntPtr _typingTarget;
#endif

    private void BeginTyping(Control? box)
    {
        if (box is null) return;
        var foreground = PasteInput.Foreground;
        if (PasteInput.IsOther(foreground))
        {
#if ENABLE_CLIPBOARD
            _app.Shelf.TypingTarget = foreground;
#else
            _typingTarget = foreground;
#endif
        }
        Activate();
        HoldKeyboard();
#if ENABLE_CLIPBOARD
        TraceTyping(box, foreground);
#endif
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => { HoldKeyboard(); box.Focus(); Keyboard.Focus(box); if (box is TextBox text) text.CaretIndex = text.Text.Length; });
    }

    private void HoldKeyboard()
    {
        if (ThreadFocus.Restore(new WindowInteropHelper(this).Handle)) PlannerTrace.Note("keyboard focus was with no window; given to the panel");
    }

    private void TakeKeyboardOnClick(Control box) => box.PreviewMouseLeftButtonDown += (_, _) => { if (!IsActive || !box.IsKeyboardFocusWithin) BeginTyping(box); };

    private void EndTyping()
    {
        if (PanelKeys.Holding)
        {
            Dispatcher.BeginInvoke(() => { if (PanelKeys.Holding && _expanded) Keyboard.Focus(ShelfSearchButton.IsVisible ? ShelfSearchButton : PageButton(CurrentPage)); },
                System.Windows.Threading.DispatcherPriority.Input);
            return;
        }
#if ENABLE_CLIPBOARD
        var target = _app.Shelf.TypingTarget;
#else
        var target = _typingTarget;
#endif
        if (IsActive && PasteInput.IsOther(target)) { PlannerTrace.Note("keyboard given back", stack: true); PasteInput.Activate(target); }
    }

    internal static T PassWheel<T>(T viewer) where T : ScrollViewer
    {
        viewer.AddHandler(MouseWheelEvent, new MouseWheelEventHandler((_, e) => { if (viewer.ScrollableHeight < 1) e.Handled = false; }), true);
        return viewer;
    }

    private static double FixedFace(double scale, params double[] widths)
    {
        var shown = widths.Where(width => width > 0).ToArray();
        return shown.Sum() + Math.Max(0, shown.Length - 1) * CompactMusicLayout.Gap(scale);
    }

    private static Geometry FrozenGeometry(string data) { var g = Geometry.Parse(data); g.Freeze(); return g; }

    private static class MenuIcons
    {
        public const string Paste = "M 4.5,2.5 H 11.5 A 1.5,1.5 0 0 1 13,4 V 13 A 1.5,1.5 0 0 1 11.5,14.5 H 4.5 A 1.5,1.5 0 0 1 3,13 V 4 A 1.5,1.5 0 0 1 4.5,2.5 Z M 6,2.5 H 10 V 4.5 H 6 Z";
        public const string PlainText = "M 3,3.5 H 13 M 8,3.5 V 13.5 M 6,13.5 H 10";
        public const string Copy = "M 6.5,5 H 12 A 1.5,1.5 0 0 1 13.5,6.5 V 12 A 1.5,1.5 0 0 1 12,13.5 H 6.5 A 1.5,1.5 0 0 1 5,12 V 6.5 A 1.5,1.5 0 0 1 6.5,5 Z M 11,5 V 3.5 A 1,1 0 0 0 10,2.5 H 3.5 A 1,1 0 0 0 2.5,3.5 V 10 A 1,1 0 0 0 3.5,11 H 5";
        public const string Details = "M 4.5,2.5 H 11.5 A 2,2 0 0 1 13.5,4.5 V 11.5 A 2,2 0 0 1 11.5,13.5 H 4.5 A 2,2 0 0 1 2.5,11.5 V 4.5 A 2,2 0 0 1 4.5,2.5 Z M 5.5,6 H 10.5 M 5.5,8.5 H 10.5 M 5.5,11 H 8.5";
        public const string Edit = "M 10.5,2.5 L 13.5,5.5 L 6,13 H 3 V 10 Z";
        public const string Category = "M 2.5,2.5 H 7.7 L 13.7,8.5 L 8.5,13.7 L 2.5,7.7 Z M 4.3,5.3 A 1,1 0 1 1 6.3,5.3 A 1,1 0 1 1 4.3,5.3";
        public const string Delete = "M 2.5,4.5 H 13.5 M 6,4.5 V 3 H 10 V 4.5 M 4,4.5 L 4.7,13.5 H 11.3 L 12,4.5";
        public const string Open = "M 9,2.5 H 13.5 V 7 M 13.5,2.5 L 7.5,8.5 M 11.5,9.5 V 12.5 A 1,1 0 0 1 10.5,13.5 H 3.5 A 1,1 0 0 1 2.5,12.5 V 5.5 A 1,1 0 0 1 3.5,4.5 H 6.5";
        public const string Folder = "M 2,4.5 A 1,1 0 0 1 3,3.5 H 6.2 L 7.7,5 H 13 A 1,1 0 0 1 14,6 V 12 A 1,1 0 0 1 13,13 H 3 A 1,1 0 0 1 2,12 Z";
        public const string FilePath = "M 6.5,9.5 L 9.5,6.5 M 7,4.5 L 8,3.5 A 2.8,2.8 0 0 1 12,7.5 L 11,8.5 M 9,11.5 L 8,12.5 A 2.8,2.8 0 0 1 4,8.5 L 5,7.5";
        public const string Remove = "M 2.5,8 A 5.5,5.5 0 1 1 13.5,8 A 5.5,5.5 0 1 1 2.5,8 Z M 5.5,8 H 10.5";
        public const string Share = "M 8,2.5 V 10 M 5.5,5 L 8,2.5 L 10.5,5 M 3.5,8 V 12.5 A 1,1 0 0 0 4.5,13.5 H 11.5 A 1,1 0 0 0 12.5,12.5 V 8";
    }

    private ContextMenu NewMenu() => new() { Style = (Style)FindResource("ShelfMenu") };

    private MenuItem Item(string label, Action act, string? icon = null, string? hint = null, bool danger = false, bool? check = null, bool enabled = true, string? dot = null, bool star = false,
        FrameworkElement? glyph = null)
    {
        string color = danger ? Look.Hex("danger") : Look.Primary;
        var header = new DockPanel { LastChildFill = true };
        void Lead(FrameworkElement part) { DockPanel.SetDock(part, System.Windows.Controls.Dock.Left); header.Children.Add(part); }
        if (check is { } chosen)
            Lead(new Path { Data = CachedGeometry("M 1.5,5.2 L 4,7.7 L 8.5,2.5"), Stroke = UI.Brush(Look.Primary), StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round, Width = 10, Height = 10, Margin = new Thickness(1, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = chosen ? Visibility.Visible : Visibility.Hidden });
        if (icon is not null) Lead(MenuGlyph(icon, danger ? color : Look.Secondary));
        if (glyph is not null) Lead(glyph);
        if (star) { var mark = StarGlyph(10, Look.Secondary, filled: false); mark.Margin = new Thickness(0, 0, 7, 0); mark.VerticalAlignment = VerticalAlignment.Center; Lead(mark); }
        if (dot is not null) Lead(new Ellipse { Width = 7, Height = 7, Fill = UI.Brush(dot), Margin = new Thickness(1, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
        var text = new BrowserLabel { Text = label, Foreground = UI.Brush(color), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        header.Children.Add(text);
        var item = new MenuItem { Style = (Style)FindResource("ShelfMenuItem"), Header = header, InputGestureText = hint ?? "", IsEnabled = enabled, ToolTip = label };
        item.ToolTipOpening += (_, e) => { if (!UI.IsCut(text)) e.Handled = true; };
        AutomationProperties.SetName(item, label);
        if (check == true) AutomationProperties.SetItemStatus(item, Loc.S("common.selected"));
        item.Click += (_, e) => { e.Handled = true; CloseMenu(); act(); };
        item.MouseEnter += (_, _) =>
        {
            if (item.Parent is ItemsControl owner)
                foreach (var other in owner.Items.OfType<MenuItem>().Where(other => other != item && other.IsSubmenuOpen)) other.IsSubmenuOpen = false;
        };
        return item;
    }

    private MenuItem Submenu(string label, string icon, IEnumerable<object> items)
    {
        var header = new DockPanel { LastChildFill = true };
        var glyph = MenuGlyph(icon, Look.Secondary); DockPanel.SetDock(glyph, System.Windows.Controls.Dock.Left); header.Children.Add(glyph);
        header.Children.Add(new BrowserLabel { Text = label, Foreground = UI.Brush(Look.Primary), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var item = new MenuItem { Style = (Style)FindResource("ShelfMenuItem"), Header = header };
        AutomationProperties.SetName(item, label);
        foreach (var child in items) item.Items.Add(child);
        item.MouseEnter += (_, _) => { if (!item.IsSubmenuOpen) item.IsSubmenuOpen = true; };
        return item;
    }

    private static Path MenuGlyph(string data, string color) => new()
    {
        Data = CachedGeometry(data), Stroke = UI.Brush(color), StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
        Width = 16, Height = 16, LayoutTransform = new ScaleTransform(.875, .875), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center
    };

    private Separator Separator() => new() { Style = (Style)FindResource("ShelfMenuSeparator") };

    private void CloseMenu()
    {
        _shelfMenuPress?.Dispose();
        _shelfMenuPress = null;
        if (_shelfMenu is { IsOpen: true } menu) menu.IsOpen = false;
    }

    private void OpenMenu(ContextMenu menu, FrameworkElement target, bool atPointer = false, bool alignRight = false)
    {
        CloseMenu();
        _shelfMenu = menu;
        menu.PlacementTarget = target;
        menu.Placement = atPointer ? PlacementMode.MousePoint : PlacementMode.Bottom;
        double scale = atPointer ? _scale : 1;
        menu.HorizontalOffset = -12 * scale;
        menu.VerticalOffset = (atPointer ? -12 : 4 - 12) * scale;
        if (alignRight && !atPointer)
        {
            menu.Placement = PlacementMode.Custom;
            menu.HorizontalOffset = menu.VerticalOffset = 0;
            menu.CustomPopupPlacementCallback = (popup, button, _) =>
            {
                double k = target.ActualWidth > 0 ? button.Width / target.ActualWidth : 1;
                return [new CustomPopupPlacement(new Point(button.Width - popup.Width + 12 * k, button.Height + (4 - 12) * k), PopupPrimaryAxis.Horizontal)];
            };
        }
        UI.Scale(menu, _scale);
        var press = new PointerPressObserver(Dispatcher, point => { if (menu.IsOpen && !WindowsHost.OwnWindowAt(point)) menu.IsOpen = false; });
        _shelfMenuPress = press;
        menu.Closed += (_, _) =>
        {
            press.Dispose();
            if (ReferenceEquals(_shelfMenuPress, press)) _shelfMenuPress = null;
            if (ReferenceEquals(_shelfMenu, menu)) _shelfMenu = null;
            Dispatcher.BeginInvoke(() => { if (_expanded && !_pointerInside && !ShelfHolds) PointerChanged(false); });
        };
        menu.IsOpen = true;
    }

    private static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, Microsoft YaHei UI");
    private static readonly FontFamily MonoAsciiFont = new("Cascadia Mono, Consolas");
    private static readonly Dictionary<string, Geometry> GlyphCache = new(StringComparer.Ordinal);
    private static Geometry CachedGeometry(string data)
    {
        if (!GlyphCache.TryGetValue(data, out var geometry))
        {
            geometry = Geometry.Parse(data);
            geometry.Freeze();
            GlyphCache[data] = geometry;
        }
        return geometry;
    }

    private static TextBlock Label(string text, double size, string color, HorizontalAlignment align, double top = 0, double left = 0) => new BrowserLabel()
    {
        Text = text, FontFamily = UI.PanelFont, FontSize = size, Foreground = UI.Brush(color), HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(left, top, 0, 0)
    };

    private static readonly Dictionary<(string Font, int Weight), Typeface> TypefaceCache = [];
    private double TextWidth(string text, double size, FontWeight weight, FontFamily? font = null)
    {
        var family = font ?? UI.PanelFont;
        var key = (family.Source ?? "", weight.ToOpenTypeWeight());
        if (!TypefaceCache.TryGetValue(key, out var typeface))
        {
            if (TypefaceCache.Count > 64) TypefaceCache.Clear();
            typeface = new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal);
            TypefaceCache[key] = typeface;
        }
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface,
            size, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        return formatted.WidthIncludingTrailingWhitespace;
    }

    private const string StarData = "M 8,1.8 L 9.9,5.7 L 14.2,6.3 L 11.1,9.3 L 11.8,13.6 L 8,11.6 L 4.2,13.6 L 4.9,9.3 L 1.8,6.3 L 6.1,5.7 Z";
    private static Path StarGlyph(double size, string color, bool filled) => new()
    {
        Data = CachedGeometry(StarData), Stroke = UI.Brush(color), StrokeThickness = 1.3, StrokeLineJoin = PenLineJoin.Round, Fill = filled ? UI.Brush(color) : null,
        Stretch = Stretch.Uniform, Width = size, Height = size
    };

    private Button PillButton(string text, bool primary, Action click)
    {
        var label = new BrowserLabel { Text = text, FontFamily = UI.PanelFont, FontSize = 12, FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = primary ? UI.Brush(Look.Hex("surface")) : UI.Brush(Look.Primary), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var face = new Border { Height = 26, CornerRadius = new CornerRadius(Look.Corner(13)), Padding = new Thickness(12, 0, 12, 0), Child = label,
            Background = primary ? UI.Brush(Look.Primary) : UI.Brush(Look.FillSelected) };
        var button = new Button { Content = face, Cursor = Cursors.Hand, Focusable = false, Padding = new Thickness(0), BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        button.Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        Feedback.SetOwnHover(button, true);
        button.MouseEnter += (_, _) => face.Opacity = .86;
        button.MouseLeave += (_, _) => face.Opacity = 1;
        button.Click += (_, e) => { e.Handled = true; click(); };
        button.MouseRightButtonUp += (_, e) => e.Handled = true;
        AutomationProperties.SetName(button, text);
        return button;
    }

    private AppSettings SettingsWith(Action<AppSettings> change)
    {
        var copy = Settings.Copy();
        change(copy);
        return copy;
    }
}
