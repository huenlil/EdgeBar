using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Core.Notices;
using EdgeBar.Native;

namespace EdgeBar;

public partial class MainWindow : Window
{
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new TitledWindowPeer(this);
    private readonly App _app;
    private readonly PromptTimer _hover, _leave, _pointerTrack, _pageSwitchHold;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(60) };
    private readonly DispatcherTimer _clock = new();
    private readonly DispatcherTimer _seconds = new();
    private bool _cursorInCompact, _trackPointer;
    private bool _dragHold;
    private const double TrackNear = 40, ApproachSpeed = 10;
    private const double HoverFrameTrack = 16;
    private double TrackFar => _app.MemoryPlan.PointerFarMilliseconds;
    private readonly WindowsHost _host;
    private IntPtr _hwnd;
    internal IntPtr Handle => _hwnd != IntPtr.Zero ? _hwnd : (_hwnd = new WindowInteropHelper(this).Handle);
    private readonly MainWindow? _lead;
    private bool _retiring;
    internal DisplayInfo? Display { get; set; }
    internal string DisplayLabel(IReadOnlyList<DisplayInfo> all) => Display is { } display && all.FirstOrDefault(d => d.Id == display.Id) is { } shown ? Native.Displays.Label(shown, all) : "";
    private IntPtr MonitorHandle => Display is { } display && WindowsHost.MonitorScreen(display.Handle) is not null ? display.Handle : WindowsHost.PrimaryMonitor();
    private readonly SolidColorBrush _surface = new(Colors.Black);
    internal CollapsedShape Collapsed { get; private set; } = CollapsedGeometry.Resolve(new AppSettings(), CompactStyle.Notch, FallbackMonitor, FallbackWork);
    private static readonly DipRect FallbackMonitor = new(0, 0, 1920, 1080), FallbackWork = new(0, 0, 1920, 1032);
    internal DipRect MonitorBoundsDip { get; private set; } = FallbackMonitor;
    internal DipRect WorkDip { get; private set; } = FallbackWork;
    private double _pixelsPerDip = 1;
    private double _windowOffset;
    private double _fullFrameWidth, _fullFrameHeight;
    private bool _windowCompact;
    private int _themeGeneration = -1;
    private double _themeDpi;
    private VirtualDesktopPresence? _virtualDesktops;
    private EscapeDismissal? _escapeDismissal;
    private bool _queuedCompletionOnly = true;
    private bool _expanded, _refreshing, _syncAsked, _preview, _refreshRequested, _pointerInside;
    private bool _compactWeatherDirty;
    private bool _previewExpanded;
    private Rect? _popupReturnArea;
    private int _days = 1;
    private bool _details;
    private PageHandover _handover = null!;
    private int _applicationPage;
    private readonly Dictionary<Guid, int> _quotaPages = new();
    private DateTimeOffset? _updatedAt;
    private ScreenContext _context;
    private readonly QuotaLevels _levels = new();
    private int _round;
    internal Guid? Profile { get; set; }
    private AppSettings Settings => _app.SettingsFor(Profile);
    private PanelLook? _ownLook;
    internal PanelLook Look => _ownLook ?? PanelTheme.Main;
    internal bool UseLook(bool reload = false, bool systemChanged = false)
    {
        if (Profile is null)
        {
            if (_ownLook is null) return false;
            _ownLook.Changing -= BeginThemeFade; _ownLook = null;
            PanelLook.Unpublish(Resources); ClearValue(PanelLook.LookProperty);
            return true;
        }
        bool created = _ownLook is null;
        if (_ownLook is null) { _ownLook = new PanelLook(Resources); _ownLook.Changing += BeginThemeFade; PanelLook.Set(this, _ownLook); }
        return _ownLook.Use(Settings, reload, systemChanged) || created;
    }
    internal AppSettings PanelSettings => Settings;
    private bool Animates => Soft.For(Settings);
    private bool TextScrolls => Soft.Scrolls(Settings);
    public bool IsExpanded => _expanded;
    internal System.Windows.Media.Visual ExpandedHost => ExpandedContent;
    public bool IsSuppressed => !_preview && (Settings.Behavior(_context, _host.App.Name, _host.App.Path, _host.BackgroundKind) == WindowBehavior.Hide || HiddenByUser);
    private bool KeepsAbove => Settings.AlwaysOnTop
        || !_preview && Settings.Behavior(_context, _host.App.Name, _host.App.Path, _host.BackgroundKind) == WindowBehavior.Line;
    public IReadOnlyList<ProviderSnapshot> Snapshots { get; private set; } = [];
    private bool _firstReadEnded;
    internal void FirstReadEnded() { if (_firstReadEnded) return; _firstReadEnded = true; _usageBuilt = null; }

    public MainWindow(App app, MainWindow? lead = null)
    {
        _app = app; _lead = lead;
        _host = new WindowsHost(() => MonitorHandle, () => Handle, IslandStrip,
            () => Settings.ForceTopmost, () => Settings.BackgroundWindows, () => KeepsAbove, OccupiedArea,
            () => Settings.WindowCapture && _expanded && !_preview && InsideOpenPanel(WindowsHost.Cursor()))
        { HoldContext = () => _moveArmed || Lifting };
        UpdateCollapsedGeometry();
        _hover = new(Dispatcher, () =>
        {
            _hover!.Stop();
            if (IsSuppressed || !_pointerInside) return;
            OpenAtPointer();
        });
        _leave = new(Dispatcher, () => CheckPointerExit(WindowsHost.Cursor()));
        _pointerTrack = new(Dispatcher, TrackPointer) { Interval = TimeSpan.FromMilliseconds(TrackNear) };
        _pageSwitchHold = new(Dispatcher, () =>
        {
            _pageSwitchHold!.Stop();
            if (_expanded && !_preview) PointerChanged(_pointerInside);
        }) { Interval = TimeSpan.FromSeconds(1) };
        InitializeComponent();
        Compact.SetValue(SuppressToolTipsProperty, true);
        CompactRings.IsVisibleChanged += (_, _) => UpdateWeatherDemand();
        Closed += (_, _) => { _liveWeather?.Release(CompactWeatherChanged); _liveWeather = null; ReleaseWeatherView(); };
        MenuDismissal.Attach(this);
        HoverZone.Opacity = 0;
        _taskbarMirror = new TaskbarMirror(IslandStrip, IslandReach,
            () => IsVisible && KeepsAbove && !IsSuppressed && !_hiding && _moveOverlay is null && HoverZone.Opacity > 0,
            _host.CheckOrder, () => Handle, _host.TopmostCover, MirrorHit, MirrorPointer);
        _host.CanMirror = () => _taskbarMirror.Available;
        _host.OrderChecked += _taskbarMirror.Check;
        _host.ForegroundSwitched += _taskbarMirror.Follow;
        _host.ForegroundSwitched += () => _glassController?.RefreshSoon();
        LayoutUpdated += (_, _) => _taskbarMirror.Track();
        _handover = new PageHandover(LeavingContent);
        InitializeMusic();
        InitializeMonitor();
        InitializeShelf();
        InitializeDropHelper();
        InitializeDevices();
        InitializeAgenda();
        InitializeAgendaStrip();
        InitializeDock();
        InitializeResize();
        InitializeIconHide();
        InitializeScale();
        InitializeShadow();
        InitializeThemeFade();
        InitializeMotion();
        Island.Background = _surface;
        _refresh.Tick += async (_, _) => await RefreshAutomaticallyAsync();
        _clock.Tick += (_, _) => { UpdateClock(); ScheduleClock(); if (_expanded) RenderUsage(); else if (OffPeakChanged() || CompactResetsChanged()) RenderCompact(); if (_lead is null) _app.CheckUpdatesIfDue(); };
        _seconds.Tick += (_, _) => { if (_compactClock is not null) _compactClock.Time = DateTime.Now; _seconds.Interval = SecondDelay(DateTime.Now); };
        _host.ContextChanged += context =>
        {
            PlannerTrace.Note($"screen context {_context} -> {context} ({_host.App.Name})");
            _context = context;
            bool close = !_preview && _detailPopup is null && _popupReturnArea is null && MediaSourceButton.ContextMenu?.IsOpen != true && !ToolbarMenuOpen && !ShelfHolds && !DockHolds && _draggingAudioAppKey is null;
            ApplySettings(true);
            if (close && _expanded) SetExpanded(false);
        };
        _host.AppChanged += previous =>
        {
            var context = _host.Current;
            if (context == ScreenContext.Desktop) return;
            var before = Settings.Behavior(context, previous.Name, previous.Path, previous.Kind);
            var after = Settings.Behavior(context, _host.App.Name, _host.App.Path, _host.BackgroundKind);
            PlannerTrace.Note($"app {previous.Name} -> {_host.App.Name}, rule {before} -> {after}");
            if (before == after) return;
            _context = context;
            ApplySettings(!_expanded);
        };
        Deactivated += (_, _) => ReleaseKeyboard(giveBack: false);
        Closed += (_, _) => WatchOutsidePress(false);
        SourceInitialized += (_, _) => { _hwnd = new WindowInteropHelper(this).Handle; WindowsHost.ConfigureOverlay(this, Settings.WindowCapture); SyncGlassSurface(); _escapeDismissal = new EscapeDismissal(this, () => { PlannerTrace.Note("Esc"); if (_moveArmed) CancelMove(); else if (!ShelfEscape() && !AgendaEscape() && !NoticeSearchEscape()) SetExpanded(false, keyboard: true); }); };
        Loaded += async (_, _) =>
        {
            _app.Step(() => _virtualDesktops ??= new VirtualDesktopPresence(this));
            _context = _host.DetectNow();
            if (_lead is { } lead) _app.Step(() => { Snapshots = lead.Snapshots; _updatedAt = lead._updatedAt; UpdateNotice(); });
            _app.Step(ApplySettings);
            _app.Step(Boot);
            _trackPointer = true; UpdatePointerTracking();
            SubscribeNotices();
            ScheduleClock(); _clock.Start(); StartMusic();
            if (_lead is null)
            {
                _app.AssignDisplays();
                RestoreLastSeen();
                if (AutomaticSyncEnabled && _app.RestoredUsage.Count > 0)
                {
                    try { await Task.Delay(TimeSpan.FromSeconds(3), _app.Lifetime.Token); }
                    catch (OperationCanceledException) { return; }
                }
                if (!_app.Exiting && _round == 0) await RefreshAutomaticallyAsync();
            }
        };
        Closing += (_, e) => { if (!_app.Exiting && !_retiring) { e.Cancel = true; SetExpanded(false); } };
        Closed += (_, _) => { CancelMove(); _escapeDismissal?.Dispose(); _virtualDesktops?.Dispose(); _host.Dispose(); _taskbarMirror.Dispose(); _glassController?.Dispose(); _hover.Stop(); _leave.Stop(); _pointerTrack.Stop(); _pageSwitchHold.Stop(); _clock.Stop(); _seconds.Stop(); _refresh.Stop(); _clipSettle?.Stop(); };
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) { WindowState = WindowState.Normal; SetExpanded(false); } };
        MouseWheel += PanelWheel;
        PreviewMouseLeftButtonDown += (_, e) => HandlePreviewLeftButtonDown(e);
        AttachMusicGestures();
        AttachIconSettingsRightClick();
        MouseRightButtonUp += (_, e) =>
        {
            if (_moveArmed) { CancelMove(); e.Handled = true; return; }
            if (!_expanded)
            {
                if (!Island.IsMouseOver) return;
                if (IsIconHidden) { _app.OpenSettingsPage(1); e.Handled = true; return; }
                var part = HoverPartAt(e.GetPosition(Stage).X)?.Part;
                if (part?.Page is { } targetPage) OpenSettingsForPage(targetPage);
                else _app.OpenSettingsPage(1);
                e.Handled = true;
                return;
            }
            if (OfferTextMenu(e) || !Settings.RightClickSettings) return;
            OpenSettingsForPage(CurrentPage);
            e.Handled = true;
        };
        PreviewKeyDown += (_, e) => { if (HandleDockKeyDown(e)) return; if (e.Key == Key.Escape) { SetExpanded(false, keyboard: true); e.Handled = true; } };
        DpiChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, this) || e.OldDpi.DpiScaleX == e.NewDpi.DpiScaleX) return;
            _compactWanted = double.NaN;
            Dispatcher.BeginInvoke(ApplySettings);
        };
        SourceInitialized += (_, _) => HwndSource.FromHwnd(Handle)?.AddHook((IntPtr _, int message, IntPtr wParam, IntPtr _, ref bool handled) =>
        {
            const int DisplayChange = 0x007E, SettingChange = 0x001A, SetWorkArea = 0x002F, SetDesktopWallpaper = 0x0014, Wheel = 0x020A, SideWheel = 0x020E;
            if (message == DisplayChange) { _glassController?.InvalidateWallpaper(); _app.DisplaysChanged(); }
            else if (message == SettingChange && wParam == SetWorkArea) _app.DisplaysChanged();
            else if (message == SettingChange && wParam == SetDesktopWallpaper) _glassController?.InvalidateWallpaper();
            else if (message == Wheel) VerticalWheel();
            else if (message == SideWheel) handled = HorizontalWheel(unchecked((short)((long)wParam >> 16)));
            return IntPtr.Zero;
        });
        Closed += (_, _) => DisposeMusic();
        Closed += (_, _) => CloseNotices();
    }

    private readonly TaskbarMirror _taskbarMirror;
    private Rect? IslandStrip()
    {
        if (!IsVisible || PresentationSource.FromVisual(this) is null || PresentationSource.FromVisual(Island) is null) return null;
        if (!(Island.ActualWidth > 0) || !(Island.ActualHeight > 0)) return null;
        return new Rect(Island.PointToScreen(new Point(0, 0)), Island.PointToScreen(new Point(Island.ActualWidth, Island.ActualHeight)));
    }
    private Rect? _ownArea;
    private Rect? OccupiedArea()
    {
        if (Settings.Occupied == WindowBehavior.Normal) return null;
        if (Collapsed.Style == Settings.Style && !IslandFromLine && !IsIconHidden && _pixelsPerDip > 0 && Collapsed.Surface.Width > 0 && Collapsed.Surface.Height > 0)
        {
            var r = _frame.ToScreen(Collapsed.Surface);
            _ownArea = new Rect((MonitorBoundsDip.X + r.X) * _pixelsPerDip, (MonitorBoundsDip.Y + r.Y) * _pixelsPerDip,
                r.Width * _pixelsPerDip, r.Height * _pixelsPerDip);
        }
        return _ownArea;
    }
    private Rect? IslandReach(Rect strip)
    {
        double room = 24 * (_pixelsPerDip > 0 ? _pixelsPerDip : 1);
        var cursor = WindowsHost.Cursor();
        bool wide = Resizing || OnGrip(cursor) || _moveArmed && Rect.Inflate(strip, 2 * room, 2 * room).Contains(cursor);
        return wide ? Rect.Inflate(strip, room, room) : strip;
    }

    private UIElement? MirrorRoot(IntPtr window)
    {
        if (window == Handle) return PresentationSource.FromVisual(Stage) is null ? null : Stage;
        return HwndSource.FromHwnd(window)?.RootVisual as UIElement;
    }
    private bool MirrorHit(IntPtr window, Point screen) => MirrorRoot(window) is { } root && root.InputHitTest(root.PointFromScreen(screen)) is not null;

