namespace EdgeBar.Core;

public static class PanelMotion
{
    public const double CloseFactor = .75, KeyFactor = .6;
    public static int Length(int length, bool closing, bool keyboard)
        => length <= 0 ? 0 : (int)Math.Round(length * (keyboard ? KeyFactor : closing ? CloseFactor : 1));

    public const int Reshape = 360;

    public const double CloseSurfaceDelay = .12;
    public static double CloseSurfaceStart(bool turned) => turned ? 0 : CloseSurfaceDelay;

    public const double RedirectMin = .4;
    public static double RemainingShare(params (double Now, double Left, double Target)[] sizes)
    {
        double share = -1;
        foreach (var (now, left, target) in sizes)
        {
            double whole = Math.Abs(left - target);
            if (!double.IsFinite(whole) || !double.IsFinite(now) || whole < 1) continue;
            share = Math.Max(share, Math.Abs(now - target) / whole);
        }
        return share < 0 ? 1 : Math.Clamp(share, RedirectMin, 1);
    }
}

public sealed class MoveTurn
{
    private long _ends;
    private bool _opening;
    private double _width = double.NaN, _height = double.NaN;

    public void Started(long now, double length, bool opening, double width, double height)
    {
        _ends = length > 0 ? now + (long)Math.Ceiling(length) : 0;
        _opening = opening; _width = width; _height = height;
    }

    public bool Turns(long now, bool opening) => now < _ends && opening != _opening;

    public double Share(long now, bool opening, double width, double height, double toWidth, double toHeight)
        => Turns(now, opening) ? PanelMotion.RemainingShare((width, _width, toWidth), (height, _height, toHeight)) : 1;

    public int Carried(long now, bool opening, int length)
        => length > 0 && now < _ends && opening == _opening ? (int)Math.Max(_ends - now, Math.Round(length * PanelMotion.RedirectMin)) : 0;
}
