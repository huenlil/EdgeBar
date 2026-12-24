namespace EdgeBar.Core;

public static class CollapsedLimits
{
    public const double BaseHeight = 32;
    public const double NotchWidthDefault = 238, NotchWidthMin = 72, NotchWidthMax = 8000;
    public const double NotchHeightDefault = 32, NotchHeightMin = 24, NotchHeightMax = 64;
    public const double CapsuleWidthDefault = 196, CapsuleWidthMin = 48, CapsuleWidthMax = 8000;
    public const double CapsuleHeightDefault = 32, CapsuleHeightMin = 24, CapsuleHeightMax = 64;
    public const double CapsuleTopDefault = 5, CapsuleTopMin = -4000, CapsuleTopMax = 4000;
    public const double LineLengthDefault = 56, LineLengthMin = 24, LineLengthMax = 600;
    public const double LineThicknessDefault = 4, LineThicknessMin = 2, LineThicknessMax = 8, LineThicknessStep = 0.5;
    public const double LineTopDefault = 4, LineTopMin = 0, LineTopMax = 16;
    public const double OffsetDefault = 0, OffsetLimit = 4000;
    public const double ContentMinScale = NotchHeightMin / BaseHeight;
    public const double NotchInset = 30, CapsuleInset = 16;
    public const double NotchCorner = 12, NotchShoulder = 16;
    public const double ColumnPad = 8;
    public const double FloatingHeaderExtra = 6;
    public const double CapsulePanelReach = FloatingHeaderExtra + 16;
}

public sealed record CollapsedShape(CompactStyle Style, DipRect Surface, double Scale, double Inset, double ContentWidth,
    double BottomRadius, double TopRadius, double Shoulder);

public readonly record struct PanelPlacement(double Top, double HeaderExtra);

public static class CollapsedGeometry
{
    public static CollapsedShape Resolve(AppSettings settings, CompactStyle style, DipRect monitor, DipRect work, double pixelsPerDip = 1, double? contentWanted = null, double contentRequired = 0,
        double panelScale = 1, double? column = null, bool lineOverTaskbar = false)
    {
        double s = ValidScale(panelScale);
        bool auto = contentWanted is not null;
        double wanted = contentWanted is { } given && double.IsFinite(given) ? Math.Max(0, given) : 0;
        double required = Finite(contentRequired);
        var (screen, area) = Sanitize(monitor, work);
        switch (style)
        {
            case CompactStyle.Capsule:
            {
                double height = Math.Min(Value(settings.CapsuleHeight, CollapsedLimits.CapsuleHeightMin, CollapsedLimits.CapsuleHeightMax, CollapsedLimits.CapsuleHeightDefault) * s, area.Height);
                double saved = Value(settings.CapsuleWidth, CollapsedLimits.CapsuleWidthMin, CollapsedLimits.CapsuleWidthMax, CollapsedLimits.CapsuleWidthDefault) * s;
                double fit = Math.Max(CollapsedLimits.CapsuleWidthMin * s, SurfaceWidth(style, height, wanted, s));
                double width = Math.Min(Math.Max(auto ? fit : saved, SurfaceWidth(style, height, required, s)), area.Width);
                var (topMin, topMax) = CapsuleTops(height, screen, area);
                double top = Math.Clamp(Value(settings.CapsuleTop, CollapsedLimits.CapsuleTopMin, CollapsedLimits.CapsuleTopMax, CollapsedLimits.CapsuleTopDefault), topMin, topMax);
                double scale = height / CollapsedLimits.BaseHeight, inset = CollapsedLimits.CapsuleInset * scale;
                var (offsetMin, offsetMax) = CapsuleOffsets(width, screen, area);
                double offset = double.IsFinite(settings.CapsuleOffsetX) ? Math.Clamp(settings.CapsuleOffsetX, offsetMin, offsetMax) : 0;
                var surface = new DipRect(CapsuleCentredX(width, area) + offset, area.Y + top, width, height);
                return new(style, surface, scale, inset, Math.Max(0, width - 2 * inset), height / 2, height / 2, 0);
            }
            case CompactStyle.Line:
            {
                if (lineOverTaskbar) area = screen;
                double length = Math.Min(Value(settings.LineLength, CollapsedLimits.LineLengthMin, CollapsedLimits.LineLengthMax, CollapsedLimits.LineLengthDefault) * s, area.Width);
                double thickness = Math.Min(SnapToDevicePixels(RoundLineThickness(settings.LineThickness) * s, pixelsPerDip), area.Height);
                var (topMin, topMax) = TopRange(thickness, area.Height, CollapsedLimits.LineTopMax);
                double top = Math.Clamp(Value(settings.LineTop, CollapsedLimits.LineTopMin, CollapsedLimits.LineTopMax, CollapsedLimits.LineTopDefault), topMin, topMax);
                var surface = new DipRect(area.X + Place(area.Width, length, settings.LineOffsetX), area.Y + top, length, thickness);
                return new(style, surface, 1, 0, length, thickness / 2, thickness / 2, 0);
            }
            default:
            {
                double height = Math.Min(Value(settings.NotchHeight, CollapsedLimits.NotchHeightMin, CollapsedLimits.NotchHeightMax, CollapsedLimits.NotchHeightDefault) * s, screen.Height);
                double saved = Value(settings.NotchWidth, CollapsedLimits.NotchWidthMin, CollapsedLimits.NotchWidthMax, CollapsedLimits.NotchWidthDefault) * s;
                double fit = Math.Max(CollapsedLimits.NotchWidthMin * s, SurfaceWidth(CompactStyle.Notch, height, wanted, s));
                double width = Math.Min(Math.Max(auto ? fit : saved, SurfaceWidth(CompactStyle.Notch, height, required, s)), screen.Width);
                double scale = height / CollapsedLimits.BaseHeight, inset = CollapsedLimits.NotchInset * scale;
                double depth = column is { } across ? Math.Min(screen.Height, Math.Max(height, Finite(across) + 2 * CollapsedLimits.ColumnPad * scale)) : height;
                var surface = new DipRect(Place(screen.Width, width, settings.NotchOffsetX), 0, width, depth);
                return new(CompactStyle.Notch, surface, scale, inset, Math.Max(0, width - 2 * inset), CollapsedLimits.NotchCorner * s, 0, CollapsedLimits.NotchShoulder * s);
            }
        }
    }

