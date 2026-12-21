using System.Windows;
using System.Windows.Controls;

namespace EdgeBar;

internal sealed class AgendaWrapRow : Panel
{
    public double Gap { get; set; } = 6;
    public double LineGap { get; set; } = 6;
    private double _widest;

    protected override Size MeasureOverride(Size available)
    {
        double x = 0, y = 0, line = 0, widest = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (child.Visibility == Visibility.Collapsed) continue;
            var size = child.DesiredSize;
            if (x > 0 && x + Gap + size.Width > available.Width) { y += line + LineGap; x = 0; line = 0; }
            x += (x > 0 ? Gap : 0) + size.Width;
            line = Math.Max(line, size.Height);
            widest = Math.Max(widest, x);
        }
        _widest = widest;
        return new Size(widest, y + line);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double room = Math.Max(final.Width, _widest);
        double x = 0, y = 0, line = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            var size = child.DesiredSize;
            if (x > 0 && x + Gap + size.Width > room) { y += line + LineGap; x = 0; line = 0; }
            if (x > 0) x += Gap;
            child.Arrange(new Rect(x, y, size.Width, size.Height));
            x += size.Width;
            line = Math.Max(line, size.Height);
        }
        return final;
    }
}
