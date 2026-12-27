namespace EdgeBar.Core;

public sealed class WheelSteps
{
    private readonly HorizontalSwipe _swipe = new();
    private DateTimeOffset _touchpadUntil = DateTimeOffset.MinValue;

    public int Feed(int delta, DateTimeOffset now)
    {
        int swiped = _swipe.Feed(delta, now);
        if (delta % HorizontalSwipe.Threshold != 0) _touchpadUntil = now + HorizontalSwipe.Quiet;
        return now < _touchpadUntil ? swiped : delta / HorizontalSwipe.Threshold;
    }
}
