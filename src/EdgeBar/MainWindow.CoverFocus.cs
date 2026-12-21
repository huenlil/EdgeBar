using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Native;

namespace EdgeBar;

public partial class MainWindow
{
    private void AttachCoverFocus(FrameworkElement art)
    {
        var press = new ScaleTransform(1, 1);
        art.RenderTransform = new TransformGroup { Children = { art.RenderTransform, press } };
        bool pressed = false;
        void Press(bool down)
        {
            pressed = down;
            Soft.Pressed(press, down, Animates);
        }
        art.MouseLeftButtonDown += (_, e) =>
        {
            if (_media?.CurrentOwner is not { } owner || MediaAppWindows.Find(owner) == 0) return;
            Press(true); e.Handled = true;
        };
        art.MouseLeave += (_, _) => { if (pressed) Press(false); };
        _releaseCoverPress = () => { if (pressed) Press(false); };
        art.MouseLeftButtonUp += (_, e) =>
        {
            if (!pressed) return;
            Press(false); e.Handled = true;
            if (_media?.CurrentOwner is { } owner) MediaAppWindows.Activate(MediaAppWindows.Find(owner));
        };
    }
}
