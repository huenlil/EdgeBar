using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public partial class MainWindow
{
    private bool _hotkeyOpened;
    private bool _hotkeyPinned;
    private PanelKeyboard? _panelKeyboard;
    private PanelKeyboard PanelKeys => _panelKeyboard ??= new PanelKeyboard(this, () => Settings.WindowCapture);

    internal bool HiddenByUser => (_app.UserHidden || _app.RuleHidesAll && _lead is null) && !_hotkeyOpened;
    internal IntPtr HotkeyMonitor => MonitorHandle;
    internal bool IsOpenForHotkey => _expanded && !_preview;
    internal bool IsHotkeyPinned => _hotkeyPinned;

    internal void OpenFromHotkey(PanelPage? page = null, bool byKey = true)
    {
        if (_expanded) return;
        _hotkeyPage = page;
        try { OpenPanel(byKey); } finally { _hotkeyPage = null; }
    }

    private PanelPage? _hotkeyPage;

    private void OpenPanel(bool byKey)
    {
        if (_preview) { if (_previewExpanded) return; _app.EndPreviewFromPanel(); }
        if (Settings.Behavior(_context, _host.App.Name, _host.App.Path, _host.BackgroundKind) == WindowBehavior.Hide) return;
        if (_app.UserHidden && !_hotkeyOpened) { _hotkeyOpened = true; ApplySettings(); }
        _hover.Stop(); _leave.Stop();
        _hotkeyPinned = true;
        SetExpanded(true, keyboard: byKey);
        if (!_expanded) { _hotkeyPinned = false; if (_hotkeyOpened) { _hotkeyOpened = false; ApplySettings(); } }
        else if (byKey && PanelTakesKeyboard) TakeKeyboard();
    }

    private void TakeKeyboard()
    {
        if (!PanelKeys.Take()) return;
#if ENABLE_CLIPBOARD
        _app.Shelf.TypingTarget = PanelKeys.Previous;
#endif
        Dispatcher.BeginInvoke(() => { if (PanelKeys.Holding && _expanded) FocusPanelStart(); }, DispatcherPriority.Input);
    }

    private void FocusPanelStart()
    {
        if (CurrentPage == PanelPage.Notices && _pageRows.Count > 0) { _pageRows[0].Row.Focus(); return; }
        if (CurrentPage == PanelPage.Dock) { Keyboard.Focus(DockContent); return; }
        Keyboard.Focus(PageButton(CurrentPage));
    }

    private void ReleaseKeyboard(bool giveBack) => PanelKeys.Release(giveBack);

    internal void CollapseFromHotkey() => SetExpanded(false, keyboard: true);

    internal bool HotkeyPinned(bool inside)
    {
        if (inside) _hotkeyPinned = false;
        return _hotkeyPinned;
    }

    internal void ReleaseHotkeyPin() => _hotkeyPinned = false;

    internal void HotkeyPanelCollapsed()
    {
        ReleaseKeyboard(giveBack: true);
        _hotkeyPinned = false;
        if (!_hotkeyOpened) return;
        _hotkeyOpened = false;
        if (!_app.UserHidden) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Send, Rehide);
    }

    internal void UserHiddenChanged()
    {
        _hotkeyOpened = false; _hotkeyPinned = false;
        ReleaseKeyboard(giveBack: true);
        if (_app.UserHidden || _app.RuleHidesAll && _lead is null)
        {
            _hover.Stop(); _leave.Stop(); _pointerInside = false; _cursorInCompact = false;
        }
        ApplySettings(true);
    }

    private void Rehide()
    {
        if (IsLoaded && HiddenByUser && !_expanded) ApplySettings();
    }
}
