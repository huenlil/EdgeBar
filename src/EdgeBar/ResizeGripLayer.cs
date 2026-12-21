using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

internal sealed class ResizeGripLayer : RasterTextElement, IRowLayerOver
{
    private PanelLook Look => PanelLook.Of(this);
    public enum Form { None, Panel, Compact, Move }

    private static readonly Brush Catch = Frozen(new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)));
    private Form _form;
    private DipRect _rect;
    private double _header, _radius;
    private bool _line, _dragging;
    private ResizeEdges _armed, _lit;
    private string _label = "";
    private Eased _near = new(0, Eased.Hover), _nearTop = new(0, Eased.Hover), _top = new(0, Eased.Hover), _left = new(0, Eased.Hover), _right = new(0, Eased.Hover), _bottom = new(0, Eased.Hover), _badge = new(0, Eased.Hover);

    public ResizeGripLayer() { Focusable = false; SnapsToDevicePixels = false; }

    public Form Shape => _form;
    public DipRect Rect => _rect;
    private Transform _upright = Transform.Identity;
    public Transform Upright { get => _upright; set { _upright = value; InvalidateVisual(); } }

    public void Show(Form form, DipRect rect, double header, double radius, bool line)
    {
        if (form == _form && rect == _rect && header == _header && radius == _radius && line == _line) return;
        bool formChanged = form != _form;
        _form = form; _rect = rect; _header = header; _radius = radius; _line = line;
        if (formChanged) { _armed = ResizeEdges.None; Light(ResizeEdges.None, false, ""); Near(0, 0); }
        InvalidateVisual();
    }

    private Geometry _moveOutline = Geometry.Empty;
    private bool _moveHangs, _moveThin;
    private Eased _moveShown = new(0, Eased.Hover);
    public void ShowMove(DipRect rect, Geometry outline, bool hangs, bool thin)
    {
        if (_form == Form.Move && rect == _rect && ReferenceEquals(outline, _moveOutline) && hangs == _moveHangs && thin == _moveThin) return;
        if (_form != Form.Move)
        {
            Show(Form.Move, rect, 0, 0, false);
            _moveShown = new(0, Eased.Hover);
            if (_moveShown.Set(1, Motion.Enabled)) Motion.Start(this, Step);
        }
        _rect = rect; _moveOutline = outline; _moveHangs = hangs; _moveThin = thin;
        InvalidateVisual();
    }

    private const double MoveCatch = 6;
    public bool OverMove(Point point) => _form == Form.Move && point.X >= _rect.X - MoveCatch && point.X <= _rect.Right + MoveCatch && point.Y >= _rect.Y - MoveCatch && point.Y <= _rect.Bottom + MoveCatch;

    public ResizeEdges EdgeAt(Point point) => _form switch
    {
        Form.Panel => ResizeGrips.Panel(point.X, point.Y, _rect, _header),
        Form.Compact => ResizeGrips.Compact(point.X, point.Y, _rect, _line),
        _ => ResizeEdges.None
    };

    public void Arm(ResizeEdges end)
    {
        if (end == _armed) return;
        _armed = end;
        InvalidateVisual();
    }

    public void Near(double value, double top)
    {
        value = Math.Clamp(value, 0, 1); top = Math.Clamp(top, 0, 1);
        if (Math.Abs(value - _near.Target) < .02 && Math.Abs(top - _nearTop.Target) < .02) return;
        bool moving = _near.Set(value, Motion.Enabled);
        moving |= _nearTop.Set(top, Motion.Enabled);
        if (moving) Motion.Start(this, Step); else InvalidateVisual();
        HintsChanged();
    }

    public void Light(ResizeEdges edges, bool dragging, string label)
    {
        bool moving = _left.Set(edges.HasFlag(ResizeEdges.Left) ? 1 : 0, Motion.Enabled);
        moving |= _right.Set(edges.HasFlag(ResizeEdges.Right) ? 1 : 0, Motion.Enabled);
        moving |= _bottom.Set(edges.HasFlag(ResizeEdges.Bottom) ? 1 : 0, Motion.Enabled);
        moving |= _top.Set(edges.HasFlag(ResizeEdges.Top) ? 1 : 0, Motion.Enabled);
        moving |= _badge.Set(dragging && label.Length > 0 ? 1 : 0, Motion.Enabled);
        bool changed = edges != _lit || dragging != _dragging || label != _label;
        _lit = edges; _dragging = dragging; if (label.Length > 0) _label = label;
        if (moving) Motion.Start(this, Step); else if (changed) InvalidateVisual();
        HintsChanged();
    }

    private bool _hinting;
    private bool Hinting(double now)
    {
        static bool On(in Eased eased, double now) => eased.Target > .01 || eased.At(now) > .01;
        return On(_near, now) || On(_nearTop, now) || On(_top, now) || On(_left, now) || On(_right, now) || On(_bottom, now) || On(_badge, now);
    }
    private void HintsChanged()
    {
        bool hinting = _form == Form.Panel && Hinting(Eased.Now);
        if (hinting == _hinting) return;
        _hinting = hinting;
        if (hinting && Window.GetWindow(this) is MainWindow window) RowLayer.Check(window);
    }

    public bool Covers(Rect box)
    {
        if (_form == Form.Move) return true;
        if (_form != Form.Panel || !Hinting(Eased.Now)) return false;
        foreach (var strip in ResizeGrips.PanelStrips(_rect, _header)) if (Box(strip).IntersectsWith(box)) return true;
        return _badge.Target > .01 && new Rect(_rect.Right - 200, _rect.Bottom - 50, 200, 50).IntersectsWith(box);
    }

    private bool Step(double now)
    {
        InvalidateVisual();
        return _near.Moving(now) || _nearTop.Moving(now) || _top.Moving(now) || _left.Moving(now) || _right.Moving(now) || _bottom.Moving(now) || _badge.Moving(now) || _moveShown.Moving(now);
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, 0);

    protected override HitTestResult? HitTestCore(PointHitTestParameters parameters)
    {
        if (_form == Form.Move) return OverMove(parameters.HitPoint) || IsMouseCaptured ? new PointHitTestResult(this, parameters.HitPoint) : null;
        var edge = EdgeAt(parameters.HitPoint);
        if (edge == ResizeEdges.None) return null;
        if (_form == Form.Compact && edge != _armed && !IsMouseCaptured) return null;
        return new PointHitTestResult(this, parameters.HitPoint);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_form == Form.None) return;
        double now = Eased.Now;
        if (_form == Form.Move)
        {
            var r = _rect;
            drawing.DrawRectangle(Catch, null, new Rect(r.X - MoveCatch, r.Y - MoveCatch, Math.Max(0, r.Width) + 2 * MoveCatch, Math.Max(0, r.Height) + 2 * MoveCatch));
            double shown = Lit(_moveShown, now);
            drawing.PushTransform(new TranslateTransform(r.X, r.Y));
            MoveLook.Surface(drawing, _moveOutline, shown, veil: true, look: Look);
            MoveLook.Outline(drawing, _moveOutline, shown, _moveHangs, look: Look);
            double size = MoveLook.IconSize(_moveThin ? 28 : Math.Min(r.Width, r.Height));
            MoveLook.Icon(drawing, new Point(r.Width / 2, _moveThin ? r.Height + 4 + size / 2 : r.Height / 2), size, shown, look: Look);
            drawing.Pop();
            return;
        }
        if (_form == Form.Panel)
        {
            foreach (var strip in ResizeGrips.PanelStrips(_rect, _header)) drawing.DrawRectangle(Catch, null, Box(strip));
            PanelHints(drawing, now);
        }
        else
        {
            if (_armed != ResizeEdges.None || IsMouseCaptured)
                foreach (var end in new[] { ResizeEdges.Left, ResizeEdges.Right })
                    if (_armed == end || IsMouseCaptured) drawing.DrawRectangle(Catch, null, Box(ResizeGrips.CompactZone(_rect, _line, end)));
            CompactHints(drawing, now);
        }
        Badge(drawing, now);
    }

    private static Rect Box(DipRect r) => new(r.X, r.Y, Math.Max(0, r.Width), Math.Max(0, r.Height));

    private void PanelHints(DrawingContext drawing, double now)
    {
        double near = Math.Clamp(_near.At(now), 0, 1), left = Lit(_left, now), right = Lit(_right, now), bottom = Lit(_bottom, now);
        double nearTop = Math.Clamp(_nearTop.At(now), 0, 1), top = Lit(_top, now);
        var r = _rect;
        Handle(drawing, new Point(r.X + r.Width / 2, r.Y + HandleInset), false, nearTop, top);
        if (near + left + right + bottom < .01) return;
        double below = r.Y + _header, middle = below + (r.Bottom - _radius - below) / 2;
        if (left > .01) Glow(drawing, new Point(r.X, below + 6), new Point(r.X, r.Bottom - _radius), -1, left);
        if (right > .01) Glow(drawing, new Point(r.Right, below + 6), new Point(r.Right, r.Bottom - _radius), 1, right);
        if (bottom > .01) Glow(drawing, new Point(r.X + _radius, r.Bottom), new Point(r.Right - _radius, r.Bottom), 1, bottom);
        if (Math.Min(bottom, left) > .01) Corner(drawing, true, Math.Min(bottom, left));
        if (Math.Min(bottom, right) > .01) Corner(drawing, false, Math.Min(bottom, right));
        Handle(drawing, new Point(r.X + HandleInset, middle), true, near, left);
        Handle(drawing, new Point(r.Right - HandleInset, middle), true, near, right);
        Handle(drawing, new Point(r.X + r.Width / 2, r.Bottom - HandleInset), false, near, bottom);
    }

    private void CompactHints(DrawingContext drawing, double now)
    {
        var r = _rect;
        double height = _line ? 12 : Math.Max(10, r.Height * .62), y = r.Y + r.Height / 2;
        foreach (var (end, eased) in new[] { (ResizeEdges.Left, _left), (ResizeEdges.Right, _right) })
        {
            double lit = Lit(eased, now), armed = _armed == end ? .45 : 0, a = Math.Max(lit, armed);
            if (a < .01) continue;
            double x = end == ResizeEdges.Left ? r.X - HandleGap : r.Right + HandleGap;
            Bar(drawing, Snap(new Rect(x - HandleWidth / 2, y - height / 2, HandleWidth, height)), a, lit);
        }
    }

    private static double Lit(Eased eased, double now) => Math.Clamp(eased.At(now), 0, 1);

    private const double HandleWidth = 4, HandleLength = 34, HandleGrowth = 14, HandleInset = 7, HandleGap = 7;

    internal static string AccentOf(PanelLook look) => ColorMath.Distance(look.Hex("accent"), look.Hex("surface")) < 60 ? look.Hex("textPrimary") : look.Hex("accent");
    internal static double GlowOf(PanelLook look) => look.Current.IsDark ? 1 : .55;
    private string Accent => AccentOf(Look);
    private double GlowStrength => GlowOf(Look);
    private Pen Rim => _rim is { } rim && rim.Color == Look.Hex("surface") ? rim.Pen : (_rim = (Look.Hex("surface"), Frozen(new Pen(UI.Brush(Look.Hex("surface")), 1)))).Value.Pen;
    private static (string Color, Pen Pen)? _rim;

    private static double Round(Rect bar) => Math.Min(bar.Width, bar.Height) / 2;

    private static void Bound(DrawingContext drawing, Rect around, double margin)
    {
        around.Inflate(margin, margin);
        drawing.PushClip(Frozen(new RectangleGeometry(around)));
    }

    private void Bar(DrawingContext drawing, Rect bar, double opacity, double lit)
    {
        Bound(drawing, bar, 8);
        try { BarWithin(drawing, bar, opacity, lit); } finally { drawing.Pop(); }
    }
    private void BarWithin(DrawingContext drawing, Rect bar, double opacity, double lit)
    {
        drawing.PushOpacity(opacity);
        if (lit > .01)
        {
            drawing.PushOpacity(lit);
            for (int i = 3; i >= 1; i--)
            {
                var halo = bar; halo.Inflate(i * 1.6, i * 1.6);
                drawing.PushOpacity(.09 * (4 - i) * GlowStrength);
                drawing.DrawRoundedRectangle(UI.Brush(Accent), null, halo, Round(halo), Round(halo));
                drawing.Pop();
            }
            drawing.Pop();
        }
        var rim = bar; rim.Inflate(.5, .5);
        drawing.PushOpacity(.55);
        drawing.DrawRoundedRectangle(null, Rim, rim, Round(rim), Round(rim));
        drawing.Pop();
        drawing.DrawRoundedRectangle(UI.Brush(Look.Tertiary), null, bar, Round(bar), Round(bar));
        drawing.PushOpacity(lit);
        drawing.DrawRoundedRectangle(UI.Brush(Accent), null, bar, Round(bar), Round(bar));
        drawing.Pop();
        drawing.Pop();
    }

    private void Handle(DrawingContext drawing, Point center, bool vertical, double near, double lit)
    {
        double opacity = Math.Max(near * .6, lit);
        if (opacity < .01) return;
        double length = HandleLength + HandleGrowth * lit;
        var bar = vertical ? new Rect(center.X - HandleWidth / 2, center.Y - length / 2, HandleWidth, length) : new Rect(center.X - length / 2, center.Y - HandleWidth / 2, length, HandleWidth);
        Bar(drawing, Snap(bar), opacity, lit);
    }

    private Rect Snap(Rect bar)
    {
        double ppd = MonitorDraw.PixelsPerDip(this);
        double Px(double dip) => Math.Round(dip * ppd) / ppd;
        double thick = Math.Max(1, Math.Round(HandleWidth * ppd)) / ppd;
        return bar.Width <= bar.Height
            ? new Rect(Px(bar.X + bar.Width / 2 - thick / 2), Px(bar.Y), thick, Px(bar.Height))
            : new Rect(Px(bar.X), Px(bar.Y + bar.Height / 2 - thick / 2), Px(bar.Width), thick);
    }

    private static readonly Dictionary<(string, bool), Brush> Fades = [];
    private static Brush Fade(string color, bool vertical)
    {
        if (Fades.TryGetValue((color, vertical), out var brush)) return brush;
        var c = (Color)ColorConverter.ConvertFromString(color);
        var stops = new GradientStopCollection
        {
            new(Color.FromArgb(0, c.R, c.G, c.B), 0), new(c, .3), new(c, .7), new(Color.FromArgb(0, c.R, c.G, c.B), 1)
        };
        brush = Frozen(new LinearGradientBrush(stops, vertical ? new Point(0, 0) : new Point(0, 0), vertical ? new Point(0, 1) : new Point(1, 0)));
        if (Fades.Count > 32) Fades.Clear();
        Fades[(color, vertical)] = brush;
        return brush;
    }
    private void Glow(DrawingContext drawing, Point from, Point to, int outside, double lit)
    {
        bool vertical = from.X == to.X;
        double length = vertical ? to.Y - from.Y : to.X - from.X;
        if (length < 8) return;
        var brush = Fade(Accent, vertical);
        Bound(drawing, new Rect(from, to), 8);
        drawing.PushOpacity(lit);
        for (int i = 0; i <= 4; i++)
        {
            double offset = i == 0 ? -1.5 * outside : (i - .5) * outside, alpha = i == 0 ? .95 : .34 / i * GlowStrength;
            var line = vertical ? new Rect(from.X + offset - (i == 0 ? 1 : .5), from.Y, i == 0 ? 2 : 1, length) : new Rect(from.X, from.Y + offset - (i == 0 ? 1 : .5), length, i == 0 ? 2 : 1);
            drawing.PushOpacity(alpha);
            drawing.DrawRectangle(brush, null, line);
            drawing.Pop();
        }
        drawing.Pop();
        drawing.Pop();
    }

    private void Corner(DrawingContext drawing, bool left, double lit)
    {
        var r = _rect;
        double radius = Math.Max(4, _radius - 1.5);
        var start = left ? new Point(r.X + 1.5, r.Bottom - _radius) : new Point(r.Right - 1.5, r.Bottom - _radius);
        var end = left ? new Point(r.X + _radius, r.Bottom - 1.5) : new Point(r.Right - _radius, r.Bottom - 1.5);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(start, false, false);
            context.ArcTo(end, new Size(radius, radius), 0, false, left ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, true, false);
        }
        geometry.Freeze();
        var pen = new Pen(UI.Brush(Accent), 2.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        Bound(drawing, new Rect(start, end), 6);
        drawing.PushOpacity(lit);
        drawing.DrawGeometry(null, pen, geometry);
        drawing.Pop();
        drawing.Pop();
    }

    private void Badge(DrawingContext drawing, double now)
    {
        double opacity = Lit(_badge, now);
        if (opacity < .01 || _label.Length == 0) return;
        double ppd = MonitorDraw.PixelsPerDip(this), size = _form == Form.Panel ? 12 : 11;
        var text = MonitorDraw.Text(_label, size, Look.Primary, ppd, strong: true);
        double width = Math.Ceiling(text.WidthIncludingTrailingWhitespace) + 16, height = Math.Ceiling(size * 1.7);
        var upright = _upright.Value;
        bool turned = upright.M11 == 0;
        double across = turned ? height : width, deep = turned ? width : height;
        double x = _form == Form.Panel ? _rect.Right - 14 - across : _rect.X + _rect.Width / 2 - across / 2;
        double y = _form == Form.Panel ? _rect.Bottom - 12 - deep : _rect.Bottom + 4;
        var centre = new Point(Math.Round(x) + across / 2, Math.Round(y) + deep / 2);
        var box = new Rect(centre.X - width / 2, centre.Y - height / 2, width, height);
        drawing.PushTransform(new MatrixTransform(upright.M11, upright.M12, upright.M21, upright.M22,
            centre.X - (centre.X * upright.M11 + centre.Y * upright.M21), centre.Y - (centre.X * upright.M12 + centre.Y * upright.M22)));
        Bound(drawing, box, 4);
        drawing.PushOpacity(opacity);
        drawing.DrawRoundedRectangle(UI.Brush(Look.Glass("tooltip")), new Pen(UI.Brush(Look.Hex("tooltipBorder")), 1), box, height / 2, height / 2);
        GlyphPaint.Draw(drawing, text, new Point(box.X + 8, box.Y + (height - text.Height) / 2), this, paintedBackground: true);
        drawing.Pop(); drawing.Pop(); drawing.Pop();
    }

    private static T Frozen<T>(T freezable) where T : Freezable { freezable.Freeze(); return freezable; }
}
