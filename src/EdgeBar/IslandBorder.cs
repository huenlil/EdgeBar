using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

public sealed class IslandBorder : Border
{
    private static readonly Brush DefaultRim = CreateRim();
    public static readonly DependencyProperty ShoulderRadiusProperty = DependencyProperty.Register(
        nameof(ShoulderRadius), typeof(double), typeof(IslandBorder),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));
    public static readonly DependencyProperty MaterialOpacityProperty = DependencyProperty.Register(
        nameof(MaterialOpacity), typeof(double), typeof(IslandBorder),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SurfaceOpacityProperty = DependencyProperty.Register(
        nameof(SurfaceOpacity), typeof(double), typeof(IslandBorder),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty RimOpacityProperty = DependencyProperty.Register(
        nameof(RimOpacity), typeof(double), typeof(IslandBorder),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));
    internal const double LeastSurface = 2 / 255d;
    public static readonly DependencyProperty TopRimOpacityProperty = DependencyProperty.Register(
        nameof(TopRimOpacity), typeof(double), typeof(IslandBorder),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GradientProperty = DependencyProperty.Register(
        nameof(Gradient), typeof(Brush), typeof(IslandBorder), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PatternProperty = DependencyProperty.Register(
        nameof(Pattern), typeof(Brush), typeof(IslandBorder), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DecorProperty = DependencyProperty.Register(
        nameof(Decor), typeof(IslandDecor), typeof(IslandBorder), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty RimBrushProperty = DependencyProperty.Register(
        nameof(RimBrush), typeof(Brush), typeof(IslandBorder), new FrameworkPropertyMetadata(DefaultRim, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((IslandBorder)d)._rim = null));
    public static readonly DependencyProperty RimWidthProperty = DependencyProperty.Register(
        nameof(RimWidth), typeof(double), typeof(IslandBorder), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender,
            (d, _) => { var island = (IslandBorder)d; island._rim = null; island._outlineKey = null; }));
    public static readonly DependencyProperty InsetProperty = DependencyProperty.Register(
        nameof(Inset), typeof(double), typeof(IslandBorder), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PixelProperty = DependencyProperty.Register(
        nameof(Pixel), typeof(double), typeof(IslandBorder), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));
    public static readonly DependencyProperty BevelBrushProperty = DependencyProperty.Register(
        nameof(BevelBrush), typeof(Brush), typeof(IslandBorder), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GlassProperty = DependencyProperty.Register(
        nameof(Glass), typeof(double), typeof(IslandBorder), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GlassDarkProperty = DependencyProperty.Register(
        nameof(GlassDark), typeof(bool), typeof(IslandBorder), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GlassBackdropProperty = DependencyProperty.Register(
        nameof(GlassBackdrop), typeof(ImageSource), typeof(IslandBorder), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GlassLightProperty = DependencyProperty.Register(
        nameof(GlassLight), typeof(Point), typeof(IslandBorder), new FrameworkPropertyMetadata(new Point(0, 0), FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush GlassSheenDark = CreateGlassSheen(dark: true);
    private static readonly Brush GlassSheenLight = CreateGlassSheen(dark: false);
    private static readonly Brush GlassTopLipDark = CreateGlassTopLip(dark: true);
    private static readonly Brush GlassTopLipLight = CreateGlassTopLip(dark: false);
    private static readonly Brush GlassBottomLipDark = CreateGlassBottomLip(dark: true);
    private static readonly Brush GlassBottomLipLight = CreateGlassBottomLip(dark: false);
    private static readonly Pen GlassBevelPenDark = CreateGlassBevelPen(dark: true);
    private static readonly Pen GlassBevelPenLight = CreateGlassBevelPen(dark: false);
    private static readonly Pen GlassMeniscusPenDark = CreateGlassMeniscusPen(dark: true);
    private static readonly Pen GlassMeniscusPenLight = CreateGlassMeniscusPen(dark: false);

    private Pen? _rim;
    private (Size Size, double Shoulder, CornerRadius Corners, double Inset, double Step, double Rim)? _outlineKey;
    private Geometry _outline = Geometry.Empty;
    private (Geometry Light, Geometry TopLight, Geometry Shade)? _bevel;
    private (double W, double H, double Shoulder, CornerRadius Corners, double Inset, IReadOnlyList<Point>? Stairs) _made;
    private (Geometry Rim, Geometry Top)? _openRim;

    static IslandBorder() => CornerRadiusProperty.OverrideMetadata(typeof(IslandBorder),
        new FrameworkPropertyMetadata(default(CornerRadius), FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));

    public double ShoulderRadius
    {
        get => (double)GetValue(ShoulderRadiusProperty);
        set => SetValue(ShoulderRadiusProperty, value);
    }

    public double MaterialOpacity
    {
        get => (double)GetValue(MaterialOpacityProperty);
        set => SetValue(MaterialOpacityProperty, value);
    }
    public double SurfaceOpacity { get => (double)GetValue(SurfaceOpacityProperty); set => SetValue(SurfaceOpacityProperty, value); }
    public double RimOpacity { get => (double)GetValue(RimOpacityProperty); set => SetValue(RimOpacityProperty, value); }
    public double TopRimOpacity { get => (double)GetValue(TopRimOpacityProperty); set => SetValue(TopRimOpacityProperty, value); }
    public Brush? Gradient { get => (Brush?)GetValue(GradientProperty); set => SetValue(GradientProperty, value); }
    public Brush? Pattern { get => (Brush?)GetValue(PatternProperty); set => SetValue(PatternProperty, value); }
    internal IslandDecor? Decor { get => (IslandDecor?)GetValue(DecorProperty); set => SetValue(DecorProperty, value); }
    public Brush RimBrush { get => (Brush)GetValue(RimBrushProperty); set => SetValue(RimBrushProperty, value); }
    public double RimWidth { get => (double)GetValue(RimWidthProperty); set => SetValue(RimWidthProperty, value); }
    public double Inset { get => (double)GetValue(InsetProperty); set => SetValue(InsetProperty, value); }
    public double Pixel { get => (double)GetValue(PixelProperty); set => SetValue(PixelProperty, value); }
    public Brush? BevelBrush { get => (Brush?)GetValue(BevelBrushProperty); set => SetValue(BevelBrushProperty, value); }
    public double Glass { get => (double)GetValue(GlassProperty); set => SetValue(GlassProperty, value); }
    public bool GlassDark { get => (bool)GetValue(GlassDarkProperty); set => SetValue(GlassDarkProperty, value); }
    public ImageSource? GlassBackdrop { get => (ImageSource?)GetValue(GlassBackdropProperty); set => SetValue(GlassBackdropProperty, value); }
    public Point GlassLight { get => (Point)GetValue(GlassLightProperty); set => SetValue(GlassLightProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var outline = Outline();
        double material = Math.Clamp(MaterialOpacity, 0, 1), surface = Math.Clamp(SurfaceOpacity, LeastSurface, 1), rim = Math.Clamp(RimOpacity, 0, 1);
        if (Glass > 0 && Pixel <= 0 && GlassBackdrop is { } backdrop)
        {
            double w = RenderSize.Width, h = RenderSize.Height;
            if (material <= 0)
            {
                drawingContext.DrawGeometry(Background, null, outline);
                return;
            }
            bool fading = material < 1;
            if (fading)
            {
                if (surface < 1) drawingContext.PushOpacity(surface);
                drawingContext.DrawGeometry(Background, null, outline);
                if (surface < 1) drawingContext.Pop();
                drawingContext.PushOpacity(material);
            }
            drawingContext.PushClip(outline);
            if (w > 0 && h > 0) drawingContext.DrawImage(backdrop, new Rect(0, 0, w, h));
            Decor?.Draw(drawingContext, RenderSize, outline);
            if (Pattern is { } pattern) drawingContext.DrawGeometry(pattern, null, outline);
            drawingContext.Pop();
            double subtleEdge = 0.28 * rim;
            if (subtleEdge > 0 && RimWidth > 0)
            {
                drawingContext.PushOpacity(subtleEdge);
                Rim(drawingContext, outline, withGlassBevel: false);
                drawingContext.Pop();
            }
            if (fading) drawingContext.Pop();
            return;
        }
        bool isFading = material < 1;
        if (surface >= 1 && rim >= 1)
        {
            if (_settledClip && !isFading && Pixel <= 0 && Glass <= 0 && Gradient is null && Pattern is null && Decor is null
                && Background is SolidColorBrush bg && bg.Color.A == 255 && bg.Opacity >= 1
                && TryDrawSettledSolid(drawingContext, outline))
                return;
            drawingContext.DrawGeometry(Background, null, outline);
            if (material <= 0) return;
            if (isFading) drawingContext.PushOpacity(material);
            Layers(drawingContext, outline);
            Rim(drawingContext, outline, withGlassBevel: true);
            if (isFading) drawingContext.Pop();
            return;
        }
        if (surface < 1) drawingContext.PushOpacity(surface);
        drawingContext.DrawGeometry(Background, null, outline);
        if (material > 0)
        {
            if (isFading) drawingContext.PushOpacity(material);
            Layers(drawingContext, outline);
            if (isFading) drawingContext.Pop();
        }
        if (surface < 1) drawingContext.Pop();
        double edge = material * rim;
        if (edge <= 0) return;
        if (edge < 1) drawingContext.PushOpacity(edge);
        Rim(drawingContext, outline, withGlassBevel: true);
        if (edge < 1) drawingContext.Pop();
    }

    private void Layers(DrawingContext drawingContext, Geometry outline)
    {
        if (Gradient is { } gradient) drawingContext.DrawGeometry(gradient, null, outline);
        Decor?.Draw(drawingContext, RenderSize, outline);
        if (Pattern is { } pattern) drawingContext.DrawGeometry(pattern, null, outline);
        if (Glass > 0) DrawLiquidGlassFallback(drawingContext, outline);
    }

    private void DrawLiquidGlassFallback(DrawingContext dc, Geometry outline)
    {
        double glass = Math.Clamp(Glass, 0, 1);
        double w = RenderSize.Width, h = RenderSize.Height;
        if (glass <= 0 || w < 2 || h < 2) return;
        bool dark = GlassDark;

        dc.PushClip(outline);
        dc.PushOpacity(glass);

        dc.DrawRectangle(dark ? GlassSheenDark : GlassSheenLight, null, new Rect(0, 0, w, h));

        double topLipH = Math.Min(16, h * 0.26);
        dc.DrawRectangle(dark ? GlassTopLipDark : GlassTopLipLight, null, new Rect(0, 0, w, topLipH));
        double bottomLipH = Math.Min(12, h * 0.18);
        dc.DrawRectangle(dark ? GlassBottomLipDark : GlassBottomLipLight, null, new Rect(0, h - bottomLipH, w, bottomLipH));

        dc.DrawGeometry(null, dark ? GlassMeniscusPenDark : GlassMeniscusPenLight, outline);

        dc.Pop();
        dc.Pop();
    }

    private static Brush CreateGlassSheen(bool dark)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0.78, 1),
            GradientStops = dark
                ? [
                    new GradientStop(Color.FromArgb(0x28, 0xEC, 0xFA, 0xFF), 0.00),
                    new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.38),
                    new GradientStop(Color.FromArgb(0x0E, 0x44, 0x5B, 0x86), 0.72),
                    new GradientStop(Color.FromArgb(0x20, 0xCA, 0xE5, 0xFF), 1.00)
                ]
                : [
                    new GradientStop(Color.FromArgb(0x46, 0xFF, 0xFF, 0xFF), 0.00),
                    new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.36),
                    new GradientStop(Color.FromArgb(0x0C, 0x3C, 0x64, 0x90), 0.74),
                    new GradientStop(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF), 1.00)
                ]
        };
        brush.Freeze();
        return brush;
    }

    private static Brush CreateGlassTopLip(bool dark)
    {
        var brush = new LinearGradientBrush(
            Color.FromArgb(dark ? (byte)0x38 : (byte)0x68, 0xF4, 0xFC, 0xFF),
            Color.FromArgb(0x00, 0xF4, 0xFC, 0xFF),
            new Point(0, 0),
            new Point(0, 1));
        brush.Freeze();
        return brush;
    }

    private static Brush CreateGlassBottomLip(bool dark)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            [
                new GradientStop(Color.FromArgb(0x00, 0x08, 0x14, 0x2B), 0.0),
                new GradientStop(Color.FromArgb(dark ? (byte)0x26 : (byte)0x18, 0x08, 0x14, 0x2B), 0.72),
                new GradientStop(Color.FromArgb(dark ? (byte)0x22 : (byte)0x40, 0xDC, 0xF2, 0xFF), 1.0)
            ]
        };
        brush.Freeze();
        return brush;
    }

    private static Pen CreateGlassBevelPen(bool dark)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0.78, 1),
            GradientStops =
            [
                new GradientStop(Color.FromArgb(dark ? (byte)0x90 : (byte)0xCC, 0xFF, 0xFF, 0xFF), 0.05),
                new GradientStop(Color.FromArgb(dark ? (byte)0x38 : (byte)0x55, 0xEF, 0xFF, 0xFF), 0.30),
                new GradientStop(Color.FromArgb(dark ? (byte)0x18 : (byte)0x28, 0x16, 0x20, 0x34), 0.54),
                new GradientStop(Color.FromArgb(dark ? (byte)0x46 : (byte)0x66, 0xBE, 0xDC, 0xFF), 0.74),
                new GradientStop(Color.FromArgb(dark ? (byte)0x84 : (byte)0xBA, 0xFF, 0xFF, 0xFF), 0.96)
            ]
        };
        brush.Freeze();
        var pen = new Pen(brush, 1.0);
        pen.Freeze();
        return pen;
    }

    private static Pen CreateGlassMeniscusPen(bool dark)
    {
        var brush = new SolidColorBrush(Color.FromArgb(dark ? (byte)0x42 : (byte)0x20, 0x06, 0x10, 0x22));
        brush.Freeze();
        var pen = new Pen(brush, 2.5);
        pen.Freeze();
        return pen;
    }

    private double EffectiveTopRim()
    {
        double value = TopRimOpacity;
        return double.IsNaN(value) ? (IsTopDocked(ShoulderRadius, CornerRadius) ? 0d : 1d) : Math.Clamp(value, 0, 1);
    }

    private void Rim(DrawingContext drawingContext, Geometry outline, bool withGlassBevel = true)
    {
        if (RimWidth <= 0) return;
        double topRim = EffectiveTopRim();
        if (_bevel is { } bevel && BevelBrush is { } shade)
        {
            drawingContext.DrawGeometry(RimBrush, null, bevel.Light);
            if (topRim > 0 && !bevel.TopLight.IsEmpty())
            {
                if (topRim < 1) drawingContext.PushOpacity(topRim);
                drawingContext.DrawGeometry(RimBrush, null, bevel.TopLight);
                if (topRim < 1) drawingContext.Pop();
            }
            drawingContext.DrawGeometry(shade, null, bevel.Shade);
        }
        else if (_settledClip)
        {
            if (topRim >= 1) drawingContext.DrawGeometry(RimBrush, null, Ring(outline, outline, openTop: false));
            else
            {
                var (open, top) = OpenRim();
                drawingContext.DrawGeometry(RimBrush, null, Ring(outline, open, openTop: true));
                if (topRim > 0 && !top.IsEmpty())
                {
                    drawingContext.PushOpacity(topRim);
                    drawingContext.DrawGeometry(RimBrush, null, TopRing(outline, top));
                    drawingContext.Pop();
                }
            }
        }
        else
        {
            if (_rim is null) { _rim = new Pen(RimBrush, RimWidth * 2); _rim.Freeze(); }
            if (topRim >= 1) drawingContext.DrawGeometry(null, _rim, outline);
            else
            {
                var (open, top) = OpenRim();
                drawingContext.DrawGeometry(null, _rim, open);
                if (topRim > 0 && !top.IsEmpty())
                {
                    drawingContext.PushOpacity(topRim);
                    drawingContext.DrawGeometry(null, _rim, top);
                    drawingContext.Pop();
                }
            }
        }
        if (withGlassBevel && Glass > 0 && Pixel <= 0)
        {
            var bevelPen = GlassDark ? GlassBevelPenDark : GlassBevelPenLight;
            double bevelOpacity = 0.55 * Math.Clamp(Glass, 0, 1);
            drawingContext.PushClip(outline);
            drawingContext.PushOpacity(bevelOpacity);
            if (topRim >= 1) drawingContext.DrawGeometry(null, bevelPen, outline);
            else
            {
                var (open, top) = OpenRim();
                drawingContext.DrawGeometry(null, bevelPen, open);
                if (topRim > 0 && !top.IsEmpty())
                {
                    drawingContext.PushOpacity(topRim);
                    drawingContext.DrawGeometry(null, bevelPen, top);
                    drawingContext.Pop();
                }
            }
            drawingContext.Pop();
            drawingContext.Pop();
        }
    }

    private (Geometry Rim, Geometry Top) OpenRim()
    {
        if (_openRim is { } made) return made;
        var (w, h, shoulder, corners, inset, stairs) = _made;
        var open = stairs is not null ? OpenTopPolygon(stairs)
            : (BuildOutline(w, h, shoulder, corners, inset, openTop: true), BuildTopEdge(w, h, shoulder, corners, inset));
        _openRim = open;
        return open;
    }

    protected override Geometry? GetLayoutClip(Size layoutSlotSize) => _settledClip ? Bounds() : Outline();
    private bool _settledClip;
    public bool SettledClip
    {
        get => _settledClip;
        set
        {
            if (_settledClip == value) return;
            _settledClip = value; InvalidateArrange(); InvalidateVisual();
            if (!value && Window.GetWindow(this) is MainWindow window) RowLayer.Check(window);
        }
    }
    private Geometry? _ring, _ringOutline;
    private double _ringWidth;
    private bool _ringOpenTop;
    private Geometry Ring(Geometry outline, Geometry rimOutline, bool openTop)
    {
        if (_ring is not null && ReferenceEquals(_ringOutline, outline) && _ringWidth == RimWidth && _ringOpenTop == openTop) return _ring;
        var widened = rimOutline.GetWidenedPathGeometry(new Pen(Brushes.Black, RimWidth * 2));
        var ring = StreamedGeometry.From(Geometry.Combine(outline, widened, GeometryCombineMode.Intersect, null));
        _ring = ring; _ringOutline = outline; _ringWidth = RimWidth; _ringOpenTop = openTop;
        return ring;
    }
    private Geometry TopRing(Geometry outline, Geometry topEdge)
    {
        var widened = topEdge.GetWidenedPathGeometry(new Pen(Brushes.Black, RimWidth * 2));
        return StreamedGeometry.From(Geometry.Combine(outline, widened, GeometryCombineMode.Intersect, null));
    }
    private RectangleGeometry? _bounds, _leftCapClip, _rightCapClip;
    private (Size Size, double Left, double Right)? _capClipKey;

    private bool TryDrawSettledSolid(DrawingContext dc, Geometry outline)
    {
        double w = RenderSize.Width, h = RenderSize.Height;
        if (w <= 0 || h <= 0 || Inset > 0) return false;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (!(dpi > 0) || !double.IsFinite(dpi)) dpi = 1;
        if (OutlineFrame.Of(w, h, ShoulderRadius, CornerRadius, 0) is not { } f) return false;
        double capL = f.Left + Math.Max(f.Bl, f.Shoulder > 0 ? 0 : f.Tl) + Math.Max(0, RimWidth);
        double capR = (f.W - f.Right) + Math.Max(f.Br, f.Shoulder > 0 ? 0 : f.Tr) + Math.Max(0, RimWidth);
        capL = Math.Ceiling(capL * dpi) / dpi;
        capR = Math.Ceiling(capR * dpi) / dpi;
        double midW = w - capL - capR;
        if (midW < 8) return false;

        if (_capClipKey != (RenderSize, capL, capR) || _leftCapClip is null || _rightCapClip is null)
        {
            _capClipKey = (RenderSize, capL, capR);
            _leftCapClip = new RectangleGeometry(new Rect(0, 0, capL, h)); _leftCapClip.Freeze();
            _rightCapClip = new RectangleGeometry(new Rect(w - capR, 0, capR, h)); _rightCapClip.Freeze();
        }

        dc.DrawRectangle(Background, null, new Rect(capL, 0, midW, h));
        double topRim = EffectiveTopRim();
        if (RimWidth > 0)
        {
            dc.DrawRectangle(RimBrush, null, new Rect(capL, h - RimWidth, midW, RimWidth));
            if (topRim >= 1) dc.DrawRectangle(RimBrush, null, new Rect(capL, 0, midW, RimWidth));
            else if (topRim > 0)
            {
                dc.PushOpacity(topRim);
                dc.DrawRectangle(RimBrush, null, new Rect(capL, 0, midW, RimWidth));
                dc.Pop();
            }
        }

        dc.PushClip(_leftCapClip);
        dc.DrawGeometry(Background, null, outline);
        Rim(dc, outline);
        dc.Pop();

        dc.PushClip(_rightCapClip);
        dc.DrawGeometry(Background, null, outline);
        Rim(dc, outline);
        dc.Pop();
        return true;
    }

    private Geometry Bounds()
    {
        var rect = new Rect(RenderSize);
        if (_bounds?.Rect != rect) { _bounds = new RectangleGeometry(rect); _bounds.Freeze(); }
        return _bounds;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (Pixel > 0) { _outlineKey = null; InvalidateArrange(); InvalidateVisual(); }
    }

    private static Brush CreateRim()
    {
        var brush = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));
        brush.Freeze();
        return brush;
    }

    internal Geometry SurfaceClip() => Outline();
    private Geometry Outline()
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, step = PixelStairs.Step(Pixel, dpi);
        var key = (RenderSize, ShoulderRadius, CornerRadius, Inset, step, RimWidth);
        if (_outlineKey == key) return _outline;
        _outlineKey = key;
        double inset = step > 0 ? Math.Round(Inset * dpi, MidpointRounding.AwayFromZero) / dpi : Inset;
        (_outline, var stairs, _bevel) = Shape(RenderSize.Width, RenderSize.Height, ShoulderRadius, CornerRadius, inset, step, RimWidth, dpi);
        _made = (RenderSize.Width, RenderSize.Height, ShoulderRadius, CornerRadius, inset, stairs);
        _openRim = null;
        return _outline;
    }

    internal static bool IsTopDocked(double shoulder, CornerRadius corners)
        => shoulder > 0 || (corners.TopLeft <= 0 && corners.TopRight <= 0);

    private static (Geometry Outline, IReadOnlyList<Point>? Stairs, (Geometry Light, Geometry TopLight, Geometry Shade)? Bevel) Shape(double w, double h, double shoulder, CornerRadius corners, double inset, double step, double rimWidth, double dpi)
    {
        if (step <= 0) return (BuildOutline(w, h, shoulder, corners, inset), null, null);
        var stairs = BuildStairs(w, h, shoulder, corners, inset, step);
        return (Polygon(stairs), stairs, rimWidth > 0 && stairs.Count >= 3 ? Bevel(stairs, PixelStairs.Step(rimWidth, dpi)) : null);
    }

    private static IReadOnlyList<Point> BuildStairs(double w, double h, double shoulderRadius, CornerRadius corners, double insetBy, double step)
    {
        var smooth = BuildOutline(w, h, shoulderRadius, corners, insetBy);
        if (smooth.IsEmpty()) return [];
        var flat = smooth.GetFlattenedPathGeometry(.02, ToleranceType.Absolute);
        var matrix = flat.Transform?.Value ?? Matrix.Identity;
        var edges = new List<((double X, double Y) A, (double X, double Y) B)>();
        foreach (var figure in flat.Figures)
        {
            var points = new List<Point> { figure.StartPoint };
            foreach (var segment in figure.Segments)
                if (segment is PolyLineSegment poly) points.AddRange(poly.Points); else if (segment is LineSegment line) points.Add(line.Point);
            for (int i = 0; i < points.Count; i++)
            {
                Point a = matrix.Transform(points[i]), b = matrix.Transform(points[(i + 1) % points.Count]);
                edges.Add(((a.X, a.Y), (b.X, b.Y)));
            }
        }
        var bounds = smooth.Bounds;
        double curve = Math.Max(Math.Max(Math.Max(corners.TopLeft, corners.TopRight), Math.Max(corners.BottomLeft, corners.BottomRight)), shoulderRadius);
        return [.. PixelStairs.Build(edges, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom, curve, step).Select(p => new Point(p.X, p.Y))];
    }

    private static Geometry Polygon(IReadOnlyList<Point> points)
    {
        if (points.Count < 3) return Geometry.Empty;
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(points[0], true, true);
            path.PolyLineTo(points.Skip(1).ToList(), true, false);
        }
        geometry.Freeze();
        return geometry;
    }

    private static (Geometry Rim, Geometry TopEdge) OpenTopPolygon(IReadOnlyList<Point> points)
    {
        if (points.Count < 3) return (Geometry.Empty, Geometry.Empty);
        double top = points.Min(p => p.Y);
        int topEdge = -1;
        for (int i = 0; i < points.Count; i++)
        {
            Point a = points[i], b = points[(i + 1) % points.Count];
            if (Math.Abs(a.Y - b.Y) < 1e-9 && Math.Abs(a.Y - top) < 1e-6 && a.X < b.X) { topEdge = i; break; }
        }
        if (topEdge < 0) return (Polygon(points), Geometry.Empty);
        int start = (topEdge + 1) % points.Count;
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(points[start], false, false);
            for (int k = 1; k < points.Count; k++)
                path.LineTo(points[(start + k) % points.Count], true, false);
        }
        geometry.Freeze();
        var topLine = new LineGeometry(points[topEdge], points[start]);
        topLine.Freeze();
        return (geometry, topLine);
    }

    // as TopLight so TopRimOpacity can fade or omit it cleanly when docked to a screen edge.
    private static (Geometry Light, Geometry TopLight, Geometry Shade) Bevel(IReadOnlyList<Point> points, double thickness)
    {
        double top = points.Count > 0 ? points.Min(p => p.Y) : double.NaN;
        var light = new GeometryGroup(); var topLight = new GeometryGroup(); var shade = new GeometryGroup();
        for (int i = 0; i < points.Count; i++)
        {
            Point a = points[i], b = points[(i + 1) % points.Count];
            if (Math.Abs(a.Y - b.Y) < 1e-9)
            {
                if (a.X < b.X)
                    (Math.Abs(a.Y - top) < 1e-6 ? topLight : light).Children.Add(new RectangleGeometry(new Rect(a.X, a.Y, b.X - a.X, thickness)));
                else shade.Children.Add(new RectangleGeometry(new Rect(b.X, a.Y - thickness, a.X - b.X, thickness)));
            }
            else if (a.Y < b.Y) shade.Children.Add(new RectangleGeometry(new Rect(a.X - thickness, a.Y, thickness, b.Y - a.Y)));
            else light.Children.Add(new RectangleGeometry(new Rect(a.X, b.Y, thickness, a.Y - b.Y)));
        }
        light.Freeze(); topLight.Freeze(); shade.Freeze();
        return (light, topLight, shade);
    }

    internal static Geometry BuildOutline(double w, double h, double shoulderRadius, CornerRadius corners, double insetBy = 0, bool openTop = false)
    {
        if (OutlineFrame.Of(w, h, shoulderRadius, corners, insetBy) is not { } f) return Geometry.Empty;
        (w, h) = (f.W, f.H);
        double shoulder = f.Shoulder, shoulderDepth = f.Depth, left = f.Left, right = f.Right, bl = f.Bl, br = f.Br, tl = f.Tl, tr = f.Tr;
        const double k = .5522847498307936;
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            if (openTop) path.BeginFigure(new Point(f.TopTo, 0), false, false);
            else
            {
                path.BeginFigure(new Point(f.TopFrom, 0), true, true);
                path.LineTo(new Point(f.TopTo, 0), true, false);
            }
            if (shoulder > 0)
            {
                path.BezierTo(new Point(w - shoulder * .28, 0), new Point(w - shoulder * .64, 0),
                    new Point(w - shoulder * .82, shoulderDepth * .18), true, true);
                path.BezierTo(new Point(right, shoulderDepth * .36), new Point(right, shoulderDepth * .72),
                    new Point(right, shoulderDepth), true, true);
            }
            else if (tr > 0)
                path.BezierTo(new Point(w - tr * (1 - k), 0), new Point(w, tr * (1 - k)),
                    new Point(w, tr), true, true);
            path.LineTo(new Point(right, h - br), true, false);
            path.BezierTo(new Point(right, h - br * (1 - k)), new Point(right - br * (1 - k), h),
                new Point(right - br, h), true, true);
            path.LineTo(new Point(left + bl, h), true, false);
            path.BezierTo(new Point(left + bl * (1 - k), h), new Point(left, h - bl * (1 - k)),
                new Point(left, h - bl), true, true);
            path.LineTo(new Point(left, shoulder > 0 ? shoulderDepth : tl), true, false);
            if (shoulder > 0)
            {
                path.BezierTo(new Point(left, shoulderDepth * .72), new Point(left, shoulderDepth * .36),
                    new Point(shoulder * .82, shoulderDepth * .18), true, true);
                path.BezierTo(new Point(shoulder * .64, 0), new Point(shoulder * .28, 0),
                    new Point(0, 0), true, true);
            }
            else if (tl > 0)
                path.BezierTo(new Point(0, tl * (1 - k)), new Point(tl * (1 - k), 0),
                    new Point(tl, 0), true, true);
        }
        if (f.Inset > 0) geometry.Transform = new TranslateTransform(f.Inset, f.Top);
        geometry.Freeze();
        return geometry;
    }

    private static Geometry BuildTopEdge(double w, double h, double shoulderRadius, CornerRadius corners, double insetBy)
    {
        if (OutlineFrame.Of(w, h, shoulderRadius, corners, insetBy) is not { } f || !(f.TopTo > f.TopFrom)) return Geometry.Empty;
        var line = new LineGeometry(new Point(f.TopFrom, 0), new Point(f.TopTo, 0));
        if (f.Inset > 0) line.Transform = new TranslateTransform(f.Inset, f.Top);
        line.Freeze();
        return line;
    }

    private readonly record struct OutlineFrame(double W, double H, double Shoulder, double Depth, double Inset, double Top,
        double Left, double Right, double Bl, double Br, double Tl, double Tr)
    {
        public double TopFrom => Shoulder > 0 ? 0 : Tl;
        public double TopTo => Shoulder > 0 ? W : W - Tr;

        public static OutlineFrame? Of(double w, double h, double shoulderRadius, CornerRadius corners, double insetBy)
        {
            if (!(w > 0) || !(h > 0)) return null;
            double shoulder = Math.Clamp(shoulderRadius, 0, Math.Min(w / 4, h / 2));
            double depth = shoulder * (7d / 16);
            double inset = Math.Clamp(insetBy, 0, Math.Min(w, h) / 4), top = shoulder > 0 ? 0 : inset;
            w -= 2 * inset; h -= top + inset;
            double left = shoulder, right = w - shoulder;
            // With shoulders the bottom corners also stay within half the height, so the limit does not jump when a shoulder
            double limit = Math.Max(0, Math.Min(shoulder > 0 ? Math.Min(h - depth, h / 2) : h / 2, (right - left) / 2));
            return new(w, h, shoulder, depth, inset, top, left, right,
                Math.Clamp(corners.BottomLeft - inset, 0, limit), Math.Clamp(corners.BottomRight - inset, 0, limit),
                Math.Clamp(corners.TopLeft - inset, 0, Math.Min(w, h) / 2), Math.Clamp(corners.TopRight - inset, 0, Math.Min(w, h) / 2));
        }
    }
}
