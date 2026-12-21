using System.Windows;
using System.Windows.Media;

namespace EdgeBar;

internal static class StreamedGeometry
{
    private static readonly Dictionary<(double Cx, double Cy, double Radius, bool Filled), Geometry> Circles = [];
    private static readonly Dictionary<(double X, double Y, double W, double H, double Radius, bool Filled), Geometry> RoundedRects = [];

    internal static void ClearCaches()
    {
        Circles.Clear();
        RoundedRects.Clear();
    }

    public static Geometry Circle(Point center, double radius, bool filled = false)
    {
        if (radius <= 0) return Geometry.Empty;
        var key = (center.X, center.Y, radius, filled);
        if (Circles.TryGetValue(key, out var cached)) return cached;
        var stream = new StreamGeometry();
        using (var ctx = stream.Open())
        {
            var top = new Point(center.X, center.Y - radius);
            var bottom = new Point(center.X, center.Y + radius);
            var size = new Size(radius, radius);
            ctx.BeginFigure(top, isFilled: filled, isClosed: true);
            ctx.ArcTo(bottom, size, 0, isLargeArc: false, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: true);
            ctx.ArcTo(top, size, 0, isLargeArc: false, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: true);
        }
        stream.Freeze();
        if (Circles.Count > 256) Circles.Clear();
        return Circles[key] = stream;
    }

    public static Geometry RoundedRect(Rect rect, double radius, bool filled = true)
    {
        if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0) return Geometry.Empty;
        double r = Math.Clamp(radius, 0, Math.Min(rect.Width, rect.Height) / 2);
        var key = (rect.X, rect.Y, rect.Width, rect.Height, r, filled);
        if (RoundedRects.TryGetValue(key, out var cached)) return cached;
        Geometry built;
        if (r <= 0)
        {
            var plain = new RectangleGeometry(rect);
            plain.Freeze();
            built = plain;
        }
        else
        {
            var stream = new StreamGeometry();
            using (var ctx = stream.Open())
            {
                var corner = new Size(r, r);
                ctx.BeginFigure(new Point(rect.Left + r, rect.Top), isFilled: filled, isClosed: true);
                ctx.LineTo(new Point(rect.Right - r, rect.Top), true, false);
                ctx.ArcTo(new Point(rect.Right, rect.Top + r), corner, 0, false, SweepDirection.Clockwise, true, false);
                ctx.LineTo(new Point(rect.Right, rect.Bottom - r), true, false);
                ctx.ArcTo(new Point(rect.Right - r, rect.Bottom), corner, 0, false, SweepDirection.Clockwise, true, false);
                ctx.LineTo(new Point(rect.Left + r, rect.Bottom), true, false);
                ctx.ArcTo(new Point(rect.Left, rect.Bottom - r), corner, 0, false, SweepDirection.Clockwise, true, false);
                ctx.LineTo(new Point(rect.Left, rect.Top + r), true, false);
                ctx.ArcTo(new Point(rect.Left + r, rect.Top), corner, 0, false, SweepDirection.Clockwise, true, false);
            }
            stream.Freeze();
            built = stream;
        }
        if (RoundedRects.Count > 256) RoundedRects.Clear();
        return RoundedRects[key] = built;
    }

    public static Geometry From(Geometry geometry)
    {
        if (geometry is StreamGeometry)
        {
            if (geometry.CanFreeze) geometry.Freeze();
            return geometry;
        }
        var path = PathGeometry.CreateFromGeometry(geometry);
        var stream = new StreamGeometry { FillRule = path.FillRule };
        using (var context = stream.Open())
            foreach (var figure in path.Figures)
            {
                context.BeginFigure(figure.StartPoint, figure.IsFilled, figure.IsClosed);
                foreach (var segment in figure.Segments)
                {
                    bool stroked = segment.IsStroked, smooth = segment.IsSmoothJoin;
                    switch (segment)
                    {
                        case LineSegment line: context.LineTo(line.Point, stroked, smooth); break;
                        case PolyLineSegment lines: context.PolyLineTo(lines.Points, stroked, smooth); break;
                        case BezierSegment bezier: context.BezierTo(bezier.Point1, bezier.Point2, bezier.Point3, stroked, smooth); break;
                        case PolyBezierSegment beziers: context.PolyBezierTo(beziers.Points, stroked, smooth); break;
                        case QuadraticBezierSegment quadratic: context.QuadraticBezierTo(quadratic.Point1, quadratic.Point2, stroked, smooth); break;
                        case PolyQuadraticBezierSegment quadratics: context.PolyQuadraticBezierTo(quadratics.Points, stroked, smooth); break;
                        case ArcSegment arc: context.ArcTo(arc.Point, arc.Size, arc.RotationAngle, arc.IsLargeArc, arc.SweepDirection, stroked, smooth); break;
                        default:
                            if (geometry.CanFreeze) geometry.Freeze();
                            return geometry;
                    }
                }
            }
        if (path.Transform is { } transform && !transform.Value.IsIdentity) stream.Transform = new MatrixTransform(transform.Value);
        stream.Freeze();
        return stream;
    }
}
