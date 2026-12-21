using System.Runtime.InteropServices;

namespace EdgeBar.Native;

internal sealed class WindowDrags : IDisposable
{
    private const uint MoveSizeStart = 0x000A, MoveSizeEnd = 0x000B, OutOfContext = 0;
    private readonly WinEventProc _callback;
    private nint _hook;
    public bool Active { get; private set; }

    public WindowDrags()
    {
        _callback = (_, kind, _, _, _, _, _) => Active = kind == MoveSizeStart;
        _hook = SetWinEventHook(MoveSizeStart, MoveSizeEnd, 0, _callback, 0, 0, OutOfContext);
    }

    public void Dispose()
    {
        if (_hook == 0) return;
        UnhookWinEvent(_hook); _hook = 0; Active = false;
    }

    private delegate void WinEventProc(nint hook, uint kind, nint window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32")] private static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventProc callback, uint process, uint thread, uint flags);
    [DllImport("user32")] private static extern bool UnhookWinEvent(nint hook);
}
