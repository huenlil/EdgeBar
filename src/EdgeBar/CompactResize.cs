using System.Windows;
using System.Windows.Media.Animation;
using EdgeBar.Core;

namespace EdgeBar;

internal sealed class CompactResize(int duration, int rate)
{
    private readonly ParallelTimeline _timeline = new();
    private readonly List<(IAnimatable Target, DependencyProperty Property)> _targets = [];

    public static CompactResize For(int duration) => new(duration, RowFrames.Plan.ResizeFrames);

    public void Add(IAnimatable target, DependencyProperty property, AnimationTimeline animation)
    {
        if (rate <= 0)
        {
            IslandNotice.LimitFrames(animation);
            target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
            return;
        }
        _timeline.Children.Add(animation);
        _targets.Add((target, property));
    }

    public void Start()
    {
        if (_targets.Count == 0) return;
        var group = _timeline.CreateClock();
        var controller = group.Controller!;
        controller.Pause();
        for (int i = 0; i < _targets.Count; i++)
        {
            var (target, property) = _targets[i];
            target.ApplyAnimationClock(property, (AnimationClock)group.Children[i]);
        }
        double lead = Math.Min(1000d / rate, duration * .1);
        double start = Eased.Now;
        int pace = rate;
        controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(lead), TimeSeekOrigin.BeginTime);
        RowFrames.Start(this, now =>
        {
            double elapsed = Math.Clamp((now - start) * 1000 + lead, 0, duration);
            controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(elapsed), TimeSeekOrigin.BeginTime);
            return elapsed < duration;
        }, plan => plan.ResizeFrames > 0 ? plan.ResizeFrames : pace);
    }
}
