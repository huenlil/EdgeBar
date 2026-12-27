using System.Runtime;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

internal sealed class WheelGlide
{
    public const double Pull = 20;
    public const double FinePull = 80;
    public const double CoastPull = 40;
    private static readonly TimeSpan CoastGap = TimeSpan.FromMilliseconds(12.5);
    public const double Notch = 48;

    private readonly ScrollViewer _viewer;
    private readonly bool _across;
    private double _target, _at, _speed, _pull = Pull;
    private bool _moving;
    private TimeSpan _frame;
    private bool _inStep;
    private long _stepChecked = long.MinValue / 2, _beat;
    private double _exact, _shown;
    private long _fineUntil;
    private double _finePull = FinePull;
    private long _partAt;
    private static WheelGlide? _dragged;
    private static long _scrolledAt = long.MinValue / 2;
    internal static bool Busy => _dragged is not null || Recent;
    private static bool Recent => Environment.TickCount64 - _scrolledAt < 200;

    private static System.Windows.Threading.DispatcherTimer? _collectLater;
    private static GCLatencyMode _latency;
    private static void Scrolled()
    {
        _scrolledAt = Environment.TickCount64;
        if (_collectLater is null)
        {
            _collectLater = new() { Interval = TimeSpan.FromMilliseconds(250) };
            _collectLater.Tick += (_, _) => { if (Recent) return; _collectLater.Stop(); GCSettings.LatencyMode = _latency; };
        }
        if (_collectLater.IsEnabled) return;
        _latency = GCSettings.LatencyMode;
        GCSettings.LatencyMode = GCLatencyMode.LowLatency;
        _collectLater.Start();
    }

