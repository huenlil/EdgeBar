namespace EdgeBar.Core;

public sealed partial class EqualizerSignal
{
    private const int FlowWindow = 2048;
    public const double BarDelay = .075;
    private const double HistorySeconds = 2;
    private const double FlowSilenceDb = -6;
    private static readonly double[] Edges = [50, 150, 500, 1500, 4500, 14000];

    private static class FlowTables
    {
        public static readonly double[] Hann = Enumerable.Range(0, FlowWindow).Select(i => .5 - .5 * Math.Cos(2 * Math.PI * i / (FlowWindow - 1))).ToArray();
        public static readonly double[] Cos = Enumerable.Range(0, FlowWindow / 2).Select(k => Math.Cos(-2 * Math.PI * k / FlowWindow)).ToArray();
        public static readonly double[] Sin = Enumerable.Range(0, FlowWindow / 2).Select(k => Math.Sin(-2 * Math.PI * k / FlowWindow)).ToArray();
    }

    private readonly Queue<(double Time, double Db)>[] _flowRanges = Enumerable.Range(0, Edges.Length - 1).Select(_ => new Queue<(double, double)>()).ToArray();
    private readonly double[] _flowSmoothed = new double[Edges.Length - 1], _flowRises = new double[Edges.Length - 1];
    private readonly List<(double Time, double Value)> _history = [];
    private readonly List<double>[] _flowOrdered = Enumerable.Range(0, Edges.Length - 1).Select(_ => new List<double>(128)).ToArray();
    private double _head;

    public double Head { get { lock (_gate) return _head; } }

    private void AdvanceFlow(double now, double dt)
    {
        if (_running != (int)EqualizerMode.Flow) EnterFlow(now);
        bool active = !double.IsNaN(_lastInput) && now - _lastInput < IdleSeconds;
        double target = active ? FlowTarget(now, dt) : 0;
        lock (_gate)
        {
            if (target == 0 && _head < .0005 && _running == (int)EqualizerMode.Flow)
            {
                _head = 0;
                if (_history.Count == 0) return;
                if (now - _history[^1].Time > HistorySeconds) { _history.Clear(); return; }
                bool allZero = true;
                for (int i = 0; i < _history.Count; i++) if (_history[i].Value != 0) { allZero = false; break; }
                if (allZero) { _history.Clear(); return; }
            }
            _head += (target - _head) * (1 - Math.Exp(-dt / (target > _head ? Attack : Release)));
            if (_head < .0005 && target == 0) _head = 0;
            _history.Add((now, _head));
            int stale = 0;
            while (stale < _history.Count && now - _history[stale].Time > HistorySeconds) stale++;
            if (stale > 0) _history.RemoveRange(0, stale);
            _running = (int)EqualizerMode.Flow;
        }
    }

    private void EnterFlow(double now)
    {
        lock (_gate)
        {
            if (_running != (int)EqualizerMode.Spectrum) return;
            _history.Clear(); _head = 0;
            if (_publishedBars > 0 && now - _publishedAt <= StaleSeconds)
            {
                _head = _published[0];
                for (int i = _publishedBars - 1; i >= 1; i--) _history.Add((now - i * BarDelay, _published[i]));
            }
        }
        Array.Fill(_flowSmoothed, double.NaN); Array.Clear(_flowRises);
    }

    public double Sample(double at)
    {
        lock (_gate)
        {
            if (_history.Count == 0 || at < _history[0].Time) return 0;
            for (int i = _history.Count - 1; i >= 0; i--)
            {
                if (_history[i].Time > at) continue;
                if (i + 1 == _history.Count) return _history[i].Value;
                var (t0, v0) = _history[i]; var (t1, v1) = _history[i + 1];
                return t1 == t0 ? v0 : v0 + (v1 - v0) * (at - t0) / (t1 - t0);
            }
            return 0;
        }
    }

    private void FillFlow(Span<double> levels, double now)
    {
        if (Volatile.Read(ref _running) == (int)EqualizerMode.Spectrum)
        {
            lock (_gate)
            {
                if (_running == (int)EqualizerMode.Spectrum) { FillPublished(levels, now); return; }
            }
        }
        for (int i = 0; i < levels.Length; i++) levels[i] = Sample(now - i * BarDelay);
    }

    private double FlowTarget(double now, double dt)
    {
        int start = (_write + (WindowSize - FlowWindow)) % WindowSize;
        bool loud = false;
        for (int i = 0; i < FlowWindow; i++)
            if (Math.Abs(_samples[(start + i) % WindowSize]) >= QuietPeak) { loud = true; break; }
        if (!loud) return 0;
        EnsureFft(FlowWindow);
        var real = _real!; var imaginary = _imaginary!;
        for (int i = 0; i < FlowWindow; i++) { real[i] = _samples[(start + i) % WindowSize] * FlowTables.Hann[i]; imaginary[i] = 0; }
        Fft(real, imaginary, FlowWindow, FlowTables.Cos, FlowTables.Sin);
        double level = 0;
        for (int b = 0; b < Edges.Length - 1; b++)
        {
            int k0 = (int)(Edges[b] * FlowWindow / _rate), k1 = Math.Min(FlowWindow / 2, Math.Max(k0 + 1, (int)(Edges[b + 1] * FlowWindow / _rate)));
            double power = 0;
            for (int k = k0; k < k1; k++) power += real[k] * real[k] + imaginary[k] * imaginary[k];
            double db = Math.Max(FlowSilenceDb, 10 * Math.Log10(1e-12 + power));
            var range = _flowRanges[b]; var ordered = _flowOrdered[b];
            range.Enqueue((now, db)); Insert(ordered, db);
            while (now - range.Peek().Time > RangeSeconds) Remove(ordered, range.Dequeue().Db);
            double floor = Percentile(ordered, .25), ceiling = Math.Max(Percentile(ordered, .98), floor + 15);
            level += Math.Pow(Math.Clamp((db - floor) / (ceiling - floor), 0, 1), 1.5) / (Edges.Length - 1);
            if (double.IsNaN(_flowSmoothed[b])) _flowSmoothed[b] = db;
            _flowRises[b] = Math.Clamp((db - _flowSmoothed[b]) / 6, 0, 1);
            _flowSmoothed[b] += (db - _flowSmoothed[b]) * (1 - Math.Exp(-dt / RiseSmoothing));
        }
        double first = 0, second = 0;
        foreach (var rise in _flowRises) { if (rise > first) { second = first; first = rise; } else if (rise > second) second = rise; }
        return Math.Clamp(.05 + .45 * level + .45 * (first + second) / 2, 0, 1);
    }
}
