namespace EdgeBar.Core;

public sealed partial class EqualizerSignal
{
    private const int SpectrumWindow = WindowSize;
    public const int Bands = 60;
    public const int MaxBars = Bands;
    public const int DefaultBars = 5;
    public const double LowHz = 40, HighHz = 16000;
    private const double SpectrumSilenceDb = -11;
    private const double QuietPeak = 4e-5;
    private const double AbsoluteRange = 60;
    private const int HistoryCapacity = 200;

    private static class SpectrumTables
    {
        public static readonly double[] Hann = Enumerable.Range(0, SpectrumWindow).Select(i => .5 - .5 * Math.Cos(2 * Math.PI * i / (SpectrumWindow - 1))).ToArray();
        public static readonly double[] Cos = Enumerable.Range(0, SpectrumWindow / 2).Select(k => Math.Cos(-2 * Math.PI * k / SpectrumWindow)).ToArray();
        public static readonly double[] Sin = Enumerable.Range(0, SpectrumWindow / 2).Select(k => Math.Sin(-2 * Math.PI * k / SpectrumWindow)).ToArray();
    }

    private readonly int[] _first = new int[Bands], _start = new int[Bands + 1];
    private float[]? _weights;
    private readonly float[] _power = new float[Bands];
    private readonly float[][] _frames = new float[HistoryCapacity][];
    private readonly double[] _frameTime = new double[HistoryCapacity], _frameStep = new double[HistoryCapacity];
    private int _frameOldest, _frameCount;
    private readonly List<double>?[] _ordered = new List<double>?[MaxBars];
    private readonly Queue<(double Time, double Db)>?[] _ranges = new Queue<(double, double)>?[MaxBars];
    private readonly double[] _db = new double[MaxBars], _smoothed = new double[MaxBars], _state = new double[MaxBars];
    private readonly double[] _published = new double[MaxBars];
    private int _bars, _publishedBars;
    private double _publishedAt = double.NaN;

    private double SpectrumRate => Math.Max(8000, _rate);

    public static double TopHz(int sampleRate) => Math.Min(HighHz, Math.Max(sampleRate, 8000) * .45);

    private static double Edge(double top, int index, int count) => LowHz * Math.Pow(top / LowHz, index / (double)count);

    public static (double Low, double High) BarRange(int bars, int index, int sampleRate)
    {
        bars = Math.Clamp(bars, 1, MaxBars); index = Math.Clamp(index, 0, bars - 1);
        double top = TopHz(sampleRate);
        return (Edge(top, index, bars), Edge(top, index + 1, bars));
    }

    private void EnsureBands()
    {
        if (_weights is not null) return;
        double top = TopHz(_rate), delta = SpectrumRate / SpectrumWindow;
        var weights = new List<float>();
        for (int band = 0; band < Bands; band++)
        {
            double low = Edge(top, band, Bands) / delta, high = Edge(top, band + 1, Bands) / delta;
            int first = Math.Max(1, (int)Math.Floor(low + .5)), last = Math.Min(SpectrumWindow / 2 - 1, (int)Math.Floor(high + .5));
            _first[band] = first; _start[band] = weights.Count;
            for (int k = first; k <= last; k++) weights.Add((float)Math.Max(0, Math.Min(high, k + .5) - Math.Max(low, k - .5)));
        }
        _start[Bands] = weights.Count; _weights = [.. weights];
    }

    private void AdvanceSpectrum(double now, double dt)
    {
        EnsureBands();
        int requested = Volatile.Read(ref _requested), bars = requested <= 0 ? DefaultBars : Math.Min(requested, MaxBars);
        bool entering = _running != (int)EqualizerMode.Spectrum, fromFlow = _running == (int)EqualizerMode.Flow;
        if (entering) _bars = 0;
        if (bars != _bars) Rebuild(bars, now);
        if (fromFlow) for (int i = 0; i < _bars; i++) _state[i] = Sample(now - i * BarDelay);
        bool heard = !double.IsNaN(_lastInput) && now - _lastInput < IdleSeconds && Analyse(now, dt);
        if (!heard)
        {
            bool any = false;
            for (int i = 0; i < _bars; i++) if (_state[i] > 0) { any = true; break; }
            if (any) Fall(dt);
            else if (!entering && _publishedBars == _bars)
            {
                lock (_gate) { _publishedAt = now; }
                return;
            }
        }
        lock (_gate)
        {
            Array.Copy(_state, _published, _bars); _publishedBars = _bars; _publishedAt = now; _running = (int)EqualizerMode.Spectrum;
        }
    }

    private void FillSpectrum(Span<double> levels, double now)
    {
        lock (_gate)
        {
            if (_running == (int)EqualizerMode.Flow)
            {
                levels.Clear();
                for (int i = 0, count = Math.Min(levels.Length, MaxBars); i < count; i++) levels[i] = Sample(now - i * BarDelay);
                return;
            }
            FillPublished(levels, now);
        }
    }

    private void FillPublished(Span<double> levels, double now)
    {
        int count = Math.Min(levels.Length, MaxBars);
        levels.Clear();
        if (count == 0 || _publishedBars == 0 || double.IsNaN(_publishedAt) || now - _publishedAt > StaleSeconds) return;
        if (_publishedBars == count) _published.AsSpan(0, count).CopyTo(levels);
        else Resample(_published.AsSpan(0, _publishedBars), levels[..count]);
    }

