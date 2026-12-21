using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EdgeBar;

internal static class NoticeLines
{
    public const double HeadLine = 20, HeadGap = 2, CountLine = 15, CountLines = 2;
    public const double RowTitleLine = 18, RowPreviewLine = 17, RowGap = 1, RowTitleMinimum = 88, RowTimeReserve = 52;
    public const double Gap = 6;

    public static bool TimeBesideTitle(double width) => width - Gap - RowTimeReserve >= RowTitleMinimum;

    public static bool HeadFits(double width, double titleWidth, double countWidth, double toolsWidth)
        => titleWidth + Gap + countWidth + Gap + toolsWidth <= width;
}

internal sealed class NoticeHead : Panel
{
    private bool _stacked;

    protected override Size MeasureOverride(Size available)
    {
        var (title, count, tools) = (Children[0], Children[1], Children[2]);
        var open = new Size(double.PositiveInfinity, double.PositiveInfinity);
        title.Measure(open); count.Measure(open); tools.Measure(open);
        double width = double.IsInfinity(available.Width) ? title.DesiredSize.Width + NoticeLines.Gap + count.DesiredSize.Width + NoticeLines.Gap + tools.DesiredSize.Width : available.Width;
        _stacked = !NoticeLines.HeadFits(width, title.DesiredSize.Width, count.DesiredSize.Width, tools.DesiredSize.Width);
        double line = Line(tools);
        if (!_stacked) return new Size(width, line);
        title.Measure(new Size(Math.Max(0, width - tools.DesiredSize.Width - NoticeLines.Gap), NoticeLines.HeadLine));
        count.Measure(new Size(width, NoticeLines.CountLine * NoticeLines.CountLines));
        return new Size(width, line + NoticeLines.HeadGap + count.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var (title, count, tools) = (Children[0], Children[1], Children[2]);
        double toolsX = Math.Max(0, final.Width - tools.DesiredSize.Width);
        double line = Line(tools), top = (line - NoticeLines.HeadLine) / 2;
        tools.Arrange(new Rect(toolsX, 0, tools.DesiredSize.Width, line));
        if (!_stacked)
        {
            title.Arrange(new Rect(0, top, title.DesiredSize.Width, NoticeLines.HeadLine));
            count.Arrange(new Rect(title.DesiredSize.Width + NoticeLines.Gap, top + 1, count.DesiredSize.Width, NoticeLines.HeadLine - 1));
            return final;
        }
        title.Arrange(new Rect(0, top, Math.Min(title.DesiredSize.Width, Math.Max(0, toolsX - NoticeLines.Gap)), NoticeLines.HeadLine));
        count.Arrange(new Rect(0, line + NoticeLines.HeadGap, final.Width, count.DesiredSize.Height));
        return final;
    }

    private static double Line(UIElement tools) => Math.Max(NoticeLines.HeadLine, tools.DesiredSize.Height);
}

internal sealed class DroppingLine : Panel
{
    private bool _drop;

    protected override Size MeasureOverride(Size available)
    {
        var open = new Size(double.PositiveInfinity, available.Height);
        double width = 0, height = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(open);
            width += child.DesiredSize.Width; height = Math.Max(height, child.DesiredSize.Height);
        }
        _drop = InternalChildren.Count > 1 && width > available.Width;
        if (_drop) width -= InternalChildren[^1].DesiredSize.Width;
        return new Size(Math.Min(width, available.Width), height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double x = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            if (_drop && i == InternalChildren.Count - 1) { child.Arrange(new Rect(0, 0, 0, 0)); break; }
            child.Arrange(new Rect(x, 0, child.DesiredSize.Width, final.Height));
            x += child.DesiredSize.Width;
        }
        return final;
    }
}

internal sealed class FitLine(UIElement line)
{
    private static readonly Size Open = new(double.PositiveInfinity, double.PositiveInfinity);
    private double _natural = double.NaN;
    private bool _open;

    public double Natural { get { Refresh(); return _natural; } }

    public void Measure(double width, double height)
    {
        Refresh();
        if (_natural <= width) { if (!_open) { line.Measure(Open); _open = true; } }
        else { line.Measure(new Size(width, height)); _open = false; }
    }

    public void Arrange(Rect room)
    {
        if (!_open || _natural >= room.Width) { line.Arrange(room); return; }
        bool turned = line is FrameworkElement element && element.Parent is FrameworkElement parent && element.FlowDirection != parent.FlowDirection;
        line.Arrange(new Rect(turned ? room.Right - _natural : room.X, room.Y, _natural, room.Height));
    }

