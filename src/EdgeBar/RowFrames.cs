using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

internal static class RowFrames
{
    public const int MaxRate = 60;
    public static MemoryPlan Plan { get; private set; } = MemoryPlan.Balanced;
    private sealed class Entry(Func<double, bool> step, Func<MemoryPlan, int> rate)
    {
        public Func<double, bool> Step = step; public Func<MemoryPlan, int> Rate = rate;
        public int Period = PeriodOf(rate(Plan));
    }
    private static readonly Dictionary<object, Entry> Steps = [];
    private static readonly List<object> Order = [];
    private static object[] _pass = [];
    private static bool _changed;
    private static PromptTimer? _timer;
    private static long _at;
    private static int _tick = 2;

    public static void Start(object owner, Func<double, bool> step, Func<MemoryPlan, int> rate)
    {
        if (Steps.TryGetValue(owner, out var entry)) { entry.Step = step; entry.Rate = rate; entry.Period = PeriodOf(rate(Plan)); }
        else { Steps[owner] = new Entry(step, rate); Order.Add(owner); _changed = true; }
        _timer ??= new PromptTimer(Dispatcher.CurrentDispatcher, Tick);
        Pace();
        if (!_timer.IsEnabled) _timer.Start();
    }

    public static void Stop(object owner)
    {
        if (!Steps.Remove(owner)) return;
        Order.Remove(owner); _changed = true;
        if (Order.Count == 0) _timer?.Stop(); else Pace();
    }

    public static void Use(MemoryPlan plan)
    {
        Plan = plan;
        foreach (var entry in Steps.Values) entry.Period = PeriodOf(entry.Rate(plan));
        Pace();
    }

    private static int PeriodOf(int rate) => Math.Clamp((int)Math.Round((double)MaxRate / Math.Max(1, rate)), 1, MaxRate);

    private static void Pace()
    {
        int tick = 0;
        foreach (var entry in Steps.Values) tick = Divisor(tick, entry.Period);
        if (tick == 0) return;
        _tick = tick;
        if (_timer is not null) _timer.Interval = TimeSpan.FromSeconds((double)tick / MaxRate);
    }
    private static int Divisor(int a, int b) { while (b != 0) (a, b) = (b, a % b); return a; }

    public static bool Ticking { get; private set; }

    private static void Tick()
    {
        long at = _at = (_at / _tick + 1) * _tick;
        double now = Eased.Now;
        if (_changed) { _pass = [.. Order]; _changed = false; }
        Ticking = true;
        try
        {
            foreach (var owner in _pass)
            {
                if (!Steps.TryGetValue(owner, out var entry)) continue;
                if (at % entry.Period != 0) continue;
                bool goes = entry.Step(now);
                if (!goes && Steps.TryGetValue(owner, out var still) && ReferenceEquals(still, entry)) Stop(owner);
            }
        }
        finally
        {
            Ticking = false;
            RowLayer.CommitAll();
        }
        if (Order.Count == 0) _timer?.Stop();
    }
}
