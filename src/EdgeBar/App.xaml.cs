using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

internal enum PanelRefresh { All, MusicPage, InstrumentalTitle, Clipboard, Notices, AgentStrip, PanelOnly, ClickThrough, None }

public partial class App : Application
{
    public App() => InputInk.Register();

    private Mutex? _mutex;
    internal Core.RenderAdapters RenderAdapters { get; private set; } = Core.RenderAdapters.Unknown;
    private EventWaitHandle? _settingsEvent;
    private RegisteredWaitHandle? _listener;
    private TrayIcon? _tray;
    private SettingsWindow? _settingsWindow;
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(400) };
    public AppSettings Settings { get; private set; } = new();
    public SettingsStore Store { get; private set; } = null!;
    public UsageService Usage { get; private set; } = null!;
    internal UsageLastSeen LastSeen { get; private set; } = null!;
    internal IReadOnlyList<ProviderSnapshot> RestoredUsage { get; set; } = [];
    public ProviderSecrets Secrets { get; private set; } = null!;
    public Pricing Prices { get; private set; } = null!;
    public AppUpdates Updates { get; internal set; } = null!;
    internal NoticeCenter Notices { get; private set; } = null!;
    internal AgentCenter Agents { get; private set; } = null!;
    internal MailCenter Mail { get; private set; } = null!;
    internal AgendaCenter Agenda { get; private set; } = null!;
    public MainWindow MainPanel { get; private set; } = null!;
    private readonly Dictionary<string, MainWindow> _otherPanels = [];
    public IEnumerable<MainWindow> Panels => _otherPanels.Values.Prepend(MainPanel);
    public IReadOnlyList<DisplayInfo> Displays { get; private set; } = [];
    private bool _arrangePending;
    internal MediaSessions? Media { get; private set; }
    private MediaSessions? _restingMedia;
    internal event Action? MediaChanged;
    internal LyricsService Lyrics { get; private set; } = null!;
#if ENABLE_CLIPBOARD
    internal ShelfService Shelf { get; private set; } = null!;
    internal Native.DropHelper? DropHelper { get; private set; }
#endif
#if !ENABLE_CLIPBOARD
    internal static void DisableClipboardSettings(AppSettings settings)
    {
        settings.ClipboardPage = false;
        settings.NotchTransfer = false;
        settings.CapsuleTransfer = false;
    }
#endif
    internal WindowDrags WindowDrags { get; private set; } = null!;
    private readonly HashSet<MainWindow> _presentingMedia = [], _presentingSystemAudio = [];
    internal SystemSampler? Monitor { get; private set; }
    internal event Action<MonitorSnapshot>? MonitorUpdated;
    private readonly HashSet<MainWindow> _presentingMonitor = [], _stripMonitor = [];
    private readonly HashSet<MainWindow> _presentingPower = [];
    internal DeviceBatteries? Devices { get; private set; }
    internal DeviceBatteryPace DevicePace { get; } = new();
    private DispatcherTimer? _devicePaceTick;
    internal event Action? DevicesChanged;
    private readonly HashSet<MainWindow> _devicePages = [], _deviceStrips = [];
    private readonly HashSet<MainWindow> _heldStrip = [];
    public CancellationTokenSource Lifetime { get; } = new();
    public bool Exiting { get; private set; }

    static App()
    {
        System.Windows.Controls.ToolTipService.InitialShowDelayProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(120));
        System.Windows.Controls.ToolTipService.BetweenShowDelayProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(400));
        System.Windows.Controls.ToolTipService.ShowDurationProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(20000));
    }

    private WeakReference<DependencyObject>? _toolTipOwner;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.ToolTipOpeningEvent,
            new System.Windows.Controls.ToolTipEventHandler((_, args) => _toolTipOwner = new WeakReference<DependencyObject>((DependencyObject)args.OriginalSource)), true);
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ToolTip), System.Windows.Controls.ToolTip.OpenedEvent, new RoutedEventHandler((sender, _) =>
        {
            var tip = (System.Windows.Controls.ToolTip)sender;
            PanelTheme.Text(tip, tip.PlacementTarget ?? (_toolTipOwner?.TryGetTarget(out var owner) == true ? owner : null));
        }));
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ContextMenu), System.Windows.Controls.ContextMenu.OpenedEvent,
            new RoutedEventHandler((sender, _) => PanelTheme.Text((System.Windows.Controls.ContextMenu)sender, ((System.Windows.Controls.ContextMenu)sender).PlacementTarget)));
        Resources[SystemParameters.VerticalScrollBarWidthKey] = 7.0;
        var suffix = Environment.UserName;
        var eventName = "Local\\EdgeBar.Settings." + suffix;
        _mutex = new Mutex(true, "Local\\EdgeBar.Instance." + suffix, out var first);
        if (DataMover.StartupBlocked(out var error))
        {
            _mutex.Dispose(); _mutex = null;
            Loc.Use(Loc.SystemLanguage());
            string message = error is null
                ? Loc.S("app_xaml.edgebar_is_moving_your_data_and")
                : Loc.S("app_xaml.edgebar_cannot_start_because_it_could", error.Message);
            MessageBox.Show(message, "EdgeBar", MessageBoxButton.OK, error is null ? MessageBoxImage.Information : MessageBoxImage.Warning);
            Shutdown(); return;
        }
        if (!first)
        {
            try { using var existing = EventWaitHandle.OpenExisting(eventName); existing.Set(); } catch (WaitHandleCannotBeOpenedException) { }
            Shutdown(); return;
        }
        SetCurrentProcessExplicitAppUserModelID("EdgeBar.Desktop");
        if (!DataStartup.Load()) { Shutdown(); return; }
        RecordCrashes();
        var folder = DataHome.Root;
        Secrets = new ProviderSecrets(folder);
        CwaSource.KeyProvider = () =>
        {
            try { return Secrets.Read(CwaSource.SecretId); }
            catch { return ""; }
        };
        if (!LoadSettings(folder)) { Shutdown(); return; }
