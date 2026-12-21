namespace EdgeBar.Core;

public static class PressFeedback
{
    public const int Down = 100, Fill = 70, Up = 160;
    public const double Scale = .96;

    public static bool Hovers(bool mouseOver, bool byTouchOrPen) => mouseOver && !byTouchOrPen;

    public static double FillShown(double hover, bool pressed) => pressed ? 1 : hover;

    public static int ScaleLength(bool pressed) => pressed ? Down : Up;
}

public static class MotionConditions
{
    public static bool Allowed(bool appSetting, bool highContrast) => appSetting && !highContrast;

    public static bool Scrolls(bool appSetting) => appSetting;
}

public static class GlyphGrowth
{
    public const double From = .9;
    public const int Milliseconds = 200;
    public const long AnswerWindow = 2000;

    public static bool Grows(long? clickedAt, long now) => clickedAt is { } at && now - at >= 0 && now - at < AnswerWindow;
}

public static class StretchGlide
{
    public static double? From(double was, double width) =>
        double.IsFinite(was) && double.IsFinite(width) && was > 0 && width > 0 && Math.Abs(was - width) > .5 ? was / width : null;
}
