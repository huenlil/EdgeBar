namespace EdgeBar.Core;

public sealed partial class EqualizerSignal
{
    public const int WindowSize = 4096;
    private const double RangeSeconds = 3, RiseSmoothing = .08, Attack = .03, Release = .2, IdleSeconds = .15, StaleSeconds = .3;
    private const int None = -1;

    private readonly int _rate;
    private readonly float[] _samples = new float[WindowSize];
    private double[]? _real, _imaginary;
    private readonly object _gate = new();
    private int _write, _running = None;
    private int _mode, _requested;
    private double _last = double.NaN, _lastInput = double.NaN;

    public EqualizerSignal(int sampleRate)
    {
        _rate = sampleRate;
        Array.Fill(_flowSmoothed, double.NaN);
        Array.Fill(_smoothed, double.NaN);
    }

    public void Push(ReadOnlySpan<float> interleaved, int channels, double now)
    {
        for (int i = 0; i + channels <= interleaved.Length; i += channels)
        {
            float sum = 0;
            for (int c = 0; c < channels; c++) sum += interleaved[i + c];
            _samples[_write] = sum / channels; _write = (_write + 1) % WindowSize;
        }
        if (interleaved.Length > 0) _lastInput = now;
    }

    public void Advance(double now)
    {
        double dt = double.IsNaN(_last) ? 1d / 60 : Math.Clamp(now - _last, .001, .1);
        _last = now;
        if ((EqualizerMode)Volatile.Read(ref _mode) == EqualizerMode.Spectrum) AdvanceSpectrum(now, dt); else AdvanceFlow(now, dt);
    }

    public void Fill(Span<double> levels, double now, EqualizerMode mode = EqualizerMode.Flow)
    {
        Volatile.Write(ref _requested, Math.Min(levels.Length, MaxBars)); Volatile.Write(ref _mode, (int)mode);
        if (mode == EqualizerMode.Spectrum) FillSpectrum(levels, now); else FillFlow(levels, now);
    }

    public void Reset()
    {
        Array.Clear(_samples); _write = 0; _last = _lastInput = double.NaN;
        foreach (var range in _flowRanges) range.Clear();
        foreach (var ordered in _flowOrdered) ordered.Clear();
        Array.Fill(_flowSmoothed, double.NaN); Array.Clear(_flowRises);
        _frameOldest = _frameCount = 0;
        _bars = 0;
        Array.Fill(_smoothed, double.NaN); Array.Clear(_state);
        lock (_gate) { _running = None; _head = 0; _history.Clear(); _publishedBars = 0; _publishedAt = double.NaN; Array.Clear(_published); }
    }

    private void EnsureFft(int size)
    {
        if (_real is not null && _real.Length >= size) return;
        _real = new double[size]; _imaginary = new double[size];
    }

    private static void Fft(double[] re, double[] im, int n, double[] cos, double[] sin)
    {
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int length = 2; length <= n; length <<= 1)
        {
            int stride = n / length;
            for (int i = 0; i < n; i += length)
            {
                for (int j = 0; j < length / 2; j++)
                {
                    int a = i + j, b = a + length / 2;
                    double cr = cos[j * stride], ci = sin[j * stride];
                    double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr; im[b] = im[a] - ti; re[a] += tr; im[a] += ti;
                }
            }
        }
    }

    private static double Percentile(List<double> sorted, double p) => sorted[(int)Math.Clamp(p * (sorted.Count - 1), 0, sorted.Count - 1)];
    private static void Insert(List<double> sorted, double value)
    {
        int at = sorted.BinarySearch(value);
        sorted.Insert(at < 0 ? ~at : at, value);
    }
    private static void Remove(List<double> sorted, double value)
    {
        int at = sorted.BinarySearch(value);
        if (at >= 0) sorted.RemoveAt(at);
    }
}
