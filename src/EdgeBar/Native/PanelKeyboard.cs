using System.Windows;
using System.Windows.Interop;

namespace EdgeBar.Native;

internal sealed class PanelKeyboard
{
    private readonly Window _window;
    private readonly Func<bool> _capturable;
    private IntPtr _previous;

    public PanelKeyboard(Window window, Func<bool> capturable) { _window = window; _capturable = capturable; }

    public bool Holding { get; private set; }

    public IntPtr Previous => Holding ? _previous : IntPtr.Zero;

    public bool Take()
    {
        var own = new WindowInteropHelper(_window).Handle;
        if (own == IntPtr.Zero) return false;
        var foreground = PasteInput.Foreground;
        if (!Holding && foreground != own) _previous = foreground;
        Holding = true;
        WindowsHost.KeyboardPanel = own;
        WindowsHost.SetCapturable(_window, true);
        _window.Activate();
        return true;
    }

    public void Release(bool giveBack)
    {
        if (!Holding) return;
        Holding = false;
        var previous = _previous; _previous = IntPtr.Zero;
        var own = new WindowInteropHelper(_window).Handle;
        if (own == IntPtr.Zero) return;
        WindowsHost.SetCapturable(_window, _capturable());
        if (giveBack && ShouldReturn(own, previous, PasteInput.Foreground)) PasteInput.Activate(previous);
        if (WindowsHost.KeyboardPanel == own) WindowsHost.KeyboardPanel = IntPtr.Zero;
    }

    internal static bool ShouldReturn(IntPtr own, IntPtr previous, IntPtr foreground)
        => previous != own && foreground == own && PasteInput.IsOther(previous);
}
