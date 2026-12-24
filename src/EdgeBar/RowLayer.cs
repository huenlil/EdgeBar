using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

internal enum RowSnap
{
    Whole,
    Nearest,
    Cover
}

internal sealed class RowPiece(Action lost, Action<RowPiece> paint)
{
    internal RowLayer? Layer;
    internal Visual? Host;
    internal Rect Local;
    internal RowSnap Snap;
    internal double LocatedAt;
    internal int X, Y, W, H;
    internal byte[]? Mask;
    internal Geometry? MaskCut;
    internal double MaskX, MaskY, MaskScale;
    internal Rect MaskAt;
    internal Geometry? SeenClip;
    internal Rect SeenRect;
    internal bool SeenInside;
    public bool On => Layer is not null;
    public double FractionX { get; internal set; }
    public double FractionY { get; internal set; }
    public int Width => W;
    public int Height => H;
    internal void Lost() => lost();
    internal void Paint() => paint(this);
    public void Blit(IntPtr source, int stride, int x, int y, int width, int height) => Layer?.Blit(this, source, stride, x, y, width, height);
    public void Leave() => Layer?.Remove(this, tell: false);
    public void Cancel() => Layer?.Unshown(this);
}

internal sealed unsafe class RowLayer
{
    public static bool Enabled { get; private set; } = Environment.GetEnvironmentVariable("EDGEBAR_ROW_LAYER") != "0";
    private static readonly List<RowLayer> Layers = [];
    private static double _heldUntil;
    private const double Relocate = .1;
    private const int LeaveFrames = 3;
    private const double EmptyKeep = 5;
    private const int EmptyWidth = 64, EmptyHeight = 16;

    private readonly MainWindow _window;
    private readonly List<RowPiece> _pieces = [];
    private readonly List<(Int32Rect Rect, int Frames)> _leaving = [];
    private IntPtr _hwnd, _dc, _dib, _stock;
    private byte* _bits;
    private int _left, _top, _width, _height;
    // What changed since the last commit, in the layer's own pixels; empty while _dirtyRight <= _dirtyLeft.
    private int _dirtyLeft, _dirtyTop, _dirtyRight, _dirtyBottom;
    private bool _shown, _posted, _watching, _leavingHooked, _afterPosted, _closed;
    private double _emptySince;

