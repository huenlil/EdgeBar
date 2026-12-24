using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private void MonitorSettings()
    {
        bool syncing = false;
        var refresh = new List<Action>();
        _refreshReadings = null; _refreshExpanded = null;
        _refreshMonitorSets.Clear();
        void Refresh() { syncing = true; try { foreach (var update in refresh) update(); } finally { syncing = false; } _refreshReadings?.Invoke(); _refreshExpanded?.Invoke(); }
        var roles = KeepPreview(new UniformGrid { Columns = 4, Width = Loc.IsEnglish ? 600 : 440, Margin = new Thickness(0, 6, 0, 6) });
        foreach (var role in Enum.GetValues<MonitorRole>()) roles.Children.Add(SwatchCell(RoleName(role), RoleHelp(role), () => RoleSwatch(role, Refresh), refresh));
        var presets = KeepPreview(new UniformGrid { Columns = 4, Width = 420 });
        foreach (var palette in Enum.GetValues<MonitorPalette>().Where(palette => palette != MonitorPalette.Custom))
        {
            var colors = MonitorThemeColors.For(palette, S.MonitorCustomColors);
            var dots = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var color in new[] { colors.Performance, colors.Memory, colors.Gpu })
                dots.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = UI.Brush(color), Margin = new Thickness(0, 0, 3, 0) });
            var content = new MarkedLine(dots, new BrowserLabel { Text = MonitorColors.Name(palette), TextWrapping = TextWrapping.NoWrap }, 3);
            string help = palette == MonitorPalette.Theme
                ? Loc.S("settingsmonitor.takes_the_colors_of_the_panel")
                : Loc.S("settingsmonitor.sets_every_color_to_the_scheme", MonitorColors.Name(palette));
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = content, GroupName = "MonitorPalette" };
            AutomationProperties.SetName(choice, Loc.S("settingsmonitor.color_preset") + MonitorColors.Name(palette)); AutomationProperties.SetHelpText(choice, help);
            choice.Checked += (_, _) =>
            {
                if (syncing) return;
                Resize(s => { s.MonitorPalette = palette; s.MonitorCustomColors = new() { Base = palette }; }, PanelPage.Monitor);
                Refresh();
            };
            refresh.Add(() => choice.IsChecked = S.MonitorPalette == palette);
            presets.Children.Add(choice);
        }
        Refresh();
        SectionTitle(Loc.S("common.general"));
        string matrixTitle = Loc.S("settingsmonitor.cores_per_matrix_row");
        var matrixCount = NumericControls(matrixTitle, S.CoreMatrixColumns, 0, CoreMatrix.MaxPreferredColumns, 1, "",
            v => Resize(s => s.CoreMatrixColumns = (int)v, PanelPage.Monitor)).Number;
        Group(Row(Loc.S("settingsmonitor.reading_colors"), roles),
            QuickRow(Loc.S("settingsmonitor.presets"), presets),
            GpuChoiceRow(),
            MusicChoice(Loc.S("settingsmonitor.core_display"), S.CoreDisplay,
                [(CoreDisplay.Auto, Loc.S("settingsagenda.auto")), (CoreDisplay.Columns, Loc.S("settingsmonitor.columns")), (CoreDisplay.Matrix, Loc.S("clockface.dot_matrix"))],
                v => Change(s => s.CoreDisplay = v), keepPreview: true,
                help: Loc.S("settingsmonitor.auto_columns_while_there_are_few")),
            Row(matrixTitle, KeepPreview(matrixCount),
                help: () => Loc.S("settingsmonitor.0_for_automatic_applies_to_the")),
            MusicChoice(Loc.S("settingsmonitor.traffic_period"), S.MonitorTrafficPeriod,
                [(TrafficPeriod.Today, TrafficPeriods.Name(TrafficPeriod.Today)), (TrafficPeriod.Day, TrafficPeriods.Name(TrafficPeriod.Day)),
                    (TrafficPeriod.Week, TrafficPeriods.Name(TrafficPeriod.Week)), (TrafficPeriod.Month, TrafficPeriods.Name(TrafficPeriod.Month))],
                v => Change(s => s.MonitorTrafficPeriod = v),
                help: Loc.S("settingsmonitor.matches_windows_data_usage_recent_traffi")),
            MusicChoice(Loc.S("settingsmonitor.memory_and_drives"), S.MonitorShowFree,
                [(false, Loc.S("settingsmonitor.used")), (true, Loc.S("settingsmonitor.free"))],
                v => Change(s => s.MonitorShowFree = v), keepPreview: true,
                help: Loc.S("settingsmonitor.applies_collapsed_and_expanded")));
        CompactMonitorOptions();
        SectionTitle(Loc.S("settingsmonitor.when_expanded"));
        var (chips, sketch) = ExpandedOptions();
        Group(WithSensorStops(WithFrameAccess(chips, () =>
            (S.ExpandedCustomCards && S.ExpandedGridTiles is { } tiles
                ? tiles.Any(tile => tile.Item == ExpandedItem.Frames) : ExpandedOf(S, ExpandedItem.Frames).Visible)
            && !Reading(S, CompactMonitorItems.Frames).Visible)), sketch);
        SectionTitle(Loc.S("settingsmonitor.sources"));
        Group(MusicChoice(Loc.S("settingsmonitor.gpu_usage"), S.MonitorGpuUsage,
            [(GpuUsageSource.Driver, Loc.S("settingsmonitor.gpu_driver")), (GpuUsageSource.Windows, "Windows")], v => Change(s => s.MonitorGpuUsage = v),
            help: Loc.S("settingsmonitor.gpu_driver_matches_nvidia_smi_and")));
    }

    private Action? _refreshStops;
    private FrameworkElement WithSensorStops(FrameworkElement row)
    {
        var lines = new StackPanel();
        void Fill()
        {
            lines.Children.Clear();
            foreach (var stop in Native.SensorGuard.Stops)
            {
                var line = new Grid { Margin = new Thickness(0, 0, 0, 10) };
                line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var notice = TextLine(SensorStops.Notice(stop), 12.5, CautionColor);
                notice.TextWrapping = TextWrapping.Wrap; notice.VerticalAlignment = VerticalAlignment.Center; notice.Margin = new Thickness(0, 0, 12, 0);
                var resume = ActionButton(Loc.S("settingsmonitor.turn_on_again"), () => Native.SensorGuard.Resume(stop));
                resume.ToolTip = Loc.S("settingsmonitor.should_the_pc_freeze_again_edgebar");
                AutomationProperties.SetName(resume, Loc.S("settingsmonitor.turn_on_again_2") + SensorStops.Notice(stop));
                resume.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(resume, 1);
                line.Children.Add(notice); line.Children.Add(resume);
                lines.Children.Add(line);
            }
        }
        Fill();
        _refreshStops = Fill;
        var panel = new StackPanel();
        panel.Children.Add(row); panel.Children.Add(lines);
        return panel;
    }
    private void SensorStopsChanged()
    { if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(() => { if (IsLoaded) _refreshStops?.Invoke(); }); }

    private event Action? FrameAccessChanged;
    private bool _grantingFrames;
    private string? _framesGrantFailure;
    private FrameworkElement WithFrameAccess(FrameworkElement row, Func<bool> wanted)
    {
        var line = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var note = TextLine("", 12.5, CautionColor);
        note.TextWrapping = TextWrapping.Wrap; note.VerticalAlignment = VerticalAlignment.Center; note.Margin = new Thickness(0, 0, 12, 0);
        var grant = ActionButton(Loc.S("settingsmonitor.allow"), () => _ = GrantFrameAccessAsync());
        AutomationProperties.SetName(grant, Loc.S("settingsmonitor.allow_reading_frame_rates"));
        grant.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(grant, 1);
        line.Children.Add(note); line.Children.Add(grant);
        void Update()
        {
            var access = Native.FramePermission.Current();
            line.Visibility = wanted() && access != Native.FrameAccess.Allowed ? Visibility.Visible : Visibility.Collapsed;
            bool missing = access == Native.FrameAccess.Missing;
            note.Text = _grantingFrames ? Loc.S("settingsmonitor.allowing")
                : !missing ? Loc.S("settingsmonitor.allowed_the_frame_rate_shows_after")
                : _framesGrantFailure is { } failure ? Loc.S("settingsmonitor.could_not_allow") + failure
                : Loc.S("settingsmonitor.reading_the_frame_rate_needs_permission");
            note.Foreground = UI.Brush(_framesGrantFailure is not null && missing ? _palette.Negative : !missing ? TextTertiary : CautionColor);
            grant.Visibility = missing && !_grantingFrames ? Visibility.Visible : Visibility.Collapsed;
        }
        Update();
        var panel = new StackPanel();
        panel.Children.Add(row); panel.Children.Add(line);
        panel.Loaded += (_, _) => { FrameAccessChanged -= Update; FrameAccessChanged += Update; Update(); };
        panel.Unloaded += (_, _) => FrameAccessChanged -= Update;
        return panel;
    }
    private void AskFrameAccess()
    {
        if (!_grantingFrames && Native.FramePermission.Current() == Native.FrameAccess.Missing
            && Confirm(Loc.S("settingsmonitor.allow_reading_frame_rates"),
                Loc.S("settingsmonitor.reading_frame_rates_needs_the_user"),
                Loc.S("settingsmonitor.allow"), danger: false))
            _ = GrantFrameAccessAsync();
        else FrameAccessChanged?.Invoke();
    }
    private async Task GrantFrameAccessAsync()
    {
        if (_grantingFrames) return;
        _grantingFrames = true; _framesGrantFailure = null; FrameAccessChanged?.Invoke();
        try { await Native.FramePermission.GrantAsync(); }
        catch (OperationCanceledException) { _framesGrantFailure = Loc.S("settingsmonitor.the_administrator_prompt_timed_out"); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { _framesGrantFailure = ex.Message; }
        finally { _grantingFrames = false; FrameAccessChanged?.Invoke(); }
    }

    private Grid GpuChoiceRow()
    {
        var found = _app.Monitor?.Latest?.Gpus is { Count: > 0 } read ? read.Select(gpu => (gpu.Key, gpu.LegacyKey, gpu.Name, gpu.Luid, gpu.Kind, gpu.NoReadings)).ToList()
            : Native.GpuAdapters.Read().Adapters.Values.Where(adapter => !adapter.Software).OrderBy(adapter => GpuReadings.Rank(adapter.Kind))
                .ThenBy(adapter => adapter.Name, StringComparer.Ordinal).Select(adapter => (adapter.Key, adapter.LegacyKey, Name: (string?)adapter.Name, adapter.Luid, adapter.Kind, NoReadings: false)).ToList();
        var options = new List<(string? Key, string? Name, string Label)> { (null, null, Loc.S("settingsagenda.auto")) };
        options.AddRange(found.Select(gpu => ((string?)gpu.Key, gpu.Name, GpuChoice.Describe(gpu.Name, gpu.Kind) + (gpu.NoReadings ? Loc.S("settingsmonitor.no_reading") : ""))));
        int selected = S.MonitorGpu is not { } saved ? 0 : GpuChoice.Find(found, gpu => (gpu.Key, gpu.LegacyKey, gpu.Name, gpu.Luid), saved, S.MonitorGpuName) is var at and >= 0 ? at + 1 : -1;
        if (selected < 0)
        {
            options.Add((S.MonitorGpu, S.MonitorGpuName, Loc.T($"{S.MonitorGpuName ?? "GPU"}（未连接，暂按自动显示）", $"{S.MonitorGpuName ?? "GPU"} (not connected; showing Auto meanwhile)")));
            selected = options.Count - 1;
        }
        var choice = new ComboBox { Width = 292, Style = (Style)FindResource("SettingsCombo"), ItemsSource = options.Select(option => option.Label).ToList(), SelectedIndex = selected };
        AutomationProperties.SetName(choice, Loc.S("settingsmonitor.gpu")); PopupMotion.Attach(choice);
        choice.SelectionChanged += (_, _) =>
        {
            if (choice.SelectedIndex < 0) return;
            var (key, name, _) = options[choice.SelectedIndex];
            if (key == S.MonitorGpu) return;
            Change(s => { s.MonitorGpu = key; s.MonitorGpuName = name; });
            _app.Monitor?.ShowGpuChoice();
        };
        return Row(Loc.S("settingsmonitor.gpu"), choice, help: () => Loc.S("settingsmonitor.auto_prefers_the_discrete_gpu_and"));
    }

    private StackPanel SwatchCell(string name, string? help, Func<Button> swatch, List<Action> refresh, bool info = false)
    {
        var cell = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Margin = new Thickness(0, 3, 0, 3), ToolTip = info ? null : help };
        Button? shown = null;
        refresh.Add(() =>
        {
            var next = swatch();
            if (shown is not null) cell.Children.Remove(shown);
            cell.Children.Insert(0, next);
            shown = next;
        });
        var label = TextLine(name, 12.5, TextPrimary); label.VerticalAlignment = VerticalAlignment.Center; label.Margin = new Thickness(8, 0, 0, 0);
        cell.Children.Add(info && help is not null ? new HelpHeading(label, HelpIcon(name, () => help, 12)) : label);
        return cell;
    }

    private static void SetSchemeColor(AppSettings settings, MonitorRole role, string? color)
    {
        if (settings.MonitorPalette != MonitorPalette.Custom) settings.MonitorCustomColors = new() { Base = settings.MonitorPalette };
        settings.MonitorCustomColors.Set(role, color);
        settings.MonitorPalette = settings.MonitorCustomColors.Changed ? MonitorPalette.Custom : settings.MonitorCustomColors.Base;
    }

    private Button RoleSwatch(MonitorRole role, Action refreshed)
    {
        string? own = S.MonitorPalette == MonitorPalette.Custom ? S.MonitorCustomColors.Get(role) : null;
        string color = RoleColor(MonitorThemeColors.For(S), role), name = RoleName(role);
        var button = new Button { Style = (Style)FindResource("SettingsColorButton"), Foreground = UI.Brush(color) };
        AutomationProperties.SetName(button, Loc.S("settingsmonitor.color", name));
        AutomationProperties.SetHelpText(button, color + (own is null ? Loc.S("settingsmonitor.default") : ""));
        var popup = new Popup { PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        popup.Child = ColorPicker(own ?? color, own is null, value =>
        {
            popup.IsOpen = false;
            Resize(s => SetSchemeColor(s, role, value.Length > 0 ? value : null), PanelPage.Monitor);
            refreshed();
        });
        TogglePopup(button, popup);
        return button;
    }

    private Button LevelSwatch(MemoryLevel level, Action refreshed)
    {
        bool critical = level == MemoryLevel.Critical;
        string? own = critical ? S.CompactCriticalColor : S.CompactWarningColor;
        string color = critical ? MonitorThemeColors.Critical(S) : MonitorThemeColors.Warning(S), name = LevelName(level);
        var button = new Button { Style = (Style)FindResource("SettingsColorButton"), Foreground = UI.Brush(color) };
        AutomationProperties.SetName(button, Loc.S("settingsmonitor.collapsed_color", name));
        AutomationProperties.SetHelpText(button, color + (own is null ? Loc.S("settingsmonitor.default") : ""));
        var popup = new Popup { PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        popup.Child = ColorPicker(own ?? (critical ? PanelTheme.CriticalDefault : PanelTheme.WarningDefault), own is null, value =>
        {
            popup.IsOpen = false;
            string? chosen = value.Length > 0 ? value : null;
            Change(s => { if (critical) s.CompactCriticalColor = chosen; else s.CompactWarningColor = chosen; });
            refreshed();
        });
        TogglePopup(button, popup);
        return button;
    }

    private static string RoleColor(MonitorColors colors, MonitorRole role) => role switch
    {
        MonitorRole.Power => PowerStyle.For(colors).Draw, MonitorRole.Battery => PowerStyle.For(colors).Normal, _ => colors[role]
    };

    private static string RoleName(MonitorRole role) => role switch
    {
        MonitorRole.Efficiency => Loc.S("settingsmonitor.efficiency_cores"), MonitorRole.Memory => Loc.S("common.memory"), MonitorRole.Gpu => "GPU",
        MonitorRole.Download => Loc.S("common.download"), MonitorRole.Upload => Loc.S("common.upload"), MonitorRole.Storage => Loc.S("common.drives"),
        MonitorRole.Power => Loc.S("powertext.system_power"), MonitorRole.Battery => Loc.S("settingsmonitor.battery"), MonitorRole.Frames => Loc.S("common.frame_rate"), _ => "CPU"
    };
    private static string LevelName(MemoryLevel level) => level == MemoryLevel.Critical ? Loc.S("common.critical") : Loc.S("common.warning_2");

    private static string? RoleHelp(MonitorRole role) => role switch
    {
        MonitorRole.Cpu => Loc.S("settingsmonitor.the_color_of_the_cpu_readings"),
        MonitorRole.Efficiency => Loc.S("settingsmonitor.the_color_of_the_efficiency_cores"),
        _ => null
    };

    private Action? _refreshReadings;
    private readonly List<Action> _refreshMonitorSets = [];
    private void RefreshMonitorSets() { foreach (var update in _refreshMonitorSets) update(); }
    private const double ReadingRowHeight = 53;
    private void CompactMonitorOptions()
    {
        bool syncing = false;
        var refresh = new List<Action>();
        void Refresh() { syncing = true; try { foreach (var update in refresh) update(); RefreshMonitorSets(); } finally { syncing = false; } }
        _refreshReadings = Refresh;
        void Edit(Action<AppSettings> edit) { if (syncing) return; Change(edit); Refresh(); }
        SectionTitle(Loc.S("common.when_collapsed"));

        var rows = new StackPanel();
        foreach (var reading in S.CompactReadings) rows.Children.Add(ReadingRow(reading.Item, rows, refresh, Edit));
        UpdateDividers(rows);
        var headings = ReadingColumns(); headings.Height = 34;
        AddHeadings(headings, new[]
        {
            (Loc.S("settingsmonitor.item"), 2, ""),
            (Loc.S("settingsmonitor.value"), 3, ""),
            (Loc.S("settingsmonitor.show"), 4, "")
        });
        var nameHeading = headings.Children.OfType<FrameworkElement>().First(heading => Grid.GetColumn(heading) == 2);
        nameHeading.HorizontalAlignment = HorizontalAlignment.Left; nameHeading.Margin = new Thickness(6, 0, 6, 0);
        var table = new StackPanel();
        table.Children.Add(headings);
        table.Children.Add(new Border { Child = rows, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 1, 0, 0) });
        var combineToggle = KeepPreview(new CheckBox
        {
            Style = (Style)FindResource("SettingsToggle"),
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        });
        string combineTitle = Loc.S("settingsmonitor.combine_download_upload");
        AutomationProperties.SetName(combineToggle, combineTitle);
        combineToggle.Checked += (_, _) => Edit(s =>
        {
            s.CompactCombineRates = true;
            Reading(s, CompactMonitorItems.Download).Visible = true;
            Reading(s, CompactMonitorItems.Upload).Visible = true;
        });
        combineToggle.Unchecked += (_, _) => Edit(s => s.CompactCombineRates = false);
        refresh.Add(() => combineToggle.IsChecked = S.CompactCombineRates);
        var combineRow = Row(combineTitle, combineToggle, help: () => Loc.S("settingsmonitor.stack_download_and_upload_speeds_in"));

        var combineTotalsToggle = KeepPreview(new CheckBox
        {
            Style = (Style)FindResource("SettingsToggle"),
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        });
        string combineTotalsTitle = Loc.S("settingsmonitor.combine_cumulative_traffic");
        AutomationProperties.SetName(combineTotalsToggle, combineTotalsTitle);
        combineTotalsToggle.Checked += (_, _) => Edit(s =>
        {
            s.CompactCombineTotals = true;
            Reading(s, CompactMonitorItems.DownloadTotal).Visible = true;
            Reading(s, CompactMonitorItems.UploadTotal).Visible = true;
        });
        combineTotalsToggle.Unchecked += (_, _) => Edit(s => s.CompactCombineTotals = false);
        refresh.Add(() => combineTotalsToggle.IsChecked = S.CompactCombineTotals);
        var combineTotalsRow = Row(combineTotalsTitle, combineTotalsToggle, help: () => Loc.S("settingsmonitor.stack_cumulative_download_and_upload_tot"));

        var presets = new UniformGrid { Columns = 2, Width = 196 };
        foreach (var (mode, label, help) in new[]
        {
            (CompactMonitorMode.Full, Loc.S("settingsmonitor.full"), Loc.S("settingsmonitor.shows_every_reading_with_every_figure")),
            (CompactMonitorMode.Brief, Loc.S("settingsmonitor.brief"), Loc.S("settingsmonitor.shows_only_the_cpu_memory_and"))
        })
        {
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = label, GroupName = "CompactMonitorPreset" };
            AutomationProperties.SetName(choice, Loc.S("settingsmonitor.preset") + label); AutomationProperties.SetHelpText(choice, help);
            choice.Checked += (_, _) => { if (!syncing) Edit(s => CompactMonitor.Apply(s.CompactReadings, mode)); };
            refresh.Add(() => choice.IsChecked = CompactMonitor.Preset(S.CompactReadings) == mode);
            presets.Children.Add(choice);
        }
        var quick = QuickRow(Loc.S("settingsmonitor.presets"), presets);
        var customSets = MonitorCustomSetsRow(MonitorPresetScope.Collapsed);
        var levels = KeepPreview(new UniformGrid { Columns = 2, Width = Loc.IsEnglish ? 300 : 220, Margin = new Thickness(0, 6, 0, 6) });
        foreach (var level in new[] { MemoryLevel.Elevated, MemoryLevel.Critical })
            levels.Children.Add(SwatchCell(LevelName(level), LevelHelp(level), () => LevelSwatch(level, Refresh), refresh, info: true));
        var status = Row(Loc.S("settingsmonitor.level_colors"), levels, help: () => Loc.S("settingsmonitor.used_by_the_collapsed_readings_on"));
        Refresh();
        Group(WithFrameAccess(table, () => Reading(S, CompactMonitorItems.Frames).Visible), combineRow, combineTotalsRow, quick, customSets, status);
    }

    private string? PromptMonitorPresetName(string title, string initial, string confirmLabel)
    {
        var (dialog, body) = SyncDialog(title, width: 380);
        string? accepted = null;

        var box = new TextBox
        {
            Style = (Style)FindResource("SettingsField"),
            Height = 32,
            FontSize = 13,
            Padding = new Thickness(8, 0, 8, 0),
            MaxLength = MonitorPresets.MaxNameLength,
            Text = initial
        };
        AutomationProperties.SetName(box, title);
        body.Children.Add(box);

        void Accept()
        {
            string cleaned = MonitorPresets.CleanName(box.Text);
            if (cleaned.Length == 0) return;
            accepted = cleaned;
            dialog.Close();
        }

        var cancel = ActionButton(Loc.S("mainwindow_dock.cancel"), () => dialog.Close());
        cancel.Style = (Style)FindResource("SettingsOutlineButton");
        cancel.IsCancel = true;

        var confirm = ActionButton(confirmLabel, Accept, primary: true);
        confirm.IsEnabled = MonitorPresets.CleanName(box.Text).Length > 0;
        box.TextChanged += (_, _) => confirm.IsEnabled = MonitorPresets.CleanName(box.Text).Length > 0;
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Accept(); }
        };

        foreach (var button in new[] { cancel, confirm })
        {
            button.MinWidth = 84;
            button.Padding = new Thickness(14, 6, 14, 6);
        }
        confirm.Margin = new Thickness(8, 0, 0, 0);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        body.Children.Add(buttons);

        dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        dialog.ShowModal();
        return accepted;
    }

    private void SaveCurrentMonitorPreset()
    {
        if (S.MonitorPresets.Count >= MonitorPresets.MaxPresets) return;
        string suggested = MonitorPresets.DefaultName(S.MonitorPresets, Loc.S("settingsmonitor.custom"));
        if (PromptMonitorPresetName(
                Loc.S("settingsmonitor.save_current_monitor_set"),
                suggested,
                Loc.S("settingsmonitor.save")) is not { } name)
            return;

        Change(s => s.MonitorPresets.Add(MonitorPresets.Capture(s, name)));
        ShowPage(MonitorSettingsPage);
    }

    private void ApplyMonitorPreset(Guid id, MonitorPresetScope scope)
    {
        Resize(s =>
        {
            if (s.MonitorPresets.FirstOrDefault(p => p.Id == id) is { } found)
                MonitorPresets.Apply(s, found, scope);
        }, PanelPage.Monitor);
        ShowPage(MonitorSettingsPage);
    }

    private FrameworkElement MonitorCustomSetsRow(MonitorPresetScope matchScope)
    {
        string saveLabel = Loc.S("settingsmonitor.save_current");
        var saveButton = KeepPreview(ActionButton(saveLabel, SaveCurrentMonitorPreset));
        saveButton.Style = (Style)FindResource("SettingsOutlineButton");
        saveButton.VerticalAlignment = VerticalAlignment.Center;
        bool full = S.MonitorPresets.Count >= MonitorPresets.MaxPresets;
        saveButton.IsEnabled = !full;
        if (full)
        {
            saveButton.ToolTip = Loc.S("settingsmonitor.up_to_custom_sets_can_be", MonitorPresets.MaxPresets);
            ToolTipService.SetShowOnDisabled(saveButton, true);
        }

        string title = Loc.S("settingsmonitor.custom_sets");
        string helpText = Loc.S("settingsmonitor.each_set_saves_both_collapsed_and");
        var header = Row(title, saveButton, help: () => helpText);

        var body = new StackPanel();
        body.Children.Add(header);

        if (S.MonitorPresets.Count == 0)
        {
            var hint = TextLine(
                Loc.S("settingsmonitor.no_custom_sets_saved_yet_configure"),
                12,
                TextTertiary);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(0, 4, 0, 2);
            body.Children.Add(hint);
            return body;
        }

        var wrap = new WrapPanel { Margin = new Thickness(0, 6, -6, 0) };
        foreach (var preset in S.MonitorPresets)
        {
            Guid presetId = preset.Id;
            string presetName = preset.Name;

            var card = KeepPreview(new Border
            {
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(2, 0, 2, 0)
            });

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var applyBtn = new Button
            {
                Content = presetName,
                Style = (Style)FindResource("SettingsLink"),
                Padding = new Thickness(8, 5, 4, 5),
                FontSize = 12.5,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(applyBtn, Loc.S("settingsmonitor.apply_custom_set", presetName));
            applyBtn.Click += (_, _) => ApplyMonitorPreset(presetId, MonitorPresetScope.Both);

            Button? more = null;
            void OpenMenu()
            {
                if (more is null) return;
                var menu = AppMenu(more);

                var applyAll = new MenuItem { Header = Loc.S("settingsmonitor.apply_all_collapsed_expanded") };
                applyAll.Click += (_, _) => ApplyMonitorPreset(presetId, MonitorPresetScope.Both);

                var applyCollapsed = new MenuItem { Header = Loc.S("settingsmonitor.apply_collapsed_only") };
                applyCollapsed.Click += (_, _) => ApplyMonitorPreset(presetId, MonitorPresetScope.Collapsed);

                var applyExpanded = new MenuItem { Header = Loc.S("settingsmonitor.apply_expanded_only") };
                applyExpanded.Click += (_, _) => ApplyMonitorPreset(presetId, MonitorPresetScope.Expanded);

                var overwrite = new MenuItem { Header = Loc.S("settingsmonitor.update_with_current_settings") };
                overwrite.Click += (_, _) =>
                {
                    Change(s =>
                    {
                        int idx = s.MonitorPresets.FindIndex(p => p.Id == presetId);
                        if (idx >= 0) s.MonitorPresets[idx] = MonitorPresets.Capture(s, s.MonitorPresets[idx].Name, presetId);
                    });
                    ShowPage(MonitorSettingsPage);
                };

                var rename = new MenuItem { Header = Loc.S("mainwindow_dock.rename") };
                rename.Click += (_, _) =>
                {
                    if (PromptMonitorPresetName(
                            Loc.S("settingsmonitor.rename_custom_set"),
                            presetName,
                            Loc.S("mainwindow_dock.ok")) is not { } nextName)
                        return;
                    Change(s =>
                    {
                        if (s.MonitorPresets.FirstOrDefault(p => p.Id == presetId) is { } found)
                            found.Name = nextName;
                    });
                    ShowPage(MonitorSettingsPage);
                };

                var delete = new MenuItem { Header = Loc.S("settingsmonitor.delete") };
                delete.Click += (_, _) =>
                {
                    if (!Confirm(
                            Loc.S("settingsmonitor.delete_custom_set"),
                            Loc.S("settingsmonitor.delete_2", presetName),
                            Loc.S("settingsmonitor.delete")))
                        return;
                    Change(s => s.MonitorPresets.RemoveAll(p => p.Id == presetId));
                    ShowPage(MonitorSettingsPage);
                };

                menu.Items.Add(applyAll);
                menu.Items.Add(applyCollapsed);
                menu.Items.Add(applyExpanded);
                menu.Items.Add(new Separator());
                menu.Items.Add(overwrite);
                menu.Items.Add(rename);
                menu.Items.Add(new Separator());
                menu.Items.Add(delete);
                menu.IsOpen = true;
            }

            more = GlyphButton(
                "M 1.9,2 L 2.1,2 M 6.9,2 L 7.1,2 M 11.9,2 L 12.1,2",
                14,
                4,
                Loc.S("settingsmonitor.manage", presetName),
                OpenMenu);
            if (more.Content is Path dots) dots.StrokeThickness = 2.0;
            more.Width = 22;
            more.Height = 22;
            more.Margin = new Thickness(0, 0, 2, 0);

            card.MouseRightButtonUp += (_, e) => { e.Handled = true; OpenMenu(); };
            row.Children.Add(applyBtn);
            row.Children.Add(more);
            card.Child = row;
            wrap.Children.Add(card);

            _refreshMonitorSets.Add(() =>
            {
                bool exact = MonitorPresets.Matches(S, preset, MonitorPresetScope.Both);
                bool partial = !exact && MonitorPresets.Matches(S, preset, matchScope);
                card.SetResourceReference(Border.BackgroundProperty, exact ? "SettingsAccentTint" : "SettingsInset");
                card.SetResourceReference(Border.BorderBrushProperty, exact || partial ? "SettingsAccentText" : "SettingsBorder");
                applyBtn.SetResourceReference(Control.ForegroundProperty, exact || partial ? "SettingsAccentText" : "SettingsTextPrimary");
                card.ToolTip = exact
                    ? Loc.S("settingsmonitor.matches_both_collapsed_and_expanded_sett")
                    : partial
                        ? Loc.T(
                            matchScope == MonitorPresetScope.Collapsed ? "目前收起設定符合此組合（左鍵套用完整組合）" : "目前展開設定符合此組合（左鍵套用完整組合）",
                            matchScope == MonitorPresetScope.Collapsed ? "当前收起设置匹配此组合（左键应用完整组合）" : "当前展开设置匹配此组合（左键应用完整组合）",
                            matchScope == MonitorPresetScope.Collapsed ? "Matches collapsed settings (click to apply full set)" : "Matches expanded settings (click to apply full set)")
                        : Loc.S("settingsmonitor.click_to_apply_all_right_click");
            });
        }

        body.Children.Add(wrap);
        return body;
    }

    private static Grid ReadingColumns()
    {
        var grid = new Grid { Background = Brushes.Transparent };
        foreach (var width in new[] { new GridLength(40), new GridLength(ReadingDot * CompactMonitor.Order.Max(CompactMonitor.Channels) + 3 + 6),
            new GridLength(1, GridUnitType.Star), new GridLength(Loc.IsEnglish ? 76 : 84), new GridLength(64) })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return grid;
    }

    private static string LevelHelp(MemoryLevel level)
    {
        bool critical = level == MemoryLevel.Critical;
        double share = critical ? ReadingLevels.CriticalShare : ReadingLevels.ElevatedShare,
            commit = critical ? MemorySample.CriticalCommit : MemorySample.ElevatedCommit,
            rate = (critical ? ReadingLevels.CriticalRate : ReadingLevels.ElevatedRate) / 1_000_000;
        // The memory commit charge is always named: by its own threshold where it differs from the shares', else as part of memory.
        bool apart = commit != share;
        double cpu = critical ? Temperatures.CpuCritical : Temperatures.CpuWarning, gpu = critical ? Temperatures.GpuCritical : Temperatures.GpuWarning;
        return Loc.T($"占用达到 {share * 100:0}%{(apart ? $"（内存提交量为 {commit * 100:0}%）" : "（内存包括内存提交量）")}、网速达到 {rate:0} MB/s，或 CPU 温度达到 {cpu:0}°C、GPU 温度达到 {gpu:0}°C 时的颜色；硬盘按其自身报告的{(critical ? "临界" : "警告")}温度。",
            $"The color when usage reaches {share * 100:0}%{(apart ? $" ({commit * 100:0}% for the memory commit charge)" : " (for memory, including the commit charge)")}, the network rate reaches {rate:0} MB/s, or the CPU temperature reaches {cpu:0}°C and the GPU's {gpu:0}°C; drives by the {(critical ? "critical" : "warning")} temperature they report.");
    }

    private const double ReadingDot = 10;

    private static string ReadingName(CompactMonitorItems item) => item switch
    {
        CompactMonitorItems.Columns => Loc.S("settingsmonitor.core_columns"), CompactMonitorItems.Memory => Loc.S("common.memory"), CompactMonitorItems.Gpu => "GPU",
        CompactMonitorItems.Download => Loc.S("common.download"), CompactMonitorItems.Upload => Loc.S("common.upload"),
        CompactMonitorItems.DownloadTotal => Loc.S("settingsmonitor.downloaded"), CompactMonitorItems.UploadTotal => Loc.S("settingsmonitor.uploaded"),
        CompactMonitorItems.Storage => Loc.S("common.drives"), CompactMonitorItems.Power => Loc.S("powertext.system_power"),
        CompactMonitorItems.Charge => Loc.S("settingsmonitor.this_pc_s_battery"), CompactMonitorItems.Frames => Loc.S("common.frame_rate"),
        CompactMonitorItems.Battery => Loc.S("common.device_batteries"), _ => "CPU"
    };
    private static CompactReading Reading(AppSettings settings, CompactMonitorItems item) => settings.CompactReadings.First(reading => reading.Item == item);

    private Border ReadingRow(CompactMonitorItems item, StackPanel rows, List<Action> refresh, Action<Action<AppSettings>> edit)
    {
        string name = ReadingName(item);
        var row = ReadingColumns();
        var handle = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
        row.Children.Add(handle);
        var dots = new StackPanel { Orientation = Orientation.Horizontal, Width = row.ColumnDefinitions[1].Width.Value, Background = Brushes.Transparent,
            ToolTip = Loc.S("settingsmonitor.set_under_reading_colors_above") };
        var fills = Enumerable.Range(0, CompactMonitor.Channels(item)).Select(channel =>
            new Ellipse { Width = ReadingDot, Height = ReadingDot, Margin = new Thickness(channel == 0 ? 0 : 3, 0, 0, 0) }).ToArray();
        foreach (var fill in fills) dots.Children.Add(fill);
        refresh.Add(() =>
        {
            var colors = MonitorThemeColors.For(S);
            for (int channel = 0; channel < fills.Length; channel++) fills[channel].Fill = UI.Brush(RoleColor(colors, CompactMonitor.Role(item, channel)));
        });
        var readingName = new MarkedLine(dots, TextLine(name, 13, TextPrimary), 6) { Margin = new Thickness(0, 0, 6, 0) };
        Grid.SetColumn(readingName, 1); Grid.SetColumnSpan(readingName, 2); row.Children.Add(readingName);
        if (CompactFigures.Has(item))
        {
            var menu = FiguresMenu(item, refresh, edit);
            Grid.SetColumn(menu, 2); row.Children.Add(menu);
        }
        if (item == CompactMonitorItems.Frames)
        {
            var menu = FramesPartsMenu(refresh, edit);
            Grid.SetColumn(menu, 2); row.Children.Add(menu);
        }

        bool choice = CompactMonitor.HasValueChoice(item) || item == CompactMonitorItems.Storage;
        var value = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, IsEnabled = choice, IsChecked = item is CompactMonitorItems.Download or CompactMonitorItems.Upload or CompactMonitorItems.DownloadTotal or CompactMonitorItems.UploadTotal or CompactMonitorItems.Power or CompactMonitorItems.Charge or CompactMonitorItems.Battery or CompactMonitorItems.Frames };
        AutomationProperties.SetName(value, Loc.S("settingsmonitor.show_figure") + name);
        if (!choice)
        {
            value.ToolTip = item switch
            {
                CompactMonitorItems.Columns => Loc.S("settingsmonitor.the_core_columns_have_no_figure"),
                CompactMonitorItems.Power => Loc.S("settingsmonitor.system_power_in_w_the_tooltip"),
                CompactMonitorItems.Charge => Loc.S("settingsmonitor.this_pc_s_battery_charge_shown"),
                CompactMonitorItems.Battery => Loc.S("settingsmonitor.choose_which_devices_show_with_or"),
                CompactMonitorItems.Frames => Loc.S("settingsmonitor.the_frames_the_program_in_front"),
                CompactMonitorItems.DownloadTotal or CompactMonitorItems.UploadTotal => Loc.S("settingsmonitor.set_the_period_under_general"),
                _ => Loc.S("settingsmonitor.download_and_upload_always_show_their")
            };
            ToolTipService.SetShowOnDisabled(value, true);
        }
        else
        {
            value.Checked += (_, _) => edit(s => Reading(s, item).ShowValue = true); value.Unchecked += (_, _) => edit(s => Reading(s, item).ShowValue = false);
            refresh.Add(() => value.IsChecked = Reading(S, item).ShowValue);
        }
        Grid.SetColumn(value, 3); row.Children.Add(value);

        var shown = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(shown, Loc.S("settingsmonitor.show_2") + name);
        shown.Checked += (_, _) =>
        {
            bool was = Reading(S, item).Visible;
            edit(s => Reading(s, item).Visible = true);
            if (item == CompactMonitorItems.Frames && !was) AskFrameAccess();
        };
        shown.Unchecked += (_, _) => { edit(s => Reading(s, item).Visible = false); if (item == CompactMonitorItems.Frames) FrameAccessChanged?.Invoke(); };
        refresh.Add(() => shown.IsChecked = Reading(S, item).Visible);
        Grid.SetColumn(shown, 4); row.Children.Add(shown);

        AttachDrag(handle, name, () => rows, ReadingRowHeight, list =>
        {
            var order = list.Children.OfType<Border>().Where(b => b.Tag is CompactMonitorItems).Select(b => (CompactMonitorItems)b.Tag).ToArray();
            Change(s => s.CompactReadings = [.. order.Select(id => Reading(s, id))]);
        });
        return new Border { Child = row, Height = ReadingRowHeight, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0), Tag = item, RenderTransform = new TranslateTransform() };
    }

    private Button FiguresMenu(CompactMonitorItems item, List<Action> refresh, Action<Action<AppSettings>> edit)
    {
        bool drives = item == CompactMonitorItems.Storage;
        string name = ReadingName(item), role = Loc.S("settingsmonitor.figures_shown_for", name);
        const double Wide = 150;
        var select = ActionButton("", () => { });
        var content = new DockPanel();
        var chevron = Chevron(); chevron.Foreground = UI.Brush(TextSecondary); chevron.Margin = new Thickness(8, ChevronDrop.Top, 0, ChevronDrop.Bottom); DockPanel.SetDock(chevron, Dock.Right); content.Children.Add(chevron);
        var summary = TextLine("", 12.5, TextPrimary); summary.VerticalAlignment = VerticalAlignment.Center; summary.TextTrimming = TextTrimming.CharacterEllipsis;
        content.Children.Add(summary);
        select.Content = content; select.Height = 30; select.Width = Wide;
        select.HorizontalAlignment = HorizontalAlignment.Right; select.HorizontalContentAlignment = HorizontalAlignment.Stretch; select.VerticalAlignment = VerticalAlignment.Center;
        select.Padding = new Thickness(9, 0, 9, 0); select.Margin = new Thickness(6, 0, 6, 0);
        select.Background = UI.Brush(_palette.Input); select.BorderBrush = UI.Brush(_palette.InputBorder);
        ToolTipService.SetShowOnDisabled(select, true);
        AutomationProperties.SetName(select, role);

        static string GaugeName(DriveGauge gauge) => gauge == DriveGauge.Activity ? Loc.S("monitorgauges.active_time") : Loc.S("settingsmonitor.usage");
        static string HighestName(DriveGauge gauge) => gauge == DriveGauge.Activity ? Loc.S("settingsmonitor.most_active") : Loc.S("settingsmonitor.fullest");
        string FigureName(string figure) => figure switch
        {
            CompactFigures.Usage or CompactFigures.Space => Loc.S("settingsmonitor.usage"), CompactFigures.Activity => Loc.S("monitorgauges.active_time"), CompactFigures.Vram => Loc.S("settingsmonitor.vram"),
            CompactFigures.Speed => Loc.S("settingsmonitor.read_write"),
            _ => Loc.S("common.temperature")
        };
        refresh.Add(() =>
        {
            var reading = Reading(S, item);
            var figures = string.Join(Loc.S("common.text_4"), CompactFigures.Of(reading).Select(FigureName));
            summary.Text = drives ? (reading.OnlyHighest ? HighestName(reading.Gauge ?? DriveGauge.Space) : string.Join(" ", CompactSources.Of(reading))) + " · " + figures : figures;
            select.IsEnabled = drives || reading.ShowValue;
            select.ToolTip = select.IsEnabled ? role + Loc.S("common.text_7") + summary.Text : Loc.S("settingsmonitor.switch_value_on_first");
        });

        IReadOnlyList<StorageDrive>? listed = _app.Monitor?.Latest?.Storage is { Count: > 0 } latest ? latest : null;
        List<(string Letter, string Label)> Letters()
        {
            var chosen = CompactSources.Of(Reading(S, item));
            var options = new List<(string, string)>();
            foreach (var volume in (listed ?? []).SelectMany(drive => drive.Volumes))
                options.Add((volume.Letter.ToUpperInvariant(), volume.Label.Length > 0 ? volume.Letter + " " + volume.Label : volume.Letter));
            foreach (var letter in chosen.Where(letter => options.All(option => option.Item1 != letter)))
                options.Add((letter, listed is null ? letter : letter + Loc.S("settingsmonitor.not_connected")));
            return [.. options.OrderBy(option => CompactSources.Rank(option.Item1))];
        }

        var menu = new Popup { PlacementTarget = select, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        var items = new StackPanel();
        var list = new ScrollViewer
        {
            Style = (Style)FindResource("SettingsScrollViewer"), Content = items, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var surface = new Border
        {
            Child = list, Width = Wide, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(4)
        };
        menu.Child = surface;
        void Entry(string label, bool on, bool last, string? help, Action toggle, string? blocked = null)
        {
            var line = new DockPanel();
            line.Children.Add(new BrowserLabel
            {
                Text = on ? "" : "", FontFamily = Fonts.Icon, FontSize = 12, Width = 20,
                Foreground = UI.Brush(TextPrimary), VerticalAlignment = VerticalAlignment.Center
            });
            var text = TextLine(label, 12.5, TextPrimary); text.VerticalAlignment = VerticalAlignment.Center; text.TextTrimming = TextTrimming.CharacterEllipsis;
            line.Children.Add(text);
            var entry = ActionButton("", () => { }); entry.Content = line;
            entry.HorizontalContentAlignment = HorizontalAlignment.Stretch; entry.Padding = new Thickness(7, 3, 7, 3);
            entry.IsEnabled = !last && blocked is null;
            entry.ToolTip = last ? Loc.S("settingsmonitor.at_least_one_stays") : blocked ?? help;
            ToolTipService.SetShowOnDisabled(entry, true);
            AutomationProperties.SetName(entry, label); AutomationProperties.SetHelpText(entry, on ? Loc.S("settingsmonitor.chosen") : Loc.S("settingsmonitor.not_chosen"));
            entry.Click += (_, _) => { toggle(); Fill(); };
            items.Children.Add(entry);
        }
        void Header(string text)
        {
            if (items.Children.Count > 0) items.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(4, 3, 4, 2) });
            var header = TextLine(text, 10.5, TextTertiary); header.Margin = new Thickness(8, 2, 8, 1); items.Children.Add(header);
        }
        void Fill()
        {
            items.Children.Clear();
            var reading = Reading(S, item);
            var figures = CompactFigures.Of(reading);
            string? valuesOff = drives && !reading.ShowValue ? Loc.S("settingsmonitor.switch_value_on_first") : null;
            if (drives)
            {
                Header(Loc.S("settingsmonitor.boxes"));
                var gauge = reading.Gauge ?? DriveGauge.Space;
                foreach (var (choice, help) in new[]
                {
                    (DriveGauge.Space, Loc.S("settingsmonitor.the_outline_shows_the_percentage_of")),
                    (DriveGauge.Activity, Loc.S("settingsmonitor.the_outline_shows_the_share_of"))
                })
                    Entry(GaugeName(choice), gauge == choice, false, help, () => edit(s => Reading(s, item).Gauge = choice));
            }
            Header(Loc.S("settingsmonitor.figures"));
            foreach (var figure in CompactFigures.Offered(item))
            {
                bool on = figures.Contains(figure);
                string? help = figure switch
                {
                    CompactFigures.Temperature when drives => Loc.S("settingsmonitor.a_solid_state_drive_s_temperature"),
                    CompactFigures.Temperature => Loc.S("settingsmonitor.shown_under_the_usage_not_shown"),
                    CompactFigures.Vram => Loc.S("settingsmonitor.the_share_of_dedicated_video_memory"),
                    CompactFigures.Speed => Loc.S("settingsmonitor.the_data_the_drive_reads_and"),
                    CompactFigures.Space => Loc.S("settingsmonitor.each_letter_s_share_of_space"),
                    CompactFigures.Activity => Loc.S("settingsmonitor.the_share_of_time_the_drive"),
                    _ => null
                };
                Entry(FigureName(figure), on, on && figures.Count == 1, help, () =>
                {
                    var next = CompactFigures.Of(Reading(S, item)).ToList();
                    if (!next.Remove(figure)) next.Add(figure);
                    edit(s => Reading(s, item).Figures = CompactFigures.Normalize(item, next));
                }, valuesOff);
            }
            Header(Loc.S("settingsmonitor.layout"));
            string? single = figures.Contains(CompactFigures.Vram) ? Loc.S("settingsmonitor.with_vram_chosen_the_figures_always")
                : CompactFigures.Values(figures) < 2 ? drives ? Loc.S("settingsmonitor.available_with_read_write_or_with")
                    : Loc.S("settingsmonitor.available_when_both_usage_and_temperatur") : null;
            foreach (var inLine in new[] { false, true })
            {
                bool on = (reading.FiguresInLine || figures.Contains(CompactFigures.Vram)) == inLine;
                Entry(inLine ? Loc.S("settingsmonitor.one_line") : Loc.S("settingsmonitor.two_lines"), on, false, null,
                    () => edit(s => Reading(s, item).FiguresInLine = inLine), valuesOff ?? single);
            }
            if (!drives) return;
            Header(Loc.S("settingsmonitor.letters"));
            var chosen = CompactSources.Of(reading);
            Entry(Loc.S("settingsmonitor.only_the_highest"), reading.OnlyHighest, false,
                reading.Gauge == DriveGauge.Activity
                    ? Loc.S("settingsmonitor.shows_only_the_most_active_of")
                    : Loc.S("settingsmonitor.shows_only_the_letter_with_the"),
                () => edit(s => Reading(s, item).OnlyHighest = !Reading(s, item).OnlyHighest),
                chosen.Count < 2 && !reading.OnlyHighest ? Loc.S("settingsmonitor.available_with_two_letters_or_more") : null);
            foreach (var (letter, label) in Letters())
            {
                bool on = chosen.Contains(letter);
                Entry(label, on, on && chosen.Count == 1, null, () =>
                {
                    var next = CompactSources.Of(Reading(S, item)).ToList();
                    if (!next.Remove(letter)) next.Add(letter);
                    edit(s => Reading(s, item).Sources = CompactSources.Normalize(item, next));
                });
            }
            if (listed is null)
            {
                var note = TextLine(Loc.S("settingsmonitor.reading_the_drives"), 11.5, TextTertiary); note.Margin = new Thickness(8, 4, 8, 4);
                items.Children.Add(note);
            }
        }
        if (drives && listed is null)
        {
            var reader = new Native.StorageReader();
            reader.Start(false);
            reader.Pending.ContinueWith(_ => Dispatcher.BeginInvoke(() => { listed = reader.Listed; if (menu.IsOpen) Fill(); }));
        }
        select.Click += (_, _) =>
        {
            if (menu.IsOpen) return;
            Fill();
            FitMenuToScreen(select, menu, surface);
            menu.VerticalOffset = 0;
        };
        TogglePopup(select, menu);
        return select;
    }

    private ComboBox FramesPartsMenu(List<Action> refresh, Action<Action<AppSettings>> edit)
    {
        var options = new (string[] Parts, string Label)[]
        {
            ([CompactFrames.Icon], Loc.S("settingsmonitor.program_icon")), ([], Loc.S("settingsmonitor.no_program_icon"))
        };
        var choice = new ComboBox { Width = 150, Height = 30, Style = (Style)FindResource("SettingsCombo"), ItemsSource = options.Select(option => option.Label).ToList(),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0),
            ToolTip = Loc.S("settingsmonitor.shows_the_icon_of_the_program") };
        AutomationProperties.SetName(choice, Loc.S("settingsmonitor.program_icon_before_the_frame_rate")); PopupMotion.Attach(choice);
        bool syncing = false;
        refresh.Add(() =>
        {
            syncing = true;
            try { var parts = CompactFrames.Of(Reading(S, CompactMonitorItems.Frames)); choice.SelectedIndex = Math.Max(0, Array.FindIndex(options, option => option.Parts.SequenceEqual(parts))); }
            finally { syncing = false; }
        });
        choice.SelectionChanged += (_, _) =>
        {
            if (syncing || choice.SelectedIndex < 0) return;
            var parts = options[choice.SelectedIndex].Parts;
            if (parts.SequenceEqual(CompactFrames.Of(Reading(S, CompactMonitorItems.Frames)))) return;
            edit(s => Reading(s, CompactMonitorItems.Frames).Figures = [.. parts]);
        };
        return choice;
    }

    private void MonitorSizeControls()
    {
        var dimensions = new Grid { Margin = new Thickness(0, 8, 0, 0) }; dimensions.ColumnDefinitions.Add(new()); dimensions.ColumnDefinitions.Add(new());
        var width = Dimension(Loc.S("common.width"), S.MonitorWidth, 440, 1200, value => Resize(s => s.MonitorWidth = value, PanelPage.Monitor), out var showWidth); width.Margin = new Thickness(0, 0, 20, 0); dimensions.Children.Add(width);
        var height = Dimension(Loc.S("common.height"), S.MonitorHeight, 140, 400, value => Resize(s => s.MonitorHeight = value, PanelPage.Monitor), out var showHeight); height.Margin = new Thickness(20, 0, 0, 0); Grid.SetColumn(height, 1); dimensions.Children.Add(height);
        Target.Children.Add(dimensions);
        var sizes = KeepPreview(new UniformGrid { Columns = 3, Width = 292 });
        foreach (var size in Enum.GetValues<PanelSize>())
        {
            var (w, h) = MonitorSizes.For(size);
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = PanelSizes.Name(size), GroupName = "MonitorSize", IsChecked = (S.MonitorWidth, S.MonitorHeight) == (w, h) };
            AutomationProperties.SetName(choice, Loc.S("settingsmonitor.system_monitor_quick_size") + PanelSizes.Name(size));
            choice.Checked += (_, _) => { Resize(s => { s.MonitorWidth = w; s.MonitorHeight = h; }, PanelPage.Monitor); showWidth(S.MonitorWidth); showHeight(S.MonitorHeight); };
            sizes.Children.Add(choice);
        }
        QuickSizeRow(sizes);
    }
}
