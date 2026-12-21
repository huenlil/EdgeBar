namespace EdgeBar.Core.Notices;

public static class NoticeMotion
{
    public readonly record struct Track(double Start, double End)
    {
        public double Length => End - Start;
    }

    public const double RevealLength = .38;

    public static int Length(int animationDuration, bool animate) => animate ? Math.Clamp(animationDuration, 100, 1000) : 0;
}
