using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using EdgeBar.Core;

namespace EdgeBar;

internal abstract class GlideCarousel : Grid
{
    private PanelLook Look => PanelLook.Of(this);
    internal const double StartHold = GlideCycle.StartHold, EndHold = GlideCycle.EndHold, Speed = GlideCycle.Speed, Fade = GlideCycle.Fade, FadeEdge = 3;
    private FrameworkElement? _strip;
    private GlideCycle? _cycle;
    private PromptTimer? _turn;
    private Brush? _edgeMask;
    private Geometry? _restClip;
    private bool _alwaysMask;
    private bool _discrete, _enabled, _paused, _gliding;

    protected void SetEdgeMask(Brush? mask, bool always = false, Geometry? restClip = null)
    {
        _edgeMask = mask;
        _restClip = restClip;
        _alwaysMask = always;
        bool masked = always || _gliding;
        OpacityMask = masked ? mask : null;
        Clip = masked ? null : restClip;
    }
    private double _since = double.NaN, _discreteStep;
    private TimeSpan _elapsed;
    public bool Rotates { get; protected set; }
    public double Travel { get; private set; }
    public TimeSpan Elapsed => _cycle is not null ? TimeSpan.FromSeconds(At(Eased.Now)) : _elapsed;

    private DependencyProperty _axis = TranslateTransform.XProperty;

    protected void Glide(FrameworkElement strip, double travel, TimeSpan elapsed, bool animate, bool vertical = false, double discreteStep = 0)
    {
        _strip = strip; _discrete = !animate || !RowFrames.Plan.CarouselGlides; _discreteStep = Math.Max(0, discreteStep); _elapsed = elapsed;
        _axis = vertical ? TranslateTransform.YProperty : TranslateTransform.XProperty;
        Loaded += (_, _) => Update();
        Unloaded += (_, _) => Update();
        IsVisibleChanged += (_, _) => Update();
        Retarget(travel);
    }

    protected void Retarget(double travel)
    {
        if (_cycle is not null)
        {
            double now = Eased.Now;
            _elapsed = TimeSpan.FromSeconds(At(now));
            if (!double.IsNaN(_since)) _since = now;
        }
        Travel = Math.Max(0, travel);
        if (Travel <= 0)
        {
            _cycle = null; _turn?.Stop(); StopFrames(); _since = double.NaN;
            if (_strip?.RenderTransform is TranslateTransform shift) shift.SetValue(_axis, 0d);
            if (_strip is not null) _strip.Opacity = 1;
            return;
        }
        var cycle = new GlideCycle(Travel, _discrete, _discreteStep);
        _cycle = cycle;
        _elapsed = TimeSpan.FromSeconds(cycle.Wrap(_elapsed.TotalSeconds));
        bool running = !double.IsNaN(_since);
        Update();
        if (running && !double.IsNaN(_since)) Turn();
    }
    public void SetRunning(bool enabled, bool paused) { _enabled = enabled; _paused = paused; Update(); }

    private double At(double now) => _cycle is { } cycle ? cycle.Wrap(double.IsNaN(_since) ? _elapsed.TotalSeconds : _elapsed.TotalSeconds + now - _since) : 0;

    private void Update()
    {
        if (_cycle is null) return;
        bool run = IsLoaded && IsVisible && _enabled && !_paused;
        if (run == !double.IsNaN(_since)) { if (!run) Turn(); return; }
        double now = Eased.Now;
        if (run) _since = now;
        else { _elapsed = TimeSpan.FromSeconds(At(now)); _since = double.NaN; }
        Turn();
    }

    private void Turn()
    {
        if (_cycle is not { } cycle || _strip?.RenderTransform is not TranslateTransform shift) { _turn?.Stop(); StopFrames(); return; }
        double now = Eased.Now, at = At(now);
        bool running = !double.IsNaN(_since);
        _elapsed = TimeSpan.FromSeconds(at); if (running) _since = now;
        _turn ??= new PromptTimer(Dispatcher, Turn);
        Place(cycle, shift, at);
        if (!running) { _turn.Stop(); StopFrames(); return; }
        var stretch = cycle.StretchAt(at);
        if (stretch.Moving) StartFrames(); else StopFrames();
        _turn.Interval = TimeSpan.FromSeconds(Math.Max(0, stretch.End - at) + .005);
        _turn.Start();
    }

    private void Place(GlideCycle cycle, TranslateTransform shift, double at)
    {
        double offset = cycle.Shift(at), opacity = cycle.Opacity(at);
        if ((double)shift.GetValue(_axis) != offset) shift.SetValue(_axis, offset);
        if (_strip!.Opacity != opacity) _strip.Opacity = opacity;
    }

