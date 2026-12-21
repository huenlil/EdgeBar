using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EdgeBar.Core;

namespace EdgeBar;

internal sealed class IslandDecor
{
    private const double SeaMinHeight = 90, SeaFullHeight = 140;
    private const double Tile = 150;
    private const int TilesKept = 8;
    private static readonly Dictionary<Color, Brush> CausticTiles = [];
    private readonly PanelDecor _decor;
    private Size? _for;
    private DrawingGroup? _scene;
    private RectangleGeometry? _water, _glint, _light, _shadeClip;
    private GuidelineSet? _guides;
    private TranslateTransform? _lightShift;
    private MatrixTransform? _shadePlace;

    public IslandDecor(PanelDecor decor) => _decor = decor;

    public static IslandDecor? For(PanelPalette palette) => palette.Effects.Decor is { } decor ? new IslandDecor(decor) : null;
    internal static void ClearCaches() => CausticTiles.Clear();

    public void Draw(DrawingContext dc, Size size, Geometry outline)
    {
        if (size.Width < 2 || size.Height <= SeaMinHeight) return;
        _scene ??= Build();
        if (_for != size) { Place(size); _for = size; }
        if (_scene.Children.Count == 0) return;
        dc.PushClip(outline);
        dc.DrawDrawing(_scene);
        dc.Pop();
    }

