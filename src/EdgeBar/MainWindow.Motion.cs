using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EdgeBar.Native;

namespace EdgeBar;

public partial class MainWindow
{
    private FxSurface? _fx;
    private LiquidGlassController? _glassController;

    private void InitializeMotion()
    {
        _fx = InteractionFx.Island(this, Island, (Panel)Island.Child, () => _expanded && !_preview, () => Animates, () => Look);
        _glassController = new LiquidGlassController(
            this,
            Island,
            () => Animates,
            () => IsSuppressed,
            () => _hiding,
            () => HoverZone.Opacity);
    }

    private void UpdateMotion()
    {
        if (!_expanded) _fx?.Release();
        else Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (_expanded) _fx?.Refresh(); });
    }

    private sealed class LiquidGlassController : IDisposable
    {
        private readonly Window _owner;
        private readonly IslandBorder _island;
        private readonly Func<bool> _animates;
        private readonly Func<bool> _isSuppressed;
        private readonly Func<bool> _isHiding;
        private readonly Func<double> _hoverOpacity;
        private readonly LiquidGlassSurface _surface = new();
        private readonly DispatcherTimer _pollTimer;
        private readonly DispatcherTimer _soonTimer;

        private bool _enabled;
        private bool _liveCapture;
        private double _glassStrength;
        private bool _isDark = true;
        private Color _surfaceColor = Color.FromRgb(0x0B, 0x15, 0x24);
        private int _userTransparency;
        private bool _expanded;
        private Rect _monitorBoundsPx;

        private Point _currentLight;
        private Point _targetLight;
        private bool _hooked;
        private long _lastTicks;
        private bool _disposed;

        public LiquidGlassController(
            Window owner,
            IslandBorder island,
            Func<bool> animates,
            Func<bool> isSuppressed,
            Func<bool> isHiding,
            Func<double> hoverOpacity)
        {
            _owner = owner;
            _island = island;
            _animates = animates;
            _isSuppressed = isSuppressed;
            _isHiding = isHiding;
            _hoverOpacity = hoverOpacity;

            _pollTimer = new DispatcherTimer(DispatcherPriority.Background, owner.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(120)
            };
            _pollTimer.Tick += (_, _) => OnPollTick();

            _soonTimer = new DispatcherTimer(DispatcherPriority.Render, owner.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(30)
            };
            _soonTimer.Tick += (_, _) =>
            {
                _soonTimer.Stop();
                RefreshNow();
            };

            _island.PreviewMouseMove += OnMouseMove;
            _island.MouseLeave += OnMouseLeave;
            _island.SizeChanged += OnLayoutChanged;
            _owner.LocationChanged += OnOwnerMoved;
            _owner.LayoutUpdated += OnOwnerLayoutUpdated;
            _owner.IsVisibleChanged += OnVisibleChanged;
        }

        public void Configure(
            bool enabled,
            bool liveCapture,
            double glassStrength,
            bool isDark,
            Color surfaceColor,
            int userTransparency,
            bool expanded,
            Rect monitorBoundsPx)
        {
            if (_disposed) return;
            bool changed = _enabled != enabled
                || _liveCapture != liveCapture
                || Math.Abs(_glassStrength - glassStrength) > 0.001
                || _isDark != isDark
                || _surfaceColor != surfaceColor
                || _userTransparency != userTransparency
                || _expanded != expanded
                || _monitorBoundsPx != monitorBoundsPx;

            _enabled = enabled;
            _liveCapture = liveCapture;
            _glassStrength = glassStrength;
            _isDark = isDark;
            _surfaceColor = surfaceColor;
            _userTransparency = userTransparency;
            _expanded = expanded;
            _monitorBoundsPx = monitorBoundsPx;

            if (!enabled)
            {
                _pollTimer.Stop();
                _soonTimer.Stop();
                Unhook();
                _currentLight = _targetLight = new Point(0, 0);
                _island.GlassLight = new Point(0, 0);
                _island.GlassBackdrop = null;
                _surface.ResetCache();
                return;
            }

            UpdatePollState();
            if (changed) RefreshNow(force: true);
        }

        public void OnDisplayPowerChanged()
        {
            if (_disposed) return;
            if (DisplayPower.Unseen)
            {
                _pollTimer.Stop();
                _soonTimer.Stop();
                Unhook();
            }
            else if (_enabled)
            {
                UpdatePollState();
                RefreshSoon();
            }
        }

        public void InvalidateWallpaper()
        {
            if (_disposed) return;
            _surface.InvalidateWallpaper();
            if (_enabled) RefreshSoon();
        }

        public void RefreshSoon()
        {
            if (_disposed || !_enabled || !_owner.IsVisible || DisplayPower.Unseen) return;
            if (!_soonTimer.IsEnabled) _soonTimer.Start();
        }

        public void RefreshNow(bool force = false)
        {
            if (_disposed || !_enabled) return;
            if (!CanRenderNow()) return;

            bool updated = _surface.Update(
                _island,
                _liveCapture,
                _glassStrength,
                _isDark,
                _surfaceColor,
                _userTransparency,
                _expanded,
                _currentLight,
                _monitorBoundsPx,
                force);

            var img = _surface.Image;
            if (img is not null && !ReferenceEquals(_island.GlassBackdrop, img))
                _island.GlassBackdrop = img;
            else if (updated)
                _island.InvalidateVisual();
        }

        private bool CanRenderNow()
            => _owner.IsVisible
                && !_isSuppressed()
                && !_isHiding()
                && !DisplayPower.Unseen
                && _hoverOpacity() > 0.01
                && _island.MaterialOpacity > 0.01
                && _island.ActualWidth >= 8
                && _island.ActualHeight >= 8;

        private void UpdatePollState()
        {
            bool shouldPoll = _enabled && _liveCapture && _owner.IsVisible && !DisplayPower.Unseen;
            if (shouldPoll && !_pollTimer.IsEnabled) _pollTimer.Start();
            else if (!shouldPoll && _pollTimer.IsEnabled) _pollTimer.Stop();
        }

        private void OnPollTick()
        {
            if (!_enabled || !_liveCapture) { _pollTimer.Stop(); return; }
            if (CanRenderNow()) RefreshNow();
        }

        private void OnLayoutChanged(object sender, SizeChangedEventArgs e)
        {
            if (_enabled) RefreshSoon();
        }

        private void OnOwnerMoved(object? sender, EventArgs e)
        {
            if (_enabled) RefreshSoon();
        }

        private void OnOwnerLayoutUpdated(object? sender, EventArgs e)
        {
            if (_enabled && CanRenderNow() && _island.GlassBackdrop is null) RefreshSoon();
        }

        private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            UpdatePollState();
            if (_enabled && _owner.IsVisible) RefreshSoon();
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!_enabled || _island.ActualWidth < 8 || _island.ActualHeight < 8) return;
            var p = e.GetPosition(_island);
            double nx = Math.Clamp((p.X / _island.ActualWidth) * 2.0 - 1.0, -1.0, 1.0);
            double ny = Math.Clamp((p.Y / _island.ActualHeight) * 2.0 - 1.0, -1.0, 1.0);
            _targetLight = new Point(nx, ny);
            if (!_animates())
            {
                _currentLight = _targetLight;
                _island.GlassLight = _currentLight;
                RefreshNow();
                return;
            }
            Hook();
        }

        private void OnMouseLeave(object sender, MouseEventArgs e)
        {
            _targetLight = new Point(0, 0);
            if (!_enabled) return;
            if (!_animates())
            {
                _currentLight = _targetLight;
                _island.GlassLight = _currentLight;
                RefreshNow();
                return;
            }
            if (Math.Abs(_currentLight.X) > 0.005 || Math.Abs(_currentLight.Y) > 0.005)
                Hook();
        }

        private void Hook()
        {
            if (_hooked || _disposed) return;
            _hooked = true;
            _lastTicks = Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += OnRendering;
        }

        private void Unhook()
        {
            if (!_hooked) return;
            _hooked = false;
            CompositionTarget.Rendering -= OnRendering;
        }

        private void OnRendering(object? sender, EventArgs e)
        {
            if (_disposed || !_enabled || !_animates() || DisplayPower.Unseen)
            {
                Unhook();
                return;
            }
            long now = Stopwatch.GetTimestamp();
            double dt = Math.Clamp((now - _lastTicks) / (double)Stopwatch.Frequency, 0.001, 0.05);
            _lastTicks = now;

            double alpha = 1.0 - Math.Exp(-dt * 12.0);
            _currentLight = new Point(
                _currentLight.X + (_targetLight.X - _currentLight.X) * alpha,
                _currentLight.Y + (_targetLight.Y - _currentLight.Y) * alpha);

            bool moving = Math.Abs(_targetLight.X - _currentLight.X) >= 0.005
                || Math.Abs(_targetLight.Y - _currentLight.Y) >= 0.005;
            if (!moving)
                _currentLight = _targetLight;

            _island.GlassLight = _currentLight;
            if (CanRenderNow()) RefreshNow();
            if (!moving) Unhook();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _pollTimer.Stop();
            _soonTimer.Stop();
            Unhook();
            _island.PreviewMouseMove -= OnMouseMove;
            _island.MouseLeave -= OnMouseLeave;
            _island.SizeChanged -= OnLayoutChanged;
            _owner.LocationChanged -= OnOwnerMoved;
            _owner.LayoutUpdated -= OnOwnerLayoutUpdated;
            _owner.IsVisibleChanged -= OnVisibleChanged;
            _island.GlassBackdrop = null;
            _surface.Dispose();
        }
    }
}
