using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EdgeBar;

internal sealed class RowsInView : Panel
{
    private const double Spare = 32;

    protected override Size MeasureOverride(Size available)
    {
        double height = 0;
        foreach (UIElement child in InternalChildren) height += HeightOf(child);
        return new Size(double.IsFinite(available.Width) ? available.Width : 0, height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        var (top, bottom) = Shown();
        double y = 0;
        foreach (UIElement child in InternalChildren)
        {
            double height = HeightOf(child);
            if (y + height > top && y < bottom)
            {
                child.Measure(new Size(size.Width, height));
                child.Arrange(new Rect(0, y, size.Width, height));
            }
            y += height;
        }
        return size;
    }

    private static double HeightOf(UIElement child) => child is FrameworkElement { Height: var height } && double.IsFinite(height) ? height : 0;

    private (double Top, double Bottom) Shown() => VisualTreeHelper.GetParent(this) is ScrollContentPresenter { ViewportHeight: > 0 } presenter
        ? (presenter.VerticalOffset - Spare, presenter.VerticalOffset + presenter.ViewportHeight + Spare)
        : (double.NegativeInfinity, double.PositiveInfinity);
}
