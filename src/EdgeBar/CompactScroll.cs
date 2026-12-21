using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

internal sealed class CompactScroll : Canvas, IRowLayerMask
{
    private readonly FrameworkElement _part;
    private readonly TranslateTransform _shift = new();
    private readonly GradientStop _left = new(Colors.White, 0), _right = new(Colors.White, 1);
    private readonly MarqueeCycle _cycle;
    private readonly bool _animates;
    private PromptTimer? _rest;
    private int _laps;
    private bool _gliding, _atEnd, _done;
    private double _glideFrom;

    public event Action? Finished;

    public CompactScroll(FrameworkElement part, double width, double height, double window, double edge, bool animates, bool rested)
    {
        _part = part;
        Width = Math.Max(0, window); Height = height;
        ClipToBounds = true;
        part.Width = width; part.Height = height;
        part.HorizontalAlignment = HorizontalAlignment.Left; part.VerticalAlignment = VerticalAlignment.Top;
        part.RenderTransform = _shift;
        Children.Add(part);
        double overflow = Math.Max(0, width - Width), fade = Math.Min(edge, Width / 3);
        _cycle = new MarqueeCycle(overflow, MusicMarquee.Speed, fade, Width > 0 ? fade / Width : 0);
        _animates = animates;
        _done = rested || !animates || overflow <= 0;
        if (overflow > 0)
        {
            OpacityMask = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Colors.Transparent, 0), _left, _right, new GradientStop(Colors.Transparent, 1)
            }, new Point(0, 0), new Point(Width, 0)) { MappingMode = BrushMappingMode.Absolute };
            Background = Brushes.Transparent;
            Rest(atEnd: false);
        }
        Loaded += (_, _) => Run();
        Unloaded += (_, _) => Halt();
        IsVisibleChanged += (_, _) => { if (IsVisible) Run(); else Halt(); };
    }

    private void Rest(bool atEnd)
    {
        _atEnd = atEnd;
        _shift.X = atEnd ? -_cycle.Overflow : 0;
        _left.Offset = atEnd ? _cycle.EdgeStop : 0;
        _right.Offset = atEnd ? 1 : 1 - _cycle.EdgeStop;
    }

    private void Run()
    {
        if (_done || _gliding || !IsLoaded || !IsVisible) return;
        _rest ??= new PromptTimer(Dispatcher, Turn) { Interval = TimeSpan.FromSeconds(MarqueeCycle.Rest) };
        if (!_rest.IsEnabled) _rest.Start();
    }

    private void Halt()
    {
        _rest?.Stop();
        if (_gliding) { _gliding = false; RowFrames.Stop(this); Rest(atEnd: false); }
        else if (_atEnd) Rest(atEnd: false);
    }

    private void Turn()
    {
        _rest?.Stop();
        if (!IsVisible) return;
        if (_atEnd)
        {
            Rest(atEnd: false);
            if (++_laps >= RowFrames.Plan.ScrollLaps) { _done = true; Finished?.Invoke(); return; }
            _rest!.Start();
            return;
        }
        _gliding = true; _glideFrom = Eased.Now;
        RowFrames.Start(this, Glide, static plan => plan.GlideFrames);
    }

    private bool Glide(double now)
    {
        if (!_gliding) return false;
        double at = MarqueeCycle.Rest + now - _glideFrom;
        if (at >= _cycle.GlideEnd)
        {
            _gliding = false;
            Rest(atEnd: true);
            _rest?.Start();
            return false;
        }
        _shift.X = _cycle.Shift(at);
        _left.Offset = _cycle.Left(at);
        _right.Offset = _cycle.Right(at);
        return true;
    }

    bool IRowLayerMask.Clear(Rect box) => !_gliding && box.Left >= _left.Offset * Width - .01 && box.Right <= _right.Offset * Width + .01;

    public bool Overflows => _cycle.Overflow > 0;
    public bool Animates => _animates;
}
