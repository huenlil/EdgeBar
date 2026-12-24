using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private string? _rowReadings;
    private const int RowFadeMs = 160;

    private string ReadingsChoice() => Settings.PanelScale + ":" + Settings.CompactCombineRates + ":" + Settings.CompactCombineTotals + ":" + (!Settings.ShowsMonitor(EffectiveStyle) ? "" : string.Join(",", Settings.CompactReadings.Where(r => r.Visible).Select(r => (int)r.Item)));

    private Image? RowFadeStart()
    {
        string key = ReadingsChoice();
        bool changed = _rowReadings is not null && key != _rowReadings;
        _rowReadings = key;
        if (!changed || !Animates || _expanded || !IsVisible || IsIconHidden || Compact.Visibility != Visibility.Visible || Collapsed.Style == CompactStyle.Line) return null;
        double width = CompactRings.ActualWidth, height = CompactRings.ActualHeight;
        if (!(width > 1) || !(height > 1) || PresentationSource.FromVisual(CompactRings) is null) return null;
        double dpi = VisualTreeHelper.GetDpi(CompactRings).DpiScaleX;
        RowLayerBack(RowFadeMs);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * dpi), (int)Math.Ceiling(height * dpi), 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
        bitmap.Render(CompactRings);
        bitmap.Freeze();
        return new Image { Source = bitmap, Width = width, Height = height, IsHitTestVisible = false, Stretch = Stretch.Fill,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true };
    }

    private void RowFadeRun(Image? ghost)
    {
        if (ghost is null) return;
        Compact.Children.Add(ghost);
        var length = TimeSpan.FromMilliseconds(RowFadeMs);
        var leave = new DoubleAnimation(1, 0, length) { EasingFunction = Soft.Out };
        leave.Completed += (_, _) => Compact.Children.Remove(ghost);
        ghost.BeginAnimation(OpacityProperty, leave);
        CompactRings.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, length) { EasingFunction = Soft.Out, FillBehavior = FillBehavior.Stop });
    }
}
