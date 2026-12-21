using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using EdgeBar.Native;

namespace EdgeBar;

internal sealed class DragHint : Window
{
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new TitledWindowPeer(this);
    private readonly Border _frame;
    private readonly TextBlock _text;

    public DragHint(PanelLook look)
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Topmost = true; ShowActivated = false; ShowInTaskbar = false; Focusable = false; IsHitTestVisible = false; Title = "EdgeBar";
        Content = _frame = Frame(look);
        look.GlassText(this);
        _text = (TextBlock)_frame.Child;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            SetWindowLongPtr(handle, ExStyle, GetWindowLongPtr(handle, ExStyle) | Transparent | ToolWindow | NoActivate);
            Follow();
        };
        _frame.SizeChanged += (_, _) => Follow();
    }

    internal static Border Frame(PanelLook look) => new()
    {
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, SnapsToDevicePixels = true,
        Child = new BrowserLabel { FontFamily = UI.PanelFont, FontSize = 12, TextWrapping = TextWrapping.NoWrap, Foreground = UI.Brush(look.Primary) },
        Background = UI.Brush(look.Glass("popup")), BorderBrush = UI.Brush(look.Hex("popupBorder")),
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3, 8, 4)
    };

    public void Say(string? words)
    {
        if (words is not null) _text.Text = words;
        _frame.Visibility = words is null ? Visibility.Hidden : Visibility.Visible;
        if (!IsVisible) Show();
        Follow();
    }

    private void Follow()
    {
        if (new WindowInteropHelper(this).Handle == 0) return;
        var pointer = WindowsHost.Cursor();
        var (bounds, _, scale) = WindowsHost.CursorScreen();
        double width = _frame.ActualWidth * scale, height = _frame.ActualHeight * scale;
        double x = pointer.X + 20 * scale, y = pointer.Y + 24 * scale;
        if (x + width > bounds.Right) x = pointer.X - 12 * scale - width;
        if (y + height > bounds.Bottom) y = pointer.Y - 12 * scale - height;
        WindowsHost.MoveTo(this, (int)Math.Round(x), (int)Math.Round(y));
    }

    private const int ExStyle = -20;
    private const nint Transparent = 0x20, ToolWindow = 0x80, NoActivate = 0x08000000;
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint handle, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint handle, int index, nint value);
}
