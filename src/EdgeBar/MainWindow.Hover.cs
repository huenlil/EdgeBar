using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public partial class MainWindow
{
    private Rect CompactHoverScreenRect()
    {
        if (PresentationSource.FromVisual(Stage) is null) return Rect.Empty;
        var zone = HoverZoneOnStage(shifted: true);
        return new Rect(Stage.PointToScreen(new Point(zone.Left, zone.Top)), Stage.PointToScreen(new Point(zone.Right, zone.Bottom)));
    }

    private (double Top, double Height, double Left, double Width) HoverExtensionBox(bool expanded)
    {
        if (expanded) return (0, 0, double.NaN, double.NaN);
        var zone = HoverZoneOnStage();
        double beyond = Collapsed.Style == CompactStyle.Line && !IsIconHidden ? Collapsed.Surface.Height + PixelShift.Reach : 0;
        return (zone.Top - beyond, zone.Height + beyond, zone.Left, zone.Width);
    }

    private ((double Top, double Height, double Left, double Width) Box, bool Stretch) PlaceHoverStrip(bool expanded, bool indicator)
    {
        var box = HoverExtensionBox(expanded);
        bool stretch = double.IsNaN(box.Left) || double.IsNaN(box.Width);
        HoverExtension.HorizontalAlignment = stretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        HoverExtension.Width = stretch ? double.NaN : Math.Max(0, box.Width);
        bool strip = expanded || indicator && Settings.ClickToExpand && !_preview && !ClickThrough;
        HoverExtension.IsHitTestVisible = strip;
        HoverExtension.Visibility = strip ? Visibility.Visible : Visibility.Hidden;
        return (box, stretch);
    }

    internal DipRect CompactHoverZone => IsIconHidden ? Collapsed.Surface : CollapsedHover.Zone(Collapsed.Style, Collapsed.Surface,
        Collapsed.Style == CompactStyle.Capsule && _frame.Edge != ScreenEdge.Top ? 0 : WorkDip.Y);

    private Rect HoverZoneOnStage(bool shifted = false)
    {
        var zone = CompactHoverZone;
        if (shifted && _shift != (0, 0) && _pixelsPerDip > 0)
            zone = PixelShift.HoverZone(zone, Collapsed.Surface, MonitorBoundsDip.Width, _shift.X / _pixelsPerDip, _shift.Y / _pixelsPerDip);
        double dot = Math.Max(0, LineDotReach - CollapsedHover.LinePadX);
        return new Rect(zone.X - _windowOffset, zone.Y, Math.Max(0, zone.Width + dot), Math.Max(0, zone.Height));
    }

    private sealed record HoverPart(PanelPage? Page, bool Files = false);

    private static HoverPart HoverPartOf(object part) => part switch
    {
        "cover" or CompactPart.Equalizer or CompactPart.Music => new(PanelPage.Music),
        CompactPart.Monitor => new(PanelPage.Monitor),
        CompactPart.Devices => new(PanelPage.Devices),
        CompactPart.Rings => new(PanelPage.Usage),
        CompactPart.Transfer => new(PanelPage.Clipboard, Files: true),
        CompactPart.Notices => new(PanelPage.Notices),
        CompactPart.Agents => new(PanelPage.Notices),
        CompactPart.Agenda or CompactPart.Clock => new(PanelPage.Agenda),
        CompactPart.Weather => new(PanelPage.Weather),
        CompactPart.Dock => new(PanelPage.Dock),
        _ => new(null),
    };

    private HoverPart? _hoverPart;
    private bool OpensOnHoverPart => Settings.DefaultPage == DefaultPanelPage.Hover;
    private const double MinApproach = 18;

    private Rect SurfaceOnStage()
    {
        var surface = Collapsed.Surface;
        return new Rect(surface.X - _windowOffset, surface.Y, Math.Max(0, surface.Width), Math.Max(0, surface.Height));
    }

    private Rect HoverApproachOnStage()
    {
        double reach = Math.Max(MinApproach, IslandShadow.ShadowReach);
        var area = SurfaceOnStage();
        area.Inflate(reach, reach);
        area.Union(HoverZoneOnStage(shifted: true));
        return area;
    }

    private int _hoverPartsVersion, _hoverCachedVersion = -1;
    private Rect _hoverCachedSurface;
    private List<(List<FrameworkElement> Elements, HoverPart Part, double Start, double End)>? _hoverPartsCache;
    private (double Start, double End)[] _hoverCachedSpans = [];
    private Point _hoverLastCursor = new(double.NaN, double.NaN);
    private void InvalidateHoverParts() { _hoverPartsVersion++; _hoverLastCursor = new(double.NaN, double.NaN); }

    private (List<List<FrameworkElement>> Same, HoverPart Part)? HoverPartAt(double along)
    {
        var surface = SurfaceOnStage();
        List<(List<FrameworkElement> Elements, HoverPart Part, double Start, double End)> parts;
        (double Start, double End)[] spans;
        if (_columnCarousel is null && _hoverPartsCache is not null && _hoverCachedVersion == _hoverPartsVersion && _hoverCachedSurface == surface)
        {
            parts = _hoverPartsCache;
            spans = _hoverCachedSpans;
        }
        else
        {
            var found = new List<(FrameworkElement Element, HoverPart Part, double Start, double End)>();
            IEnumerable<FrameworkElement> elements = CompactRings.IsVisible ? HoverPartElements(CompactRings) : [];
            foreach (var element in elements)
            {
                if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0) continue;
                Rect box;
                try { box = element.TransformToAncestor(Stage).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight)); }
                catch (InvalidOperationException) { continue; }
                double start = Math.Max(box.Left, surface.Left), end = Math.Min(box.Right, surface.Right);
                if (end > start) found.Add((element, (HoverPart)element.Tag, start, end));
            }
            found.Sort((a, b) => a.Start.CompareTo(b.Start));
            parts = [];
            foreach (var (element, part, start, end) in found)
            {
                if (parts.Count > 0 && parts[^1].Part == part) { parts[^1].Elements.Add(element); parts[^1] = parts[^1] with { End = Math.Max(parts[^1].End, end) }; }
                else parts.Add(([element], part, start, end));
            }
            spans = new (double, double)[parts.Count];
            for (int i = 0; i < parts.Count; i++) spans[i] = (parts[i].Start, parts[i].End);
            if (_columnCarousel is null)
            {
                _hoverPartsCache = parts;
                _hoverCachedSpans = spans;
                _hoverCachedVersion = _hoverPartsVersion;
                _hoverCachedSurface = surface;
            }
        }
        int at = CollapsedHover.PartAt(spans, along);
        if (at < 0) return null;
        var chosen = parts[at].Part;
        var same = new List<List<FrameworkElement>>();
        for (int i = 0; i < parts.Count; i++) if (parts[i].Part == chosen) same.Add(parts[i].Elements);
        return (same, chosen);
    }

    private static readonly DependencyProperty CompactPartOfProperty = DependencyProperty.RegisterAttached("CompactPartOf", typeof(object), typeof(MainWindow));

    internal EdgeFrame Frame => _frame;

    internal Rect? CompactPartBounds(CompactPart part)
    {
        if (_expanded || IsIconHidden || Collapsed.Style == CompactStyle.Line || !CompactRings.IsVisible || PresentationSource.FromVisual(Stage) is null) return null;
        var surface = new Rect(Collapsed.Surface.X, Collapsed.Surface.Y, Math.Max(0, Collapsed.Surface.Width), Math.Max(0, Collapsed.Surface.Height));
        Rect found = Rect.Empty;
        foreach (var element in HoverPartElements(CompactRings))
        {
            if (!Equals(element.GetValue(CompactPartOfProperty), part) || !element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0) continue;
            Rect box;
            try { box = element.TransformToAncestor(Stage).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight)); }
            catch (InvalidOperationException) { continue; }
            box.Offset(_windowOffset, 0);
            if (VisualTreeHelper.GetParent(element) is Grid row && ReferenceEquals(VisualTreeHelper.GetParent(row), CompactRings)) box = new Rect(box.X, surface.Y, box.Width, surface.Height);
            found.Union(box);
        }
        if (found.IsEmpty) return null;
        found.Intersect(surface);
        return found.IsEmpty || found.Width < 1 ? null : found;
    }

    private static IEnumerable<FrameworkElement> HoverPartElements(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement { Tag: HoverPart } element) yield return element;
            else foreach (var inner in HoverPartElements(child)) yield return inner;
        }
    }

    private HoverPart? HoverPartUnderPointer()
    {
        if (!OpensOnHoverPart || PresentationSource.FromVisual(Stage) is null) return null;
        return HoverPartAt(Stage.PointFromScreen(WindowsHost.Cursor()).X)?.Part;
    }

    private Grid? _hoverFrames;
    private bool _hoverFrameShown;
    private readonly List<Rect> _hoverFrameAt = [];
    private Color _hoverFrameInk;
    private Brush? _hoverFill, _hoverStroke;
    private const int HoverFrameFade = 140, HoverFrameGlide = 160;

    private bool TrackHoverFrame(Point cursor, bool allowed, Func<bool> covered)
    {
        if (!allowed || !OpensOnHoverPart || _expanded || PresentationSource.FromVisual(Stage) is null) { HideHoverFrame(); _hoverLastCursor = new(double.NaN, double.NaN); return false; }
        if (cursor == _hoverLastCursor && _columnCarousel is null && _hoverCachedVersion == _hoverPartsVersion)
        {
            if (covered()) { HideHoverFrame(); _hoverLastCursor = new(double.NaN, double.NaN); return false; }
            return _hoverFrameShown;
        }
        var point = Stage.PointFromScreen(cursor);
        if (!HoverApproachOnStage().Contains(point) || covered()) { HideHoverFrame(); _hoverLastCursor = new(double.NaN, double.NaN); return false; }
        _hoverLastCursor = cursor;
        if (HoverPartAt(point.X) is { Part.Page: { } page } found && PanelPages.Shown(Settings, page)) ShowHoverFrame(found.Same);
        else HideHoverFrame();
        return true;
    }

    private void ShowHoverFrame(List<List<FrameworkElement>> groups)
    {
        double scale = CompactMusicLayout.SafeScale(Collapsed.Scale);
        double width = IslandContent.ActualWidth, height = IslandContent.ActualHeight;
        double inset = Math.Round(4 * scale), pad = CompactMusicLayout.Gap(scale) / 2;
        var inside = new Rect(inset, inset, Math.Max(0, width - 2 * inset), Math.Max(0, height - 2 * inset));
        var dpi = VisualTreeHelper.GetDpi(this);
        var frames = new List<Rect>();
        foreach (var group in groups)
        {
            var box = Rect.Empty;
            try { foreach (var element in group) box.Union(element.TransformToAncestor(IslandContent).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight))); }
            catch (InvalidOperationException) { continue; }
            if (box.IsEmpty) continue;
            var frame = CompactColumnMode
                ? new Rect(inside.Left, box.Top - pad, inside.Width, box.Height + 2 * pad)
                : new Rect(box.Left - pad, inside.Top, box.Width + 2 * pad, inside.Height);
            frame.Intersect(inside);
            if (frame.IsEmpty || frame.Width < 1 || frame.Height < 1) continue;
            frames.Add(new Rect(Snap(frame.Left, dpi.DpiScaleX), Snap(frame.Top, dpi.DpiScaleY), Snap(frame.Width, dpi.DpiScaleX), Snap(frame.Height, dpi.DpiScaleY)));
        }
        if (frames.Count == 0) { HideHoverFrame(); return; }

        if (_hoverFrames is null)
        {
            _hoverFrames = new Grid { IsHitTestVisible = false, Opacity = 0, Visibility = Visibility.Hidden };
            ContentLayer.Children.Insert(ContentLayer.Children.IndexOf(Compact) + 1, _hoverFrames);
        }
        var ink = Look.ColorOf("textPrimary");
        bool recolor = ink != _hoverFrameInk || _hoverFill is null;
        if (recolor)
        {
            _hoverFrameInk = ink;
            _hoverFill = UI.Brush(Color.FromArgb(0x1C, ink.R, ink.G, ink.B)); _hoverStroke = UI.Brush(Color.FromArgb(0x4A, ink.R, ink.G, ink.B));
        }
        Brush fill = _hoverFill!, edge = _hoverStroke!;
        while (_hoverFrames.Children.Count < frames.Count)
            _hoverFrames.Children.Add(new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, BorderThickness = new Thickness(1),
                SnapsToDevicePixels = true, Background = fill, BorderBrush = edge,
            });
        double corner = Look.Corner(5 * scale);
        bool glide = _hoverFrameShown && Animates;
        for (int i = 0; i < _hoverFrames.Children.Count; i++)
        {
            var border = (Border)_hoverFrames.Children[i];
            if (i >= frames.Count) { border.Visibility = Visibility.Collapsed; continue; }
            if (recolor) { border.Background = fill; border.BorderBrush = edge; }
            var frame = frames[i];
            border.CornerRadius = new CornerRadius(Math.Min(corner, Math.Min(frame.Width, frame.Height) / 2));
            bool was = i < _hoverFrameAt.Count && border.Visibility == Visibility.Visible;
            border.Visibility = Visibility.Visible;
            if (was && _hoverFrameAt[i] == frame) continue;
            var margin = new Thickness(frame.Left, frame.Top, 0, 0);
            if (glide && was)
            {
                var span = TimeSpan.FromMilliseconds(HoverFrameGlide);
                border.BeginAnimation(MarginProperty, new ThicknessAnimation(margin, span) { EasingFunction = HoverEaseOut }, HandoffBehavior.SnapshotAndReplace);
                border.BeginAnimation(WidthProperty, new DoubleAnimation(frame.Width, span) { EasingFunction = HoverEaseOut }, HandoffBehavior.SnapshotAndReplace);
                border.BeginAnimation(HeightProperty, new DoubleAnimation(frame.Height, span) { EasingFunction = HoverEaseOut }, HandoffBehavior.SnapshotAndReplace);
            }
            else
            {
                SetImmediate(border, MarginProperty, margin);
                SetImmediate(border, WidthProperty, frame.Width);
                SetImmediate(border, HeightProperty, frame.Height);
            }
        }
        _hoverFrameAt.Clear(); _hoverFrameAt.AddRange(frames);
        if (_hoverFrameShown) return;
        _hoverFrameShown = true; RowLayer.Check(this);
        _hoverFrames.Visibility = Visibility.Visible;
        if (Animates) _hoverFrames.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(HoverFrameFade)) { EasingFunction = HoverEaseOut }, HandoffBehavior.SnapshotAndReplace);
        else SetImmediate(_hoverFrames, OpacityProperty, 1d);
    }

    private void HideHoverFrame()
    {
        if (!_hoverFrameShown || _hoverFrames is not { } frames) return;
        _hoverFrameShown = false; _hoverFrameAt.Clear();
        void Gone() { foreach (UIElement border in frames.Children) border.Visibility = Visibility.Collapsed; frames.Visibility = Visibility.Hidden; }
        if (!Animates) { SetImmediate(frames, OpacityProperty, 0d); Gone(); return; }
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(HoverFrameFade)) { EasingFunction = HoverEaseIn };
        fade.Completed += (_, _) => { if (!_hoverFrameShown) Gone(); };
        frames.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private static readonly CubicEase HoverEaseOut = FrozenEase(EasingMode.EaseOut);
    private static readonly CubicEase HoverEaseIn = FrozenEase(EasingMode.EaseIn);
    private static CubicEase FrozenEase(EasingMode mode) { var ease = new CubicEase { EasingMode = mode }; ease.Freeze(); return ease; }
}
