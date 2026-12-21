using System.Windows;
using System.Windows.Interop;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public partial class MainWindow
{
    private bool _ownPress;
    private DropRelay.Forward? _forward;
    private bool _forwardTried;
    private DataObject? _helperDrag;

    private void InitializeDropHelper() => PreviewMouseDown += (_, _) => _ownPress = true;

    private bool TakesDrops => PanelPages.Shown(Settings, PanelPage.Clipboard) && Settings.ShelfShown != ShelfShown.Clipboard;

    private void TrackDropHelper(Point cursor, bool tracking = true)
    {
        if (_app.DropHelper is not { Ready: true } helper) return;
        bool held = PasteInput.KeyDown(0x01) || PasteInput.KeyDown(0x02);
        if (!held) _ownPress = false;
        var zone = tracking ? ScreenBounds(HoverZone) : Rect.Empty;
        bool wanted = tracking && held && !_ownPress && !_draggingOut && !_moveArmed && !ClickThrough && TakesDrops && !zone.IsEmpty && zone.Contains(cursor);
        if (wanted) helper.Show(this, zone);
        else if (ReferenceEquals(helper.Owner, this)) helper.Hide();
    }

    internal void HelperDrag(string[] message)
    {
        if (_app.DropHelper is not { } helper) return;
        if (!_forwardTried)
        {
            _forwardTried = true;
            var handle = new WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero) _forward = DropRelay.Forward.For(handle);
        }
        if (_forward is not { } forward) return;
        const int copy = (int)DragDropEffects.Copy;
        switch (message)
        {
            case ["enter", var keys, var x, var y, .. var paths] when Read(keys, x, y, out int state, out long point) && paths.Length > 0:
                _helperDrag = new DataObject(DataFormats.FileDrop, paths);
                helper.Effect(forward.Enter(_helperDrag, state, point, copy));
                break;
            case ["over", var keys, var x, var y] when _helperDrag is not null && Read(keys, x, y, out int state, out long point):
                helper.Effect(forward.Over(state, point, copy));
                break;
            case ["leave"] when _helperDrag is not null:
                _helperDrag = null;
                forward.Leave();
                break;
            case ["drop", var keys, var x, var y, .. var paths] when Read(keys, x, y, out int state, out long point) && paths.Length > 0:
                _helperDrag = null;
                forward.Drop(new DataObject(DataFormats.FileDrop, paths), state, point, copy);
                break;
        }
    }

    private static bool Read(string keys, string x, string y, out int state, out long point)
    {
        point = 0;
        if (!int.TryParse(keys, out state) || !int.TryParse(x, out int left) || !int.TryParse(y, out int top)) return false;
        point = HelperLine.Point(left, top);
        return true;
    }
}
