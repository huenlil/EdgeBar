using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace EdgeBar;

internal sealed class LetterBox : TextBox
{
    private static readonly Dictionary<(string, string, double, int, TextFormattingMode, double, double, double, LineStackingStrategy, VerticalAlignment, Thickness, Thickness), (double Top, double Bottom)> Spans = [];
    private string? _sample;
    private FrameworkElement? _host, _line;
    private readonly TranslateTransform _shift = new();
    private Canvas? _bands;
    private readonly Rectangle _band = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private bool _ownBand;
    private double _opacity;

    public LetterBox()
    {
        Loaded += (_, _) => { LayoutUpdated -= Recentre; LayoutUpdated += Recentre; };
        Unloaded += (_, _) => LayoutUpdated -= Recentre;
        SizeChanged += Recentre;
        SelectionChanged += (_, _) => Band();
        IsKeyboardFocusWithinChanged += (_, _) => Band();
    }

    public string? Sample { get => _sample; set { _sample = value; Recentre(null, EventArgs.Empty); } }

    public bool Silent { get; init; }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => Silent ? null! : base.OnCreateAutomationPeer();

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _host = GetTemplateChild("PART_ContentHost") as FrameworkElement;
        _line = null;
        if (_host is not null) _host.RenderTransform = _shift;
        (_band.Parent as Panel)?.Children.Remove(_band);
        _bands = GetTemplateChild("Bands") as Canvas;
        if (_bands is not null)
        {
            _bands.Visibility = Visibility.Hidden;
            _bands.Children.Add(_band);
        }
    }

    private void Recentre(object? sender, EventArgs e)
    {
        if (_host is null || ActualHeight <= 0) return;
        if (_sample is null || LineCount > 1) { _shift.Y = 0; OwnBand(false); return; }
        double pixels = UI.PixelsPerDip(this);
        if (pixels <= 0 || (_line ??= Line(_host)) is not { } line || Template is null) return;
        OwnBand(true);
        var (top, bottom) = Span(pixels);
        double at = line.TransformToAncestor(this).Transform(new Point()).Y - _shift.Y;
        double shift = Math.Ceiling(Math.Round((ActualHeight / 2 - (at + (top + bottom) / 2)) * pixels, 3) - .5) / pixels;
        if (Math.Abs(shift - _shift.Y) > 1e-6) _shift.Y = shift;
        Band();
    }

    private void OwnBand(bool own)
    {
        if (_bands is null) own = false;
        if (own == _ownBand) return;
        _ownBand = own;
        if (own) { _opacity = SelectionOpacity; SetCurrentValue(SelectionOpacityProperty, 0d); }
        else SetCurrentValue(SelectionOpacityProperty, _opacity);
        Band();
    }

    private void Band()
    {
        if (_bands is null) return;
        bool shown = _ownBand && SelectionLength > 0 && (IsKeyboardFocusWithin || IsInactiveSelectionHighlightEnabled);
        Rect from = shown ? GetRectFromCharacterIndex(SelectionStart) : Rect.Empty, to = shown ? GetRectFromCharacterIndex(SelectionStart + SelectionLength) : Rect.Empty;
        double pixels = UI.PixelsPerDip(this);
        if (from.IsEmpty || to.IsEmpty || from.Height <= 0 || pixels <= 0)
        {
            _band.Visibility = Visibility.Collapsed;
            _bands.Visibility = Visibility.Hidden;
            return;
        }
        double line = TextBlock.GetLineHeight(this);
        double left = Math.Min(from.Left, to.Left), height = Math.Round((double.IsFinite(line) && line > 0 ? line : from.Height) * pixels) / pixels;
        double top = Math.Round((ActualHeight - height) / 2 * pixels) / pixels;
        var at = TranslatePoint(new Point(left, top), _bands);
        Canvas.SetLeft(_band, at.X); Canvas.SetTop(_band, at.Y);
        _band.Width = Math.Abs(to.Left - from.Left); _band.Height = height;
        _band.Fill = IsKeyboardFocusWithin ? SelectionBrush : SystemColors.InactiveSelectionHighlightBrush;
        _band.Opacity = _opacity;
        _band.Visibility = Visibility.Visible;
        _bands.Visibility = Visibility.Visible;
    }

    private (double Top, double Bottom) Span(double pixels)
    {
        var mode = TextOptions.GetTextFormattingMode(this);
        double lineHeight = TextBlock.GetLineHeight(this);
        var stacking = TextBlock.GetLineStackingStrategy(this);
        var key = (_sample!, FontFamily.Source, FontSize, FontWeight.ToOpenTypeWeight(), mode, pixels, ActualHeight, lineHeight, stacking, VerticalContentAlignment, BorderThickness, Padding);
        if (Spans.TryGetValue(key, out var span)) return span;
        var probe = new TextBox { Template = Template, Text = _sample, FontFamily = FontFamily, FontSize = FontSize, FontWeight = FontWeight, FontStyle = FontStyle,
            Foreground = Brushes.White, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, BorderThickness = BorderThickness, Padding = Padding,
            Height = ActualHeight, VerticalContentAlignment = VerticalContentAlignment, UseLayoutRounding = true };
        TextOptions.SetTextFormattingMode(probe, mode);
        TextBlock.SetLineHeight(probe, lineHeight); TextBlock.SetLineStackingStrategy(probe, stacking);
        VisualTreeHelper.SetRootDpi(probe, new DpiScale(pixels, pixels));
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        probe.Arrange(new Rect(probe.DesiredSize));
        var (top, bottom) = InkCentredText.Ink(probe, pixels);
        double lineTop = Line(probe) is { } line ? line.TransformToAncestor(probe).Transform(new Point()).Y : 0;
        span = (top - lineTop, bottom - lineTop);
        if (Spans.Count > 32) Spans.Clear();
        Spans[key] = span;
        return span;
    }

    private static FrameworkElement? Line(DependencyObject node)
    {
        for (int i = 0, count = VisualTreeHelper.GetChildrenCount(node); i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is FrameworkElement element && child.GetType().Name == "TextBoxView") return element;
            if (Line(child) is { } found) return found;
        }
        return null;
    }
}
