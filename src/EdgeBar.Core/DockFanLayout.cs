namespace EdgeBar.Core;

public readonly record struct DockFanSlot(int Index, double OffsetX, double OffsetY, double AngleDegrees);

public static class DockFanLayout
{
    public const int MaxDirectItems = 12;
    public const double DefaultStep = 44;
    public const double DefaultRadius = 900;
    public const double MaxTiltScale = 0.40;

    public static IReadOnlyList<DockFanSlot> Arrange(
        int count,
        bool openDownward,
        bool curveLeft,
        double step = DefaultStep,
        double radius = DefaultRadius)
    {
        if (count <= 0) return [];
        double safeRadius = radius > 0 ? radius : DefaultRadius;
        double safeStep = step > 0 ? step : DefaultStep;

        var slots = new List<DockFanSlot>(count);
        for (int i = 0; i < count; i++)
        {
            double theta = (i + 1) * (safeStep / safeRadius);
            double dx = safeRadius * (1.0 - Math.Cos(theta)) * (curveLeft ? -1.0 : 1.0);
            double dy = safeRadius * Math.Sin(theta) * (openDownward ? 1.0 : -1.0);
            double angle = theta * (180.0 / Math.PI) * MaxTiltScale * (openDownward ? (curveLeft ? -1.0 : 1.0) : (curveLeft ? 1.0 : -1.0));
            slots.Add(new DockFanSlot(i, dx, dy, angle));
        }
        return slots;
    }

    public static bool ShouldCurveLeft(double anchorCenterX, double workLeft, double workWidth)
        => anchorCenterX >= workLeft + workWidth * 0.5;

    public static bool ShouldOpenDownward(double anchorCenterY, double workTop, double workHeight)
        => anchorCenterY < workTop + workHeight * 0.55;

    public static bool ShouldOpenDownward(double viewTop, double viewBottom, double workTop, double workBottom, double requiredHeight)
    {
        double spaceBelow = workBottom - viewBottom;
        double spaceAbove = viewTop - workTop;
        return spaceBelow >= requiredHeight + 6 || spaceBelow >= spaceAbove;
    }

    public static (double WindowLeft, double WindowTop) PlaceWindow(
        DipRect anchorHorizontalDip,
        DipRect currentViewDip,
        DipRect workAreaDip,
        double canvasWidth,
        double canvasHeight,
        double slot0IconCenterX,
        double slot0TopY,
        double iconSize,
        bool openDownward,
        double gap = 6)
    {
        double anchorCenterX = anchorHorizontalDip.X + anchorHorizontalDip.Width / 2;
        double desiredLeft = anchorCenterX - slot0IconCenterX;
        double desiredTop = openDownward
            ? (currentViewDip.Bottom + gap) - slot0TopY
            : (currentViewDip.Y - gap) - (slot0TopY + iconSize);

        double minLeft = workAreaDip.X + 4;
        double maxLeft = Math.Max(minLeft, workAreaDip.Right - canvasWidth - 4);
        double minTop = workAreaDip.Y + 4;
        double maxTop = Math.Max(minTop, workAreaDip.Bottom - canvasHeight - 4);

        return (Math.Clamp(desiredLeft, minLeft, maxLeft), Math.Clamp(desiredTop, minTop, maxTop));
    }

    public static double MagnifyScale(double distance, double radius, double peakScale)
    {
        if (radius <= 0 || peakScale <= 1.0 || distance >= radius) return 1.0;
        if (distance <= 0) return peakScale;
        double t = 0.5 * (1.0 + Math.Cos(Math.PI * distance / radius));
        return 1.0 + (peakScale - 1.0) * t;
    }
}
