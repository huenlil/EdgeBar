namespace EdgeBar.Core;

public static class KeyboardResize
{
    public const double Step = 24;

    public enum Direction { Narrower, Wider, Shorter, Taller }

    public static Direction Of(int arrow) => (Direction)Math.Clamp(arrow, 0, 3);

    public static bool Horizontal(Direction direction) => direction is Direction.Narrower or Direction.Wider;

    // limit (a smaller monitor) comes back inside it.
    public static double Next(double target, Direction direction, double min, double max)
    {
        double sign = direction is Direction.Wider or Direction.Taller ? 1 : -1;
        return Math.Round(Math.Clamp(target + sign * Step, min, Math.Max(min, max)));
    }
}
