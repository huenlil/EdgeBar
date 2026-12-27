using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EdgeBar.Core.Notices;

namespace EdgeBar;

internal sealed class NoticeEmptyPanel : Panel
{
    private const double Side = 16, Narrowest = 200;

    private readonly NoticeEmptyMotion _motion = new();
    private bool _seen, _hooked;

    public NoticeEmptyPanel(params FrameworkElement[] parts)
    {
        foreach (var part in parts)
        {
            part.HorizontalAlignment = HorizontalAlignment.Center;
            Children.Add(part);
        }
        IsVisibleChanged += (_, _) => { _motion.Finish(); _seen = false; Unhook(); InvalidateArrange(); };
        Unloaded += (_, _) => { _motion.Finish(); Unhook(); };
    }

    protected override Size MeasureOverride(Size available)
    {
        var room = new Size(Math.Max(Narrowest, available.Width - 2 * Side), double.PositiveInfinity);
        double width = 0, height = 0;
        foreach (UIElement part in InternalChildren)
        {
            part.Measure(room);
            width = Math.Max(width, part.DesiredSize.Width); height += part.DesiredSize.Height;
        }
        return new Size(Math.Min(width, available.Width), Math.Min(height, available.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        var heights = InternalChildren.Cast<UIElement>().Select(part => part.DesiredSize.Height).ToArray();
        bool moved = _motion.Moving;
        var places = _motion.At(size.Height, heights, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency, _seen && Soft.At(this));
        _seen = IsVisible;
        for (int i = 0; i < places.Count; i++)
        {
            var part = InternalChildren[i];
            const double near = 0.005;
            double opacity = places[i].Opacity <= near ? 0 : places[i].Opacity >= 1 - near ? 1 : places[i].Opacity;
            part.Visibility = opacity > 0 ? Visibility.Visible : Visibility.Hidden;
            part.Opacity = opacity > 0 ? opacity : 1;
            part.Arrange(new Rect(0, places[i].Y, size.Width, heights[i]));
        }
        if (_motion.Moving) Hook();
        else if (moved)
        {
            Unhook();
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => BrowserLabel.RefreshBackground(this));
        }
        return size;
    }

    private void Hook() { if (!_hooked) { _hooked = true; CompositionTarget.Rendering += Step; } }
    private void Unhook() { if (_hooked) { _hooked = false; CompositionTarget.Rendering -= Step; } }
    private void Step(object? sender, EventArgs e) => InvalidateArrange();
}
