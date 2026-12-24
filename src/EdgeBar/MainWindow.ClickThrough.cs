using System.Windows;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private bool _passingClicks, _passingAround;

    internal bool ClickThrough => (Settings.ClickThrough || _app.HoldPassThrough || ContextPassesThrough) && !_preview;
    private bool ContextPassesThrough => Settings.Behavior(_context, _host.App.Name, _host.App.Path, _host.BackgroundKind) == WindowBehavior.PassThrough;
    private bool PanelIgnoresPointer => ClickThrough && _expanded && (!Settings.ClickThroughPanel || _app.HoldPassThrough);
    private bool PanelTakesKeyboard => !ClickThrough || (Settings.ClickThroughKeyboard && !_app.HoldPassThrough);
    private bool HoldsEscape => _expanded && !_preview && PanelTakesKeyboard || _moveArmed;
    internal bool ReservesEscape => HoldsEscape;

    private bool IgnorePointer()
    {
        if (!(ClickThrough && !_expanded || PanelIgnoresPointer)) return false;
        _hover.Stop(); _leave.Stop();
        _pointerInside = false; _cursorInCompact = false;
        SetHoverEdge(ResizeEdges.None);
        _pointerTrack.Interval = TimeSpan.FromMilliseconds(TrackFar);
        return true;
    }

    private void ApplyClickThrough()
    {
        if (!PanelTakesKeyboard) ReleaseKeyboard(giveBack: true);
        _escapeDismissal?.SetEnabled(HoldsEscape);
        if (_expanded) _passingAround = false;
        UpdatePassing();
        UpdatePointerTracking();
    }

    internal void ClickThroughChanged()
    {
        ApplyClickThrough();
        PlaceHoverStrip(_expanded, !_expanded && !IsIconHidden && CollapsedNow().Style == CompactStyle.Line);
    }

    private void PassAroundSurface(bool on)
    {
        if (on == _passingAround) return;
        _passingAround = on;
        UpdatePassing();
    }

    private void UpdatePassing()
    {
        bool passing = ClickThrough && !(_expanded && Settings.ClickThroughPanel && !_app.HoldPassThrough) || _passingAround;
        if (passing == _passingClicks) return;
        var handle = Handle;
        if (handle == IntPtr.Zero) return;
        long style = GetWindowLongPtr(handle, ExStyle).ToInt64();
        SetWindowLongPtr(handle, ExStyle, new IntPtr(passing ? style | Transparent : style & ~Transparent));
        _passingClicks = passing;
    }

    internal void RefreshHoldPassThrough()
    {
        if (_app.HoldPassThrough)
        {
            _hover.Stop(); _leave.Stop();
            _pointerInside = false; _cursorInCompact = false;
            SetHoverEdge(ResizeEdges.None);
        }
        ClickThroughChanged();
    }

    private const int ExStyle = -20;
    private const long Transparent = 0x20;
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
}
