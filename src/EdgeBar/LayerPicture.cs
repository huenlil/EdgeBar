using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EdgeBar;

internal sealed class LayerPicture(UIElement host, Action<DrawingContext> paint)
{
    private readonly UIElement _host = host;
    private readonly Action<DrawingContext> _paint = paint;
    private RowPiece? _piece;
    private MainWindow? _owner;
    private bool _on, _pending;
    private int _atlasY;
    private SolidColorBrush? _ground;
    private static readonly Dictionary<Color, SolidColorBrush> Grounds = [];
    private static SolidColorBrush Ground(Color color)
    {
        if (Grounds.TryGetValue(color, out var brush)) return brush;
        brush = new SolidColorBrush(color);
        brush.Freeze();
        return Grounds[color] = brush;
    }
    public bool On => _on;
    public bool HidesHost => _on && _wpfFrames == 0;
    private int _wpfFrames;
    private const int WpfFrames = 3;
    private static readonly List<LayerPicture> Waiting = [];
    private static void Counted(object? sender, EventArgs e)
    {
        for (int i = Waiting.Count - 1; i >= 0; i--)
        {
            var picture = Waiting[i];
            if (picture._wpfFrames > 0 && --picture._wpfFrames > 0) continue;
            Waiting.RemoveAt(i);
            if (picture._on) picture._host.InvalidateVisual();
        }
        if (Waiting.Count == 0) CompositionTarget.Rendering -= Counted;
    }

    public bool Show(bool render = false)
    {
        if (!_on && (_owner ??= Window.GetWindow(_host) as MainWindow)?.RowLayerOpen != true) return false;
        return Take(render);
    }

    private bool Take(bool render)
    {
        var size = _host.RenderSize;
        bool on = _host.IsVisible && size.Width > 0 && size.Height > 0
            && RowLayer.Place(_piece ??= new RowPiece(Lost, _ => Repaint()), _host, new Rect(size), 0, 0, RowSnap.Cover);
        if (!on)
        {
            if (_on) { _on = false; _wpfFrames = 0; if (!render) _host.InvalidateVisual(); }
#if MEM_BENCH
            Note($"refused {_host.GetType().Name} {RowLayer.LastRefusal}");
#endif
            return false;
        }
        if (!_on)
        {
            _on = true;
            _ground = RowLayer.GroundOf(_host, new Rect(size)) is { } ground ? Ground(ground) : null;
#if MEM_BENCH
            Takes++; if (_ground is not null) Grounded++;
            Note($"take {_host.GetType().Name} ground {_ground is not null}");
#endif
            Queue();
            if (!s_flushing) { Flush(); RowLayer.CommitAll(); }
            if (_ground is not null)
            {
                _wpfFrames = WpfFrames;
                if (Waiting.Count == 0) CompositionTarget.Rendering += Counted;
                if (!Waiting.Contains(this)) Waiting.Add(this);
            }
            else if (!render) _host.InvalidateVisual();
            return true;
        }
        Queue();
        return true;
    }

    private void Repaint()
    {
        if (!_on) return;
#if MEM_BENCH
        Note($"repaint {_host.GetType().Name} flushing {s_flushing}");
#endif
        Queue();
        if (!s_flushing) Flush();
    }

    public void Off()
    {
        if (!_on) return;
#if MEM_BENCH
        Note($"off {_host.GetType().Name}");
#endif
        _piece?.Leave(); _on = false; _wpfFrames = 0; _host.InvalidateVisual();
        RowLayer.Forget();
    }

    private void Lost()
    {
        if (!_on) return;
#if MEM_BENCH
        Note($"lost {_host.GetType().Name}");
#endif
        _on = false; _wpfFrames = 0;
        _host.InvalidateVisual();
    }

    private static List<LayerPicture> Pending = [], s_spare = [];
    private static bool s_flushPosted, s_flushing;
    private static DrawingVisual? s_visual;
    private static RenderTargetBitmap? s_target;
    private static byte[]? s_pixels;
    private const int Gap = 4;
    private const int KeepBitmap = 3000;
    private static DispatcherTimer? s_release;

    private void Queue()
    {
        if (_pending || s_flushing) return;
        _pending = true;
        Pending.Add(this);
        if (s_flushPosted) return;
        s_flushPosted = true;
        _host.Dispatcher.BeginInvoke(DispatcherPriority.Render, Flush);
    }

