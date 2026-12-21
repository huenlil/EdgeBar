namespace EdgeBar.Core;

public readonly record struct EdgeFrame(ScreenEdge Edge, double ScreenWidth, double ScreenHeight, double Line)
{
    public static EdgeFrame For(ScreenEdge edge, double screenWidth, double screenHeight, DipRect work, bool? overTaskbar = null)
    {
        double w = Finite(screenWidth), h = Finite(screenHeight);
        bool valid = double.IsFinite(work.X) && double.IsFinite(work.Y) && double.IsFinite(work.Width) && double.IsFinite(work.Height) && work.Width > 0 && work.Height > 0;
        bool over = overTaskbar ?? edge == ScreenEdge.Top;
        double line = edge switch
        {
            ScreenEdge.Bottom => over || !valid ? h : Math.Clamp(work.Bottom, 0, h),
            ScreenEdge.Left => over || !valid ? 0 : Math.Clamp(work.X, 0, w),
            ScreenEdge.Right => over || !valid ? w : Math.Clamp(work.Right, 0, w),
            _ => over || !valid ? 0 : Math.Clamp(work.Y, 0, h)
        };
        return new(Enum.IsDefined(edge) ? edge : ScreenEdge.Top, w, h, line);
    }

    public bool Across => Edge is ScreenEdge.Left or ScreenEdge.Right;

    public DipRect Monitor => Edge switch
    {
        ScreenEdge.Bottom => new(0, 0, ScreenWidth, Line),
        ScreenEdge.Left => new(0, 0, ScreenHeight, Math.Max(0, ScreenWidth - Line)),
        ScreenEdge.Right => new(0, 0, ScreenHeight, Line),
        _ => new(0, 0, ScreenWidth, Math.Max(0, ScreenHeight - Line))
    };

    public DipRect FromScreen(DipRect r) => Edge switch
    {
        ScreenEdge.Bottom => new(r.X, Line - r.Bottom, r.Width, r.Height),
        ScreenEdge.Left => new(r.Y, r.X - Line, r.Height, r.Width),
        ScreenEdge.Right => new(r.Y, Line - r.Right, r.Height, r.Width),
        _ => new(r.X, r.Y - Line, r.Width, r.Height)
    };

    public DipRect ToScreen(DipRect r) => Edge switch
    {
        ScreenEdge.Bottom => new(r.X, Line - r.Bottom, r.Width, r.Height),
        ScreenEdge.Left => new(r.Y + Line, r.X, r.Height, r.Width),
        ScreenEdge.Right => new(Line - r.Bottom, r.X, r.Height, r.Width),
        _ => new(r.X, r.Y + Line, r.Width, r.Height)
    };

    public (double X, double Y) FromScreen(double dx, double dy) => Edge switch
    {
        ScreenEdge.Bottom => (dx, -dy),
        ScreenEdge.Left => (dy, dx),
        ScreenEdge.Right => (dy, -dx),
        _ => (dx, dy)
    };

    public (double X, double Y) ToScreen(double fx, double fy) => Edge switch
    {
        ScreenEdge.Bottom => (fx, -fy),
        ScreenEdge.Left => (fy, fx),
        ScreenEdge.Right => (-fy, fx),
        _ => (fx, fy)
    };

    public (double M11, double M12, double M21, double M22) Matrix => Edge switch
    {
        ScreenEdge.Bottom => (1, 0, 0, -1),
        ScreenEdge.Left => (0, 1, 1, 0),
        ScreenEdge.Right => (0, 1, -1, 0),
        _ => (1, 0, 0, 1)
    };
    public (double M11, double M12, double M21, double M22) Upright => Edge switch
    {
        ScreenEdge.Bottom => (1, 0, 0, -1),
        ScreenEdge.Left => (0, 1, 1, 0),
        ScreenEdge.Right => (0, -1, 1, 0),
        _ => (1, 0, 0, 1)
    };

    private static double Finite(double value) => double.IsFinite(value) ? Math.Max(0, value) : 0;
}