    public static CollapsedShape Icon(AppSettings settings, CompactStyle style, DipRect monitor, DipRect work, double panelScale = 1, bool lineOverTaskbar = false)
    {
        double s = ValidScale(panelScale);
        var (screen, area) = Sanitize(monitor, work);
        switch (style)
        {
            case CompactStyle.Capsule:
            {
                double height = Math.Min(Value(settings.CapsuleHeight, CollapsedLimits.CapsuleHeightMin, CollapsedLimits.CapsuleHeightMax, CollapsedLimits.CapsuleHeightDefault) * s, area.Height);
                double width = Math.Min(height, area.Width);
                var (topMin, topMax) = CapsuleTops(height, screen, area);
                double top = Math.Clamp(Value(settings.CapsuleTop, CollapsedLimits.CapsuleTopMin, CollapsedLimits.CapsuleTopMax, CollapsedLimits.CapsuleTopDefault), topMin, topMax);
                var (offsetMin, offsetMax) = CapsuleOffsets(width, screen, area);
                double offset = double.IsFinite(settings.CapsuleOffsetX) ? Math.Clamp(settings.CapsuleOffsetX, offsetMin, offsetMax) : 0;
                var surface = new DipRect(CapsuleCentredX(width, area) + offset, area.Y + top, width, height);
                return new(CompactStyle.Capsule, surface, height / CollapsedLimits.BaseHeight, 0, width, height / 2, height / 2, 0);
            }
            case CompactStyle.Line:
            {
                if (lineOverTaskbar) area = screen;
                double size = Math.Min(Math.Min(CollapsedLimits.BaseHeight * s, area.Height), area.Width);
                var (topMin, topMax) = TopRange(size, area.Height, CollapsedLimits.LineTopMax);
                double top = Math.Clamp(Value(settings.LineTop, CollapsedLimits.LineTopMin, CollapsedLimits.LineTopMax, CollapsedLimits.LineTopDefault), topMin, topMax);
                var surface = new DipRect(area.X + Place(area.Width, size, settings.LineOffsetX), area.Y + top, size, size);
                return new(CompactStyle.Line, surface, size / CollapsedLimits.BaseHeight, 0, size, size / 2, size / 2, 0);
            }
            default:
            {
                double height = Math.Min(Value(settings.NotchHeight, CollapsedLimits.NotchHeightMin, CollapsedLimits.NotchHeightMax, CollapsedLimits.NotchHeightDefault) * s, screen.Height);
                double shoulder = Math.Min(CollapsedLimits.NotchShoulder * s, height / 2);
                double width = Math.Min(height + 2 * shoulder, screen.Width);
                double inner = Math.Max(0, width - 2 * shoulder);
                var surface = new DipRect(Place(screen.Width, width, settings.NotchOffsetX), 0, width, height);
                return new(CompactStyle.Notch, surface, height / CollapsedLimits.BaseHeight, shoulder, inner, CollapsedLimits.NotchCorner * s, 0, shoulder);
            }
        }
    }