    private static unsafe void Flush()
    {
        s_flushPosted = false;
        var pictures = Pending;
        (Pending, s_spare) = (s_spare, Pending);
        Pending.Clear();
        long started = Stopwatch.GetTimestamp();
        int width = 0, height = 0, count = 0;
        foreach (var picture in pictures)
        {
            picture._pending = false;
            if (picture._piece is not { On: true } piece || !picture._on) continue;
            picture._atlasY = height;
            width = Math.Max(width, piece.Width);
            height += piece.Height + Gap;
            count++;
        }
        if (count == 0 || width <= 0 || height <= 0) { pictures.Clear(); return; }
        width = (width + 63) / 64 * 64; height = (height + 63) / 64 * 64;
        s_visual ??= new DrawingVisual();
        s_flushing = true;
        try
        {
#if MEM_BENCH
            long painting = Stopwatch.GetTimestamp();
#endif
            using var dc = s_visual.RenderOpen();
            foreach (var picture in pictures)
            {
                if (picture._piece is not { On: true } piece || !picture._on) continue;
                if (picture._ground is { } ground) dc.DrawRectangle(ground, null, new Rect(0, picture._atlasY, piece.Width, piece.Height));
                double scale = VisualTreeHelper.GetDpi(picture._host).DpiScaleX;
                dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, piece.FractionX, picture._atlasY + piece.FractionY));
                picture._paint(dc);
                dc.Pop();
            }
#if MEM_BENCH
            PaintTicks += Stopwatch.GetTimestamp() - painting;
#endif
        }
        finally { s_flushing = false; }
#if MEM_BENCH
        long rendering = Stopwatch.GetTimestamp();
#endif
        if (s_target is null || s_target.PixelWidth < width || s_target.PixelHeight < height)
            s_target = new RenderTargetBitmap(Math.Max(width, s_target?.PixelWidth ?? 0), Math.Max(height, s_target?.PixelHeight ?? 0), 96, 96, PixelFormats.Pbgra32);
        else s_target.Clear();
        s_target.Render(s_visual);
#if MEM_BENCH
        RenderTicks += Stopwatch.GetTimestamp() - rendering;
#endif
        foreach (var picture in pictures)
        {
            if (picture._piece is not { On: true } piece || !picture._on) continue;
            int w = Math.Min(piece.Width, s_target.PixelWidth), h = Math.Min(piece.Height, s_target.PixelHeight - picture._atlasY);
            if (w <= 0 || h <= 0) continue;
            int stride = w * 4;
            if (s_pixels is null || s_pixels.Length < stride * h) s_pixels = new byte[stride * h];
            s_target.CopyPixels(new Int32Rect(0, picture._atlasY, w, h), s_pixels, stride, 0);
            fixed (byte* pixels = s_pixels) piece.Blit((IntPtr)pixels, stride, 0, 0, w, h);
        }
        pictures.Clear();
        s_release ??= new DispatcherTimer(TimeSpan.FromMilliseconds(KeepBitmap), DispatcherPriority.Background, (_, _) =>
        {
            s_release!.Stop();
            s_target = null; s_pixels = null; s_visual = null;
        }, Dispatcher.CurrentDispatcher);
        s_release.Stop(); s_release.Start();
#if MEM_BENCH
        Flushes++; Pictures += count; FlushTicks += Stopwatch.GetTimestamp() - started;
#endif
    }

#if MEM_BENCH
    internal static readonly List<string> Events = [];
    internal static void Note(string what) { if (Events.Count < 4000) Events.Add(DateTime.Now.ToString("HH:mm:ss.fff") + " " + what); }
    internal static string TakeEvents() { var text = string.Join(" | ", Events); Events.Clear(); return text; }
    internal static long Takes, Grounded, Flushes, Pictures, FlushTicks, PaintTicks, RenderTicks;
    private static string Ms(long ticks) => (ticks * 1000.0 / Stopwatch.Frequency).ToString("0.0");
    internal static string Stats() => $"takes {Takes} grounded {Grounded} flushes {Flushes} drawn {Pictures} ms {Ms(FlushTicks)} paint {Ms(PaintTicks)} render {Ms(RenderTicks)}";
#endif
}
