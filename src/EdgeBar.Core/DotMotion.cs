namespace EdgeBar.Core;

public readonly record struct DotPose(double Lift, double ScaleX, double ScaleY, double Opacity)
{
    public static readonly DotPose Rest = new(0, 1, 1, 1);
}

public readonly record struct WaterMerge(double Depth, double Radius, double LineHalf, double LineThickness, double Blend);

public static class DotMotion
{
    public const double Size = 16;
    private const double JumpHeight = 14, Jump = 360;
    private const double Appear = 260, Crouch = 60, Landing = 60, LastLanding = 55, Sink = 380;
    private const double Jumps = Crouch + Jump + Landing + Jump;
    private const double CrouchDepth = .14, LandingDepth = .22, LastLandingDepth = .18;
    private const double Stretch = .1, StretchFade = 3, AppearScale = .72;

    public const double Headroom = JumpHeight + Size * Stretch;
    public const double BootLength = Appear + Jumps + LastLanding, SwellStart = BootLength;
    public const double Touchdown = Jumps, SinkLength = Sink, PowerOffLength = Jumps + Sink;

    public static DotPose Boot(double t)
    {
        t = Math.Max(0, t);
        if (t < Appear)
        {
            double u = t / Appear, scale = AppearScale + (1 - AppearScale) * Out(u);
            return new(0, scale, scale, Smooth(u));
        }
        t -= Appear;
        if (t < Jumps) return JumpPose(t);
        t -= Jumps;
        return t < LastLanding ? Squash(t / LastLanding, LastLandingDepth) : DotPose.Rest;
    }

    public static DotPose PowerOff(double t)
    {
        t = Math.Max(0, t);
        return t < Jumps ? JumpPose(t) : DotPose.Rest;
    }

    public static WaterMerge MergeAt(double u)
    {
        u = Math.Clamp(u, 0, 1);
        const double r = Size / 2, blend = 3.2, thickness = .8;
        double open = Out(Math.Min(1, u / .3));
        double sink = Curves.Bezier(.55, 0, .25, 1, Math.Clamp((u - .04) / .5, 0, 1));
        double depth = -r + (2 * r + blend + 1) * sink;
        double close = Curves.Bezier(.45, 0, .5, 1, Math.Clamp((u - .3) / .66, 0, 1));
        double lineHalf = r * (.5 + 1.3 * open) * (1 - close);
        double lineThickness = thickness * Smooth(Math.Min(1, u / .18)) * (1 - .5 * close);
        return new(depth, r, lineHalf, lineThickness, blend * Smooth(Math.Min(1, u / .18)));
    }

    public static double MergeDistance(WaterMerge merge, double x, double y)
    {
        double dot = Math.Sqrt(x * x + (y - merge.Depth) * (y - merge.Depth)) - merge.Radius;
        if (merge.LineHalf < 1e-3 || merge.LineThickness < 1e-3) return Math.Max(dot, y);
        double across = Math.Abs(x) / merge.LineHalf;
        double half = across < 1 ? merge.LineThickness * Math.Sqrt(1 - across * across) : 0;
        double line = across < 1 ? Math.Abs(y) - half : Math.Sqrt((Math.Abs(x) - merge.LineHalf) * (Math.Abs(x) - merge.LineHalf) + y * y);
        double joined = SmoothMin(dot, line, merge.Blend);
        return Math.Max(joined, y - half);
    }

    private static double SmoothMin(double a, double b, double k)
    {
        if (k <= 0) return Math.Min(a, b);
        double h = Math.Clamp(.5 + .5 * (b - a) / k, 0, 1);
        return b + (a - b) * h - k * h * (1 - h);
    }

    private static DotPose JumpPose(double t)
    {
        if (t < Crouch) return Squash(t / Crouch, CrouchDepth);
        t -= Crouch;
        if (t < Jump) return Flight(t / Jump);
        t -= Jump;
        if (t < Landing) return Squash(t / Landing, LandingDepth);
        t -= Landing;
        return t < Jump ? Flight(t / Jump) : DotPose.Rest;
    }

    private static DotPose Flight(double u)
    {
        double lift = JumpHeight * Math.Sin(Math.PI * Math.Clamp(u, 0, 1));
        double stretch = 1 + Stretch * Math.Abs(Math.Cos(Math.PI * u)) * Math.Min(1, lift / StretchFade);
        return new(lift, 1 / Math.Sqrt(stretch), stretch, 1);
    }

    private static DotPose Squash(double u, double depth)
    {
        double height = 1 - depth * Math.Sin(Math.PI * Math.Clamp(u, 0, 1));
        return new(0, 1 / Math.Sqrt(height), height, 1);
    }

    private static double Out(double u) => Curves.Bezier(.22, .8, .28, 1, u);
    private static double Smooth(double u) => u * u * (3 - 2 * u);
}
