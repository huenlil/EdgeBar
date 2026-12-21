using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace EdgeBar;

internal sealed class MarkedLine : Panel
{
    private static readonly DependencyProperty WordsProperty = DependencyProperty.Register("Words", typeof(string), typeof(MarkedLine),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure));

    private readonly FrameworkElement _mark;
    private readonly TextBlock _text;
    private readonly double _gap;
    private double _firstLineTop;

    public MarkedLine(FrameworkElement mark, TextBlock text, double gap)
    {
        _mark = mark; _text = text; _gap = gap;
        mark.VerticalAlignment = VerticalAlignment.Top; mark.UseLayoutRounding = false; mark.SnapsToDevicePixels = false;
        Children.Add(mark); Children.Add(text);
        SetBinding(WordsProperty, new Binding(nameof(TextBlock.Text)) { Source = text, Mode = BindingMode.OneWay });
    }

    protected override Size MeasureOverride(Size available)
    {
        _mark.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double left = _mark.DesiredSize.Width + _gap;
        _text.Measure(new Size(Math.Max(0, available.Width - left), double.PositiveInfinity));
        _firstLineTop = _text.TextWrapping == TextWrapping.NoWrap ? 0 : FirstLineMiddle() - _mark.DesiredSize.Height / 2;
        return new Size(left + _text.DesiredSize.Width, Math.Max(Math.Max(0, _firstLineTop) + _mark.DesiredSize.Height, _text.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        double left = _mark.DesiredSize.Width + _gap;
        double markTop = _firstLineTop, shift = Math.Max(0, -markTop);
        if (_text.TextWrapping == TextWrapping.NoWrap)
        {
            double pixels = UI.PixelsPerDip(this);
            double middle = StepLine.Middle(_text, pixels);
            shift = Math.Round((final.Height / 2 - middle) * pixels) / pixels;
            markTop = middle - _mark.DesiredSize.Height / 2;
        }
        _text.Arrange(new Rect(left, shift, Math.Max(0, final.Width - left), _text.DesiredSize.Height));
        _mark.Arrange(new Rect(0, markTop + shift, _mark.DesiredSize.Width, _mark.DesiredSize.Height));
        return final;
    }

    private double FirstLineMiddle()
    {
        double pixels = UI.PixelsPerDip(this);
        var face = new Typeface(_text.FontFamily, _text.FontStyle, _text.FontWeight, _text.FontStretch);
        string text = _text.Text.Length > 0 ? _text.Text : "国";
        var line = new FormattedText(text, CultureInfo.CurrentUICulture, _text.FlowDirection, face, _text.FontSize, Brushes.Black, null,
            TextOptions.GetTextFormattingMode(_text), pixels);
        double baseline = Math.Floor(line.Baseline * pixels + .5) / pixels;
        var kind = CompactText.Wide(text) ? InkKind.Wide : InkKind.Letters;
        return _text.Padding.Top + baseline - CompactText.InkRise(face, _text.FontSize, kind, pixels);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => InvalidateMeasure();
}
