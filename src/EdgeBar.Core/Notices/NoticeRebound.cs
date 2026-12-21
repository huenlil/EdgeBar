namespace EdgeBar.Core.Notices;

public static class NoticeRebound
{
    public const double EnterSeconds = 0.26;
    public const double ReturnSeconds = 0.26;
    public const double GlideSeconds = 0.22;
    public const double LandSeconds = 0.13;
    public const double OvershootShare = 0.08;

    public const double PulseSeconds = 0.55;
    public const double PulseDip = 8.0;
    private const double PulseHz = 4, PulseDamping = 0.22;
    private static readonly double PulsePeak = FindPulsePeak();

    public static double PulseAt(double t)
    {
        if (!(t > 0) || t >= PulseSeconds) return 0;
        return RawPulse(t) / PulsePeak;
    }

    private static double RawPulse(double t)
    {
        double w = 2 * Math.PI * PulseHz, wd = w * Math.Sqrt(1 - PulseDamping * PulseDamping), u = t / PulseSeconds;
        return Math.Exp(-PulseDamping * w * t) * Math.Sin(wd * t) * (1 - u * u * u);
    }

    private static double FindPulsePeak()
    {
        double most = 0;
        for (double t = 0; t < PulseSeconds; t += 1 / 2000.0) most = Math.Max(most, RawPulse(t));
        return most;
    }

    public const double GlowDelay = 0.12;
    public const double ContentFadeInStart = 0.06;
    public const double ContentFadeInDuration = 0.17;
    public const double ExitFadeSeconds = 0.14;

    public const double MaxEnterOvershootDip = 28.0;
    public const double MaxReturnOvershootDip = 22.0;
    public const double MaxUpdateOvershootDip = 16.0;
    public const double MaxPeakRoomFactor = 1.12;
    public const double MostOfScreen = 0.75;

    public static double TargetWidth(double contentWidth, double minWidth, double maxWidth, double restWidth)
        => maxWidth < minWidth ? Math.Max(1, restWidth) : Math.Clamp(contentWidth, minWidth, maxWidth);

    public static NoticeSpring Enter(double from, double to, double velocity, double scale, double inward = double.PositiveInfinity)
        => Spring(from, to, velocity, EnterSeconds, MaxEnterOvershootDip, scale, inward);

    public static NoticeSpring Return(double from, double to, double velocity, double scale)
        => Spring(from, to, velocity, ReturnSeconds, MaxReturnOvershootDip, scale, double.PositiveInfinity);

    public static NoticeSpring Glide(double from, double to, double velocity, double scale, double inward = double.PositiveInfinity)
        => Spring(from, to, velocity, GlideSeconds, MaxUpdateOvershootDip, scale, inward);

    public static NoticeSpring Spring(double from, double to, double velocity, double seconds, double maxOverDip, double scale, double inward)
    {
        double s = Math.Max(0.5, scale), over = Math.Min(maxOverDip * s, OvershootShare * Math.Abs(to - from));
        if (to < from) over = Math.Min(over, Math.Max(0, inward));
        over = Math.Max(0, over);
        double reach = Math.Abs(to - from) + over;
        if (reach > 0 && velocity * Math.Sign(to - from) > 3 * reach / seconds)
            seconds = Math.Max(.08, 3 * reach / Math.Abs(velocity));
        return new NoticeSpring(from, to, velocity, seconds, over);
    }
}

public readonly record struct NoticeSpring(double From, double To, double Velocity, double Out, double Over)
{
    private const double Step = 1 / 960.0;
    private double Direction => Math.Sign(To - From);
    private double Peak => To + Direction * Over;
    public double Turn => Direction == 0 && Velocity == 0 ? 0 : Out;
    public double Lands => Turn + (Over > 0 ? NoticeRebound.LandSeconds : 0);

    public (double Width, double Speed) At(double t)
    {
        if (t <= 0) return (From, Velocity);
        if (t < Turn)
        {
            double p = t / Out, span = Peak - From;
            if (span == 0) return (From, 0);
            double k = Math.Min(3, Velocity == 0 ? 3 : Velocity * Out / span), b = 3 - 2 * k, c = k - 2;
            double ease = p * (k + p * (b + p * c)), speed = k + p * (2 * b + 3 * c * p);
            return (From + span * ease, span * speed / Out);
        }
        double u = (t - Turn) / NoticeRebound.LandSeconds;
        if (Over <= 0 || u >= 1) return (To, 0);
        double back = Peak - To;
        return (To + back * (1 + Math.Cos(Math.PI * u)) / 2, -back * Math.PI / (2 * NoticeRebound.LandSeconds) * Math.Sin(Math.PI * u));
    }

    public double Overshoot() => Over;

    public double Reaches(double width)
    {
        double way = Math.Sign(Peak - From);
        if (way == 0 || way * (width - From) <= 0) return 0;
        if (way * (Peak - width) < 0) return Lands;
        double span = Peak - From;
        if (span == 0 || Turn <= 0) return 0;
        double k = Math.Min(3, Velocity == 0 ? 3 : Velocity * Out / span), c = k - 2;
        double pStar = Math.Abs(c) > 1e-12 ? k / (3 * c) : -1;
        double lo = 0, hi = Turn;
        if (pStar > 0 && pStar < 1)
        {
            double tStar = pStar * Out;
            if (way * (At(tStar).Width - width) >= 0) hi = tStar;
            else lo = tStar;
        }
        for (int i = 0; i < 20; i++)
        {
            double mid = (lo + hi) * 0.5;
            if (way * (At(mid).Width - width) >= 0) hi = mid;
            else lo = mid;
        }
        return hi;
    }

    public (double Least, double Most) Range()
    {
        double least = Math.Min(From, Math.Min(To, Peak)), most = Math.Max(From, Math.Max(To, Peak));
        double span = Peak - From;
        if (span != 0 && Turn > 0)
        {
            double k = Math.Min(3, Velocity == 0 ? 3 : Velocity * Out / span), c = k - 2;
            if (Math.Abs(c) > 1e-12)
            {
                double p = k / (3 * c);
                if (p > 0 && p < 1)
                {
                    double x = At(p * Out).Width;
                    if (x < least) least = x;
                    if (x > most) most = x;
                }
            }
        }
        return (least, most);
    }
}
