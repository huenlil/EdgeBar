using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private const double LineDotGap = 4, LineDotGrow = 3, LineDotMost = 10;
    private Ellipse? _lineDot;

    private (double Top, double Size) LineDotBox(double top, double thickness, double dpi)
    {
        double s = CompactMusicLayout.SafeScale(_scale);
        int first = (int)Math.Round(top * dpi, MidpointRounding.AwayFromZero), last = (int)Math.Round((top + thickness) * dpi, MidpointRounding.AwayFromZero);
        int line = Math.Max(1, last - first), dot = (int)Math.Max(1, Math.Ceiling(Math.Min(thickness + LineDotGrow * s, LineDotMost * s) * dpi - .001));
        if ((dot - line) % 2 != 0) dot++;
        return ((first - (dot - line) / 2) / dpi, dot / dpi);
    }

    private double LineDotReach => _lineDot is { Visibility: Visibility.Visible } dot && Collapsed.Style == CompactStyle.Line
        ? System.Windows.Controls.Canvas.GetLeft(dot) - Island.ActualWidth + dot.Width : 0;

    private bool LineDotWanted => !_expanded && !IsIconHidden && Collapsed.Style == CompactStyle.Line && Settings.NoticeLineDot
        && Settings.NoticesOn && _app.Notices is { } center && UnreadCount(center.Hub) > 0;

    private void PlaceLineDot(bool indicator, double width, double height, double top, int duration, Track track, IEasingFunction easing)
    {
        if (_lineDot is null)
        {
            if (!indicator) return;
            _lineDot = new Ellipse { IsHitTestVisible = false, Opacity = 0, Visibility = Visibility.Collapsed };
            var holder = new System.Windows.Controls.Canvas { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
            holder.Children.Add(_lineDot);
            HoverZone.Children.Add(holder);
        }
        if (indicator)
        {
            double dpi = _pixelsPerDip > 0 ? _pixelsPerDip : VisualTreeHelper.GetDpi(this).DpiScaleX, s = CompactMusicLayout.SafeScale(_scale);
            var (y, size) = LineDotBox(top, height, dpi);
            _lineDot.Width = _lineDot.Height = size;
            _lineDot.StrokeThickness = Math.Max(1 / dpi, DevicePixels.Up(s, dpi));
            System.Windows.Controls.Canvas.SetLeft(_lineDot, DevicePixels.Up(width + LineDotGap * s, dpi));
            System.Windows.Controls.Canvas.SetTop(_lineDot, y);
        }
        PaintLineDot();
        UpdateLineDot();
        Animate(_lineDot, OpacityProperty, indicator ? 1 : 0, duration, track, easing);
    }

    private void PaintLineDot()
    {
        if (_lineDot is null) return;
        _lineDot.Fill = UI.Brush(Look.Hex("accent"));
        _lineDot.Stroke = UI.Brush(Look.Hex("surface"));
    }

    private void UpdateLineDot()
    {
        if (_lineDot is null) return;
        _lineDot.Visibility = LineDotWanted ? Visibility.Visible : Visibility.Collapsed;
        KeepShiftInRange();
    }
}