    private DrawingGroup Build()
    {
        var scene = new DrawingGroup();
        if (_decor.Horizon is { } horizon)
        {
            Color shallow = ToColor(horizon.Sea), deep = ToColor(horizon.Deep);
            var water = Frozen(new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0, shallow.R, shallow.G, shallow.B), 0), new(shallow, .08), new(deep, 1)
            }, new Point(0, 0), new Point(0, 1)));
            scene.Children.Add(new GeometryDrawing(water, null, _water = new RectangleGeometry()));
            if (horizon.Line is { } line)
            {
                var light = ToColor(line);
                var glint = Frozen(new LinearGradientBrush(new GradientStopCollection
                {
                    new(Color.FromArgb(0, light.R, light.G, light.B), 0), new(light, .5), new(Color.FromArgb(0, light.R, light.G, light.B), 1)
                }, new Point(0, 0), new Point(1, 0)));
                scene.GuidelineSet = _guides = new GuidelineSet(null, [0, 0]);
                scene.Children.Add(new GeometryDrawing(glint, null, _glint = new RectangleGeometry()));
            }
        }
        if (_decor.Caustics is { } caustics)
        {
            scene.Children.Add(new DrawingGroup
            {
                Transform = _lightShift = new TranslateTransform(),
                Children = { new GeometryDrawing(Caustics(ToColor(caustics)), null, _light = new RectangleGeometry()) }
            });
        }
        if (_decor.Palm is { } palm)
        {
            var shade = new DrawingGroup { Transform = _shadePlace = new MatrixTransform(), Children = { Palm(ToColor(palm)) } };
            scene.Children.Add(_decor.Horizon is null ? shade : new DrawingGroup { ClipGeometry = _shadeClip = new RectangleGeometry(), Children = { shade } });
        }
        return scene;
    }

    private void Place(Size size)
    {
        double w = size.Width, h = size.Height;
        _scene!.Opacity = Math.Min(1, (h - SeaMinHeight) / (SeaFullHeight - SeaMinHeight));
        double seaTop = _decor.Horizon is { } horizon ? Math.Round(h * horizon.At) : 0;
        if (_water is not null) _water.Rect = new Rect(0, seaTop, w, h - seaTop);
        if (_glint is not null)
        {
            _glint.Rect = new Rect(0, seaTop - .5, w, 1);
            _guides!.GuidelinesY[0] = seaTop - .5; _guides.GuidelinesY[1] = seaTop + .5;
        }
        if (_light is not null)
        {
            double dx = w / 2 % Tile;
            _lightShift!.X = dx;
            _light.Rect = new Rect(-dx, seaTop, w, h - seaTop);
        }
        if (_shadePlace is not null)
        {
            double frond = Math.Min(120, h * .5);
            _shadePlace.Matrix = new Matrix(frond, 0, 0, frond, w - frond * .72, -frond * .2);
            if (_shadeClip is not null) _shadeClip.Rect = new Rect(0, 0, w, seaTop);
        }
    }

    private static Brush Caustics(Color color)
    {
        if (CausticTiles.TryGetValue(color, out var cached)) return cached;
        if (CausticTiles.Count >= TilesKept) CausticTiles.Clear();
        const int size = 256;
        var pixels = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                double u = 2 * Math.PI * x / size, v = 2 * Math.PI * y / size;
                double a = Math.Sin(2 * u + 1.6 * Math.Sin(v + .7 * Math.Sin(2 * u)));
                double b = Math.Sin(3 * v + 1.3 * Math.Sin(2 * u - .9));
                double c = Math.Sin(u + 2 * v + 1.1 * Math.Sin(3 * u));
                static double Ridge(double s) { double d = 1 - Math.Min(1, Math.Abs(s) / .3); return d * d * (3 - 2 * d); }
                double light = Math.Max(Ridge(a), Math.Max(Ridge(b) * .85, Ridge(c) * .7));
                byte alpha = (byte)Math.Round(color.A * light);
                int i = (y * size + x) * 4;
                pixels[i] = (byte)(color.B * alpha / 255); pixels[i + 1] = (byte)(color.G * alpha / 255); pixels[i + 2] = (byte)(color.R * alpha / 255); pixels[i + 3] = alpha;
            }
        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size * 4);
        bitmap.Freeze();
        var brush = new ImageBrush(bitmap) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, Tile, Tile), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
        brush.Freeze();
        return CausticTiles[color] = brush;
    }

    private static Drawing Palm(Color color)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            Point Stem(double t) => new(1.05 - .95 * t, -.05 + .5 * t * t + .12 * t);
            Point Tangent(double t) { var a = Stem(Math.Max(0, t - .01)); var b = Stem(Math.Min(1, t + .01)); var d = b - a; d.Normalize(); return new Point(d.X, d.Y); }
            for (int i = 0; i < 15; i++)
            {
                double t = .08 + i * .062;
                var at = Stem(t); var dir = Tangent(t);
                double length = .2 + .26 * Math.Sin(Math.PI * Math.Min(1, t * 1.05));
                foreach (int side in new[] { -1, 1 })
                {
                    var normal = new Vector(-dir.Y * side, dir.X * side);
                    var along = new Vector(dir.X, dir.Y);
                    var tip = at + (normal * .85 + along * .55) * length;
                    var width = .028 * (1 - .5 * t);
                    var bend = at + (normal * .45 + along * .1) * length + new Vector(0, .03);
                    g.BeginFigure(at + along * width, true, true);
                    g.QuadraticBezierTo(bend + along * width, tip, true, true);
                    g.QuadraticBezierTo(bend - along * width, at - along * width, true, true);
                }
            }
            g.BeginFigure(Stem(0) + new Vector(0, -.012), true, true);
            for (int i = 1; i <= 10; i++) g.LineTo(Stem(i / 10.0) + new Vector(0, -.012 * (1 - i / 10.0)), true, true);
            for (int i = 10; i >= 0; i--) g.LineTo(Stem(i / 10.0) + new Vector(0, .012 * (1 - i / 10.0)), true, true);
        }
        geometry.Freeze();
        var drawing = new GeometryDrawing(UI.Brush(color), null, geometry);
        drawing.Freeze();
        return drawing;
    }

    private static Color ToColor(ThemeColor color) => Color.FromArgb(color.A, color.R, color.G, color.B);
    private static T Frozen<T>(T freezable) where T : Freezable { freezable.Freeze(); return freezable; }
}