    private void Refresh()
    {
        if (!double.IsNaN(_natural) && line.IsMeasureValid) return;
        line.Measure(Open);
        _natural = line.DesiredSize.Width; _open = true;
    }
}

internal sealed class FitLineBox : Decorator
{
    private FitLine? _fit;
    private UIElement? _for;

    private FitLine? Fit()
    {
        if (Child is null) return null;
        if (!ReferenceEquals(_for, Child)) { _fit = new FitLine(Child); _for = Child; }
        return _fit;
    }

    protected override Size MeasureOverride(Size available)
    {
        if (Fit() is not { } fit) return default;
        if (double.IsInfinity(available.Width)) return new Size(fit.Natural, Math.Min(available.Height, Child!.DesiredSize.Height));
        fit.Measure(available.Width, available.Height);
        return new Size(Math.Min(available.Width, fit.Natural), Child!.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        Fit()?.Arrange(new Rect(final));
        return final;
    }

    public void Reset() { _for = null; InvalidateMeasure(); }

    public double Natural => Fit()?.Natural ?? 0;
    public bool Cut => Natural > ActualWidth + .5;
}

internal sealed class ViewportStack : Panel
{
    private const double Slack = 48;
    private static readonly TimeSpan SettleAfter = TimeSpan.FromMilliseconds(160);
    private readonly Dictionary<UIElement, double> _widths = [];
    private readonly HashSet<UIElement> _held = [];
    private ScrollViewer? _viewer;
    private System.Windows.Threading.DispatcherTimer? _settle;
    private bool _all;

    public ViewportStack()
    {
        Loaded += (_, _) => Watch(FindViewer());
        Unloaded += (_, _) => { Watch(null); _settle?.Stop(); };
    }

    private void SettleLater()
    {
        if (_settle is null)
        {
            _settle = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, Dispatcher) { Interval = SettleAfter };
            _settle.Tick += (_, _) => { _settle.Stop(); if (_held.Count > 0) { _all = true; InvalidateMeasure(); } };
        }
        _settle.Stop(); _settle.Start();
    }

    private ScrollViewer? FindViewer()
    {
        for (var node = VisualTreeHelper.GetParent(this); node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is ScrollViewer viewer) return viewer;
        return null;
    }

    private void Watch(ScrollViewer? viewer)
    {
        if (ReferenceEquals(viewer, _viewer)) return;
        if (_viewer is not null) _viewer.ScrollChanged -= Scrolled;
        _viewer = viewer;
        if (_viewer is not null) _viewer.ScrollChanged += Scrolled;
    }

    private void Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (_held.Count > 0 && ReferenceEquals(e.OriginalSource, _viewer) && (e.VerticalChange != 0 || e.ViewportHeightChange != 0)) InvalidateMeasure();
    }

    private Rect? View()
    {
        if (_viewer is not { ViewportHeight: > 0 } viewer || RenderSize.Height <= 0 || !viewer.IsAncestorOf(this)) return null;
        try
        {
            var shown = TransformToAncestor(viewer).Inverse?.TransformBounds(new Rect(0, 0, viewer.ViewportWidth, viewer.ViewportHeight));
            return shown is { } rect ? new Rect(rect.X, rect.Y - Slack, rect.Width, rect.Height + 2 * Slack) : null;
        }
        catch (InvalidOperationException) { return null; }
    }

    protected override Size MeasureOverride(Size available)
    {
        var view = double.IsInfinity(available.Width) ? null : View();
        bool all = _all;
        _all = false;
        _held.Clear();
        double y = 0, before = 0, above = 0, widest = 0;
        foreach (UIElement child in InternalChildren)
        {
            double height = child.DesiredSize.Height;
            bool known = _widths.TryGetValue(child, out double width);
            if (!all && known && width != available.Width && child.IsMeasureValid && view is { } shown && (y + height < shown.Top || y > shown.Bottom))
                _held.Add(child);
            else
            {
                child.Measure(new Size(available.Width, double.PositiveInfinity));
                _widths[child] = available.Width;
                if (known && view is { } at && before < at.Top + Slack - .5) above += child.DesiredSize.Height - height;
            }
            y += child.DesiredSize.Height; before += height;
            widest = Math.Max(widest, child.DesiredSize.Width);
        }
        if (_held.Count > 0) SettleLater();
        if (above != 0 && _viewer is { } viewer) viewer.ScrollToVerticalOffset(Math.Max(0, viewer.VerticalOffset + above));
        return new Size(double.IsInfinity(available.Width) ? widest : Math.Min(widest, available.Width), y);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double y = 0;
        foreach (UIElement child in InternalChildren)
        {
            double height = child.DesiredSize.Height;
            child.Arrange(new Rect(0, y, _held.Contains(child) ? _widths[child] : final.Width, height));
            y += height;
        }
        return final;
    }

    protected override void OnVisualChildrenChanged(DependencyObject? added, DependencyObject? removed)
    {
        base.OnVisualChildrenChanged(added, removed);
        if (removed is UIElement gone) { _widths.Remove(gone); _held.Remove(gone); }
    }
}