#if ENABLE_CLIPBOARD
    private void VerticalWheel() { _swipe.Vertical(DateTimeOffset.UtcNow); _shelfSwipe.Vertical(DateTimeOffset.UtcNow); }
#else
    private void VerticalWheel() { _swipe.Vertical(DateTimeOffset.UtcNow); }
#endif
    private bool HorizontalWheel(int delta) => PageRowSideWheel(delta) || MusicWheelSwipe(delta) || ShelfSideWheel(delta);

    private ButtonBase? _mirrorPressed;
    private bool MirrorPointer(IntPtr window, uint message, Point screen, int delta)
    {
        if (MirrorRoot(window) is not { } root) return false;
        var target = Mouse.Captured as UIElement is { } held && PresentationSource.FromVisual(held) == PresentationSource.FromVisual(root) ? held
            : root.InputHitTest(root.PointFromScreen(screen)) as UIElement;
        if (target is null) return false;
        int time = Environment.TickCount;
        bool own = window == Handle;
        if (message is 0x020E) return own && HorizontalWheel(delta);
        if (message is 0x020A)
        {
            if (own) VerticalWheel();
            var preview = new MouseWheelEventArgs(Mouse.PrimaryDevice, time, delta) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
            target.RaiseEvent(preview);
            target.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, time, delta) { RoutedEvent = Mouse.MouseWheelEvent, Handled = preview.Handled });
            return true;
        }
        bool press = message is 0x0201 or 0x0204 or 0x0207;
        if (!press && message is not (0x0202 or 0x0205 or 0x0208)) return false;
        var button = message is 0x0201 or 0x0202 ? MouseButton.Left : message is 0x0204 or 0x0205 ? MouseButton.Right : MouseButton.Middle;
        ButtonBase? owner = null;
        for (DependencyObject? at = target; at is not null && !ReferenceEquals(at, root); at = VisualTreeHelper.GetParent(at))
            if (at is ButtonBase found) { owner = found; break; }
        if (press && button == MouseButton.Left) _mirrorPressed = owner;
        bool pressed = owner?.IsPressed == true;
        var first = new MouseButtonEventArgs(Mouse.PrimaryDevice, time, button) { RoutedEvent = press ? Mouse.PreviewMouseDownEvent : Mouse.PreviewMouseUpEvent };
        target.RaiseEvent(first);
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, time, button) { RoutedEvent = press ? Mouse.MouseDownEvent : Mouse.MouseUpEvent, Handled = first.Handled });
        if (press && button == MouseButton.Left && first.Handled) _mirrorPressed = null;
        if (!press && button == MouseButton.Left)
        {
            if (!first.Handled && owner is not null && ReferenceEquals(owner, _mirrorPressed) && !pressed && owner.IsEnabled && UIElementAutomationPeer.CreatePeerForElement(owner) is { } peer)
            {
                if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke) invoke.Invoke();
                else if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle) toggle.Toggle();
            }
            _mirrorPressed = null;
        }
        return true;
    }

    internal void Retire() { _retiring = true; SetExpanded(false, true); Close(); }
    private void ScheduleClock() => _clock.Interval = ClockDelay(DateTime.Now);
    private string _offPeakState = "";
    private bool OffPeakChanged()
    {
        var now = DateTime.Now;
        string state = string.Concat(Settings.EnabledApps.Select(app => app.IsOffPeak(now) ? '1' : '0'));
        if (state == _offPeakState) return false;
        _offPeakState = state;
        return true;
    }
    internal static TimeSpan ClockDelay(DateTime now) => TimeSpan.FromMilliseconds(60_000 - now.Second * 1000 - now.Millisecond + 50);
    private static TimeSpan SecondDelay(DateTime now) => TimeSpan.FromMilliseconds(1000 - now.Millisecond + 20);
    private void ApplySecondClock()
    {
        bool run = !_expanded && !IsIconHidden && Settings.ClockSeconds && Settings.ShowsClock(EffectiveStyle) && SurfaceOnScreen;
        if (run && !_seconds.IsEnabled)
        {
            var now = DateTime.Now;
            if (_compactClock is not null) _compactClock.Time = now;
            _seconds.Interval = SecondDelay(now); _seconds.Start();
        }
        else if (!run && _seconds.IsEnabled) _seconds.Stop();
    }
    private bool SurfaceOnScreen => HoverZone.IsVisible && !DisplayPower.Unseen && !IsSuppressed;
    private void UpdatePointerTracking()
    {
#if ENABLE_CLIPBOARD
        bool passIdle = ClickThrough && !_expanded && _app.DropHelper is null && !_moveArmed;
#else
        bool passIdle = ClickThrough && !_expanded && !_moveArmed;
#endif
        bool run = _trackPointer && !IsSuppressed && !DisplayPower.Unseen && !passIdle && !(_preview && _previewExpanded);
        if (run && !_pointerTrack.IsEnabled) { _pointerTrack.Interval = TimeSpan.FromMilliseconds(TrackNear); _pointerTrack.Start(); }
        else if (!run && _pointerTrack.IsEnabled) { _pointerTrack.Stop(); _nearRow = false; HideHoverFrame(); _noticeWindow?.TrackHoverGap(null); }
    }
    internal void OnDisplayPowerChanged()
    {
        UpdatePointerTracking();
        _glassController?.OnDisplayPowerChanged();
        if (_lead is null)
        {
            if (DisplayPower.Unseen) _refresh.Stop();
            else ApplySyncSchedule();
        }
    }
    private void UpdateClock()
    {
        var now = DateTime.Now;
        ClockLabel.Text = now.ToString("HH:mm");
        if (_compactClock is not null) _compactClock.Time = now;
    }
    internal void RefreshPageSettings(PanelRefresh refresh)
    {
        if (refresh == PanelRefresh.MusicPage)
        {
            _musicRenderKey = "";
            UpdateLyrics();
            if (IsMusicPage && _expanded) RenderMusic();
            else _musicStale = true;
        }
        else if (refresh == PanelRefresh.InstrumentalTitle)
        {
            if (CompactLyrics && _lyrics.Instrumental) RenderCompact();
        }
        else if (refresh == PanelRefresh.Notices)
        {
            NoticesLayoutChanged();
        }
        else if (refresh == PanelRefresh.AgentStrip)
        {
            if (AgentStripKey(AgentStripContent()) != _agentStripShown) RenderCompact();
        }
#if ENABLE_CLIPBOARD
        else if (refresh == PanelRefresh.Clipboard)
        {
            if (IsShelfPage && _expanded && !_preview) RenderShelf();
            else _shelfStale = true;
        }
#endif
    }

    public void ApplySettings() => ApplySettings(false);
    internal void ApplySettingsKeepingRow() => ApplySettings(false, keepRow: true);
    internal WindowBehavior RuleAnswer => Settings.Behavior(_context, _host.App.Name, _host.App.Path, _host.BackgroundKind);
    internal void RulesChanged(WindowBehavior before)
    {
        if (_preview || RuleAnswer == before) return;
        ApplySettings(!_expanded);
    }
    private void ApplySettings(bool animatePage, bool pageOnly = false, bool keepRow = false)
    {
        if (_poweringOff) return;
        _context = _host.DetectNow();
        KeepPeekCurrent();
        if (ClearBeforeMoving(animatePage)) return;
        bool wasVisible = IsVisible;
        var shapeBefore = Collapsed; double dipBefore = _pixelsPerDip;
        if (!pageOnly) ApplyLanguage();
        ApplyTheme();
        _fx?.Check();
        ApplySurface();
        SyncGlassSurface();
        if (!pageOnly)
        {
            WindowsHost.SetCapturable(this, Settings.WindowCapture || PanelKeys.Holding);
            if (_noticeWindow is not null) WindowsHost.SetCapturable(_noticeWindow, Settings.WindowCapture);
            ApplySyncSchedule();
            ApplyMusicSettings();
        }
        TraceSettings();
        if (Topmost != KeepsAbove) { Topmost = KeepsAbove; if (!Topmost && !_expanded) _host.Front(false); }
        ApplySecondClock();
        ApplyScale();
        var (bounds, work, scale) = WindowsHost.MonitorScreen(MonitorHandle) ?? WindowsHost.PrimaryScreen();
        UpdateCollapsedGeometry(bounds, work, scale);
        bool newEdge = ApplyFrame();
        if (newEdge) Collapsed = CollapsedNow();
        NoteCollapsedWidth(shapeBefore, dipBefore);
        double Fit(double width) => Math.Max(240, Math.Min(width, (work.Width / scale - 24) / _scale));
        _pageWidth = Fit(PanelPages.Size(Settings, CurrentPage).Width);
        var largest = PanelPages.Largest(Settings);
        _widestPage = Fit(largest.Width);
        largest = (Math.Max(largest.Width, PageMaxWidth), Math.Max(largest.Height, PanelPages.MaxHeight));
        double widestSurface = Enum.GetValues<CompactStyle>().Max(style => CollapsedGeometry.WidthRange(style, MonitorBoundsDip, WorkDip, _scale).Max);
        var hostPanel = PanelFor(largest.Height);
        double panelTop = hostPanel.Top;
        double hostAlong = _frame.Across ? largest.Height * _scale + hostPanel.HeaderExtra : Fit(largest.Width) * _scale;
        double hostDepth = _frame.Across ? Fit(largest.Width) * _scale : largest.Height * _scale + (panelTop > 0 ? 0 : hostPanel.HeaderExtra);
        _fullFrameWidth = Math.Min(MonitorBoundsDip.Width, Math.Max(Math.Max(hostAlong, widestSurface), Collapsed.Surface.Width) + 2 * ResizeGrips.Room);
        double panelSpace = panelTop > 0 ? panelTop + hostPanel.HeaderExtra + hostDepth + 12 : Math.Min(hostDepth + 16, WorkDip.Bottom - 16);
        _fullFrameHeight = Math.Max(1, Math.Min(MonitorBoundsDip.Height, Math.Max(Math.Max(140, panelSpace), Collapsed.Surface.Bottom + 24)));
        if (pageOnly && !newEdge && _windowCompact && !_expanded && !_preview && !Resizing && !_moveArmed) EnsureCompactWindowFits();
        else
        {
            _windowCompact = false;
            FrameWidth = _fullFrameWidth;
            FrameHeight = _fullFrameHeight;
        }
        Place(bounds, scale);
        UpdateClock();
        if (!keepRow && (!pageOnly || newEdge)) RenderCompact();
        UpdateLineDot();
        if (Opacity < 1) { BeginAnimation(OpacityProperty, null); Opacity = 1; }
        if (IsSuppressed)
        {
            _hover.Stop(); _leave.Stop(); _pointerInside = false;
            _app.Notices?.PanelHidden(this);
            _noticeWindow?.Vanish();
            ++_boot; _bootWaiting = false; _bootEnds = 0; _bootDot = false;
            ResetDotPose();
            SetExpanded(false, true); HideBlank();
            _edgeCleared = false;
        }
        else
        {
            bool appearing = !IsVisible || _hiding;
            _hiding = false;
            if (!IsVisible) Show();
            if (appearing) SetImmediate(HoverZone, OpacityProperty, 1d);
            SetExpanded(_expanded, !animatePage || !wasVisible || newEdge);
            bool cleared = _edgeCleared;
            _edgeCleared = false;
            if ((newEdge || cleared) && wasVisible && !appearing) FadeInOnNewEdge(cleared);
        }
        UpdatePointerTracking();
        RenderUsage();
        NoticesLayoutChanged();
        CheckMoveOvertaken();
        ReportMoveShape();
    }
    private bool _hiding;
    private void HideBlank()
    {
        if (!IsVisible || _hiding) return;
        _hiding = true;
        SetImmediate(HoverZone, OpacityProperty, 0d);
        WaitBlankFrames(() => _hiding, () => { _hiding = false; Hide(); });
    }
    private void WaitBlankFrames(Func<bool> active, Action done, Action? aborted = null)
    {
        int frames = 0;
        void Rendered(object? sender, EventArgs e)
        {
            if (!active() || PresentationSource.FromVisual(this) is null)
            {
                CompositionTarget.Rendering -= Rendered;
                aborted?.Invoke();
                return;
            }
            if (++frames < 3) return;
            CompositionTarget.Rendering -= Rendered;
            done();
        }
        CompositionTarget.Rendering += Rendered;
    }
    private void Place(Rect bounds, double scale)
    {
        double centre = Collapsed.Surface.X + Collapsed.Surface.Width / 2;
        double full = _fullFrameWidth > 0 ? _fullFrameWidth : FrameWidth;
        _windowOffset = Math.Clamp(centre - full / 2, 0, Math.Max(0, MonitorBoundsDip.Width - full));
        var place = _frame.ToScreen(new DipRect(_windowOffset, 0, FrameWidth, FrameHeight));
        _shift = WantedShift(out _);
        if (PresentationSource.FromVisual(this) is not null && VisualTreeHelper.GetDpi(this).DpiScaleX is var old && old != scale)
            WindowsHost.MoveTo(this, (int)Math.Round(bounds.Left + place.X * scale + WindowShift.X), (int)Math.Round(bounds.Top + place.Y * scale + WindowShift.Y));
        double current = PresentationSource.FromVisual(this) is null ? scale : VisualTreeHelper.GetDpi(this).DpiScaleX;
        var unshifted = (bounds.Left / current + place.X, bounds.Top / current + place.Y, current);
        _unshifted = unshifted;
        MoveToShift(unshifted);
    }
    private void UpdateCollapsedGeometry()
    {
        var (bounds, work, scale) = WindowsHost.MonitorScreen(MonitorHandle) ?? WindowsHost.PrimaryScreen();
        UpdateCollapsedGeometry(bounds, work, scale);
    }
    private void UpdateCollapsedGeometry(Rect bounds, Rect work, double scale)
    {
        if (!(scale > 0) || !double.IsFinite(scale)) scale = 1;
        _pixelsPerDip = scale;
        var screenWork = new DipRect((work.Left - bounds.Left) / scale, (work.Top - bounds.Top) / scale, work.Width / scale, work.Height / scale);
        _screenMonitor = new DipRect(0, 0, bounds.Width / scale, bounds.Height / scale); _screenWork = screenWork;
        _monitorOriginPx = new Point(bounds.Left, bounds.Top);
        var (edge, overTaskbar) = Dock(EffectiveStyle);
        _frame = EdgeFrame.For(edge, bounds.Width / scale, bounds.Height / scale, screenWork, overTaskbar);
        _framedDock = (edge, overTaskbar);
        var frame = _frame.Monitor;
        MonitorBoundsDip = new DipRect(bounds.Left / scale, bounds.Top / scale, frame.Width, frame.Height);
        WorkDip = _frame.FromScreen(screenWork);
        Collapsed = CollapsedNow();
    }
    private CollapsedShape ShapeFor(CompactStyle style)
    {
        if (IsIconHidden)
        {
            if (style == CompactStyle.Capsule && _frame.Edge != ScreenEdge.Top)
            {
                var onScreen = CollapsedGeometry.Icon(Settings, style, _screenMonitor, _screenWork, _scale);
                return onScreen with { Surface = _frame.FromScreen(onScreen.Surface) };
            }
            return CollapsedGeometry.Icon(Settings, style, MonitorBoundsDip, WorkDip, _scale, style == CompactStyle.Line && Dock(style).OverTaskbar);
        }
        var asks = ShapeAsks;
        double? wanted = Settings.CompactAutoWidth(style) && !double.IsNaN(asks.Wanted) ? asks.Wanted : null;
        if (style == CompactStyle.Capsule && CapsuleFromLine)
        {
            var placed = PeekCapsule(wanted, asks.Required);
            return placed with { Surface = _frame.FromScreen(placed.Surface) };
        }
        if (style == CompactStyle.Notch && NotchFromLine) return PeekNotch(wanted, asks.Required, asks.Column);
        if (style == CompactStyle.Capsule && _frame.Edge != ScreenEdge.Top)
        {
            var onScreen = CollapsedGeometry.Resolve(Settings, style, _screenMonitor, _screenWork, _pixelsPerDip, wanted, asks.Required, _scale);
            return onScreen with { Surface = _frame.FromScreen(onScreen.Surface) };
        }
        return CollapsedGeometry.Resolve(Settings, style, MonitorBoundsDip, WorkDip, _pixelsPerDip, wanted, asks.Required, _scale,
            ColumnFor(style) ? double.IsNaN(asks.Column) ? 0 : asks.Column : null, style == CompactStyle.Line && Dock(style).OverTaskbar);
    }
    private (double Wanted, double Required, double Column) _shapeAsks = (double.NaN, 0, double.NaN);
    private (double Wanted, double Required, double Column) ShapeAsks
        => NoticeHoldsWidth ? _shapeAsks : (_compactWanted, _compactRequired, _compactColumn);
    private CollapsedShape CollapsedNow()
    {
        _shapeAsks = ShapeAsks;
        return ShapeFor(EffectiveStyle);
    }
    private double _compactColumn = double.NaN;
    private double _compactWanted = double.NaN;
    private double _compactRequired;
    private double? _openCentre;
    private void FitCompactToContent()
    {
        if (NoticeHoldsWidth) { _fitAfterNotice = true; return; }
        _fitAfterNotice = false;
        var before = Collapsed;
        UpdateCollapsedGeometry();
        if (Equals(Collapsed.Surface, before.Surface)) return;
        ReportMoveShape();
        _app.CollapsedChanged();
        if (_expanded) return;
        double maxW = _fullFrameWidth > 0 ? _fullFrameWidth : FrameWidth;
        double maxH = _fullFrameHeight > 0 ? _fullFrameHeight : FrameHeight;
        if (Collapsed.Surface.X < _windowOffset || Collapsed.Surface.X + Collapsed.Surface.Width > _windowOffset + maxW || Collapsed.Surface.Bottom + 24 > maxH) { ApplySettings(); return; }
        EnsureCompactWindowFits();
        _contentResize = true;
        try { SetExpanded(false, _edgeArriving); } finally { _contentResize = false; }
    }
    private bool NoticeHoldsWidth => _islandCovered || _noticeWindow?.Item is not null;
    private bool _fitAfterNotice;
    private bool _contentResize;
    private bool _laidOutIndicator;
    private long _contentResizeEnds;
    public (double OffsetMin, double OffsetMax, double TopMin, double TopMax, double WidthMin, double WidthMax) CurrentCollapsedRanges(CompactStyle style, double width, double height)
    {
        var (monitor, work) = style == CompactStyle.Capsule ? (_screenMonitor, _screenWork) : (MonitorBoundsDip, WorkDip);
        var (widthMin, widthMax) = CollapsedGeometry.WidthRange(style, monitor, work, _scale);
        double surfaceHeight = CollapsedGeometry.SurfaceHeight(style, height, monitor, work, _scale);
        widthMin = Math.Min(widthMax, Math.Max(widthMin, CollapsedGeometry.SurfaceWidth(style, surfaceHeight, _compactRequired, _scale)));
        var (offsetMin, offsetMax) = CollapsedGeometry.OffsetXRange(style, width * _scale, monitor, work);
        var (topMin, topMax) = style switch
        {
            CompactStyle.Capsule => CollapsedGeometry.CapsuleTopRange(surfaceHeight, monitor, work),
            CompactStyle.Line => CollapsedGeometry.LineTopRange(CollapsedGeometry.SnapToDevicePixels(CollapsedGeometry.RoundLineThickness(height) * _scale, _pixelsPerDip), work),
            _ => (0d, 0d)
        };
        return (offsetMin, offsetMax, topMin, topMax, widthMin / _scale, widthMax / _scale);
    }
    private double PageHeight(double wanted, PanelPlacement panel)
    {
        double fw = _fullFrameWidth > 0 ? _fullFrameWidth : FrameWidth;
        double fh = _fullFrameHeight > 0 ? _fullFrameHeight : FrameHeight;
        if (_frame.Across) return Math.Max(0, Math.Min(wanted, (fw - 2 * ResizeGrips.Room - panel.HeaderExtra) / _scale));
        double height = Math.Max(0, Math.Min(wanted, (fh - (panel.Top > 0 ? 0 : 12) - panel.Top - panel.HeaderExtra) / _scale));
        return panel.Top > 0 ? Math.Max(0, Math.Min(height, (PanelBottom - panel.Top - panel.HeaderExtra) / _scale)) : height;
    }
    private PanelPlacement PanelFor(double pageHeight)
    {
        var panel = Collapsed.Style == CompactStyle.Capsule && _frame.Edge != ScreenEdge.Top ? new PanelPlacement(0, 0) : CollapsedGeometry.Panel(Collapsed, WorkDip, pageHeight * _scale, PanelBottom);
        return _frame.Edge == ScreenEdge.Top ? panel : panel with { HeaderExtra = panel.HeaderExtra + CollapsedLimits.FloatingHeaderExtra };
    }
    private double PanelBottom => WorkDip.Bottom;
    private bool InsideOpenPanel(Point screenPoint) => ScreenBounds(Island).Contains(screenPoint) || CompactHoverScreenRect().Contains(screenPoint)
        || PanelGrips && PresentationSource.FromVisual(Stage) is not null && Contains(ResizeGrips.PanelArea(IslandBox()), Stage.PointFromScreen(screenPoint));
    private static bool Contains(DipRect r, Point p) => p.X >= r.X && p.X <= r.Right && p.Y >= r.Y && p.Y <= r.Bottom;
    partial void ApplyCompactGeometry(CollapsedShape shape);
    private void ApplyCollapsedLayout()
    {
        if (!IsIconHidden && Collapsed.Style == CompactStyle.Line && Compact.Visibility == Visibility.Visible && Compact.Opacity > 0 && !_expanded && IsVisible) return;
        Compact.Width = Collapsed.ContentWidth;
        Compact.Height = Math.Max(0, 26 * Collapsed.Scale);
        ApplyCompactGeometry(Collapsed);
    }
    private void ApplyTheme()
    {
        double dpi = PresentationSource.FromVisual(this) is null ? 1 : VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (_themeGeneration == Look.Generation && _themeDpi == dpi) return;
        bool sameTheme = _themeGeneration == Look.Generation;
        _themeGeneration = Look.Generation; _themeDpi = dpi;
        _grips?.InvalidateVisual();
        if (sameTheme) { Island.Pattern = Look.Texture(dpiScale: dpi) ?? Look.Scanlines(dpiScale: dpi); FitShadowCache(dpi); return; }
        Foreground = UI.Brush(Look.Primary);
        _weatherView?.Show(force: true);
        Look.Dress(Island, dpiScale: dpi);
        IslandShadow.ApplyTheme(Look.Current);
        Look.Text(Island);
        FitShadowCache(dpi);
        MusicIndicator.Background = UI.Brush(Look.Hex("indicatorProgress"));
        PaintLineDot();
        SetImmediate(_surface, SolidColorBrush.ColorProperty, Look.ColorOf(!_expanded && Collapsed.Style == CompactStyle.Line && !IsIconHidden ? "indicator" : "surface"));
        _musicAccent = MusicVisuals.Accent(_mediaCover, out _coverAccent, out _coverGlow, Look);
        WarmMusicWash();
        _musicRenderKey = ""; _compactRendered = null;
        if (_detailPopup is { } popup) Dispatcher.BeginInvoke(() => { if (ReferenceEquals(_detailPopup, popup)) popup.Close(); });
        if (ToolbarMenuOpen) Dispatcher.BeginInvoke(CloseSourceMenu);
    }
    private void ApplySurface()
    {
        bool clear = Settings.SeeThrough || (!Look.HighContrast && Look.Current.Effects.Glass > 0);
        if (Look.Current.Effects.Pixel <= 0)
        {
            if (clear) TextOptions.SetTextRenderingMode(Island, TextRenderingMode.Grayscale);
            else Island.ClearValue(TextOptions.TextRenderingModeProperty);
        }
        IslandShadow.Visibility = SeeThroughOf(false).Surface < 1 ? Visibility.Hidden : Visibility.Visible;
        UpdateShadowCacheForSurface();
        var wanted = SeeThroughOf(_expanded);
        if (_seeThrough == wanted) return;
        _seeThrough = wanted;
        SetImmediate(Island, IslandBorder.SurfaceOpacityProperty, wanted.Surface);
        SetImmediate(Island, IslandBorder.RimOpacityProperty, wanted.Rim);
        SetImmediate(ContentLayer, OpacityProperty, wanted.Content);
        if (_weatherView is { IsVisible: true }) _weatherView.Show();
        SyncGlassSurface();
    }
    private bool _excludeFromCapture;
    private void SyncGlassSurface()
    {
        bool enabled = !Look.HighContrast && Look.Current.Effects.Glass > 0;
        bool liveCapture = enabled && !Settings.WindowCapture;
        if (_hwnd != IntPtr.Zero && _excludeFromCapture != liveCapture)
        {
            if (WindowsHost.SetExcludeFromCapture(this, liveCapture))
                _excludeFromCapture = liveCapture;
        }
        var monitorPx = new Rect(_monitorOriginPx.X, _monitorOriginPx.Y, _screenMonitor.Width * _pixelsPerDip, _screenMonitor.Height * _pixelsPerDip);
        _glassController?.Configure(
            enabled,
            liveCapture,
            Look.Current.Effects.Glass,
            Look.Current.IsDark,
            PanelTheme.ToColor(Look.Current["surface"]),
            Settings.SurfaceTransparencyOf(_expanded),
            _expanded,
            monitorPx);
    }
    private (double Surface, double Rim, double Content)? _seeThrough;
    internal double CompactContentOpacity => SeeThroughOf(false).Content;
    internal double ExpandedSurfaceOpacity => Look.HighContrast ? 1 : SeeThroughOf(true).Surface;
    internal double CollapsedSurfaceOpacity => Look.HighContrast ? 1 : SeeThroughOf(false).Surface;
    private (double Surface, double Rim, double Content) SeeThroughOf(bool expanded)
    {
        int surface = PanelLook.EffectiveGlassTransparency(Settings.SurfaceTransparencyOf(expanded), Look.Current, Look.HighContrast, expanded);
        return (1 - surface / 100d,
            1 - Settings.RimTransparencyOf(expanded) / 100d,
            1 - Settings.ContentTransparencyOf(expanded) / 100d);
    }
    private void AnimateSeeThrough(bool expanded, int duration, Track surface, Track rim, Track content, IEasingFunction easing)
    {
        var wanted = SeeThroughOf(expanded);
        _seeThrough = wanted;
        Animate(Island, IslandBorder.SurfaceOpacityProperty, wanted.Surface, duration, surface, easing);
        Animate(Island, IslandBorder.RimOpacityProperty, wanted.Rim, duration, rim, easing);
        Animate(ContentLayer, OpacityProperty, wanted.Content, duration, content, easing);
    }
    private void ApplyLanguage()
    {
        System.Windows.Automation.AutomationProperties.SetName(AIUsageButton, Loc.S("common.ai_usage"));
        System.Windows.Automation.AutomationProperties.SetName(MonitorPageButton, Loc.S("common.system_monitor"));
        UpdateShelfPageButton();
        System.Windows.Automation.AutomationProperties.SetName(DevicesPageButton, Loc.S("common.device_batteries"));
        System.Windows.Automation.AutomationProperties.SetName(MusicPageButton, Loc.S("common.music"));
        if (_app.Notices is null) System.Windows.Automation.AutomationProperties.SetName(NoticesPageButton, Loc.S("common.notices"));
        System.Windows.Automation.AutomationProperties.SetName(AgendaPageButton, Loc.S("common.planner"));
        System.Windows.Automation.AutomationProperties.SetName(DockPageButton, "Dock");
        System.Windows.Automation.AutomationProperties.SetName(SettingsButton, Loc.S("common.settings"));
    }
    public void Preview(bool enabled, bool expanded = true)
    { _preview = enabled; _previewExpanded = enabled && expanded; if (enabled) _pageSwitchHold.Stop(); ApplySettings(); SetExpanded(enabled && expanded, true); }
    internal void ResumeAfterPreview()
    {
        if (!_preview) return;
        _preview = false; _previewExpanded = false; _pageSwitchHold.Stop();
        ApplySettings();
        PointerChanged(_pointerInside);
    }
    private void RestoreLastSeen()
    {
        if (!Settings.QuotaWanted) { try { _app.LastSeen.Clear(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); } return; }
        if (Snapshots.Count > 0) return;
        List<ProviderSnapshot> restored;
        try { restored = _app.LastSeen.Load(Settings); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); return; }
        if (restored.Count == 0) return;
        _app.RestoredUsage = restored;
        _app.Usage.RestoreLastReadings(restored);
        foreach (var panel in _app.Panels) panel.ShowRestored(restored);
    }
    private void ShowRestored(IReadOnlyList<ProviderSnapshot> restored)
    {
        if (_firstReadEnded) return;
        Snapshots = restored; _usageBuilt = null;
        RenderCompact(); RenderUsage();
    }
    public void SetSnapshots(IReadOnlyList<ProviderSnapshot> snapshots, bool partial = false)
    {
        var previous = Snapshots;
        Snapshots = snapshots; _updatedAt = DateTimeOffset.Now;
        if (!partial) FirstReadEnded();
        DetectThresholds();
        if (Settings.ShowsSummary(EffectiveStyle) && EffectiveStyle != CompactStyle.Line
            && (CompactQuotasChanged(Settings.EnabledApps, previous, snapshots) || OffPeakChanged() || CompactResetsChanged()))
            RenderCompact();
        RenderUsage();
    }

    internal static bool CompactQuotasChanged(IReadOnlyList<AppEntry> apps, IReadOnlyList<ProviderSnapshot> previous, IReadOnlyList<ProviderSnapshot> current)
    {
        foreach (var app in apps)
        {
            var before = DashboardUsage.Quota(app, previous);
            var after = DashboardUsage.Quota(app, current);
            if (before.LastSeenAt is not null || after.LastSeenAt is not null || before.StatusLabel != after.StatusLabel
                || !before.Metrics.SequenceEqual(after.Metrics)) return true;
        }
        return false;
    }

    private bool _inRenderCompact;
    internal void RenderCompact()
    {
        UpdateWeatherDemand();
        _inRenderCompact = true;
        InvalidateHoverParts();
        try
        {
            var fade = RowFadeStart();
            CompactRings.Children.Clear();
            CompactRings.HorizontalAlignment = HorizontalAlignment.Center;
            if (_quotaCarousel is not null) { _quotaElapsed = _quotaCarousel.Elapsed; _quotaCarousel.SetRunning(false, false); }
            if (_stripCarousel is not null) { _stripElapsed = _stripCarousel.Elapsed; _stripCarousel.SetRunning(false, false); }
            if (_columnCarousel is not null) { _columnElapsed = _columnCarousel.Elapsed; _columnCarousel.SetRunning(false, false); }
            if (_columnReadings.Count > 0) _stripElapsed = _columnReadings[0].Elapsed;
            foreach (var reading in _columnReadings) reading.SetRunning(false, false);
            foreach (var pair in _columnQuotaCarousels) { _columnQuotaElapsed[pair.Key] = pair.Value.Elapsed; pair.Value.SetRunning(false, false); }
            _compactEqualizer = null; _compactMarquee = null; _quotaCarousel = null; _stripCarousel = null; _compactClock = null; _compactStrip = null;
            _columnCarousel = null; _columnReadings.Clear(); _columnQuotaCarousels.Clear(); _columnStrips.Clear();
            if (IsIconHidden) RenderCompactIcon(); else if (CompactColumnMode) RenderCompactColumn(); else RenderCompactMusic();
            ApplyCollapsedLayout();
            RowFadeRun(fade);
        }
        finally { _inRenderCompact = false; }
    }

    private void DetectThresholds()
    {
        if (_lead is not null) return;
        var rise = _levels.Update(Settings, Snapshots);
        if (rise is null || !Settings.QuotaAlerts || _app.Notices is not { } notices) return;
        notices.Post(QuotaNotices.Input(rise, MetricLabel(rise.Metric), Settings));
    }

    private CompactStyle EffectiveStyle => IslandFromLine && LineIsland is { } island ? island : RestStyle;
    private readonly record struct Track(double Start, double End);
    private DispatcherTimer? _clipSettle;
    private void SettleClip(int after)
    {
        if (_clipSettle is null)
        {
            _clipSettle = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
            _clipSettle.Tick += (_, _) =>
            {
                _clipSettle.Stop();
                if (!_expanded && !_poweringOff && !_booting && !Resizing && !_bootWaiting)
                {
                    Island.SettledClip = true;
                    FitMusicWash();
                    ShrinkWindowForCompact();
                }
            };
        }
        _clipSettle.Stop();
        _clipSettle.Interval = TimeSpan.FromMilliseconds(Math.Max(1, after) + 100);
        _clipSettle.Start();
    }

    internal static double CompactHostWidth(double right, double full, double current, bool compact, double offset)
    {
        if (offset != 0) return full;
        double target = Math.Min(full, Math.Max(200, Math.Ceiling(right + 120)));
        if (compact && current <= full && current >= Math.Min(full, Math.Max(200, Math.Ceiling(right + 64)))
            && current <= target + 80) return current;
        return target;
    }

    private static readonly TimeSpan ShrinkAway = TimeSpan.FromSeconds(10);
    private DispatcherTimer? _shrinkAway;
    private void WindowForApproach(bool near)
    {
        if (near) { _shrinkAway?.Stop(); RestoreFullWindowSize(); return; }
        if (_shrinkAway is null)
        {
            _shrinkAway = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = ShrinkAway };
            _shrinkAway.Tick += (_, _) => { _shrinkAway.Stop(); if (!_nearRow && Island.SettledClip) ShrinkWindowForCompact(); };
        }
        _shrinkAway.Stop(); _shrinkAway.Start();
    }

    private void ShrinkWindowForCompact()
    {
        if (_nearRow) return;
        if (_expanded || _preview || _poweringOff || _booting || _bootWaiting || Resizing || _moveArmed) return;
        if (_frame.Edge != ScreenEdge.Top || _fullFrameHeight <= 0 || _fullFrameWidth <= 0) return;
        double compactH = Math.Min(_fullFrameHeight, Math.Max(64, Math.Ceiling(Collapsed.Surface.Bottom + 36)));
        double compactW = CompactHostWidth(Collapsed.Surface.Right, _fullFrameWidth, FrameWidth, _windowCompact, _windowOffset);
        ResizePanelHost(compactW, compactH);
        _windowCompact = FrameHeight < _fullFrameHeight - 0.5 || FrameWidth < _fullFrameWidth - 0.5;
    }

    private void EnsureCompactWindowFits()
    {
        if (!_windowCompact || _frame.Edge != ScreenEdge.Top || _fullFrameHeight <= 0 || _fullFrameWidth <= 0) return;
        double needH = Math.Min(_fullFrameHeight, Math.Max(64, Math.Ceiling(Collapsed.Surface.Bottom + 36)));
        double needW = CompactHostWidth(Collapsed.Surface.Right, _fullFrameWidth, FrameWidth, _windowCompact, _windowOffset);
        ResizePanelHost(needW, needH, growOnly: true);
    }

    private void RestoreFullWindowSize()
    {
        if (!_windowCompact || _fullFrameWidth <= 0 || _fullFrameHeight <= 0) return;
        _windowCompact = false;
        ResizePanelHost(_fullFrameWidth, _fullFrameHeight, tolerance: .5);
    }

    private void ResizePanelHost(double width, double height, double tolerance = 1, bool growOnly = false)
    {
        bool changeWidth = growOnly ? width > FrameWidth : Math.Abs(FrameWidth - width) >= tolerance;
        bool changeHeight = growOnly ? height > FrameHeight : Math.Abs(FrameHeight - height) >= tolerance;
        if (changeWidth && changeHeight && !_frame.Across && WindowsHost.TryResizePanel(this, width, height)) return;
        if (changeWidth) FrameWidth = width;
        if (changeHeight) FrameHeight = height;
    }

    private void PanelClosed()
    {
        _fx?.Release();
        PeekPanelClosed();
        WatchOutsidePress(false);
        ResetShelf();
        AgendaPanelClosed();
        ScheduleAgendaRelease();
        NoticesPanelClosed();
        HotkeyPanelCollapsed();
        ReplayCompactTitle();
        if (_compactWeatherDirty) { _compactWeatherDirty = false; RenderCompact(); }
        if (!_app.MemoryPlan.KeepCaches) DirectTextRenderer.ReleaseImages();
        _app.RequestTrim();
    }

    private void RefreshCompactCounts()
    {
        var style = EffectiveStyle;
        bool stale = Settings.ShowsNotices(style) && NoticeStripContent() is var (count, apps) && NoticeStripKey(count, apps) != _noticeStripShown
            || Settings.ShowsAgents(style) && AgentStripKey(AgentStripContent()) != _agentStripShown
#if ENABLE_CLIPBOARD
            || Settings.ShowsAgenda(style) && AgendaStripKey(AgendaStripContent()) != _agendaStripShown
            || Settings.ShowsTransfer(style) && ShelfData.Files.Count != _transferShown;
#else
            || Settings.ShowsAgenda(style) && AgendaStripKey(AgendaStripContent()) != _agendaStripShown;
#endif
        UpdateLineDot();
        if (stale) RenderCompact();
        else ResumeAgentClock();
    }

    private readonly MoveTurn _turn = new();
    public void SetExpanded(bool expanded, bool instant = false, bool keyboard = false)
    {
        if (expanded && IsSuppressed || _poweringOff) return;
        if (expanded || _preview || _morphingShape || Resizing || _moveArmed) RestoreFullWindowSize();
        else EnsureCompactWindowFits();
        if (expanded && !_expanded) EndBoot();
        if (expanded && !_preview)
            foreach (var other in _app.Panels.Where(panel => panel != this && panel._expanded && !panel._preview).ToList()) other.SetExpanded(false);
        if (expanded && !_expanded && !_preview) ApplyDefaultMusicPage();
        if (expanded && !_expanded) _handover.Drop();
        if (expanded && !_expanded && !instant && !_preview && _noticeWindow is { } notice)
        {
            double? shown = notice.CoveringWidth;
            notice.HandOver();
            if (shown is { } width) TakeNoticeWidth(width);
        }
        if (expanded) _noticeWindow?.Abort();
        bool wasExpanded = _expanded;
        if (expanded != _host.Open) _host.Front(expanded);
        _expanded = expanded;
        if (expanded) FollowPixelShift(); else if (wasExpanded) _app.PixelShiftSoon();
        SyncMusicWash();
        SyncGlassSurface();
        UpdateMotion();
        if (wasExpanded && !expanded && !_preview) _app.Notices?.PanelLeaving(this, true);
        if (wasExpanded != expanded && !_preview) Dispatcher.BeginInvoke(() => _app.Notices?.PanelExpanded(this, _expanded));
        if (expanded && !wasExpanded)
        {
            _app.OnPanelExpanded();
#if MEM_BENCH
            MemBench.BeginExpand(CurrentPage.ToString());
#endif
        }
        _escapeDismissal?.SetEnabled(HoldsEscape);
        if (!expanded) { CloseSourceMenu(); _popupReturnArea = null; _leave.Stop(); _pageSwitchHold.Stop(); _detailPopup?.Close(); }
        if (wasExpanded && !expanded && PlannerTrace.Watching)
            PlannerTrace.Note($"panel closes: pointer inside {_pointerInside}, active {IsActive}, held {ShelfHolds}, context {_context}, hidden by rules {IsSuppressed}", stack: true);
        if (wasExpanded && !expanded) PanelClosed();
        if (!LayoutExpansion(expanded, wasExpanded, instant, keyboard)) return;
        if (expanded) { RefreshStatus(); UpdateMusicPosition(); if (!wasExpanded && CurrentPage == PanelPage.Usage) OnUsagePageExpanded(); }
        else RenderSyncButton();
        ApplySecondClock();
        UpdateMusicTimer();
        UpdateMonitorDemand();
        UpdateWeatherDemand();
        UpdateGrips();
        ApplyClickThrough();
#if MEM_BENCH
        if (expanded && !wasExpanded) MemBench.EndExpandSync(Dispatcher, CurrentPage.ToString());
#endif
    }

    private bool LayoutExpansion(bool expanded, bool wasExpanded, bool instant, bool keyboard)
    {
        Collapsed = CollapsedNow();
        if (!expanded) KeepShiftInRange();
        var shape = Collapsed;
        var style = shape.Style;
        bool line = style == CompactStyle.Line && !IsIconHidden, indicator = !expanded && line;
        bool fromIndicator = _laidOutIndicator && !expanded && !line;
        _laidOutIndicator = indicator;
        double wantedHeight = PanelPages.Size(Settings, CurrentPage).Height;
        var panel = PanelFor(wantedHeight);
        double panelTop = panel.Top, headerExtra = panel.HeaderExtra;
        double pageHeight = PageHeight(wantedHeight, panel);
        bool across = _frame.Across;
        double pageWidth = across ? pageHeight * _scale + headerExtra : _pageWidth * _scale, widestPage = across ? pageWidth : _widestPage * _scale;
        double width = expanded ? pageWidth : shape.Surface.Width;
        double height = expanded ? (across ? _pageWidth * _scale : pageHeight * _scale + headerExtra) : shape.Surface.Height;
        double panelRadius = PanelRadius;
        var radius = expanded ? panelTop > 0 ? new CornerRadius(panelRadius) : new CornerRadius(0, 0, panelRadius, panelRadius)
            : new CornerRadius(shape.TopRadius, shape.TopRadius, shape.BottomRadius, shape.BottomRadius);
        double gap = expanded ? panelTop : shape.Surface.Y;
        if (!expanded) _openCentre = null;
        double panelCentre = shape.Surface.X + shape.Surface.Width / 2;
        if (_openCentre is { } pointer && double.IsFinite(pointer) && shape.Surface.Width > Math.Max(pageWidth, widestPage))
            panelCentre = Math.Clamp(pointer, shape.Surface.X + pageWidth / 2, shape.Surface.Right - pageWidth / 2);
        double panelLeft = Math.Clamp(panelCentre - pageWidth / 2, 0, Math.Max(0, MonitorBoundsDip.Width - pageWidth));
        double left = (expanded ? panelLeft : shape.Surface.X) - _windowOffset;
        ApplyCollapsedLayout();
        if (wasExpanded && !expanded) RefreshCompactCounts();
        else if (!wasExpanded && expanded) StopAgentClock();
        if (!expanded && KeepBootDot(shape)) return false;
        Island.BorderThickness = new Thickness(0);
        if (across) ExpandedContent.Width = _pageWidth;
        ExpandedContent.Height = pageHeight;
        if (expanded) ExpandedContent.Margin = new Thickness(0, headerExtra, 0, 0);
        ContentCanvas.Width = _pageWidth;
        ContentCanvas.Height = pageHeight;
        if (expanded && !wasExpanded && !_preview && CurrentPage == PanelPage.Notices && _app.Notices is not null)
        {
            bool queued = _noticesRenderQueued;
            _noticesRenderQueued = true;
            try { ShowNoticesOnOpening(); }
            finally { _noticesRenderQueued = queued; }
        }
        bool turning = wasExpanded != expanded;
        int duration = !instant && Animates
            ? expanded && !turning ? PanelMotion.Reshape : PanelMotion.Length(Settings.AnimationDuration, closing: turning && !expanded, keyboard: keyboard && turning) : 0;
        long now = Environment.TickCount64;
        bool redirect = turning && duration > 0 && _turn.Turns(now, expanded);
        if (redirect) duration = (int)Math.Round(duration * _turn.Share(now, expanded, Island.Width, Island.Height, width, height));
        int carried = !turning && !expanded ? _turn.Carried(now, false, duration) : 0;
        if (carried > 0) duration = carried;
        if (turning && keyboard && Settings.ForceTopmost && KeepsAbove) _taskbarMirror.AfterHotkey(duration);
        ExpandedContent.IsHitTestVisible = expanded;
        if (expanded)
        {
            if (IsWeatherPage && _weatherView is null) RenderWeather();
            ExpandedContent.Visibility = Visibility.Visible;
        }
        if (!line && (!expanded || !wasExpanded)) Compact.Visibility = Visibility.Visible;
        else if (line && duration == 0) Compact.Visibility = Visibility.Hidden;
        var (box, stretch) = PlaceHoverStrip(expanded, indicator);
        double boxTop = double.IsFinite(box.Top) ? box.Top : 0;
        bool reshaping = expanded && wasExpanded, booting = _booting && !expanded && duration > 0, morphing = _morphingShape && !expanded && duration > 0;
        _booting = false; _morphingShape = false;
        if (booting) duration = (int)(duration * BootSwell);
        if (morphing) duration = (int)(duration * 1.3);
        if (expanded) _collapseEnds = 0;
        else if (wasExpanded || carried > 0) _collapseEnds = duration > 0 ? now + duration : 0;
        if (turning || carried > 0) _turn.Started(now, duration, expanded, width, height);
        bool resizing = _contentResize && !turning && !expanded && carried == 0 && !morphing && !booting && duration > 0;
        bool resizeUnderWay = resizing && now < _contentResizeEnds;
        if (resizing) _contentResizeEnds = now + duration;
        if (_compactSnapshotFading) CancelCompactFade(restoreContent: true, handOffFade: resizing && !line);
        Island.SettledClip = false;
        if (!expanded) SettleClip(duration);
        Track content = expanded ? new(.12, .8) : new(0, .30);
        Track surface = reshaping || morphing || booting || expanded || resizing ? new(0, 1) : new(PanelMotion.CloseSurfaceStart(redirect || carried > 0), line ? .92 : 1);
        bool intoShoulders = morphing && shape.Shoulder > 0, outOfShoulders = morphing && !intoShoulders && Island.ShoulderRadius > 0;
        Track cornerTrack = outOfShoulders ? new(.3, .7) : morphing ? new(0, .4) : surface;
        Track shoulderTrack = intoShoulders ? new(.4, 1) : outOfShoulders ? new(0, .3) : surface;
        Track compact = booting ? new(.5, 1) : expanded ? new(0, .15) : line ? new(0, morphing ? .25 : .35) : morphing ? new(.55, 1) : new(.62, 1);
        Track shadow = booting ? new(.35, 1) : expanded ? new(0, .3) : morphing ? new(.2, .9) : new(.5, 1);
        Track rim = expanded ? new(.2, .5) : morphing ? new(.2, .7) : new(.5, .8);
        Track tint = expanded ? new(0, .12) : indicator ? morphing ? new(.65, 1) : new(.85, 1) : morphing ? new(0, .15) : new(.68, 1);
        if (morphing && !line && Compact.Visibility == Visibility.Visible && Compact.Opacity > .5)
        {
            SetImmediate(Compact, OpacityProperty, 0d);
            SetImmediate(CompactScale, ScaleTransform.ScaleXProperty, Soft.Shrunk); SetImmediate(CompactScale, ScaleTransform.ScaleYProperty, Soft.Shrunk);
        }
        bool bounce = !booting && expanded && !reshaping && !keyboard && duration > 0 && HasRoomToBounce(width, height, left, gap);
        IEasingFunction easeOut = Soft.Out, easeInOut = Soft.InOut, corners = morphing ? Soft.Follow : reshaping ? Soft.InOut : expanded || booting ? Soft.Out
            : resizing ? resizeUnderWay ? Soft.Out : Soft.InOut : Soft.Drawer;
        IEasingFunction settle = bounce ? Soft.Bounce : corners;
        Animate(ExpandedContent, OpacityProperty, expanded ? 1 : 0, duration, content, easeOut,
            !expanded && ExpandedContent.Visibility == Visibility.Visible ? () => { if (!_expanded) ExpandedContent.Visibility = Visibility.Hidden; } : null);
        double dpi = VisualTreeHelper.GetDpi(Island).DpiScaleX, fromWidth = Island.Width;
        double centred = resizing && !across && double.IsFinite(Compact.Width) && Compact.Width > 0 ? Compact.Width : pageWidth;
        var resize = resizing ? CompactResize.For(duration) : null;
        if (duration == 0) SetImmediate(Island, WidthProperty, width);
        else if (!AtAnimationTarget(Island, WidthProperty, width))
        {
            var widthAnim = Timed(new SnappedWidthAnimation { To = width, Page = centred, Scale = dpi, EasingFunction = settle }, duration, surface);
            if (resize is not null) resize.Add(Island, WidthProperty, widthAnim);
            else Island.BeginAnimation(WidthProperty, widthAnim, HandoffBehavior.SnapshotAndReplace);
        }
        if (resize is not null && !line && !across) SlideCompactRow(width - fromWidth, duration, surface, settle, resize);
        Animate(Island, HeightProperty, height, duration, surface, settle);
        Animate(Island, IslandBorder.ShoulderRadiusProperty, expanded ? 0 : shape.Shoulder, duration, shoulderTrack, corners);
        Animate(HoverExtension, HeightProperty, double.IsFinite(box.Height) ? Math.Max(0, box.Height) : 0, duration, surface, settle);
        if (duration == 0)
        {
            SetImmediate(HoverZone, MarginProperty, new Thickness(left, 0, 0, 0));
            SetImmediate(HoverExtension, MarginProperty, new Thickness(stretch ? 0 : box.Left - left, boxTop, 0, 0));
            SetImmediate(Island, MarginProperty, new Thickness(0, gap, 0, 0));
            SetImmediate(Island, Border.CornerRadiusProperty, radius);
        }
        else
        {
            if (stretch) SetImmediate(HoverExtension, MarginProperty, new Thickness(0, boxTop, 0, 0));
            else
            {
                var from = new Thickness(box.Left - HoverZone.Margin.Left, boxTop, 0, 0);
                SetImmediate(HoverExtension, MarginProperty, from);
                var to = new Thickness(box.Left - left, boxTop, 0, 0);
                if (from != to)
                {
                    var extAnim = Timed(new ThicknessAnimation { From = from, To = to, EasingFunction = settle }, duration, surface);
                    if (resize is not null) resize.Add(HoverExtension, MarginProperty, extAnim);
                    else HoverExtension.BeginAnimation(MarginProperty, extAnim, HandoffBehavior.SnapshotAndReplace);
                }
            }
            if (fromWidth != width || !AtAnimationTarget(HoverZone, MarginProperty, new Thickness(left, 0, 0, 0)))
            {
                var leftAnim = Timed(new SnappedLeftAnimation { To = left, FromWidth = fromWidth, ToWidth = width, Page = centred, Scale = dpi, EasingFunction = settle }, duration, surface);
                if (resize is not null) resize.Add(HoverZone, MarginProperty, leftAnim);
                else HoverZone.BeginAnimation(MarginProperty, leftAnim, HandoffBehavior.SnapshotAndReplace);
            }
            var margin = new Thickness(0, gap, 0, 0);
            if (!AtAnimationTarget(Island, MarginProperty, margin))
                Island.BeginAnimation(MarginProperty, Timed(new ThicknessAnimation { To = margin, EasingFunction = settle }, duration, surface), HandoffBehavior.SnapshotAndReplace);
            if (!AtAnimationTarget(Island, Border.CornerRadiusProperty, radius))
                Island.BeginAnimation(Border.CornerRadiusProperty, Timed(new CornerRadiusAnimation { To = radius, EasingFunction = morphing ? Soft.Out : corners }, duration, cornerTrack), HandoffBehavior.SnapshotAndReplace);
        }
        resize?.Start();
        bool compactGone = expanded || line;
        if (!resizing || line)
        {
            Animate(Compact, OpacityProperty, compactGone ? 0 : 1, duration, compact, easeOut,
                compactGone && Compact.Visibility == Visibility.Visible ? () => { if (_expanded || !IsIconHidden && ShapeFor(EffectiveStyle).Style == CompactStyle.Line) Compact.Visibility = Visibility.Hidden; } : null);
            Animate(CompactScale, ScaleTransform.ScaleXProperty, compactGone ? Soft.Shrunk : 1, duration, compact, easeOut);
            Animate(CompactScale, ScaleTransform.ScaleYProperty, compactGone ? Soft.Shrunk : 1, duration, compact, easeOut);
        }
        Animate(MusicIndicator, OpacityProperty, 1, duration, compact, easeOut);
        PlaceLineDot(indicator, width, height, gap, duration, compact, easeOut);
        Animate(ShadowHost, OpacityProperty, !expanded && !line ? 1 : 0, duration, shadow, easeOut);
        Animate(Island, IslandBorder.MaterialOpacityProperty, indicator ? 0 : 1, duration, rim, easeOut);
        AnimateSeeThrough(expanded, duration, surface, rim, content, easeInOut);
        double topRim = expanded ? (panelTop > 0 ? 1 : 0) : (style == CompactStyle.Capsule || IsIconHidden && style == CompactStyle.Line ? 1 : 0);
        if (duration == 0 || topRim > 0 && fromIndicator)
            SetImmediate(Island, IslandBorder.TopRimOpacityProperty, topRim);
        else
        {
            Track topRimTrack = topRim <= 0 ? new(0, .2) : outOfShoulders ? new(.35, .7) : new(.55, .9);
            Animate(Island, IslandBorder.TopRimOpacityProperty, topRim, duration, topRimTrack, easeOut);
        }
        var tone = Look.ColorOf(indicator ? "indicator" : "surface");
        if (duration == 0 || expanded && line && !wasExpanded || fromIndicator && !morphing) SetImmediate(_surface, SolidColorBrush.ColorProperty, tone);
        else if (!AtAnimationTarget(_surface, SolidColorBrush.ColorProperty, tone))
            _surface.BeginAnimation(SolidColorBrush.ColorProperty, Timed(new ColorAnimation { To = tone, EasingFunction = easeInOut }, duration, tint), HandoffBehavior.SnapshotAndReplace);
        return true;
    }
    private static T Timed<T>(T animation, int duration, Track track) where T : AnimationTimeline
    {
        animation.BeginTime = TimeSpan.FromMilliseconds(duration * track.Start);
        animation.Duration = TimeSpan.FromMilliseconds(duration * (track.End - track.Start));
        return animation;
    }
    private static void Animate(IAnimatable target, DependencyProperty property, double value, int duration, Track track, IEasingFunction easing, Action? completed = null)
    {
        if (duration == 0) { SetImmediate(target, property, value); completed?.Invoke(); return; }
        if (completed is null && AtAnimationTarget(target, property, value)) return;
        var animation = Timed(new DoubleAnimation { To = value, EasingFunction = easing }, duration, track);
        if (completed is not null) animation.Completed += (_, _) => completed();
        RowLayer.Hold(duration * track.End);
        target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }
    private static void SetImmediate(IAnimatable target, DependencyProperty property, object value)
    {
        target.BeginAnimation(property, null);
        ((DependencyObject)target).SetValue(property, value);
    }
    internal static bool AtAnimationTarget(IAnimatable target, DependencyProperty property, object value)
    {
        var owner = (DependencyObject)target;
        if (!Equals(owner.GetValue(property), value)) return false;
        if (target.HasAnimatedProperties)
        {
            target.BeginAnimation(property, null);
            if (!Equals(owner.GetValue(property), value)) owner.SetValue(property, value);
        }
        return true;
    }
    private void OpenAtPointer()
    {
        if (!_expanded && LineOpensIsland && !_peek.Active) { BeginPeek(); return; }
        if (!_expanded && PointerOnDock() && _compactDock is { IsVisible: true } dockAnchor)
        {
            HideHoverFrame();
            if (_dockFan is not { IsVisible: true }) OpenDockQuickMenu(dockAnchor, fromHotkey: false);
            return;
        }
        if (Settings.ExpandAtPointer && PresentationSource.FromVisual(Stage) is not null)
            _openCentre = Stage.PointFromScreen(WindowsHost.Cursor()).X + _windowOffset + (_pixelsPerDip > 0 ? _shift.X / _pixelsPerDip : 0);
        HideHoverFrame();
#if ENABLE_CLIPBOARD
        if (!_expanded && DragArriving) { OpenForDrag(); return; }
#endif
        _hoverPart = HoverPartUnderPointer();
        SetExpanded(true);
    }
    private bool _islandPressed;
    private void Island_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => HandleCompactLeftButtonDown(e);
    private void Island_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => HandleCompactLeftButtonUp(e);
    private void Island_MouseEnter(object sender, MouseEventArgs e)
    { if (_expanded && !PressedByKeyboard) PointerChanged(true); }
    private static bool PressedByKeyboard => Mouse.Captured is ButtonBase && Mouse.LeftButton == MouseButtonState.Released
        && Mouse.RightButton == MouseButtonState.Released && Mouse.MiddleButton == MouseButtonState.Released;
    private void Island_MouseLeave(object sender, MouseEventArgs e)
    { if (_expanded) PointerChanged(false); }
    private bool _nearRow;
    internal static bool NearRow(bool wasNear, double distanceSquared)
        => distanceSquared <= (wasNear ? 272 * 272 : 240 * 240);

    internal void TrackPointer()
    {
        CheckMoveOvertaken();
        if (_preview && _previewExpanded || IsSuppressed || !IsVisible || PresentationSource.FromVisual(Stage) is null || Resizing || Lifting || BootHoldsPointer) { HideHoverFrame(); TrackDropHelper(default, tracking: false); return; }
        var cursor = WindowsHost.Cursor();
        TrackDropHelper(cursor);
        if (_moveArmed) { HideHoverFrame(); PassAroundSurface(false); TrackMove(cursor); return; }
        if (IgnorePointer()) { HideHoverFrame(); PassAroundSurface(false); _noticeWindow?.TrackHoverGap(null); return; }
        var area = CompactHoverScreenRect();
        if (area.IsEmpty) { HideHoverFrame(); return; }
        var grip = TrackGrips(cursor);
        if (Mouse.Captured is null) PassAroundSurface(!_expanded && grip == ResizeEdges.None && !area.Contains(cursor));
        bool Covered() => !KeepsAbove && WindowsHost.CoveredAt(this, cursor);
        bool inCompact = area.Contains(cursor) && grip == ResizeEdges.None && !Covered();
        double dx = Math.Max(0, Math.Max(area.Left - cursor.X, cursor.X - area.Right)), dy = Math.Max(0, Math.Max(area.Top - cursor.Y, cursor.Y - area.Bottom));
        bool near = NearRow(_nearRow, dx * dx + dy * dy);
        if (!_expanded && near) _app.OnPointerApproaching(entered: !_nearRow);
        if (!_expanded && near != _nearRow) WindowForApproach(near);
        _nearRow = near;
        if (!_preview && !_expanded && !NoticeCovering && grip == ResizeEdges.None && !_app.WindowDrags.Active && NeedsApproachPrebuild())
        {
            double reach = Math.Max(MinApproach, IslandShadow.ShadowReach) * VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (dx * dx + dy * dy <= reach * reach && !Covered()) QueueApproachPrebuild();
        }
        double wait = _expanded ? TrackNear : Math.Clamp(Math.Floor(Math.Sqrt(dx * dx + dy * dy) / ApproachSpeed / 20) * 20, TrackNear, TrackFar);
        if (IsIconHidden && !_expanded)
        {
            HideHoverFrame();
            _cursorInCompact = false;
            _pointerInside = false;
            _hover.Stop();
            _pointerTrack.Interval = TimeSpan.FromMilliseconds(area.Contains(cursor) || near ? TrackNear : wait);
            return;
        }
        if (IslandFromLine) wait = TrackNear;
        if (TrackHoverFrame(cursor, !_preview && !_expanded && !IsIconHidden && Collapsed.Style != CompactStyle.Line && !IslandFromLine && grip == ResizeEdges.None && !_app.WindowDrags.Active && _dockFan is not { IsVisible: true }, Covered)) wait = HoverFrameTrack;
        _pointerTrack.Interval = TimeSpan.FromMilliseconds(wait);
        if (_preview)
        {
            _cursorInCompact = false; _pointerInside = false; _hover.Stop();
            if (inCompact) _app.EndPreviewFromPanel();
            return;
        }
        if (_expanded)
        {
            _cursorInCompact = inCompact;
            bool inside = (Island.IsMouseOver && !PressedByKeyboard || InsideOpenPanel(cursor)) && !Covered();
            bool wasPinned = IsHotkeyPinned;
            if (HotkeyPinned(inside)) return;
            if (wasPinned && inside && !_pointerInside) { PointerChanged(true); return; }
            if (_pointerInside && !inside) PointerChanged(false);
            else if (!_pointerInside && inside && _leave.IsEnabled) PointerChanged(true);
            return;
        }
        if (NoticeCovering)
        {
            _cursorInCompact = inCompact;
            if (_pointerInside) PointerChanged(false);
            _noticeWindow?.TrackHoverGap(_app.WindowDrags.Active ? null : cursor);
            return;
        }
        if (_dockFan is { IsVisible: true })
        {
            _hover.Stop();
            _cursorInCompact = inCompact;
            if (_pointerInside) PointerChanged(false);
            return;
        }
        _dragHold = _app.WindowDrags.Active || _dragHold && inCompact;
        if (_dragHold)
        {
            _cursorInCompact = inCompact;
            if (_pointerInside) PointerChanged(false);
            return;
        }
        if (!inCompact && grip == ResizeEdges.None && PointerOnPeek(cursor) && !Covered()) inCompact = true;
        _peek.Observe(inCompact);
        if (_peek.Resting) { _cursorInCompact = inCompact; return; }
        if (inCompact != _cursorInCompact) { _cursorInCompact = inCompact; PointerChanged(inCompact); }
        else if (!inCompact && _pointerInside) PointerChanged(false);
    }

    private bool _approachPrebuildQueued;
    private bool NeedsApproachPrebuild() => !_approachPrebuildQueued && (NeedsNoticesApproachPrebuild || NeedsShelfApproachPrebuild);
    private void QueueApproachPrebuild()
    {
        if (!NeedsApproachPrebuild()) return;
        _approachPrebuildQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _approachPrebuildQueued = false;
            if (_expanded || _preview) return;
            if (NeedsNoticesApproachPrebuild) PrebuildNotices();
            if (NeedsShelfApproachPrebuild) RenderShelf();
        });
    }
    internal void PointerChanged(bool inside)
    {
        if (!inside && Resizing) return;
        if (inside && !_pointerInside) EdgeBar.Native.WindowsNoticeSource.Interacted();
        if (inside) DisplayPower.InputSeen();
        if (inside != _pointerInside) PlannerTrace.Note(inside ? "pointer on the panel" : "pointer left the panel");
        _pointerInside = inside; UpdateQuotaCarousel();
        if (inside) ReleaseHotkeyPin();
        if (inside)
        {
            WatchOutsidePress(false);
            _popupReturnArea = null;
            _leave.Stop();
            if (_expanded && !_preview) _app.Notices?.PanelLeaving(this, false);
            if (_expanded || IsSuppressed || IsIconHidden) return;
            _hover.Stop(); if (IslandFromLine || Settings.ClickToExpand) return;
            _hover.Interval = TimeSpan.FromMilliseconds(Math.Max(1, Settings.OpenDelay)); _hover.Start();
        }
        else
        {
            _hover.Stop();
            if (IslandFromLine && !_expanded) { StartPeekLeave(); return; }
            if (_expanded && !_preview) WatchOutsidePress(true);
            if (!_expanded || _preview || _pageSwitchHold.IsEnabled || _detailPopup is not null || ToolbarMenuOpen || ShelfHolds || DockHolds) return;
            int delay = _pressedOutside ? 1 : Math.Max(_popupReturnArea is null ? 1 : 50, Settings.CloseDelay);
            _leftAt = Environment.TickCount64;
            _app.Notices?.PanelLeaving(this, true);
            _leave.Stop(); _leave.Interval = TimeSpan.FromMilliseconds(delay); _leave.Start();
        }
    }
    internal void CheckPointerExit(Point screenPoint)
    {
        if (IsHotkeyPinned || Resizing) { _leave.Stop(); return; }
        if (_pointerInside || _preview || _pageSwitchHold.IsEnabled || _detailPopup is not null || MediaSourceButton.ContextMenu?.IsOpen == true || ToolbarMenuOpen || ShelfHolds || DockHolds || _draggingAudioAppKey is not null) { _leave.Stop(); return; }
        if (IslandFromLine && !_expanded) { _leave.Stop(); EndPeek(); return; }
        if (_popupReturnArea is { } area && area.Contains(screenPoint) && !_pressedOutside) return;
        if (_expanded && InsideOpenPanel(screenPoint)) { PointerChanged(true); return; }
        if (_expanded && !_pressedOutside && NearGrips(screenPoint) && Environment.TickCount64 - _leftAt < GripHold) { _leave.Stop(); _leave.Interval = TimeSpan.FromMilliseconds(120); _leave.Start(); return; }
        _leave.Stop(); SetExpanded(false);
    }
    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (_app.Updates.NoticeVersion is not null) _app.OpenUpdateSettings();
        else if (_app.Updates.UpdatedFrom is not null) _app.OpenReleaseNotes();
        else _app.OpenSettings();
    }
    private BackgroundPrices? _prices;
    private void RefreshPrices()
    {
        _prices ??= new BackgroundPrices(cancellation => _app.Prices.RefreshAsync(cancellation: cancellation),
            () => Dispatcher.BeginInvoke(() => { foreach (var panel in _app.Panels) panel.PricesChanged(); }));
        _prices.Start(_app.Lifetime.Token);
    }
    internal void PricesChanged()
    {
        if (Snapshots.Count == 0 || !_firstReadEnded) return;
        _usageBuilt = null; RenderUsage();
    }
    private Task<List<ProviderSnapshot>> LoadSnapshotsAsync(DateTime? historyStart, bool backgroundCompletion, Action<IReadOnlyList<ProviderSnapshot>> progress)
    {
        var settings = _app.DataSettings();
        return Task.Run(() => _app.Usage.RefreshAsync(settings, _app.Lifetime.Token, historyStart, progress, backgroundCompletion));
    }
    private void KeepLastSeen(IReadOnlyList<ProviderSnapshot> round)
    {
        var settings = Settings.Copy();
        var store = _app.LastSeen;
        if (!settings.QuotaWanted) { _app.KeepUsage(store.Clear); return; }
        _app.KeepUsage(() => store.Save(round, settings));
    }
    public async Task RefreshAsync(bool queueIfBusy = true, bool backgroundCompletion = false)
    {
        if (_lead is { } lead) { await lead.RefreshAsync(queueIfBusy, backgroundCompletion); return; }
        if (_refreshing) { if (queueIfBusy) { _refreshRequested = true; _queuedCompletionOnly &= backgroundCompletion; } return; }
        _refreshing = true;
        int round = ++_round; bool whole = false;
        var panels = _app.Panels.ToList();
        foreach (var panel in panels) panel.RenderSyncButton();
        try
        {
            var result = await LoadSnapshotsAsync(panels.Min(panel => panel._historyStart), backgroundCompletion, partial =>
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
                    () =>
                    {
                        if (_round != round || whole) return;
                        var shown = UsageLastSeen.Display(partial, _app.RestoredUsage, false);
                        foreach (var panel in _app.Panels) panel.SetSnapshots(shown, true);
                    }));
            whole = true;
            _app.RestoredUsage = [];
            foreach (var panel in _app.Panels) panel.SetSnapshots(result);
            _app.SnapshotsChanged();
            KeepLastSeen(result);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        finally
        {
            _refreshing = false; _syncAsked = false; foreach (var panel in _app.Panels) panel.FirstReadEnded();
            RestartSyncCycle();
            foreach (var panel in _app.Panels) { panel.RenderUsage(); panel.RenderSyncButton(); }
            if (_refreshRequested)
            {
                var completionOnly = _queuedCompletionOnly;
                _queuedCompletionOnly = true; _refreshRequested = false;
                _ = RefreshAsync(backgroundCompletion: completionOnly);
            }
            else _app.TidyAfterUsageRefresh();
        }
    }

}

public sealed class CornerRadiusAnimation : AnimationTimeline
{
    public CornerRadius To { get; set; }
    public IEasingFunction? EasingFunction { get; set; }
    public override Type TargetPropertyType => typeof(CornerRadius);
    protected override Freezable CreateInstanceCore() => new CornerRadiusAnimation { To = To, EasingFunction = EasingFunction };
    public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock animationClock)
    {
        var from = (CornerRadius)defaultOriginValue;
        var p = animationClock.CurrentProgress ?? 0;
        p = EasingFunction?.Ease(p) ?? p;
        double L(double a, double b) => a + (b - a) * p;
        return new CornerRadius(L(from.TopLeft, To.TopLeft), L(from.TopRight, To.TopRight), L(from.BottomRight, To.BottomRight), L(from.BottomLeft, To.BottomLeft));
    }
}
