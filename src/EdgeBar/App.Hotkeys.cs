using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public partial class App
{
    private GlobalHotkeys? _hotkeys;
    private readonly Dictionary<HotkeyKind, HotkeyStatus> _hotkeyStatus = Enum.GetValues<HotkeyKind>().ToDictionary(kind => kind, _ => HotkeyStatus.Unset);
    private Dictionary<HotkeyKind, string> _hotkeyTexts = [];
    private int _hotkeySuspensions;

    public event EventHandler? HotkeysChanged;
    public event EventHandler? UserHiddenChanged;

    public bool UserHidden { get; private set; }

    public HotkeyStatus StatusOf(HotkeyKind kind) => _hotkeyStatus[kind];

    internal void InitializeHotkeys()
    {
        if (_hotkeys is not null) return;
        _hotkeys = new GlobalHotkeys();
        _hotkeys.Pressed += HotkeyPressed; _hotkeys.WatchedKeyDown += HoldKeyDown;
        ApplyHotkeys();
    }

    public void ApplyHotkeys()
    {
        var texts = Enum.GetValues<HotkeyKind>().ToDictionary(kind => kind, kind => kind == HotkeyKind.Notices && !Settings.NoticesEnabled ? "" : Settings.Hotkey(kind));
        bool unchanged = texts.All(pair => _hotkeyTexts.TryGetValue(pair.Key, out var text) && text == pair.Value)
            && _hotkeyStatus.Values.All(status => status is HotkeyStatus.Active or HotkeyStatus.Unset);
        _hotkeyTexts = texts;
        if (unchanged && _hotkeySuspensions == 0 && _hotkeys is not null) return;
        RegisterHotkeys();
    }

    public void SuspendHotkeys()
    {
        if (_hotkeySuspensions++ > 0 || _hotkeys is null) return;
        foreach (var kind in Enum.GetValues<HotkeyKind>()) _hotkeys.Unregister(kind);
        StopHoldClickThrough();
    }

    public void ResumeHotkeys()
    {
        if (_hotkeySuspensions == 0) return;
        if (--_hotkeySuspensions == 0) RegisterHotkeys();
    }

    internal void DisposeHotkeys()
    {
        StopHoldClickThrough();
        if (_hotkeys is null) return;
        _hotkeys.Pressed -= HotkeyPressed; _hotkeys.WatchedKeyDown -= HoldKeyDown; _hotkeys.Dispose(); _hotkeys = null;
    }

    public void ToggleHidden() => SetUserHidden(!UserHidden);
    public void SetUserHidden(bool hidden)
    {
        if (UserHidden == hidden) return;
        UserHidden = hidden;
        foreach (var panel in Panels.ToList()) panel.UserHiddenChanged();
        UserHiddenChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleClickThrough()
    {
        var settings = Settings.Copy();
        settings.ClickThrough = !settings.ClickThrough;
        settings.ClickThroughByRule = false;
        UpdateSettings(settings);
        _settingsWindow?.ClickThroughChanged();
    }

    public void CycleCompactStyle()
    {
        var settings = Settings.Copy();
        var styles = Enum.GetValues<CompactStyle>();
        settings.Style = styles[(Array.IndexOf(styles, settings.Style) + 1) % styles.Length];
        UpdateSettings(settings);
        _settingsWindow?.CompactStyleChanged();
    }

    public void ToggleLineStyle()
    {
        var settings = Settings.Copy();
        settings.Style = settings.Style == CompactStyle.Line ? settings.ShapeStyle : CompactStyle.Line;
        UpdateSettings(settings);
        _settingsWindow?.CompactStyleChanged();
    }

    private void ToggleSettingsFromHotkey()
    {
        if (_settingsWindow is { WindowState: not System.Windows.WindowState.Minimized } open) open.Close();
        else OpenSettings();
    }

    private MainWindow PanelUnderPointer()
    {
        var monitor = GlobalHotkeys.CursorMonitor();
        return Panels.FirstOrDefault(panel => panel.HotkeyMonitor == monitor) ?? MainPanel;
    }

    public void ToggleExpandFromHotkey()
    {
        if (Panels.FirstOrDefault(panel => panel.IsOpenForHotkey) is { } open) { open.CollapseFromHotkey(); return; }
        PanelUnderPointer().OpenFromHotkey();
    }

    public void OpenPageFromHotkey(int place)
    {
        var target = Panels.FirstOrDefault(panel => panel.IsOpenForHotkey) ?? PanelUnderPointer();
        var pages = PanelPages.Visible(target.PanelSettings);
        if (place < 0 || place >= pages.Count) return;
        var page = pages[place];
        if (target.IsOpenForHotkey)
        {
            if (target.CurrentPage == page) target.CollapseFromHotkey(); else target.SelectPage(page);
            return;
        }
        target.OpenFromHotkey(page);
    }

    private void NoticesFromHotkey()
    {
        if (!Settings.NoticesEnabled) return;
        foreach (var panel in Panels) if (panel.NoticeKeyboard()) return;
        PanelUnderPointer().OpenNoticesPage();
    }

    private void OpenDockMenuFromHotkey()
    {
        var target = Panels.FirstOrDefault(panel => panel.IsOpenForHotkey) ?? PanelUnderPointer();
        target.ToggleDockQuickMenuFromHotkey();
    }

    public void ResizeFromHotkey(int arrow)
    {
        var target = Panels.FirstOrDefault(panel => panel.IsOpenForHotkey) ?? PanelUnderPointer();
        target.ResizeFromKeyboard(KeyboardResize.Of(arrow));
    }

    private void RegisterHotkeys()
    {
        foreach (var kind in Enum.GetValues<HotkeyKind>()) _hotkeys?.Unregister(kind);
        StopHoldClickThrough(); _holdVk = 0;
        var plans = HotkeyText.Plan(kind => _hotkeyTexts.GetValueOrDefault(kind), HotkeyGesture.IsKeyName);
        foreach (var kind in HotkeyText.Priority)
        {
            var (status, text) = plans[kind];
            _hotkeyStatus[kind] = status ?? (HotkeyText.IsArrows(kind) ? RegisterArrows(kind, text) : Register(kind, text, 0, repeat: false));
        }
        HotkeysChanged?.Invoke(this, EventArgs.Empty);
    }

    private HotkeyStatus Register(HotkeyKind kind, string text, int slot, bool repeat)
    {
        bool bare = HotkeyText.AllowsBareKey(kind);
        if (!HotkeyGesture.TryParse(text, out var modifiers, out var key, bare)
            || !HotkeyGesture.ToNative(modifiers, key, out uint fs, out uint vk, repeat, bare))
            return HotkeyStatus.Invalid;
        if (kind == HotkeyKind.HoldClickThrough)
        {
            _holdVk = (int)vk;
            if (WatchesKey(modifiers, key)) return WatchHoldKey((int)vk);
        }
        return _hotkeys is null || _hotkeySuspensions > 0 ? HotkeyStatus.Active : _hotkeys.Register(kind, fs, vk, slot);
    }

    private HotkeyStatus RegisterArrows(HotkeyKind kind, string text)
    {
        if (!HotkeyText.TryParseArrows(text, out var modifiers)) return HotkeyStatus.Invalid;
        var status = HotkeyStatus.Active;
        for (int arrow = 0; arrow < HotkeyText.ArrowKeys.Count && status == HotkeyStatus.Active; arrow++)
            status = Register(kind, HotkeyText.Format(modifiers, HotkeyText.ArrowKeys[arrow]), arrow, repeat: true);
        if (status != HotkeyStatus.Active) _hotkeys?.Unregister(kind);
        return status;
    }

    private void HotkeyPressed(HotkeyKind kind, int slot)
    {
        if (Exiting) return;
        switch (kind)
        {
            case HotkeyKind.Hide: ToggleHidden(); break;
            case HotkeyKind.Expand: ToggleExpandFromHotkey(); break;
            case HotkeyKind.Resize: ResizeFromHotkey(slot); break;
            case HotkeyKind.Move: PanelUnderPointer().MoveFromKeyboard(slot); break;
            case HotkeyKind.ClickThrough: ToggleClickThrough(); break;
            case HotkeyKind.HoldClickThrough: BeginHoldPassThrough(); break;
            case HotkeyKind.OpenSettings: ToggleSettingsFromHotkey(); break;
            case >= HotkeyKind.Page1 and <= HotkeyKind.Page10: OpenPageFromHotkey(kind - HotkeyKind.Page1); break;
            case HotkeyKind.Refresh: MainPanel.SyncNow(); break;
            case HotkeyKind.CycleStyle: CycleCompactStyle(); break;
            case HotkeyKind.LineStyle: ToggleLineStyle(); break;
            case HotkeyKind.NextProfile: NextProfile(); break;
            case HotkeyKind.Notices: NoticesFromHotkey(); break;
            case HotkeyKind.ReleaseMemory: ReleaseMemoryNow(); break;
            case HotkeyKind.DockMenu: OpenDockMenuFromHotkey(); break;
        }
    }
}
