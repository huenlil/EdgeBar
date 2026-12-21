using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EdgeBar;

internal sealed class HelpHeading : Panel
{
    private readonly TextBlock _label;
    private readonly FrameworkElement _icon;
    private readonly TranslateTransform _shift = new();

    public bool LabelHeight { get; init; }

    public bool InkCentred { get; init; }

    public HelpHeading(TextBlock label, FrameworkElement icon)
    {
        _label = label; _icon = icon;
        label.VerticalAlignment = VerticalAlignment.Top; icon.VerticalAlignment = VerticalAlignment.Top; icon.RenderTransform = _shift;
        Children.Add(label); Children.Add(icon);
    }

    protected override Size MeasureOverride(Size available)
    {
        var free = new Size(double.PositiveInfinity, available.Height);
        _label.Measure(free); _icon.Measure(free);
        return new Size(_label.DesiredSize.Width + _icon.DesiredSize.Width, LabelHeight ? _label.DesiredSize.Height : Math.Max(_label.DesiredSize.Height, _icon.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        double scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double ink = _label.Margin.Top + StepLine.Middle(_label, scale);
        double top = Math.Round((final.Height / 2 - (InkCentred ? ink : _label.DesiredSize.Height / 2)) * scale) / scale;
        _label.Arrange(new Rect(0, top, _label.DesiredSize.Width, _label.DesiredSize.Height));
        double middle = top + ink;
        _icon.Arrange(new Rect(_label.DesiredSize.Width, middle - _icon.DesiredSize.Height / 2, _icon.DesiredSize.Width, _icon.DesiredSize.Height));
        var mark = (_icon as Decorator)?.Child as FrameworkElement ?? _icon;
        double center = VisualTreeHelper.GetOffset(_icon).Y + mark.TranslatePoint(new Point(0, mark.RenderSize.Height / 2), _icon).Y;
        _shift.Y = middle - center;
        return final;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => InvalidateArrange();
}
