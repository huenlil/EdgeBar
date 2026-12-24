using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public partial class SettingsWindow
{
    internal const int DevicesSettingsPage = 12;
    private const double DeviceRowHeight = 56;

    private void DevicesSettings()
    {
        var holder = new Border();
        holder.Loaded += (_, _) => _app.WatchDevicesForSettings(true);
        holder.Unloaded += (_, _) => _app.WatchDevicesForSettings(false);
        if (!_devicesClosing)
        {
            _devicesClosing = true;
            _app.DevicesChanged += RefreshDeviceRows;
            Closed += (_, _) => { _app.DevicesChanged -= RefreshDeviceRows; _app.WatchDevicesForSettings(false); };
        }
        Target.Children.Add(holder);

        SectionTitle(Loc.S("common.when_collapsed"));
        _devicePreview = new Border { Height = 96, CornerRadius = new CornerRadius(8), Background = UI.Brush(Inset), BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 12) };
        Target.Children.Add(_devicePreview);
        FillDevicePreview();
        Group(Toggle(Loc.S("settingsdevices.show_figures"), S.DeviceFigures, value => { Change(s => s.DeviceFigures = value); FillDevicePreview(); }));

        SectionTitle(Loc.S("settingsdevices.battery_thresholds"));
        var warning = new ComboBox { Width = 110, Style = (Style)FindResource("SettingsCombo") };
        var low = new ComboBox { Width = 110, Style = (Style)FindResource("SettingsCombo"), ItemsSource = Devices.LowChoices.Select(percent => $"{percent}%").ToList(),
            SelectedIndex = Math.Max(0, Devices.LowChoices.ToList().IndexOf(S.DeviceLowPercent)) };
        bool filling = false;
        void FillWarning()
        {
            filling = true;
            var choices = Devices.WarningChoices.Where(percent => percent > S.DeviceLowPercent).ToList();
            warning.ItemsSource = choices.Select(percent => $"{percent}%").ToList();
            warning.SelectedIndex = Math.Max(0, choices.IndexOf(S.DeviceWarningPercent));
            filling = false;
        }
        FillWarning();
        AutomationProperties.SetName(warning, Loc.S("settingsdevices.warning_threshold")); PopupMotion.Attach(warning);
        AutomationProperties.SetName(low, Loc.S("settingsdevices.critical_threshold")); PopupMotion.Attach(low);
        warning.SelectionChanged += (_, _) =>
        {
            if (filling || warning.SelectedIndex < 0) return;
            int percent = Devices.WarningChoices.Where(choice => choice > S.DeviceLowPercent).ElementAt(warning.SelectedIndex);
            Change(s => s.DeviceWarningPercent = percent);
            FillDevicePreview();
        };
        low.SelectionChanged += (_, _) =>
        {
            if (low.SelectedIndex < 0) return;
            Change(s => { s.DeviceLowPercent = Devices.LowChoices[low.SelectedIndex]; s.Normalize(); });
            FillWarning(); FillDevicePreview();
        };
        Group(Row(Loc.S("settingsdevices.warning_threshold"), warning, help: () => Loc.S("settingsdevices.at_or_under_this_level_a")),
            Row(Loc.S("settingsdevices.critical_threshold"), low, help: () => Loc.S("settingsdevices.at_or_under_this_level_a_2")));
        Group(EstimatesRow());

        SectionTitle(Loc.S("settingsdevices.notices"));
        int charged = DeviceArrivals.ChargedPercent;
        Group([
            Toggle(Loc.S("settingsdevices.notify_when_a_device_connects"), S.DeviceConnectNotice, v => Change(s => s.DeviceConnectNotice = v),
                help: Loc.S("settingsdevices.when_a_device_connects_its_name")),
            Toggle(Loc.S("settingsdevices.battery_notices"), S.DeviceBatteryNotice, v => Change(s => s.DeviceBatteryNotice = v),
                help: Loc.S("settingsdevices.when_a_charging_device_reaches_or", charged))]);

        SectionTitle(Loc.S("devicenotices.devices"));
        var headings = DeviceColumns(); headings.Height = 34;
        AddHeadings(headings, new[]
        {
            (Loc.S("common.name"), 2, ""), (Loc.S("common.theme"), 4, Loc.S("settingsdevices.the_ring_s_color_while_the")),
            (Loc.S("powertext.charging"), 5, Loc.S("settingsdevices.the_ring_s_color_while_charging")),
            (Loc.S("common.warning_2"), 6, Loc.S("settingsdevices.the_color_at_or_under_the_2")),
            (Loc.S("common.critical"), 7, Loc.S("settingsdevices.the_color_at_or_under_the")),
            (Loc.S("settingsdevices.collapsed"), 8, ""), (Loc.S("settingsdevices.page"), 9, ""),
            (Loc.S("monitorgauges.read"), 10, Loc.S("settingsdevices.turned_off_nothing_is_sent_to"))
        });
        var nameHeading = headings.Children.OfType<FrameworkElement>().First(heading => Grid.GetColumn(heading) == 2);
        nameHeading.HorizontalAlignment = HorizontalAlignment.Left; nameHeading.Margin = new Thickness(4, 0, 6, 0);
        _deviceRows = new StackPanel();
        var table = new StackPanel();
        table.Children.Add(headings);
        table.Children.Add(new Border { Child = _deviceRows, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 1, 0, 0) });
        Target.Children.Add(new Border { Child = table, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 0, 0, 28) });
        _deviceRowsKey = "";
        FillDeviceRows(_deviceRows);
    }

    private Grid EstimatesRow()
    {
        string title = Loc.S("settingsdevices.battery_time_estimates");
        var estimates = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = S.DeviceBatteryEstimates, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(estimates, title);
        estimates.Checked += (_, _) =>
        {
            Change(s => s.DeviceBatteryEstimates = true);
            _app.SyncDevicePaceTick();
            if (_app.Devices is not { } devices) return;
            _app.DevicePace.Observe(devices.Showing, DateTimeOffset.UtcNow);
            DeviceBatteryPaceStore.Save(_app.DevicePace);
        };
        estimates.Unchecked += (_, _) =>
        {
            Change(s => s.DeviceBatteryEstimates = false);
            _app.SyncDevicePaceTick();
        };
        var clear = ActionButton(Loc.S("settingsdevices.clear_readings"), () =>
        {
            if (Confirm(Loc.S("settingsdevices.clear_readings"),
                Loc.S("settingsdevices.this_deletes_the_saved_battery_readings"),
                Loc.S("settingsdevices.clear")))
                _app.ClearDevicePace();
        });
        clear.FontSize = 11; clear.VerticalAlignment = VerticalAlignment.Center; clear.Margin = new Thickness(0, 0, 12, 0);
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        controls.Children.Add(clear); controls.Children.Add(estimates);
        return Row(title, controls, help: () => Loc.S("settingsdevices.estimates_how_long_a_device_will"));
    }
    private StackPanel? _deviceRows;
    private Border? _devicePreview;
    private bool _devicesClosing;
    private void RefreshDeviceRows()
    {
        if (_page != DevicesSettingsPage) return;
        if (_deviceRows is not null) FillDeviceRows(_deviceRows);
        FillDevicePreview();
    }
    private string _deviceRowsKey = "";
    private readonly Dictionary<string, (TextBlock Detail, DeviceRing Ring)> _deviceDetails = [];

    private static Grid DeviceColumns()
    {
        var grid = new Grid { Background = Brushes.Transparent };
        var swatch = SwatchColumn;
        foreach (var width in new[] { new GridLength(28), new GridLength(44), new GridLength(1, GridUnitType.Star), GridLength.Auto, swatch, swatch, swatch, swatch, new GridLength(68), new GridLength(64), new GridLength(52) })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return grid;
    }

    private void FillDevicePreview()
    {
        if (_devicePreview is null) return;
        var all = _app.Devices?.All ?? [];
        var devices = DeviceLists.Collapsed(all, S.DeviceChoices, DeviceReadStore.Book.Stopped);
        if (devices.Count == 0)
        {
            var words = TextLine(_app.Devices?.Settled == true ? Loc.S("settingsdevices.no_devices_to_show") : Loc.S("devicesview.looking_for_devices"), 12, TextSecondary);
            words.HorizontalAlignment = HorizontalAlignment.Center; words.VerticalAlignment = VerticalAlignment.Center;
            _devicePreview.Child = words;
            return;
        }
        var inks = new DeviceInks(MonitorThemeColors.For(S), S.DeviceChoices, S.DeviceWarningPercent, S.DeviceLowPercent);
        var strip = new DeviceStrip(new([.. devices.Select(device => StripDevice.Of(device, inks))], S.DeviceFigures), 1);
        strip.Width = strip.PreferredWidth;
        var capsule = new Border { Height = 32, CornerRadius = new CornerRadius(16), Background = UI.Brush(PanelTheme.Hex("surface")), Padding = new Thickness(14, 4, 14, 4),
            Child = strip, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, LayoutTransform = new ScaleTransform(1.5, 1.5) };
        AutomationProperties.SetName(capsule, Loc.S("settingsdevices.collapsed_preview"));
        _devicePreview.Child = capsule;
    }

    private void FillDeviceRows(StackPanel rows)
    {
        var all = _app.Devices?.All ?? [];
        var listed = DeviceLists.Remember(all, S.DeviceChoices);
        string key = string.Join("|", listed.Select(choice => $"{choice.Key}={choice.Name}={choice.Label}={choice.Collapsed}={choice.Expanded}={choice.Color}={choice.ChargeColor}={choice.WarningColor}={choice.CriticalColor}={ReadState(all.FirstOrDefault(device => device.Key == choice.Key), choice)}={all.Any(device => device.Key == choice.Key)}"))
            + "#" + (_app.Devices?.Settled == true);
        if (key == _deviceRowsKey && rows.Children.Count > 0)
        {
            foreach (var device in all)
                if (_deviceDetails.TryGetValue(device.Key, out var parts)) { parts.Detail.Text = DeviceDetail(device); parts.Ring.Show(device); }
            return;
        }
        _deviceRowsKey = key;
        rows.Children.Clear(); _deviceDetails.Clear();
        if (listed.Count == 0)
        {
            var empty = TextLine(_app.Devices?.Settled == true ? Loc.S("settingsdevices.no_wireless_devices_connected_they_show")
                : Loc.S("devicesview.looking_for_devices"), 12.5, TextSecondary);
            empty.Margin = new Thickness(0, 14, 0, 14); rows.Children.Add(empty);
            return;
        }
        foreach (var choice in listed) rows.Children.Add(DeviceRow(choice, all.FirstOrDefault(device => device.Key == choice.Key), rows));
        UpdateDividers(rows);
    }

    private Border DeviceRow(DeviceChoice choice, DeviceBattery? device, StackPanel rows)
    {
        string name = choice.Label ?? choice.Name;
        if (name.Length == 0) name = choice.Key;
        var row = DeviceColumns();
        var handle = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
        row.Children.Add(handle);
        var ring = new DeviceRing(TextPrimary, TextTertiary, Divider) { Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        if (device is not null) ring.Show(device); else ring.Show(choice.Kind);
        Grid.SetColumn(ring, 1); row.Children.Add(ring);

        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var title = new Button { Content = name, Style = (Style)FindResource("SettingsCardName"), HorizontalAlignment = HorizontalAlignment.Left, FontSize = 13,
            Foreground = UI.Brush(TextPrimary), Margin = new Thickness(-4, 0, 0, 0), ToolTip = Loc.S("common.click_to_rename") };
        AutomationProperties.SetName(title, Loc.S("settingsdevices.rename") + name);
        var box = new TextBox { Style = (Style)FindResource("SettingsField"), Height = 26, FontSize = 12.5, Padding = new Thickness(6, 0, 6, 0), Width = 260,
            HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed, MaxLength = DeviceLists.MaximumLabel };
        AutomationProperties.SetName(box, Loc.S("settingsdevices.device_name"));
        var detail = TextLine(device is null ? Loc.S("common.not_connected") : DeviceDetail(device), 11.5, TextSecondary);
        detail.TextTrimming = TextTrimming.CharacterEllipsis;
        bool editing = false;
        void Finish(bool keep)
        {
            if (!editing) return;
            editing = false;
            string text = box.Text.Trim();
            box.Visibility = Visibility.Collapsed; title.Visibility = Visibility.Visible;
            detail.Text = device is null ? Loc.S("common.not_connected") : DeviceDetail(device);
            if (!keep || text == name) return;
            string? label = text.Length == 0 || text == choice.Name ? null : text;
            EditDevices(choices => DeviceLists.Find(choices, choice.Key)!.Label = label);
        }
        title.Click += (_, _) =>
        {
            editing = true; box.Text = name;
            title.Visibility = Visibility.Collapsed; box.Visibility = Visibility.Visible;
            if (choice.Name.Length > 0 && choice.Name != name) detail.Text = Loc.S("settingsdevices.was") + choice.Name;
            box.Focus(); box.SelectAll();
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Finish(true); e.Handled = true; }
            else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; }
        };
        box.LostKeyboardFocus += (_, _) => Finish(true);
        labels.Children.Add(title); labels.Children.Add(box); labels.Children.Add(detail);
        Grid.SetColumn(labels, 2); row.Children.Add(labels);

        if (device is null)
        {
            var forget = ActionButton(Loc.S("settingsdevices.forget"), () => EditDevices(choices => choices.RemoveAll(other => other.Key == choice.Key)));
            forget.FontSize = 11; forget.VerticalAlignment = VerticalAlignment.Center; forget.Margin = new Thickness(0, 0, 8, 0);
            AutomationProperties.SetName(forget, Loc.S("settingsdevices.forget_2") + name);
            Grid.SetColumn(forget, 3); row.Children.Add(forget);
            ring.Opacity = .55; labels.Opacity = .55;
        }

        CheckBox Switch(bool on, string label, Action<DeviceChoice, bool> set, int column)
        {
            var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, IsChecked = on };
            AutomationProperties.SetName(toggle, label + " " + name);
            toggle.Checked += (_, _) => EditDevices(choices => set(DeviceLists.Find(choices, choice.Key)!, true));
            toggle.Unchecked += (_, _) => EditDevices(choices => set(DeviceLists.Find(choices, choice.Key)!, false));
            Grid.SetColumn(toggle, column); row.Children.Add(toggle);
            return toggle;
        }
        var colors = MonitorThemeColors.For(S);
        void Swatch(string label, string? own, string standard, Action<DeviceChoice, string?> set, int column)
        {
            var button = ColorSwatch(name, label, own ?? standard, own is null, value => EditDevices(choices => set(DeviceLists.Find(choices, choice.Key)!, value.Length > 0 ? value : null)),
                applied: () => { });
            button.HorizontalAlignment = HorizontalAlignment.Center; button.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(button, column); row.Children.Add(button);
        }
        Swatch(Loc.S("settingsdevices.theme"), choice.Color, UI.Primary, (c, value) => c.Color = value, 4);
        Swatch(Loc.S("settingsdevices.charging"), choice.ChargeColor, DevicesView.Charging, (c, value) => c.ChargeColor = value, 5);
        Swatch(Loc.S("settingsdevices.warning"), choice.WarningColor, colors.Warning, (c, value) => c.WarningColor = value, 6);
        Swatch(Loc.S("settingsdevices.critical"), choice.CriticalColor, colors.Critical, (c, value) => c.CriticalColor = value, 7);
        var collapsed = Switch(choice.Collapsed, Loc.S("settingsdevices.show_when_collapsed"), (c, on) => c.Collapsed = on, 8);
        collapsed.Opacity = S.NotchDevices || S.CapsuleDevices ? 1 : .4;
        Switch(choice.Expanded, Loc.S("settingsdevices.show_on_the_page"), (c, on) => c.Expanded = on, 9);
        if (ReadSwitchable(device, choice) is { } hardware)
        {
            var reading = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, IsChecked = ReadState(device, choice) == true };
            AutomationProperties.SetName(reading, Loc.S("settingsdevices.read_battery") + " " + name);
            void SetReading(bool on) => EditDevices(choices =>
            {
                DeviceLists.Find(choices, choice.Key)!.Hardware ??= hardware;
                DeviceLists.SetRead(choices, hardware, on);
                if (on) DeviceReadStore.Book.Resume(hardware);
            });
            reading.Checked += (_, _) => SetReading(true);
            reading.Unchecked += (_, _) => SetReading(false);
            Grid.SetColumn(reading, 10); row.Children.Add(reading);
        }

        if (device is not null) _deviceDetails[choice.Key] = (detail, ring);
        AttachDrag(handle, name, () => rows, DeviceRowHeight, list =>
        {
            var order = list.Children.OfType<Border>().Where(b => b.Tag is string).Select(b => (string)b.Tag).ToList();
            EditDevices(_ => { }, order);
        });
        return new Border { Child = row, Height = DeviceRowHeight, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0), Tag = choice.Key, RenderTransform = new TranslateTransform() };
    }

    private void EditDevices(Action<List<DeviceChoice>> edit, IEnumerable<string>? order = null)
    {
        var all = _app.Devices?.All ?? [];
        Change(s => { var choices = DeviceLists.Remember(all, s.DeviceChoices, order); edit(choices); s.DeviceChoices = choices; });
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, RefreshDeviceRows);
    }

    private static string? ReadSwitchable(DeviceBattery? device, DeviceChoice choice)
        => device is null ? choice.Hardware : DeviceLists.ReadSwitchable(device.Source) ? device.Hardware ?? choice.Hardware : null;
    private bool? ReadState(DeviceBattery? device, DeviceChoice choice)
        => ReadSwitchable(device, choice) is { } hardware
            ? !DeviceLists.ReadOff(S.DeviceChoices).Contains(hardware, StringComparer.OrdinalIgnoreCase) && !DeviceReadStore.Book.Stopped(hardware) : null;

    private static string DeviceDetail(DeviceBattery device) => string.Join(" · ", new[] { Devices.KindName(device.Kind), Devices.SourceName(device.Source),
        device.Parts.Count > 0 ? string.Join("  ", device.Parts.Select(part => Devices.PartName(part.Part) + " " + Devices.Figure(part.Percent)))
            : device.Lowest is not null ? Devices.Figure(device.Lowest)
            : device.Hardware is { } hardware && DeviceReadStore.Book.Stopped(hardware) ? Loc.S("settingsdevices.stopped_the_device_misbehaved_while_read")
            : device.Hardware is { } off && DeviceReadSwitches.IsOff(off) ? Loc.S("settingsdevices.reading_off")
            : Loc.S("devicesview.no_battery_reported") }
        .Concat(device.Charging ? [Loc.S("devicesview.charging")] : []));

    private void DeviceSizeControls()
    {
        var dimensions = new Grid { Margin = new Thickness(0, 8, 0, 0) }; dimensions.ColumnDefinitions.Add(new()); dimensions.ColumnDefinitions.Add(new());
        var width = Dimension(Loc.S("common.width"), S.DevicesWidth, 440, 1200, value => Resize(s => s.DevicesWidth = value, PanelPage.Devices)); width.Margin = new Thickness(0, 0, 20, 0); dimensions.Children.Add(width);
        var height = Dimension(Loc.S("common.height"), S.DevicesHeight, 140, 400, value => Resize(s => s.DevicesHeight = value, PanelPage.Devices)); height.Margin = new Thickness(20, 0, 0, 0); Grid.SetColumn(height, 1); dimensions.Children.Add(height);
        Target.Children.Add(dimensions);
    }

    private void AgendaSizeControls()
    {
        var dimensions = new Grid { Margin = new Thickness(0, 8, 0, 0) }; dimensions.ColumnDefinitions.Add(new()); dimensions.ColumnDefinitions.Add(new());
        var width = Dimension(Loc.S("common.width"), S.AgendaWidth, 440, 1200, value => Resize(s => s.AgendaWidth = value, PanelPage.Agenda)); width.Margin = new Thickness(0, 0, 20, 0); dimensions.Children.Add(width);
        var height = Dimension(Loc.S("common.height"), S.AgendaHeight, 140, 400, value => Resize(s => s.AgendaHeight = value, PanelPage.Agenda)); height.Margin = new Thickness(20, 0, 0, 0); Grid.SetColumn(height, 1); dimensions.Children.Add(height);
        Target.Children.Add(dimensions);
    }

    private void DockSizeControls()
    {
        var dimensions = new Grid { Margin = new Thickness(0, 8, 0, 0) }; dimensions.ColumnDefinitions.Add(new()); dimensions.ColumnDefinitions.Add(new());
        var width = Dimension(Loc.S("common.width"), S.DockWidth, 440, 1200, value => Resize(s => s.DockWidth = value, PanelPage.Dock)); width.Margin = new Thickness(0, 0, 20, 0); dimensions.Children.Add(width);
        var height = Dimension(Loc.S("common.height"), S.DockHeight, 140, 400, value => Resize(s => s.DockHeight = value, PanelPage.Dock)); height.Margin = new Thickness(20, 0, 0, 0); Grid.SetColumn(height, 1); dimensions.Children.Add(height);
        Target.Children.Add(dimensions);
        Target.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(0, 20, 0, 0) });
        Target.Children.Add(MusicChoice(
            Loc.S("settingsdevices.view_mode"),
            S.DockView,
            [
                (DockViewMode.Grid, Loc.S("mainwindow_dock.grid")),
                (DockViewMode.List, Loc.S("mainwindow_dock.list")),
                (DockViewMode.BigIcon, Loc.S("mainwindow_dock.large_icons"))
            ],
            value => Change(s => s.DockView = value),
            help: Loc.S("settingsdevices.sets_the_global_icon_size_and"),
            width: 292));
    }

    internal sealed class DeviceRing(string ink, string faint, string track) : FrameworkElement
    {
        private DeviceKind _kind = DeviceKind.Other;
        private int? _percent;
        public void Show(DeviceBattery device) { _kind = device.Kind; _percent = device.Lowest; InvalidateVisual(); }
        public void Show(DeviceKind kind) { _kind = kind; _percent = null; InvalidateVisual(); }
        protected override void OnRender(DrawingContext drawing)
        {
            double size = Math.Min(ActualWidth, ActualHeight), stroke = 3, icon = 14;
            var center = new Point(ActualWidth / 2, ActualHeight / 2);
            DevicesView.Ring(drawing, center, size, stroke, _percent is { } p ? Devices.Clamp(p) / 100.0 : null, ink, track);
            DeviceGlyphs.Draw(drawing, _kind, new Rect(center.X - icon / 2, center.Y - icon / 2, icon, icon), _percent is null ? faint : ink);
        }
    }
}
