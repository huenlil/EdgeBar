namespace EdgeBar.Core;

public enum MusicGestureAction { None, NextTrack, PreviousTrack, NextPlayer, PreviousPlayer, PlayPause, VolumeUp, VolumeDown, PlayerVolumeUp, PlayerVolumeDown }
public enum GestureDirection { None, Left, Right, Up, Down }

public static class MusicGestures
{
    public static bool IsVolume(MusicGestureAction action) => IsSystemVolume(action) || IsPlayerVolume(action);
    public static bool IsSystemVolume(MusicGestureAction action) => action is MusicGestureAction.VolumeUp or MusicGestureAction.VolumeDown;
    public static bool IsPlayerVolume(MusicGestureAction action) => action is MusicGestureAction.PlayerVolumeUp or MusicGestureAction.PlayerVolumeDown;
    public const double PlayerVolumeStep = .1;
    public static double PlayerVolumeStepped(double level, MusicGestureAction action) =>
        Math.Clamp(Math.Round((level + (action == MusicGestureAction.PlayerVolumeUp ? PlayerVolumeStep : -PlayerVolumeStep)) * 100) / 100, 0, 1);
    public const double DragDistance = 36;
    public const double DragStart = 6;
    public const int VolumeSteps = 5;
    public const double VolumePerDip = .005;

    public static int VolumeSign(GestureDirection direction, MusicGestureAction action)
    {
        int towards = direction is GestureDirection.Right or GestureDirection.Down ? 1 : direction is GestureDirection.Left or GestureDirection.Up ? -1 : 0;
        return action switch
        {
            MusicGestureAction.VolumeUp or MusicGestureAction.PlayerVolumeUp => towards,
            MusicGestureAction.VolumeDown or MusicGestureAction.PlayerVolumeDown => -towards,
            _ => 0
        };
    }
    public static double VolumeLevel(double start, int sign, double moved) => Math.Clamp(start + sign * moved * VolumePerDip, 0, 1);

    public const double Straightness = .8;
    public const double AxisRatio = 1.5;
    public const double SideShare = .3, SideSlack = 20;

    public static GestureDirection Direction(IReadOnlyList<(double X, double Y)> path)
    {
        if (path.Count < 2) return GestureDirection.None;
        var (startX, startY) = path[0]; var (endX, endY) = path[^1];
        double dx = endX - startX, dy = endY - startY;
        bool across = Math.Abs(dx) >= Math.Abs(dy);
        double along = Math.Abs(across ? dx : dy), side = Math.Abs(across ? dy : dx);
        if (along < DragDistance || along < side * AxisRatio) return GestureDirection.None;
        double length = 0;
        for (int i = 1; i < path.Count; i++) length += Math.Sqrt(Math.Pow(path[i].X - path[i - 1].X, 2) + Math.Pow(path[i].Y - path[i - 1].Y, 2));
        if (Math.Sqrt(dx * dx + dy * dy) < length * Straightness) return GestureDirection.None;
        var sides = path.Select(p => across ? p.Y : p.X).ToList();
        if (sides.Max() - sides.Min() > Math.Max(SideSlack, along * SideShare)) return GestureDirection.None;
        return across ? dx < 0 ? GestureDirection.Left : GestureDirection.Right : dy < 0 ? GestureDirection.Up : GestureDirection.Down;
    }

    public static MusicGestureAction Drag(AppSettings settings, GestureDirection direction) => direction switch
    {
        GestureDirection.Left => settings.MusicDragLeft,
        GestureDirection.Right => settings.MusicDragRight,
        GestureDirection.Up => settings.MusicDragUp,
        GestureDirection.Down => settings.MusicDragDown,
        _ => MusicGestureAction.None
    };
    public static bool AnyDrag(AppSettings settings) =>
        new[] { settings.MusicDragLeft, settings.MusicDragRight, settings.MusicDragUp, settings.MusicDragDown }.Any(action => action != MusicGestureAction.None);

    public static GestureDirection Fingers(int step, bool reversed) => step == 0 ? GestureDirection.None
        : (step > 0) == reversed ? GestureDirection.Right : GestureDirection.Left;

    public static MusicGestureAction Swipe(AppSettings settings, GestureDirection fingers) => fingers switch
    {
        GestureDirection.Left => settings.MusicSwipeLeft,
        GestureDirection.Right => settings.MusicSwipeRight,
        _ => MusicGestureAction.None
    };
}
