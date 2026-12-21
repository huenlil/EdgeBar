using System.Windows;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

internal sealed class DeviceStrip : RasterTextElement
{
    private PanelLook Look => PanelLook.Of(this);
    private StripDevices _devices;
    private readonly double _scale, _font;
    private double _lineGap = -1;

    public DeviceStrip(StripDevices devices, double scale)
    {
        _devices = devices;
        _scale = CompactMusicLayout.SafeScale(scale);
        _font = Math.Max(1, CompactMusicLayout.Half(11.5 * _scale));
        Height = Row;
        IsHitTestVisible = false;
    }

    private double Row => Math.Max(1, CompactMusicLayout.Whole(24 * _scale));
    private bool Stacked => _lineGap >= 0;
    public void Stack(double gap)
    {
        _lineGap = Math.Max(0, gap);
        int count = _devices.Devices.Count;
        Height = count == 0 ? Row : count * Row + (count - 1) * _lineGap;
    }

    private double Ring => Math.Max(4, CompactMusicLayout.Whole(16 * _scale));
    private double Slot => Ring + (_devices.Figures ? Math.Round(4 * _scale) + Math.Ceiling(MonitorDraw.Text("100%", _font, Look.Primary, 1).WidthIncludingTrailingWhitespace) : 0);
    private double Gap => Math.Round((_devices.Figures ? 8 : 6) * _scale);
    public double PreferredWidth => _devices.Devices.Count == 0 ? 0 : Stacked ? Slot : _devices.Devices.Count * Slot + (_devices.Devices.Count - 1) * Gap;
    public double LeastWidth => _devices.Devices.Count == 0 ? 0 : Slot;

    public bool Holds(StripDevices devices) => devices.Devices.Count == _devices.Devices.Count && devices.Figures == _devices.Figures;
    public void SetDevices(StripDevices devices)
    {
        if (_devices.Same(devices)) return;
        _devices = devices;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        double ppd = MonitorDraw.PixelsPerDip(this), row = Row, center = CompactLine.Middle(row, ppd), ring = Ring, stroke = Math.Max(1, 1.5 * _scale), icon = Math.Round(9 * _scale);
        double x = Math.Max(0, Math.Round((ActualWidth - PreferredWidth) / 2));
        foreach (var device in _devices.Devices)
        {
            var middle = new Point(x + ring / 2, center);
            if (device.Earlier) drawing.PushOpacity(DevicesView.EarlierOpacity);
            double badge = Math.Round(7.5 * _scale, MidpointRounding.AwayFromZero);
            bool cut = DevicesView.PushBadgeCut(drawing, device.Charging, middle, (ring - stroke) / 2, badge);
            DevicesView.Ring(drawing, middle, ring, stroke, device.Percent is { } p ? Devices.Clamp(p) / 100.0 : null, device.Ring, look: Look);
            if (device.Percent is null) drawing.PushOpacity(.5);
            DeviceGlyphs.Draw(drawing, device.Kind, new Rect(middle.X - icon / 2, middle.Y - icon / 2, icon, icon), Look.Primary);
            if (device.Percent is null) drawing.Pop();
            if (cut) drawing.Pop();
            if (device.Charging) DevicesView.Badge(drawing, middle, (ring - stroke) / 2, badge, device.Ring, look: Look);
            if (_devices.Figures)
            {
                CompactText.Draw(drawing, this, Devices.Figure(device.Percent), Fonts.Face(UiFontRole.Panel), _font, UI.Brush(device.Percent is null ? Look.Tertiary : device.Figure),
                    x + ring + Math.Round(4 * _scale), center, ppd);
            }
            if (device.Earlier) drawing.Pop();
            if (Stacked) center += CompactLine.Snap(row + _lineGap, ppd);
            else x += Slot + Gap;
        }
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new SpokenPeer(this, () => string.Join(Loc.S("common.text_8"),
        _devices.Devices.Select(device => device.Name + " " + Devices.Figure(device.Percent) + (device.Earlier ? Loc.S("devicestrip.last_reading") : "") + (device.Charging ? Loc.S("devicestrip.charging")
            : device.Level == MemoryLevel.Critical ? Loc.S("devicestrip.low") : device.Level == MemoryLevel.Elevated ? Loc.S("devicestrip.getting_low") : ""))));
}

internal readonly record struct StripDevice(string Name, DeviceKind Kind, int? Percent, bool Charging, MemoryLevel Level, string Ring, string Figure, bool Earlier = false)
{
    public static StripDevice Of(DeviceBattery device, DeviceInks inks)
        => new(device.Name, device.Kind, device.Lowest, device.Charging, inks.Level(device), inks.Ring(device), inks.Figure(device), device.Earlier);
}
internal sealed record StripDevices(IReadOnlyList<StripDevice> Devices, bool Figures)
{
    public static readonly StripDevices None = new([], true);
    public bool Same(StripDevices other) => Figures == other.Figures && Devices.SequenceEqual(other.Devices);
}
