using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using Microsoft.Win32;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow : Window, IKeepsAppFonts
{
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new TitledWindowPeer(this);
    private SettingsPalette _palette = new(false);
    private string Surface => _palette.Surface;
    private string Sidebar => _palette.Sidebar;
    private string Divider => _palette.Divider;
    private string Inset => _palette.Inset;
    private string TextPrimary => _palette.Primary;
    private string TextSecondary => _palette.Secondary;
    private string TextTertiary => _palette.Tertiary;
    private readonly App _app;
    private readonly StackPanel _navigation = new();
    private readonly StackPanel _content = new();
    private readonly TextBlock _status = new BrowserLabel() { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
    private ScrollViewer _scroll = null!;
    private static string[] _pages => [Loc.S("settingswindow.general"), Loc.S("common.collapsed_view"), Loc.S("settingsnotices.expanded_view"),
        Loc.S("settingswindow.quotas_and_usage"), Loc.S("settingswindow.model_prices"), Loc.S("settingswindow.style"), Loc.S("settingsmusic.players"), Loc.S("settingswindow.about_edgebar"), Loc.S("settingswindow.panel_theme"), Loc.S("settingswindow.display_and_readings"), Loc.S("settingswindow.enhanced_sensors"), Loc.S("settingswindow.shortcuts_2"), Loc.S("settingswindow.display_and_devices"),
        Loc.S("common.clipboard"), Loc.S("common.file_transfer"), Loc.S("settingswindow.quick_actions"), Loc.S("settingswindow.displays_and_profiles"), Loc.S("settingswindow.page_layout"), "", Loc.S("common.general"), Loc.S("noticefamilies.apps"), Loc.S("noticefamilies.agents"), Loc.S("settingsbackup.mailboxes"), Loc.S("settingswindow.events_and_to_dos"), Loc.S("common.weather")];
    private static readonly int[] PageOrder =
    [
        0, 1, 2, ThemePage, HotkeysPage, ProfilesPage, 3, 4, 5, 6, MusicGesturesPage, MonitorSettingsPage, SensorsPage,
#if ENABLE_CLIPBOARD
        ShelfLayoutSettingsPage, ClipboardSettingsPage, TransferSettingsPage,
#endif
        DevicesSettingsPage, NoticesSettingsPage, NoticeAppsSettingsPage, AgentsSettingsPage,
#if ENABLE_MAIL
        MailSettingsPage,
#endif
        AgendaSettingsPage, WeatherSettingsPage, 7
    ];
    private int _page;
    private bool _preview;
    private StackPanel? _appRows;
    public FrameworkElement RootVisual { get; private set; } = null!;
    private AppSettings S => _app.Settings;
    private event Action? PaletteChanged;

    public static string StyleName(CompactStyle style) => style switch { CompactStyle.Notch => Loc.S("settingswindow.notch"), CompactStyle.Capsule => Loc.S("settingswindow.capsule"), _ => Loc.S("settingswindow.indicator") };
    public static string BehaviorName(WindowBehavior behavior) => behavior switch { WindowBehavior.Normal => Loc.S("settingswindow.keep_style"), WindowBehavior.PassThrough => Loc.S("settingswindow.pass_through"),
        WindowBehavior.Line => Loc.S("settingswindow.as_indicator"), _ => Loc.S("settingswindow.hide") };

    private const double DefaultWidth = 960, DefaultHeight = 780;
    private (double Width, double Height) FitMinimumSize(Rect work, double scale)
    {
        double fitWidth = work.Width / scale - 24, fitHeight = work.Height / scale - 24;
        MinWidth = Math.Min(840, fitWidth); MinHeight = Math.Min(640, fitHeight);
        return (fitWidth, fitHeight);
    }
    internal void RememberSize()
    {
        var size = WindowState == WindowState.Normal ? new Size(ActualWidth, ActualHeight) : RestoreBounds.Size;
        if (size.IsEmpty || size.Width <= 0 || size.Height <= 0) return;
        bool maximized = WindowState == WindowState.Maximized;
        if (S.SettingsWindowWidth == size.Width && S.SettingsWindowHeight == size.Height && S.SettingsWindowMaximized == maximized) return;
        Change(s => { s.SettingsWindowWidth = size.Width; s.SettingsWindowHeight = size.Height; s.SettingsWindowMaximized = maximized; });
    }
    public SettingsWindow(App app)
    {
        _app = app;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/EdgeBar;component/SettingsResources.xaml", UriKind.Relative) });
        using (OwnFonts()) Fonts.Publish(Resources);
        Style =(Style)FindResource(typeof(Window));
        var (_, work, scale) = Native.WindowsHost.CursorScreen();
        var (fitWidth, fitHeight) = FitMinimumSize(work, scale);
        Width = Math.Clamp(S.SettingsWindowWidth ?? DefaultWidth, MinWidth, fitWidth);
        Height = Math.Clamp(S.SettingsWindowHeight ?? DefaultHeight, MinHeight, fitHeight);
        IntPtr monitor = IntPtr.Zero;
        void ScreenMaybeChanged()
        {
            if (PresentationSource.FromVisual(this) is null) return;
            var screen = Native.WindowsHost.WindowScreen(this);
            if (screen.Monitor == monitor) return;
            monitor = screen.Monitor; FitMinimumSize(screen.Work, screen.Scale);
        }
        SourceInitialized += (_, _) => ScreenMaybeChanged();
        LocationChanged += (_, _) => ScreenMaybeChanged();
        DpiChanged += (_, e) => { if (e.OldDpi.DpiScaleX == e.NewDpi.DpiScaleX) return; monitor = IntPtr.Zero; ScreenMaybeChanged(); };
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (S.SettingsWindowMaximized) WindowState = WindowState.Maximized;
        Closing += (_, _) => { if (!_app.Exiting) RememberSize(); };
        UseLayoutRounding = true; SnapsToDevicePixels = true;
        Native.SettingsChrome.Apply(this);
        SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(this, _palette.Dark);
        SystemEvents.UserPreferenceChanged += SystemThemeChanged;
        Deactivated += (_, _) => { EndAppDrag(false); QueuePreviewDismissal(); };
        Activated += (_, _) => _refreshSensors?.Invoke();
        SensorOperationChanged += RefreshSensorSettings;
        Closed += (_, _) => SensorOperationChanged -= RefreshSensorSettings;
        PreviewMouseDown += (_, e) => DismissPreviewOutsideControl(e.OriginalSource);
        DismissPreviewOnCaptionPress();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                FocusFilterBox();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Escape)
            {
                if (_appDrag is not null) { EndAppDrag(false); e.Handled = true; }
                else if (_filterText.Length > 0 && _filterBox?.IsKeyboardFocused != true) { ClearFilter(focusBox: false); e.Handled = true; }
            }
        };
        ReleaseFocusOnEmptyClick(this, () => RootVisual);
        bool widening = false;
        _content.AddHandler(RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler((_, e) =>
        {
            if (widening || !e.TargetRect.IsEmpty || e.TargetObject is not FrameworkElement target || !_content.IsAncestorOf(target)) return;
            e.Handled = true; widening = true;
            try { target.BringIntoView(new Rect(-6, -6, target.ActualWidth + 12, target.ActualHeight + 12)); }
            finally { widening = false; }
        }));
        _app.Prices.Changed += PricesChanged;
        _app.Updates.Changed += UpdatesChanged;
        Native.SensorGuard.Changed += SensorStopsChanged;
        SizeChanged += (_, _) => { if (_priceTable is not null) _priceTable.Height = Math.Max(220, ActualHeight - PriceTableReserve); };
        Closed += (_, _) => { WatchThemeFolder(false); EndAppDrag(false, false); _updateOpenGeneration++; _app.Updates.Changed -= UpdatesChanged; Native.SensorGuard.Changed -= SensorStopsChanged; SystemEvents.UserPreferenceChanged -= SystemThemeChanged; _app.Prices.Changed -= PricesChanged; _exceptionsReservedHeight = 0; _exceptionsOpen = false; _exceptionsHost = null; _scroll.ScrollChanged -= ExceptionsScrollChanged; if (!_app.Exiting) { _app.PreviewPanel.Preview(false); _app.FlushSettings(); } };
        StateChanged += (_, _) =>
        {
            UpdateCaption();
            if (WindowState == WindowState.Minimized) { _preview = false; _app.PreviewPanel.Preview(false); }
        };
        RebuildTheme();
    }

    private Button? _maximize;
    private void UpdateCaption()
    {
        if (RootVisual is Border frame) frame.BorderThickness = new Thickness(WindowState == WindowState.Maximized ? 0 : 1);
        if (_maximize is null) return;
        _maximize.Content = CaptionIcon(WindowState == WindowState.Maximized ? "restore" : "maximize");
        _maximize.ToolTip = WindowState == WindowState.Maximized ? Loc.S("settingswindow.restore") : Loc.S("settingswindow.maximize");
        AutomationProperties.SetName(_maximize, (string)_maximize.ToolTip);
    }
    private void SystemThemeChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(() =>
        { if (IsLoaded && S.Theme == SettingsTheme.System && SettingsPalette.IsDark(S.Theme) != _palette.Dark) RebuildTheme(); });
    }
    private void PricesChanged()
    { if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(() => { if (IsLoaded) RefreshPriceRows(); }); }
    private IDisposable? OwnFonts() => S.SettingsFollowsFont ? null : Fonts.Plain();
    internal FontFamily SettingsFont(UiFontRole role) => S.SettingsFollowsFont && !Fonts.IsPlain ? Fonts.Of(role) : Fonts.PlainOf(role);
    internal void RebuildTheme() { using (OwnFonts()) { Fonts.Publish(Resources); RebuildThemeCore(); } }
    private void RebuildThemeCore()
    {
        RememberFocus();
        EndAppDrag(false, false);
        _keptOffset = _scroll?.VerticalOffset ?? 0;
        Title = Loc.S("settingswindow.edgebar_settings");
        _palette = new(SettingsPalette.IsDark(S.Theme)); _palette.Apply(Resources);
        Background = UI.Brush(Surface); Foreground = UI.Brush(TextPrimary); FontFamily = SettingsFont(UiFontRole.Panel);
        _navigation.Children.Clear(); _content.Children.Clear();
        if (_navigation.Parent is ScrollViewer oldNavigation) oldNavigation.Content = null;
        if (_scroll is not null) _scroll.Content = null;
        if (_status.Parent is Panel oldStatus) oldStatus.Children.Remove(_status);
        var outer = new Grid { Background = UI.Brush(Surface) };
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) }); outer.ColumnDefinitions.Add(new ColumnDefinition());
        var sidebar = new Grid { Background = UI.Brush(Sidebar) };
        sidebar.RowDefinitions.Add(new RowDefinition { Height = new GridLength(82) });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebar.RowDefinitions.Add(new RowDefinition());
        sidebar.Children.Add(Brand(24, new Thickness(24, 0, 22, 0)));
        var filterBox = BuildFilterBox();
        Grid.SetRow(filterBox, 1);
        sidebar.Children.Add(filterBox);
        _navigation.Margin = new Thickness(8, 4, 4, 12);
        var navigationScroll = new ScrollViewer { Style = (Style)FindResource("SettingsPageScrollViewer"), Content = _navigation, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(4, -4, 0, 0) };
        Grid.SetRow(navigationScroll, 2); sidebar.Children.Add(navigationScroll);
        outer.Children.Add(sidebar); outer.Children.Add(new Border { Width = 1, Background = UI.Brush(Divider), HorizontalAlignment = HorizontalAlignment.Right });
        var main = new DockPanel { Margin = new Thickness(32, 56, 32, 22), MaxWidth = 858 }; Grid.SetColumn(main, 1); outer.Children.Add(main);
        _status.Margin = new Thickness(4, 4, 4, 14); _status.FontSize = 12; DockPanel.SetDock(_status, Dock.Top); main.Children.Add(_status);
        _content.Margin = new Thickness(4);
        _scroll = new ScrollViewer { Style = (Style)FindResource("SettingsPageScrollViewer"), Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0,0,4,0), Margin = new Thickness(0,0,-16,0), Focusable = false }; main.Children.Add(_scroll);
        var caption = new DockPanel { Height = 40, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(18, 0, 6, 0), LastChildFill = false }; Grid.SetColumn(caption, 1); outer.Children.Add(caption);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(buttons, Dock.Right); caption.Children.Add(buttons);
        buttons.Children.Add(WindowButton("minimize", Loc.S("settingswindow.minimize"), () => SystemCommands.MinimizeWindow(this)));
        _maximize = WindowButton("maximize", Loc.S("settingswindow.maximize"), () => { if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this); else SystemCommands.MaximizeWindow(this); }); buttons.Children.Add(_maximize);
        buttons.Children.Add(WindowButton("close", Loc.S("settingswindow.close_settings"), Close, true));
        var frame = new Border { Child = outer, BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1), Focusable = true, FocusVisualStyle = null };
        KeyboardNavigation.SetIsTabStop(frame, false);
        RadioGroups.Use(); RadioGroups.SetEnabled(frame, true);
        Content = frame; RootVisual = frame; UpdateCaption(); Native.SettingsChrome.SetTheme(this, _palette.Dark);
        if (_showingFilterResults && !string.IsNullOrWhiteSpace(_filterText)) ShowFilterResults(preserveFilterFocus: false);
        else ShowPage(_page);
        _status.SetResourceReference(TextBlock.ForegroundProperty, "SettingsError"); PaletteChanged?.Invoke();
    }
    private static void ReleaseFocusOnEmptyClick(Window window, Func<UIElement> holder) => EmptyClickFocus.Attach(window, holder);
    private StackPanel Brand(double size, Thickness margin)
    {
        var brand = new StackPanel { Margin = margin, VerticalAlignment = VerticalAlignment.Center };
        var name = Wordmark(size);
        double dot = Math.Round(size * .3), gap = Math.Round(size * .17);
        name.Margin = new Thickness(0, 0, dot + gap, 0);
        var mark = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        mark.Children.Add(name);
        mark.Children.Add(new Ellipse { Width = dot, Height = dot, Fill = UI.Brush("#E5A385"), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, Math.Round(size * .12), 0, 0), IsHitTestVisible = false });
        brand.Children.Add(mark);
        brand.Children.Add(new Border { Width = 30, Height = 1, Margin = new Thickness(1,7,0,0), HorizontalAlignment = HorizontalAlignment.Left,
            Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(TextTertiary), Colors.Transparent, 0) });
        return brand;
    }
    private TextBlock Wordmark(double size)
    {
        var name = new BrowserLabel { FontFamily = SettingsFont(UiFontRole.Text), FontSize = size, Foreground = UI.Brush(TextPrimary) };
        name.Inlines.Add(new Run("Edge") { FontWeight = FontWeights.SemiBold });
        name.Inlines.Add(new Run("Bar") { FontWeight = FontWeights.Light, Foreground = UI.Brush(_palette.Dark ? "#C5C5CB" : "#565661") });
        AutomationProperties.SetName(name, "EdgeBar"); return name;
    }
    private TextBlock TextLine(string text, double size = 13, string color = "#F1F1F4", FontWeight? weight = null)
    {
        var block = UI.Line(text, size, color, weight); block.FontFamily = SettingsFont(UiFontRole.Panel);
        string? resource = color == TextPrimary ? "SettingsTextPrimary" : color == TextSecondary ? "SettingsTextSecondary" :
            color is "#F0A6AA" or "#B12E3A" ? "SettingsError" : null;
        if (resource is not null) block.SetResourceReference(TextBlock.ForegroundProperty, resource);
        return block;
    }
    public void SaveStatus(string message, bool error = false)
    { _status.Text = error ? message : ""; _status.Foreground = UI.Brush(_palette.Dark ? "#F0A6AA" : "#B12E3A"); _status.Visibility = error ? Visibility.Visible : Visibility.Collapsed; }

    private Button ActionButton(string text, Action action, bool primary = false)
    {
        var button = new Button { Content = text, Style = (Style)FindResource(primary ? "SettingsPrimaryButton" : "SettingsButton") };
        button.Click += (_, _) => action(); return button;
    }

    private Button WindowButton(string glyph, string label, Action action, bool close = false)
    {
        var button = ActionButton("", action); button.Content = CaptionIcon(glyph); button.Width = 42; button.Height = 32;
        button.Padding = new Thickness(0); button.Margin = new Thickness(1, 4, 0, 0); button.ToolTip = label;
        if (close) button.Style = (Style)FindResource("SettingsCloseButton");
        WindowChrome.SetIsHitTestVisibleInChrome(button, true); AutomationProperties.SetName(button, label); return button;
    }
    private Path CaptionIcon(string kind)
    {
        var data = kind switch { "minimize" => "M 1,6 L 11,6", "maximize" => "M 1,1 L 11,1 L 11,11 L 1,11 Z",
            "restore" => "M 4,1 L 11,1 L 11,8 M 1,4 L 8,4 L 8,11 L 1,11 Z", _ => "M 1,1 L 11,11 M 11,1 L 1,11" };
        var path = Stroke(data,12,12,TextSecondary);
        path.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        return path;
    }

    private static Path Stroke(string data, double width, double height, string color) => new()
    {
        Data = Geometry.Parse(data), Width = width, Height = height, Stroke = UI.Brush(color), StrokeThickness = 1.4,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
        Stretch = Stretch.None, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
    };

    internal static UniformGrid Grip(string color)
    {
        var grip = new UniformGrid { Columns = 2, Rows = 3, Width = 9, Height = 14, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < 6; i++) grip.Children.Add(new Ellipse { Width = 2.4, Height = 2.4, Fill = UI.Brush(color), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        return grip;
    }

    private void Change(Action<AppSettings> edit, PanelRefresh refresh = PanelRefresh.All)
    {
        var settings = S.Copy(); edit(settings); _app.UpdateSettings(settings, refresh);
    }

    private void RuleChanged(Action<AppSettings> edit)
    {
        var before = _app.RuleAnswers();
        Change(edit, PanelRefresh.None);
        _app.RulesChanged(before);
    }

    private (string Key, int Index)? _focusToRestore;
    private static string FocusKey(DependencyObject element) =>
        AutomationProperties.GetAutomationId(element) is { Length: > 0 } id ? "#" + id : AutomationProperties.GetName(element);
    private IEnumerable<FrameworkElement> FocusCandidates(string key) =>
        new DependencyObject[] { _navigation, _content }.SelectMany(Descendants).OfType<FrameworkElement>().Where(e => e.Focusable && FocusKey(e) == key);
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var item in Descendants(child)) yield return item;
    }
    private void RememberFocus()
    {
        if (_focusToRestore is not null || Keyboard.FocusedElement is not FrameworkElement focused) return;
        if (!_navigation.IsAncestorOf(focused) && !_content.IsAncestorOf(focused)) return;
        var key = FocusKey(focused);
        if (key.Length == 0) return;
        int index = FocusCandidates(key).ToList().IndexOf(focused);
        if (index >= 0) _focusToRestore = (key, index);
    }
    private void RestoreFocus()
    {
        if (_focusToRestore is not { } target) return;
        _focusToRestore = null;
        if (_filterBox?.IsKeyboardFocused == true) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_filterBox?.IsKeyboardFocused == true) return;
            if (Keyboard.FocusedElement is FrameworkElement current && IsAncestorOf(current)) return;
            FocusCandidates(target.Key).Where(e => e.IsVisible && e.IsEnabled).ElementAtOrDefault(target.Index)?.Focus();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    public void ShowPage(int page) { using (OwnFonts()) ShowPageCore(page); }
    private void ShowPageCore(int page)
    {
        if (page < 0 || page >= _pages.Length) return;
#if !ENABLE_MAIL
        if (page == MailSettingsPage) page = NoticesSettingsPage;
#endif
        RememberFocus();
#if ENABLE_CLIPBOARD
        if (page != _page) { _expandedSource = null; _openSizes.Clear(); _openSeeThrough.Clear(); _phraseEdit = null; _agendaResult = null; }
#else
        if (page != _page) { _expandedSource = null; _openSizes.Clear(); _openSeeThrough.Clear(); _agendaResult = null; }
#endif
        if (page != ThemePage) WatchThemeFolder(false);
        _sourceTestCancellation?.Cancel();
        EndAppDrag(false, false);
        _appRowMotionVersions.Clear();
        _sourceRows.Clear();
        _appRows = null;
        if (page != _page && _preview) { _preview = false; _app.PreviewPanel.Preview(false); }
        double keep = page == _page ? Math.Max(_scroll.VerticalOffset, _keptOffset) : 0; _keptOffset = 0;
        _exceptionsReservedHeight = 0; _exceptionsOpen = false; _exceptionsHost = null;
        _ignoredOpen = false; _ignoredHost = null;
        _scroll.ScrollChanged -= ExceptionsScrollChanged;
        _refreshSensors = null;
#if ENABLE_CLIPBOARD
        _categories = _favorites = null;
#endif
        _page = page; _content.Children.Clear(); _aboutUpdateView = null; _activeFilterBanner = null; _scroll.ScrollToTop();
        RenderNavigation(page);
        var head = new DockPanel { Margin = new Thickness(0,0,0,page == 7 ? 10 : 20) };
        if (page is < 4 or 5 or 6 or ThemePage or MonitorSettingsPage or HotkeysPage or DevicesSettingsPage or ClipboardSettingsPage or ShelfLayoutSettingsPage or MusicGesturesPage or NoticesSettingsPage or NoticeAppsSettingsPage or AgendaSettingsPage or AgentsSettingsPage)
        {
            var reset=ActionButton(Loc.S("settingsproviders.restore_defaults"),()=>{ if(Confirm(Loc.S("settingsproviders.restore_defaults"),ResetConfirmText(page),Loc.S("settingsproviders.restore_defaults")))ResetPage(); }); reset.FontSize=11; DockPanel.SetDock(reset,Dock.Right); head.Children.Add(reset);
        }
        head.Children.Add(page == 7 ? Wordmark(28) : TextLine(_pages[page],24,TextPrimary,FontWeights.SemiBold)); _content.Children.Add(head);
        if (!_showingFilterResults && !string.IsNullOrWhiteSpace(_filterText)) _content.Children.Add(BuildActiveFilterBanner());
        switch(page) { case 0: General(); break; case 1: Compact(); break; case 2: Expanded(); break; case 3: Pages(); break; case 4: ModelPrices(); break; case 5: MusicStyle(); break; case 6: Players(); break; case 7: About(); break; case ThemePage: ThemesPage(); break; case MonitorSettingsPage: MonitorSettings(); break; case SensorsPage: SensorsSettings(); break; case HotkeysPage: HotkeysSettings(); break; case DevicesSettingsPage: DevicesSettings(); break; case ClipboardSettingsPage: ClipboardSettings(); break; case TransferSettingsPage: TransferSettings(); break; case ShelfLayoutSettingsPage: ShelfLayoutSettings(); break; case MusicGesturesPage: MusicGesturesSettings(); break; case ProfilesPage: ProfilesSettings(); break; case NoticesSettingsPage: NoticesPage(); break; case NoticeAppsSettingsPage: NoticeAppsPage(); break; case AgentsSettingsPage: AgentsSettings(); break; case MailSettingsPage: MailSettings(); break; case AgendaSettingsPage: AgendaSettings(); break; case WeatherSettingsPage: WeatherSettings(); break; }
        if (_content.Children[^1] is Border lastGroup) lastGroup.Margin = new Thickness(lastGroup.Margin.Left, lastGroup.Margin.Top, lastGroup.Margin.Right, 0);
        if (keep > 0) { _scroll.UpdateLayout(); _scroll.ScrollToVerticalOffset(keep); _scroll.UpdateLayout(); }
        RestoreFocus();
        if (_pendingHighlightText is not null || !string.IsNullOrWhiteSpace(_filterText)) ApplyPendingHighlight();
    }
    private double _keptOffset;
    private static Path NavigationIcon(int page, string color) => Stroke(page switch
    {
        0 => "M 1,4 H 15 M 1,12 H 15 M 5,1 V 7 M 11,9 V 15",
        1 => "M 1,3 H 15 V 13 H 1 Z M 5,3 V 6 H 11 V 3",
        2 => "M 1,6 V 1 H 6 M 10,1 H 15 V 6 M 15,10 V 15 H 10 M 6,15 H 1 V 10",
        3 => "M 1,1 H 6 V 6 H 1 Z M 10,1 H 15 V 6 H 10 Z M 1,10 H 6 V 15 H 1 Z M 10,10 H 15 V 15 H 10 Z",
        4 => "M 1,2 H 15 V 14 H 1 Z M 1,6 H 15 M 1,10 H 15 M 6,2 V 14",
        6 => "M 1,2 H 15 V 14 H 1 Z M 6.5,5.5 L 11,8 L 6.5,10.5 Z",
        MonitorSettingsPage => "M 1,9 H 4 L 6,4 L 9,13 L 11,7 L 12,9 H 15",
        DevicesSettingsPage => "M 3,4.5 H 11.5 A 1.5,1.5 0 0 1 13,6 V 10 A 1.5,1.5 0 0 1 11.5,11.5 H 3 A 1.5,1.5 0 0 1 1.5,10 V 6 A 1.5,1.5 0 0 1 3,4.5 Z M 14.8,7 V 9 M 4.5,7 V 9 M 7,7 V 9",
        SensorsPage => "M 4,4 H 12 V 12 H 4 Z M 6,1 V 4 M 10,1 V 4 M 6,12 V 15 M 10,12 V 15 M 1,6 H 4 M 1,10 H 4 M 12,6 H 15 M 12,10 H 15",
        MusicGesturesPage => "M 1,8 H 15 M 4,5 L 1,8 L 4,11 M 12,5 L 15,8 L 12,11",
        HotkeysPage => "M 1,3 H 15 V 13 H 1 Z M 4,6 V 6.1 M 7,6 V 6.1 M 10,6 V 6.1 M 13,6 V 6.1 M 4,10 H 12",
        ProfilesPage => "M 8,1.5 L 15,5 L 8,8.5 L 1,5 Z M 1,8 L 8,11.5 L 15,8 M 1,11 L 8,14.5 L 15,11",
        ClipboardSettingsPage => "M 3,2.5 H 13 V 15 H 3 Z M 6,1 H 10 V 4 H 6 Z M 5.5,8 H 10.5 M 5.5,11 H 10.5",
        ShelfLayoutSettingsPage => "M 1,2.5 H 15 V 13.5 H 1 Z M 10,2.5 V 13.5",
        TransferSettingsPage => "M 1.5,9 L 3.5,3 H 12.5 L 14.5,9 V 13 A 1,1 0 0 1 13.5,14 H 2.5 A 1,1 0 0 1 1.5,13 Z M 1.5,9 H 5.5 L 6.5,10.5 H 9.5 L 10.5,9 H 14.5",
        ThemePage => "M 8,1 C 4,1 1,4 1,8 C 1,12 4,15 8,15 C 9.4,15 9.6,13.6 8.8,12.8 C 8,12 8.6,10.5 10,10.5 H 12 C 13.7,10.5 15,9.2 15,7.5 C 15,4 12,1 8,1 Z M 4.6,8 V 8.1 M 6,4.8 V 4.9 M 9.6,4.4 V 4.5 M 12,6.8 V 6.9",
        NoticesSettingsPage => "M 2.3,12.3 H 13.7 M 3.5,12.3 V 6 A 4.5,4.5 0 0 1 12.5,6 V 12.3 M 6.4,13 A 1.6,1.6 0 0 0 9.6,13",
        NoticeAppsSettingsPage => "M 1.5,1.5 H 6.5 V 6.5 H 1.5 Z M 1.5,9.5 H 6.5 V 14.5 H 1.5 Z M 9.5,9.5 H 14.5 V 14.5 H 9.5 Z M 12,1.5 V 6.5 M 9.5,4 H 14.5",
        // A robot's head with an antenna, ears and eyes: the coding agents. Lucide's bot (ISC), drawn again in this list's box
        AgentsSettingsPage => "M 8,4.5 V 1.8 H 5.3 M 3.8,4.5 H 12.2 A 1.8,1.8 0 0 1 14,6.3 V 12.2 A 1.8,1.8 0 0 1 12.2,14 H 3.8 A 1.8,1.8 0 0 1 2,12.2 V 6.3 A 1.8,1.8 0 0 1 3.8,4.5 Z M 0.9,9.5 H 2 M 14,9.5 H 15.1 M 6,8.3 V 10.3 M 10,8.3 V 10.3",
        MailSettingsPage => "M 1,2.5 H 15 V 13.5 H 1 Z M 1.5,3.5 L 8,9 L 14.5,3.5",
        AgendaSettingsPage => "M 5.3,1.7 V 4 M 10.7,1.7 V 4 M 3.3,3 H 12.7 A 1.3,1.3 0 0 1 14,4.3 V 13 A 1.3,1.3 0 0 1 12.7,14.3 H 3.3 A 1.3,1.3 0 0 1 2,13 V 4.3 A 1.3,1.3 0 0 1 3.3,3 Z M 2,6.7 H 14 M 6,10.3 L 7.3,11.7 L 10,9",
        WeatherSettingsPage => "M 11.7,12.7 H 6 A 4.7,4.7 0 1 1 10.5,6.7 H 11.7 A 3,3 0 1 1 11.7,12.7 Z",
        5 => "M 6,12.5 V 3 L 14,1.5 V 11 M 6,12.5 A 2,2 0 1 1 2,12.5 A 2,2 0 1 1 6,12.5 M 14,11 A 2,2 0 1 1 10,11 A 2,2 0 1 1 14,11",
        _ => "M 8,1 A 7,7 0 1 1 7.99,1 M 8,7 V 12 M 8,4 V 4.2"
    },16,16,color);
    private void General()
    {
        SectionTitle(Loc.S("settingswindow.startup_and_resources")); Group(Toggle(Loc.S("settingswindow.start_with_windows"),S.LaunchAtStartup,value =>
        {
            try { Native.StartupRegistration.SetEnabled(value); Change(s=>s.LaunchAtStartup=value, PanelRefresh.None); }
            catch(Exception ex) when(ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
            { SaveStatus(Loc.S("settingswindow.could_not_change_the_startup_setting")+ex.Message,true); ShowPage(0); }
        }),
            Toggle(Loc.S("settingswindow.show_tray_icon"), S.ShowTrayIcon, value => Change(s => s.ShowTrayIcon = value, PanelRefresh.None),
                help: Loc.S("settingswindow.when_off_open_edgebar_again_to")),
            Row(Loc.S("settingswindow.resource_use"), SegmentBorder(MemoryModes()), help: () => Loc.S("settingswindow.saver_cleans_up_memory_45_seconds")),
            Row(Loc.S("settingswindow.exit_edgebar"), ActionButton(Loc.S("common.exit"), _app.ExitApplication)));
        SectionTitle(Loc.S("settingswindow.appearance_and_language"));
        var themes = new UniformGrid { Columns=3,Width=292 };
        foreach(var theme in Enum.GetValues<SettingsTheme>())
        {
            string name=theme switch { SettingsTheme.System=>Loc.S("settingsthemes.system"),SettingsTheme.Light=>Loc.S("settingswindow.light"),_=>Loc.S("settingswindow.dark") };
            var choice=new RadioButton { Style=(Style)FindResource("SettingsSegment"),Content=name,IsChecked=S.Theme==theme,GroupName="Theme" };
            AutomationProperties.SetName(choice,name); choice.Checked+=(_,_)=> { Change(s=>s.Theme=theme); RebuildTheme(); }; themes.Children.Add(choice);
        }
        (string Value, string Name)[] languages = [(Loc.TraditionalChinese, "正體中文"), (Loc.Chinese, "简体中文"), (Loc.English, "English")];
        var language = new ComboBox { Width=150,Style=(Style)FindResource("SettingsCombo"),ItemsSource=languages.Select(l=>l.Name).ToList(),
            SelectedIndex=Math.Max(0,Array.FindIndex(languages,l=>l.Value==S.Language)) };
        AutomationProperties.SetName(language,Loc.S("settingswindow.language")); AutomationProperties.SetAutomationId(language,"language"); PopupMotion.Attach(language);
        language.SelectionChanged+=(_,_)=>
        {
            if(language.SelectedIndex<0||languages[language.SelectedIndex].Value==S.Language) return;
            var value=languages[language.SelectedIndex].Value; Change(s=>s.Language=value); RebuildTheme();
        };
        var scales = PanelScales.Choices;
        var scale = new ComboBox { Width=150,Style=(Style)FindResource("SettingsCombo"),ItemsSource=scales.Select(value=>value+"%").ToList(),
            SelectedIndex=Math.Max(0,scales.ToList().IndexOf(PanelScales.Fit(S.PanelScale))) };
        AutomationProperties.SetName(scale,Loc.S("settingswindow.scale")); PopupMotion.Attach(scale);
        scale.SelectionChanged+=(_,_)=> { if(scale.SelectedIndex>=0) { var value=scales[scale.SelectedIndex]; Change(s=>s.PanelScale=value); } };
        var fontDefault = Loc.S("settingsagents_styles.default");
        List<string> fontNames = S.UiFont.Length > 0 ? [fontDefault, S.UiFont] : [fontDefault];
        bool fontListed = false, fontFilling = false;
        var font = new ComboBox { Width=150,Style=(Style)FindResource("SettingsCombo"),ItemsSource=fontNames,SelectedIndex=S.UiFont.Length > 0 ? 1 : 0,MaxDropDownHeight=320,IsTextSearchEnabled=true,
            FontFamily=Fonts.PlainOf(UiFontRole.Panel) };
        AutomationProperties.SetName(font,Loc.S("settingswindow.interface_font")); AutomationProperties.SetAutomationId(font,"interface-font"); PopupMotion.Attach(font);
        font.DropDownOpened+=(_,_)=>
        {
            if(fontListed) return;
            fontListed=true; fontFilling=true;
            var installed=Fonts.Installed(); var current=S.UiFont;
            List<string> all=[fontDefault]; if(current.Length>0&&!installed.Contains(current,StringComparer.OrdinalIgnoreCase)) all.Add(current);
            all.AddRange(installed);
            font.ItemsSource=all; font.SelectedIndex=current.Length==0?0:Math.Max(0,all.FindIndex(n=>string.Equals(n,current,StringComparison.OrdinalIgnoreCase)));
            fontFilling=false;
        };
        font.SelectionChanged+=(_,_)=>
        {
            if(fontFilling||font.SelectedItem is not string chosen) return;
            var value=font.SelectedIndex==0?"":chosen; if(value==S.UiFont) return;
            Change(s=>s.UiFont=value); RebuildTheme();
        };
        var fontSample = new BrowserLabel { Text=Loc.S("settingswindow.font_preview_aa_bb_0123_mixed"),TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=260,
            FontFamily=Fonts.Sample(S.UiFont),FontSize=13,Foreground=UI.Brush(TextPrimary),VerticalAlignment=VerticalAlignment.Center };
        FrameworkElement fontRow, followRow;
        using (Fonts.Plain())
        {
            fontRow = Row(Loc.S("settingswindow.interface_font"),font,help: () => Loc.S("settingswindow.choose_the_font_the_interface_text"));
            followRow = Toggle(Loc.S("settingswindow.apply_font_to_settings_window"), S.SettingsFollowsFont,
                on => { Change(s => s.SettingsFollowsFont = on); RebuildTheme(); });
        }
        Group(Row(Loc.S("common.theme"),SegmentBorder(themes)),Row(Loc.S("settingswindow.language"),language),Row(Loc.S("settingswindow.scale"),scale),BackgroundTransparencyRow(),ContentTransparencyRow(),
            fontRow,followRow,Row(Loc.S("settingswindow.font_preview"),fontSample));
        Interaction(); WindowRules();
    }
    internal void DisplaysChanged() { if (!IsLoaded) return; if (_page is 0 or 1 or ProfilesPage) ShowPage(_page); }
    internal void CompactStyleChanged()
    {
        if (IsLoaded && _page == 1 && _styleCards.TryGetValue(S.Style, out var card)) card.IsChecked = true;
    }
    private void Compact()
    {
        SectionTitle(Loc.S("settingswindow.shortcuts"));
        Group(GripDoubleClickRow());
        SectionTitle(Loc.S("settingswindow.collapsed_style"));
        var styles=new UniformGrid { Columns=3,Margin=new Thickness(-6,0,-6,24) };
        _styleCards.Clear();
        foreach(var style in Enum.GetValues<CompactStyle>())
        {
            var button=new RadioButton { Style=(Style)FindResource("SettingsChoice"),Content=CompactStylePreview.Create(style,_palette.Dark,S.ShowsClock(style)),Margin=new Thickness(6,3,6,0),Tag=StyleName(style),GroupName="CompactStyle",IsChecked=S.Style==style };
            button.Checked+=(_,_)=>{ var previous=S.Style; if(previous!=style) Change(s=>s.Style=style); ShowStyleOptions(style,previous); }; AutomationProperties.SetName(button,StyleName(style)); styles.Children.Add(button);
            _styleCards[style]=button;
        }
        _styleOptions=new Grid();
        _content.Children.Add(styles); _content.Children.Add(_styleOptions); ShowStyleOptions(S.Style,null);
    }
    private readonly HashSet<PanelPage> _openSizes = [];
    private void Expanded()
    {
        var start = new ComboBox { Width = 150, Style = (Style)FindResource("SettingsCombo") };
        AutomationProperties.SetName(start, Loc.S("settingswindow.page_shown_on_opening")); PopupMotion.Attach(start);
        List<(DefaultPanelPage Value, string Label)> starts = [];
        bool filling = false;
        void FillStarts()
        {
            starts = [(DefaultPanelPage.Last, Loc.S("settingswindow.last_viewed_page")), (DefaultPanelPage.Hover, Loc.S("settingswindow.part_under_pointer"))];
            foreach (var page in PanelPages.Visible(S))
            {
#if !ENABLE_CLIPBOARD
                if (page == PanelPage.Clipboard) continue;
#endif
                starts.Add(page switch
                {
                    PanelPage.Music => (DefaultPanelPage.Music, Loc.S("common.music")),
                    PanelPage.Monitor => (DefaultPanelPage.Monitor, Loc.S("common.system_monitor")),
                    PanelPage.Clipboard => (DefaultPanelPage.Clipboard, Loc.S("mainwindow_shelfarrange.clipboard_and_file_transfer")),
                    PanelPage.Weather => (DefaultPanelPage.Weather, Loc.S("common.weather")),
                    PanelPage.Devices => (DefaultPanelPage.Devices, Loc.S("common.device_batteries")),
                    PanelPage.Notices => (DefaultPanelPage.Notices, Loc.S("common.notices")),
                    PanelPage.Agenda => (DefaultPanelPage.Agenda, Loc.S("common.planner")),
                    PanelPage.Dock => (DefaultPanelPage.Dock, "Dock"),
                    _ => (DefaultPanelPage.Usage, Loc.S("common.ai_usage"))
                });
            }
            filling = true;
            start.ItemsSource = starts.Select(option => option.Label).ToList();
            start.SelectedIndex = Math.Max(0, starts.FindIndex(option => option.Value == S.DefaultPage));
            filling = false;
        }
        FillStarts();
        start.SelectionChanged += (_, _) => { if (!filling && start.SelectedIndex >= 0) Change(s => s.DefaultPage = starts[start.SelectedIndex].Value); };
        SectionTitle(Loc.S("settingswindow.pages_shown"), help: () => Loc.S("settingswindow.besides_setting_the_width_and_height"));
        var pages = new StackPanel();
        _pageRows.Clear();
        foreach (var page in S.PageOrder)
        {
#if !ENABLE_CLIPBOARD
            if (page == PanelPage.Clipboard) continue;
#endif
            pages.Children.Add(page switch
            {
                PanelPage.Notices => SizeRow(Loc.S("settingswindow.show_notices"), Loc.S("settingswindow.notices"), page, S.NoticesPage, value => { Change(s => s.NoticesPage = value); FillStarts(); }, Collect(NoticeSizeControls), pages, FillStarts),
                PanelPage.Music => SizeRow(Loc.S("settingswindow.show_music"), Loc.S("settingswindow.music"), page, S.MusicPage, value => { Change(s => s.MusicPage = value); FillStarts(); }, Collect(MusicSizeControls), pages, FillStarts),
                PanelPage.Monitor => SizeRow(Loc.S("settingswindow.show_system_monitor"), Loc.S("settingswindow.system_monitor"), page, S.MonitorPage, value => { Change(s => s.MonitorPage = value); FillStarts(); }, Collect(MonitorSizeControls), pages, FillStarts),
                PanelPage.Clipboard => SizeRow(Loc.S("settingswindow.show_clipboard_and_file_transfer"), Loc.S("settingswindow.clipboard_and_file_transfer"), page, S.ClipboardPage, value => { Change(s => s.ClipboardPage = value); FillStarts(); }, Collect(ShelfSizeControls), pages, FillStarts),
                PanelPage.Weather => SizeRow(Loc.S("settingswindow.show_weather"), Loc.S("settingswindow.weather"), page, S.WeatherPage, value => { Change(s => s.WeatherPage = value); FillStarts(); }, Collect(WeatherSizeControls), pages, FillStarts),
                PanelPage.Devices => SizeRow(Loc.S("settingswindow.show_device_batteries"), Loc.S("settingswindow.device_batteries"), page, S.DevicesPage, value => { Change(s => s.DevicesPage = value); FillStarts(); }, Collect(DeviceSizeControls), pages, FillStarts),
                PanelPage.Agenda => SizeRow(Loc.S("settingswindow.show_planner"), Loc.S("settingswindow.planner"), page, S.AgendaPage, value => { Change(s => s.AgendaPage = value); FillStarts(); }, Collect(AgendaSizeControls), pages, FillStarts),
                PanelPage.Dock => SizeRow(Loc.S("settingswindow.show_dock"), "Dock", page, S.DockPage, value => { Change(s => s.DockPage = value); FillStarts(); }, Collect(DockSizeControls), pages, FillStarts),
                _ => SizeRow(Loc.S("settingswindow.show_ai_usage"), Loc.S("common.ai_usage"), page, S.UsagePage, value => { Change(s => s.UsagePage = value); FillStarts(); }, Collect(UsageSizes), pages, FillStarts)
            });
        }
        UpdateDividers(pages);
        Group(pages);
        SectionTitle(Loc.S("common.general"));
        Group(Row(Loc.S("settingswindow.page_shown_on_opening"), start,
                help: () => Loc.S("settingswindow.with_part_under_pointer_a_frame")),
            Toggle(Loc.S("settingswindow.right_click_opens_settings"), S.RightClickSettings, value => Change(s => s.RightClickSettings = value, PanelRefresh.None),
                help: Loc.S("settingswindow.when_the_panel_is_expanded_right")),
            Toggle(Loc.S("settingswindow.panel_handles"), S.PanelHandles, value => Change(s => s.PanelHandles = value, PanelRefresh.None),
                help: Loc.S("settingswindow.handles_appear_when_the_pointer_nears")),
            MouseWheelRow(),
            ExpandPlaceRow());
    }
    private const double PageRowHeight = 44;
    private readonly List<(Border Row, FrameworkElement Sizes, Button Arrow)> _pageRows = [];
    private Border SizeRow(string title, string name, PanelPage page, bool shown, Action<bool> show, StackPanel sizes, StackPanel rows, Action reordered)
    {
        bool open = _openSizes.Contains(page);
        Button arrow = null!;
        Border item = null!;
        var sizesBox = SubPanel(sizes, margin: new Thickness(10, 4, 0, 10), padding: new Thickness(12, 6, 12, 6));
        sizesBox.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        void Flip()
        {
            bool now = sizesBox.Visibility != Visibility.Visible;
            if (now) _openSizes.Add(page); else _openSizes.Remove(page);
            sizesBox.Visibility = now ? Visibility.Visible : Visibility.Collapsed; PointArrow(arrow, now);
            item.Height = now ? double.NaN : PageRowHeight;
        }
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = shown, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, title);
        toggle.Checked += (_, _) => show(true);
        toggle.Unchecked += (_, _) => show(false);
        arrow = ChevronButton(Loc.T("展开" + (name.Length > 0 && name[0] < 128 ? " " : "") + name + "尺寸", "Show " + name + " sizes"), () => Flip());
        arrow.Margin = new Thickness(12, 0, 0, 0);
        PointArrow(arrow, open);
        var controls = new StackPanel { Orientation = Orientation.Horizontal }; controls.Children.Add(toggle); controls.Children.Add(arrow);
        var header = Row(title, controls); header.Background = Brushes.Transparent;
        header.MouseLeftButtonDown += (_, e) => { Flip(); e.Handled = true; };
        var body = new StackPanel(); body.Children.Add(header); body.Children.Add(sizesBox); Grid.SetColumn(body, 1);
        var handle = new GripHandle { Width = 22, Height = PageRowHeight, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent, Cursor = Cursors.SizeAll,
            HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
        var row = new Grid { Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PartHandleWidth) }); row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(handle); row.Children.Add(body);
        item = new Border { Child = row, Height = open ? double.NaN : PageRowHeight, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0), Tag = page, RenderTransform = new TranslateTransform() };
        _pageRows.Add((item, sizesBox, arrow));
        AttachDrag(handle, title, () => rows, PageRowHeight, list =>
        {
            var order = list.Children.OfType<Border>().Where(b => b.Tag is PanelPage).Select(b => (PanelPage)b.Tag).ToArray();
            Change(s => s.PageOrder = [.. order]);
            reordered();
        }, ClosePageSizes);
        return item;
    }
    private void ClosePageSizes()
    {
        _openSizes.Clear();
        foreach (var (row, sizes, arrow) in _pageRows) { sizes.Visibility = Visibility.Collapsed; PointArrow(arrow, false); row.Height = PageRowHeight; }
    }
    private void QuickSizeRow(UniformGrid sizes)
    {
        Target.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(0, 20, 0, 0) });
        Target.Children.Add(QuickRow(Loc.S("settingswindow.quick_sizes"), sizes));
    }
    private Grid QuickRow(string title, UniformGrid choices)
    {
        var row = Row(title, SegmentBorder(choices));
        if (row.Children[0] is StackPanel { Children: [TextBlock label, ..] })
        {
            label.FontSize = 12.5;
            label.FontWeight = FontWeights.Normal;
            label.Foreground = UI.Brush(_palette.SubItemText);
            label.SetResourceReference(TextBlock.ForegroundProperty, "SettingsSubItemText");
        }
        return row;
    }
    private void UsageSizes()
    {
        var dimensions=new Grid { Margin=new Thickness(0,8,0,0) }; dimensions.ColumnDefinitions.Add(new()); dimensions.ColumnDefinitions.Add(new());
        var width=Dimension(Loc.S("common.width"),S.Width,S.MinimumWidth,1200,value=>Resize(s=>{s.Width=value;s.QuickSize=null;}), out var showWidth); width.Margin=new Thickness(0,0,20,0); dimensions.Children.Add(width);
        var height=Dimension(Loc.S("common.height"),S.Height,140,400,value=>Resize(s=>{s.Height=value;s.QuickSize=null;}), out var showHeight); height.Margin=new Thickness(20,0,0,0); Grid.SetColumn(height,1); dimensions.Children.Add(height);
        Target.Children.Add(dimensions);
        var sizes = KeepPreview(new UniformGrid { Columns = 3, Width = 292 });
        foreach (var size in Enum.GetValues<PanelSize>())
        {
            var (presetWidth, presetHeight) = S.PresetSize(size);
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = PanelSizes.Name(size), GroupName = "PanelSize",
                IsChecked = (S.QuickSize ?? S.CurrentPreset) == size };
            AutomationProperties.SetName(choice, Loc.S("settingswindow.quick_size") + PanelSizes.Name(size));
            choice.Checked += (_, _) => { Resize(s => { s.Width = presetWidth; s.Height = presetHeight; s.QuickSize = size; }); showWidth(S.Width); showHeight(S.Height); };
            sizes.Children.Add(choice);
        }
        QuickSizeRow(sizes);
    }
    private string ResetConfirmText(int page) => Loc.S("settingswindow.this_puts_every_setting_on_the", _pages[page])
        + (page == 3 ? Loc.S("settingswindow.the_application_list_also_goes_back") : "")
        + (page == NoticeAppsSettingsPage ? Loc.S("settingswindow.the_applications_you_added_and_each") : "")
        + (page == AgentsSettingsPage ? Loc.S("settingswindow.the_styles_you_made_are_deleted") : "");
    private void ResetPage()
    {
        var defaults=new AppSettings();
        if(_page==0)
        {
            try { Native.StartupRegistration.SetEnabled(false); }
            catch(Exception ex) when(ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {SaveStatus(Loc.S("settingswindow.could_not_restore_the_startup_setting")+ex.Message,true);return;}
        }
        Change(s=>
        {
            switch(_page)
            {
                case 0:s.LaunchAtStartup=false;s.ShowTrayIcon=defaults.ShowTrayIcon;s.MemoryMode=defaults.MemoryMode;s.Theme=defaults.Theme;s.Language=Loc.TraditionalChinese;s.OpenDelay=defaults.OpenDelay;s.ClickToExpand=defaults.ClickToExpand;s.CloseDelay=defaults.CloseDelay;s.Animations=defaults.Animations;s.AnimationDuration=defaults.AnimationDuration;s.AlwaysOnTop=defaults.AlwaysOnTop;s.ForceTopmost=defaults.ForceTopmost;s.Maximized=defaults.Maximized;s.Borderless=defaults.Borderless;s.Exclusive=defaults.Exclusive;s.Occupied=defaults.Occupied;s.FullscreenRules=[];s.PanelScale=defaults.PanelScale;s.CompactSurfaceTransparency=defaults.CompactSurfaceTransparency;s.ExpandedSurfaceTransparency=defaults.ExpandedSurfaceTransparency;s.CompactRimTransparency=defaults.CompactRimTransparency;s.ExpandedRimTransparency=defaults.ExpandedRimTransparency;s.CompactContentTransparency=defaults.CompactContentTransparency;s.ExpandedContentTransparency=defaults.ExpandedContentTransparency;s.UiFont=defaults.UiFont;s.SettingsFollowsFont=defaults.SettingsFollowsFont;
                    s.ClickThrough=defaults.ClickThrough;s.ClickThroughPanel=defaults.ClickThroughPanel;s.ClickThroughKeyboard=defaults.ClickThroughKeyboard;s.WindowCapture=defaults.WindowCapture;s.PixelShift=defaults.PixelShift;break;
                case HotkeysPage:foreach(var kind in Enum.GetValues<HotkeyKind>())s.SetHotkey(kind,defaults.Hotkey(kind));break;
                case 1:s.Style=defaults.Style;s.LineOpens=defaults.LineOpens;s.NotchSummary=defaults.NotchSummary;s.NotchMusic=defaults.NotchMusic;s.CapsuleSummary=defaults.CapsuleSummary;s.CapsuleMusic=defaults.CapsuleMusic;s.MusicIndicatorProgress=defaults.MusicIndicatorProgress;
                    s.QuotaRingNames=defaults.QuotaRingNames;s.QuotaRingLabels=defaults.QuotaRingLabels;s.QuotaRingFigures=defaults.QuotaRingFigures;s.QuotaRingResets=defaults.QuotaRingResets;
                    s.NotchEqualizer=defaults.NotchEqualizer;s.CapsuleEqualizer=defaults.CapsuleEqualizer;s.NotchClock=defaults.NotchClock;s.CapsuleClock=defaults.CapsuleClock;s.ClockStyle=defaults.ClockStyle;s.ClockColor=defaults.ClockColor;s.ClockCustomColor=defaults.ClockCustomColor;s.ClockGradient=[.. PanelTheme.Current.ClockGradients[0].Stops];s.Clock24Hour=defaults.Clock24Hour;s.ClockSeconds=defaults.ClockSeconds;s.ClockDate=defaults.ClockDate;s.ClockDatePosition=defaults.ClockDatePosition;s.ClockDateFormat=defaults.ClockDateFormat;s.ClockWeekday=defaults.ClockWeekday;s.ClockWeekdayFormat=defaults.ClockWeekdayFormat;CopyCollapsedSize(s,defaults);s.GripDoubleClick=defaults.GripDoubleClick;
                    s.NotchMonitor=defaults.NotchMonitor;s.CapsuleMonitor=defaults.CapsuleMonitor;s.NotchWeather=defaults.NotchWeather;s.CapsuleWeather=defaults.CapsuleWeather;s.NotchDock=defaults.NotchDock;s.CapsuleDock=defaults.CapsuleDock;s.NotchDevices=defaults.NotchDevices;s.CapsuleDevices=defaults.CapsuleDevices;s.NotchOrder=defaults.NotchOrder;s.CapsuleOrder=defaults.CapsuleOrder;s.NotchTransfer=defaults.NotchTransfer;s.CapsuleTransfer=defaults.CapsuleTransfer;s.NotchNotices=defaults.NotchNotices;s.CapsuleNotices=defaults.CapsuleNotices;s.NotchAgenda=defaults.NotchAgenda;s.CapsuleAgenda=defaults.CapsuleAgenda;
                    PanelThemes.ApplyClock(PanelTheme.Current,s);break;
                case 2:s.WeatherPage=defaults.WeatherPage;s.WeatherWidth=defaults.WeatherWidth;s.WeatherHeight=defaults.WeatherHeight;s.WeatherDotWidth=defaults.WeatherDotWidth;s.WeatherDotHeight=defaults.WeatherDotHeight;s.UsagePage=true;s.MusicPage=defaults.MusicPage;s.DefaultPage=defaults.DefaultPage;s.RightClickSettings=defaults.RightClickSettings;s.PanelHandles=defaults.PanelHandles;s.Width=defaults.Width;s.Height=defaults.Height;s.QuickSize=null;s.MusicWidth=defaults.MusicWidth;s.MusicHeight=defaults.MusicHeight;s.MouseWheel=defaults.MouseWheel;s.ExpandAtPointer=defaults.ExpandAtPointer;
                    s.MonitorPage=defaults.MonitorPage;s.MonitorWidth=defaults.MonitorWidth;s.MonitorHeight=defaults.MonitorHeight;s.PageOrder=defaults.PageOrder;
                    s.ClipboardPage=defaults.ClipboardPage;s.ClipboardWidth=defaults.ClipboardWidth;s.ClipboardHeight=defaults.ClipboardHeight;
                    s.DevicesPage=defaults.DevicesPage;s.DevicesWidth=defaults.DevicesWidth;s.DevicesHeight=defaults.DevicesHeight;
                    s.AgendaPage=defaults.AgendaPage;s.AgendaWidth=defaults.AgendaWidth;s.AgendaHeight=defaults.AgendaHeight;
                    s.DockPage=defaults.DockPage;s.DockWidth=defaults.DockWidth;s.DockHeight=defaults.DockHeight;s.DockView=defaults.DockView;
                    s.NoticesPage=defaults.NoticesPage;s.NoticesWidth=defaults.NoticesWidth;s.NoticesHeight=defaults.NoticesHeight;s.NoticeListShare=defaults.NoticeListShare;break;
                case MonitorSettingsPage:s.MonitorPalette=defaults.MonitorPalette;s.MonitorCustomColors=defaults.MonitorCustomColors;s.CompactWarningColor=null;s.CompactCriticalColor=null;s.CoreDisplay=defaults.CoreDisplay;s.CoreMatrixColumns=defaults.CoreMatrixColumns;s.ExpandedCustomCards=defaults.ExpandedCustomCards;s.ExpandedCardOrder=[];s.MonitorProcesses=defaults.MonitorProcesses;s.MonitorSort=defaults.MonitorSort;s.MonitorMain=defaults.MonitorMain;
                    s.ExpandedGridTiles=null;
                    s.CompactMonitor=defaults.CompactMonitor;s.CompactMonitorItems=defaults.CompactMonitorItems;s.CompactReadings=defaults.CompactReadings;s.CompactCombineRates=defaults.CompactCombineRates;s.CompactCombineTotals=defaults.CompactCombineTotals;s.NotchAutoWidth=defaults.NotchAutoWidth;s.CapsuleAutoWidth=defaults.CapsuleAutoWidth;s.MonitorTemperatures=defaults.MonitorTemperatures;s.MonitorStorage=defaults.MonitorStorage;s.MonitorPower=defaults.MonitorPower;s.MonitorFrames=defaults.MonitorFrames;s.ExpandedTable=null;s.MonitorGpuUsage=defaults.MonitorGpuUsage;s.MonitorTrafficPeriod=defaults.MonitorTrafficPeriod;s.MonitorShowFree=defaults.MonitorShowFree;break;
                case DevicesSettingsPage:s.DeviceLowPercent=defaults.DeviceLowPercent;s.DeviceWarningPercent=defaults.DeviceWarningPercent;s.DeviceFigures=defaults.DeviceFigures;s.DeviceBatteryEstimates=defaults.DeviceBatteryEstimates;s.DeviceConnectNotice=defaults.DeviceConnectNotice;s.DeviceBatteryNotice=defaults.DeviceBatteryNotice;break;
                case ShelfLayoutSettingsPage:s.ShelfShown=defaults.ShelfShown;s.ShelfArrangement=defaults.ShelfArrangement;s.ShelfSameSideStack=defaults.ShelfSameSideStack;s.ShelfFileShare=defaults.ShelfFileShare;s.ShelfStripWheelSwitch=defaults.ShelfStripWheelSwitch;s.ShelfMiddleSwitch=defaults.ShelfMiddleSwitch;s.ShelfSwipeSwitch=defaults.ShelfSwipeSwitch;break;
                case ClipboardSettingsPage:s.ClipboardRecord=defaults.ClipboardRecord;s.ClipboardCopyNotice=defaults.ClipboardCopyNotice;s.ClipboardClickCopyOnly=defaults.ClipboardClickCopyOnly;s.ClipboardExcluded=[];s.ClipboardKeepHistory=defaults.ClipboardKeepHistory;s.ClipboardKeepFor=defaults.ClipboardKeepFor;break;
                case 3:{var previous=s.Apps;s.QuotaAlerts=defaults.QuotaAlerts;s.IncludeWsl=defaults.IncludeWsl;s.QuotaRingStyle=defaults.QuotaRingStyle;s.QuotaRingRemaining=defaults.QuotaRingRemaining;s.QuotaRingLetters=defaults.QuotaRingLetters;s.Apps=defaults.Apps;PanelThemes.CarryAppChoices(s,previous);break;}
                case 5:s.EqualizerAlways=defaults.EqualizerAlways;s.EqualizerBars=defaults.EqualizerBars;s.EqualizerMode=defaults.EqualizerMode;s.EqualizerColor=defaults.EqualizerColor;s.EqualizerCustomColor=defaults.EqualizerCustomColor;
                    s.MusicText=defaults.MusicText;s.MusicEqualizerBars=defaults.MusicEqualizerBars;s.MusicTrackNotice=defaults.MusicTrackNotice;s.MusicTrackNoticeInPart=defaults.MusicTrackNoticeInPart;s.MusicPausedHide=defaults.MusicPausedHide;s.MusicInstrumentalTitle=defaults.MusicInstrumentalTitle;s.MusicLyricAutoWidth=defaults.MusicLyricAutoWidth;s.MusicTitleAutoWidth=defaults.MusicTitleAutoWidth;s.MusicCompactCover=defaults.MusicCompactCover;s.MusicPageCover=defaults.MusicPageCover;s.LyricsEnabled=defaults.LyricsEnabled;s.MusicSimulatedKaraoke=defaults.MusicSimulatedKaraoke;s.MusicLyricsLayout=defaults.MusicLyricsLayout;s.MusicLyricsAlign=defaults.MusicLyricsAlign;
                    s.MusicLyricColor=defaults.MusicLyricColor;s.MusicLyricCustomColor=defaults.MusicLyricCustomColor;break;
                case MusicGesturesPage:s.MusicDragLeft=defaults.MusicDragLeft;s.MusicDragRight=defaults.MusicDragRight;s.MusicDragUp=defaults.MusicDragUp;s.MusicDragDown=defaults.MusicDragDown;
                    s.MusicSwipeLeft=defaults.MusicSwipeLeft;s.MusicSwipeRight=defaults.MusicSwipeRight;break;
                case 6:s.AppleMusicFullControl=defaults.AppleMusicFullControl;break;
                case ThemePage:{ChooseTheme(s,defaults.PanelTheme);var palette=PanelThemes.Resolve(PanelTheme.Find(defaults.PanelTheme));
                    s.ClockStyle=defaults.ClockStyle;s.ClockColor=defaults.ClockColor;s.ClockCustomColor=defaults.ClockCustomColor;s.ClockGradient=[.. palette.ClockGradients[0].Stops];
                    PanelThemes.ApplyMatching(palette,s);break;}
                case NoticesSettingsPage:s.NoticeStyles=new();s.NoticeStaySeconds=defaults.NoticeStaySeconds;s.NoticeSoundVolume=defaults.NoticeSoundVolume;s.NoticeStripIcons=defaults.NoticeStripIcons;s.NoticeStripSummary=defaults.NoticeStripSummary;s.NoticeLineDot=defaults.NoticeLineDot;s.NoticeStripAgents=defaults.NoticeStripAgents;s.NoticeAgentsMerged=defaults.NoticeAgentsMerged;s.NoticeHoverStays=defaults.NoticeHoverStays;
                    s.NoticeRespectFocus=defaults.NoticeRespectFocus;s.NoticesPausedUntil=null;s.NoticeHistory=defaults.NoticeHistory;s.NoticeHistoryHours=defaults.NoticeHistoryHours;
#if !ENABLE_MAIL
                    s.NoticeCodeCopy=defaults.NoticeCodeCopy;s.NoticeCodes=defaults.NoticeCodes;
#endif
                    break;
                case NoticeAppsSettingsPage:s.NoticeApps=[];break;
                case AgentsSettingsPage:s.AgentStyles=defaults.AgentStyles;s.AgentStyleOf=defaults.AgentStyleOf;s.AgentApprovalsHeld=defaults.AgentApprovalsHeld;s.AgentQuestionsHeld=defaults.AgentQuestionsHeld;
                    _agentStyleShown=EdgeBar.Core.Agents.AgentStyle.DefaultId;_agentStyleRenaming=false;break;
                case AgendaSettingsPage:s.AgendaStripMode=defaults.AgendaStripMode;s.AgendaStripEvents=defaults.AgendaStripEvents;s.AgendaStripTodos=defaults.AgendaStripTodos;s.AgendaStripNote=defaults.AgendaStripNote;
                    s.AgendaStripEventForm=defaults.AgendaStripEventForm;s.AgendaStripTodoForm=defaults.AgendaStripTodoForm;s.AgendaWeekStart=defaults.AgendaWeekStart;s.AgendaEventMinutes=defaults.AgendaEventMinutes;
                    s.AgendaRemindTimed=defaults.AgendaRemindTimed;s.AgendaRemindAllDay=defaults.AgendaRemindAllDay;s.AgendaSnoozeMinutes=defaults.AgendaSnoozeMinutes;s.AgendaLeftTodos=defaults.AgendaLeftTodos;
                    s.AgendaDoneTodos=defaults.AgendaDoneTodos;s.AgendaFromNotices=defaults.AgendaFromNotices;s.AgendaRemindOthers=defaults.AgendaRemindOthers;break;
            }
        });
        if(_page==0)RebuildTheme();else ShowPage(_page);
    }

    private void Resize(Action<AppSettings> edit, PanelPage page = PanelPage.Usage)
    { bool shown = PanelPages.Shown(S, page); Change(edit); if (!shown) return; _preview = true; _app.PreviewPanel.Preview(true); _app.PreviewPanel.SelectPage(page, remember: false); }

    private void Interaction()
    {
        SectionTitle(Loc.S("settingswindow.hover_and_animation"));
        var duration = SliderRow(Loc.S("settingswindow.animation_duration"), S.AnimationDuration, 100, 1000, 20, Loc.S("settingswindow.ms"), value => Change(s => s.AnimationDuration = (int)value, PanelRefresh.None),
            Loc.S("settingswindow.how_long_expanding_collapsing_and_change"));
        var openDelay = SliderRow(Loc.S("settingswindow.expand_delay"), S.OpenDelay, 0, 2000, 50, Loc.S("settingswindow.ms"), value => Change(s => s.OpenDelay = (int)value, PanelRefresh.None),
            Loc.S("settingswindow.how_long_the_pointer_rests_on"));
        static void Enable(Grid row, bool enabled)
        {
            foreach (var control in row.Children.OfType<FrameworkElement>().Where(control => Grid.GetColumn(control) > 0)) control.IsEnabled = enabled;
            foreach (var part in row.Children.OfType<FrameworkElement>().Where(control => control is not Slider)) part.Opacity = enabled ? 1 : .4;
        }
        Enable(duration, S.Animations);
        Enable(openDelay, !S.ClickToExpand);
        Group(ExpandWayRow(click => Enable(openDelay, !click)), openDelay,
            SliderRow(Loc.S("settingswindow.collapse_delay"), S.CloseDelay, 0, 2000, 50, Loc.S("settingswindow.ms"), value => Change(s => s.CloseDelay = (int)value, PanelRefresh.None),
                Loc.S("settingswindow.how_long_after_the_pointer_leaves")),
            Toggle(Loc.S("settingswindow.animations"), S.Animations, value => { Change(s => s.Animations = value); Enable(duration, value); }, help:
                Loc.S("settingswindow.switches_all_animation_on_or_off")), duration);
    }

    private void WindowRules()
    {
        SectionTitle(Loc.S("settingswindow.window_behavior"));
        var rules = new StackPanel();
        foreach (var row in new[]
        {
            BehaviorRow(Loc.S("settingswindow.when_a_window_is_maximized"), S.Maximized, value => RuleChanged(s => s.Maximized = value)),
            BehaviorRow(Loc.S("settingswindow.when_an_app_is_in_borderless"), S.Borderless, value => RuleChanged(s => s.Borderless = value)),
            BehaviorRow(Loc.S("settingswindow.when_an_app_is_in_exclusive"), S.Exclusive, value => RuleChanged(s => s.Exclusive = value)),
            BehaviorRow(Loc.S("settingswindow.when_a_window_overlaps_edgebar"), S.Occupied, value => RuleChanged(s => s.Occupied = value),
                Loc.S("settingswindow.applies_when_a_window_is_moved")),
            Toggle(Loc.S("settingswindow.also_check_windows_behind"), S.BackgroundWindows, value => Change(s => s.BackgroundWindows = value, PanelRefresh.None),
                help: Loc.S("settingswindow.when_on_a_window_behind_the")),
            ExceptionsRow(),
            Toggle(Loc.S("settingswindow.pixel_shift"), S.PixelShift, value => Change(s => s.PixelShift = value, PanelRefresh.None),
                help: Loc.S("settingswindow.pixel_shift_help"))
        })
        {
            rules.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            rules.Children.Add(row);
        }
        var keep = new StackPanel { Visibility = S.AlwaysOnTop ? Visibility.Visible : Visibility.Collapsed };
        var onTop = Toggle(Loc.S("settingswindow.keep_above_other_windows"), S.AlwaysOnTop, value =>
        {
            if (S.AlwaysOnTop != value) Change(s => s.AlwaysOnTop = value);
            keep.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        }, help: Loc.S("settingswindow.when_off_other_windows_can_cover"));
        var behavior = new StackPanel();
        behavior.Children.Add(onTop); behavior.Children.Add(rules);
        Group(behavior);
        SectionTitle(Loc.S("settingswindow.compatibility"));
        var raise = ActionButton(Loc.S("settingswindow.raise_now"), () =>
        {
            foreach (var panel in _app.Panels.ToList()) Native.WindowsHost.RaiseOnce(panel, S.AlwaysOnTop);
        });
        raise.BorderBrush = UI.Brush(_palette.Border);
        raise.Background = UI.Brush(_palette.Input);
        keep.Children.Add(Toggle(Loc.S("settingswindow.force_on_top"), S.ForceTopmost, value => Change(s => s.ForceTopmost = value, PanelRefresh.None), help:
            Loc.S("settingswindow.when_on_the_panel_stays_above")));
        keep.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
        var topRows = new StackPanel();
        topRows.Children.Add(keep);
        topRows.Children.Add(Row(Loc.S("settingswindow.raise_once"), raise, help: () => Loc.S("settingswindow.each_click_raises_the_panel_once")));
        Group(topRows,
            ClickThroughRows(),
            Toggle(Loc.S("settingswindow.allow_window_capture"), S.WindowCapture, value => Change(s => s.WindowCapture = value, PanelRefresh.PanelOnly), help:
                Loc.S("settingswindow.when_on_obs_and_other_recording")));
    }

    private void Pages()
    {
        SectionTitle(Loc.S("settingswindow.notifications"));
        Group(Toggle(Loc.S("settingswindow.warning_and_critical_notices"), S.QuotaAlerts, v => Change(s => s.QuotaAlerts = v, PanelRefresh.None), help:
                Loc.S("settingswindow.when_an_app_s_used_share", AppPresets.WarningPercent, AppPresets.CriticalPercent)));
        SectionTitle(Loc.S("settingswindow.data_sources"));
        Group(Toggle(Loc.S("settingswindow.include_usage_from_wsl"), S.IncludeWsl, v => Change(s => s.IncludeWsl = v), help:
            Loc.S("settingswindow.when_on_the_claude_code_and")));
        QuotaRingSection();
        SectionTitle(Loc.S("noticefamilies.apps"));
        _appRows = new StackPanel();
        foreach (var entry in S.Apps) _appRows.Children.Add(AppRow(entry));
        UpdateDividers(); UpdateShowLimit();
        var list = new StackPanel();
        var headings = AppColumns(); headings.Height = 34;
        AddHeadings(headings, new[]
        {
            (Loc.S("settingswindow.quota_source"), 1, Loc.S("settingswindow.where_this_column_s_quota_balance")),
            (Loc.S("settingswindow.usage_app"), 2, Loc.S("settingswindow.the_app_whose_token_usage_cost")),
            (Loc.S("settingswindow.display_name"), 3, Loc.S("settingswindow.the_name_shown_on_the_panel")),
            (Loc.S("common.theme"), 4, Loc.S("settingswindow.the_color_of_this_column_s")),
            (Loc.S("common.warning_2"), 5, Loc.S("settingswindow.at_70_used_30_left_progress")),
            (Loc.S("common.critical"), 6, Loc.S("settingswindow.at_90_used_10_left_progress")),
            (Loc.S("settingsmonitor.show"), 7, Loc.S("settingswindow.up_to_apps_are_shown_at", AppPresets.MaximumShownApps))
        });
        list.Children.Add(headings);
        list.Children.Add(new Border { Child = _appRows, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0, 1, 0, 1) });
        var add = ActionButton("", () =>
        {
            // Past the display limit a new app is added switched off.
            Change(s => s.Apps.Add(new AppEntry { QuotaSource = ProviderId.Codex, UsageSource = ProviderId.Codex, Enabled = !s.ShownAppsFull }));
            ShowPage(3);
        });
        var addContent = new StackPanel { Orientation = Orientation.Horizontal };
        addContent.Children.Add(Stroke("M 5,0 L 5,10 M 0,5 L 10,5", 10, 10, TextSecondary));
        var addLabel = TextLine(Loc.S("common.add_app"), 12.5, TextSecondary); addLabel.Margin = new Thickness(8, 0, 0, 0); addLabel.VerticalAlignment = VerticalAlignment.Center; addContent.Children.Add(addLabel);
        add.Content = addContent; add.HorizontalAlignment = HorizontalAlignment.Left; add.Margin = new Thickness(10, 6, 0, 6); add.Padding = new Thickness(10, 6, 12, 6);
        add.ToolTip = Loc.S("settingswindow.the_same_quota_source_or_usage", AppPresets.MaximumShownApps);
        AutomationProperties.SetName(add, Loc.S("common.add_app"));
        list.Children.Add(add);
        _content.Children.Add(list);
    }

    private void AddHeadings(Grid headings, IEnumerable<(string Title, int Column, string Help)> columns)
    {
        foreach (var (title, column, help) in columns)
        {
            var label = TextLine(title, 11, TextSecondary);
            FrameworkElement heading = label;
            if (help.Length > 0)
            {
                var info = SmallHelp(title, () => help); info.Margin = new Thickness(2.5 - 6, -6, -6, -6);
                heading = new HelpHeading(label, info);
            }
            heading.VerticalAlignment = VerticalAlignment.Center; heading.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(heading, column); headings.Children.Add(heading);
        }
    }

    private static GridLength SwatchColumn => new(Loc.IsEnglish ? 60 : 50);

    private static Grid AppColumns()
    {
        var grid = new Grid { Background = Brushes.Transparent };
        var swatch = SwatchColumn;
        foreach (var width in new[] { new GridLength(40), new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star),
            new GridLength(1.12, GridUnitType.Star), swatch, swatch, swatch, new GridLength(50), new GridLength(32) })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return grid;
    }

    private Border AppRow(AppEntry entry)
    {
        var row = AppColumns();
        row.RowDefinitions.Add(new RowDefinition { Height = new GridLength(68) });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var handle = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll,
            HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
        row.Children.Add(handle);
        string name = entry.Name;
        var quota = SourceSelector(entry, true); Grid.SetColumn(quota, 1); row.Children.Add(quota);
        var usage = SourceSelector(entry, false); Grid.SetColumn(usage, 2); row.Children.Add(usage);
        var nameField = AppNameField(entry);
        Grid.SetColumn(nameField, 3); row.Children.Add(nameField);

        var theme = ColorSwatch(name, Loc.S("settingsdevices.theme"), entry.ThemeColor.Length > 0 ? entry.ThemeColor : PanelTheme.AppDefault(entry.QuotaSource), entry.ThemeColor.Length == 0, value => Change(s => s.Entry(entry.InstanceId)!.ThemeColor = value), owner: entry.InstanceId);
        var warning = ColorSwatch(name, Loc.S("settingsdevices.warning"), entry.WarningColor.Length > 0 ? entry.WarningColor : PanelTheme.WarningDefault, entry.WarningColor.Length == 0, value => Change(s => s.Entry(entry.InstanceId)!.WarningColor = value), AppPresets.WarningPercent, entry.InstanceId);
        var critical = ColorSwatch(name, Loc.S("settingsdevices.critical"), entry.CriticalColor.Length > 0 ? entry.CriticalColor : PanelTheme.CriticalDefault, entry.CriticalColor.Length == 0, value => Change(s => s.Entry(entry.InstanceId)!.CriticalColor = value), AppPresets.CriticalPercent, entry.InstanceId);
        Grid.SetColumn(theme, 4); row.Children.Add(theme); Grid.SetColumn(warning, 5); row.Children.Add(warning); Grid.SetColumn(critical, 6); row.Children.Add(critical);
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = entry.Enabled, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, Loc.S("settingsmonitor.show_2") + name); AutomationProperties.SetAutomationId(toggle, "enabled-" + entry.InstanceId.ToString("N"));
        toggle.Tag = ShowToggleTag; ToolTipService.SetShowOnDisabled(toggle, true);
        toggle.Checked += (_, _) => { Change(s => s.Entry(entry.InstanceId)!.Enabled = true); UpdateShowLimit(); };
        toggle.Unchecked += (_, _) => { Change(s => s.Entry(entry.InstanceId)!.Enabled = false); UpdateShowLimit(); };
        Grid.SetColumn(toggle, 7); row.Children.Add(toggle);
        AttachDrag(handle, name);
        var remove = ActionButton("", () =>
        {
            if (!Confirm(Loc.S("settingswindow.remove_app"), Loc.S("settingswindow.this_removes_from_the_panel_with", name), Loc.S("common.remove"))) return;
            Change(s => s.Apps.RemoveAll(app => app.InstanceId == entry.InstanceId));
            ShowPage(3);
        });
        var cross = Stroke("M 0,0 L 8,8 M 8,0 L 0,8", 8, 8, TextSecondary);
        cross.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        remove.Style = (Style)FindResource("SettingsGlyphButton"); remove.Content = cross; remove.Width = 24; remove.Height = 26; remove.Padding = new Thickness(0);
        AutomationProperties.SetName(remove, Loc.S("common.remove_2") + name); AutomationProperties.SetAutomationId(remove, "remove-" + entry.InstanceId.ToString("N"));
        remove.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(remove, 8); row.Children.Add(remove);
        var border = new Border { Child = row, Height = AppRowHeight, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0), Tag = entry,
            RenderTransform = new TranslateTransform() };
        AttachSourceDetails(entry, row, border);
        return border;
    }

    private Button SourceSelector(AppEntry entry, bool quota)
    {
        string role = quota ? Loc.S("settingswindow.quota_source") : Loc.S("settingswindow.usage_app");
        ProviderId? selected = quota ? entry.QuotaSource : entry.UsageSource;
        string Label(ProviderId? id) => quota ? AppPresets.Name(id!.Value) : ProviderCatalog.UsageName(id);
        var select = new DropDownButton { Style = (Style)FindResource("SettingsButton"), Value = () => Label(selected) };
        var selectContent = new DockPanel();
        var chevron = Chevron(); chevron.Foreground = UI.Brush(TextSecondary); chevron.Margin = new Thickness(8, ChevronDrop.Top, 0, ChevronDrop.Bottom); DockPanel.SetDock(chevron, Dock.Right); selectContent.Children.Add(chevron);
        var selectLabel = TextLine(Label(selected), 12.5, TextPrimary, FontWeights.SemiBold);
        selectLabel.VerticalAlignment = VerticalAlignment.Center; selectLabel.TextTrimming = TextTrimming.CharacterEllipsis;
        selectContent.Children.Add(selectLabel);
        select.Content = selectContent; select.Height = 34;
        select.ToolTip = quota ? ProviderCatalog.QuotaTip(selected!.Value) : ProviderCatalog.UsageTip(selected);
        select.HorizontalContentAlignment = HorizontalAlignment.Stretch; select.VerticalAlignment = VerticalAlignment.Center;
        select.Padding = new Thickness(9, 0, 9, 0); select.Margin = new Thickness(6, 0, 6, 0);
        select.Background = UI.Brush(_palette.Input); select.BorderBrush = UI.Brush(_palette.InputBorder);
        AutomationProperties.SetName(select, role + " " + entry.Name);
        AutomationProperties.SetAutomationId(select, (quota ? "quota-" : "usage-") + entry.InstanceId.ToString("N"));
        var menu = new Popup { PlacementTarget = select, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        var items = new StackPanel { Width = 208 };
        Button? current = null;
        string? group = null;
        IEnumerable<ProviderId?> options = quota
            ? ProviderCatalog.Sources.Cast<ProviderId?>()
            : ProviderCatalog.UsageSources.Cast<ProviderId?>().Prepend(null);
        foreach (var id in options)
        {
            if (quota && ProviderCatalog.Group(id!.Value) != group)
            {
                group = ProviderCatalog.Group(id.Value);
                if (items.Children.Count > 0) items.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(4, 5, 4, 3) });
                var header = TextLine(group, 10.5, TextTertiary); header.Margin = new Thickness(10, 4, 10, 3); items.Children.Add(header);
            }
            var item = MenuEntry(Label(id), "", true, id == selected);
            item.ToolTip = quota ? ProviderCatalog.QuotaTip(id!.Value) : ProviderCatalog.UsageTip(id);
            if (id == selected) current = item;
            item.Click += (_, _) =>
            {
                menu.IsOpen = false;
                PopupMotion.AfterClose(Choose);
            };
            void Choose()
            {
                if (id != selected) Change(s =>
                {
                    var current = s.Entry(entry.InstanceId)!;
                    if (quota)
                    {
                        var previousQuota = current.QuotaSource;
                        current.QuotaSource = id!.Value;
                        current.Site = "";
                        current.Script = id == ProviderId.Custom ? ProviderScripts.Example : "";
                        current.SecretRevision = Guid.Empty;
                        if (current.UsageSource is null || current.UsageSource == previousQuota)
                            current.UsageSource = ProviderCatalog.IsUsageSource(id.Value) ? id.Value : null;
                    }
                    else current.UsageSource = id;
                });
                if (quota && (!ProviderCatalog.IsBuiltIn(id!.Value) || ProviderCatalog.HasLogin(id.Value))) { CollapseSourceRows(); _expandedSource = entry.InstanceId; }
                RefreshAppRow(entry.InstanceId);
            }
            AutomationProperties.SetName(item, Loc.S("settingswindow.select") + Label(id)); items.Children.Add(item);
            if (!quota && id is null)
                items.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(4, 5, 4, 5) });
        }
        var list = new ScrollViewer
        {
            Style = (Style)FindResource("SettingsScrollViewer"), Content = items, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var surface = new Border
        {
            Child = list, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(5)
        };
        menu.Child = surface;
        menu.Opened += (_, _) =>
        {
            list.ScrollToTop();
            if (current is { } chosen) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => chosen.BringIntoView());
        };
        select.Tag = menu;
        select.Menu = menu;
        double MenuLimit()
        {
            items.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double height = surface.Padding.Top + surface.Padding.Bottom + surface.BorderThickness.Top + surface.BorderThickness.Bottom;
            int shown = 0;
            foreach (UIElement row in items.Children)
            {
                bool source = row is Button;
                if (source && shown == MenuRows) return height + row.DesiredSize.Height / 2;
                height += row.DesiredSize.Height;
                if (source) shown++;
            }
            return double.PositiveInfinity;
        }
        select.Click += (_, _) => { if (!menu.IsOpen) { FitMenuToScreen(select, menu, surface, MenuLimit()); menu.VerticalOffset = 0; } };
        TogglePopup(select, menu);
        return select;
    }
    private const int MenuRows = 10;

    // where the button is, so it is measured again each time the menu opens. limit caps the height even where there is more room.
    private static void FitMenuToScreen(FrameworkElement anchor, Popup menu, FrameworkElement surface, double limit = double.PositiveInfinity)
    {
        const double Gap = 4, Edge = 8;
        if (PresentationSource.FromVisual(anchor)?.CompositionTarget is not { } target) return;
        var fromDevice = target.TransformFromDevice;
        var top = anchor.PointToScreen(new Point(0, 0));
        var bottom = anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight));
        var work = Native.WindowsHost.WorkAreaAt(new Point((top.X + bottom.X) / 2, (top.Y + bottom.Y) / 2));
        double below = fromDevice.Transform(new Vector(0, work.Bottom - bottom.Y)).Y - Gap - Edge;
        double above = fromDevice.Transform(new Vector(0, top.Y - work.Top)).Y - Gap - Edge;
        surface.MaxHeight = double.PositiveInfinity;
        surface.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        bool down = Math.Min(surface.DesiredSize.Height, limit) <= below || below >= above;
        menu.Placement = down ? PlacementMode.Bottom : PlacementMode.Top;
        menu.VerticalOffset = down ? Gap : -Gap;
        surface.MaxHeight = Math.Max(0, Math.Min(limit, down ? below : above));
    }

    private void TogglePopup(ButtonBase button, Popup popup)
    {
        popup.Opened += (_, _) => { button.IsHitTestVisible = false; _shownPopups.Add(popup); };
        PopupMotion.Attach(popup);
        popup.Closed += (_, _) =>
        {
            button.IsHitTestVisible = true; _shownPopups.Remove(popup);
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, QuotasChanged);
        };
        button.Click += (_, _) => popup.IsOpen = !popup.IsOpen;
    }
    private readonly HashSet<Popup> _shownPopups = [];

    private Button MenuEntry(string name, string note, bool enabled, bool current)
    {
        var content = new DockPanel();
        if (note.Length > 0)
        {
            var hint = TextLine(note, 10.5, TextTertiary); hint.VerticalAlignment = VerticalAlignment.Center; hint.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(hint, Dock.Right); content.Children.Add(hint);
        }
        var label = TextLine(name, 12.5, enabled ? TextPrimary : TextSecondary, current ? FontWeights.SemiBold : FontWeights.Normal); label.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(label);
        var item = ActionButton("", () => { }); item.Content = content; item.IsEnabled = enabled;
        item.HorizontalContentAlignment = HorizontalAlignment.Stretch; item.Padding = new Thickness(9, 6, 9, 6); item.Margin = new Thickness(0, 1, 0, 1);
        if (current) item.Background = UI.Brush(Inset);
        return item;
    }

    private Button ColorSwatch(string app, string label, string color, bool isDefault, Action<string> apply, double? threshold = null, Guid? owner = null, Action? applied = null)
    {
        var button = new Button { Style = (Style)FindResource("SettingsColorButton"), Foreground = UI.Brush(PanelTheme.Readable(color)) };
        AutomationProperties.SetName(button, Loc.S("settingswindow.color_2", app, label)); AutomationProperties.SetHelpText(button, color + (isDefault ? Loc.S("settingsmonitor.default") : ""));
        var popup = new Popup { PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        popup.Child = ColorPicker(color, isDefault, value => { popup.IsOpen = false; PopupMotion.AfterClose(() => { apply(value); if (applied is not null) applied(); else if (owner is { } id) RefreshAppRow(id); else ShowPage(3); }); });
        TogglePopup(button, popup);
        return button;
    }

    private Border ColorPicker(string current, bool isDefault, Action<string> choose, string? resetLabel = null)
    {
        const double width = 224;
        static Color Parse(string value) => (Color)ColorConverter.ConvertFromString(value);
        static string Hex(Color color) => ColorMath.ToHex(color.R, color.G, color.B);
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        string pending = AppPresets.NormalizeColor(current) is { Length: > 0 } valid ? valid : "#FFFFFF";
        var panel = new StackPanel { Width = width };
        var area = new HsvColorPicker(width, 132, _palette.Border) { Margin = new Thickness(0, 0, 0, 12) };
        AutomationProperties.SetName(area, Loc.S("settingswindow.color_picker"));
        panel.Children.Add(area);
        var palette = new UniformGrid { Columns = 6 };
        panel.Children.Add(palette);

        var entry = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var ok = ActionButton(Loc.S("settingsdata.ok"), () => { }, primary: true); ok.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(ok, Dock.Right);
        var reset = ActionButton(resetLabel ?? Loc.S("settingsagents_styles.default"), () => choose("")); reset.IsEnabled = !isDefault; reset.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(reset, Dock.Right);
        entry.Children.Add(ok); entry.Children.Add(reset);
        var dot = new Ellipse { Width = 20, Height = 20, Stroke = UI.Brush(_palette.Border), StrokeThickness = 1, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(dot, Dock.Left); entry.Children.Add(dot);
        var field = new StackPanel { Orientation = Orientation.Horizontal };
        var hash = TextLine("#", 12, TextSecondary); hash.VerticalAlignment = VerticalAlignment.Center; hash.Margin = new Thickness(0, 0, 4, 0); field.Children.Add(hash);
        var input = new TextBox { Style = (Style)FindResource("SettingsNumber"), Width = 60, TextAlignment = TextAlignment.Left, VerticalAlignment = VerticalAlignment.Center, MaxLength = 6 };
        AutomationProperties.SetName(input, Loc.S("settingswindow.color_value")); field.Children.Add(input);
        var chip = new Border { Child = field, Height = 28, CornerRadius = new CornerRadius(6), Background = UI.Brush(Inset), BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(1), Padding = new Thickness(9, 0, 9, 0) };
        FieldFocus(chip, input, () => Brushes.Transparent);
        entry.Children.Add(chip); panel.Children.Add(entry);

        var rings = new List<(Ellipse Ring, string Color)>();
        bool typing = false;
        void Select(string color, object? source)
        {
            pending = color;
            if (source != area) area.SetColor(Parse(color));
            if (source != input) { typing = true; input.Text = color.TrimStart('#'); typing = false; }
            dot.Fill = UI.Brush(color);
            foreach (var (ring, preset) in rings) { bool selected = Same(preset, color); ring.Stroke = UI.Brush(selected ? TextPrimary : _palette.Border); ring.StrokeThickness = selected ? 2 : 1; }
            ok.IsEnabled = !Same(pending, current);
        }
        void Commit() { if (!Same(pending, current)) choose(pending); }
        foreach (var color in PanelTheme.Current.Swatches.Select(swatch => swatch.ToString()))
        {
            var swatch = ActionButton("", () => choose(color)); swatch.Padding = new Thickness(0); swatch.Width = 31; swatch.Height = 31;
            var ring = new Ellipse { Width = 20, Height = 20, Fill = UI.Brush(color) }; swatch.Content = ring; rings.Add((ring, color));
            swatch.ToolTip = color; AutomationProperties.SetName(swatch, Loc.S("settingswindow.color") + color); palette.Children.Add(swatch);
        }
        area.Changed += color => Select(Hex(color), area);
        input.TextChanged += (_, _) => { if (!typing && input.Text.Length == 6 && AppPresets.NormalizeColor(input.Text) is { Length: > 0 } value) Select(value, input); };
        input.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            if (AppPresets.NormalizeColor(input.Text) is { Length: > 0 } value) { Select(value, input); Commit(); }
            e.Handled = true;
        };
        ok.Click += (_, _) => Commit();
        Select(pending, null);
        var surface = new Border
        {
            Child = panel, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9), Padding = new Thickness(12)
        };
        return surface;
    }

    private void RefreshAppRow(Guid id)
    {
        var old = _appRows?.Children.OfType<Border>().FirstOrDefault(b => b.Tag is AppEntry e && e.InstanceId == id);
        if (_appRows is null || old is null || S.Entry(id) is not { } entry) { ShowPage(3); return; }
        int index = _appRows.Children.IndexOf(old);
        _sourceRows.Remove(id);
        _appRows.Children.RemoveAt(index); _appRows.Children.Insert(index, AppRow(entry));
        UpdateDividers(); UpdateShowLimit();
    }

    private const string ShowToggleTag = "show";
    private void UpdateShowLimit()
    {
        if (_appRows is null) return;
        bool full = S.ShownAppsFull;
        foreach (var toggle in _appRows.Children.OfType<Border>().Select(border => border.Child).OfType<Grid>()
            .SelectMany(row => row.Children.OfType<CheckBox>()).Where(box => ShowToggleTag.Equals(box.Tag)))
        {
            bool blocked = full && toggle.IsChecked != true;
            toggle.IsEnabled = !blocked;
            toggle.ToolTip = blocked ? Loc.S("settingswindow.up_to_apps_can_be_shown", AppPresets.MaximumShownApps) : null;
        }
    }

    private void UpdateDividers() { if (_appRows is not null) UpdateDividers(_appRows); }
    private static void UpdateDividers(Panel rows)
    {
        for (int i = 0; i < rows.Children.Count; i++)
            if (rows.Children[i] is Border border) border.BorderThickness = new Thickness(0, i == 0 ? 0 : 1, 0, 0);
    }

    private void About()
    {
        var description=TextLine(Loc.S("settingswindow.a_floating_panel_at_the_top"),13,TextSecondary);description.Margin=new Thickness(0,0,0,30);_content.Children.Add(description);
        SectionTitle(Loc.S("settingsupdates.software_update"));
        _aboutUpdateView = CreateUpdateView(true); Group(_aboutUpdateView.Root);
        SectionTitle(Loc.S("settingswindow.project"));
        var version = new StackPanel { Orientation = Orientation.Horizontal };
        var current = TextLine(_app.Updates.CurrentVersion,12,TextSecondary); current.VerticalAlignment = VerticalAlignment.Center; version.Children.Add(current);
        var notes = ActionButton(Loc.S("settingsreleasenotes.what_s_new"), ShowReleaseNotes); notes.Style = (Style)FindResource("SettingsLink"); notes.Margin = new Thickness(14, 0, 0, 0);
        version.Children.Add(notes);
        Group(Row(Loc.S("settingswindow.current_version"),version),
            Row(Loc.S("settingswindow.license"),TextLine("Apache License 2.0",12,TextSecondary)),
            Row(Loc.S("settingswindow.homepage"),Link("GitHub ↗",Updates.GitHubUpdates.RepositoryUrl)),
            Row(Loc.S("settingswindow.issues_and_suggestions"),Link(Loc.S("settingswindow.send_feedback"),Updates.GitHubUpdates.RepositoryUrl+"/issues")),
            Row(Loc.S("settingswindow.documentation"),Link(Loc.S("settingswindow.view_documentation"),Updates.GitHubUpdates.RepositoryUrl+Loc.S("settingswindow.readme_path"))));
        DataStorage();
        SystemCleanupSection();
    }

    private void SystemCleanupSection()
    {
        SectionTitle(Loc.S("settingswindow.system_cleanup_traceless_removal"));
        var statusLine = TextLine("", 11.5, TextSecondary);
        statusLine.TextWrapping = TextWrapping.Wrap;
        statusLine.Margin = new Thickness(0, 4, 0, 0);

        string DescribeTraces(Native.CleanupStatus st)
        {
            var items = new List<string>();
            if (st.HasUserPath) items.Add(Loc.S("settingswindow.user_path"));
            if (st.HasStartup) items.Add(Loc.S("settingswindow.edgebar_startup"));
            if (st.HasSensorService) items.Add("EdgeBarSensors");
            if (st.HasFrameGroup) items.Add("Performance Log Users");
            return items.Count == 0
                ? Loc.S("settingswindow.no_system_traces_detected")
                : Loc.S("settingswindow.detected") + string.Join("、", items);
        }

        void RefreshStatus(string? overrideText = null, bool isError = false)
        {
            statusLine.Text = overrideText ?? DescribeTraces(Native.SystemCleanup.Inspect());
            statusLine.Foreground = UI.Brush(isError ? (_palette.Dark ? "#F0A6AA" : "#B12E3A") : TextSecondary);
        }
        RefreshStatus();

        Button? cleanBtn = null;
        cleanBtn = ActionButton(Loc.S("settingswindow.clean_traces"), async () =>
        {
            cleanBtn!.IsEnabled = false;
            RefreshStatus(Loc.S("settingswindow.cleaning_system_traces"));
            try
            {
                var report = await Native.SystemCleanup.CleanAsync(includeUserData: false);
                if (S.LaunchAtStartup && !Native.StartupRegistration.IsEnabled())
                    Change(s => s.LaunchAtStartup = false, PanelRefresh.None);
                string summary = report.Cleaned.Count > 0
                    ? Loc.S("settingswindow.cleaned") + string.Join("、", report.Cleaned)
                    : Loc.S("settingswindow.nothing_to_clean");
                if (report.Warnings.Count > 0) summary += "\n" + string.Join("\n", report.Warnings);
                RefreshStatus(summary + "\n" + DescribeTraces(Native.SystemCleanup.Inspect()), report.Warnings.Count > 0);
            }
            finally { cleanBtn.IsEnabled = true; }
        });
        cleanBtn.Style = (Style)FindResource("SettingsOutlineButton");

        Button? removeAllBtn = null;
        removeAllBtn = ActionButton(Loc.S("settingswindow.remove_all"), async () =>
        {
            string confirm = Loc.S("settingswindow.this_will_remove_all_edgebar_and");
            if (MessageBox.Show(this, confirm, Loc.S("settingswindow.confirm_traceless_removal"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            removeAllBtn!.IsEnabled = false;
            cleanBtn!.IsEnabled = false;
            RefreshStatus(Loc.S("settingswindow.removing_all_traces_and_data"));
            var report = await Native.SystemCleanup.CleanAsync(includeUserData: true);
            string done = Loc.S("settingswindow.system_traces_and_local_data_have");
            if (report.Warnings.Count > 0) done += "\n\n" + string.Join("\n", report.Warnings);
            MessageBox.Show(this, done, "EdgeBar", MessageBoxButton.OK,
                report.Warnings.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
            Native.SystemCleanup.ScheduleSelfDataDelete();
            _app.ExitApplication();
        });
        removeAllBtn.Style = (Style)FindResource("SettingsOutlineButton");

        var traceSub = TextLine(Loc.S("settingswindow.removes_path_startup_keys_banner_overrid"), 11.5, TextSecondary);
        traceSub.TextWrapping = TextWrapping.Wrap;
        var allSub = TextLine(Loc.S("settingswindow.removes_all_system_traces_local_data"), 11.5, TextSecondary);
        allSub.TextWrapping = TextWrapping.Wrap;

        var overview = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
        overview.Children.Add(statusLine);
        Group(overview,
            Row(Loc.S("settingswindow.clean_system_traces_keep_settings"), cleanBtn, traceSub),
            Row(Loc.S("settingswindow.traceless_removal_exit"), removeAllBtn, allSub));
    }

    private Button Link(string text, string url)
    {
        var link = ActionButton(text, () => UI.OpenUrl(url)); link.Style = (Style)FindResource("SettingsLink"); link.ToolTip = Uri.UnescapeDataString(url); return link;
    }

    private Panel? _target;
    private Panel Target => _target ?? _content;
    private StackPanel Collect(Action build)
    {
        var panel = new StackPanel(); var previous = _target; _target = panel;
        try { build(); } finally { _target = previous; }
        return panel;
    }

    private const double SectionTitleHeight = 20, SectionTitleOverhang = 12;
    private void SectionTitle(string title, FrameworkElement? action = null, Func<string>? help = null, string? accentColor = null)
    {
        var row = new Grid { Height = SectionTitleHeight, Margin = new Thickness(0, 0, 0, action is not null && Boxed(action) ? 13 : 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        static Border Overhanging(FrameworkElement child, HorizontalAlignment side) => new()
        {
            Child = child, HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -SectionTitleOverhang, 0, -SectionTitleOverhang)
        };
        string accent = accentColor ?? _palette.GroupColor(GroupKindForPage(_page));
        var label = TextLine(title, 12, accent, FontWeights.SemiBold); label.VerticalAlignment = VerticalAlignment.Center;
        FrameworkElement textOrHelp = help is null ? label : new HelpHeading(label, HelpIcon(title, help, 13)) { HorizontalAlignment = HorizontalAlignment.Left };
        var heading = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        heading.Children.Add(new Border
        {
            Width = 3,
            Height = 13,
            CornerRadius = new CornerRadius(1.5),
            Background = UI.Brush(accent),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0),
        });
        heading.Children.Add(textOrHelp);
        row.Children.Add(Overhanging(heading, HorizontalAlignment.Left));
        if (action is not null)
        {
            action.VerticalAlignment = VerticalAlignment.Center;
            var holder = Overhanging(action, HorizontalAlignment.Right);
            Grid.SetColumn(holder, 1); row.Children.Add(holder);
        }
        Target.Children.Add(row);
    }

    private bool Boxed(FrameworkElement action)
    {
        var outline = (Style)FindResource("SettingsOutlineButton");
        bool Outlined(Style? style) => style is not null && (style == outline || Outlined(style.BasedOn));
        return action switch
        {
            Button button => Outlined(button.Style),
            Border border => border.BorderThickness != default || border.Child is FrameworkElement child && Boxed(child),
            Panel panel => panel.Children.OfType<FrameworkElement>().Any(Boxed),
            _ => false
        };
    }

    private void Group(params FrameworkElement[] rows) => GroupInto(Target, rows);

    private void GroupShown(params FrameworkElement[] rows) => GroupInto(Target, rows, followVisibility: true);
    private void GroupInto(Panel host, FrameworkElement[] rows, bool followVisibility = false)
    {
        var panel = new StackPanel();
        foreach (var row in rows)
        {
            if (panel.Children.Count > 0)
            {
                var divider = new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) };
                if (followVisibility) divider.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = row });
                panel.Children.Add(divider);
            }
            panel.Children.Add(row);
        }
        host.Children.Add(new Border { Child = panel, Background = Brushes.Transparent, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0,1,0,0), Margin = new Thickness(0, 0, 0, 28) });
    }

    private UniformGrid MemoryModes()
    {
        var modes = new UniformGrid { Columns = 3, Width = 240 };
        foreach (var mode in new[] { MemoryMode.Saver, MemoryMode.Balanced, MemoryMode.Smooth })
        {
            string name = mode switch { MemoryMode.Saver => Loc.S("settingswindow.saver"), MemoryMode.Smooth => Loc.S("settingswindow.smooth"), _ => Loc.S("batterymodel.balanced") };
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = name, IsChecked = S.MemoryMode == mode, GroupName = "MemoryMode" };
            AutomationProperties.SetName(choice, name); choice.Checked += (_, _) => Change(s => s.MemoryMode = mode); modes.Children.Add(choice);
        }
        return modes;
    }

    private Grid Row(string title, FrameworkElement control, TextBlock? subtitle = null, Func<string>? help = null)
    {
        var row = new Grid { MinHeight = 44, Margin = new Thickness(0) };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, subtitle is null ? 0 : 10, 12, subtitle is null ? 0 : 10) };
        labels.Children.Add(SettingLabel(title, help));
        if (subtitle is not null) labels.Children.Add(subtitle);
        row.Children.Add(labels);
        control.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(control, 1); row.Children.Add(control);
        return row;
    }

    private FrameworkElement Toggle(string title, bool value, Action<bool> changed, bool enabled = true, string? help = null, bool keepPreview = false)
    {
        var toggle = new CheckBox { Content = TextLine(title, 13, TextPrimary, FontWeights.SemiBold), Style = (Style)FindResource("SettingsToggle"), IsChecked = value, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center };
        if (keepPreview) KeepPreview(toggle);
        AutomationProperties.SetName(toggle, title); toggle.Checked += (_, _) => changed(true); toggle.Unchecked += (_, _) => changed(false);
        if (help is not null)
        {
            toggle.Content = null; toggle.Padding = new Thickness(0);
            return Row(title, toggle, help: () => help);
        }
        return new Border { Child = toggle, Padding = new Thickness(0), Height = 44 };
    }

    private Grid SliderRow(string title, double value, double min, double max, double tick, string unit, Action<double> changed, string? help = null)
        => SliderRow(title, value, min, max, tick, unit, changed, help, null);

    private Grid StepsRow(string title, double value, double[] steps, string unit, Action<double> changed, string? help = null)
        => SliderRow(title, value, steps[0], steps[^1], 1, unit, changed, help, steps);

    private Grid SliderRow(string title, double value, double min, double max, double tick, string unit, Action<double> changed, string? help, double[]? steps)
    {
        var row=new Grid { Height=44 };
        row.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(174)});row.ColumnDefinitions.Add(new ColumnDefinition());row.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
        row.Children.Add(SettingLabel(title, help is null ? null : () => help));
        var controls=NumericControls(title,value,min,max,tick,unit,changed,steps);controls.Slider.Margin=new Thickness(0,0,18,0);Grid.SetColumn(controls.Slider,1);row.Children.Add(controls.Slider);Grid.SetColumn(controls.Number,2);controls.Number.VerticalAlignment=VerticalAlignment.Center;row.Children.Add(controls.Number);
        return row;
    }

    private FrameworkElement MouseWheelRow()
    {
        var title = Loc.S("settingswindow.mouse_wheel");
        var options = new UniformGrid { Columns = 3, Width = 324 };
        foreach (var (action, label) in new[] { (MouseWheelAction.None, Loc.S("settingswindow.nothing")),
            (MouseWheelAction.Pages, Loc.S("settingshotkeys.switch_pages")), (MouseWheelAction.Volume, Loc.S("settingswindow.volume")) })
        {
            var option = new RadioButton { Content = label, Style = (Style)FindResource("SettingsSegment"), GroupName = "MouseWheel", IsChecked = S.MouseWheel == action };
            AutomationProperties.SetName(option, title + " · " + label); option.Checked += (_, _) => Change(s => s.MouseWheel = action); options.Children.Add(option);
        }
        return Row(title, SegmentBorder(options), help: () => Loc.S("settingswindow.works_only_when_the_wheel_is"));
    }

    private FrameworkElement ExpandWayRow(Action<bool> chosen)
    {
        var title = Loc.S("settingswindow.expand_on");
        var options = new UniformGrid { Columns = 2, Width = 216 };
        foreach (var (click, label) in new[] { (false, Loc.S("settingswindow.hover")), (true, Loc.S("settingswindow.click")) })
        {
            var option = new RadioButton { Content = label, Style = (Style)FindResource("SettingsSegment"), GroupName = "ExpandWay", IsChecked = S.ClickToExpand == click };
            AutomationProperties.SetName(option, title + " · " + label);
            option.Checked += (_, _) => { Change(s => s.ClickToExpand = click); chosen(click); };
            options.Children.Add(option);
        }
        return Row(title, SegmentBorder(options));
    }

    private FrameworkElement ExpandPlaceRow()
    {
        var title = Loc.S("settingswindow.expand_at");
        var options = new UniformGrid { Columns = 2, Width = 216 };
        foreach (var (atPointer, label) in new[] { (false, Loc.S("settingswindow.middle")), (true, Loc.S("settingswindow.pointer")) })
        {
            var option = new RadioButton { Content = label, Style = (Style)FindResource("SettingsSegment"), GroupName = "ExpandPlace", IsChecked = S.ExpandAtPointer == atPointer };
            AutomationProperties.SetName(option, title + " · " + label); option.Checked += (_, _) => Change(s => s.ExpandAtPointer = atPointer); options.Children.Add(option);
        }
        return Row(title, SegmentBorder(options), help: () => Loc.S("settingswindow.where_the_panel_opens_when_hovered"));
    }

    private FrameworkElement BehaviorRow(string title, WindowBehavior selected, Action<WindowBehavior> changed, string? help = null)
    {
        var options = new UniformGrid { Columns = 4, Width = Loc.IsEnglish ? 408 : 376 };
        foreach (var behavior in new[] { WindowBehavior.Normal, WindowBehavior.PassThrough, WindowBehavior.Line, WindowBehavior.Hide })
        {
            var option = new RadioButton { Content = BehaviorName(behavior), Style = (Style)FindResource("SettingsSegment"), GroupName = "Behavior" + title, IsChecked = selected == behavior };
            AutomationProperties.SetName(option, title + " · " + BehaviorName(behavior)); option.Checked += (_, _) => changed(behavior); options.Children.Add(option);
        }
        return help is null ? Row(title, SegmentBorder(options)) : Row(title, SegmentBorder(options), help: () => help);
    }

    private void MailInput(Control input)
    {
        input.FontSize = 12.5; input.VerticalAlignment = VerticalAlignment.Center; input.VerticalContentAlignment = VerticalAlignment.Center;
        input.Padding = new Thickness(0); input.BorderThickness = new Thickness(0); input.Background = Brushes.Transparent;
        input.Foreground = UI.Brush(TextPrimary); input.FontFamily = SettingsFont(UiFontRole.Panel);
        if (input is TextBox box) { box.CaretBrush = UI.Brush(_palette.Accent); box.Style = (Style)FindResource("SettingsNumber"); box.TextAlignment = TextAlignment.Left; }
        if (input is PasswordBox password) password.CaretBrush = UI.Brush(_palette.Accent);
    }

    private Border MailInputFrame(UIElement content)
    {
        var frame = new Border { Child = content, Height = 34, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 0, 10, 0),
            Background = UI.Brush(_palette.Input), BorderBrush = UI.Brush(_palette.InputBorder), BorderThickness = new Thickness(1) };
        FieldFocus(frame, content, () => UI.Brush(_palette.InputBorder));
        return frame;
    }

    private TextBlock MailPlaceholder(string text)
    {
        var words = TextLine(text, 12.5, TextTertiary);
        words.IsHitTestVisible = false; words.VerticalAlignment = VerticalAlignment.Center; words.TextTrimming = TextTrimming.CharacterEllipsis;
        return words;
    }
}