    public static void Resample(ReadOnlySpan<double> from, Span<double> to)
    {
        if (from.Length == 0) { to.Clear(); return; }
        for (int i = 0; i < to.Length; i++)
        {
            double at = Math.Clamp((i + .5) * from.Length / to.Length - .5, 0, from.Length - 1);
            int low = (int)at, high = Math.Min(from.Length - 1, low + 1);
            to[i] = from[low] + (from[high] - from[low]) * (at - low);
        }
    }

    private void Rebuild(int bars, double now)
    {
        _bars = bars;
        for (int i = 0; i < bars; i++)
        {
            (_ordered[i] ??= new List<double>(128)).Clear(); (_ranges[i] ??= new Queue<(double, double)>()).Clear();
            _smoothed[i] = double.NaN; _state[i] = 0;
        }
        for (int n = 0; n < _frameCount; n++)
        {
            int slot = (_frameOldest + n) % HistoryCapacity;
            if (now - _frameTime[slot] > RangeSeconds) continue;
            Step(_frames[slot], _frameTime[slot], _frameStep[slot]);
        }
        if (_frameCount == 0 || now - _frameTime[(_frameOldest + _frameCount - 1) % HistoryCapacity] >= IdleSeconds) Array.Clear(_state, 0, bars);
    }

    private bool Analyse(double now, double dt)
    {
        int tail = WindowSize - _write;
        bool loud = false;
        for (int i = 0; i < WindowSize; i++) if (Math.Abs(_samples[i]) >= QuietPeak) { loud = true; break; }
        if (!loud) return false;
        EnsureFft(SpectrumWindow);
        var real = _real!; var imaginary = _imaginary!; var hann = SpectrumTables.Hann; var weights = _weights!;
        for (int i = 0; i < tail; i++) { real[i] = _samples[_write + i] * hann[i]; imaginary[i] = 0; }
        for (int i = tail; i < WindowSize; i++) { real[i] = _samples[i - tail] * hann[i]; imaginary[i] = 0; }
        Fft(real, imaginary, SpectrumWindow, SpectrumTables.Cos, SpectrumTables.Sin);
        for (int band = 0; band < Bands; band++)
        {
            double power = 0;
            int weight = _start[band], bin = _first[band];
            for (int end = _start[band + 1]; weight < end; weight++, bin++) power += weights[weight] * (real[bin] * real[bin] + imaginary[bin] * imaginary[bin]);
            _power[band] = (float)power;
        }
        while (_frameCount > 0 && (now - _frameTime[_frameOldest] > RangeSeconds || _frameCount == HistoryCapacity)) { _frameOldest = (_frameOldest + 1) % HistoryCapacity; _frameCount--; }
        int slot = (_frameOldest + _frameCount) % HistoryCapacity;
        _frames[slot] ??= new float[Bands];
        _power.CopyTo(_frames[slot], 0); _frameTime[slot] = now; _frameStep[slot] = dt; _frameCount++;
        Step(_frames[slot], now, dt);
        return true;
    }

    private void Step(float[] power, double now, double dt)
    {
        int bars = _bars;
        double share = Bands / (double)bars, loudest = double.MinValue;
        for (int i = 0; i < bars; i++)
        {
            double start = i * share, end = start + share, sum = 0;
            for (int band = (int)start; band < Bands && band < end; band++) sum += power[band] * (Math.Min(end, band + 1) - Math.Max(start, band));
            _db[i] = Math.Max(SpectrumSilenceDb, 10 * Math.Log10(1e-12 + sum / share));
            loudest = Math.Max(loudest, _db[i]);
        }
        for (int i = 0; i < bars; i++)
        {
            double db = _db[i];
            var range = _ranges[i]!; var ordered = _ordered[i]!;
            range.Enqueue((now, db)); Insert(ordered, db);
            while (now - range.Peek().Time > RangeSeconds) Remove(ordered, range.Dequeue().Db);
            double floor = Percentile(ordered, .25), ceiling = Math.Max(Percentile(ordered, .98), floor + 15);
            double relative = Math.Pow(Math.Clamp((db - floor) / (ceiling - floor), 0, 1), 1.5);
            double absolute = Math.Clamp((db - (loudest - AbsoluteRange)) / AbsoluteRange, 0, 1);
            double level = Math.Max(relative, .9 * absolute * absolute);
            if (double.IsNaN(_smoothed[i])) _smoothed[i] = db;
            double rise = Math.Clamp((db - _smoothed[i]) / 6, 0, 1);
            _smoothed[i] += (db - _smoothed[i]) * (1 - Math.Exp(-dt / RiseSmoothing));
            double target = db <= SpectrumSilenceDb ? 0 : Math.Clamp(.05 + .6 * level + .35 * rise, 0, 1);
            _state[i] += (target - _state[i]) * (1 - Math.Exp(-dt / (target > _state[i] ? Attack : Release)));
            if (_state[i] < .002 && target == 0) _state[i] = 0;
        }
    }

    private void Fall(double dt)
    {
        double keep = Math.Exp(-dt / Release);
        for (int i = 0; i < _bars; i++) { _state[i] = _state[i] < .002 ? 0 : _state[i] * keep; _smoothed[i] = double.NaN; }
    }
}