    private void StartFrames()
    {
        if (_gliding) return;
        _gliding = true;
        if (_strip is MonitorStrip readings) readings.CacheScrollingFaces(true);
        if (_edgeMask is not null)
        {
            if (Clip is not null) Clip = null;
            if (!ReferenceEquals(OpacityMask, _edgeMask)) OpacityMask = _edgeMask;
        }
        RowFrames.Start(this, Frame, static plan => plan.GlideFrames);
    }
    private void StopFrames()
    {
        if (!_gliding) return;
        _gliding = false;
        if (_strip is MonitorStrip readings) readings.CacheScrollingFaces(false);
        if (!_alwaysMask)
        {
            if (OpacityMask is not null) OpacityMask = null;
            if (!ReferenceEquals(Clip, _restClip)) Clip = _restClip;
        }
        RowFrames.Stop(this);
    }
    private bool Frame(double now)
    {
        if (!_gliding || double.IsNaN(_since) || _cycle is not { } cycle || _strip?.RenderTransform is not TranslateTransform shift) { _gliding = false; return false; }
        Place(cycle, shift, At(now));
        return true;
    }
}

internal sealed class QuotaCarousel : GlideCarousel
{
    private PanelLook Look => PanelLook.Of(this);
    private readonly Canvas _strip;
    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Text, () => AutomationProperties.GetName(this).Replace("\n", Loc.S("common.text_8")));
    internal static Grid Ring((IReadOnlyList<double?> Shares, string Color, string Tip, string Letter, bool Stale) item, double size, double thickness, double scale, PanelLook? look = null)
    {
        var Look = look ?? PanelTheme.Main;
        int count = Math.Max(1, item.Shares.Count);
        double gap = Math.Max(.5, EdgeBar.Core.CompactMusicLayout.Half((count >= 3 ? 1 : 2) * scale));
        if (count >= 3) thickness = Math.Max(.5, EdgeBar.Core.CompactMusicLayout.Half(1.5 * scale));
        var ring = count == 1 ? UI.Ring(item.Shares.Count == 0 ? 0 : item.Shares[0] ?? 0, item.Color, size, thickness, look: Look) : UI.NestedRings(item.Shares, item.Color, size, thickness, gap, Look);
        double hole = size - 2 * (count * thickness + (count - 1) * gap);
        if (item.Letter.Length > 0
            && RingLetter.Create(item.Letter, Math.Max(1, EdgeBar.Core.CompactMusicLayout.Half(7 * scale)), size, Math.Max(1, hole),
                Application.Current?.MainWindow is { } window ? VisualTreeHelper.GetDpi(window).PixelsPerDip : 1, UI.PanelFont, UI.Brush(Look.Secondary)) is { } letter)
            ring.Children.Add(letter);
        if (item.Stale) ring.Opacity = EdgeBar.Core.UsageLastSeen.Dimmed;
        return ring;
    }

    public QuotaCarousel(IReadOnlyList<(IReadOnlyList<double?> Shares, string Color, string Tip, string Letter, bool Stale)> items, double size, double thickness, double rowScale, double gap, int count, double edge,
        TimeSpan elapsed = default, bool animate = true, double? flowing = null, double cut = 0, double? rowHeight = null)
    {
        double scale = VisualTreeHelper.GetDpi(Application.Current?.MainWindow ?? (Visual)this).DpiScaleX;
        double Snap(double value) => Math.Round(value * scale, MidpointRounding.AwayFromZero) / scale;
        double step = Snap(size + gap);
        int shown = Math.Clamp(count, 0, items.Count);
        double window = flowing is { } flow ? Math.Min(Math.Max(0, flow), items.Count * step - Snap(gap)) : shown == 0 ? 0 : (shown - 1) * step + size;
        Rotates = flowing is null && shown >= 1 && shown < items.Count;
        bool cutting = flowing is not null && cut > 0;
        edge = Rotates || cutting ? Math.Min(Snap(edge), Snap(gap)) : 0;
        Width = edge + window + edge; Height = Math.Max(size, rowHeight ?? size); ClipToBounds = true;
        _strip = new Canvas { Width = items.Count * step, Height = Height, RenderTransform = new TranslateTransform() };
        for (int i = 0; i < items.Count; i++)
        {
            var ring = Ring(items[i], size, thickness, rowScale, Look);
            ring.UseLayoutRounding = false;
            Canvas.SetTop(ring, CompactLine.Middle(Height, scale) - size / 2);
            Canvas.SetLeft(ring, edge + i * step); _strip.Children.Add(ring);
        }
        var host = new Canvas(); host.Children.Add(_strip); Children.Add(host);
        AutomationProperties.SetName(this, Loc.S("common.quota_rings") + string.Join("\n", items.Select(i => i.Tip)));
        if (!Rotates && !cutting) return;
        Margin = new Thickness(-edge, 0, -edge, 0);
        var mask = Rotates ? EdgeFades(Width, edge) : CutFades(Width, edge, window, Math.Min(Snap(cut), Snap(gap)));
        if (mask.CanFreeze) mask.Freeze();
        RectangleGeometry? restClip = null;
        if (!cutting && window > 0) { restClip = new RectangleGeometry(new Rect(edge, 0, window, Height)); restClip.Freeze(); }
        SetEdgeMask(mask, always: cutting, restClip: restClip);
        Background = Brushes.Transparent;
        if (!Rotates) return;
        Glide(_strip, (items.Count - shown) * step, elapsed, animate);
    }

    internal static LinearGradientBrush CutFades(double width, double edge, double window, double cut) => new(new GradientStopCollection { new(Colors.Transparent, 0),
        new(Colors.White, edge / width), new(Colors.White, Math.Max(edge, edge + window - cut) / width), new(Colors.Transparent, (edge + window) / width), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(width, 0))
    { MappingMode = BrushMappingMode.Absolute };

    internal static LinearGradientBrush EdgeFades(double width, double edge) => new(new GradientStopCollection { new(Colors.Transparent, 0),
        new(Colors.White, edge / width), new(Colors.White, (width - edge) / width), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(width, 0))
    { MappingMode = BrushMappingMode.Absolute };
}

internal sealed class ReadingsCarousel : GlideCarousel
{
    private PanelLook Look => PanelLook.Of(this);
    public ReadingsCarousel(MonitorStrip strip, double window, double travel, double edge, TimeSpan elapsed, bool animate, double cut = 0)
        : this(strip, strip.PreferredWidth, window, travel, edge, elapsed, animate, cut) { }
    public ReadingsCarousel(DeviceStrip strip, double window, double travel, double edge, TimeSpan elapsed, bool animate)
        : this(strip, strip.PreferredWidth, window, travel, edge, elapsed, animate, 0) { }
    public ReadingsCarousel(QuotaStrip strip, double window, double travel, double edge, TimeSpan elapsed, bool animate, double cut = 0)
        : this(strip, strip.PreferredWidth, window, travel, edge, elapsed, animate, cut) { }
    public ReadingsCarousel(FrameworkElement content, double width, double window, double travel, double edge, TimeSpan elapsed, bool animate, double cut = 0)
    {
        window = Math.Max(0, window); travel = Math.Max(0, travel); cut = Math.Max(0, cut);
        Rotates = travel > 0;
        edge = Rotates || cut > 0 ? Math.Max(0, edge) : 0;
        Width = edge + window + edge; Height = content.Height; ClipToBounds = true;
        content.Width = width; content.HorizontalAlignment = HorizontalAlignment.Left; content.VerticalAlignment = VerticalAlignment.Top; content.Margin = new Thickness(0);
        content.RenderTransform = new TranslateTransform();
        Canvas.SetLeft(content, edge);
        var host = new Canvas(); host.Children.Add(content); Children.Add(host);
        if (Rotates || cut > 0)
        {
            Margin = new Thickness(-edge, 0, -edge, 0);
            var mask = Rotates ? QuotaCarousel.EdgeFades(Width, edge) : QuotaCarousel.CutFades(Width, edge, window, cut);
            if (mask.CanFreeze) mask.Freeze();
            RectangleGeometry? restClip = null;
            if (cut <= 0 && window > 0) { restClip = new RectangleGeometry(new Rect(edge, 0, window, Height)); restClip.Freeze(); }
            SetEdgeMask(mask, always: cut > 0, restClip: restClip);
            Background = Brushes.Transparent;
        }
        Glide(content, travel, elapsed, animate, discreteStep: window);
    }
}

internal sealed class ColumnCarousel : GlideCarousel
{
    private PanelLook Look => PanelLook.Of(this);
    public ColumnCarousel(FrameworkElement column, double width, double window, double travel, double edge, TimeSpan elapsed, bool animate)
    {
        window = Math.Max(0, window); travel = Math.Max(0, travel);
        Rotates = travel > 0;
        edge = Rotates ? Math.Max(0, edge) : 0;
        Width = width; Height = edge + window + edge; ClipToBounds = true;
        column.VerticalAlignment = VerticalAlignment.Top; column.RenderTransform = new TranslateTransform();
        Canvas.SetTop(column, edge);
        var host = new Canvas(); host.Children.Add(column); Children.Add(host);
        if (Rotates && edge > 0)
        {
            Margin = new Thickness(0, -edge, 0, -edge);
            var mask = new LinearGradientBrush(new GradientStopCollection { new(Colors.Transparent, 0), new(Colors.White, edge / Height),
                new(Colors.White, (Height - edge) / Height), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(0, Height)) { MappingMode = BrushMappingMode.Absolute };
            if (mask.CanFreeze) mask.Freeze();
            RectangleGeometry? restClip = null;
            if (window > 0) { restClip = new RectangleGeometry(new Rect(0, edge, Width, window)); restClip.Freeze(); }
            SetEdgeMask(mask, always: false, restClip: restClip);
            Background = Brushes.Transparent;
        }
        Glide(column, travel, elapsed, animate, vertical: true);
    }
}