#if !ENABLE_CLIPBOARD
        DisableClipboardSettings(Settings);
#endif
        Native.Direct3D9Block.Install();
        RenderAdapters = Core.RenderAdapters.SharedMemory;
        ReturnFromRule(); Profiles.Keep(Settings);
        SensorGuard.Start(folder);
        DeviceReadStore.Start(folder);
        DeviceReadSwitches.Use(Settings.DeviceChoices);
        DeviceBatteryPaceStore.Start(folder);
        if (Settings.DeviceBatteryEstimates) { EnsureDevicePaceLoaded(); SyncDevicePaceTick(); }
        UseLanguage(); UseFont();
        PanelTheme.Use(Settings);
        ScheduleDaylight();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += SystemThemeChanged;
        if (Store.IsFirstStart) FlushSettings();
        try
        {
            Settings.LaunchAtStartup = StartupRegistration.IsEnabled();
            if (Settings.LaunchAtStartup) StartupRegistration.SetEnabled(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        Prices = new Pricing(folder);
        Updates = new AppUpdates(EdgeBar.Updates.GitHubUpdates.Create(DataHome.Folder(DataPart.Updates)), folder);
        Lyrics = new LyricsService(appleLyricsFile: Path.Combine(folder, "apple-music-lyrics.json"));
        Usage = new UsageService(new DesktopSources(), secrets: Secrets, quotaCache: Path.Combine(folder, ClaudeQuotaCache.FileName),
            cursorPriceCache: Path.Combine(folder, CursorPrices.FileName));
        Notices = new NoticeCenter(this);
        Agents = new AgentCenter(Notices);
        Mail = new MailCenter(this);
        Agenda = new AgendaCenter(DataHome.Folder(DataPart.Agenda), Dispatcher, DataHome.KeptApart(DataPart.Agenda));
        Usage.BackgroundReadFinished += first => Dispatcher.BeginInvoke(() =>
        {
            if (Exiting || MainPanel is not { } panel) return;
            _ = first ? panel.RefreshAsync(backgroundCompletion: true) : panel.RefreshAutomaticallyAsync(queueIfBusy: true, backgroundCompletion: true);
        });
        LastSeen = new UsageLastSeen(Path.Combine(folder, UsageLastSeen.FileName));
        WindowDrags = new WindowDrags();
#if ENABLE_CLIPBOARD
        Shelf = new ShelfService(DataHome.Folder(DataPart.Shelf), Dispatcher, DataHome.KeptApart(DataPart.Shelf))
        {
            CanTrimAfterSave = () => CanTrimBackgroundWork,
        };
        Shelf.Apply(Settings);
        _clipboardNotices = new ClipboardNotices(this);
        Shelf.CopyCaptured += _clipboardNotices.Observe;
#endif
        RowFrames.Use(MemoryPlan);
        MainPanel = new MainWindow(this); MainWindow = MainPanel;
        Displays = Native.Displays.Current(); AssignDisplays();
        Step(MainPanel.Show);
        Step(Notices.ApplySettings);
        Step(() => Agenda.Notices = Notices);
        Step(Mail.ApplySettings);
        Step(InitializeHotkeys);
        Step(() => _dataKey = DataKey());
        Step(ApplyProfileRules);
        Step(StartBackgroundUpdates);
        Step(WarmPowerIfNeeded);
        Step(WarmSettingsWriter);
        Step(ApplyMemoryMode);
        Step(() =>
        {
            DisplayPower.Install(Dispatcher);
            DisplayPower.Changed += UpdateDeviceDemand;
            DisplayPower.Changed += UpdateAudioAppsDemand;
            DisplayPower.Changed += UpdateMonitorSettingsDemand;
            DisplayPower.Changed += OnUnseenChanged;
            DisplayPower.Changed += UpdateRuleTimerForDisplay;
            DisplayPower.Changed += UpdateDisplayPowerForPanels;
            InstallMemorySessionWatch();
#if MEM_BENCH
            MemBench.Install(this);
#endif
        });
        _save.Tick += (_, _) => FlushSettings();
        Step(ApplyTray);
#if ENABLE_CLIPBOARD
        Step(() =>
        {
            DropHelper = Native.DropHelper.StartIfNeeded(Dispatcher);
            if (DropHelper is not null) DropHelper.Message += message => (DropHelper.Owner as EdgeBar.MainWindow)?.HelperDrag(message);
        });
#endif
        Step(() =>
        {
            _settingsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
            _listener = ThreadPool.RegisterWaitForSingleObject(_settingsEvent, (_, _) => Dispatcher.BeginInvoke(ShowFromRelaunch), null, Timeout.Infinite, false);
        });
        Dispatcher.BeginInvoke(() => Step(AfterDataMove), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        _ = DataStartup.CheckParts(Lifetime.Token);
        if (e.Args.Contains("--settings")) OpenSettings();
        else if (Updates.RestartFailed) OpenUpdateSettings();
    }
    private void AfterDataMove()
    {
        if (Exiting) return;
        if (DataMover.TakeResult() is { Cancelled: false } moved)
        {
            if (moved.Reason is "interrupted" or "location-changed")
            {
                string current = moved.Part is { } part ? DataHome.Folder(part) : DataHome.Root;
                string reason = moved.Reason == "interrupted"
                    ? Loc.S("app_xaml.the_last_move_was_interrupted_check")
                    : Loc.S("app_xaml.the_data_location_changed_the_previous");
                MessageBox.Show(Loc.S("app_xaml.current_folder_original_folder_destinati", reason, current, moved.From, moved.To),
                    "EdgeBar", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ShowSettings(false);
            _settingsWindow?.ShowDataMoveResult(moved);
            return;
        }
        if (DataHome.Places.Leftover is not { } leftover) return;
        _ = Task.Run(() =>
        {
            var left = DataMove.DeleteAgain(leftover);
            Dispatcher.BeginInvoke(() =>
            {
                if (DataHome.Places.Leftover != leftover) return;
                try { DataHome.Save(DataHome.Places with { Leftover = left.Count > 0 ? leftover with { Files = left } : null }); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            });
        });
    }
    internal void Step(Action step)
    {
        try { step(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _recordCrash?.Invoke(ex); }
    }
    private Action<object>? _recordCrash;
    private void RecordCrashes()
    {
        var log = Path.Combine(DataHome.Root, "crash.log");
        void Write(object error)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(log)!);
                if (File.Exists(log) && new FileInfo(log).Length > 1_048_576) File.Delete(log);
                File.AppendAllText(log, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] {ApplicationVersion.Current}\n{error}\n\n");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        _recordCrash = Write;
        DispatcherUnhandledException += (_, args) => { Write(args.Exception); args.Handled = !Exiting; };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Write(args.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, args) => { Write(args.Exception); args.SetObserved(); };
    }
    private bool UseFont() { bool changed = Fonts.Use(Settings.UiFont); if (changed) PanelTheme.Outdate(); if (!_fontsPublished) { _fontsPublished = true; Fonts.Publish(Resources); } return changed; }
    private bool _fontsPublished;
    private void UseLanguage()
    {
        Loc.Use(Settings.Language);
        Resources["PinSourceName"] = Loc.S("app_xaml.pin");
        Resources["UnpinSourceName"] = Loc.S("app_xaml.unpin");
    }
    public void OpenSettings() => ShowSettings(false);
    internal void OpenSettingsPage(int page, string? highlightTerm = null) { ShowSettings(false); if (_settingsWindow?.FrontDialog() != true) _settingsWindow?.OpenPageFromOutside(page, highlightTerm); }
    internal void OpenNoticeSource(string key, int page) { OpenSettingsPage(page); _settingsWindow?.RevealNoticeSource(key); }
    internal void NoticeSourcesChanged() => _settingsWindow?.NoticeSourcesChanged();
    internal void OpenWeatherAddCity() { OpenSettingsPage(SettingsWindow.WeatherSettingsPage); _settingsWindow?.OpenWeatherAddCity(); }
    private void ShowFromRelaunch()
    {
        if (Exiting) return;
        SetUserHidden(false); OpenSettings();
    }
    private void ApplyTray()
    {
        if (Settings.ShowTrayIcon && _tray is null)
            _tray = new TrayIcon(MainPanel, OpenSettings, ExitApplication, ToggleHidden, () => UserHidden, ToggleClickThrough, () => Settings.ClickThrough,
                () => Settings.Profiles.Count < 2 ? [] : Settings.Profiles.Select(profile => (Profiles.Name(profile), profile.Id == Settings.CurrentProfile, (Action)(() => ChooseProfile(profile.Id)))).ToList())
            {
                NoticeEntry = () => !Settings.NoticesEnabled ? null
                    : Notices.Paused ? (Loc.S("app_xaml.resume_notices"), () => Notices.Pause(null))
                    : (Loc.S("app_xaml.pause_notices_for_1_hour"), () => Notices.Pause(TimeSpan.FromHours(1))),
                ReleaseMemory = () => ReleaseMemoryNow()
            };
        else if (!Settings.ShowTrayIcon && _tray is not null) { _tray.Dispose(); _tray = null; }
    }
    internal void EndPreviewFromPanel()
    {
        _settingsWindow?.EndPreview();
        foreach (var panel in Panels.ToList()) panel.ResumeAfterPreview();
    }
    internal void OpenUpdateSettings() => ShowSettings(true);
    internal void OpenReleaseNotes() => ShowSettings(false, notes: true);
    private void ShowSettings(bool update, bool notes = false)
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(this);
            _settingsWindow.Closed += (_, _) => { _settingsWindow = null; DirectTextRenderer.ReleaseImages(); RequestTrim(); };
            _settingsWindow.Show();
            if (Store.LoadWarning is { } warning) _settingsWindow.SaveStatus(warning, true);
        }
        if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
        _settingsWindow.FrontDialog();
        if (notes) _ = _settingsWindow.ShowReleaseNotesAsync();
        else if (update) _ = _settingsWindow.ShowUpdateNoticeAsync();
    }
    public void UpdateSettings(AppSettings settings) => UpdateSettings(settings, PanelRefresh.All);
    internal void UpdateSettings(AppSettings settings, PanelRefresh refresh)
    {
        foreach (var previous in Settings.Apps)
        {
            var next = settings.Entry(previous.InstanceId);
            if (previous.SecretRevision != Guid.Empty && (next is null || next.QuotaSource != previous.QuotaSource))
            {
                try { Secrets.Delete(previous.InstanceId); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                { _settingsWindow?.SaveStatus(Loc.S("app_xaml.the_key_file_could_not_be"), true); return; }
            }
        }
        foreach (var removed in Settings.MailAccounts.Where(account => settings.MailAccounts.All(next => next.Id != account.Id)).ToList())
        {
            try { Secrets.Delete(removed.Id); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { NoticeCenter.Log(ex); }
        }
        bool syncEnabled = settings.UsageAutoSync && !Settings.UsageAutoSync;
        var styles = Panels.ToDictionary(panel => panel, panel => panel.PanelSettings.Style);
        bool memoryChanged = settings.MemoryMode != Settings.MemoryMode;
        bool profileChanged = settings.CurrentProfile != Settings.CurrentProfile || settings.ReturnProfile != Settings.ReturnProfile || !settings.Profiles.Select(p => (p.Id, p.Name)).SequenceEqual(Settings.Profiles.Select(p => (p.Id, p.Name)));
        settings.Normalize(); Profiles.Keep(settings);
        var readOff = DeviceLists.ReadOff(settings.DeviceChoices).ToList();
        var resumed = DeviceReadSwitches.Off.Except(readOff, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var device in resumed) DeviceReadStore.Book.Resume(device);
        bool switched = !DeviceReadSwitches.Off.SetEquals(readOff);
        DeviceReadSwitches.Use(settings.DeviceChoices);
        if (switched) Devices?.Refresh();
        if (resumed.Count > 0 || DeviceReadStore.Book.Dirty) ThreadPool.QueueUserWorkItem(_ => DeviceReadStore.Save());
#if !ENABLE_CLIPBOARD
        DisableClipboardSettings(settings);
#endif
        Settings = settings;
        _profileSettings.Clear();
        RefreshHoldingRule();
        if (memoryChanged) ApplyMemoryMode();
        else if (MemoryPlan.WarmAtStart) { WarmMonitor(); WarmPowerIfNeeded(); PageWarm.Start(Dispatcher, Settings); }
        LingerPageExtras();
        StartKeptReadings();
        if (Settings.DeviceBatteryEstimates) EnsureDevicePaceLoaded();
        SyncDevicePaceTick();
        RequestRelease();
        bool languageChanged = Loc.Normalize(settings.Language) != Loc.Language;
        if (languageChanged) UseLanguage();
        UseFont();
        ApplyHotkeys();
        ApplyTray();
        UpdateDeviceDemand();
        PanelTheme.Use(settings);
        ScheduleDaylight();
        AssignDisplays();
#if ENABLE_CLIPBOARD
        Shelf.Apply(ShelfSettings());
        _clipboardNotices?.ApplySettings();
#endif
        UpdateMonitorExtras();
        if (refresh == PanelRefresh.All) ApplyToPanels(styles);
        else if (refresh == PanelRefresh.PanelOnly) foreach (var panel in Panels.ToList()) panel.ApplySettingsKeepingRow();
        else if (refresh == PanelRefresh.ClickThrough) foreach (var panel in Panels.ToList()) panel.ClickThroughChanged();
        else if (refresh != PanelRefresh.None)
            foreach (var panel in Panels.ToList()) panel.RefreshPageSettings(refresh);
        Notices.ApplySettings();
        Mail.ApplySettings();
        Agenda.ApplySettings();
        var dataKey = DataKey(); bool dataChanged = dataKey != _dataKey; _dataKey = dataKey;
        QueueSave();
        CollapsedChanged();
        ApplyProfileRules();
        if (profileChanged) _settingsWindow?.ProfilesChanged();
        if (dataChanged || syncEnabled || languageChanged) _ = MainPanel.RefreshAutomaticallyAsync(queueIfBusy: true);
    }
    internal void CollapsedChanged() => _settingsWindow?.CollapsedChanged();
    internal Dictionary<MainWindow, WindowBehavior> RuleAnswers() => Panels.ToDictionary(panel => panel, panel => panel.RuleAnswer);
    internal void RulesChanged(IReadOnlyDictionary<MainWindow, WindowBehavior> before)
    {
        foreach (var panel in Panels.ToList())
            if (before.TryGetValue(panel, out var answer)) panel.RulesChanged(answer);
    }
    internal void SnapshotsChanged() => _settingsWindow?.QuotasChanged();
    private void SystemThemeChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (Exiting) return;
            if (ShownSettings.Append(Settings).Any(settings => PanelThemes.NormalizeId(settings.PanelTheme) == PanelThemes.SystemId)
                || SystemParameters.HighContrast || Panels.Any(panel => panel.Look.HighContrast)
                || PanelTheme.FollowsWindowsMode(Settings) || Panels.Any(panel => panel is not null && panel.Profile is not null && panel.Look.FollowsWindowsMode(panel.PanelSettings)))
                ApplyPanelTheme(systemChanged: true);
            else _settingsWindow?.PanelThemeChanged(onlyThemePage: true);
        });
    }
    internal void ApplyPanelTheme(bool reload = false, bool systemChanged = false)
    {
        var previous = PanelTheme.Current;
        bool wasHigh = PanelTheme.HighContrast;
        bool changed = PanelTheme.Use(Settings, reload, systemChanged);
        var own = Panels.Where(panel => panel.UseLook(reload, systemChanged)).ToList();
        ScheduleDaylight();
        if (!changed && own.Count == 0) return;
        if (changed && systemChanged && !wasHigh && !PanelTheme.HighContrast && PanelThemes.CarryGradient(previous, PanelTheme.Current, Settings)) QueueSave();
        foreach (var panel in Panels.ToList()) if (changed || own.Contains(panel)) panel.ApplySettings();
        if (changed && !reload) _settingsWindow?.PanelThemeChanged();
    }
    private DispatcherTimer? _daylight;
    internal void ScheduleDaylight()
    {
        var changes = Panels.Where(panel => panel is not null && panel.Profile is not null).Select(panel => panel.Look.NextDaylightChange(panel.PanelSettings)).Append(PanelTheme.NextDaylightChange(Settings));
        if (changes.Where(change => change is not null).Min() is not { } next) { _daylight?.Stop(); return; }
        if (_daylight is null)
        {
            _daylight = new DispatcherTimer(DispatcherPriority.Background);
            _daylight.Tick += (_, _) => { _daylight.Stop(); if (!Exiting) ApplyPanelTheme(systemChanged: true); };
        }
        var wait = next - DateTime.Now;
        _daylight.Interval = TimeSpan.FromMilliseconds(Math.Clamp(wait.TotalMilliseconds + 500, 1000, TimeSpan.FromMinutes(10).TotalMilliseconds));
        _daylight.Stop(); _daylight.Start();
    }
#if ENABLE_CLIPBOARD
    internal void ShelfShareChanged() => _settingsWindow?.ShelfShareChanged();
#endif
    internal void DisplaysChanged()
    {
        if (_arrangePending || Exiting) return;
        _arrangePending = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            _arrangePending = false;
            if (Exiting) return;
            var styles = Panels.ToDictionary(panel => panel, panel => panel.PanelSettings.Style);
            Displays = Native.Displays.Current(); AssignDisplays();
            ApplyToPanels(styles);
#if ENABLE_CLIPBOARD
            StartMedia(); UpdateMonitorExtras(); Shelf.Apply(ShelfSettings()); _clipboardNotices?.ApplySettings();
#else
            StartMedia(); UpdateMonitorExtras();
#endif
            _settingsWindow?.DisplaysChanged();
        });
    }
    internal void AssignDisplays()
    {
        var plan = DisplayLayout.Arrange(Settings.Display, Settings.DisplayMonitors, HoldingRule, Displays.Select(d => (d.Id, d.Primary)).ToList());
        Guid? Shown(string monitor) => plan.ProfileOf(monitor) is { } id && id != Settings.CurrentProfile && Profiles.Find(Settings, id) is not null ? id : null;
        MainPanel.Display = Displays.FirstOrDefault(d => d.Id == plan.Main);
        MainPanel.Profile = Shown(plan.Main); MainPanel.UseLook();
        if (plan.Hidden != RuleHidesAll) { RuleHidesAll = plan.Hidden; if (MainPanel.IsLoaded) MainPanel.UserHiddenChanged(); }
        foreach (var id in _otherPanels.Keys.Except(plan.Others).ToList())
        { var panel = _otherPanels[id]; _otherPanels.Remove(id); panel.Retire(); }
        if (!MainPanel.IsLoaded) return;
        foreach (var id in plan.Others)
        {
            var display = Displays.First(d => d.Id == id);
            if (_otherPanels.TryGetValue(id, out var panel)) { panel.Display = display; panel.Profile = Shown(id); panel.UseLook(); continue; }
            panel = new MainWindow(this, MainPanel) { Display = display, Profile = Shown(id) };
            panel.UseLook();
            _otherPanels[id] = panel; panel.Show();
        }
    }
    internal void StartMedia()
    {
        bool wanted = ShownSettings.Any(settings => settings.MediaWanted);
        if (wanted && Media is null)
        {
            var kept = _restingMedia; _restingMedia = null;
            Media = kept ?? new MediaSessions(Dispatcher) { Ignored = Settings.IgnoredMediaApps };
            UseMediaPlan(Media, MemoryPlan); Media.Changed += RaiseMediaChanged; Media.SetPresentationActive(_presentingMedia.Count > 0, _presentingSystemAudio.Count > 0);
            if (kept is null) _ = Media.StartAsync(); else Dispatcher.BeginInvoke(() => { if (ReferenceEquals(Media, kept)) RaiseMediaChanged(); });
        }
        else if (!wanted && Media is not null)
        {
            Media.Changed -= RaiseMediaChanged; Media.SetPresentationActive(false, false);
            _restingMedia = Media; Media = null; RaiseMediaChanged();
        }
        if (Settings.AppleMusicFullControl && Media is { AppleMusicFullControl: false } media) media.EnableAppleMusicFullControl();
        if (Media is not null) { Media.Ignored = Settings.IgnoredMediaApps; Media.SystemStandIn = ShownSettings.Any(settings => settings.EqualizerAlwaysShown); }
    }
    private void RaiseMediaChanged() => MediaChanged?.Invoke();
    internal AudioAppsMonitor? AudioApps { get; private set; }
    internal event Action? AudioAppsChanged;
    private readonly HashSet<MainWindow> _audioAppsWatch = [], _audioAppsDetailed = [];

    internal void PresentAudioApps(MainWindow panel, bool active, bool detailed)
    {
        if (active) _audioAppsWatch.Add(panel); else _audioAppsWatch.Remove(panel);
        if (detailed) _audioAppsDetailed.Add(panel); else _audioAppsDetailed.Remove(panel);
        UpdateAudioAppsDemand();
    }
    private void UpdateAudioAppsDemand()
    {
        bool active = !Exiting && !DisplayPower.Unseen && (_audioAppsWatch.Count > 0 || _audioAppsDetailed.Count > 0);
        bool detailed = !Exiting && !DisplayPower.Unseen && _audioAppsDetailed.Count > 0;
        if (AudioApps is null && !active) return;
        if (AudioApps is null)
        {
            AudioApps = new AudioAppsMonitor(Dispatcher);
            AudioApps.Changed += RaiseAudioAppsChanged;
        }
        AudioApps.SetDemand(active, detailed);
    }
    private void RaiseAudioAppsChanged() => AudioAppsChanged?.Invoke();

    internal void PresentMedia(MainWindow panel, bool active, bool system)
    {
        if (active) _presentingMedia.Add(panel); else _presentingMedia.Remove(panel);
        if (system) _presentingSystemAudio.Add(panel); else _presentingSystemAudio.Remove(panel);
        Media?.SetPresentationActive(_presentingMedia.Count > 0, _presentingSystemAudio.Count > 0);
    }
    internal void PresentMonitor(MainWindow panel, bool page, bool strip, bool power = false, bool heldStrip = false, ExpandedDemand? demand = null)
    {
        if (page) { _presentingMonitor.Add(panel); _pageDemands[panel] = demand ?? EveryDemand; } else { _presentingMonitor.Remove(panel); _pageDemands.Remove(panel); }
        if (power) _presentingPower.Add(panel); else _presentingPower.Remove(panel);
        if (strip) _stripMonitor.Add(panel); else _stripMonitor.Remove(panel);
        if (strip || heldStrip) _heldStrip.Add(panel); else _heldStrip.Remove(panel);
        LingerPageExtras();
        ApplyMonitorDemand(lingered: false);
    }
    private const ExpandedDemand EveryDemand = (ExpandedDemand)511;
    private readonly Dictionary<MainWindow, ExpandedDemand> _pageDemands = [];
    private ExpandedDemand _lastPageDemand;
    private bool _monitorSettingsDrives;
    private bool FindDrivesForLayout => _monitorSettingsDrives && !DisplayPower.Unseen;
    internal void WatchMonitorGridDrives(bool open)
    {
        if (_monitorSettingsDrives == open) return;
        _monitorSettingsDrives = open;
        ApplyMonitorDemand(lingered: false);
    }
    private void UpdateMonitorSettingsDemand()
    {
        if (_monitorSettingsDrives) ApplyMonitorDemand(lingered: false);
    }
    private ExpandedDemand PageDemand()
    {
        if (_presentingMonitor.Count > 0)
        {
            var all = ExpandedDemand.None;
            foreach (var panel in _presentingMonitor) all |= _pageDemands.GetValueOrDefault(panel, EveryDemand);
            return all;
        }
        return _pageExtras ? _lastPageDemand : ExpandedDemand.None;
    }
    private void ApplyMonitorDemand(bool lingered)
    {
        var pageDemand = PageDemand();
        bool listing = _presentingMonitor.Count > 0 && (pageDemand & ExpandedDemand.Processes) != 0;
        bool wanted = pageDemand != ExpandedDemand.None || _stripMonitor.Count > 0 || FindDrivesForLayout;
        if (Exiting || Monitor is null && !wanted) return;
        Monitor ??= CreateMonitor();
        UpdateMonitorExtras();
        Monitor.SetDemand(wanted, MemoryPlan.ReadingSeconds(_presentingMonitor.Count > 0), listing, immediate: lingered);
    }
    private SystemSampler CreateMonitor()
    {
        var monitor = new SystemSampler(Dispatcher, () => (Settings.MonitorGpu, Settings.MonitorGpuName));
        monitor.UsePlan(MemoryPlan);
        monitor.Updated += snapshot => MonitorUpdated?.Invoke(snapshot);
        monitor.GpuKeyUpgraded += (old, key) => { if (Settings.MonitorGpu == old) { Settings.MonitorGpu = key; QueueSave(); } };
        return monitor;
    }
    internal void PresentDevices(MainWindow panel, bool page, bool strip)
    {
        if (page) _devicePages.Add(panel); else _devicePages.Remove(panel);
        if (strip) _deviceStrips.Add(panel); else _deviceStrips.Remove(panel);
        UpdateDeviceDemand();
    }
    private void UpdateDeviceDemand()
    {
        var demand = _devicePages.Count + _deviceStrips.Count > 0 || _deviceSettings && !DisplayPower.Off ? DeviceDemand.Watch : DeviceDemand.None;
        if (Exiting || Devices is null && demand == DeviceDemand.None) return;
        if (Devices is null) { EnsureDevicePaceLoaded(); Devices = new DeviceBatteries(Dispatcher); Devices.UsePlan(MemoryPlan); Devices.Changed += DeviceBatteriesChanged; _deviceNotices = new DeviceNotices(this); }
        Devices.SetDemand(demand);
    }
    private bool _devicePaceLoaded;
    private void EnsureDevicePaceLoaded()
    {
        if (_devicePaceLoaded) return;
        _devicePaceLoaded = true;
        DevicePace.Load(DeviceBatteryPaceStore.Read(), DateTimeOffset.UtcNow);
    }
    private void UpdateDisplayPowerForPanels()
    {
        if (Exiting) return;
        foreach (var panel in Panels.ToList()) panel.OnDisplayPowerChanged();
    }
    private bool _deviceSettings;
    private DeviceNotices? _deviceNotices;
