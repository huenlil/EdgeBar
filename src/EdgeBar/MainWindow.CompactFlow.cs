using System.Windows;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private readonly RowFlow _flow = new();
    private bool _flowRunning;
    private DispatcherTimer? _flowHold;
    private readonly UIElement _flowClock = new();

    private bool FlowDragging => Resizing && _resizeCompact;
    private double _restRings = -1, _restReadings = -1;
    private bool _restHeld;
    private bool FlowRising => _flow.Target(FlowDragging) > 0;

    private double CompactFlow()
    {
        if (!_flowRunning) _flow.Restart(Eased.Now);
        _flow.Advance(Eased.Now, FlowDragging, Motion.Enabled && IsVisible);
        if (_flow.Moving(FlowDragging) && !_flowRunning) StartFlow();
        return _flow.Eased;
    }

    private void StartFlow()
    {
        _flowRunning = true; _flow.Restart(Eased.Now);
        Motion.Start(_flowClock, FlowFrame);
    }

    private bool FlowFrame(double now)
    {
        if (!_flowRunning) return false;
        _flow.Advance(now, FlowDragging, Motion.Enabled && IsVisible);
        if (!FlowDragging && !_expanded && IsVisible) RenderCompact();
        if (_flow.Moving(FlowDragging)) return true;
        _flowRunning = false;
        if (_expanded || !IsVisible) _compactRendered = null;
        return false;
    }

    private void SettleCompactFlow()
    {
        if (_flowRunning || _flow.Value <= 0) return;
        double before = _flow.Value;
        _flow.Restart(Eased.Now);
        _flow.Advance(Eased.Now, FlowDragging, Motion.Enabled && IsVisible);
        if (_flow.Moving(FlowDragging)) StartFlow();
        else if (_expanded || !IsVisible) _compactRendered = null;
        else if (before != _flow.Value) RenderCompact();
    }

    private void NoteCollapsedWidth(CollapsedShape before, double pixelsPerDipBefore)
    {
        var now = Collapsed;
        if (_expanded || !IsVisible || IsIconHidden || now.Style == CompactStyle.Line || before.Style != now.Style || pixelsPerDipBefore != _pixelsPerDip
            || before.Scale != now.Scale || before.Surface.Height != now.Surface.Height || Math.Abs(before.Surface.Width - now.Surface.Width) < .01) return;
        if (!_flow.NoteChange(Eased.Now)) return;
        _flowHold ??= new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromSeconds(RowFlow.Hold) };
        _flowHold.Tick -= EndHold; _flowHold.Tick += EndHold;
        _flowHold.Stop(); _flowHold.Start();
    }

    private void EndHold(object? sender, EventArgs e)
    {
        _flowHold?.Stop();
        SettleCompactFlow();
    }
}