    public WheelGlide(ScrollViewer viewer, double step, bool across = false)
    {
        _viewer = viewer; _across = across;
        viewer.PreviewMouseWheel += (_, e) =>
        {
            if (Room < 1 || e.Delta == 0 || InnerTakes(e.OriginalSource as DependencyObject)) return;
            e.Handled = true;
            Scrolled();
            To(Place - e.Delta / 120.0 * step, Fine(e.Delta) ? PartPull() : Pull);
        };
        viewer.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, e) => { if (IsOwnHandle(e.OriginalSource)) _dragged = this; }), true);
        viewer.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, e) => { if (IsOwnHandle(e.OriginalSource) && ReferenceEquals(_dragged, this)) _dragged = null; }), true);
        CommandManager.AddPreviewExecutedHandler(viewer, (_, e) =>
        {
            if (!ReferenceEquals(_dragged, this) || e.Parameter is not double to || !IsOwnCommand(e)) return;
            e.Handled = true;
            if (_moving && Math.Abs(to - Offset) < .01) return;
            Scrolled();
            To(to, FinePull);
        });
        viewer.ScrollChanged += Moved;
        viewer.Unloaded += (_, _) => { Rest(); if (ReferenceEquals(_dragged, this)) _dragged = null; };
    }

    private double Room => _across ? _viewer.ScrollableWidth : _viewer.ScrollableHeight;
    private double Offset => _across ? _viewer.HorizontalOffset : _viewer.VerticalOffset;
    public double Place => _moving ? _target : _exact;

    private bool Fine(int delta)
    {
        long now = Environment.TickCount64;
        if (delta % HorizontalSwipe.Threshold != 0) _fineUntil = now + (long)HorizontalSwipe.Quiet.TotalMilliseconds;
        return now < _fineUntil;
    }

    private double PartPull()
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        var gap = System.Diagnostics.Stopwatch.GetElapsedTime(_partAt, now);
        _partAt = now;
        return _finePull = gap >= HorizontalSwipe.Quiet ? FinePull : _finePull + ((gap > CoastGap ? CoastPull : FinePull) - _finePull) / 4;
    }

    private bool IsOwnHandle(object source) => source is Thumb { TemplatedParent: ScrollBar bar } && ReferenceEquals(bar.TemplatedParent, _viewer)
        && bar.Orientation == (_across ? Orientation.Horizontal : Orientation.Vertical);
    private bool IsOwnCommand(ExecutedRoutedEventArgs e) => ReferenceEquals(e.OriginalSource, _viewer) && (_across
        ? e.Command == ScrollBar.ScrollToHorizontalOffsetCommand || e.Command == ScrollBar.DeferScrollToHorizontalOffsetCommand
        : e.Command == ScrollBar.ScrollToVerticalOffsetCommand || e.Command == ScrollBar.DeferScrollToVerticalOffsetCommand);

    private bool InnerTakes(DependencyObject? node)
    {
        for (; node is not null && !ReferenceEquals(node, _viewer); node = node is Visual or Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (node is ScrollViewer inner && (_across ? inner.ScrollableWidth : inner.ScrollableHeight) >= 1) return true;
        return false;
    }

    private void Moved(object sender, ScrollChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, _viewer)) return;
        double offset = Offset;
        if (Math.Abs(offset - _shown) < .01) return;
        double by = offset - _shown;
        _shown = _exact = offset;
        if (_moving) { _at = offset; _target = Math.Clamp(_target + by, 0, Room); }
    }

    private void Set(double offset)
    {
        _exact = offset;
        var dpi = VisualTreeHelper.GetDpi(_viewer);
        double scale = _across ? dpi.DpiScaleX : dpi.DpiScaleY;
        _shown = Math.Round(offset * scale) / scale;
        if (_across) _viewer.ScrollToHorizontalOffset(_shown); else _viewer.ScrollToVerticalOffset(_shown);
    }
    private void Rest()
    {
        if (!_moving) return;
        _moving = false; _speed = 0;
        CompositionTarget.Rendering -= Frame;
    }
    public void To(double target, double pull = Pull)
    {
        target = Math.Clamp(target, 0, Room);
        if (!_moving && target == _exact) return;
        if (!Soft.At(_viewer)) { Rest(); Set(target); return; }
        _pull = pull;
        if (!_moving)
        {
            _at = _exact; _speed = pull * (target - _at); _moving = true; _frame = TimeSpan.MinValue;
            long now = Environment.TickCount64;
            if (now - _stepChecked > 5000) { _stepChecked = now; _inStep = DisplayBeat.Fits(_viewer); }
            CompositionTarget.Rendering += Frame;
        }
        _target = target;
    }
    private void Frame(object? sender, EventArgs e)
    {
        var now = e is RenderingEventArgs rendering ? rendering.RenderingTime : TimeSpan.Zero;
        if (now == _frame) return;
        double passed = _frame == TimeSpan.MinValue ? 1.0 / 120 : Math.Clamp((now - _frame).TotalSeconds, 0, .05);
        if (_inStep && DisplayBeat.Last(out long beat, out long period))
        {
            if (_frame != TimeSpan.MinValue && beat - _beat < period / 2) return;
            passed = Math.Clamp((_frame == TimeSpan.MinValue ? period : beat - _beat) / (double)System.Diagnostics.Stopwatch.Frequency, 0, .05);
            _beat = beat;
        }
        _frame = now;
        _target = Math.Clamp(_target, 0, Room);
        double away = _at - _target;
        (double at, double speed) = Drawn(away, _speed, passed, _pull);
        double pixel = 1 / VisualTreeHelper.GetDpi(_viewer).DpiScaleY;
        if (Math.Abs(at) <= (_pull == Pull ? pixel : pixel / 2) + .01 && Math.Abs(speed) < 60 || at == 0 || away * at < 0) { _at = _target; Rest(); }
        else { _at = _target + at; _speed = speed; }
        Set(_at);
    }
    internal static (double Away, double Speed) Drawn(double away, double speed, double seconds, double pull = Pull)
    {
        double fall = Math.Exp(-pull * seconds), turn = speed + pull * away;
        return ((away + turn * seconds) * fall, (speed - turn * pull * seconds) * fall);
    }

    public bool Reaches(int delta) => Room >= 1 && Math.Abs(Math.Clamp(Place + delta * .5, 0, Room) - Place) >= .5;
    public void Swipe(int delta)
    {
        double to = Math.Clamp(Place + delta * .5, 0, Room);
        Rest(); Set(to);
    }
}