    public static double SurfaceHeight(CompactStyle style, double height, DipRect monitor, DipRect work, double scale = 1)
    {
        var (screen, area) = Sanitize(monitor, work);
        double s = ValidScale(scale);
        return style switch
        {
            CompactStyle.Notch => Math.Min(Value(height, CollapsedLimits.NotchHeightMin, CollapsedLimits.NotchHeightMax, CollapsedLimits.NotchHeightDefault) * s, screen.Height),
            CompactStyle.Capsule => Math.Min(Value(height, CollapsedLimits.CapsuleHeightMin, CollapsedLimits.CapsuleHeightMax, CollapsedLimits.CapsuleHeightDefault) * s, area.Height),
            _ => height
        };
    }

    public static double SurfaceWidth(CompactStyle style, double height, double content, double scale = 1)
    {
        double c = Finite(content), h = Finite(height);
        if (c <= 0) return 0;
        return style switch
        {
            CompactStyle.Capsule => Math.Min(CollapsedLimits.CapsuleWidthMax, c + 2 * CollapsedLimits.CapsuleInset * h / CollapsedLimits.BaseHeight),
            CompactStyle.Notch => Math.Min(CollapsedLimits.NotchWidthMax, c + 2 * Math.Max(CollapsedLimits.NotchInset * h / CollapsedLimits.BaseHeight, (CollapsedLimits.NotchShoulder + CollapsedLimits.NotchCorner) * ValidScale(scale))),
            _ => 0
        };
    }

    public static (double Min, double Max) OffsetXRange(CompactStyle style, double width, DipRect monitor, DipRect work)
    {
        if (style == CompactStyle.Capsule)
        {
            var (screen, area) = Sanitize(monitor, work);
            return CapsuleOffsets(double.IsFinite(width) ? Math.Clamp(width, 0, area.Width) : area.Width, screen, area);
        }
        double span = Span(style, monitor, work);
        double half = double.IsFinite(width) ? Math.Max(0, (span - Math.Clamp(width, 0, span)) / 2) : 0;
        return (-half, half);
    }

    public static (double Min, double Max) WidthRange(CompactStyle style, DipRect monitor, DipRect work, double scale = 1)
    {
        double s = ValidScale(scale);
        var (min, max) = style switch
        {
            CompactStyle.Capsule => (CollapsedLimits.CapsuleWidthMin * s, CollapsedLimits.CapsuleWidthMax * s),
            CompactStyle.Line => (CollapsedLimits.LineLengthMin * s, CollapsedLimits.LineLengthMax * s),
            _ => (CollapsedLimits.NotchWidthMin * s, CollapsedLimits.NotchWidthMax * s)
        };
        double high = Math.Min(max, Span(style, monitor, work));
        return (Math.Min(min, high), high);
    }

    private static double ValidScale(double scale) => scale > 0 && double.IsFinite(scale) ? scale : 1;

    public static (double Min, double Max) CapsuleTopRange(double height, DipRect monitor, DipRect work)
    {
        var (screen, area) = Sanitize(monitor, work);
        return CapsuleTops(Finite(height), screen, area);
    }

    private static (double Min, double Max) CapsuleTops(double height, DipRect screen, DipRect area)
        => (-area.Y, Math.Max(-area.Y, screen.Height - area.Y - Math.Max(0, height)));

    private static double CapsuleCentredX(double width, DipRect area) => area.X + Math.Max(0, (area.Width - width) / 2);

    private static (double Min, double Max) CapsuleOffsets(double width, DipRect screen, DipRect area)
    {
        double centred = CapsuleCentredX(width, area);
        double min = Math.Max(-CollapsedLimits.OffsetLimit, -centred), max = Math.Min(CollapsedLimits.OffsetLimit, screen.Width - width - centred);
        return (Math.Min(min, 0), Math.Max(max, 0));
    }

