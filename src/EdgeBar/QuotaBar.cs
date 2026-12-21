using System.Windows;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

internal sealed class QuotaBar : FrameworkElement
{
    private PanelLook Look => PanelLook.Of(this);
    private static readonly Dictionary<string, double> Shown = [];
    internal static void ClearStaticCaches() => Shown.Clear();
    private readonly string _color;
    private Eased _share;

    public QuotaBar(string key, double share, string color, bool animate)
    {
        _color = color;
        share = Math.Clamp(double.IsFinite(share) ? share : 0, 0, 1);
        _share = new Eased(Shown.TryGetValue(key, out var last) ? last : share);
        if (Shown.Count > 256) Shown.Clear();
        Shown[key] = share;
        SnapsToDevicePixels = true;
        if (_share.Set(share, animate)) Loaded += (_, _) => { if (IsVisible) Motion.Start(this, Step); };
    }

    private bool Step(double now)
    {
        if (!IsVisible) return false;
        InvalidateVisual();
        return _share.Moving(now);
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, 0);

    protected override void OnRender(DrawingContext drawing)
    {
        double w = ActualWidth, h = ActualHeight, radius = h / 2;
        if (w <= 0 || h <= 0) return;
        drawing.DrawRoundedRectangle(UI.Brush(Look.Track), null, new Rect(0, 0, w, h), radius, radius);
        double share = Math.Clamp(_share.At(Eased.Now), 0, 1);
        if (share <= 0) return;
        drawing.DrawRoundedRectangle(UI.Brush(_color), null, new Rect(0, 0, Math.Max(Math.Min(h, w), w * share), h), radius, radius);
    }
}
