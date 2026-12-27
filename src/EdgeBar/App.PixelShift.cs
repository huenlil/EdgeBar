using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public partial class App
{
    private DispatcherTimer? _pixelShift;
    private static readonly TimeSpan PixelShiftRetry = TimeSpan.FromSeconds(15);

    private void SchedulePixelShift()
    {
        if (Exiting) return;
        if (Settings.PixelShift && !DisplayPower.Unseen) { FollowPixelShift(); return; }
        _pixelShift?.Stop();
        if (!Settings.PixelShift) foreach (var panel in Panels.ToList()) panel.FollowPixelShift();
    }

    internal void PixelShiftSoon()
    {
        if (_pixelShift is { IsEnabled: true } timer && timer.Interval > PixelShiftRetry) timer.Interval = PixelShiftRetry;
    }

    private void FollowPixelShift()
    {
        if (Exiting) { _pixelShift?.Stop(); return; }
        bool waits = false;
        foreach (var panel in Panels.ToList()) waits |= panel.FollowPixelShift();
        if (_pixelShift is null)
        {
            _pixelShift = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
            _pixelShift.Tick += (_, _) => FollowPixelShift();
        }
        var next = PixelShift.NextIn(DateTimeOffset.UtcNow) + TimeSpan.FromMilliseconds(50);
        _pixelShift.Interval = waits && next > PixelShiftRetry ? PixelShiftRetry : next;
        _pixelShift.Start();
    }
}