internal sealed class NoticeRowTexts : Panel
{
    private FitLine? _title, _preview;
    private double _endRoom;

    protected override void OnVisualChildrenChanged(DependencyObject? added, DependencyObject? removed)
    {
        base.OnVisualChildrenChanged(added, removed);
        if (added is BrowserLabel line) line.ClipToBounds = true;
    }

    public double EndRoom
    {
        get => _endRoom;
        set
        {
            if (_endRoom == value) return;
            _endRoom = value;
            Children[1].Visibility = value > 0 && NoticeLines.TimeBesideTitle(ActualWidth) ? Visibility.Hidden : Visibility.Visible;
            InvalidateArrange();
        }
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = available.Width;
        if (double.IsPositiveInfinity(width))
        {
            var time = Children[1];
            time.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _title ??= new FitLine(Children[0]);
            width = _title.Natural + NoticeLines.Gap + time.DesiredSize.Width;
        }
        return new Size(width, NoticeLines.RowTitleLine + NoticeLines.RowGap + NoticeLines.RowPreviewLine);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var time = Children[1];
        var title = _title ??= new FitLine(Children[0]);
        var preview = _preview ??= new FitLine(Children[2]);
        time.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double timeWidth = time.DesiredSize.Width;
        double secondY = NoticeLines.RowTitleLine + NoticeLines.RowGap;
        bool beside = NoticeLines.TimeBesideTitle(final.Width);
        double remaining = Math.Max(0, final.Width - timeWidth - NoticeLines.Gap);
        double titleWidth = Math.Max(0, beside ? final.Width - Math.Max(timeWidth, _endRoom) - NoticeLines.Gap
            : _endRoom > 0 ? final.Width - _endRoom - NoticeLines.Gap : final.Width);
        title.Measure(titleWidth, NoticeLines.RowTitleLine);
        preview.Measure(beside ? final.Width : remaining, NoticeLines.RowPreviewLine);
        if (beside)
        {
            time.Arrange(new Rect(Math.Max(0, final.Width - timeWidth), 0, timeWidth, NoticeLines.RowTitleLine));
            title.Arrange(new Rect(0, 0, titleWidth, NoticeLines.RowTitleLine));
            preview.Arrange(new Rect(0, secondY, final.Width, NoticeLines.RowPreviewLine));
        }
        else
        {
            title.Arrange(new Rect(0, 0, titleWidth, NoticeLines.RowTitleLine));
            time.Arrange(new Rect(0, secondY, timeWidth, NoticeLines.RowPreviewLine));
            preview.Arrange(new Rect(timeWidth + NoticeLines.Gap, secondY, remaining, NoticeLines.RowPreviewLine));
        }
        return final;
    }
}

internal sealed class NoticeButtons : Panel
{
    public const double LineGap = 8, Gap = 8, LeastGap = 6;
    public bool MainLast { get; set; }
    public Action<bool>? CompactMain { get; set; }
    public UIElement? Optional { get; set; }
    private bool _compact, _dropped;
    private double _fullMain, _optionalWidth, _gap = Gap;
    private readonly List<Point> _at = [];

    protected override Size MeasureOverride(Size available)
    {
        _at.Clear();
        var open = new Size(double.PositiveInfinity, double.PositiveInfinity);
        foreach (UIElement child in Children) child.Measure(open);
        _gap = Gap;
        if (!double.IsInfinity(available.Width)) Fit(available.Width, open);
        double x = 0, y = 0, line = 0, widest = 0;
        for (int i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            if (child.Visibility == Visibility.Collapsed) { _at.Add(default); continue; }
            var (w, h) = (child.DesiredSize.Width, child.DesiredSize.Height);
            if (x > 0 && x + w > available.Width) { y += line + LineGap; x = 0; line = 0; }
            double at = MainLast && i == Children.Count - 1 && !double.IsInfinity(available.Width) ? Math.Max(x, available.Width - w) : x;
            _at.Add(new Point(at, y));
            x = at + w + _gap; line = Math.Max(line, h); widest = Math.Max(widest, at + w);
        }
        return new Size(double.IsInfinity(available.Width) ? widest : available.Width, y + line);
    }

