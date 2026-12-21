using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using EdgeBar.Core;

namespace EdgeBar;

internal static class RingLetter
{
    private static readonly Dictionary<(string Letter, double Size, double Cell, double Inner, double Ppd, string Font), (Geometry Glyph, double Stroke)> Made = [];

    public static Path? Create(string letter, double fontSize, double cell, double inner, double pixelsPerDip, FontFamily font, Brush ink)
    {
        if (letter.Length == 0) return null;
        double ppd = double.IsFinite(pixelsPerDip) && pixelsPerDip > 0 ? pixelsPerDip : 1;
        var key = (letter, fontSize, cell, inner, ppd, font.Source ?? "");
        if (!Made.TryGetValue(key, out var made))
        {
            var text = new FormattedText(letter, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), fontSize, ink, ppd);
            var outline = text.BuildGeometry(new Point());
            var bounds = outline.Bounds;
            if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return null;
            double pixels = fontSize * ppd, stroke = Math.Min(.06 * pixels, .17 * Math.Sqrt(pixels)), strokeDip = stroke / ppd;
            var (cx, cy) = Mass(outline, bounds);
            var box = CompactMusicLayout.RingLetterBox(bounds.Width * ppd + stroke, bounds.Height * ppd + stroke, (int)Math.Round(cell * ppd), cx, cy, Math.Round(inner * ppd) - 1);
            double sx = (box.Width - stroke) / (bounds.Width * ppd), sy = (box.Height - stroke) / (bounds.Height * ppd);
            var place = new Matrix(sx, 0, 0, sy, (box.Left + stroke / 2) / ppd - bounds.X * sx, (box.Top + stroke / 2) / ppd - bounds.Y * sy);
            place = Settle(outline, place, strokeDip, ppd, (int)Math.Round(cell * ppd));
            outline.Transform = new MatrixTransform(place);
            outline = StreamedGeometry.From(outline);
            if (Made.Count > 64) Made.Clear();
            Made[key] = made = (outline, strokeDip);
        }
        return new Path { Data = made.Glyph, Fill = ink, Stroke = ink, StrokeThickness = made.Stroke, StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
    }

    private static Matrix Settle(Geometry outline, Matrix place, double stroke, double ppd, int pixels)
    {
        if (pixels < 2) return place;
        double[] steps = [0, -.25, .25, -.5, .5];
        double Best(bool across)
        {
            double best = 0, miss = double.MaxValue;
            foreach (double step in steps)
            {
                var moved = place;
                if (across) moved.OffsetX += step / ppd; else moved.OffsetY += step / ppd;
                double off = Math.Abs(Centre(Draw(outline, moved, stroke, ppd, pixels), pixels, across) - pixels / 2.0);
                if (off < miss - .02) { miss = off; best = step; }
            }
            return best;
        }
        double x = Best(true), y = Best(false);
        place.OffsetX += x / ppd; place.OffsetY += y / ppd;
        return place;
    }

    private static double[] Draw(Geometry outline, Matrix place, double stroke, double ppd, int pixels)
    {
        var glyph = outline.Clone(); glyph.Transform = new MatrixTransform(place);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.PushTransform(new ScaleTransform(ppd, ppd));
            context.DrawGeometry(Brushes.White, new Pen(Brushes.White, stroke) { LineJoin = PenLineJoin.Round }, glyph);
        }
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(pixels, pixels, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var bytes = new byte[pixels * pixels * 4];
        bitmap.CopyPixels(bytes, pixels * 4, 0);
        var coverage = new double[pixels * pixels];
        for (int i = 0; i < coverage.Length; i++) coverage[i] = bytes[i * 4 + 3] / 255.0;
        return coverage;
    }

    private static double Centre(double[] coverage, int pixels, bool across)
    {
        var line = new double[pixels];
        for (int y = 0; y < pixels; y++)
            for (int x = 0; x < pixels; x++)
            {
                int at = across ? x : y;
                line[at] = Math.Max(line[at], coverage[y * pixels + x]);
            }
        double strongest = line.Max();
        if (strongest <= 0) return pixels / 2.0;
        int first = Array.FindIndex(line, value => value / strongest > .05), last = Array.FindLastIndex(line, value => value / strongest > .05);
        return (first + 1 - line[first] / strongest + last + line[last] / strongest) / 2;
    }

    private static (double X, double Y) Mass(Geometry outline, Rect bounds)
    {
        double area = 0, sumX = 0, sumY = 0;
        foreach (var figure in outline.GetFlattenedPathGeometry(.01, ToleranceType.Absolute).Figures)
        {
            var from = figure.StartPoint;
            var points = new List<Point> { from };
            foreach (var segment in figure.Segments)
                if (segment is PolyLineSegment line) points.AddRange(line.Points);
                else if (segment is LineSegment single) points.Add(single.Point);
            for (int i = 0; i < points.Count; i++)
            {
                var a = points[i]; var b = points[(i + 1) % points.Count];
                double cross = a.X * b.Y - b.X * a.Y;
                area += cross; sumX += (a.X + b.X) * cross; sumY += (a.Y + b.Y) * cross;
            }
        }
        if (Math.Abs(area) < 1e-9) return (.5, .5);
        return (Math.Clamp((sumX / (3 * area) - bounds.X) / bounds.Width, 0, 1), Math.Clamp((sumY / (3 * area) - bounds.Y) / bounds.Height, 0, 1));
    }
}
