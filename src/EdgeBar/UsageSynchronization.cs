using System.Windows;
using EdgeBar.Core;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace EdgeBar;

public partial class MainWindow
{
    private string _syncSpin = "";
    private DateTime _syncCycleStart = DateTime.UtcNow;
    private PromptTimer? _syncRingTimer;
    private bool _syncCountdown;
    private int _syncRingStep = -1;

    internal void StopSyncRing()
    {
        _syncRingTimer?.Stop();
        _syncRingStep = -1;
        if (_syncSpin.Length > 0)
        {
            _syncSpin = "";
            SyncRotation.BeginAnimation(RotateTransform.AngleProperty, null);
        }
    }
    internal bool AutomaticSyncEnabled => _app.QuotaWantedAnywhere && Settings.UsageAutoSync;
    private MainWindow Lead => _lead ?? this;
    private bool Refreshing => Lead._refreshing;

    private void ApplySyncSchedule()
    {
        if (_lead is null && IsLoaded && AutomaticSyncEnabled) { if (!_refresh.IsEnabled) { _refresh.Start(); _syncCycleStart = DateTime.UtcNow; } }
        else _refresh.Stop();
    }

    private void RestartSyncCycle()
    {
        if (_refresh.IsEnabled) { _refresh.Stop(); _refresh.Start(); }
        _syncCycleStart = DateTime.UtcNow;
    }

    internal Task RefreshAutomaticallyAsync(bool queueIfBusy = false, bool backgroundCompletion = false)
        => AutomaticSyncEnabled ? RefreshAsync(queueIfBusy, backgroundCompletion) : Task.CompletedTask;

    internal void SyncNow()
    {
        Lead._syncAsked = true;
        foreach (var panel in _app.Panels) panel.RenderSyncButton();
        _ = RefreshAsync(queueIfBusy: false);
    }

    private void AIUsage_Click(object sender, RoutedEventArgs e) { if (!IsUsagePage) SelectPage(EdgeBar.Core.PanelPage.Usage); }

    private async void Sync_Click(object sender, RoutedEventArgs e)
    {
        if (_details)
        {
            await RefreshAsync(queueIfBusy: false);
            return;
        }
        var settings = Settings.Copy();
        settings.UsageAutoSync = !settings.UsageAutoSync;
        _app.UpdateSettingsFor(Profile, settings);
    }

    private void RenderSyncButton()
    {
        bool paused = !_details && !Settings.UsageAutoSync;
        AIUsageButton.Visibility = Settings.UsagePage && !_details ? Visibility.Visible : Visibility.Collapsed;
        SyncButton.Visibility = Settings.UsagePage && IsUsagePage ? Visibility.Visible : Visibility.Collapsed;
        SyncButton.Foreground = UI.Brush(paused ? Look.Hex("danger") : Look.Secondary);
        SyncSlash.Visibility = paused ? Visibility.Visible : Visibility.Collapsed;
        var tip = _details ? Refreshing ? Loc.S("usagesynchronization.syncing_usage_and_model_consumption") : Loc.S("usagesynchronization.sync_usage_and_model_consumption_now")
            : Settings.UsageAutoSync ? Loc.S("usagesynchronization.syncs_automatically_every_60_seconds_cli")
            : Loc.S("usagesynchronization.syncing_is_off_click_to_turn");
        if (SyncButton.ToolTip is System.Windows.Controls.ToolTip shown) shown.Content = tip; else SyncButton.ToolTip = UI.LeftwardToolTip(tip);
        AutomationProperties.SetName(SyncButton, _details ? tip : Settings.UsageAutoSync ? Loc.S("usagesynchronization.turn_off_automatic_sync") : Loc.S("usagesynchronization.turn_on_automatic_sync"));

        bool onScreen = _expanded && IsUsagePage && Settings.UsagePage && !IsSuppressed;
        _syncCountdown = !_details && Settings.UsageAutoSync && Lead._refresh.IsEnabled;
        SyncTrack.Visibility = SyncProgress.Visibility = _syncCountdown ? Visibility.Visible : Visibility.Collapsed;
        double glyph = (_syncCountdown ? 13 : 18) / 24d;
        SyncGlyph.Width = SyncGlyph.Height = 24; SyncGlyph.RenderTransformOrigin = new Point(.5, .5);
        if (SyncGlyph.RenderTransform is ScaleTransform { IsFrozen: false } scale) scale.ScaleX = scale.ScaleY = glyph;
        else SyncGlyph.RenderTransform = new ScaleTransform(glyph, glyph);
        SyncArrows.StrokeThickness = _syncCountdown ? 1.65 * 18 / 13 : 1.65;
        UpdateSyncRing();
        var ringTimer = _syncRingTimer ??= new PromptTimer(Dispatcher, UpdateSyncRing) { Interval = TimeSpan.FromSeconds(1) };
        if (_syncCountdown && onScreen) { if (!ringTimer.IsEnabled) ringTimer.Start(); }
        else ringTimer.Stop();

        bool animations = Animates;
        string spin = !onScreen || !animations || !Refreshing ? "" : _details || Lead._syncAsked ? "details" : _syncCountdown ? "once" : "";
        if (_syncSpin == spin) return;
        _syncSpin = spin;
        SyncRotation.BeginAnimation(RotateTransform.AngleProperty, spin.Length == 0 ? null : new DoubleAnimation
        {
            From = 0, To = 360, Duration = TimeSpan.FromSeconds(1),
            RepeatBehavior = spin == "details" ? RepeatBehavior.Forever : new RepeatBehavior(1), FillBehavior = FillBehavior.Stop
        });
    }

    private void UpdateSyncRing()
    {
        if (!_syncCountdown || !_expanded || !IsUsagePage || !Settings.UsagePage || IsSuppressed)
        {
            if (!_syncCountdown) { SyncProgress.Data = null; _syncRingStep = -1; }
            _syncRingTimer?.Stop();
            return;
        }
        double fraction = Refreshing ? 1 : Math.Clamp((DateTime.UtcNow - Lead._syncCycleStart).TotalSeconds / Lead._refresh.Interval.TotalSeconds, 0, 1);
        int step = fraction <= 0 ? 0 : fraction >= .999 ? 360 : (int)Math.Round(fraction * 360);
        if (step == _syncRingStep) return;
        _syncRingStep = step;
        SyncProgress.Data = step <= 0 ? null : UI.ShareArc(step / 360d, new Point(12, 12), 10);
    }
}
