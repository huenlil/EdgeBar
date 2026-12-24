using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private CollapsedShape? _compactRendered;
    private bool _compactRendering;

    private static double CompactContentWidth(CollapsedShape shape)
    {
        double width = double.IsFinite(shape.ContentWidth) ? Math.Max(0, shape.ContentWidth) : 0;
        if (shape.Style != CompactStyle.Notch) return width;
        double curves = (double.IsFinite(shape.Shoulder) ? Math.Max(0, shape.Shoulder) : 0) + (double.IsFinite(shape.BottomRadius) ? Math.Max(0, shape.BottomRadius) : 0);
        double surface = double.IsFinite(shape.Surface.Width) ? Math.Max(0, shape.Surface.Width) : 0;
        return Math.Min(width, Math.Max(0, surface - 2 * curves));
    }

    private bool _rowWaits;
    private long _rowBuiltAt;
    private double _rowWait;
    private const double RowWaitLeast = 16, RowWaitMost = 40;

    private bool RowWaitsFor(CollapsedShape shape)
        => _rowWaits && !_compactRendering && _compactRendered is { } built && built.Style == shape.Style && built.Style != CompactStyle.Line && !ColumnFor(shape.Style)
            && built.Scale == shape.Scale && built.Surface.Height == shape.Surface.Height
            && System.Diagnostics.Stopwatch.GetElapsedTime(_rowBuiltAt).TotalMilliseconds < _rowWait;

    private void CatchUpRow()
    {
        if (_expanded || Equals(Collapsed, _compactRendered)) return;
        ApplyCollapsedLayout();
    }

    partial void ApplyCompactGeometry(CollapsedShape shape)
    {
        bool waits = RowWaitsFor(shape);
        if (waits) shape = _compactRendered!;
        double scale = CompactMusicLayout.SafeScale(shape.Scale), dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (IsIconHidden)
        {
            double inner = SnapDown(Math.Max(0, shape.ContentWidth), dpi);
            double depth = SnapDown(Math.Max(0, shape.Surface.Height), dpi);
            Compact.Width = _frame.Across ? depth : inner;
            Compact.Height = _frame.Across ? inner : depth;
        }
        else if (ColumnFor(shape.Style))
        {
            Compact.Width = SnapDown(ColumnWidth(shape), dpi);
            Compact.Height = SnapDown(CompactContentWidth(shape), dpi);
        }
        else
        {
            Compact.Width = SnapDown(CompactContentWidth(shape), dpi);
            Compact.Height = Math.Max(1, CompactMusicLayout.Whole(26 * scale));
        }
        if (shape.Style == CompactStyle.Line && !IsIconHidden)
        {
            double thickness = double.IsFinite(shape.Surface.Height) && shape.Surface.Height > 0 ? shape.Surface.Height : 4;
            thickness = Math.Max(1, Math.Round(thickness * dpi, MidpointRounding.AwayFromZero)) / dpi;
            if (_frame.Across) MusicIndicator.Width = thickness; else MusicIndicator.Height = thickness;
            MusicIndicator.CornerRadius = new CornerRadius(thickness / 2);
        }
        if (!waits && !Equals(shape, _compactRendered) && !_compactRendering)
        {
            _compactRendered = shape; _compactRendering = true;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try { RenderCompact(); } finally { _compactRendering = false; }
            _rowBuiltAt = System.Diagnostics.Stopwatch.GetTimestamp();
            _rowWait = Math.Clamp(4 * System.Diagnostics.Stopwatch.GetElapsedTime(started, _rowBuiltAt).TotalMilliseconds, RowWaitLeast, RowWaitMost);
        }
    }

    private enum RegionAnchor { Left, Center, Right }
    private static double SnapDown(double value, double dpi) => DevicePixels.Down(value, dpi);
    private static double Snap(double value, double dpi) => double.IsFinite(value) && dpi > 0 ? Math.Round(value * dpi, MidpointRounding.AwayFromZero) / dpi : 0;

    private static FrameworkElement CompactRegion(FrameworkElement child, double width, double childWidth, double childHeight, double row, RegionAnchor anchor, double dpi, double leading = 0, double? top = null)
    {
        double w = SnapDown(width, dpi), cw = Math.Max(0, double.IsFinite(childWidth) ? childWidth : 0), ch = Math.Max(0, double.IsFinite(childHeight) ? childHeight : 0);
        double left = anchor switch { RegionAnchor.Right => w - cw, RegionAnchor.Center => (w - cw) / 2, _ => Math.Min(leading, w) };
        var region = new Canvas { Width = w, Height = row, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        child.Width = cw; child.HorizontalAlignment = HorizontalAlignment.Left; child.VerticalAlignment = VerticalAlignment.Top;
        if (top is not null) child.UseLayoutRounding = false;
        Canvas.SetLeft(child, Snap(left, dpi)); Canvas.SetTop(child, top ?? CompactLine.Top(row, ch, dpi));
        region.ClipToBounds = left < 0 || left + cw > w + .001;
        region.Children.Add(child);
        return region;
    }
}
