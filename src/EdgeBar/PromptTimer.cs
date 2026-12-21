using System.Windows.Threading;

namespace EdgeBar;

internal sealed class PromptTimer
{
    private readonly Dispatcher _dispatcher;
    private readonly Action _tick;
    private object? _timer;
    private TimeSpan _interval;
    private int _generation, _pending;

    public PromptTimer(Dispatcher dispatcher, Action tick) { _dispatcher = dispatcher; _tick = tick; }
    public bool IsEnabled { get; private set; }
    public TimeSpan Interval
    {
        get => _interval;
        set
        {
            if (_interval == value) return;
            _interval = value;
            if (IsEnabled && _timer is not null) PromptClock.Change(_timer, Period);
        }
    }
    private TimeSpan Period => _interval > TimeSpan.Zero ? _interval : TimeSpan.FromMilliseconds(1);

    public void Start()
    {
        Stop();
        int generation = _generation; IsEnabled = true;
        Action deliver = () =>
        {
            Volatile.Write(ref _pending, 0);
            if (generation == _generation && IsEnabled) _tick();
        };
        _timer = PromptClock.Add(Period, () =>
        {
            if (Interlocked.Exchange(ref _pending, 1) == 1) return;
            _dispatcher.BeginInvoke(DispatcherPriority.Normal, deliver);
        });
    }

    public void Stop()
    {
        _generation++; IsEnabled = false;
        if (_timer is not null) { PromptClock.Remove(_timer); _timer = null; }
    }
}

internal static class PromptClock
{
    private sealed class Entry { public long Due, Period; public Action Fire = null!; }
    private static readonly object Gate = new();
    private static readonly List<Entry> Entries = [];
    private static Thread? _thread;
    private static IntPtr _timer, _wake;

    public static object Add(TimeSpan period, Action fire)
    {
        long ticks = Ticks(period);
        var entry = new Entry { Period = ticks, Due = System.Diagnostics.Stopwatch.GetTimestamp() + ticks, Fire = fire };
        lock (Gate)
        {
            Entries.Add(entry);
            if (_thread is null)
            {
                _wake = CreateEvent(IntPtr.Zero, false, false, null);
                _timer = CreateWaitableTimerEx(IntPtr.Zero, null, 2 , 0x1F0003);
                if (_timer == IntPtr.Zero) _timer = CreateWaitableTimerEx(IntPtr.Zero, null, 0, 0x1F0003);
                _thread = new Thread(Run) { IsBackground = true, Name = "EdgeBar clock" };
                _thread.Start();
            }
        }
        SetEvent(_wake);
        return entry;
    }

    public static void Change(object timer, TimeSpan period)
    {
        if (timer is not Entry entry) return;
        long ticks = Ticks(period);
        lock (Gate) { entry.Period = ticks; entry.Due = System.Diagnostics.Stopwatch.GetTimestamp() + ticks; }
        SetEvent(_wake);
    }

    public static void Remove(object timer)
    {
        if (timer is not Entry entry) return;
        lock (Gate) Entries.Remove(entry);
    }

    private static long Ticks(TimeSpan period) => Math.Max(1, (long)(period.TotalSeconds * System.Diagnostics.Stopwatch.Frequency));

    private static unsafe void Run()
    {
        var due = new List<Entry>();
        IntPtr* handles = stackalloc IntPtr[2];
        handles[0] = _wake; handles[1] = _timer;
        while (true)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp(), next = long.MaxValue;
            due.Clear();
            lock (Gate)
            {
                foreach (var entry in Entries)
                {
                    if (entry.Due <= now)
                    {
                        due.Add(entry);
                        entry.Due += entry.Period;
                        if (entry.Due <= now) entry.Due = now + entry.Period;
                    }
                    if (entry.Due < next) next = entry.Due;
                }
            }
            foreach (var entry in due)
            {
                try { entry.Fire(); } catch { }
            }
            if (next == long.MaxValue) CancelWaitableTimer(_timer);
            else
            {
                long wait = (next - System.Diagnostics.Stopwatch.GetTimestamp()) * 10_000_000 / System.Diagnostics.Stopwatch.Frequency;
                long relative = -Math.Max(1, wait);
                SetWaitableTimer(_timer, ref relative, 0, IntPtr.Zero, IntPtr.Zero, false);
            }
            WaitForMultipleObjects(2, handles, false, 0xFFFFFFFF);
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern IntPtr CreateEvent(IntPtr attributes, bool manual, bool initial, string? name);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern IntPtr CreateWaitableTimerEx(IntPtr attributes, string? name, uint flags, uint access);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool SetWaitableTimer(IntPtr timer, ref long due, int period, IntPtr routine, IntPtr argument, bool resume);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool CancelWaitableTimer(IntPtr timer);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool SetEvent(IntPtr handle);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern unsafe uint WaitForMultipleObjects(uint count, IntPtr* handles, bool all, uint milliseconds);
}
