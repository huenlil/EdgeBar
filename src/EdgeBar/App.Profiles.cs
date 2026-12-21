using System.Runtime.InteropServices;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Core.Agents;
using EdgeBar.Native;

namespace EdgeBar;

public partial class App
{
    private readonly Dictionary<Guid, AppSettings> _profileSettings = [];
    internal event Action? AgentSeen;

    internal void MarkAgentSeen(string harness)
    {
        if (!AgentHarnesses.MarkSeen(harness, Settings, _profileSettings.Values)) return;
        QueueSave();
        AgentSeen?.Invoke();
    }
    internal ProfileRule? HoldingRule { get; private set; }
    internal bool RuleHidesAll { get; private set; }
    private DispatcherTimer? _ruleTimer;
    private bool _ruleCheckQueued;

    internal AppSettings SettingsFor(Guid? profile)
    {
        if (profile is not { } id || id == Settings.CurrentProfile || Profiles.Find(Settings, id) is null) return Settings;
        if (!_profileSettings.TryGetValue(id, out var shown))
        {
            shown = Profiles.For(Settings, id);
#if !ENABLE_CLIPBOARD
            DisableClipboardSettings(shown);
#endif
            _profileSettings[id] = shown;
        }
        return shown;
    }
    internal void UpdateSettingsFor(Guid? profile, AppSettings edited)
    {
        if (profile is not { } id || id == Settings.CurrentProfile || Profiles.Find(Settings, id) is null) UpdateSettings(edited);
        else UpdateSettings(Profiles.Store(Settings, id, edited));
    }
    internal void PanelSettingsEdited(MainWindow panel)
    {
        if (panel.Profile is { } id && id != Settings.CurrentProfile && _profileSettings.TryGetValue(id, out var own))
        {
            Settings = Profiles.Store(Settings, id, own);
            _profileSettings[id] = own;
        }
        QueueSave();
    }

    internal void PageChosen(MainWindow from, PanelPage page)
    {
        foreach (var panel in Panels.ToList())
            if (panel != from && ReferenceEquals(panel.PanelSettings, from.PanelSettings)) panel.FollowPage(page);
    }

    internal MainWindow PreviewPanel => Panels.FirstOrDefault(panel => (panel.Profile ?? Settings.CurrentProfile) == Settings.CurrentProfile) ?? MainPanel;

    internal IEnumerable<AppSettings> ShownSettings => Panels.Select(panel => panel.PanelSettings).Distinct();
    internal bool QuotaWantedAnywhere => ShownSettings.Any(settings => settings.QuotaWanted);
    internal AppSettings DataSettings()
    {
        var settings = Settings.Copy();
        if (!settings.QuotaWanted && QuotaWantedAnywhere) settings.UsagePage = true;
        return settings;
    }
    private string DataKey()
    {
        var settings = DataSettings();
        bool antigravityCli = settings.EnabledApps.Any(e => e.QuotaSource == ProviderId.Antigravity && e.AntigravityCli);
        return string.Join("|", settings.IncludeWsl, antigravityCli, string.Join(",", settings.RequiredProviders.Order()), string.Join(",", settings.EnabledApps.Select(e => e.ConfigurationKey).Order()));
    }

    internal void ChooseProfile(Guid id)
    {
        if (Profiles.Find(Settings, id) is null) return;
        if (id == Settings.CurrentProfile) { if (Settings.ReturnProfile is not null) KeepProfile(); return; }
        var settings = Profiles.Switch(Settings, id);
        settings.ReturnProfile = null;
        UpdateSettings(settings);
    }
    internal void KeepProfile()
    {
        var settings = Settings.Copy(); settings.ReturnProfile = null;
        UpdateSettings(settings);
    }
    internal void CreateProfile(Guid id, bool blank)
    {
        if (Settings.Profiles.Count >= Profiles.Maximum) return;
        var settings = Settings.Copy();
        var name = Profiles.NextName(settings);
        var made = blank ? Profiles.Blank(name) : Profiles.Duplicate(settings, settings.CurrentProfile, name);
        made.Id = id; settings.Profiles.Add(made);
        settings = Profiles.Switch(settings, made.Id);
        settings.ReturnProfile = null;
        UpdateSettings(settings);
    }
    internal void NextProfile()
    {
        var list = Settings.Profiles;
        if (list.Count < 2) return;
        int at = list.FindIndex(profile => profile.Id == Settings.CurrentProfile);
        ChooseProfile(list[(at + 1) % list.Count].Id);
    }

    private void ReturnFromRule()
    {
        bool changed = false;
        if (Settings.ReturnProfile is { } back && Profiles.Find(Settings, back) is not null)
        {
            Settings = Profiles.Switch(Settings, back);
            Settings.ReturnProfile = null;
            changed = true;
        }
        if (Settings.ClickThroughByRule)
        {
            Settings.ClickThrough = Settings.ClickThroughByRule = false;
            changed = true;
        }
        if (changed) QueueSave();
    }