    // brings it to the work area's top, it hangs from there as above instead. bottomLimit, when given, is a lower bottom edge for
    public static PanelPlacement Panel(CollapsedShape shape, DipRect work, double pageHeight, double bottomLimit = double.PositiveInfinity)
    {
        if (shape.Style != CompactStyle.Capsule || !double.IsFinite(work.Y) || !double.IsFinite(work.Height)) return new(0, 0);
        if (shape.Surface.Y < work.Y - .5) return new(0, 0);
        double top = Math.Max(0, work.Y), bottom = top + Finite(work.Height);
        if (!double.IsNaN(bottomLimit)) bottom = Math.Min(bottom, bottomLimit);
        if (CollapsedHover.HasBridge(CompactStyle.Capsule, shape.Surface, work.Y)) return new(top, 0);
        double extra = CollapsedLimits.FloatingHeaderExtra;
        double floating = Math.Clamp(shape.Surface.Y - CapsulePanelLift(shape.Surface.Height), top, Math.Max(top, bottom - Finite(pageHeight) - extra));
        return floating > top ? new(floating, extra) : new(top, 0);
    }

    public static double PanelTop(CollapsedShape shape, DipRect work, double pageHeight, double bottomLimit = double.PositiveInfinity)
        => Panel(shape, work, pageHeight, bottomLimit).Top;

    public static double CapsulePanelLift(double capsuleHeight) => Math.Max(0, CollapsedLimits.CapsulePanelReach - Finite(capsuleHeight) / 2);

    public static (double Min, double Max) LineTopRange(double thickness, DipRect work)
        => TopRange(Finite(thickness), Finite(work.Height), CollapsedLimits.LineTopMax);

    public static double RoundLineThickness(double value)
        => double.IsFinite(value)
            ? Math.Clamp(Math.Round(value / CollapsedLimits.LineThicknessStep, MidpointRounding.AwayFromZero) * CollapsedLimits.LineThicknessStep, CollapsedLimits.LineThicknessMin, CollapsedLimits.LineThicknessMax)
            : CollapsedLimits.LineThicknessDefault;

    public static double SnapToDevicePixels(double dip, double pixelsPerDip)
    {
        double scale = double.IsFinite(pixelsPerDip) && pixelsPerDip > 0 ? pixelsPerDip : 1;
        double pixels = double.IsFinite(dip) ? Math.Max(1, Math.Round(dip * scale, MidpointRounding.AwayFromZero)) : 1;
        return pixels / scale;
    }

    private static (double Min, double Max) TopRange(double height, double areaHeight, double limit)
        => (0, Math.Clamp(areaHeight - Math.Max(0, height), 0, limit));

    private static double Place(double span, double width, double offset)
    {
        double half = Math.Max(0, (span - width) / 2);
        double shift = double.IsFinite(offset) ? Math.Clamp(offset, -CollapsedLimits.OffsetLimit, CollapsedLimits.OffsetLimit) : 0;
        return half + Math.Clamp(shift, -half, half);
    }

    private static double Span(CompactStyle style, DipRect monitor, DipRect work)
    {
        var (screen, area) = Sanitize(monitor, work);
        return style == CompactStyle.Notch ? screen.Width : area.Width;
    }

    private static double Value(double value, double min, double max, double fallback) => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
    private static double Finite(double value) => double.IsFinite(value) ? Math.Max(0, value) : 0;

    private static (DipRect Screen, DipRect Area) Sanitize(DipRect monitor, DipRect work)
    {
        double width = Finite(monitor.Width), height = Finite(monitor.Height);
        var screen = new DipRect(0, 0, width, height);
        if (!double.IsFinite(work.X) || !double.IsFinite(work.Y) || !double.IsFinite(work.Width) || !double.IsFinite(work.Height)) return (screen, screen);
        double left = Math.Clamp(work.X, 0, width), top = Math.Clamp(work.Y, 0, height);
        double right = Math.Clamp(work.X + Math.Max(0, work.Width), left, width), bottom = Math.Clamp(work.Y + Math.Max(0, work.Height), top, height);
        return right - left <= 0 || bottom - top <= 0 ? (screen, screen) : (screen, new DipRect(left, top, right - left, bottom - top));
    }
}