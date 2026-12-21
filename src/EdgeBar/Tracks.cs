using System.Windows;
using System.Windows.Media.Animation;
using Track = EdgeBar.Core.Notices.NoticeMotion.Track;

namespace EdgeBar;

internal static class Tracks
{
    public static T Timed<T>(T animation, double duration, Track track) where T : AnimationTimeline
    {
        animation.BeginTime = TimeSpan.FromMilliseconds(duration * track.Start);
        animation.Duration = TimeSpan.FromMilliseconds(duration * track.Length);
        return animation;
    }

    public static void Animate(IAnimatable target, DependencyProperty property, double value, double duration, Track track, IEasingFunction easing, Action? completed = null)
    {
        if (duration <= 0 || !double.IsFinite(value)) { SetImmediate(target, property, double.IsFinite(value) ? value : 0d); completed?.Invoke(); return; }
        var animation = Timed(new DoubleAnimation { To = value, EasingFunction = easing }, duration, track);
        if (completed is not null) animation.Completed += (_, _) => completed();
        RowLayer.Hold(duration * track.End);
        target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }

    public static void SetImmediate(IAnimatable target, DependencyProperty property, object value)
    {
        target.BeginAnimation(property, null);
        ((DependencyObject)target).SetValue(property, value);
    }
}