    internal RowLayer(MainWindow window)
    {
        _window = window;
        window.Closed += (_, _) => Close();
        Layers.Add(this);
#if MEM_BENCH
        if (System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(window).Handle) is { } source)
            source.AddHook((IntPtr _, int message, IntPtr _, IntPtr _, ref bool _) => { if (message == 0x000F) Paints++; return IntPtr.Zero; });
#endif
    }

    internal static int Count { get { int n = 0; foreach (var layer in Layers) n += layer._pieces.Count; return n; } }
    internal static string Describe()
    {
        var text = new System.Text.StringBuilder();
        foreach (var layer in Layers)
        {
            text.Append($"[{layer._width}x{layer._height}:");
            foreach (var piece in layer._pieces) text.Append($" {piece.Host?.GetType().Name} {piece.W}x{piece.H}@{piece.X},{piece.Y}{(piece.Mask is null ? "" : " masked")}");
            text.Append("] ");
        }
        return text.ToString();
    }
    private static readonly Dictionary<string, string> Refused = [];
    internal static string LastRefusal = "";
    private static bool No(Visual host, string why, object? what = null, object? more = null)
    {
#if MEM_BENCH
        Refused[host.GetType().Name] = LastRefusal = why + (what is Visual ? " " + what.GetType().Name : what is null ? "" : " " + what) + (more is Geometry shape ? " " + shape.GetType().Name + " " + shape.Bounds : more is null ? "" : " " + more);
#endif
        return false;
    }
    internal static void Note(string kind, string why) => Refused[kind] = why;
    internal static string Refusals() { var text = string.Join("; ", Refused.Select(pair => pair.Key + ": " + pair.Value)); Refused.Clear(); return text; }
    internal static long Commits { get; private set; }
    internal static long Holds { get; private set; }

    public static void Hold(double milliseconds)
    {
        if (!Enabled) return;
        Holds++;
        double until = Eased.Now + Math.Max(0, milliseconds) / 1000;
        if (until > _heldUntil) _heldUntil = until;
        foreach (var layer in Layers) layer.LoseAll();
    }

    public static void Check(MainWindow window) => window.RowLayerIfAny?.Verify();

    public static bool Place(RowPiece piece, Visual host, Rect local, int width, int height, RowSnap snap) => Place(piece, host, local, width, height, snap, force: false);

    private static bool Place(RowPiece piece, Visual host, Rect local, int width, int height, RowSnap snap, bool force)
    {
        double now = Eased.Now;
        if (!force && Enabled && now >= _heldUntil && piece.Layer is { _closed: false } held && ReferenceEquals(piece.Host, host) && piece.Local == local && piece.Snap == snap
            && now - piece.LocatedAt < Relocate && held._window.RowLayerOpen && host is not UIElement { IsVisible: false }) return true;
#if MEM_BENCH
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        try { return Located(piece, host, local, width, height, snap, now); }
        finally { Lookups++; LookupTicks += System.Diagnostics.Stopwatch.GetTimestamp() - started; }
    }
    internal static long Lookups, LookupTicks, CoverTicks, ClipTicks;
    private static string Ms(long ticks) => (ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("0.0");
    internal static string LookupStats() => $"lookups {Lookups} ms {Ms(LookupTicks)} cover {Ms(CoverTicks)} clip {Ms(ClipTicks)}";

    private static bool Located(RowPiece piece, Visual host, Rect local, int width, int height, RowSnap snap, double now)
    {
#endif
        piece.LocatedAt = now;
        if (!Enabled || now < _heldUntil || !Locate(piece, host, local, out var window, out var at, out var cut, out var cutAt, out double scale))
        {
            piece.Layer?.Remove(piece, tell: false);
            return false;
        }
        double fx = 0, fy = 0;
        int x, y;
        switch (snap)
        {
            case RowSnap.Whole:
                x = (int)Math.Round(at.X); y = (int)Math.Round(at.Y);
                if (Math.Abs(at.X - x) > .02 || Math.Abs(at.Y - y) > .02) { piece.Layer?.Remove(piece, tell: false); return No(host, "between pixels"); }
                break;
            case RowSnap.Nearest:
                x = (int)Math.Ceiling(at.X - .5); y = (int)Math.Ceiling(at.Y - .5);
                break;
            default:
                x = (int)Math.Floor(at.X + 1e-6); y = (int)Math.Floor(at.Y + 1e-6);
                fx = at.X - x; fy = at.Y - y;
                width = Math.Max(1, (int)Math.Ceiling(at.X + local.Width * scale - 1e-6) - x);
                height = Math.Max(1, (int)Math.Ceiling(at.Y + local.Height * scale - 1e-6) - y);
                break;
        }
        if (width <= 0 || height <= 0 || width > 8192 || height > 1024) { piece.Layer?.Remove(piece, tell: false); return false; }
        var layer = window.RowLayerFor();
        if (layer is null || layer._closed) { piece.Layer?.Remove(piece, tell: false); return false; }
        if (piece.Layer is not null && !ReferenceEquals(piece.Layer, layer)) piece.Layer.Remove(piece, tell: false);
        piece.Host = host; piece.Local = local; piece.Snap = snap;
        byte[]? mask = null;
        if (cut is not null)
        {
            double mx = at.X - x, my = at.Y - y;
            if (piece.Mask is { } known && SameCut(piece.MaskCut, cut) && known.Length == width * height && piece.MaskAt == cutAt
                && Math.Abs(piece.MaskX - mx) < 1e-3 && Math.Abs(piece.MaskY - my) < 1e-3 && piece.MaskScale == scale) mask = known;
            else
            {
                mask = MaskOf(cut, cutAt, scale, mx, my, width, height);
                piece.MaskCut = cut; piece.MaskAt = cutAt; piece.MaskX = mx; piece.MaskY = my; piece.MaskScale = scale;
            }
        }
        else piece.MaskCut = null;
        bool masked = !ReferenceEquals(mask, piece.Mask);
        piece.Mask = mask;
        return layer.Take(piece, x, y, width, height, fx, fy, masked);
    }

    private static bool Locate(RowPiece piece, Visual host, Rect local, out MainWindow window, out Point at, out Geometry? cut, out Rect cutAt, out double scale)
    {
        window = null!; at = default; cut = null; cutAt = default; scale = 1;
        if (host is UIElement { IsVisible: false }) return No(host, "hidden");
        if (Window.GetWindow(host) is not MainWindow owner) return No(host, "no window");
#if MEM_BENCH
        if (!owner.RowLayerOpen) { Forget(); return No(host, "window not at rest:", owner.RowLayerWhy); }
#else
        if (!owner.RowLayerOpen) { Forget(); return false; }
#endif
        bool expanded = owner.RowLayerExpanded;
        if (!expanded) Forget();
        var box = local;
        Visual? visual = host, top = host, over = null;
        while (visual is not null)
        {
            if (VisualTreeHelper.GetOpacity(visual) < .9995) return No(host, "opacity of", visual);
            if (VisualTreeHelper.GetEffect(visual) is not null || VisualTreeHelper.GetCacheMode(visual) is not null) return No(host, "effect or cache of", visual);
            if (VisualTreeHelper.GetOpacityMask(visual) is not null && !(visual is IRowLayerMask masked && masked.Clear(box))) return No(host, "mask of", visual);
#if MEM_BENCH
            long clipStart = System.Diagnostics.Stopwatch.GetTimestamp();
            try {
#endif
            if (VisualTreeHelper.GetClip(visual) is { } clip && !Inside(piece, clip, box))
            {
#if MEM_BENCH
                if (cut is not null || !clip.IsFrozen && clip is not RectangleGeometry) Note(host.GetType().Name + " box", box + (cut is not null ? " second cut" : " not frozen"));
#endif
                if (cut is not null) return No(host, "clip of", visual, clip);
                if (clip.IsFrozen) cut = clip;
                else if (clip is RectangleGeometry { Transform: null or { Value.IsIdentity: true } } plain)
                {
                    var copy = new RectangleGeometry(plain.Rect, plain.RadiusX, plain.RadiusY);
                    copy.Freeze(); cut = copy;
                }
                else return No(host, "clip of", visual, clip);
                cutAt = box;
            }
#if MEM_BENCH
            } finally { ClipTicks += System.Diagnostics.Stopwatch.GetTimestamp() - clipStart; }
#endif
            if (VisualTreeHelper.GetTransform(visual) is { } transform)
            {
                var m = transform.Value;
                if (Math.Abs(m.M11 - 1) > 1e-6 || Math.Abs(m.M22 - 1) > 1e-6 || Math.Abs(m.M12) > 1e-6 || Math.Abs(m.M21) > 1e-6) return No(host, "transform of", visual);
                box.Offset(m.OffsetX, m.OffsetY);
            }
            var offset = VisualTreeHelper.GetOffset(visual);
            box.Offset(offset.X, offset.Y);
            top = visual;
            var parent = VisualTreeHelper.GetParent(visual) as Visual;
#if MEM_BENCH
            long coverStart = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            if (expanded && over is null && parent is not null) over = Covered(parent, visual, box);
#if MEM_BENCH
            CoverTicks += System.Diagnostics.Stopwatch.GetTimestamp() - coverStart;
#endif
            visual = parent;
        }
        if (top is not MainWindow main || !ReferenceEquals(main, owner)) return false;
        if (over is not null) return No(host, "covered by", over, (over as FrameworkElement)?.Name);
        window = main;
        scale = main.RowLayerScale;
        if (!(scale > 0)) return false;
        at = new Point(box.X * scale, box.Y * scale);
        return double.IsFinite(at.X) && double.IsFinite(at.Y);
    }

    private static Visual? Covered(Visual parent, Visual child, Rect box)
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        if (count < 2) return null;
        bool after = false;
        for (int i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(parent, i) is not Visual sibling) continue;
            if (!after) { after = ReferenceEquals(sibling, child); continue; }
            foreach (var (rect, over, origin, drawn) in Drawn(sibling))
            {
                if (!Overlaps(rect, box)) continue;
                if (over is null) return drawn;
                var own = box; own.Offset(-origin.X, -origin.Y);
                if (over.Covers(own)) return drawn;
            }
        }
        return null;
    }

    internal static Color? GroundOf(Visual host, Rect box)
    {
        Visual visual = host;
        while (VisualTreeHelper.GetParent(visual) is Visual parent)
        {
            if (VisualTreeHelper.GetTransform(visual) is { } transform)
            {
                var m = transform.Value;
                if (m.M11 != 1 || m.M22 != 1 || m.M12 != 0 || m.M21 != 0) return null;
                box.Offset(m.OffsetX, m.OffsetY);
            }
            var offset = VisualTreeHelper.GetOffset(visual);
            box.Offset(offset.X, offset.Y);
            if (Under(parent, visual, box)) return null;
            var brush = parent switch { System.Windows.Controls.Panel panel => panel.Background, System.Windows.Controls.Border border => border.Background, System.Windows.Controls.Control control => control.Background, _ => null };
            if (brush is null or SolidColorBrush { Color.A: 0 }) { visual = parent; continue; }
            if (brush is not SolidColorBrush { Opacity: >= 1 } solid || solid.Color.A != 255) return null;
            if (parent is IslandBorder && (Window.GetWindow(parent) as MainWindow)?.Look.MarqueeBackdrop != solid.Color) return null;
            return solid.Color;
        }
        return null;
    }

    private static bool Under(Visual parent, Visual child, Rect box)
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(parent, i) is not Visual sibling) continue;
            if (ReferenceEquals(sibling, child)) return false;
            foreach (var (rect, _, _, _) in Drawn(sibling))
                if (Overlaps(rect, box)) return true;
        }
        return false;
    }

    private static readonly Dictionary<Visual, List<(Rect Rect, IRowLayerOver? Over, Vector Origin, Visual Drawn)>> DrawnKnown = [];
    internal static void Forget() { if (DrawnKnown.Count > 0) DrawnKnown.Clear(); }
    private static int _drawnPass = -1, _pass;
    private static double _drawnAt;
    private const double DrawnKeep = .5;
    private static List<(Rect, IRowLayerOver?, Vector, Visual)> Drawn(Visual sibling)
    {
        double now = Eased.Now;
        if (_drawnPass != _pass || now - _drawnAt > DrawnKeep) { DrawnKnown.Clear(); _drawnPass = _pass; _drawnAt = now; }
        if (DrawnKnown.TryGetValue(sibling, out var known)) return known;
        var list = new List<(Rect, IRowLayerOver?, Vector, Visual)>();
        Collect(sibling, default, Rect.Empty, 0, list);
        DrawnKnown[sibling] = list;
        return list;
    }

    // origin: where the coordinates of visual's parent start in those of the sibling's parent; limit: a clip on the way there,
    private static void Collect(Visual visual, Vector origin, Rect limit, int depth, List<(Rect, IRowLayerOver?, Vector, Visual)> list)
    {
        if (visual is UIElement { IsVisible: false }) return;
        if (VisualTreeHelper.GetOpacity(visual) <= 0 && visual is not UIElement { HasAnimatedProperties: true }) return;
        var transform = VisualTreeHelper.GetTransform(visual);
        var offset = VisualTreeHelper.GetOffset(visual) + origin;
        if (transform is not null && transform.Value is { M11: 1, M22: 1, M12: 0, M21: 0 } moved)
        {
            offset += new Vector(moved.OffsetX, moved.OffsetY);
            transform = null;
        }
        void Add(Rect rect, IRowLayerOver? over, Visual drawn)
        {
            rect.Offset(offset.X, offset.Y);
            if (!limit.IsEmpty) rect.Intersect(limit);
            if (!rect.IsEmpty && rect.Width > 0 && rect.Height > 0) list.Add((rect, over, offset, drawn));
        }
        if (transform is not null && !transform.Value.IsIdentity || depth >= 10)
        {
            var all = VisualTreeHelper.GetDescendantBounds(visual);
            if (all.IsEmpty) return;
            if (transform is not null) all = transform.TransformBounds(all);
            Add(all, null, visual);
            return;
        }
        if (visual is IRowLayerOver over) { var all = VisualTreeHelper.GetDescendantBounds(visual); if (!all.IsEmpty) Add(all, over, visual); return; }
        if (VisualTreeHelper.GetClip(visual) is { } clip)
        {
            var bound = clip.Bounds; bound.Offset(offset.X, offset.Y);
            limit = limit.IsEmpty ? bound : Rect.Intersect(limit, bound);
            if (limit.IsEmpty) return;
        }
        var content = VisualTreeHelper.GetContentBounds(visual);
        if (!content.IsEmpty) Add(content, null, visual);
        int count = VisualTreeHelper.GetChildrenCount(visual);
        for (int i = 0; i < count; i++)
            if (VisualTreeHelper.GetChild(visual, i) is Visual child) Collect(child, offset, limit, depth + 1, list);
    }

    private static bool Overlaps(Rect a, Rect b) => a.Left < b.Right - .01 && b.Left < a.Right - .01 && a.Top < b.Bottom - .01 && b.Top < a.Bottom - .01;

    private static bool SameCut(Geometry? known, Geometry cut) => ReferenceEquals(known, cut)
        || known is RectangleGeometry a && cut is RectangleGeometry b && a.Rect == b.Rect && a.RadiusX == b.RadiusX && a.RadiusY == b.RadiusY && a.Transform is null or { Value.IsIdentity: true } && b.Transform is null or { Value.IsIdentity: true };

    private static bool Inside(RowPiece piece, Geometry clip, Rect box)
    {
        if (clip is RectangleGeometry { Transform: null or { Value.IsIdentity: true } } rectangle)
        {
            var rect = rectangle.Rect;
            double rx = rectangle.RadiusX, ry = rectangle.RadiusY;
            rect = new Rect(rect.X + rx - .01, rect.Y + ry - .01, Math.Max(0, rect.Width - 2 * rx + .02), Math.Max(0, rect.Height - 2 * ry + .02));
            return rect.Contains(box);
        }
        if (!clip.IsFrozen) return false;
        if (ReferenceEquals(piece.SeenClip, clip) && piece.SeenRect == box) return piece.SeenInside;
        bool inside = clip.Bounds.Contains(box) && clip.FillContains(new RectangleGeometry(box));
        piece.SeenClip = clip; piece.SeenRect = box; piece.SeenInside = inside;
        return inside;
    }

    private static byte[] MaskOf(Geometry cut, Rect at, double scale, double fx, double fy, int width, int height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var place = new MatrixTransform(scale, 0, 0, scale, fx - at.X * scale, fy - at.Y * scale); place.Freeze();
            dc.PushTransform(place);
            dc.DrawGeometry(Brushes.White, null, cut);
            dc.Pop();
        }
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var pixels = new byte[width * height * 4];
        target.CopyPixels(pixels, width * 4, 0);
        var mask = new byte[width * height];
        for (int i = 0; i < mask.Length; i++) mask[i] = pixels[i * 4 + 3];
        return mask;
    }

    private bool Take(RowPiece piece, int x, int y, int width, int height, double fx, double fy, bool masked)
    {
        bool known = ReferenceEquals(piece.Layer, this);
        bool same = known && piece.X == x && piece.Y == y && piece.W == width && piece.H == height
            && Math.Abs(piece.FractionX - fx) < 1e-3 && Math.Abs(piece.FractionY - fy) < 1e-3;
        if (same && !masked) return true;
        if (known && !same) { Remove(piece, tell: false); return false; }
        if (!known)
        {
            foreach (var (rect, _) in _leaving)
                if (x < rect.X + rect.Width && rect.X < x + width && y < rect.Y + rect.Height && rect.Y < y + height) return false;
        }
        if (!Fit(x, y, width, height)) { if (known) Drop(piece); return false; }
        piece.X = x; piece.Y = y; piece.W = width; piece.H = height; piece.FractionX = fx; piece.FractionY = fy;
        if (!known)
        {
            piece.Layer = this; _pieces.Add(piece);
            if (!_watching) { _watching = true; _window.LayoutUpdated += LayoutMoved; }
        }
        Clear(x, y, width, height);
        piece.Paint();
        return true;
    }

    private bool Fit(int x, int y, int width, int height)
    {
        if (_hwnd != IntPtr.Zero && x >= _left && y >= _top && x + width <= _left + _width && y + height <= _top + _height) return true;
        int left = x, top = y, right = x + width, bottom = y + height;
        foreach (var piece in _pieces)
        {
            if (piece.W <= 0) continue;
            left = Math.Min(left, piece.X); top = Math.Min(top, piece.Y);
            right = Math.Max(right, piece.X + piece.W); bottom = Math.Max(bottom, piece.Y + piece.H);
        }
        foreach (var (rect, _) in _leaving)
        {
            left = Math.Min(left, rect.X); top = Math.Min(top, rect.Y);
            right = Math.Max(right, rect.X + rect.Width); bottom = Math.Max(bottom, rect.Y + rect.Height);
        }
        left = (int)Math.Floor(left / 64.0) * 64; right = (int)Math.Ceiling(right / 64.0) * 64;
        top = (int)Math.Floor(top / 16.0) * 16; bottom = (int)Math.Ceiling(bottom / 16.0) * 16;
        _emptySince = 0;
        return Surface(left, top, right - left, bottom - top);
    }

    private bool Surface(int left, int top, int width, int height)
    {
        if (_closed) return false;
        IntPtr parent = new WindowInteropHelper(_window).Handle;
        if (parent == IntPtr.Zero) return false;
        IntPtr screen = Win.GetDC(IntPtr.Zero);
        IntPtr dc = Win.CreateCompatibleDC(screen);
        Win.ReleaseDC(IntPtr.Zero, screen);
        var info = new Win.BITMAPINFOHEADER { biSize = 40, biWidth = width, biHeight = -height, biPlanes = 1, biBitCount = 32 };
        IntPtr bits = IntPtr.Zero;
        IntPtr dib = dc == IntPtr.Zero ? IntPtr.Zero : Win.CreateDIBSection(dc, ref info, 0, out bits, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero || bits == IntPtr.Zero)
        {
            if (dib != IntPtr.Zero) Win.DeleteObject(dib);
            if (dc != IntPtr.Zero) Win.DeleteDC(dc);
            Fail(); return false;
        }
        IntPtr stock = Win.SelectObject(dc, dib);
        byte* fresh = (byte*)bits;
        new Span<byte>(fresh, width * height * 4).Clear();
        if (_bits != null)
        {
            int x0 = Math.Max(left, _left), x1 = Math.Min(left + width, _left + _width), y0 = Math.Max(top, _top), y1 = Math.Min(top + height, _top + _height);
            long bytes = (x1 - x0) * 4L;
            if (bytes > 0)
                for (int y = y0; y < y1; y++)
                    Buffer.MemoryCopy(_bits + ((y - _top) * _width + x0 - _left) * 4, fresh + ((y - top) * width + x0 - left) * 4, bytes, bytes);
        }
        if (_hwnd == IntPtr.Zero)
        {
            _hwnd = Win.Create(parent, left, top, width, height);
            if (_hwnd == IntPtr.Zero) { Win.SelectObject(dc, stock); Win.DeleteDC(dc); Win.DeleteObject(dib); Fail(); return false; }
        }
        else _moving = true;
        FreeSurface();
        _dc = dc; _dib = dib; _stock = stock; _bits = fresh;
        _left = left; _top = top; _width = width; _height = height;
        _dirtyLeft = 0; _dirtyTop = 0; _dirtyRight = width; _dirtyBottom = height;
        Commit();
        return true;
    }

    private void FreeSurface()
    {
        if (_dc != IntPtr.Zero) { if (_stock != IntPtr.Zero) Win.SelectObject(_dc, _stock); Win.DeleteDC(_dc); }
        if (_dib != IntPtr.Zero) Win.DeleteObject(_dib);
        _dc = _dib = _stock = IntPtr.Zero; _bits = null;
    }

    private static void Fail()
    {
        Enabled = false;
        foreach (var layer in Layers.ToArray()) layer.LoseAll();
    }

    internal void Blit(RowPiece piece, IntPtr source, int stride, int x, int y, int width, int height)
    {
        if (!ReferenceEquals(piece.Layer, this) || _bits == null) return;
        int x0 = Math.Max(0, x), y0 = Math.Max(0, y), x1 = Math.Min(piece.W, x + width), y1 = Math.Min(piece.H, y + height);
        if (x1 <= x0 || y1 <= y0) return;
        int left = piece.X - _left, top = piece.Y - _top;
        if (left < 0 || top < 0 || left + piece.W > _width || top + piece.H > _height) return;
        byte* from = (byte*)source;
        if (piece.Mask is { } mask && mask.Length == piece.W * piece.H)
        {
            fixed (byte* share = mask)
                for (int row = y0; row < y1; row++)
                {
                    byte* s = from + row * stride + x0 * 4, d = _bits + ((top + row) * _width + left + x0) * 4, m = share + row * piece.W + x0;
                    for (int i = x0; i < x1; i++, s += 4, d += 4, m++)
                    {
                        int c = *m;
                        if (c == 255) { *(uint*)d = *(uint*)s; continue; }
                        if (c == 0) { *(uint*)d = 0; continue; }
                        d[0] = (byte)((s[0] * c + 127) / 255); d[1] = (byte)((s[1] * c + 127) / 255);
                        d[2] = (byte)((s[2] * c + 127) / 255); d[3] = (byte)((s[3] * c + 127) / 255);
                    }
                }
        }
        else
        {
            long bytes = (x1 - x0) * 4;
            for (int row = y0; row < y1; row++)
                Buffer.MemoryCopy(from + row * stride + x0 * 4, _bits + ((top + row) * _width + left + x0) * 4, bytes, bytes);
        }
        Dirty(left + x0, top + y0, left + x1, top + y1);
    }

    private void Clear(int x, int y, int width, int height)
    {
        if (_bits == null) return;
        int x0 = Math.Max(0, x - _left), y0 = Math.Max(0, y - _top), x1 = Math.Min(_width, x - _left + width), y1 = Math.Min(_height, y - _top + height);
        if (x1 <= x0 || y1 <= y0) return;
        for (int row = y0; row < y1; row++) new Span<byte>(_bits + (row * _width + x0) * 4, (x1 - x0) * 4).Clear();
        Dirty(x0, y0, x1, y1);
    }

    private void Dirty(int x0, int y0, int x1, int y1)
    {
        if (_dirtyRight <= _dirtyLeft) { _dirtyLeft = x0; _dirtyTop = y0; _dirtyRight = x1; _dirtyBottom = y1; }
        else
        {
            _dirtyLeft = Math.Min(_dirtyLeft, x0); _dirtyTop = Math.Min(_dirtyTop, y0);
            _dirtyRight = Math.Max(_dirtyRight, x1); _dirtyBottom = Math.Max(_dirtyBottom, y1);
        }
        Post();
    }

    private void Post()
    {
        if (_posted || RowFrames.Ticking) return;
        _posted = true;
        _window.Dispatcher.BeginInvoke(DispatcherPriority.Render, () => { _posted = false; Commit(); });
    }

    internal static void CommitAll() { foreach (var layer in Layers) layer.Commit(); }

    // Hands Windows what changed since the last commit.
    private bool _moving;
    private static bool s_destinationKnown, s_destinationOnScreen;
    private Win.POINT Destination(IntPtr parent)
    {
        var point = new Win.POINT { x = _left, y = _top };
        if (s_destinationOnScreen) Win.ClientToScreen(parent, ref point);
        return point;
    }
    private bool Placed(IntPtr parent)
    {
        if (!Win.GetWindowRect(_hwnd, out var rect)) return true;
        var point = new Win.POINT { x = rect.left, y = rect.top };
        Win.ScreenToClient(parent, ref point);
        return point.x == _left && point.y == _top && rect.right - rect.left == _width && rect.bottom - rect.top == _height;
    }

    private void Commit()
    {
        if (_closed || _hwnd == IntPtr.Zero || _dc == IntPtr.Zero) return;
        bool wanted = _pieces.Count > 0 || _leaving.Count > 0;
        if (_dirtyRight > _dirtyLeft || _moving)
        {
            var size = new Win.SIZE { cx = _width, cy = _height }; var zero = new Win.POINT();
            var blend = new Win.BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            var dirty = new Win.RECT { left = _dirtyLeft, top = _dirtyTop, right = _dirtyRight, bottom = _dirtyBottom };
            IntPtr parent = _moving ? new WindowInteropHelper(_window).Handle : IntPtr.Zero;
            var destination = _moving ? Destination(parent) : default;
            var info = new Win.UPDATELAYEREDWINDOWINFO
            {
                cbSize = sizeof(Win.UPDATELAYEREDWINDOWINFO), hdcSrc = _dc, psize = &size, pptSrc = &zero, pblend = &blend, dwFlags = 2 ,
                prcDirty = _moving ? null : &dirty, pptDst = _moving ? &destination : null
            };
            _dirtyRight = _dirtyLeft = 0;
            if (!Win.UpdateLayeredWindowIndirect(_hwnd, ref info)) { Fail(); return; }
            Commits++;
            if (_moving)
            {
                _moving = false;
#if MEM_BENCH
                LayerPicture.Note($"surface {_left},{_top} {_width}x{_height} placed {Placed(parent)} screen {s_destinationOnScreen} known {s_destinationKnown}");
#endif
                if (!Placed(parent))
                {
                    if (!s_destinationKnown) { s_destinationOnScreen = !s_destinationOnScreen; s_destinationKnown = true; }
                    destination = Destination(parent);
                    info.pptDst = &destination;
                    if (!Win.UpdateLayeredWindowIndirect(_hwnd, ref info) || !Placed(parent))
                        Win.SetWindowPos(_hwnd, IntPtr.Zero, _left, _top, _width, _height, Win.Quietly);
                }
                else s_destinationKnown = true;
            }
        }
        if (wanted && !_shown) { _shown = true; Win.SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0, Win.Quietly | Win.SWP_NOMOVE | Win.SWP_NOSIZE | Win.SWP_SHOWWINDOW); }
        if (wanted) _emptySince = 0;
        else if (_emptySince == 0) _emptySince = Eased.Now;
        else if (Eased.Now - _emptySince > EmptyKeep && (_width > EmptyWidth || _height > EmptyHeight)) Surface(_left, _top, EmptyWidth, EmptyHeight);
    }

    internal void Remove(RowPiece piece, bool tell)
    {
        if (!ReferenceEquals(piece.Layer, this)) return;
#if MEM_BENCH
        if (_window.RowLayerExpanded) LayerPicture.Note($"remove {piece.Host?.GetType().Name} tell {tell}");
#endif
        var rect = new Int32Rect(piece.X, piece.Y, piece.W, piece.H);
        Drop(piece);
        if (rect.Width > 0 && _bits != null)
        {
            _leaving.Add((rect, LeaveFrames));
            if (!_leavingHooked) { _leavingHooked = true; CompositionTarget.Rendering += LeavingFrame; }
        }
        else Post();
        if (tell) piece.Lost();
    }

    internal void Unshown(RowPiece piece)
    {
        if (!ReferenceEquals(piece.Layer, this)) return;
        var rect = new Int32Rect(piece.X, piece.Y, piece.W, piece.H);
        Drop(piece);
        Clear(rect.X, rect.Y, rect.Width, rect.Height);
        Repaint(rect);
        Post();
    }

    private void Drop(RowPiece piece)
    {
        piece.Layer = null; piece.Host = null; piece.W = piece.H = 0;
        _pieces.Remove(piece);
        if (_pieces.Count == 0 && _watching) { _watching = false; _window.LayoutUpdated -= LayoutMoved; }
    }

    private void LeavingFrame(object? sender, EventArgs e)
    {
        bool due = false;
        for (int i = 0; i < _leaving.Count; i++)
        {
            var (rect, frames) = _leaving[i];
            frames = Shown.Known ? 0 : frames - 1;
            _leaving[i] = (rect, frames);
            if (frames <= 0) due = true;
        }
        if (!due) return;
        if (!Shown.Known) { ClearLeft(); return; }
        if (_afterPosted) return;
        _afterPosted = true;
        _window.Dispatcher.BeginInvoke(DispatcherPriority.Send, AfterFrame);
    }

    private void AfterFrame()
    {
        _afterPosted = false;
        if (_closed) return;
        bool late = false;
        EventHandler seen = (_, _) => late = true;
        _window.LayoutUpdated += seen;
        try { _window.UpdateLayout(); } finally { _window.LayoutUpdated -= seen; }
        if (late) LateLayouts++;
        Shown.Wait(_window.Dispatcher);
        ClearLeft();
    }
    internal static long LateLayouts { get; private set; }
    internal static long Paints;

    private void ClearLeft()
    {
        var cleared = new List<Int32Rect>();
        for (int i = _leaving.Count - 1; i >= 0; i--)
        {
            if (_leaving[i].Frames > 0) continue;
            var rect = _leaving[i].Rect;
            _leaving.RemoveAt(i);
            Clear(rect.X, rect.Y, rect.Width, rect.Height);
            cleared.Add(rect);
        }
#if MEM_BENCH
        if (cleared.Count > 0 && _window.RowLayerExpanded) LayerPicture.Note($"clearLeft {cleared.Count}");
#endif
        foreach (var rect in cleared) Repaint(rect);
        if (cleared.Count > 0) { _posted = false; Commit(); }
        if (_leaving.Count == 0 && _leavingHooked) { _leavingHooked = false; CompositionTarget.Rendering -= LeavingFrame; }
    }

    private static class Shown
    {
        private static readonly System.Reflection.MethodInfo? From, Complete;
        public static bool Known { get; private set; }
        static Shown()
        {
            try
            {
                var context = typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext");
                const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
                From = context?.GetMethod("From", any, null, [typeof(Dispatcher)], null);
                Complete = context?.GetMethod("CompleteRender", any, null, Type.EmptyTypes, null);
                Known = From is not null && Complete is not null && From.IsStatic && !Complete.IsStatic;
            }
            catch { Known = false; }
        }
        public static void Wait(Dispatcher dispatcher)
        {
            if (!Known) return;
            try { Complete!.Invoke(From!.Invoke(null, [dispatcher]), null); }
            catch { Known = false; }
        }
    }

    private void Repaint(Int32Rect rect)
    {
        foreach (var piece in _pieces.ToArray())
            if (ReferenceEquals(piece.Layer, this) && piece.X < rect.X + rect.Width && rect.X < piece.X + piece.W && piece.Y < rect.Y + rect.Height && rect.Y < piece.Y + piece.H)
                piece.Paint();
    }

    private void LoseAll()
    {
        foreach (var piece in _pieces.ToArray()) Remove(piece, tell: true);
    }

    private void LayoutMoved(object? sender, EventArgs e) => Verify();

    private void Verify()
    {
        if (_pieces.Count == 0) return;
        _pass++;
        VerifyPieces();
    }

    private void VerifyPieces()
    {
        foreach (var piece in _pieces.ToArray())
        {
            if (!ReferenceEquals(piece.Layer, this) || piece.Host is not { } host) continue;
            int w = piece.W, h = piece.H;
            if (!Place(piece, host, piece.Local, w, h, piece.Snap, force: _window.RowLayerExpanded)) piece.Lost();
        }
    }

    private void Close()
    {
        if (_closed) return;
        foreach (var piece in _pieces.ToArray()) { Drop(piece); piece.Lost(); }
        _closed = true;
        _leaving.Clear();
        if (_leavingHooked) { _leavingHooked = false; CompositionTarget.Rendering -= LeavingFrame; }
        if (_hwnd != IntPtr.Zero) { Win.DestroyWindow(_hwnd); _hwnd = IntPtr.Zero; }
        FreeSurface();
        Layers.Remove(this);
    }

    private static class Win
    {
        public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOREDRAW = 8, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_NOCOPYBITS = 0x100;
        public const uint Quietly = SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOREDRAW | SWP_NOCOPYBITS;
        private const string ClassName = "EdgeBarRowLayer";
        private static WndProc? s_proc;
        private static ushort s_class;

        public static IntPtr Create(IntPtr parent, int x, int y, int width, int height)
        {
            if (s_class == 0)
            {
                s_proc = Proc;
                var wc = new WNDCLASSEX { cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(s_proc), hInstance = GetModuleHandle(null), lpszClassName = ClassName };
                s_class = RegisterClassEx(ref wc);
                if (s_class == 0) return IntPtr.Zero;
            }
            const int WS_CHILD = 0x40000000, WS_DISABLED = 0x08000000;
            const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_NOACTIVATE = 0x08000000;
            return CreateWindowEx(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE, ClassName, "", WS_CHILD | WS_DISABLED, x, y, width, height, parent, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        }

        private static IntPtr Proc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l) => msg == 0x84  ? -1  : DefWindowProc(hwnd, msg, w, l);

        private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; }
        [StructLayout(LayoutKind.Sequential)]
        public struct UPDATELAYEREDWINDOWINFO
        {
            public int cbSize; public IntPtr hdcDst; public POINT* pptDst; public SIZE* psize; public IntPtr hdcSrc; public POINT* pptSrc; public uint crKey; public BLENDFUNCTION* pblend; public uint dwFlags; public RECT* prcDirty;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEX
        {
            public int cbSize, style; public IntPtr lpfnWndProc; public int cbClsExtra, cbWndExtra; public IntPtr hInstance, hIcon, hCursor, hbrBackground;
            public string? lpszMenuName; public string lpszClassName; public IntPtr hIconSm;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr hwnd, ref POINT point);
        [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool UpdateLayeredWindowIndirect(IntPtr hwnd, ref UPDATELAYEREDWINDOWINFO info);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    }
}

internal interface IRowLayerOver
{
    bool Covers(Rect box);
}

internal interface IRowLayerMask
{
    bool Clear(Rect box);
}
