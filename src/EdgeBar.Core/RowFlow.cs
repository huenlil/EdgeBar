namespace EdgeBar.Core;

public sealed class RowFlow
{
    public const double In = .3, Out = .25, Hold = .25;

    private double _at, _changedAt = double.NegativeInfinity;
    private bool _holding;

    public double Value { get; private set; }
    public double Eased => Value * Value * (3 - 2 * Value);
    public bool Holding => _holding;

    public double Target(bool dragging) => dragging || _holding ? 1 : 0;
    public bool Moving(bool dragging) => Value != Target(dragging);

    public static double Window(double rest, double flowing, double eased)
    {
        double from = Math.Min(rest, flowing);
        return from + (flowing - from) * eased;
    }

    public void Restart(double now) => _at = now;

    public void Advance(double now, bool dragging, bool animate)
    {
        double dt = Math.Clamp(now - _at, 0, .1);
        _at = now;
        if (_holding && now - _changedAt >= Hold) _holding = false;
        double target = Target(dragging);
        if (!animate) Value = target;
        else if (target > Value) Value = Math.Min(target, Value + dt / In);
        else if (target < Value) Value = Math.Max(target, Value - dt / Out);
    }

    public bool NoteChange(double now)
    {
        bool again = now - _changedAt < Hold;
        _changedAt = now;
        if (again) _holding = true;
        return _holding;
    }
}