    private void Fit(double width, Size open)
    {
        var main = MainLast && Children.Count > 1 ? Children[^1] : null;
        var optional = Optional is not null && Children.Contains(Optional) ? Optional : null;
        if (main is not null && !_compact) _fullMain = main.DesiredSize.Width;
        if (optional is not null && !_dropped) _optionalWidth = optional.DesiredSize.Width;
        double rest = 0; int count = 0;
        foreach (UIElement child in Children)
            if (!ReferenceEquals(child, main) && !ReferenceEquals(child, optional) && child.Visibility != Visibility.Collapsed) { rest += child.DesiredSize.Width; count++; }
        static double Row(double widths, int count, double gap) => widths + Math.Max(0, count - 1) * gap;
        int mains = main is null ? 0 : 1, optionals = optional is null ? 0 : 1;

        bool compact = main is not null && CompactMain is not null && Row(rest + _optionalWidth * optionals + _fullMain, count + optionals + mains, Gap) > width;
        if (compact != _compact && CompactMain is { } compactMain) { _compact = compact; compactMain(compact); main!.Measure(open); }
        double mainWidth = main is null ? 0 : _compact ? main.DesiredSize.Width : _fullMain;

        bool drop = optional is not null && Row(rest + _optionalWidth + mainWidth, count + 1 + mains, Gap) > width
            && Row(rest + mainWidth, count + mains, LeastGap) <= width;
        if (optional is not null && drop != _dropped)
        {
            _dropped = drop;
            optional.Visibility = drop ? Visibility.Collapsed : Visibility.Visible;
            optional.Measure(open);
        }

        int shown = count + mains + (optional is not null && !_dropped ? 1 : 0);
        double widths = rest + mainWidth + (optional is not null && !_dropped ? _optionalWidth : 0);
        if (shown > 1 && Row(widths, shown, Gap) > width && Row(widths, shown, LeastGap) <= width)
            _gap = Math.Floor((width - widths) / (shown - 1) * 2) / 2;
    }

    protected override Size ArrangeOverride(Size final)
    {
        for (int i = 0; i < Children.Count && i < _at.Count; i++)
            Children[i].Arrange(new Rect(_at[i], Children[i].DesiredSize));
        return final;
    }
}

internal static class NoticeFade
{
    // layer. Limit the list's fade to the rows crossing its foot. The stack is the
    public static void Rows(ScrollViewer viewer, Panel list, double height)
    {
        void Fit()
        {
            double end = viewer.VerticalOffset + viewer.ViewportHeight;
            double start = Math.Max(viewer.VerticalOffset, end - height);
            bool more = viewer.ViewportHeight > 0 && viewer.VerticalOffset < viewer.ScrollableHeight - 1;
            foreach (UIElement row in list.Children)
            {
                double y = VisualTreeHelper.GetOffset(row).Y;
                bool fade = more && y < end && y + row.RenderSize.Height > start;
                if (fade)
                {
                    var mask = row.OpacityMask as LinearGradientBrush ?? new LinearGradientBrush(Colors.Black, Colors.Transparent, 90)
                        { MappingMode = BrushMappingMode.Absolute };
                    mask.StartPoint = new Point(0, start - y);
                    mask.EndPoint = new Point(0, end - y);
                    if (row.OpacityMask == mask) continue;
                    row.OpacityMask = mask;
                }
                else if (row.OpacityMask != null) row.OpacityMask = null;
                else continue;
                BrowserLabel.RefreshBackground(row);
            }
        }
        viewer.ScrollChanged += (_, _) => Fit();
        list.SizeChanged += (_, _) => Fit();
        viewer.Loaded += (_, _) => Fit();
    }

    public static void Foot(ScrollViewer viewer, double height)
    {
        var shown = new GradientStop(Color.FromArgb(255, 0, 0, 0), 1);
        var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 0));
        mask.GradientStops.Add(shown);
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
        void Fit()
        {
            shown.Offset = viewer.ActualHeight > height ? 1 - height / viewer.ActualHeight : 0;
            bool more = viewer.ScrollableHeight > 1 && viewer.VerticalOffset < viewer.ScrollableHeight - 1;
            if (!ReferenceEquals(viewer.OpacityMask, more ? mask : null)) viewer.OpacityMask = more ? mask : null;
        }
        viewer.SizeChanged += (_, _) => Fit();
        viewer.ScrollChanged += (_, _) => Fit();
        Fit();
    }
}
