using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

internal sealed record PowerOptions(PowerStyle Style, int Low, bool Battery, Reading<BatterySample> Quick = default, bool Animate = false);

internal sealed class PowerBlock : RasterTextElement
{
    private PanelLook Look => PanelLook.Of(this);
    private readonly MonitorColors _colors;
    private readonly PowerOptions _options;
    private readonly double _body, _caption, _row;
    private Eased _fill, _appear, _reveal;
    private bool _entered, _hasCurve, _overBattery;
    private double _batteryLeft = double.PositiveInfinity;
    private Reading<PowerSample> _power;
    private Reading<BatterySample> _battery;
    private IReadOnlyList<double> _history = [];
    private PowerSummary? _summary;
    private PowerTrack _cpu = PowerTrack.None, _gpu = PowerTrack.None;
    private static PowerView _view = PowerView.Whole;
    private string _spoken = "";
    private double _top = 10;
    private readonly DrawingCache<(IReadOnlyList<double>, double, double, double, PowerCurve, string)> _curve = new();

    public PowerBlock(MonitorColors colors, PowerOptions options, double body, double caption, double row)
    {
        _colors = colors; _options = options; _body = body; _caption = caption; _row = row;
        Height = row;
        SnapsToDevicePixels = true;
        _battery = options.Quick;
        ToolTip = _tip;
        ToolTipOpening += (_, _) => Tip(opening: true);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SpokenPeer(this, () => _spoken);

    private PowerStyle Skin => _options.Style;
    private bool Shared => _options.Battery;

    public void Set(MonitorSnapshot snapshot, bool motion)
    {
        _power = snapshot.Power; _history = snapshot.PowerHistory; _summary = snapshot.PowerSummary; _cpu = snapshot.CpuPower; _gpu = snapshot.GpuPower;
        _battery = snapshot.Battery.HasValue || !_options.Quick.HasValue ? snapshot.Battery : _options.Quick;
        _top = Top(Shown().History);
        bool moving = false;
        if (!_entered) { _entered = true; moving |= _appear.Set(1, _options.Animate); }
        bool ease = motion || _options.Animate;
        if (_battery.TryGet(out var sample)) moving |= _fill.Set(sample.Percent / 100, ease);
        if (!_hasCurve && Shown().History.Count >= 3) { _hasCurve = true; moving |= _reveal.Set(1, ease); }
        Tip();
        string spoken = PowerText.Spoken(_power, _battery, _options.Battery);
        if (spoken != _spoken)
        {
            string old = _spoken; _spoken = spoken;
            if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) && UIElementAutomationPeer.FromElement(this) is { } peer)
                peer.RaisePropertyChangedEvent(System.Windows.Automation.AutomationElementIdentifiers.NameProperty, old, spoken);
        }
        if (moving) Motion.Start(this, Step); else InvalidateVisual();
    }
    private bool Step(double now) { InvalidateVisual(); return _fill.Moving(now) || _appear.Moving(now) || _reveal.Moving(now); }

    private static double Top(IReadOnlyList<double> history) => history.Count == 0 ? 10 : Math.Max(10, history.Max() * 1.15);

    private (double? Watts, IReadOnlyList<double> History, PowerSummary? Summary) Shown()
    {
        var sample = _power.OrDefault;
        return _view switch
        {
            PowerView.Cpu => (sample is null ? null : PowerResolver.PartWatts(sample, "cpu"), _cpu.History, _cpu.Summary),
            PowerView.Gpu => (sample is null ? null : PowerResolver.PartWatts(sample, "gpu"), _gpu.History, _gpu.Summary),
            _ => (sample?.Watts, _history, _summary)
        };
    }

    private bool Has(PowerView view) => view switch
    {
        PowerView.Cpu => _cpu.History.Count > 0 || _power.OrDefault is { } s && (s.MissingCpuReason.Length > 0 || PowerResolver.PartWatts(s, "cpu") is not null),
        PowerView.Gpu => _gpu.History.Count > 0 || _power.OrDefault is { } g && (PowerResolver.PartWatts(g, "gpu") is not null || g.Missing.Count > 0),
        _ => true
    };
    private IEnumerable<PowerView> Views => Enum.GetValues<PowerView>().Where(Has);

    private readonly ToolTip _tip = new() { MaxWidth = 640 };
    private void Tip(bool opening = false)
    {
        if (!opening && !_tip.IsOpen) return;
        if (_overBattery && _options.Battery) _tip.Content = PowerText.Battery(_battery);
        else _tip.Content = PowerText.Table(_power, _summary, _cpu, _gpu) is { } table ? TableView(table) : PowerText.NoPower(_power.Reason);
    }

    private static UIElement TableView(PowerTable table)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int i = 0; i < table.Columns.Count; i++)
        {
            if (i > 0) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }
        int rows = 1 + table.Rows.Count;
        for (int i = 0; i < rows; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void Put(string text, int row, int column, bool dim, HorizontalAlignment align, Thickness margin, int span = 1)
        {
            var block = new BrowserLabel { Text = text, HorizontalAlignment = align, Margin = margin, Opacity = dim ? .65 : 1 };
            System.Windows.Documents.Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
            Grid.SetRow(block, row); Grid.SetColumn(block, column); Grid.SetColumnSpan(block, span);
            grid.Children.Add(block);
        }
        for (int i = 0; i < table.Columns.Count; i++) Put(table.Columns[i], 0, 2 * i + 1, true, HorizontalAlignment.Right, new Thickness(12, 0, 0, 0));
        for (int r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            Put(row.Label, r + 1, 0, true, HorizontalAlignment.Left, new Thickness(0));
            for (int i = 0; i < row.Cells.Count; i++)
            {
                Put(row.Cells[i], r + 1, 2 * i + 1, false, HorizontalAlignment.Right, new Thickness(12, 0, 0, 0));
                if (r == 0 && table.Sum && i > 0) Put(i == 1 ? "≈" : "+", r + 1, 2 * i, true, HorizontalAlignment.Center, new Thickness(8, 0, 0, 0));
            }
        }
        var content = new StackPanel();
        content.Children.Add(grid);
        for (int n = 0; n < table.Notes.Count; n++)
            content.Children.Add(new BrowserLabel
            {
                Text = table.Notes[n], TextWrapping = TextWrapping.Wrap, MaxWidth = 420,
                HorizontalAlignment = HorizontalAlignment.Left, Opacity = .65,
                Margin = new Thickness(0, n == 0 ? 4 : 0, 0, 0)
            });
        return content;
    }

    private bool OverBattery(Point point) => Shared && point.X >= _batteryLeft - Gap / 2;
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool over = OverBattery(e.GetPosition(this));
        Cursor = over ? null : Cursors.Hand;
        if (over == _overBattery) return;
        _overBattery = over;
        Tip();
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (OverBattery(e.GetPosition(this))) return;
        e.Handled = true;
        var views = Views.ToList();
        _view = views[(views.IndexOf(_view) + 1) % views.Count];
        _top = Top(Shown().History);
        Tip();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, Height);

    private static double Clamp01(double value) => Math.Clamp(value, 0, 1);

    private double Badge => Math.Round(_body + 5);
    private double Space => Math.Round(_body * .7);
    private double Gap => Math.Round(_body * 1.5);

    private double BatteryHeight(double ppd) => Math.Round(Math.Max(14, _body + 2) * ppd) / ppd;
    private double BatteryWidth(double ppd) => Math.Round(BatteryHeight(ppd) * 2.1);

    private readonly record struct Columns(double Figure, double Middle, double Mean, double Number, double Unit, double Label);
    private (double Ppd, Columns Columns)? _columns;
    private Columns ColumnsAt(double ppd)
    {
        if (_columns is { } known && known.Ppd == ppd) return known.Columns;
        double Width(string text, double size, bool strong = false) => Math.Ceiling(MonitorDraw.Text(text, size, Look.Primary, ppd, strong: strong).WidthIncludingTrailingWhitespace);
        double figure = Badge + Math.Round(_body * .5);
        double number = Width("8888", _body + 1, strong: true);
        double unit = Math.Max(Width("W", _caption), Width("%", _caption));
        double label = figure + number + 3 + unit + Math.Round(_body * .5), names = Enum.GetValues<PowerView>().Max(view => Width(PowerText.ViewName(view), _caption));
        var columns = new Columns(figure, label + names + Space, Width(PowerText.Mean(8888), _caption), number, unit, label);
        _columns = (ppd, columns);
        return columns;
    }

    private readonly record struct BatteryPlace(double Left, double Drawing, double NumberRight, double Unit, double Words, string Text);
    private BatteryPlace BatteryPlaces(Rect line, Columns c, double ppd)
    {
        string words = _battery.TryGet(out var battery) ? PowerText.Brief(battery) : "";
        double unit = line.Right - MonitorDraw.Text("%", _caption, Look.Tertiary, ppd).WidthIncludingTrailingWhitespace, numberRight = unit - 2;
        string charge = _battery.OrDefault is { } shown ? MonitorFormat.Percent(shown.Percent / 100) : "—";
        double figure = MonitorDraw.Text(charge, _body + 1, Look.Primary, ppd, strong: true).WidthIncludingTrailingWhitespace;
        double drawing = numberRight - figure - 5 - BatteryWidth(ppd);
        double wordsLeft = words.Length > 0 ? drawing - Space - MonitorDraw.Text(words, _caption, Look.Secondary, ppd).WidthIncludingTrailingWhitespace : drawing;
        return new(wordsLeft, drawing, numberRight, unit, wordsLeft, words);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        double w = ActualWidth, ppd = MonitorDraw.PixelsPerDip(this), now = Eased.Now;
        using var pixels = MonitorDraw.On(this, ppd);
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, ActualHeight));
        var c = ColumnsAt(ppd);
        double appear = Math.Clamp(_appear.At(now), 0, 1);
        if (appear <= .001) return;
        double first = Clamp01(appear), second = Clamp01((appear - .22) / .78);
        var line = new Rect(0, 0, w, _row);
        double end = w;
        if (Shared)
        {
            var places = BatteryPlaces(line, c, ppd);
            _batteryLeft = places.Left; end = Math.Max(0, places.Left - Gap);
            if (second > .001)
            {
                bool partial = second < .999;
                if (partial) { drawing.PushOpacity(second); drawing.PushTransform(MonitorDraw.Offset(0, (1 - second) * 6)); }
                Battery(drawing, line, ppd, places, now);
                if (partial) { drawing.Pop(); drawing.Pop(); }
            }
        }
        if (first > .001)
        {
            bool partial = first < .999;
            if (partial) { drawing.PushOpacity(first); drawing.PushTransform(MonitorDraw.Offset(0, (1 - first) * 6)); }
            Power(drawing, new Rect(0, 0, end, _row), ppd, c, now);
            if (partial) { drawing.Pop(); drawing.Pop(); }
        }
    }

    private double BaselineOf(Rect line) => Math.Round(line.Y + line.Height / 2 + _body * .38);

    private void FigureAt(DrawingContext drawing, string figure, string unit, string color, Rect line, double ppd, double right, double unitX)
    {
        double baseline = BaselineOf(line);
        var number = MonitorDraw.Text(figure, _body + 1, color, ppd, strong: true);
        MonitorDraw.BaselineKept(drawing, number, right - number.WidthIncludingTrailingWhitespace, baseline);
        if (unit.Length > 0) MonitorDraw.BaselineKept(drawing, MonitorDraw.Text(unit, _caption, Look.Tertiary, ppd), unitX, baseline);
    }

    private void RightText(DrawingContext drawing, string text, string color, Rect line, double ppd)
    {
        var formatted = MonitorDraw.Text(text, _caption, color, ppd);
        MonitorDraw.BaselineKept(drawing, formatted, line.Right - formatted.WidthIncludingTrailingWhitespace, BaselineOf(line));
    }

    private void Power(DrawingContext drawing, Rect line, double ppd, Columns c, double now)
    {
        bool known = _power.HasValue;
        var (watts, history, summary) = Shown();
        double size = Math.Round(Badge * 1.05);
        PowerIcons.Draw(drawing, PowerIcon.Bolt, new Rect(line.X + Math.Round((Badge - size) / 2), Math.Round(line.Y + (line.Height - size) / 2), size, size),
            known ? Skin.Draw : Look.Tertiary, Skin, ppd);
        double right = line.X + c.Figure + c.Number;
        FigureAt(drawing, watts is { } figure ? PowerFormat.Compact(figure, 9999) : "—", watts is null ? "" : "W", Look.Primary, line, ppd, right, right + 3);
        MonitorDraw.BaselineKept(drawing, MonitorDraw.Text(PowerText.ViewName(_view), _caption, Look.Secondary, ppd), line.X + c.Label, BaselineOf(line));
        if (!known) return;
        double curveLeft = line.X + c.Middle, curveRight = line.Right;
        if (curveRight - c.Mean - Space - curveLeft >= 40)
        {
            curveRight -= c.Mean + Space;
            if (summary is { Count: > 2 } kept) RightText(drawing, PowerText.Mean(kept.Average), Look.Tertiary, line, ppd);
        }
        if (curveRight - curveLeft >= 40 && history.Count >= 3)
        {
            double reveal = Clamp01(_reveal.At(now));
            double cw = curveRight - curveLeft, ch = line.Height - 4;
            if (reveal < .999) drawing.PushClip(new RectangleGeometry(new Rect(curveLeft, line.Y, cw * reveal, line.Height)));
            MonitorDraw.Place(drawing, new Point(curveLeft, line.Y + 2), _curve.Get((history, cw, ch, _top, Skin.Look.Curve, Skin.Draw), context =>
                PowerGlyphs.Curve(context, new Rect(0, 0, cw, ch), history, _top, Skin)));
            if (reveal < .999) drawing.Pop();
        }
    }

    private void Battery(DrawingContext drawing, Rect line, double ppd, BatteryPlace place, double now)
    {
        double height = BatteryHeight(ppd), mid = line.Y + line.Height / 2;
        bool known = _battery.TryGet(out var battery);
        var visual = known ? BatteryVisual.Of(battery!, _options.Low) : new BatteryVisual(0, BatteryState.Discharging, false, MemoryLevel.Normal);
        double share = Clamp01(_fill.At(now));
        if (place.Text.Length > 0) MonitorDraw.BaselineKept(drawing, MonitorDraw.Text(place.Text, _caption, Look.Secondary, ppd), place.Words, BaselineOf(line));
        PowerGlyphs.Battery(drawing, new Rect(place.Drawing, Math.Round((mid - height / 2) * ppd) / ppd, BatteryWidth(ppd), height), visual, Skin, ppd, share, compact: false, unknown: !known);
        FigureAt(drawing, known ? MonitorFormat.Percent(battery!.Percent / 100) : "—", known ? "%" : "", known ? _colors.Level(visual.Level, Look.Primary) : Look.Primary, line, ppd, place.NumberRight, place.Unit);
    }
}

internal sealed class SpokenPeer : FrameworkElementAutomationPeer
{
    private readonly Func<string> _name;
    public SpokenPeer(FrameworkElement owner, Func<string> name) : base(owner) => _name = name;
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
    protected override string GetClassNameCore() => Owner.GetType().Name;
    protected override string GetNameCore() => _name();
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;
}
