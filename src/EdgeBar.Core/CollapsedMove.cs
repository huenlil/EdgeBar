namespace EdgeBar.Core;

public static class CollapsedMove
{
    public const double SnapReach = 12, Gap = CollapsedLimits.CapsuleTopDefault;
    public const double EdgeHysteresis = 32;

    public static double Line(ScreenEdge edge, bool overTaskbar, double screenWidth, double screenHeight, DipRect work)
        => EdgeFrame.For(edge, screenWidth, screenHeight, work, overTaskbar).Line;

    public static bool HasTaskbar(ScreenEdge edge, double screenWidth, double screenHeight, DipRect work) => edge switch
    {
        ScreenEdge.Bottom => work.Bottom < Finite(screenHeight) - .5,
        ScreenEdge.Left => work.X > .5,
        ScreenEdge.Right => work.Right < Finite(screenWidth) - .5,
        _ => work.Y > .5
    };

    public static EdgeAnchor? AnchorAt(ScreenEdge edge, double x, double y, double screenWidth, double screenHeight, DipRect work)
    {
        if (!HasTaskbar(edge, screenWidth, screenHeight, work)) return null;
        bool over = edge switch
        {
            ScreenEdge.Bottom => y > work.Bottom,
            ScreenEdge.Left => x < work.X,
            ScreenEdge.Right => x > work.Right,
            _ => y < work.Y
        };
        return over ? EdgeAnchor.Screen : EdgeAnchor.Taskbar;
    }

    public static (double From, double To) AlongRange(CompactStyle style, ScreenEdge edge, bool overTaskbar, double screenWidth, double screenHeight, DipRect work)
    {
        if (style != CompactStyle.Line || overTaskbar) return (0, Span(edge, screenWidth, screenHeight));
        return edge is ScreenEdge.Left or ScreenEdge.Right ? (work.Y, work.Bottom) : (work.X, work.Right);
    }

    public static double Span(ScreenEdge edge, double screenWidth, double screenHeight)
        => edge is ScreenEdge.Left or ScreenEdge.Right ? Finite(screenHeight) : Finite(screenWidth);

    public static double Along(ScreenEdge edge, double x, double y) => edge is ScreenEdge.Left or ScreenEdge.Right ? y : x;

    public static ScreenEdge NearestEdge(double x, double y, double screenWidth, double screenHeight, ScreenEdge current)
    {
        double Distance(ScreenEdge edge) => edge switch
        {
            ScreenEdge.Bottom => Math.Abs(Finite(screenHeight) - y),
            ScreenEdge.Left => Math.Abs(x),
            ScreenEdge.Right => Math.Abs(Finite(screenWidth) - x),
            _ => Math.Abs(y)
        };
        var nearest = current;
        double best = Distance(current) - EdgeHysteresis;
        foreach (var edge in Enum.GetValues<ScreenEdge>())
        {
            double distance = Distance(edge);
            if (distance < best) { best = distance; nearest = edge; }
        }
        return nearest;
    }

    public static (double Centre, bool Snapped) NotchAlong(double wanted, double length, double span) => AlongIn(wanted, length, 0, span);

    public static (double Centre, bool Snapped) AlongIn(double wanted, double length, double from, double to)
    {
        double span = Math.Max(0, to - from), half = Math.Max(0, (span - Finite(length)) / 2), middle = from + span / 2;
        double centre = Math.Clamp(double.IsFinite(wanted) ? wanted : middle, middle - half, middle + half);
        return Math.Abs(centre - middle) <= SnapReach ? (middle, true) : (centre, false);
    }

    public static double Offset(double centre, double from, double to) => Math.Clamp(centre - (from + to) / 2, -CollapsedLimits.OffsetLimit, CollapsedLimits.OffsetLimit);

    public static (double X, double Y, double? GuideX, double? GuideY) Capsule(double x, double y, double width, double height, double screenWidth, double screenHeight, DipRect work)
    {
        double w = Finite(width), h = Finite(height), sw = Finite(screenWidth), sh = Finite(screenHeight);
        double right = Math.Max(0, sw - w), bottom = Math.Max(0, sh - h);
        x = Math.Clamp(double.IsFinite(x) ? x : work.X, 0, right);
        y = Math.Clamp(double.IsFinite(y) ? y : work.Y, 0, bottom);
        double? guideX = null, guideY = null;
        var across = new List<(double Place, double? Guide)> { (work.X + work.Width / 2 - w / 2, work.X + work.Width / 2), (work.X + Gap, null), (work.Right - w - Gap, null) };
        if (work.X > .5) across.Add((Gap, null));
        if (work.Right < sw - .5) across.Add((sw - w - Gap, null));
        var (sx, sxGuide) = Nearest(x, across);
        if (sx is { } snappedX) { x = Math.Clamp(snappedX, 0, right); guideX = sxGuide; }
        var down = new List<(double Place, double? Guide)> { (work.Y + Gap, work.Y), (sh - Gap - h, sh), (work.Y + work.Height / 2 - h / 2, work.Y + work.Height / 2) };
        if (work.Y > .5) down.Add((Gap, 0));
        if (work.Bottom < sh - .5) down.Add((work.Bottom - Gap - h, work.Bottom));
        var (sy, syGuide) = Nearest(y, down);
        if (sy is { } snappedY) { y = Math.Clamp(snappedY, 0, bottom); guideY = syGuide; }
        return (x, y, guideX, guideY);
    }

    public static double NotchOffset(double centre, double span) => Math.Clamp(centre - Finite(span) / 2, -CollapsedLimits.OffsetLimit, CollapsedLimits.OffsetLimit);

    public static (double OffsetX, double Top) CapsulePlace(double x, double y, double width, DipRect work)
        => (Math.Clamp(x + Finite(width) / 2 - (work.X + work.Width / 2), -CollapsedLimits.OffsetLimit, CollapsedLimits.OffsetLimit),
            Math.Clamp(y - work.Y, CollapsedLimits.CapsuleTopMin, CollapsedLimits.CapsuleTopMax));

    private static (double? Place, double? Guide) Nearest(double value, IEnumerable<(double Place, double? Guide)> places)
    {
        (double? Place, double? Guide) best = (null, null);
        double distance = SnapReach;
        foreach (var (place, guide) in places)
        {
            double d = Math.Abs(value - place);
            if (d <= distance) { distance = d; best = (place, guide); }
        }
        return best;
    }

    private static double Finite(double value) => double.IsFinite(value) ? Math.Max(0, value) : 0;
}
