namespace EdgeBar.Core;

public static class SurfaceSnap
{
    private static double Nearest(double value) => Math.Floor(value + .5 + 1e-7);

    private static bool Usable(double scale, double a, double b, double c, double d, double e) =>
        double.IsFinite(scale) && scale > 0 && double.IsFinite(a) && double.IsFinite(b) && double.IsFinite(c) && double.IsFinite(d) && double.IsFinite(e);

    public static double Width(double from, double to, double e, double scale, double page)
    {
        if (!Usable(scale, from, to, page, 0, e) || e <= 0) return from;
        if (Math.Abs(e - 1) < 1e-9) return to;
        return WidthPixels(from, to, e, scale, page) / scale;
    }

    private static double WidthPixels(double from, double to, double e, double scale, double page)
    {
        double linear = (from + (to - from) * e) * scale;
        if (Math.Abs(to - from) * scale < 2) return linear;
        return OfParity(linear, PageParity(page, scale));
    }

    private const double SettleBy = .5;

    private static double PageParity(double page, double scale) => Math.Abs(Math.Round(page * scale)) % 2;

    private static double OfParity(double pixels, double parity) => Math.Max(0, 2 * Nearest((pixels - parity) / 2) + parity);

    public static double Left(double fromLeft, double toLeft, double fromWidth, double toWidth, double e, double scale, double page)
    {
        if (!Usable(scale, fromLeft, toLeft, fromWidth, toWidth, e) || !double.IsFinite(page) || Math.Abs(e) < 1e-9) return fromLeft;
        if (Math.Abs(e - 1) < 1e-9) return toLeft;
        return fromWidth > toWidth ? Anchored(toLeft, fromLeft, toWidth, fromWidth, 1 - e, scale, page) : Anchored(fromLeft, toLeft, fromWidth, toWidth, e, scale, page);
    }

    private static double Anchored(double fromLeft, double toLeft, double fromWidth, double toWidth, double e, double scale, double page)
    {
        double centre = fromLeft + fromWidth / 2 + (toLeft + toWidth / 2 - (fromLeft + fromWidth / 2)) * e;
        double width = WidthPixels(fromWidth, toWidth, e, scale, page), start = 0, end = 0;
        if (Math.Abs(toWidth - fromWidth) * scale >= 2)
        {
            double parity = PageParity(page, scale);
            start = fromWidth * scale - OfParity(fromWidth * scale, parity);
            end = toWidth * scale - OfParity(toWidth * scale, parity);
        }
        double anchor = toLeft * scale;
        double at = centre * scale - (width + start + (end - start) * Math.Clamp(e / SettleBy, 0, 1)) / 2;
        return (Math.Round(anchor) + Nearest(at - anchor)) / scale;
    }
}
