using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private (int X, int Y) _shift;
    private (double Left, double Top, double Scale)? _unshifted;

    internal Vector ShiftPixels => OnScreen(_shift.X, _shift.Y);
    private Vector WindowShift => OnScreen(_shift.X, ShiftsInside ? 0 : _shift.Y);
    private bool ShiftsInside => Collapsed.Style == CompactStyle.Line && !IsIconHidden;
    internal double ShiftAway => _pixelsPerDip > 0 ? _shift.Y / _pixelsPerDip : 0;
    private Vector OnScreen(int x, int y) { var (dx, dy) = _frame.ToScreen((double)x, (double)y); return new(dx, dy); }

    private ShiftRange CurrentShiftRange()
    {
        double overhang = 0, past = 0;
        if (ShiftsInside && _lineDot is { Visibility: Visibility.Visible } dot && double.IsFinite(Canvas.GetTop(dot)))
            (overhang, past) = (Math.Max(0, Collapsed.Surface.Y - Canvas.GetTop(dot)), Math.Max(0, LineDotReach));
        return PixelShift.Range(Collapsed.Style, Collapsed.Surface, MonitorBoundsDip.Width, MonitorBoundsDip.Height, _pixelsPerDip, overhang, past);
    }

    private (int X, int Y) WantedShift(out bool waits)
    {
        waits = false;
        if (!Settings.PixelShift || _expanded || _preview || _poweringOff || _moveArmed || _moveOverlay is not null || NoticeCovering || IslandFromLine) return (0, 0);
        if (BootHoldsPointer) { waits = true; return (0, 0); }
        var range = CurrentShiftRange();
        var due = PixelShift.At(range, DateTimeOffset.UtcNow);
        bool held = _nearRow && !ClickThrough || Resizing || NoticeHoldsWidth || _trackInPart || Environment.TickCount64 < _collapseEnds;
        if (!held) return due;
        var kept = range.Clamp(_shift);
        waits = kept != due;
        return kept;
    }

    internal bool FollowPixelShift()
    {
        if (_unshifted is null || _hiding || !IsVisible) return false;
        ShiftTo(WantedShift(out bool waits));
        return waits;
    }

    private void KeepShiftInRange()
    {
        if (_shift != (0, 0) && _unshifted is not null) ShiftTo(CurrentShiftRange().Clamp(_shift));
    }

    private void ShiftTo((int X, int Y) wanted)
    {
        if (wanted == _shift || _unshifted is not { } place) return;
        _shift = wanted;
        MoveToShift(place);
        _noticeWindow?.FollowPixelShift();
        _taskbarMirror.Track();
    }

    private void MoveToShift((double Left, double Top, double Scale) place)
    {
        var window = WindowShift;
        Left = place.Left + window.X / place.Scale;
        Top = place.Top + window.Y / place.Scale;
        var inside = ShiftPixels - window;
        var now = Stage.RenderTransform.Value;
        var (x, y) = (inside.X / place.Scale, inside.Y / place.Scale);
        if (now.OffsetX != x || now.OffsetY != y) Stage.RenderTransform = inside == default ? Transform.Identity : new TranslateTransform(x, y);
    }
}