#if ENABLE_CLIPBOARD
    private ClipboardNotices? _clipboardNotices;
#endif
    internal void WatchDevicesForSettings(bool open) { _deviceSettings = open; UpdateDeviceDemand(); }
    private void DeviceBatteriesChanged()
    {
        if (Devices is { } devices && Settings.DeviceChoices.Count > 0 && DeviceLists.Adopt(devices.All, Settings.DeviceChoices) is { } adopted)
        {
            Settings.DeviceChoices = adopted;
            _profileSettings.Clear();
            DeviceReadSwitches.Use(Settings.DeviceChoices);
            QueueSave();
        }
        if (Settings.DeviceBatteryEstimates && Devices is { } paceDevices)
        {
            DevicePace.Observe(paceDevices.Showing, DateTimeOffset.UtcNow);
            if (DevicePace.Dirty) ThreadPool.QueueUserWorkItem(_ => DeviceBatteryPaceStore.Save(DevicePace));
        }
        if (Devices is { } read) _deviceNotices?.Observe(read);
        DevicesChanged?.Invoke();
    }
    internal void SyncDevicePaceTick()
    {
        if (!Settings.DeviceBatteryEstimates) { _devicePaceTick?.Stop(); DevicePace.Pause(); return; }
        if (_devicePaceTick is null)
        {
            _devicePaceTick = new DispatcherTimer(DispatcherPriority.Background) { Interval = DeviceBatteryPace.TickEvery };
            _devicePaceTick.Tick += DevicePaceTick;
        }
        if (!_devicePaceTick.IsEnabled) _devicePaceTick.Start();
    }
    private void DevicePaceTick(object? sender, EventArgs e)
    {
        if (!Settings.DeviceBatteryEstimates || Devices is not { } devices) return;
        if (devices.Demand != DeviceDemand.Watch) { DevicePace.Pause(); return; }
        DevicePace.Observe(devices.Showing, DateTimeOffset.UtcNow);
        if (DevicePace.Dirty) ThreadPool.QueueUserWorkItem(_ => DeviceBatteryPaceStore.Save(DevicePace));
    }
    internal void ClearDevicePace()
    {
        _devicePaceLoaded = true;
        DevicePace.Clear();
        DeviceBatteryPaceStore.Erase();
    }
    private DispatcherTimer? _pageLinger;
    private bool _pageExtras, _pagePower, _pageFrames;
    private void LingerPageExtras()
    {
        if (_presentingMonitor.Count > 0)
        {
            _pageLinger?.Stop();
            _lastPageDemand = PageDemand();
            _pageExtras = true; _pagePower = _presentingPower.Count > 0; _pageFrames = _presentingMonitor.Any(panel => panel.PageShowsFrames);
            _keptReadingsAway = false;
            return;
        }
        if (!_pageExtras) return;
        var plan = MemoryPlan;
        if (!plan.LingerExtras || Exiting) { _pageLinger?.Stop(); _pageExtras = false; return; }
        if (KeepsPageReadings) { _pageLinger?.Stop(); return; }
        if (_pageLinger is null)
        {
            _pageLinger = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
            _pageLinger.Tick += (_, _) => { _pageLinger.Stop(); _pageExtras = false; ApplyMonitorDemand(lingered: true); };
        }
        if (!_pageLinger.IsEnabled) { _pageLinger.Interval = plan.ReadingsLinger; _pageLinger.Start(); }
    }
    internal void UpdateMonitorExtras()
    {
        bool page = _presentingMonitor.Count > 0 || _pageExtras;
        bool strip = _stripMonitor.Count > 0;
        if (!page && !strip && !FindDrivesForLayout && Monitor is { Resting: false }) return;
        var rows = _heldStrip.Select(panel => panel.PanelSettings).Distinct().ToList();
        var held = rows.Aggregate(CompactMonitorItems.None, (items, settings) => items | Core.CompactMonitor.Shown(settings.CompactReadings));
        var shown = strip ? _stripMonitor.Select(panel => panel.PanelSettings).Distinct().Aggregate(CompactMonitorItems.None, (items, settings) => items | Core.CompactMonitor.Shown(settings.CompactReadings)) : CompactMonitorItems.None;
        bool Heat(CompactMonitorItems item, CompactMonitorItems among) => (among & item) != 0 && rows.Any(settings => settings.CompactReadings.FirstOrDefault(reading => reading.Item == item) is { } reading
            && reading.ShowValue && CompactFigures.Shows(reading, CompactFigures.Temperature));
        bool stripDrives = (shown & CompactMonitorItems.Storage) != 0;
        bool stripActivity = _stripMonitor.Any(panel => panel.PanelSettings.CompactReadings.Any(reading => reading.Item == CompactMonitorItems.Storage && reading.Visible
            && (reading.ShowValue && (CompactFigures.Shows(reading, CompactFigures.Speed) || CompactFigures.Shows(reading, CompactFigures.Activity)) || reading.Gauge == DriveGauge.Activity)));
        if (Monitor is not null) { Monitor.GpuUsage = Settings.MonitorGpuUsage; Monitor.TrafficPeriod = Settings.MonitorTrafficPeriod; }
        var pageDemand = PageDemand();
        bool Page(ExpandedDemand what) => page && (pageDemand & what) != 0;
        Monitor?.SetReads((held & (CompactMonitorItems.Columns | CompactMonitorItems.Cpu)) != 0 || Page(ExpandedDemand.Cpu),
            (held & CompactMonitorItems.Memory) != 0 || Page(ExpandedDemand.Memory),
            (held & (CompactMonitorItems.Download | CompactMonitorItems.Upload | CompactMonitorItems.DownloadTotal | CompactMonitorItems.UploadTotal)) != 0 || Page(ExpandedDemand.Network));
        Monitor?.SetExtras(Page(ExpandedDemand.Temperatures) || Heat(CompactMonitorItems.Cpu, held) || Heat(CompactMonitorItems.Gpu, held),
            Page(ExpandedDemand.Storage) || stripDrives || FindDrivesForLayout,
            Page(ExpandedDemand.Storage) && Page(ExpandedDemand.Temperatures) || Heat(CompactMonitorItems.Storage, shown),
            (_presentingPower.Count > 0 || _pageExtras && _pagePower) && Page(ExpandedDemand.Power) && PowerKnownToExist || (shown & CompactMonitorItems.Power) != 0,
            (shown & CompactMonitorItems.Charge) != 0,
            (shown & CompactMonitorItems.Frames) != 0 || Page(ExpandedDemand.Frames) && (_presentingMonitor.Any(panel => panel.PageShowsFrames) || _pageExtras && _pageFrames),
            Page(ExpandedDemand.Gpu) || (shown & CompactMonitorItems.Gpu) != 0 || Page(ExpandedDemand.Processes),
            Page(ExpandedDemand.Storage) || stripActivity);
    }
    private bool PowerKnownToExist => Monitor is null || Monitor.PowerSensor != SensorState.None || Monitor.BatterySensor != SensorState.None || Native.BatteryProvider.SystemHasBattery;
    private void WarmSettingsWriter()
    {
        var copy = Settings.Copy();
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => ThreadPool.QueueUserWorkItem(_ =>
        {
            try { copy.Normalize(); System.Text.Json.JsonSerializer.SerializeToNode(copy); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(ex); }
        }));
    }
    private bool LoadSettings(string folder)
    {
        var store = new SettingsStore(folder);
        while (true)
        {
            try { Settings = store.Load(); Store = store; return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Loc.Use(Loc.SystemLanguage());
                string text = ex is SettingsKeepException keep
                    ? Loc.S("app_xaml.the_settings_file_cannot_be_read", keep.FilePath, keep.Reason.Message, keep.Message)
                    : Loc.S("app_xaml.the_settings_file_cannot_be_opened", store.FilePath, ex.Message);
                if (MessageBox.Show(text, "EdgeBar", MessageBoxButton.RetryCancel, MessageBoxImage.Warning, MessageBoxResult.Retry) != MessageBoxResult.Retry) return false;
            }
        }
    }
    public void QueueSave() { _save.Stop(); _save.Start(); }
    private Task _writing = Task.CompletedTask;
    public void FlushSettings()
    {
        _save.Stop();
        Profiles.Keep(Settings);
        string text = Store.Serialize(Settings);
        _writing = _writing.ContinueWith(_ =>
        {
            string? error = null;
            try { Store.Write(text); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error = Loc.S("app_xaml.saving_failed_check_the_permissions_of"); }
            if (error is not null || _settingsWindow is not null)
                Dispatcher.BeginInvoke(() => { if (error is null) _settingsWindow?.SaveStatus(""); else _settingsWindow?.SaveStatus(error, true); });
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }
    private Task _keepingUsage = Task.CompletedTask;
    internal void KeepUsage(Action work)
        => _keepingUsage = _keepingUsage.ContinueWith(_ =>
        {
            try { work(); } catch (Exception ex) when (ex is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(ex); }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    private void FinishWriting() { try { Task.WaitAll([_writing, _keepingUsage], TimeSpan.FromSeconds(5)); } catch (AggregateException) { } }
    public void ExitApplication()
    {
        if (Exiting) return;
        Exiting = true; Lifetime.Cancel(); _settingsWindow?.RememberSize(); FlushSettings(); Notices?.Flush(); Agenda?.Flush();
        _settingsWindow?.Hide();
        var panels = Panels.ToList();
        int waiting = panels.Count;
        var fallback = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(EdgeBar.MainWindow.PowerOffLength(Settings.AnimationDuration) + 500) };
        bool done = false;
        void End() { if (done) return; done = true; fallback.Stop(); FinishWriting(); Shutdown(); }
        fallback.Tick += (_, _) => End();
        fallback.Start();
        foreach (var panel in panels) panel.PowerOff(() => { if (--waiting <= 0) End(); });
        if (panels.Count == 0) End();
    }
    internal void InstallUpdate()
    {
        if (Updates.PrepareRestart(() => { FinishWriting(); Profiles.Keep(Settings); Store.Save(Settings); })) ExitApplication();
    }
    protected override void OnExit(ExitEventArgs e)
    {
        Exiting = true; Lifetime.Cancel(); Mail?.Dispose(); Notices?.Dispose(); Agenda?.Dispose(); if (_save.IsEnabled) FlushSettings(); _trim?.Stop(); _release?.Stop(); RequestGate.Flush(); FinishWriting(); StopBackgroundUpdates();
#if MEM_BENCH
        MemBench.Uninstall();
#endif
        DisplayPower.Uninstall(); UninstallMemorySessionWatch(); Microsoft.Win32.SystemEvents.UserPreferenceChanged -= SystemThemeChanged; _tray?.Dispose(); DisposeHotkeys(); WindowDrags?.Dispose(); _listener?.Unregister(null); _settingsEvent?.Dispose();
#if ENABLE_CLIPBOARD
        DropHelper?.Dispose();
        if (Shelf is not null) { if (_clipboardNotices is not null) Shelf.CopyCaptured -= _clipboardNotices.Observe; Shelf.Exit(); Shelf.Dispose(); }
#endif
        Media?.Dispose(); _restingMedia?.Dispose(); AudioApps?.Dispose(); Monitor?.Dispose(); SensorGuard.Finish(); Devices?.Dispose(); DeviceReadStore.Finish();
        DeviceBatteryPaceStore.Finish(DevicePace);
        Lyrics?.Dispose(); Prices?.Dispose(); _mutex?.Dispose(); base.OnExit(e);
    }
    [DllImport("shell32", CharSet = CharSet.Unicode)] private static extern int SetCurrentProcessExplicitAppUserModelID(string id);
}
