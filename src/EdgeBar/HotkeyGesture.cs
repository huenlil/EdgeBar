using System.Windows.Input;
using EdgeBar.Core;

namespace EdgeBar;

public static class HotkeyGesture
{
    public static bool TryParse(string text, out ModifierKeys modifiers, out Key key, bool bareKeyOk = false)
    {
        modifiers = ModifierKeys.None; key = Key.None;
        if (!HotkeyText.TryParse(text, out var flags, out var name, bareKeyOk) || !TryKey(name, out var parsed) || !IsAllowed(ToWpf(flags), parsed, bareKeyOk)) return false;
        modifiers = ToWpf(flags); key = parsed;
        return true;
    }

    public static string Format(ModifierKeys modifiers, Key key, bool bareKeyOk = false)
        => IsAllowed(modifiers, key, bareKeyOk) ? HotkeyText.Format(FromWpf(modifiers), Name(key)) : "";

    public static bool IsAllowed(ModifierKeys modifiers, Key key, bool bareKeyOk = false)
        => IsMainKey(key) && (modifiers & ~(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Windows)) == 0
           && HotkeyText.IsAllowed(FromWpf(modifiers), Name(key), bareKeyOk);

    public static bool ToNative(ModifierKeys modifiers, Key key, out uint fsModifiers, out uint vk, bool repeat = false, bool bareKeyOk = false)
    {
        fsModifiers = 0; vk = 0;
        if (!IsAllowed(modifiers, key, bareKeyOk)) return false;
        if (modifiers.HasFlag(ModifierKeys.Alt)) fsModifiers |= 0x0001;
        if (modifiers.HasFlag(ModifierKeys.Control)) fsModifiers |= 0x0002;
        if (modifiers.HasFlag(ModifierKeys.Shift)) fsModifiers |= 0x0004;
        if (modifiers.HasFlag(ModifierKeys.Windows)) fsModifiers |= 0x0008;
        if (!repeat) fsModifiers |= 0x4000;
        vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        return vk != 0;
    }

    public static Key KeyOf(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.ImeProcessed => e.ImeProcessedKey,
        Key.DeadCharProcessed => e.DeadCharProcessedKey,
        _ => e.Key
    };

    public static bool IsKeyName(string name) => TryKey(name, out _);

    private static bool TryKey(string name, out Key key)
    {
        key = Key.None;
        if (name.Length == 0 || !char.IsLetter(name[0]) || !name.All(char.IsLetterOrDigit)) return false;
        return Enum.TryParse(name, true, out key) && Enum.IsDefined(key) && IsMainKey(key);
    }

    private static bool IsMainKey(Key key) => key is not (Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.ImeProcessed or Key.DeadCharProcessed)
        && Enum.IsDefined(key) && KeyInterop.VirtualKeyFromKey(key) != 0;

    private static string Name(Key key) => key switch
    {
        Key.Enter => "Enter", Key.PageUp => "PageUp", Key.PageDown => "PageDown", Key.CapsLock => "CapsLock", Key.PrintScreen => "PrintScreen",
        _ => key.ToString()
    };

    internal static HotkeyModifiers FromWpf(ModifierKeys modifiers)
        => (modifiers.HasFlag(ModifierKeys.Control) ? HotkeyModifiers.Ctrl : 0) | (modifiers.HasFlag(ModifierKeys.Alt) ? HotkeyModifiers.Alt : 0)
           | (modifiers.HasFlag(ModifierKeys.Shift) ? HotkeyModifiers.Shift : 0) | (modifiers.HasFlag(ModifierKeys.Windows) ? HotkeyModifiers.Win : 0);

    private static ModifierKeys ToWpf(HotkeyModifiers modifiers)
        => (modifiers.HasFlag(HotkeyModifiers.Ctrl) ? ModifierKeys.Control : 0) | (modifiers.HasFlag(HotkeyModifiers.Alt) ? ModifierKeys.Alt : 0)
           | (modifiers.HasFlag(HotkeyModifiers.Shift) ? ModifierKeys.Shift : 0) | (modifiers.HasFlag(HotkeyModifiers.Win) ? ModifierKeys.Windows : 0);
}
