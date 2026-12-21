using System.Windows.Input;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public partial class App
{
    private const int VkEscape = 0x1B;
    private static readonly int[] ModifierKeysDown = [0x10, 0x11, 0x12, 0x5B, 0x5C];
    private PromptTimer? _holdRelease;
    private int _holdVk;

    internal bool HoldPassThrough { get; private set; }

    private static bool WatchesKey(ModifierKeys modifiers, Key key)
        => modifiers == ModifierKeys.None && !HotkeyText.IsFunctionKey(key.ToString());

    private HotkeyStatus WatchHoldKey(int vk)
        => _hotkeys is null || _hotkeySuspensions > 0 ? HotkeyStatus.Active : _hotkeys.WatchKey(vk) ? HotkeyStatus.Active : HotkeyStatus.Invalid;

    private void StopHoldClickThrough()
    {
        _hotkeys?.StopWatching();
        EndHoldPassThrough();
    }

    private void HoldKeyDown()
    {
        if (Exiting) return;
        if (ModifierKeysDown.Any(PasteInput.KeyDown)) return;
        if (_holdVk == VkEscape && Panels.Any(panel => panel.ReservesEscape)) return;
        BeginHoldPassThrough();
    }

    private void BeginHoldPassThrough()
    {
        if (HoldPassThrough || _holdVk == 0) return;
        HoldPassThrough = true;
        ApplyHoldPassThrough();
        _holdRelease ??= new PromptTimer(Dispatcher, () => { if (!PasteInput.KeyDown(_holdVk)) EndHoldPassThrough(); }) { Interval = TimeSpan.FromMilliseconds(30) };
        _holdRelease.Start();
    }

    private void EndHoldPassThrough()
    {
        _holdRelease?.Stop();
        if (!HoldPassThrough) return;
        HoldPassThrough = false;
        ApplyHoldPassThrough();
    }

    private void ApplyHoldPassThrough()
    {
        foreach (var panel in Panels.ToList()) panel.RefreshHoldPassThrough();
    }
}
