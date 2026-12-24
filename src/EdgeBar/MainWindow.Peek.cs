using System.Windows;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private readonly IndicatorPeek _peek = new();
    private DipRect _peekHolds;
    private Point _monitorOriginPx;

    private CompactStyle RestStyle => !_preview && Settings.Behavior(_context, _host.App.Name, _host.App.Path, _host.BackgroundKind) == WindowBehavior.Line ? CompactStyle.Line : Settings.Style;
    private CompactStyle? LineIsland => _preview || IsIconHidden || RestStyle != CompactStyle.Line ? null
        : Settings.LineOpens switch { IndicatorOpens.Capsule => CompactStyle.Capsule, IndicatorOpens.Notch => CompactStyle.Notch, _ => null };
    private bool LineOpensIsland => LineIsland is not null;
    private bool IslandFromLine => _peek.Active && LineOpensIsland;
    private bool CapsuleFromLine => _peek.Active && LineIsland == CompactStyle.Capsule;
    private bool NotchFromLine => _peek.Active && LineIsland == CompactStyle.Notch;

    private void BeginPeek()
    {
        if (!LineOpensIsland || _expanded || IsSuppressed || !IsVisible || _moveArmed || !_peek.Begin()) return;
        _hover.Stop(); _leave.Stop();
        ApplySettings(true);
    }
    private void EndPeek()
    {
        if (!_peek.End()) return;
        _hover.Stop(); _leave.Stop();
        ApplySettings(true);
    }
    private void StartPeekLeave() { _leave.Stop(); _leave.Interval = TimeSpan.FromMilliseconds(Math.Max(1, Settings.CloseDelay)); _leave.Start(); }
    private void KeepPeekCurrent()
    {
        if ((_peek.Active || _peek.Resting) && (!LineOpensIsland || IsSuppressed || IsIconHidden)) _peek.Reset();
    }
    private void PeekPanelClosed()
    {
        if (!_peek.Active) return;
        Dispatcher.BeginInvoke(() => { if (!_expanded) EndPeek(); });
    }

    private (DipRect Surface, ScreenEdge Edge, DipRect Reach) LineOnScreen()
    {
        var (edge, overTaskbar) = Settings.Dock(CompactStyle.Line);
        var frame = EdgeFrame.For(edge, _screenMonitor.Width, _screenMonitor.Height, _screenWork, overTaskbar);
        var monitor = new DipRect(MonitorBoundsDip.X, MonitorBoundsDip.Y, frame.Monitor.Width, frame.Monitor.Height);
        var line = CollapsedGeometry.Resolve(Settings, CompactStyle.Line, monitor, frame.FromScreen(_screenWork), _pixelsPerDip, null, 0, _scale, null, overTaskbar);
        return (frame.ToScreen(line.Surface), edge, IndicatorCapsule.LineReach(frame, line.Surface));
    }

    private CollapsedShape PeekCapsule(double? wanted, double required)
    {
        var own = CollapsedGeometry.Resolve(Settings, CompactStyle.Capsule, _screenMonitor, _screenWork, _pixelsPerDip, wanted, required, _scale);
        var (line, edge, reach) = LineOnScreen();
        var surface = IndicatorCapsule.Place(line, edge, own.Surface.Width, own.Surface.Height, Settings.CapsuleTop, _screenWork);
        _peekHolds = IndicatorCapsule.Holds(reach, surface);
        return own with { Surface = surface };
    }

    private CollapsedShape PeekNotch(double? wanted, double required, double column)
    {
        var notch = CollapsedGeometry.Resolve(Settings, CompactStyle.Notch, MonitorBoundsDip, WorkDip, _pixelsPerDip, wanted, required, _scale,
            ColumnFor(CompactStyle.Notch) ? double.IsNaN(column) ? 0 : column : null);
        var line = CollapsedGeometry.Resolve(Settings, CompactStyle.Line, MonitorBoundsDip, WorkDip, _pixelsPerDip, null, 0, _scale, null, Settings.Dock(CompactStyle.Line).OverTaskbar).Surface;
        var surface = notch.Surface with { X = IndicatorCapsule.Along(line.X + line.Width / 2, notch.Surface.Width, MonitorBoundsDip.Width) };
        _peekHolds = IndicatorCapsule.Holds(IndicatorCapsule.LineReach(_frame, line), _frame.ToScreen(surface));
        return notch with { Surface = surface };
    }

    private bool PointerOnPeek(Point cursor)
    {
        if (!IslandFromLine || !(_pixelsPerDip > 0)) return false;
        double x = (cursor.X - _monitorOriginPx.X) / _pixelsPerDip, y = (cursor.Y - _monitorOriginPx.Y) / _pixelsPerDip;
        return x >= _peekHolds.X && x <= _peekHolds.Right && y >= _peekHolds.Y && y <= _peekHolds.Bottom;
    }
}
