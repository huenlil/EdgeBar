using System.Net.NetworkInformation;
using Microsoft.Win32;

namespace EdgeBar;

public partial class App
{
    private bool _updateEvents;
    private string? _noticeVersion;
    private bool _notesNotice;

    private void StartBackgroundUpdates()
    {
        NetworkChange.NetworkAvailabilityChanged += NetworkAvailabilityChanged;
        SystemEvents.PowerModeChanged += PowerModeChanged;
        Updates.Changed += UpdateNoticeChanged;
        _updateEvents = true;
        _noticeVersion = Updates.NoticeVersion; _notesNotice = Updates.UpdatedFrom is not null; foreach (var panel in Panels) panel.UpdateNotice();
    }

    private void StopBackgroundUpdates()
    {
        if (!_updateEvents) return;
        _updateEvents = false;
        NetworkChange.NetworkAvailabilityChanged -= NetworkAvailabilityChanged;
        SystemEvents.PowerModeChanged -= PowerModeChanged;
        Updates.Changed -= UpdateNoticeChanged;
    }

    internal void CheckUpdatesIfDue() { }

    private void NetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable) Dispatcher.BeginInvoke(() => { CheckUpdatesIfDue(); WeatherLive.Wake(network: true); });
    }

    private void PowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) Dispatcher.BeginInvoke(() => { CheckUpdatesIfDue(); WeatherLive.Wake(); });
    }

    private void UpdateNoticeChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(UpdateNoticeChanged); return; }
        if (Updates.NoticeVersion == _noticeVersion && Updates.UpdatedFrom is not null == _notesNotice) return;
        _noticeVersion = Updates.NoticeVersion; _notesNotice = Updates.UpdatedFrom is not null; foreach (var panel in Panels) panel.UpdateNotice();
    }
}