    internal void RefreshHoldingRule()
    {
        if (HoldingRule is { } holding) HoldingRule = Settings.ProfileRules.FirstOrDefault(rule => rule.Id == holding.Id && rule.Enabled);
    }
    internal void ApplyProfileRules()
    {
        RefreshHoldingRule();
        bool wanted = Settings.ProfileRules.Any(rule => rule.Enabled);
        if (!wanted)
        {
            _ruleTimer?.Stop();
            if (_appliedRule is not null) QueueRuleCheck();
            return;
        }
        if (_ruleTimer is null)
        {
            _ruleTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1500) };
            _ruleTimer.Tick += (_, _) => CheckProfileRules();
        }
        if (DisplayPower.Unseen) { _ruleTimer.Stop(); return; }
        if (!_ruleTimer.IsEnabled) _ruleTimer.Start();
        QueueRuleCheck();
    }
    internal void UpdateRuleTimerForDisplay()
    {
        if (Exiting || _ruleTimer is null) return;
        if (DisplayPower.Unseen) { _ruleTimer.Stop(); return; }
        if (Settings.ProfileRules.Any(rule => rule.Enabled))
        {
            if (!_ruleTimer.IsEnabled) _ruleTimer.Start();
            QueueRuleCheck();
        }
    }
    private void QueueRuleCheck()
    {
        if (_ruleCheckQueued) return;
        _ruleCheckQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _ruleCheckQueued = false; CheckProfileRules(); });
    }
    private void CheckProfileRules()
    {
        if (Exiting || MainPanel is null) return;
        var rules = Settings.ProfileRules;
        ProfileRule? holding = null;
        if (rules.Any(rule => rule.Enabled))
        {
            var (name, path) = rules.Any(rule => rule.Enabled && rule.Trigger == ProfileTrigger.Foreground) ? ForegroundApp() : ("", "");
            holding = Profiles.Holding(rules, ProcessSnapshot.AnyRecent, name, path);
        }
        if (holding?.Id == _appliedRule?.Id)
        {
            HoldingRule = holding;
            if (holding is not null && holding.ClickThrough != _appliedRule!.ClickThrough)
            {
                _appliedRule = holding;
                if (Profiles.RuleClickThrough(Settings, null, holding) is { } changed) UseRuleSettings(changed);
            }
            return;
        }
        RuleChanged(holding);
    }
    private void UseRuleSettings(AppSettings settings)
    {
        bool throughChanged = settings.ClickThrough != Settings.ClickThrough;
        UpdateSettings(settings);
        if (throughChanged) _settingsWindow?.ClickThroughChanged();
    }
    private ProfileRule? _appliedRule;
    private void RuleChanged(ProfileRule? next)
    {
        var previous = _appliedRule;
        PlannerTrace.Note($"profile rule {previous?.Name ?? "-"} -> {next?.Name ?? "-"}");
        _appliedRule = next; HoldingRule = next;
        Guid? to = null, back = null;
        if (next?.Profile is { } wanted)
        {
            if (wanted != Settings.CurrentProfile) { to = wanted; back = Settings.ReturnProfile ?? Settings.CurrentProfile; }
        }
        else if (previous?.Profile is { } was && Settings.ReturnProfile is { } home && Settings.CurrentProfile == was) to = home;
        AppSettings? settings = null;
        if (to is { } target && Profiles.Find(Settings, target) is not null)
        {
            settings = Profiles.Switch(Settings, target);
            settings.ReturnProfile = back;
        }
        settings = Profiles.RuleClickThrough(Settings, settings, next);
        if (settings is not null) UseRuleSettings(settings);
        else ArrangePanels();
        _settingsWindow?.ProfilesChanged();
    }

    private void ArrangePanels()
    {
        var styles = Panels.ToDictionary(panel => panel, panel => panel.PanelSettings.Style);
        bool data = _dataKey != DataKey();
        AssignDisplays();
        ApplyToPanels(styles);
        StartMedia(); UpdateMonitorExtras();
#if ENABLE_CLIPBOARD
        Shelf.Apply(ShelfSettings());
        _clipboardNotices?.ApplySettings();
#endif
        if (data) { _dataKey = DataKey(); _ = MainPanel.RefreshAutomaticallyAsync(queueIfBusy: true); }
    }
    private string _dataKey = "";
    private void ApplyToPanels(IReadOnlyDictionary<MainWindow, CompactStyle> styles)
    {
        foreach (var panel in Panels.ToList())
        {
            panel.UseLook();
            if (styles.TryGetValue(panel, out var style) && style != panel.PanelSettings.Style) panel.MorphShape();
            else panel.ApplySettings();
        }
        ScheduleDaylight();
    }
#if ENABLE_CLIPBOARD
    private AppSettings ShelfSettings()
    {
        if (Settings.ClipboardPage || MainPanel is null || !ShownSettings.Any(settings => settings.ClipboardPage)) return Settings;
        var settings = Settings.Copy(); settings.ClipboardPage = true;
        return settings;
    }
#endif

    private (string Name, string Path) ForegroundApp()
    {
        var window = GetForegroundWindow();
        if (window != IntPtr.Zero && window == WindowsHost.KeyboardPanel) return _foreground;
        if (window == IntPtr.Zero) return ("", "");
        GetWindowThreadProcessId(window, out var pid);
        if (pid == Environment.ProcessId && Panels.Any(panel => panel.Handle == window)) return _foreground;
        if (pid == 0 || pid == Environment.ProcessId) return ("", "");
        if (pid == _foregroundPid) return _foreground;
        _foregroundPid = pid; _foreground = AppIdentity.NameAndPath((int)pid);
        return _foreground;
    }
    private uint _foregroundPid;
    private (string Name, string Path) _foreground = ("", "");
    [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
}
