using System.Windows;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public partial class MainWindow
{
    private DevicesView? _devicesView;
    private string _devicesKey = "";
    private DevicesLayout? _devicesLayout;
    private bool _devicesShowing, _deviceStripShowing;

    private void InitializeDevices()
    {
        _app.DevicesChanged += DevicesChanged;
        Closed += (_, _) => { _app.DevicesChanged -= DevicesChanged; _app.PresentDevices(this, false, false); };
    }

    internal IReadOnlyList<DeviceBattery> ShownDevices
    {
        get
        {
            var all = _app.Devices?.Showing ?? [];
            var choices = Settings.DeviceChoices;
            if (!ReferenceEquals(all, _shownFrom.All) || !ReferenceEquals(choices, _shownFrom.Choices))
            {
                _shown = DeviceLists.Expanded(all, choices, DeviceReadStore.Book.Stopped);
                _shownFrom = (all, choices);
            }
            return _shown;
        }
    }
    private IReadOnlyList<DeviceBattery> _shown = [];
    private (IReadOnlyList<DeviceBattery>? All, List<DeviceChoice>? Choices) _shownFrom;
    private bool DevicesSettled => _app.Devices?.Settled == true;

    private DeviceInks? _inks;
    private (MonitorColors? Colors, List<DeviceChoice>? Choices, int Warning, int Low, PanelLook? Look, int LookGen, bool HighContrast) _inksFrom;
    private DeviceInks Inks
    {
        get
        {
            var colors = MonitorThemeColors.For(Settings, Look);
            var choices = Settings.DeviceChoices;
            int warning = Settings.DeviceWarningPercent, low = Settings.DeviceLowPercent, gen = Look.Generation;
            bool hc = SystemParameters.HighContrast;
            if (_inks is null || !ReferenceEquals(colors, _inksFrom.Colors) || !ReferenceEquals(choices, _inksFrom.Choices)
                || warning != _inksFrom.Warning || low != _inksFrom.Low || !ReferenceEquals(Look, _inksFrom.Look)
                || gen != _inksFrom.LookGen || hc != _inksFrom.HighContrast)
            {
                _inks = new(colors, choices, warning, low, Look);
                _inksFrom = (colors, choices, warning, low, Look, gen, hc);
            }
            return _inks;
        }
    }

    private void UpdateDevicesDemand()
    {
        bool seen = IsVisible && !IsSuppressed && !DisplayPower.Off;
        bool page = _expanded && CurrentPage == PanelPage.Devices && seen;
        bool strip = !_expanded && Settings.ShowsDevices(EffectiveStyle) && seen;
        bool ahead = !_expanded && LineIsland is { } island && Settings.ShowsDevices(island) && EffectiveStyle == CompactStyle.Line && seen;
        _app.PresentDevices(this, page, strip || ahead);
        if (page && !_devicesShowing && _devicesView is not null)
        {
            if (DevicesKey() != _devicesKey) RenderDevices(handover: false);
            else _devicesView.Update(ShownDevices, DevicesSettled, motion: false);
            _app.Devices?.Refresh();
        }
        bool wasStrip = _deviceStripShowing;
        _devicesShowing = page;
        _deviceStripShowing = strip;
        if (strip && !wasStrip && !_inRenderCompact) UpdateCompactDevices();
    }

    private void UpdateCompactDevices()
    {
        var devices = StripDevices();
        bool shows = devices.Devices.Any(device => device.Percent is not null);
        if (_compactDevices is { } strip && shows && strip.Holds(devices)) strip.SetDevices(devices);
        else if (shows || _compactDevices is not null) RenderCompact();
    }

    private void DevicesChanged()
    {
        if (!_expanded)
        {
            if (!Settings.ShowsDevices(EffectiveStyle)) return;
            UpdateCompactDevices();
            return;
        }
        if (CurrentPage != PanelPage.Devices || _devicesView is null) return;
        if (DevicesKey() != _devicesKey) { RenderDevices(); return; }
        _devicesView.Update(ShownDevices, DevicesSettled, Animates);
    }

    private StripDevices CurrentStripDevices()
    {
        var inks = Inks;
        return new([.. DeviceLists.Collapsed(_app.Devices?.Showing ?? [], Settings.DeviceChoices, DeviceReadStore.Book.Stopped).Select(device => StripDevice.Of(device, inks))], Settings.DeviceFigures);
    }
    private StripDevices StripDevices()
    {
        var devices = CurrentStripDevices();
        if (devices.Devices.Any(device => device.Percent is not null) || DevicesSettled || _stripDevices.Figures != devices.Figures) _stripDevices = devices;
        return _stripDevices;
    }
    private StripDevices _stripDevices = EdgeBar.StripDevices.None;
    private DeviceStrip? _compactDevices;
    private DeviceStrip? CompactDevices(double scale)
    {
        _compactDevices = null;
        if (!Settings.ShowsDevices(EffectiveStyle)) return null;
        var devices = StripDevices();
        return devices.Devices.Any(device => device.Percent is not null) ? _compactDevices = new DeviceStrip(devices, scale) : null;
    }

    private DevicesLayout CurrentDevicesLayout()
    {
        double height = ContentCanvas.Height;
        return DevicesLayout.For(ContentCanvas.Width - 2 * _header.ContentSide, height - _header.Row - MonitorBottom(height), ShownDevices.Count, _devicesView is not null ? _devicesLayout : null);
    }
    private string DevicesKey() => string.Join("|", CurrentDevicesLayout(), Settings.MonitorPalette, Settings.MonitorPalette == MonitorPalette.Custom ? Settings.MonitorCustomColors.Key : "",
        Inks.Key, Loc.Language, Look.Generation, SystemParameters.HighContrast, Settings.DeviceBatteryEstimates);

    private void FitDevicesDuringResize()
    {
        double height = ContentCanvas.Height;
        if (_devicesView is not null && DevicesContent.IsVisible && DevicesContent.Children.Contains(_devicesView)
            && _header == PanelHeader.ForPanel(height).WithControlsOf(SharedHeader()) && _devicesLayout == CurrentDevicesLayout())
        {
            DevicesContent.Margin = new Thickness(_header.ContentSide, 0, _header.ContentSide, MonitorBottom(height));
            return;
        }
        RenderDevices();
    }

    private void RenderDevices(bool handover = true)
    {
        bool shown = handover && DevicesContent.Visibility == Visibility.Visible && _devicesView is not null && DevicesContent.Children.Contains(_devicesView);
        RefreshStatus();
        ShowPageContent(PanelPage.Devices);
        ModelToolbar.Visibility = Visibility.Collapsed; ApplicationPages.Visibility = Visibility.Collapsed; ClockLabel.Visibility = Visibility.Visible;
        double width = ContentCanvas.Width, height = ContentCanvas.Height;
        if (!double.IsFinite(width) || !double.IsFinite(height)) return;
        ApplyPageHeader(PanelHeader.ForPanel(height));
        DevicesContent.Margin = new Thickness(_header.ContentSide, 0, _header.ContentSide, MonitorBottom(height));
        var key = DevicesKey();
        if (_devicesView is not null && key == _devicesKey && DevicesContent.Children.Contains(_devicesView)) { _devicesView.Update(ShownDevices, DevicesSettled, Animates); return; }
        var layout = CurrentDevicesLayout();
        _devicesKey = key; _devicesLayout = layout;
        var old = shown ? _devicesView : null;
        _devicesView = new DevicesView(layout, Inks, Settings.DeviceBatteryEstimates ? _app.DevicePace : null);
        _devicesView.Update(ShownDevices, DevicesSettled, motion: false);
        if (old is not null) MonitorCrossfade.Swap(DevicesContent, _devicesView, old, MonitorMotion);
        else { DevicesContent.Children.Clear(); DevicesContent.Children.Add(_devicesView); }
    }
}
