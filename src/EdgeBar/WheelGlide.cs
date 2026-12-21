using System.Windows.Controls;
using System.Windows.Media;

namespace EdgeBar;

internal sealed class WheelGlide
{
    public const double Pull = 26;

    private readonly ScrollViewer _viewer;
    private readonly bool _across;
    private double _target, _at, _speed;
    private bool _moving;
    private TimeSpan _frame;

    public WheelGlide(ScrollViewer viewer, double step, bool across = false)
    {
        _viewer = viewer; _across = across;
        viewer.PreviewMouseWheel += (_, e) =>
        {
            if (Room < 1 || e.Delta == 0) return;
            e.Handled = true;
            To(Place - e.Delta / 120.0 * step);
        };
        viewer.Unloaded += (_, _) => Rest();
    }

    private double Room => _across ? _viewer.ScrollableWidth : _viewer.ScrollableHeight;
    private double Offset => _across ? _viewer.HorizontalOffset : _viewer.VerticalOffset;
    public double Place => _moving ? _target : Offset;

    private void Set(double offset)
    {
        double scale = VisualTreeHelper.GetDpi(_viewer).DpiScaleX;
        offset = Math.Round(offset * scale) / scale;
        if (_across) _viewer.ScrollToHorizontalOffset(offset); else _viewer.ScrollToVerticalOffset(offset);
    }
    private void Rest()
    {
        if (!_moving) return;
        _moving = false; _speed = 0;
        CompositionTarget.Rendering -= Frame;
    }
    public void To(double target)
    {
        target = Math.Clamp(target, 0, Room);
        if (!Soft.Enabled) { Rest(); Set(target); return; }
        _target = target;
        if (_moving) return;
        _at = Offset; _speed = 0; _moving = true; _frame = TimeSpan.MinValue;
        CompositionTarget.Rendering += Frame;
    }
    private void Frame(object? sender, EventArgs e)
    {
        var now = e is RenderingEventArgs rendering ? rendering.RenderingTime : TimeSpan.Zero;
        if (now == _frame) return;
        double passed = _frame == TimeSpan.MinValue ? 1.0 / 120 : Math.Clamp((now - _frame).TotalSeconds, 0, .05);
        _frame = now;
        _target = Math.Clamp(_target, 0, Room);
        (double at, double speed) = Drawn(_at - _target, _speed, passed);
        if (Math.Abs(at) < .4 && Math.Abs(speed) < 12 || at != 0 && _at != _target && Math.Sign(at) != Math.Sign(_at - _target)) { _at = _target; Rest(); }
        else { _at = _target + at; _speed = speed; }
        Set(_at);
    }
    internal static (double Away, double Speed) Drawn(double away, double speed, double seconds)
    {
        double fall = Math.Exp(-Pull * seconds), turn = speed + Pull * away;
        return ((away + turn * seconds) * fall, (speed - turn * Pull * seconds) * fall);
    }

    public bool Reaches(int delta) => Room >= 1 && Math.Abs(Math.Clamp(Place + delta * .5, 0, Room) - Place) >= .5;
    public void Swipe(int delta)
    {
        double to = Math.Clamp(Place + delta * .5, 0, Room);
        Rest(); Set(to);
    }
}
