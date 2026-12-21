using System.Windows;
using System.Windows.Media;

namespace EdgeBar;

internal sealed class TextPlacement
{
    [ThreadStatic] private static Watch? _watch;
#if MEM_BENCH
    internal static long Passes;
    internal static readonly Dictionary<string, int> Asked = [];
    internal static string TakePasses() { string text = $"passes {Passes} asked " + string.Join("; ", Asked.OrderByDescending(p => p.Value).Take(6).Select(p => $"{p.Key} x{p.Value}")); Passes = 0; Asked.Clear(); return text; }
#endif

    private sealed class Watch
    {
        private readonly UIElement _hook = new();
        private readonly HashSet<TextPlacement> _placements = [];
        private readonly Dictionary<Visual, DpiScale> _scales = new(ReferenceEqualityComparer.Instance);
        private TextPlacement[] _pass = [];
        private bool _changed;
        internal Watch() => _hook.LayoutUpdated += (_, _) => Pass();
        internal void Add(TextPlacement placement) => _changed |= _placements.Add(placement);
        internal void Remove(TextPlacement placement) => _changed |= _placements.Remove(placement);
        private void Pass()
        {
#if MEM_BENCH
            Passes++;
#endif
            if (_changed) { _pass = [.. _placements]; _changed = false; }
            try
            {
                foreach (var placement in _pass) placement.LayoutChanged(_scales);
            }
            finally { _scales.Clear(); }
        }
    }

    private readonly FrameworkElement _element;
    private readonly List<Transform> _transforms = [];
    private PixelGrid? _last;
    private PixelGrid? _asked;
    private bool _watched;

    internal TextPlacement(FrameworkElement element)
    {
        _element = element;
        element.Loaded += (_, _) => Attach();
        element.IsVisibleChanged += (_, e) => { if (_watched && e.NewValue is true) LayoutChanged(); };
        element.Unloaded += (_, _) =>
        {
            if (_watched) { _watch?.Remove(this); _watched = false; }
            foreach (var transform in _transforms) transform.Changed -= TransformChanged;
            _transforms.Clear();
            _last = null;
            _asked = null;
        };
        if (element.IsLoaded) Attach();
    }

    private void Attach()
    {
        if (!_watched) { (_watch ??= new Watch()).Add(this); _watched = true; }
        Track(null);
        _element.InvalidateVisual();
    }

    internal PixelGrid At(double dpi)
    {
        var grid = PixelGrid.Of(_element, dpi, _last);
        _last = grid;
        _asked = null;
        return grid;
    }

    private void LayoutChanged(Dictionary<Visual, DpiScale>? scales = null)
    {
        if (!_element.IsVisible) return;
        Track(scales);
    }

    private void Track(Dictionary<Visual, DpiScale>? scales)
    {
        int index = 0;
        Vector location = default;
        bool translated = true, animated = false;
        Visual root = _element;
        while (true)
        {
            var transform = VisualTreeHelper.GetTransform(root);
            if (transform is { IsFrozen: false })
            {
                if (index == _transforms.Count || _transforms[index] != transform)
                {
                    DropAfter(index);
                    _transforms.Add(transform);
                    transform.Changed += TransformChanged;
                }
                index++;
                animated |= transform.HasAnimatedProperties;
            }
            if (VisualTreeHelper.GetParent(root) is not Visual parent) break;
            if (translated && !animated && _last.HasValue) translated = PixelGrid.AddOffset(root, transform, ref location);
            root = parent;
        }
        DropAfter(index);
        if (animated || _last is not { } last) return;
        if (scales == null || !scales.TryGetValue(root, out var scale))
        {
            scale = VisualTreeHelper.GetDpi(root);
            if (scales != null) scales[root] = scale;
        }
        var now = PixelGrid.FromRoot(_element, root, scale, last.X, translated, location);
        if (last == now || _asked == now) return;
        _asked = now;
#if MEM_BENCH
        string key = _element.GetType().Name + $" {last.PhaseX:0.###},{last.PhaseY:0.###}->{now.PhaseX:0.###},{now.PhaseY:0.###}";
        Asked[key] = Asked.GetValueOrDefault(key) + 1;
#endif
        _element.InvalidateVisual();
    }

    private void DropAfter(int index)
    {
        for (int i = _transforms.Count - 1; i >= index; i--)
        {
            _transforms[i].Changed -= TransformChanged;
            _transforms.RemoveAt(i);
        }
    }

    private void TransformChanged(object? sender, EventArgs e)
    {
        if (sender is Transform { HasAnimatedProperties: false } && _element.IsVisible) Check();
    }

    private void Check()
    {
        if (_last is not { } last) return;
        foreach (var transform in _transforms) if (transform.HasAnimatedProperties) return;
        var now = PixelGrid.Of(_element, last.X);
        if (last == now || _asked == now) return;
        _asked = now;
        _element.InvalidateVisual();
    }
}
