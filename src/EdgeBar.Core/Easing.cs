using System.Diagnostics;

namespace EdgeBar.Core;

public struct Eased
{
    public const double Seconds = .42, Hover = .16, HoverOut = Hover * .7;
    private const double Launch = 1.5, Fastest = 3, Unseen = .0035;
    private double _from, _to, _start, _speed, _seconds;
    public readonly double Target => _to;
    public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public Eased(double value, double seconds = Seconds) { _from = _to = value; _start = _speed = 0; _seconds = seconds; }

    private readonly double Duration => _seconds > 0 ? _seconds : Seconds;

    public bool Set(double target, bool motion) => Set(target, motion, Now);
    public bool Set(double target, bool motion, double now) => Set(target, motion, now, _seconds);
    public bool Fade(bool on, bool motion) => Set(on ? 1 : 0, motion, Now, on ? Hover : HoverOut);
    public bool Set(double target, bool motion, double now, double seconds)
    {
        if (!double.IsFinite(target)) target = 0;
        bool moving = Moving(now);
        if (Math.Abs(target - _to) < 1e-6 && !moving) return false;
        if (!motion) { _from = _to = target; _start = _speed = 0; return false; }
        if (Math.Abs(target - _to) < 1e-6) return true;
        double current = At(now), distance = target - current, speed = moving ? Speed(now) : 0;
        _seconds = seconds;
        double d = Duration;
        if (Math.Abs(distance) < Unseen && !moving) { _from = _to = target; _start = _speed = 0; return false; }
        double carried = moving ? speed * d / distance : 0;
        _speed = Math.Clamp(Math.Max(Launch, carried), 0, Fastest) * distance / d;
        _from = current; _to = target; _start = now;
        return true;
    }

    public readonly double At(double now)
    {
        if (_start <= 0) return _to;
        double s = (now - _start) / Duration;
        if (s >= 1) return _to;
        s = Math.Max(0, s);
        double s2 = s * s, s3 = s2 * s;
        return (2 * s3 - 3 * s2 + 1) * _from + (s3 - 2 * s2 + s) * Duration * _speed + (3 * s2 - 2 * s3) * _to;
    }
    public readonly double Speed(double now)
    {
        if (!Moving(now)) return 0;
        double s = Math.Max(0, (now - _start) / Duration), s2 = s * s, d = Duration;
        return (6 * s2 - 6 * s) * _from / d + (3 * s2 - 4 * s + 1) * _speed + (6 * s - 6 * s2) * _to / d;
    }
    public readonly bool Moving(double now) => _start > 0 && now - _start < Duration;
}

public struct Spring
{
    private const double Frequency = 16, DampingRatio = .7;
    public double Value, Velocity, Target;

    public Spring(double value) { Value = Target = value; Velocity = 0; }

    public bool Step(double dt)
    {
        dt = Math.Clamp(dt, 0, .1);
        while (dt > 0)
        {
            double h = Math.Min(dt, 1 / 240.0);
            Velocity += (-Frequency * Frequency * (Value - Target) - 2 * DampingRatio * Frequency * Velocity) * h;
            Value += Velocity * h;
            dt -= h;
        }
        if (Math.Abs(Value - Target) < .25 && Math.Abs(Velocity) < 4) { Value = Target; Velocity = 0; return false; }
        return true;
    }

    // Near a limit the target gives way more and more, as a stretched band does, and never passes it.
    public static double Resist(double raw, double min, double max, double zone = 36)
    {
        if (max <= min) return min;
        zone = Math.Max(1e-3, Math.Min(zone, (max - min) / 3));
        if (raw > max - zone) return max - zone + zone * (1 - Math.Exp(-(raw - (max - zone)) / zone));
        if (raw < min + zone) return min + zone - zone * (1 - Math.Exp(-(min + zone - raw) / zone));
        return raw;
    }
}

public static class Curves
{
    public static double Bezier(double x1, double y1, double x2, double y2, double x)
    {
        x = Math.Clamp(x, 0, 1);
        double t = x;
        for (int i = 0; i < 8; i++)
        {
            double slope = Slope(t, x1, x2);
            if (Math.Abs(slope) < 1e-6) break;
            t = Math.Clamp(t - (Sample(t, x1, x2) - x) / slope, 0, 1);
        }
        if (Math.Abs(Sample(t, x1, x2) - x) > 1e-5)
        {
            double low = 0, high = 1;
            for (int i = 0; i < 30; i++) { t = (low + high) / 2; if (Sample(t, x1, x2) < x) low = t; else high = t; }
        }
        return Sample(t, y1, y2);
    }
    private static double Sample(double t, double a1, double a2) => ((1 - 3 * a2 + 3 * a1) * t + (3 * a2 - 6 * a1)) * t * t + 3 * a1 * t;
    private static double Slope(double t, double a1, double a2) => 3 * (1 - 3 * a2 + 3 * a1) * t * t + 2 * (3 * a2 - 6 * a1) * t + 3 * a1;

    public static double Follow(double x) => x <= 0 ? 0 : x >= 1 ? 1 : 1.5 * x - .5 * x * x * x;

    public const double BounceDamping = .91;
    private const double BounceDecay = 6.2;
    private static double BounceOmega => BounceDecay / BounceDamping * Math.Sqrt(1 - BounceDamping * BounceDamping);
    private static double BouncePath(double x) => 1 - Math.Exp(-BounceDecay * x) * Math.Cos(BounceOmega * x);
    private static readonly double BounceEnd = BouncePath(1);
    public static double Bounce(double x)
    {
        if (x <= 0) return 0;
        if (x >= 1) return 1;
        return BouncePath(x) / BounceEnd;
    }
    public static double BounceOvershoot
    {
        get
        {
            double x = (Math.PI - Math.Atan(BounceDecay / BounceOmega)) / BounceOmega;
            return Bounce(x) - 1;
        }
    }

}
