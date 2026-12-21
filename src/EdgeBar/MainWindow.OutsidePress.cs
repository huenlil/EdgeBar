using System.Windows;
using EdgeBar.Native;

namespace EdgeBar;

public partial class MainWindow
{
    private PointerPressObserver? _outsidePress;
    private bool _pressedOutside;

    private void WatchOutsidePress(bool watch)
    {
        if (watch) { _outsidePress ??= new PointerPressObserver(Dispatcher, OutsidePressed); return; }
        _outsidePress?.Dispose(); _outsidePress = null; _pressedOutside = false;
    }

    private void OutsidePressed(Point point)
    {
        if (!_expanded || _preview || _app.Exiting) return;
        if (InsideOpenPanel(point) || WindowsHost.OwnWindowAt(point)) return;
        _pressedOutside = true;
        PlannerTrace.Note("press outside the panel");
        if (IsActive) return;
        PointerChanged(false);
    }
}
