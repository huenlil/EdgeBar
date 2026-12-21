#if PLANNER_TRACE
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EdgeBar.Native;
using Control = System.Windows.Controls.Control;

namespace EdgeBar;

public partial class MainWindow
{
    private string _tracedSettings = "";
    private int _traceKeys;
    private const int TraceKeyLines = 24;

    partial void TracePlanner()
    {
        if (new WindowInteropHelper(this).Handle != IntPtr.Zero) HookTrace();
        else SourceInitialized += (_, _) => HookTrace();
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            if (e.NewFocus is not TextBoxBase box) return;
            _traceKeys = TraceKeyLines;
            PlannerTrace.Note($"{Describe(box)} got the keyboard from {Describe(e.OldFocus)}, page {CurrentPage}");
        }), true);
        AddHandler(Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            if (e.OldFocus is TextBoxBase box) PlannerTrace.Note($"{Describe(box)} lost the keyboard to {Describe(e.NewFocus)}", stack: true);
        }), true);
        AddHandler(Keyboard.KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (TakeKeyLine()) PlannerTrace.Note($"key {KeyKind(e)} arrived, keyboard on {Describe(Keyboard.FocusedElement)}, handled {e.Handled}");
        }), true);
        AddHandler(TextCompositionManager.TextInputEvent, new TextCompositionEventHandler((_, e) =>
        {
            if (TakeKeyLine()) PlannerTrace.Note($"text input of {e.Text.Length} characters arrived, keyboard on {Describe(Keyboard.FocusedElement)}, handled {e.Handled}");
        }), true);
        AddHandler(TextBoxBase.TextChangedEvent, new System.Windows.Controls.TextChangedEventHandler((_, e) =>
        {
            if (e.OriginalSource is System.Windows.Controls.TextBox box && TakeKeyLine()) PlannerTrace.Note($"{Describe(box)} now holds {box.Text.Length} characters");
        }), true);
    }

    private bool TakeKeyLine()
    {
        if (_traceKeys <= 0) return false;
        _traceKeys--;
        return true;
    }

    partial void TracePress(MouseButtonEventArgs e)
    {
        var box = BoxOf(e.OriginalSource as DependencyObject);
        if (box is null)
        {
            PlannerTrace.Note($"press on {e.OriginalSource?.GetType().Name}, clicks {e.ClickCount}, page {CurrentPage}");
            return;
        }
        _traceKeys = TraceKeyLines;
        PlannerTrace.Note($"press on {e.OriginalSource?.GetType().Name} in {Describe(box)}, clicks {e.ClickCount}, page {CurrentPage}: box enabled {box.IsEnabled}, " +
            $"read-only {box.IsReadOnly}, visible {box.IsVisible}, focusable {box.Focusable}, has the keyboard {box.IsKeyboardFocusWithin}; {KeyboardState()}");
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            PlannerTrace.Note($"after the press: {Describe(box)} {(box.IsKeyboardFocusWithin ? "has" : "does NOT have")} the keyboard, which is on {Describe(Keyboard.FocusedElement)}; {KeyboardState()}"));
    }

    partial void TraceTyping(Control box, IntPtr foregroundBefore)
        => PlannerTrace.Note($"typing begins in {Describe(box)}: foreground before {PlannerTrace.Window(foregroundBefore)}, panel active {IsActive}");

    partial void TraceSettings()
    {
        var s = Settings;
        string text = $"always on top {s.AlwaysOnTop}, force on top {s.ForceTopmost}, window capture {s.WindowCapture}, click-through {s.ClickThrough} " +
            $"(by a rule {s.ClickThroughByRule}, open panel takes clicks {s.ClickThroughPanel}, keyboard by shortcut {s.ClickThroughKeyboard}), click to open {s.ClickToExpand}, " +
            $"rules: maximized {s.Maximized}, borderless {s.Borderless}, exclusive {s.Exclusive}, occupied {s.Occupied}; displays {GetSystemMetrics(80)}";
        if (text == _tracedSettings) return;
        _tracedSettings = text;
        PlannerTrace.Note($"settings of panel 0x{new WindowInteropHelper(this).Handle.ToInt64():x}: {text}");
    }

    private string KeyboardState()
    {
        var handle = new WindowInteropHelper(this).Handle;
        long style = GetWindowLongPtr(handle, -20).ToInt64();
        var flags = new List<string>();
        if ((style & 0x08000000) != 0) flags.Add("no-activate");
        if ((style & 0x20) != 0) flags.Add("transparent");
        if ((style & 0x8) != 0) flags.Add("topmost");
        if ((style & 0x80000) != 0) flags.Add("layered");
        return $"panel 0x{handle.ToInt64():x} active {IsActive}, open {_expanded}, styles {string.Join('+', flags)}, enabled {IsWindowEnabled(handle)}, " +
            $"keyboard by shortcut {PanelKeys.Holding}, click-through {ClickThrough}, mouse captured by {Describe(Mouse.Captured)}, " +
            $"input method {InputMethod.Current.ImeState}, layout {GetKeyboardLayout(0).ToInt64() & 0xFFFF:x4}";
    }

    private void HookTrace()
    {
        if (HwndSource.FromHwnd(new WindowInteropHelper(this).Handle) is not { } source) return;
        source.AddHook(TraceMessages);
        TraceSettings();
    }

    private static IntPtr TraceMessages(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        string panel = $"panel 0x{hwnd.ToInt64():x}";
        switch (message)
        {
            case 0x0006:
                string state = (wParam.ToInt64() & 0xFFFF) switch { 0 => "inactive", 1 => "active", 2 => "active by a click", _ => "?" };
                PlannerTrace.Note($"WM_ACTIVATE {state}, {panel}, other window {PlannerTrace.Window(lParam)}");
                break;
            case 0x001C:
                PlannerTrace.Note($"WM_ACTIVATEAPP {(wParam != IntPtr.Zero ? "EdgeBar activated" : "EdgeBar deactivated")}, {panel}");
                break;
            case 0x0007:
                PlannerTrace.Note($"WM_SETFOCUS, {panel}, from {PlannerTrace.Window(wParam)}");
                break;
            case 0x0008:
                PlannerTrace.Note($"WM_KILLFOCUS, {panel}, to {PlannerTrace.Window(wParam)}", stack: true);
                break;
            case 0x000A:
                PlannerTrace.Note($"WM_ENABLE {wParam != IntPtr.Zero}, {panel}", stack: true);
                break;
            case 0x0051:
                PlannerTrace.Note($"WM_INPUTLANGCHANGE to layout {lParam.ToInt64() & 0xFFFF:x4}, {panel}");
                break;
            case 0x0281:
                PlannerTrace.Note($"WM_IME_SETCONTEXT {(wParam != IntPtr.Zero ? "on" : "off")}, {panel}");
                break;
        }
        return IntPtr.Zero;
    }

    private static TextBoxBase? BoxOf(DependencyObject? node)
    {
        for (; node is not null; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (node is TextBoxBase box) return box;
        return null;
    }

    private static string Describe(object? element) => element switch
    {
        null => "nothing",
        Control control when AutomationProperties.GetName(control) is { Length: > 0 } name => $"{control.GetType().Name} \"{name}\"",
        _ => element.GetType().Name
    };

    private static string KeyKind(KeyEventArgs e)
    {
        var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key == Key.System ? e.SystemKey : e.Key;
        bool character = key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9 or Key.Space or >= Key.Oem1 and <= Key.Oem102;
        return (e.Key == Key.ImeProcessed ? "IME " : "") + (character ? "character" : key.ToString());
    }

    [DllImport("user32")] private static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32")] private static extern IntPtr GetKeyboardLayout(uint thread);
}
#endif
