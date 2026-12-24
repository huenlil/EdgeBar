using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public partial class MainWindow
{
    private MonitorView? _monitorView;
    private string _monitorKey = "";
    private (int Drives, bool Small, int Power, double Width, double Height, int LookGen, string Lang, bool HasBattery, MonitorPalette Palette, MonitorMain Main, bool Temps, CoreDisplay Display, bool Free, int MatrixCols) _lastMonitorCheck;
    private bool _monitorCheckValid;
    private MonitorStrip? _compactStrip;
    private readonly StripPresence _stripPresence = new();
    private readonly StripAdmission _stripAdmission = new();
    private bool _monitorShowing, _monitorShown, _stripShowing, _stripAwaitingData, _monitorFade, _powerPage;

    private void InitializeMonitor()
    {
        HoverZone.IsVisibleChanged += (_, _) => UpdateMonitorDemand();
        PreviewMouseLeftButtonDown += (_, _) => _monitorView?.WindowPressed();
        _app.MonitorUpdated += MonitorUpdated;
        Microsoft.Win32.PowerModeChangedEventHandler powerChanged = (_, e) => { if (e.Mode == Microsoft.Win32.PowerModes.StatusChange) Dispatcher.BeginInvoke(UpdateMonitorDemand); };
        Microsoft.Win32.SystemEvents.PowerModeChanged += powerChanged;
        Closed += (_, _) => { _app.MonitorUpdated -= MonitorUpdated; Microsoft.Win32.SystemEvents.PowerModeChanged -= powerChanged; _app.PresentMonitor(this, false, false); };
    }

    private void UpdateMonitorDemand()
    {
        bool shown = _expanded && IsMonitorPage && IsVisible && !IsSuppressed;
        bool page = shown && !DisplayPower.Unseen;
        bool canRead = IsVisible && !IsSuppressed && !DisplayPower.Unseen;
        bool heldStrip = canRead && !IsIconHidden && StripNeedsSystem && EffectiveStyle != CompactStyle.Line && (_compactStrip is not null || StripAwaits());
        bool strip = heldStrip && !_expanded;
        bool ahead = canRead && !_expanded && EffectiveStyle == CompactStyle.Line && StripNeedsSystem
            && LineIsland is { } island && Settings.ShowsMonitor(island);
        if (!shown)
        {
            if (_monitorShown && _app.Monitor is { } monitor) monitor.HoldProcesses = false;
            _monitorView?.CloseCard();
        }
        _monitorShown = shown;
        bool power = page && _monitorView?.ShowsPower == true;
        _powerPage = power;
        _app.PresentMonitor(this, page, strip || ahead, power, heldStrip || ahead, PageDemand());
        if (page && !_monitorShowing) _monitorView?.Update(_app.Monitor?.Latest ?? WaitingSnapshot, motion: false);
        if (strip && !_stripShowing)
        {
            var latest = _app.Monitor?.Latest;
            _stripAwaitingData = latest is null || !latest.Cpu.HasValue && !latest.Gpu.HasValue;
            UpdateCompactStrips(latest, motion: false);
        }
        _monitorShowing = page; _stripShowing = strip;
        UpdateDevicesDemand();
    }
    private CompactMonitorItems _stripUnavailable;
    private string _stripLayout = "";
    private SensorStates StripSensors => _app.Monitor is { } monitor ? new(monitor.CpuSensor, monitor.GpuSensor, monitor.StorageState, monitor.DriveSensor)
    {
        Power = monitor.PowerSensor == SensorState.None && Native.BatteryProvider.SystemHasBattery && !Native.BatteryProvider.OnMains ? SensorState.Unknown : monitor.PowerSensor,
        Charge = monitor.BatterySensor, Frames = monitor.FramesSensor, DiskActivity = monitor.DiskActivitySensor
    } : SensorStates.Unknown;
    internal bool PageShowsFrames => _monitorView?.ShowsFrames == true;
    internal ExpandedDemand? KeptMonitorDemand => PanelPages.Shown(Settings, PanelPage.Monitor) ? PageDemand() : null;
    internal bool KeptMonitorPower => Settings.ShowsExpanded(ExpandedItem.Power);
    private bool StripAwaits()
    {
        if (!Settings.ShowsMonitor(EffectiveStyle)) return false;
        return _stripAdmission.Awaits(Settings.CompactReadings, _app.Monitor?.Latest, StripSensors);
    }
    private PowerOptions PowerBlockFor(bool animate) => Native.BatteryProvider.SystemHasBattery
        ? new(PowerStyle.For(MonitorThemeColors.For(Settings, Look), Look), BatteryModel.LowPercent, true, Native.BatteryProvider.Quick(), animate)
        : new(PowerStyle.For(MonitorThemeColors.For(Settings, Look), Look), BatteryModel.LowPercent, false, default, animate);
    private static MonitorSnapshot WaitingSnapshot => MonitorSnapshot.Empty(Environment.ProcessorCount, Loc.S("monitorpanel.reading"));

    private bool MonitorMotion => Animates;

    private void MonitorUpdated(MonitorSnapshot snapshot)
    {
        Motion.Enabled = MonitorMotion;
        bool admitted = AdmitStrip(snapshot);
        if (!_expanded)
        {
            if (admitted) return;
            if (_compactStrip is null) { if (EffectiveStyle != CompactStyle.Line) UpdateMonitorDemand(); return; }
            bool snap = _stripAwaitingData && (snapshot.Cpu.HasValue || snapshot.Gpu.HasValue);
            if (snap) _stripAwaitingData = false;
            UpdateCompactStrips(snapshot, !snap && !_islandCovered && MonitorMotion && _app.MemoryPlan.Smoothing != CompactSmoothing.Off); return;
        }
        if (!IsMonitorPage || _monitorView is null) return;
        if (Settings.ExpandedCustomCards)
        {
            if (GridNeedsRebuild(snapshot))
            {
                RenderMonitor(); return;
            }
            _monitorView.Update(snapshot, MonitorMotion); return;
        }
        var sensors = MonitorSensors();
        var check = (sensors.Drives, sensors.Small, sensors.Power, ContentCanvas.Width, ContentCanvas.Height, Look.Generation, Loc.Language,
            Native.BatteryProvider.SystemHasBattery, Settings.MonitorPalette, Settings.MonitorMain, Settings.MonitorTemperatures,
            Settings.CoreDisplay, Settings.MonitorShowFree, Settings.CoreMatrixColumns);
        if (_monitorCheckValid && check == _lastMonitorCheck)
        {
            _monitorView.Update(snapshot, MonitorMotion); return;
        }
        var layout = CurrentMonitorPlan(sensors);
        if (MonitorKey(layout, sensors.Small) != _monitorKey)
        {
            if (BuiltSensors(layout, sensors.Small) != _monitorSensors) _monitorFade = true;
            RenderMonitor(); return;
        }
        _lastMonitorCheck = check; _monitorCheckValid = true;
        _monitorView.Update(snapshot, MonitorMotion);
    }

    private bool AdmitStrip(MonitorSnapshot? snapshot)
    {
        var (hidden, arriving) = UpdateStripAdmission(snapshot);
        if (_expanded || !(_compactStrip is not null || Settings.ShowsMonitor(EffectiveStyle)) || hidden == _stripUnavailable && _stripAdmission.Layout == _stripLayout) return false;
        _stripPresence.Arrive(arriving); RenderCompact();
        return true;
    }
    private (CompactMonitorItems Hidden, CompactMonitorItems Arriving) UpdateStripAdmission(MonitorSnapshot? snapshot)
        => _stripAdmission.Update(snapshot, Settings.CompactReadings, StripSensors);
    private bool StripNeedsSystem => CompactMonitor.Shown(Settings.CompactReadings) != 0;

    private static double MonitorBottom(double height) => height < 170 ? 10 : 16;
    private ExpandedPlan? _monitorPlan;
    private ExpandedPlan CurrentMonitorPlan((int Drives, bool Small, int Power) sensors)
    {
        double height = ContentCanvas.Height;
        var shown = ExpandedMonitor.Shown(Settings.ExpandedReadings);
        return ExpandedLayout.For(shown, ContentCanvas.Width - 2 * _header.ContentSide, height - _header.Row - MonitorBottom(height),
            new ExpandedContent(sensors.Drives, sensors.Power), null, Settings.MonitorMain, _monitorView is not null ? _monitorPlan : null);
    }
    private ExpandedDemand PageDemand() => Settings.ExpandedCustomCards ? GridPageDemand()
        : _monitorPlan is { } plan ? plan.Demand(Settings.MonitorTemperatures)
        : ExpandedMonitor.Demand(ExpandedMonitor.Shown(Settings.ExpandedReadings), Settings.MonitorTemperatures);

    private string MonitorKey(ExpandedPlan plan, bool small) => string.Join("|", plan.Signature, Settings.MonitorPalette, Settings.MonitorPalette == MonitorPalette.Custom ? Settings.MonitorCustomColors.Key : "",
        Settings.MonitorMain, Loc.Language, Look.Generation, Settings.MonitorTemperatures, small, Native.BatteryProvider.SystemHasBattery, Settings.CoreDisplay, Settings.MonitorShowFree, Settings.CoreMatrixColumns);
    private (int Lines, int Columns, bool Small, int Power) _monitorSensors;
    private static (int Lines, int Columns, bool Small, int Power) BuiltSensors(ExpandedPlan plan, bool small)
        => (plan.Steps.StorageLines, plan.Steps.StorageColumns, small, plan.Steps.PowerLines);
    private (int Drives, bool Small, int Power) MonitorSensors()
    {
        var monitor = _app.Monitor;
        int lines = !Settings.ShowsExpanded(ExpandedItem.Storage) || monitor?.StorageState == SensorState.None ? 0
            : monitor?.StorageCount is > 0 and var count ? count : MonitorLayout.MaximumStorageLines * MonitorLayout.MaximumStorageColumns;
        bool both = Settings.ShowsExpanded(ExpandedItem.Cpu) && Settings.ShowsExpanded(ExpandedItem.Gpu);
        bool small = both && (Settings.MonitorMain == MonitorMain.Cpu ? monitor?.GpuSensor != SensorState.None : monitor?.CpuSensor == SensorState.Found);
        int power = !Settings.ShowsExpanded(ExpandedItem.Power) ? 0 : Native.BatteryProvider.SystemHasBattery || StripSensors.Power != SensorState.None ? 1 : 0;
        return (lines, Settings.MonitorTemperatures && small, power);
    }

    private FrameworkElement? MonitorMessage(ExpandedPlan plan)
    {
        if (plan.Kind is not (ExpandedKind.Empty or ExpandedKind.Unavailable)) return null;
        bool none = plan.Kind == ExpandedKind.Empty;
        string title = none ? Loc.S("monitorgridruntime.no_readings_chosen") : Loc.S("monitorpanel.the_chosen_readings_are_not_available");
        string note = none ? Loc.S("monitorpanel.choose_what_the_expanded_page_shows")
            : Loc.S("monitorpanel.you_can_choose_other_readings_in");
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(Label(title, plan.Body + 1, Look.Secondary, HorizontalAlignment.Center));
        panel.Children.Add(Label(note, plan.Caption + .5, Look.Tertiary, HorizontalAlignment.Center, top: 4));
        var open = PillButton(Loc.S("common.open_settings"), primary: false, () => _app.OpenSettingsPage(SettingsWindow.MonitorSettingsPage));
        open.Margin = new Thickness(0, 10, 0, 0); open.HorizontalAlignment = HorizontalAlignment.Center; panel.Children.Add(open);
        AutomationProperties.SetName(panel, title + ". " + note);
        return panel;
    }

    private void RenderMonitor()
    {
        bool shown = MonitorContent.Visibility == Visibility.Visible && _monitorView is not null && MonitorContent.Children.Contains(_monitorView);
        RefreshStatus();
        ShowPageContent(PanelPage.Monitor);
        ModelToolbar.Visibility = Visibility.Collapsed; ApplicationPages.Visibility = Visibility.Collapsed; ClockLabel.Visibility = Visibility.Visible;
        double width = ContentCanvas.Width, height = ContentCanvas.Height;
        if (!double.IsFinite(width) || !double.IsFinite(height)) return;
        ApplyPageHeader(PanelHeader.ForPanel(height));
        MonitorContent.Margin = new Thickness(_header.ContentSide, 0, _header.ContentSide, MonitorBottom(height));
        Motion.Enabled = MonitorMotion;
        bool fade = _monitorFade; _monitorFade = false;
        if (Settings.ExpandedCustomCards)
        {
            _monitorPlan = null;
            RenderMonitorGrid(shown, fade);
            return;
        }
        var sensors = MonitorSensors();
        var layout = CurrentMonitorPlan(sensors);
        var key = MonitorKey(layout, sensors.Small);
        _lastMonitorCheck = (sensors.Drives, sensors.Small, sensors.Power, ContentCanvas.Width, ContentCanvas.Height, Look.Generation, Loc.Language,
            Native.BatteryProvider.SystemHasBattery, Settings.MonitorPalette, Settings.MonitorMain, Settings.MonitorTemperatures,
            Settings.CoreDisplay, Settings.MonitorShowFree, Settings.CoreMatrixColumns);
        _monitorCheckValid = true;
        if (_monitorView is not null && key == _monitorKey && MonitorContent.Children.Contains(_monitorView))
        {
            _monitorPlan = layout;
            _monitorView.ResizeCards(layout);
            return;
        }
        _monitorKey = key; _monitorPlan = layout; _monitorSensors = BuiltSensors(layout, sensors.Small);
        if (_app.Monitor is { } monitor) monitor.HoldProcesses = false;
        var old = shown ? _monitorView : null;
        old?.CloseCard();
        _monitorView = new MonitorView(layout, MonitorThemeColors.For(Settings, Look), Settings.MonitorMain, Settings.MonitorSort,
            SwitchMonitorMain, SortProcesses, hold => { if (_app.Monitor is { } sampler) sampler.HoldProcesses = hold; }, SwitchMonitorGpu,
            Settings.MonitorTemperatures, _monitorSensors.Small, PowerBlockFor(old is null && MonitorMotion && !Resizing), MonitorMessage(layout), Settings.CoreDisplay, Settings.MonitorShowFree, Settings.CoreMatrixColumns);
        if (old is not null) _monitorView.KeepCardScrollFrom(old);
        _monitorView.Update(_app.Monitor?.Latest ?? WaitingSnapshot, motion: false);
        if (_monitorShowing) UpdateMonitorDemand();
        if (old is not null) MonitorCrossfade.Swap(MonitorContent, _monitorView, old, MonitorMotion);
        else
        {
            MonitorContent.Children.Clear(); MonitorContent.Children.Add(_monitorView);
            if (fade && MonitorMotion) _monitorView.BeginAnimation(OpacityProperty, Soft.Fade(.15, 1, Soft.Short));
        }
    }

    private void SortProcesses(ProcessSort sort)
    {
        if (Settings.MonitorSort == sort) return;
        Settings.MonitorSort = sort; _app.PanelSettingsEdited(this);
        foreach (var panel in _app.Panels) panel._monitorView?.SetSort(sort);
    }
    private void SwitchMonitorMain(MonitorMain main)
    {
        if (Settings.MonitorMain == main) return;
        Settings.MonitorMain = main; _app.PanelSettingsEdited(this);
        RefreshMonitorPages();
    }
    private void SwitchMonitorGpu(GpuSample gpu)
    {
        if (Settings.MonitorGpu == gpu.Key) return;
        Settings.MonitorGpu = gpu.Key; Settings.MonitorGpuName = gpu.Name; _app.PanelSettingsEdited(this);
        _app.Monitor?.ShowGpuChoice();
    }
    private void RefreshMonitorPages()
    {
        foreach (var panel in _app.Panels) if (panel._expanded && panel.IsMonitorPage) { panel._monitorFade = true; panel.RenderMonitor(); }
    }
}
