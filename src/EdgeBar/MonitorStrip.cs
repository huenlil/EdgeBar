using System.Windows;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

internal sealed class MonitorStrip : RasterTextElement
{
    private PanelLook Look => PanelLook.Of(this);
    private readonly StripPresence _presence;
    private readonly CompactMonitorItems _shown, _values;
    private readonly IReadOnlyList<CompactMonitorItems> _order;
    private readonly bool _centered;
    private readonly StripColors _colors;
    private readonly double _scale, _font, _small, _dial, _gap, _row, _dpi;
    private readonly Func<CompactMonitorItems, double> _width;
    private MonitorSnapshot? _snapshot;
    private readonly PowerStyle _powerStyle;
    private readonly CompactMonitorItems[] _orderOnce;
    private readonly Func<CompactMonitorItems, double> _presenceNow, _ringFigure;
    private readonly List<(CompactMonitorItems Item, double X, double Width, double Presence)> _arranged = [];
    private double _now;
    private readonly CompactMonitorItems _usage, _heat, _vram, _inline;
    private sealed record DriveGroup(string[] Letters, bool Rates, int Spaces, bool Busy, bool Heat, double FiguresWidth, bool Highest = false);
    private readonly DriveGroup[] _driveGroups;
    private readonly DriveGauge _gauge;
    private readonly bool _framesIcon;
    private readonly CompactMonitorItems _combinedRateHost, _combinedTotalHost;
    private readonly bool _free;

    public MonitorStrip(IReadOnlyList<CompactReading> readings, StripColors colors, double scale, bool centered, StripPresence presence, double dpi,
        CompactMonitorItems unavailable = CompactMonitorItems.None, StripAdmission? admission = null,
        CoreDisplay coreDisplay = CoreDisplay.Auto, bool free = false, int matrixColumns = 0, int coreCount = 0, bool combineRates = false, bool combineTotals = false)
    {
        _coreDisplay = coreDisplay; _free = free; _matrixColumns = matrixColumns;
        _reservedCores = coreCount > 0 ? coreCount : Environment.ProcessorCount;
        Unloaded += (_, _) =>
        {
            StopEasing();
            if (_steadyVisuals is not null)
                for (int i = 0; i < _steadyVisuals.Length; i++) { _steadyVisuals[i].RenderOpen().Close(); CompactRaster.Release(_steadyVisuals[i]); }
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) StopEasing(); };
        _presence = presence; _dpi = dpi; _colors = colors; _centered = centered; _powerStyle = PowerStyle.For(colors.Palette);
        _order = [.. readings.Select(reading => reading.Item)];
        _orderOnce = [.. _order.Distinct()];
        _steadyVisuals = new DrawingVisual[_orderOnce.Length];
        _steadySig = new string?[_orderOnce.Length];
        AddVisualChild(_faces);
        for (int i = 0; i < _steadyVisuals.Length; i++) { _steadyVisuals[i] = new DrawingVisual(); _faces.Children.Add(_steadyVisuals[i]); }
        AddVisualChild(_moveCores); AddVisualChild(_moveCpu); AddVisualChild(_moveMem); AddVisualChild(_moveGpu);
        _presenceNow = item => _presence.At(item, _now); _ringFigure = RingFigure;
        bool shows(CompactMonitorItems item, string part) => admission?.Shows(item, part) ?? true;
        _usage = CompactMonitorItems.Memory;
        foreach (var reading in readings)
        {
            if (reading.Item is not (CompactMonitorItems.Cpu or CompactMonitorItems.Gpu)) continue;
            if (CompactFigures.Shows(reading, CompactFigures.Usage)) _usage |= reading.Item;
            if (CompactFigures.Shows(reading, CompactFigures.Temperature) && shows(reading.Item, StripAdmission.Heat)) _heat |= reading.Item;
            if (reading.Item == CompactMonitorItems.Gpu && CompactFigures.Shows(reading, CompactFigures.Vram) && shows(reading.Item, StripAdmission.VideoMemory)) _vram |= reading.Item;
            if (reading.FiguresInLine || reading.Item == CompactMonitorItems.Gpu && CompactFigures.Shows(reading, CompactFigures.Vram)) _inline |= reading.Item;
        }
        _scale = CompactMusicLayout.SafeScale(scale);
        _font = Math.Max(1, CompactMusicLayout.Half(11.5 * _scale));
        _small = Math.Max(1, CompactMusicLayout.Half(8.5 * _scale));
        _dial = Math.Max(4, CompactMusicLayout.Whole(16 * _scale));
        var drives = readings.FirstOrDefault(reading => reading.Item == CompactMonitorItems.Storage) ?? new CompactReading { Item = CompactMonitorItems.Storage };
        _gauge = drives.Gauge ?? DriveGauge.Space;
        bool driveRates = drives.ShowValue && CompactFigures.Shows(drives, CompactFigures.Speed), driveSpaces = drives.ShowValue && CompactFigures.Shows(drives, CompactFigures.Space),
            driveBusy = drives.ShowValue && CompactFigures.Shows(drives, CompactFigures.Activity), driveHeat = drives.ShowValue && CompactFigures.Shows(drives, CompactFigures.Temperature);
        if (drives.FiguresInLine) _inline |= CompactMonitorItems.Storage;
        var groups = (admission?.LetterGroups(drives) ?? CompactSources.Of(drives).Select(letter => new[] { letter })).ToList();
        DriveGroup Group(string[] letters, bool highest)
        {
            bool activity = letters.Any(letter => shows(CompactMonitorItems.Storage, letter + StripAdmission.Rates));
            bool rates = driveRates && activity, busy = driveBusy && activity;
            bool heat = driveHeat && letters.Any(letter => shows(CompactMonitorItems.Storage, letter + StripAdmission.Heat));
            int spaces = !driveSpaces ? 0 : highest ? 1 : letters.Length;
            return new DriveGroup(letters, rates, spaces, busy, heat, ComputeDriveFiguresWidth(rates, spaces + (busy ? 1 : 0), heat), highest);
        }
        _driveGroups = drives.OnlyHighest && groups.Sum(group => group.Length) > 1
            ? [Group([.. groups.SelectMany(group => group)], true)]
            : [.. groups.Select(letters => Group(letters, false))];
        if (_driveGroups.Length == 0) unavailable |= CompactMonitorItems.Storage;
        var frames = readings.FirstOrDefault(reading => reading.Item == CompactMonitorItems.Frames) ?? new CompactReading { Item = CompactMonitorItems.Frames };
        _framesIcon = CompactFrames.Shows(frames, CompactFrames.Icon);
        var rawShown = CompactMonitor.Shown(readings) & ~unavailable;
        (_combinedRateHost, var absorbedRate) = CompactMonitor.CombinedRates(_orderOnce, rawShown, combineRates);
        (_combinedTotalHost, var absorbedTotal) = CompactMonitor.CombinedTotals(_orderOnce, rawShown, combineTotals);
        _shown = rawShown & ~(absorbedRate | absorbedTotal);
        _values = CompactMonitor.Values(readings) & (_usage | _heat | _vram);
        _gap = CompactMusicLayout.Whole((CompactMonitor.RingsOnly(_shown, _values) ? 7 : 6) * _scale);
        _row = Math.Max(1, CompactMusicLayout.Whole(24 * _scale));
        Height = _row;
        IsHitTestVisible = false;
        ClipToBounds = true;
        double text(string sample) => MonitorDraw.Text(sample, _font, Look.Primary, 1).WidthIncludingTrailingWhitespace;
        double smallText(string sample) => MonitorDraw.Text(sample, _small, Look.Primary, 1).WidthIncludingTrailingWhitespace;
        double stackedRate = RateSlot(false) + RateWidth(_small);
        double stackedTotal = RateSlot(false) + Math.Ceiling(new[] { "999M", "999G", "99.9M", "99.9G", "999B" }.Max(smallText));
        var widths = CompactMonitor.Widths(_values, _dial, _ringFigure, _dial, ColumnsWidth(_reservedCores),
            Math.Round(9 * _scale) + Math.Round(3 * _scale) + Math.Ceiling(Math.Max(text("99.9M"), text("99.9G"))), DrivesWidth(),
            Math.Round(9 * _scale) + Math.Round(3 * _scale) + FigureWidth("999W"), BatteryWidth + Math.Round(3 * _scale) + FigureWidth(WidestPercent),
            FramesSlot + Math.Round(3 * _scale) + FigureWidth(WidestFrames) + Math.Round(2 * _scale) + SmallWidth(FramesUnit),
            Math.Round(9 * _scale) + Math.Round(3 * _scale) + Math.Ceiling(new[] { "999M", "999G", "99.9M", "99.9G", "999B" }.Max(text)));
        _width = (_combinedRateHost, _combinedTotalHost) == (CompactMonitorItems.None, CompactMonitorItems.None)
            ? widths
            : item => item == _combinedRateHost ? stackedRate : item == _combinedTotalHost ? stackedTotal : widths(item);
    }

    private const string WidestDegrees = "125°C", WidestPercent = "100%";
    private const string WidestFrames = "999", FramesUnit = "FPS";
    private double FramesSlot => _framesIcon ? Math.Round(14 * _scale) : Glyph;
    private double Glyph => Math.Round(11 * _scale);
    private double Column(CompactMonitorItems item, bool usage, bool heat, bool vram = false)
    {
        int count = (usage ? 1 : 0) + (heat ? 1 : 0) + (vram ? 1 : 0);
        if (count == 0) return 0;
        if (count == 1) return FigureWidth(heat ? WidestDegrees : WidestPercent);
        if (vram || (_inline & item) != 0)
            return (usage ? FigureWidth(WidestPercent) : 0) + (vram ? FigureWidth(WidestPercent) : 0) + (heat ? FigureWidth(WidestDegrees) : 0) + (count - 1) * InlineGap;
        return Math.Max(SmallWidth(WidestPercent), SmallWidth(WidestDegrees));
    }
    private double InlineGap => Math.Round(3 * _scale);
    private double RingFigure(CompactMonitorItems item) => Math.Round(4 * _scale) + Column(item, (_usage & item) != 0, (_heat & item) != 0, (_vram & item) != 0);

    private double BoxStroke => Math.Max(1.2, CompactMusicLayout.Half(2 * _scale));
    private double BoxLetter => Math.Max(1, 7 * _scale);
    private double BoxWidth(string letter) => MonitorDraw.DriveBoxWidth(CompactSources.Tag(letter), _dial, BoxStroke, BoxLetter, 1);
    private double BoxGap => Math.Round(3 * _scale);
    private double GroupGap => Math.Round(10 * _scale);
    private double FiguresGap => Math.Round(4 * _scale);
    private double DrivesWidth()
    {
        double width = 0;
        for (int i = 0; i < _driveGroups.Length; i++) width += (i > 0 ? GroupGap : 0) + GroupWidth(_driveGroups[i]);
        return width;
    }
    private double GroupWidth(DriveGroup group)
    {
        double width = 0;
        if (group.Highest) width = group.Letters.Max(BoxWidth);
        else for (int i = 0; i < group.Letters.Length; i++) width += (i > 0 ? BoxGap : 0) + BoxWidth(group.Letters[i]);
        double figures = group.FiguresWidth;
        return width + (figures > 0 ? FiguresGap + figures : 0);
    }

    private bool DrivesInLine => (_inline & CompactMonitorItems.Storage) != 0;
    private double RateWidth(double size) => Math.Ceiling(Math.Max(MonitorDraw.Text("99.9M", size, Look.Primary, 1).WidthIncludingTrailingWhitespace, MonitorDraw.Text("99.9G", size, Look.Primary, 1).WidthIncludingTrailingWhitespace));
    private double RateSlot(bool inLine) => Math.Round((inLine ? 11 : 9) * _scale);
    private double ComputeDriveFiguresWidth(bool rates, int shares, bool heat)
    {
        bool inLine = DrivesInLine;
        double sum = 0;
        int count = 0, figures = shares + (heat ? 1 : 0);
        string Widest(int k) => k < shares ? WidestPercent : WidestDegrees;
        if (rates) { sum += inLine ? 2 * (RateSlot(true) + RateWidth(_font)) + InlineGap : RateSlot(false) + RateWidth(_small); count++; }
        if (inLine) for (int k = 0; k < figures; k++) { sum += FigureWidth(Widest(k)); count++; }
        else for (int k = 0; k < figures; k += 2) { sum += k + 1 < figures ? Math.Max(SmallWidth(Widest(k)), SmallWidth(Widest(k + 1))) : FigureWidth(Widest(k)); count++; }
        return count == 0 ? 0 : sum + (count - 1) * InlineGap;
    }

    private readonly CoreDisplay _coreDisplay;
    private readonly int _matrixColumns, _reservedCores;
    private double ColumnsWidth(int cores) => CompactMonitor.CoreWidth(_coreDisplay, cores, _scale, _dpi, _matrixColumns);

    private CompactMonitorItems Shown => _shown;
    public double PreferredWidth => DevicePixels.Up(CompactMonitor.Width(Shown, _width, _gap), _dpi);

    private struct Smooth
    {
        private Eased _value;
        private bool _has;
        public bool Set(double? target, bool motion, double now)
        {
            if (target is not { } value) { _has = false; return false; }
            bool moving = _value.Set(value, motion && _has, now);
            _has = true;
            return moving;
        }
        public readonly double? At(double now) => _has ? _value.At(now) : null;
        public readonly bool Moving(double now) => _has && _value.Moving(now);
    }
    private Smooth[] _cores = [];
    private bool _easingOn;
    private static readonly Func<MemoryPlan, int> EaseRate = static plan => Math.Max((int)CompactSmoothing.Ten, (int)plan.Smoothing);
    private void StartEasing()
    {
        if (_easingOn || !IsVisible) return;
        _easingOn = true;
        RowFrames.Start(this, EaseFrame, EaseRate);
    }
    private void StopEasing()
    {
        if (!_easingOn) return;
        _easingOn = false;
        RowFrames.Stop(this);
    }
    private bool EaseFrame(double now)
    {
        if (!_easingOn || !IsVisible) { _easingOn = false; return false; }
        if (_layered) DrawMoving(now); else InvalidateVisual();
        if (!ValuesMoving(now)) { _easingOn = false; return false; }
        return true;
    }
    private Smooth _cpu, _memory, _gpu;

    private enum Layer { All, Steady, Moving }
    private readonly DrawingVisual[] _steadyVisuals;
    private readonly ContainerVisual _faces = new();
    internal void CacheScrollingFaces(bool scrolling)
    {
        if (!scrolling) { _faces.CacheMode = null; return; }
        if (_faces.CacheMode is null)
            _faces.CacheMode = new BitmapCache { RenderAtScale = _dpi / MainWindow.SystemScale };
    }
    private readonly string?[] _steadySig;
    private readonly DrawingVisual _moveCores = new(), _moveCpu = new(), _moveMem = new(), _moveGpu = new();
    private bool _layered, _anyChildDrawn;
    private double _start;
    protected override int VisualChildrenCount => 5;
    protected override Visual GetVisualChild(int index)
    {
        return index switch
        {
            0 => _faces,
            1 => _moveCores,
            2 => _moveCpu,
            3 => _moveMem,
            4 => _moveGpu,
            _ => throw new ArgumentOutOfRangeException(nameof(index)),
        };
    }

    public double Gap => _gap;
    public List<double> ItemWidths()
    {
        var widths = new List<double>();
        var previous = CompactMonitorItems.None;
        foreach (var item in _orderOnce)
        {
            if ((Shown & item) == 0 || !CompactMonitor.Order.Contains(item)) continue;
            double width = Math.Max(0, _width(item));
            if (item == CompactMonitorItems.Upload && previous == CompactMonitorItems.Download
                || item == CompactMonitorItems.UploadTotal && previous == CompactMonitorItems.DownloadTotal) widths[^1] += _gap + width;
            else widths.Add(width);
            previous = item;
        }
        return widths;
    }

    public void Update(MonitorSnapshot? snapshot, bool motion)
    {
        _snapshot = snapshot;
        var s = snapshot;
        double now = Eased.Now;
        bool moving = false;
        var cpu = s?.Cpu.OrDefault;
        if ((Shown & CompactMonitorItems.Columns) != 0)
        {
            int count = cpu?.Cores.Count ?? 0;
            if (count != _cores.Length) _cores = new Smooth[count];
            for (int i = 0; i < count; i++) moving |= _cores[i].Set(cpu!.Cores[i].Usage, motion, now);
        }
        if ((Shown & CompactMonitorItems.Cpu) != 0) moving |= _cpu.Set(cpu?.Usage, motion, now);
        if ((Shown & CompactMonitorItems.Memory) != 0) moving |= _memory.Set(s?.Memory.OrDefault?.Shown(_free), motion, now);
        if ((Shown & CompactMonitorItems.Gpu) != 0) moving |= _gpu.Set(s?.Gpu.OrDefault is { NoReadings: false } gpu ? gpu.Usage : null, motion, now);
        if (moving) StartEasing(); else StopEasing();
        if (_layered && ActualWidth > 0 && _arranged.Count > 0 && _lastLayeredLookGen == Look.Generation && _lastLayeredFontVer == Fonts.Version)
        {
            UpdateLayeredSteady(now);
            DrawMoving(now);
        }
        else InvalidateVisual();
    }
    private bool ValuesMoving(double now)
    {
        for (int i = 0; i < _cores.Length; i++) if (_cores[i].Moving(now)) return true;
        return _cpu.Moving(now) || _memory.Moving(now) || _gpu.Moving(now);
    }

    private Visual? _activeVisual;
    private double Words(DrawingContext drawing, string text, double size, string color, double x, double middle)
        => CompactText.Draw(drawing, _activeVisual ?? this, text, Fonts.Face(UiFontRole.Panel), size, UI.Brush(color), x, middle, _dpi);
    private double Upper(double center) => center - 2.25 * _scale - CompactLine.DigitHeight * _small / 2;
    private double Lower(double center) => center + 2.25 * _scale + CompactLine.DigitHeight * _small / 2;
    private double Pixel(double value) => CompactLine.Snap(value, _dpi);
    private double Even(double size) { double dpi = _dpi > 0 ? _dpi : 1; return Math.Max(2, 2 * Math.Round(size * dpi / 2, MidpointRounding.AwayFromZero)) / dpi; }

    private double FigureWidth(string figure) => Math.Ceiling(MonitorDraw.Text(figure, _font, Look.Primary, 1).WidthIncludingTrailingWhitespace);
    private double SmallWidth(string figure) => Math.Ceiling(MonitorDraw.Text(figure, _small, Look.Primary, 1).WidthIncludingTrailingWhitespace);

    private static readonly string[] Percents = [.. Enumerable.Range(0, 101).Select(percent => MonitorFormat.Percent(percent / 100d) + "%")];
    private static string GaugeFigure(double? share) => share is { } v ? Percents[MonitorFormat.WholePercent(v)] : "—";
    private static string RateFigure(double? rate)
    {
        var q = rate is { } r ? MonitorFormat.CompactRate(r) : new MonitorFormat.Quantity("—", "");
        return q.Number + q.Unit;
    }
    private static string TotalFigure(double? bytes)
    {
        if (bytes is not { } value) return "\u2014";
        var q = MonitorFormat.CompactTotal(value);
        return q.Number + q.Unit;
    }
    private static readonly string[] Degrees = [.. Enumerable.Range(0, (int)Temperatures.Highest + 1).Select(degrees => Temperatures.Format(degrees) + "°C")];
    private static string TemperatureFigure(double? celsius) => celsius is { } c ? Degrees[(int)Math.Clamp(Math.Round(c, MidpointRounding.AwayFromZero), 0, Temperatures.Highest)] : "—";

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_presence.Set(Shown, CompactMonitor.Fit(Shown, _width, _gap, finalSize.Width), Motion.Enabled) | _presence.Moving(Eased.Now)) Motion.Start(this, Step);
        return finalSize;
    }
    private bool Step(double now) { InvalidateVisual(); return _presence.Moving(now); }

    private double _lastLayeredWidth = -1, _lastLayeredStart = double.NaN;
    private int _lastLayeredLookGen = -1, _lastLayeredFontVer = -1, _lastLayeredCount = -1;

    protected override void OnRender(DrawingContext drawing)
    {
        double w = ActualWidth, now = Eased.Now;
        _now = now;
        double total = CompactMonitor.Arrange(_orderOnce, Shown, _width, _gap, _presenceNow, _arranged);
        _start = _centered ? (w - total) / 2 : w - total;
        _layered = total > 0 && Settled();
        if (_layered)
        {
            int lookGen = Look.Generation, fontVer = Fonts.Version;
            if (_lastLayeredWidth != w || _lastLayeredStart != _start || _lastLayeredLookGen != lookGen || _lastLayeredFontVer != fontVer || _lastLayeredCount != _arranged.Count)
            {
                if (_anyChildDrawn && _lastLayeredCount != _arranged.Count)
                    for (int i = 0; i < _steadyVisuals.Length; i++) _steadyVisuals[i].RenderOpen().Close();
                _lastLayeredWidth = w; _lastLayeredStart = _start; _lastLayeredLookGen = lookGen; _lastLayeredFontVer = fontVer; _lastLayeredCount = _arranged.Count;
                Array.Fill(_steadySig, null);
                _movingValid = false;
            }
            UpdateLayeredSteady(now);
            DrawMoving(now);
            return;
        }
        if (_anyChildDrawn)
        {
            for (int i = 0; i < _steadyVisuals.Length; i++) { _steadyVisuals[i].RenderOpen().Close(); _steadySig[i] = null; }
            _moveCores.RenderOpen().Close(); _moveCpu.RenderOpen().Close(); _moveMem.RenderOpen().Close(); _moveGpu.RenderOpen().Close();
            _anyChildDrawn = false;
            _movingValid = false;
        }
        if (total > 0) Draw(drawing, Layer.All, now);
    }
    private bool Settled()
    {
        foreach (var reading in _arranged) if (reading.Presence < .999) return false;
        return true;
    }

    private bool _movingValid;
    private int _lastCpuStep = -1, _lastMemStep = -1, _lastGpuStep = -1;
    private string? _lastCpuColor, _lastMemColor, _lastGpuColor;
    private int[] _lastCoreSteps = [];
    private static int DialStep(double? share) => share is { } value && value > .002
        ? (value >= 1 ? 360 : Math.Clamp((int)Math.Round(Math.Clamp(value, 0, 1) * 360), 1, 360)) : 0;

    private int SteadySlot(CompactMonitorItems item)
    {
        for (int i = 0; i < _orderOnce.Length; i++) if (_orderOnce[i] == item) return i;
        return -1;
    }

    private string SteadySignature(CompactMonitorItems item, MonitorSnapshot? s, string color, MemoryLevel level)
    {
        switch (item)
        {
            case CompactMonitorItems.Columns:
                return (s?.Cpu.OrDefault?.Cores.Count ?? 0).ToString();
            case CompactMonitorItems.Cpu:
            case CompactMonitorItems.Memory:
            case CompactMonitorItems.Gpu:
            {
                if ((_values & item) == 0) return color;
                double? share = item switch
                {
                    CompactMonitorItems.Cpu => s?.Cpu.OrDefault?.Usage,
                    CompactMonitorItems.Memory => s?.Memory.OrDefault?.Shown(_free),
                    _ => s?.Gpu.OrDefault is { NoReadings: false } gpu ? gpu.Usage : null,
                };
                string shareT = (_usage & item) != 0 ? GaugeFigure(share) : "";
                var heat = (_heat & item) != 0 ? CompactFigures.Heat(item, s) : null;
                string heatT = (_heat & item) != 0 ? TemperatureFigure(heat?.Celsius) : "";
                int heatL = (int)(heat?.Level ?? MemoryLevel.Normal);
                var mem = (_vram & item) != 0 ? CompactFigures.Memory(item, s) : null;
                string memT = (_vram & item) != 0 ? GaugeFigure(mem?.Share) : "";
                int memL = (int)(mem?.Level ?? MemoryLevel.Normal);
                return $"{color}|{(int)level}|{shareT}|{heatT}|{heatL}|{memT}|{memL}";
            }
            case CompactMonitorItems.Download:
            case CompactMonitorItems.Upload:
                if (item == _combinedRateHost)
                {
                    var downLevel = ReadingLevels.Of(CompactMonitorItems.Download, s);
                    var upLevel = ReadingLevels.Of(CompactMonitorItems.Upload, s);
                    string downColor = _colors.At(CompactMonitorItems.Download, downLevel);
                    string upColor = _colors.At(CompactMonitorItems.Upload, upLevel);
                    return $"{downColor}|{(int)downLevel}|{RateFigure(s?.Network.OrDefault?.DownBytesPerSecond)}|{upColor}|{(int)upLevel}|{RateFigure(s?.Network.OrDefault?.UpBytesPerSecond)}";
                }
                return item == CompactMonitorItems.Download
                    ? $"{color}|{(int)level}|{RateFigure(s?.Network.OrDefault?.DownBytesPerSecond)}"
                    : $"{color}|{(int)level}|{RateFigure(s?.Network.OrDefault?.UpBytesPerSecond)}";
            case CompactMonitorItems.DownloadTotal:
            case CompactMonitorItems.UploadTotal:
                if (item == _combinedTotalHost)
                {
                    string downColor = _colors.Normal(CompactMonitorItems.DownloadTotal);
                    string upColor = _colors.Normal(CompactMonitorItems.UploadTotal);
                    return $"{downColor}|{TotalFigure(CompactTraffic.Of(CompactMonitorItems.DownloadTotal, s))}|{upColor}|{TotalFigure(CompactTraffic.Of(CompactMonitorItems.UploadTotal, s))}";
                }
                return $"{color}|{TotalFigure(CompactTraffic.Of(item, s))}";
            case CompactMonitorItems.Power:
                return s?.Power.OrDefault is { } p ? PowerFormat.Compact(p.Watts) : "—";
            case CompactMonitorItems.Charge:
            {
                if (s?.Battery.OrDefault is not { } bat) return "—";
                var bv = BatteryVisual.Of(bat, BatteryModel.LowPercent);
                return $"{Math.Round(bat.Percent)}|{(int)bat.State}|{bv.Saver}|{(int)level}";
            }
            case CompactMonitorItems.Frames:
            {
                var f = FrameOf(s);
                return $"{color}|{FramesFigure(f?.PerSecond)}|{(_framesIcon ? f?.Path ?? "" : "")}";
            }
            case CompactMonitorItems.Storage:
            {
                var sb = new System.Text.StringBuilder(64);
                for (int i = 0; i < _driveGroups.Length; i++)
                {
                    var group = _driveGroups[i];
                    string[] letters = group.Highest ? [Highest(group, s)] : group.Letters;
                    for (int k = 0; k < letters.Length; k++)
                    {
                        var g = CompactSources.Gauge(letters[k], s, _gauge, _free);
                        sb.Append(letters[k]).Append(':').Append(g is { } gv ? (int)Math.Round(gv.Share * 360) : -1).Append(':').Append(g is { } gl ? (int)gl.Level : -1).Append(';');
                    }
                    if (group.Rates)
                    {
                        var act = CompactSources.Activity(letters[0], s);
                        sb.Append(RateFigure(act?.ReadBytesPerSecond)).Append('/').Append(RateFigure(act?.WriteBytesPerSecond)).Append(';');
                    }
                    for (int k = 0; k < group.Spaces; k++)
                    {
                        var sh = CompactSources.Share(letters[k], s, _free);
                        sb.Append(GaugeFigure(sh?.Share)).Append(':').Append(sh is { } shv ? (int)shv.Level : -1).Append(';');
                    }
                    if (group.Busy)
                    {
                        var busy = CompactSources.Gauge(letters[0], s, DriveGauge.Activity);
                        sb.Append(GaugeFigure(busy?.Share)).Append(':').Append(busy is { } bv ? (int)bv.Level : -1).Append(';');
                    }
                    if (group.Heat)
                    {
                        var ht = CompactSources.Heat(letters[0], s);
                        sb.Append(ht is { } htv ? $"{TemperatureFigure(htv.Celsius)}:{(int)htv.Level}" : "—").Append(';');
                    }
                }
                return sb.ToString();
            }
            default:
                return color;
        }
    }

    private void UpdateLayeredSteady(double now)
    {
        double ppd = _dpi > 0 ? _dpi : MonitorDraw.PixelsPerDip(this), center = CompactLine.Middle(_row, _dpi);
        var s = _snapshot;
        foreach (var (item, at, width, _) in _arranged)
        {
            int slot = SteadySlot(item);
            if (slot < 0) continue;
            var level = item == CompactMonitorItems.Charge ? BatteryModel.Level(s?.Battery.OrDefault, BatteryModel.LowPercent) : ReadingLevels.Of(item, s);
            string color = _colors.At(item, level);
            string sig = SteadySignature(item, s, color, level);
            if (_steadySig[slot] == sig) continue;
            _steadySig[slot] = sig;
            _activeVisual = _steadyVisuals[slot];
            try
            {
                using var dc = _steadyVisuals[slot].RenderOpen();
                DrawItem(dc, Layer.Steady, DialParts.Face, item, Math.Round(_start + at), width, center, s, color, level, ppd, now);
            }
            finally { _activeVisual = null; }
            _anyChildDrawn = true;
        }
    }

    private void DrawMoving(double now)
    {
        double ppd = _dpi > 0 ? _dpi : MonitorDraw.PixelsPerDip(this), center = CompactLine.Middle(_row, _dpi);
        var s = _snapshot;
        bool force = !_movingValid;
        bool hasCores = false, hasCpu = false, hasMem = false, hasGpu = false;
        foreach (var (item, at, width, _) in _arranged)
        {
            double left = Math.Round(_start + at);
            switch (item)
            {
                case CompactMonitorItems.Columns:
                {
                    hasCores = true;
                    var cpu = s?.Cpu.OrDefault;
                    int count = cpu?.Cores.Count ?? 0;
                    bool changed = force;
                    if (_lastCoreSteps.Length != count) { _lastCoreSteps = new int[count]; Array.Fill(_lastCoreSteps, -1); changed = true; }
                    if (count > 0)
                    {
                        bool matrix = CompactMonitor.UsesMatrix(_coreDisplay, count, _scale);
                        double height = Even(14 * _scale), dpi = _dpi > 0 ? _dpi : 1;
                        for (int i = 0; i < count; i++)
                        {
                            var core = cpu!.Cores[i];
                            double usage = i < _cores.Length ? _cores[i].At(now) ?? core.Usage : core.Usage;
                            int level = (int)ReadingLevels.OfShare(core.Usage);
                            int val = matrix ? CoreMatrix.Step(usage) : (int)Math.Round(Math.Max(1.5, usage * height) * dpi);
                            int packed = (val << 4) | (core.Group << 2) | level;
                            if (_lastCoreSteps[i] != packed) { _lastCoreSteps[i] = packed; changed = true; }
                        }
                    }
                    if (changed)
                    {
                        using var dc = _moveCores.RenderOpen();
                        Columns(dc, Layer.Moving, left, width, center, cpu, now);
                        _anyChildDrawn = true;
                    }
                    break;
                }
                case CompactMonitorItems.Cpu:
                {
                    hasCpu = true;
                    int step = DialStep(_cpu.At(now));
                    var level = ReadingLevels.Of(item, s);
                    string color = _colors.At(item, level);
                    if (force || step != _lastCpuStep || color != _lastCpuColor)
                    {
                        _lastCpuStep = step; _lastCpuColor = color;
                        using var dc = _moveCpu.RenderOpen();
                        Gauge(dc, DialParts.Share, left, center, item, _cpu.At(now), s?.Cpu.OrDefault?.Usage, color, level, "C", s, ppd);
                        _anyChildDrawn = true;
                    }
                    break;
                }
                case CompactMonitorItems.Memory:
                {
                    hasMem = true;
                    int step = DialStep(_memory.At(now));
                    var level = ReadingLevels.Of(item, s);
                    var memory = s?.Memory.OrDefault;
                    string color = memory is null ? Look.Tertiary : _colors.At(item, level);
                    if (force || step != _lastMemStep || color != _lastMemColor)
                    {
                        _lastMemStep = step; _lastMemColor = color;
                        using var dc = _moveMem.RenderOpen();
                        Gauge(dc, DialParts.Share, left, center, item, _memory.At(now), memory?.Shown(_free), color, level, "M", s, ppd);
                        _anyChildDrawn = true;
                    }
                    break;
                }
                case CompactMonitorItems.Gpu:
                {
                    hasGpu = true;
                    int step = DialStep(_gpu.At(now));
                    var level = ReadingLevels.Of(item, s);
                    string color = _colors.At(item, level);
                    if (force || step != _lastGpuStep || color != _lastGpuColor)
                    {
                        _lastGpuStep = step; _lastGpuColor = color;
                        using var dc = _moveGpu.RenderOpen();
                        Gauge(dc, DialParts.Share, left, center, item, _gpu.At(now), s?.Gpu.OrDefault is { NoReadings: false } gpu ? gpu.Usage : null, color, level, "G", s, ppd);
                        _anyChildDrawn = true;
                    }
                    break;
                }
            }
        }
        if (force)
        {
            if (!hasCores) { _moveCores.RenderOpen().Close(); _lastCoreSteps = []; }
            if (!hasCpu) { _moveCpu.RenderOpen().Close(); _lastCpuStep = -1; }
            if (!hasMem) { _moveMem.RenderOpen().Close(); _lastMemStep = -1; }
            if (!hasGpu) { _moveGpu.RenderOpen().Close(); _lastGpuStep = -1; }
        }
        _movingValid = true;
    }

    private void DrawItem(DrawingContext drawing, Layer layer, DialParts dial, CompactMonitorItems item, double left, double width, double center, MonitorSnapshot? s, string color, MemoryLevel level, double ppd, double now)
    {
        switch (item)
        {
            case CompactMonitorItems.Columns: Columns(drawing, layer, left, width, center, s?.Cpu.OrDefault, now); break;
            case CompactMonitorItems.Cpu: Gauge(drawing, dial, left, center, item, _cpu.At(now), s?.Cpu.OrDefault?.Usage, color, level, "C", s, ppd); break;
            case CompactMonitorItems.Memory:
                var memory = s?.Memory.OrDefault;
                Gauge(drawing, dial, left, center, item, _memory.At(now), memory?.Shown(_free), memory is null ? Look.Tertiary : color, level, "M", s, ppd); break;
            case CompactMonitorItems.Gpu: Gauge(drawing, dial, left, center, item, _gpu.At(now), s?.Gpu.OrDefault is { NoReadings: false } gpu ? gpu.Usage : null, color, level, "G", s, ppd); break;
            case CompactMonitorItems.Download:
                if (item == _combinedRateHost) StackedRates(drawing, left, center, s, ppd);
                else Rate(drawing, left, center, MonitorGlyph.Down, RateFigure(s?.Network.OrDefault?.DownBytesPerSecond), color, level, ppd);
                break;
            case CompactMonitorItems.Upload:
                if (item == _combinedRateHost) StackedRates(drawing, left, center, s, ppd);
                else Rate(drawing, left, center, MonitorGlyph.Up, RateFigure(s?.Network.OrDefault?.UpBytesPerSecond), color, level, ppd);
                break;
            case CompactMonitorItems.DownloadTotal:
                if (item == _combinedTotalHost) StackedTotals(drawing, left, center, s, ppd);
                else Rate(drawing, left, center, MonitorGlyph.DownTotal, TotalFigure(CompactTraffic.Of(item, s)), color, MemoryLevel.Normal, ppd);
                break;
            case CompactMonitorItems.UploadTotal:
                if (item == _combinedTotalHost) StackedTotals(drawing, left, center, s, ppd);
                else Rate(drawing, left, center, MonitorGlyph.UpTotal, TotalFigure(CompactTraffic.Of(item, s)), color, MemoryLevel.Normal, ppd);
                break;
            case CompactMonitorItems.Storage: Drives(drawing, left, center, s, ppd); break;
            case CompactMonitorItems.Power: Power(drawing, left, center, s?.Power.OrDefault, ppd); break;
            case CompactMonitorItems.Charge: Charge(drawing, left, center, s?.Battery.OrDefault, level, ppd); break;
            case CompactMonitorItems.Frames: Frames(drawing, left, center, FrameOf(s), color, ppd); break;
        }
    }

    private void Draw(DrawingContext drawing, Layer layer, double now)
    {
        double ppd = _dpi > 0 ? _dpi : MonitorDraw.PixelsPerDip(this), center = CompactLine.Middle(_row, _dpi);
        var s = _snapshot;
        var dial = layer switch { Layer.Steady => DialParts.Face, Layer.Moving => DialParts.Share, _ => DialParts.All };
        foreach (var (item, at, width, presence) in _arranged)
        {
            bool moves = item is CompactMonitorItems.Columns or CompactMonitorItems.Cpu or CompactMonitorItems.Memory or CompactMonitorItems.Gpu;
            if (layer == Layer.Moving && !moves) continue;
            double x = _start + at;
            bool partial = presence < .999;
            double offset = (width * presence - width) / 2;
            if (partial)
            {
                double zoom = .82 + .18 * presence;
                drawing.PushOpacity(presence * presence);
                drawing.PushTransform(new ScaleTransform(zoom, zoom, x + width * presence / 2, center));
                drawing.PushTransform(new TranslateTransform(offset, 0));
            }
            double left = Math.Round(x);
            var level = item == CompactMonitorItems.Charge ? BatteryModel.Level(s?.Battery.OrDefault, BatteryModel.LowPercent) : ReadingLevels.Of(item, s);
            string color = _colors.At(item, level);
            DrawItem(drawing, layer, dial, item, left, width, center, s, color, level, ppd, now);
            if (partial) { drawing.Pop(); drawing.Pop(); drawing.Pop(); }
        }
    }

    private void Columns(DrawingContext drawing, Layer layer, double x, double width, double center, CpuSample? cpu, double now)
    {
        double height = Even(14 * _scale), top = center - height / 2;
        if (cpu is null || cpu.Cores.Count == 0)
        {
            if (layer != Layer.Moving) drawing.DrawGeometry(UI.Brush(Look.Fill), null, StreamedGeometry.RoundedRect(new Rect(x, top, width, height), 2));
            return;
        }
        int count = cpu.Cores.Count, groups = Math.Max(1, cpu.GroupCount);
        if (CompactMonitor.UsesMatrix(_coreDisplay, count, _scale)) { Matrix(drawing, layer, x, top, width, height, cpu, groups, now); return; }
        var (column, gap, _) = CompactMonitor.CoreColumns(count, _scale);
        var track = UI.Brush(Look.Fill);
        for (int i = 0; i < count; i++)
        {
            double cx = x + i * (column + gap);
            if (layer != Layer.Moving) drawing.DrawRectangle(track, null, new Rect(cx, top, column, height));
            if (layer != Layer.Steady)
            {
                var core = cpu.Cores[i];
                double usage = i < _cores.Length ? _cores[i].At(now) ?? core.Usage : core.Usage;
                double fill = Math.Max(1.5, usage * height);
                drawing.DrawRectangle(UI.Brush(CoreColor(core.Group, groups, ReadingLevels.OfShare(core.Usage))), null, new Rect(cx, top + height - fill, column, fill));
            }
        }
    }
    private MatrixGrid _matrix;
    private void Matrix(DrawingContext drawing, Layer layer, double x, double top, double width, double height, CpuSample cpu, int groups, double now)
    {
        int count = cpu.Cores.Count;
        if (_matrix.Count != count)
        {
            _matrix = count == _reservedCores
                ? CoreMatrix.Strip(count, _scale, _dpi, _matrixColumns)
                : CoreMatrix.Fit(count, width, height, _dpi, minPitch: 2, preferredColumns: _matrixColumns);
            if (!_matrix.Fits && _matrix.Width > width)
                _matrix = CoreMatrix.Fit(count, width, height, _dpi, preferredColumns: _matrixColumns);
        }
        if (!_matrix.Fits && _matrix.Width > width) return;
        var grid = _matrix;
        double radius = grid.Cell >= 5 ? grid.Cell * .18 : 0;
        var track = UI.Brush(Look.Fill);
        double dpi = _dpi > 0 ? _dpi : 1, left = Math.Round(x * dpi) / dpi, upper = Pixel(top + height / 2 - grid.Y - grid.Height / 2);
        for (int i = 0; i < count; i++)
        {
            var (cx, cy) = grid.Origin(i);
            var cell = new Rect(left + cx, upper + cy, grid.Cell, grid.Cell);
            if (layer != Layer.Moving)
            {
                if (radius > 0) drawing.DrawRoundedRectangle(track, null, cell, radius, radius);
                else drawing.DrawRectangle(track, null, cell);
            }
            if (layer != Layer.Steady)
            {
                var core = cpu.Cores[i];
                double usage = i < _cores.Length ? _cores[i].At(now) ?? core.Usage : core.Usage;
                var lit = MonitorDraw.CellBrush(CoreColor(core.Group, groups, ReadingLevels.OfShare(core.Usage)), CoreMatrix.Step(usage));
                if (radius > 0) drawing.DrawRoundedRectangle(lit, null, cell, radius, radius);
                else drawing.DrawRectangle(lit, null, cell);
            }
        }
    }
    private readonly Dictionary<(int Group, int Groups, MemoryLevel Level), string> _coreColors = [];
    private string CoreColor(int group, int groups, MemoryLevel level)
    {
        if (!_coreColors.TryGetValue((group, groups, level), out var color)) _coreColors[(group, groups, level)] = color = _colors.Core(group, groups, level);
        return color;
    }

    private void Gauge(DrawingContext drawing, DialParts parts, double x, double center, CompactMonitorItems item, double? dial, double? share, string color, MemoryLevel level, string letter, MonitorSnapshot? s, double ppd)
    {
        MonitorDraw.Dial(drawing, new Point(x + _dial / 2, center), _dial, Math.Max(1.2, CompactMusicLayout.Half(2 * _scale)), Math.Max(1, 7 * _scale), dial, color, letter, ppd, parts, look: Look, onCentre: true);
        if ((_values & item) == 0 || (parts & DialParts.Face) == 0) return;
        var heat = (_heat & item) != 0 ? CompactFigures.Heat(item, s) : null;
        bool vram = (_vram & item) != 0;
        Figures(drawing, x + _dial + Math.Round(4 * _scale), center, item, (_usage & item) != 0 ? (share, level) : null, (_heat & item) != 0, heat, ppd,
            vram, vram ? CompactFigures.Memory(item, s) : null);
    }

    private void Figures(DrawingContext drawing, double x, double center, CompactMonitorItems item, (double? Share, MemoryLevel Level)? usage, bool heat,
        (double Celsius, MemoryLevel Level)? degrees, double ppd, bool vram = false, (double Share, MemoryLevel Level)? memory = null)
    {
        var heatLevel = degrees?.Level ?? MemoryLevel.Normal;
        string? shareText = usage is { } u ? GaugeFigure(u.Share) : null, heatText = heat ? TemperatureFigure(degrees?.Celsius) : null, memoryText = vram ? GaugeFigure(memory?.Share) : null;
        string shareColor = usage is { } u2 ? FigureColor(u2.Level, _colors.At(item, u2.Level)) : "";
        string heatColor = heatText is not null ? FigureColor(heatLevel, _colors.At(item, heatLevel)) : "";
        var memLevel = memory?.Level ?? MemoryLevel.Normal;
        string memoryColor = memoryText is not null ? FigureColor(memLevel, _colors.At(item, memLevel)) : "";
        int count = (shareText is null ? 0 : 1) + (heatText is null ? 0 : 1) + (memoryText is null ? 0 : 1);
        if (count > 1 && (memoryText is not null || (_inline & item) != 0))
        {
            double at = x;
            Side(drawing, ref at, shareText, shareColor, center);
            Side(drawing, ref at, memoryText, memoryColor, center);
            Side(drawing, ref at, heatText, heatColor, center);
            return;
        }
        if (count == 1 && memoryText is not null) { Words(drawing, memoryText, _font, memoryColor, x, center); return; }
        if (shareText is not null && heatText is not null)
        {
            Words(drawing, shareText, _small, shareColor, x, Upper(center));
            Words(drawing, heatText, _small, heatColor, x, Lower(center));
            return;
        }
        if (shareText is not null) Words(drawing, shareText, _font, shareColor, x, center);
        else if (heatText is not null) Words(drawing, heatText, _font, heatColor, x, center);
    }

    private void Side(DrawingContext drawing, ref double at, string? text, string color, double middle)
    {
        if (text is null) return;
        at += Math.Ceiling(Words(drawing, text, _font, color, at, middle)) + InlineGap;
    }

    private string FigureColor(MemoryLevel level, string color) => level == MemoryLevel.Normal ? Look.Primary : color;

    private void Rate(DrawingContext drawing, double x, double center, MonitorGlyph glyph, string figure, string color, MemoryLevel level, double ppd)
    {
        double size = Math.Round(9 * _scale);
        MonitorDraw.Arrow(drawing, new Point(x, center - size / 2), size, Math.Max(1, 1.4 * _scale), glyph, color);
        Words(drawing, figure, _font, FigureColor(level, color), x + size + Math.Round(3 * _scale), center);
    }

    private void StackedRates(DrawingContext drawing, double x, double center, MonitorSnapshot? s, double ppd)
    {
        double upper = Upper(center), lower = Lower(center);
        double size = Math.Round(7 * _scale), slot = RateSlot(false), stroke = Math.Max(1, 1.15 * _scale);
        var net = s?.Network.OrDefault;

        void DrawHalf(double y, CompactMonitorItems item, MonitorGlyph glyph, double? bytesPerSec)
        {
            var level = ReadingLevels.Of(item, s);
            string color = _colors.At(item, level);
            MonitorDraw.Arrow(drawing, new Point(x, y - size / 2), size, stroke, glyph, color);
            Words(drawing, RateFigure(bytesPerSec), _small, FigureColor(level, color), x + slot, y);
        }

        if (_combinedRateHost == CompactMonitorItems.Upload)
        {
            DrawHalf(upper, CompactMonitorItems.Upload, MonitorGlyph.Up, net?.UpBytesPerSecond);
            DrawHalf(lower, CompactMonitorItems.Download, MonitorGlyph.Down, net?.DownBytesPerSecond);
        }
        else
        {
            DrawHalf(upper, CompactMonitorItems.Download, MonitorGlyph.Down, net?.DownBytesPerSecond);
            DrawHalf(lower, CompactMonitorItems.Upload, MonitorGlyph.Up, net?.UpBytesPerSecond);
        }
    }

    private void StackedTotals(DrawingContext drawing, double x, double center, MonitorSnapshot? s, double ppd)
    {
        double upper = Upper(center), lower = Lower(center);
        double size = Math.Round(7 * _scale), slot = RateSlot(false), stroke = Math.Max(1, 1.15 * _scale);

        void DrawHalf(double y, CompactMonitorItems item, MonitorGlyph glyph)
        {
            string color = _colors.Normal(item);
            MonitorDraw.Arrow(drawing, new Point(x, y - size / 2), size, stroke, glyph, color);
            Words(drawing, TotalFigure(CompactTraffic.Of(item, s)), _small, Look.Primary, x + slot, y);
        }

        if (_combinedTotalHost == CompactMonitorItems.UploadTotal)
        {
            DrawHalf(upper, CompactMonitorItems.UploadTotal, MonitorGlyph.UpTotal);
            DrawHalf(lower, CompactMonitorItems.DownloadTotal, MonitorGlyph.DownTotal);
        }
        else
        {
            DrawHalf(upper, CompactMonitorItems.DownloadTotal, MonitorGlyph.DownTotal);
            DrawHalf(lower, CompactMonitorItems.UploadTotal, MonitorGlyph.UpTotal);
        }
    }

    private void Drives(DrawingContext drawing, double x, double center, MonitorSnapshot? s, double ppd)
    {
        double at = x, top = center - _dial / 2;
        for (int i = 0; i < _driveGroups.Length; i++)
        {
            var group = _driveGroups[i];
            if (i > 0) at += GroupGap;
            double end = group.Highest ? at + group.Letters.Max(BoxWidth) : 0;
            string[] letters = group.Highest ? [Highest(group, s)] : group.Letters;
            for (int k = 0; k < letters.Length; k++)
            {
                if (k > 0) at += BoxGap;
                string letter = letters[k];
                double width = BoxWidth(letter);
                var gauge = CompactSources.Gauge(letter, s, _gauge, _free);
                string color = gauge is { } traced ? _colors.At(CompactMonitorItems.Storage, traced.Level) : Look.Tertiary;
                MonitorDraw.DriveBox(drawing, new Rect(at, top, width, _dial), BoxStroke, BoxLetter, gauge?.Share, color, CompactSources.Tag(letter), ppd, Look);
                at += width;
            }
            if (group.Highest) at = end;
            double figures = group.FiguresWidth;
            if (figures <= 0) continue;
            at += FiguresGap;
            DriveFigures(drawing, at, center, group, letters, s, ppd);
            at += figures;
        }
    }

    private string? _highest;
    private string Highest(DriveGroup group, MonitorSnapshot? s)
    {
        string best = _highest is not null && group.Letters.Contains(_highest, StringComparer.OrdinalIgnoreCase) ? _highest : group.Letters[0];
        double most = CompactSources.Gauge(best, s, _gauge)?.Share ?? -1;
        foreach (var letter in group.Letters)
            if (CompactSources.Gauge(letter, s, _gauge)?.Share is { } share && share > most) (best, most) = (letter, share);
        return _highest = best;
    }

    private void DriveFigures(DrawingContext drawing, double x, double center, DriveGroup group, string[] letters, MonitorSnapshot? s, double ppd)
    {
        bool inLine = DrivesInLine;
        double upper = Upper(center), lower = Lower(center);
        double at = x;
        if (group.Rates)
        {
            var activity = CompactSources.Activity(letters[0], s);
            string read = RateFigure(activity?.ReadBytesPerSecond), written = RateFigure(activity?.WriteBytesPerSecond), ink = activity is null ? Look.Tertiary : Look.Primary;
            string readColor = _colors.Normal(CompactMonitorItems.Upload), writeColor = _colors.Normal(CompactMonitorItems.Download);
            if (inLine)
            {
                double size = Math.Round(9 * _scale), slot = RateSlot(true), rate = RateWidth(_font), stroke = Math.Max(1, 1.4 * _scale);
                MonitorDraw.Arrow(drawing, new Point(at, center - size / 2), size, stroke, MonitorGlyph.DriveRead, readColor);
                Words(drawing, read, _font, ink, at + slot, center);
                at += slot + rate + InlineGap;
                MonitorDraw.Arrow(drawing, new Point(at, center - size / 2), size, stroke, MonitorGlyph.DriveWrite, writeColor);
                Words(drawing, written, _font, ink, at + slot, center);
                at += slot + rate + InlineGap;
            }
            else
            {
                double size = Math.Round(7 * _scale), slot = RateSlot(false), stroke = Math.Max(1, 1.15 * _scale);
                MonitorDraw.Arrow(drawing, new Point(at, upper - size / 2), size, stroke, MonitorGlyph.DriveRead, readColor);
                Words(drawing, read, _small, ink, at + slot, upper);
                MonitorDraw.Arrow(drawing, new Point(at, lower - size / 2), size, stroke, MonitorGlyph.DriveWrite, writeColor);
                Words(drawing, written, _small, ink, at + slot, lower);
                at += slot + RateWidth(_small) + InlineGap;
            }
        }
        int shares = group.Spaces + (group.Busy ? 1 : 0), figures = shares + (group.Heat ? 1 : 0);
        string Widest(int k) => k < shares ? WidestPercent : WidestDegrees;
        (string Text, string Color)? Figure(int k) => k < group.Spaces ? DriveShareText(CompactSources.Share(letters[k], s, _free))
            : k < shares ? DriveShareText(CompactSources.Gauge(letters[0], s, DriveGauge.Activity)) : DriveHeatText(letters[0], s, group.Highest);
        for (int k = 0; k < figures; k++)
        {
            var one = Figure(k);
            if (inLine || k + 1 >= figures)
            {
                if (one is (var text, var color)) Words(drawing, text, _font, color, at, center);
                at += FigureWidth(Widest(k)) + InlineGap;
                continue;
            }
            if (one is (var above, var aboveColor)) Words(drawing, above, _small, aboveColor, at, upper);
            if (Figure(k + 1) is (var below, var belowColor)) Words(drawing, below, _small, belowColor, at, lower);
            at += Math.Max(SmallWidth(Widest(k)), SmallWidth(Widest(k + 1))) + InlineGap;
            k++;
        }
    }

    private (string Text, string Color) DriveShareText((double Share, MemoryLevel Level)? share)
    {
        if (share is not { } value) return (GaugeFigure(null), Look.Tertiary);
        return (GaugeFigure(value.Share), FigureColor(value.Level, _colors.At(CompactMonitorItems.Storage, value.Level)));
    }

    private (string Text, string Color)? DriveHeatText(string letter, MonitorSnapshot? s, bool alone)
    {
        if (CompactSources.Heat(letter, s) is not { } heat) return alone ? null : (TemperatureFigure(null), Look.Tertiary);
        return (TemperatureFigure(heat.Celsius), FigureColor(heat.Level, _colors.At(CompactMonitorItems.Storage, heat.Level)));
    }

    private void Figure(DrawingContext drawing, double x, double center, double? share, string color, double ppd)
        => Words(drawing, GaugeFigure(share), _font, color, x, center);

    private void Power(DrawingContext drawing, double x, double center, PowerSample? power, double ppd)
    {
        double size = Math.Round(14 * _scale), slot = Math.Round(9 * _scale);
        PowerIcons.Draw(drawing, PowerIcon.Bolt, new Rect(x + Math.Round((slot - size) / 2), center - size / 2, size, size), power is null ? Look.Tertiary : _powerStyle.Draw, _powerStyle, ppd, least: x);
        string figure = power is { } p ? PowerFormat.Compact(p.Watts) + "W" : "—";
        Words(drawing, figure, _font, Look.Primary, x + slot + Math.Round(3 * _scale), center);
    }

    private void Frames(DrawingContext drawing, double x, double center, FrameSample? frames, string color, double ppd)
    {
        double slot = FramesSlot;
        if (_framesIcon && ProcessIcons.For(frames?.Path) is { } icon)
        {
            double side = Math.Min(Even(slot), _row);
            drawing.DrawImage(icon, new Rect(Pixel(x + (slot - side) / 2), center - side / 2, side, side));
        }
        else
        {
            double size = Glyph;
            MonitorDraw.Arrow(drawing, new Point(x + (slot - size) / 2, center - size / 2), size, Math.Max(1, 1.3 * _scale), MonitorGlyph.Screen, frames is null ? Look.Tertiary : color);
        }
        double at = x + slot + Math.Round(3 * _scale);
        double figure = Words(drawing, FramesFigure(frames?.PerSecond), _font, Look.Primary, at, center);
        Words(drawing, FramesUnit, _small, Look.Tertiary, at + Math.Ceiling(figure) + Math.Round(2 * _scale), center);
    }
    private static FrameSample? FrameOf(MonitorSnapshot? s) => s?.Frames.OrDefault;
    private static readonly string[] FrameFigures = [.. Enumerable.Range(0, 1000).Select(count => count.ToString(System.Globalization.CultureInfo.InvariantCulture))];
    private static string FramesFigure(double? perSecond) => perSecond is { } rate && double.IsFinite(rate) ? FrameFigures[(int)Math.Clamp(Math.Round(rate, MidpointRounding.AwayFromZero), 0, 999)] : "—";

    private double BatteryWidth => Math.Round(17 * _scale);
    private void Charge(DrawingContext drawing, double x, double center, BatterySample? battery, MemoryLevel level, double ppd)
    {
        double height = Math.Round(9 * _scale * ppd) / ppd;
        var visual = battery is null ? new BatteryVisual(0, BatteryState.Discharging, false, MemoryLevel.Normal) : BatteryVisual.Of(battery, BatteryModel.LowPercent);
        PowerGlyphs.Battery(drawing, new Rect(x, Math.Round((center - height / 2) * ppd, MidpointRounding.AwayFromZero) / ppd, BatteryWidth, height), visual, _powerStyle, ppd,
            battery is null ? 0 : battery.Percent / 100, compact: true, unknown: battery is null);
        string color = battery is null ? Look.Tertiary : _powerStyle.Fill(level, battery.State);
        Figure(drawing, x + BatteryWidth + Math.Round(3 * _scale), center, battery is null ? null : battery.Percent / 100, FigureColor(level, color), ppd);
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new SpokenPeer(this, Spoken);
    private string Spoken()
    {
        var parts = new List<string>();
        var s = _snapshot;
        foreach (var item in _orderOnce)
        {
            if ((Shown & item) == 0 || !CompactMonitor.Order.Contains(item)) continue;
            switch (item)
            {
                case CompactMonitorItems.Cpu when s?.Cpu.OrDefault is { } cpu: parts.Add("CPU " + MonitorFormat.Percent(cpu.Usage) + "%"); break;
                case CompactMonitorItems.Memory when s?.Memory.OrDefault is { } memory: parts.Add(_free ? Loc.S("monitorstrip.memory_free") + MonitorFormat.Percent(memory.FreeFraction) + "%"
                    : Loc.S("monitorstrip.memory") + MonitorFormat.Percent(memory.UsedFraction) + "%"); break;
                case CompactMonitorItems.Gpu when s?.Gpu.OrDefault is { NoReadings: false } gpu:
                    parts.Add(MonitorSpeech.StripGpu(gpu.Usage, (_values & item) != 0 && (_vram & item) != 0 ? CompactFigures.Memory(item, s)?.Share : null)); break;
                case CompactMonitorItems.Download when s?.Network.OrDefault is { } down:
                    if (item == _combinedRateHost)
                    {
                        parts.Add(Loc.S("monitorgauges.download") + MonitorFormat.Rate(down.DownBytesPerSecond).Text);
                        parts.Add(Loc.S("monitorgauges.upload") + MonitorFormat.Rate(down.UpBytesPerSecond).Text);
                    }
                    else parts.Add(Loc.S("monitorgauges.download") + MonitorFormat.Rate(down.DownBytesPerSecond).Text);
                    break;
                case CompactMonitorItems.Upload when s?.Network.OrDefault is { } up:
                    if (item == _combinedRateHost)
                    {
                        parts.Add(Loc.S("monitorgauges.upload") + MonitorFormat.Rate(up.UpBytesPerSecond).Text);
                        parts.Add(Loc.S("monitorgauges.download") + MonitorFormat.Rate(up.DownBytesPerSecond).Text);
                    }
                    else parts.Add(Loc.S("monitorgauges.upload") + MonitorFormat.Rate(up.UpBytesPerSecond).Text);
                    break;
                case CompactMonitorItems.DownloadTotal or CompactMonitorItems.UploadTotal when s?.Network.OrDefault is { } traffic:
                    if (item == _combinedTotalHost)
                    {
                        var first = _combinedTotalHost == CompactMonitorItems.UploadTotal ? CompactMonitorItems.UploadTotal : CompactMonitorItems.DownloadTotal;
                        var second = first == CompactMonitorItems.UploadTotal ? CompactMonitorItems.DownloadTotal : CompactMonitorItems.UploadTotal;
                        foreach (var dir in new[] { first, second })
                        {
                            if (MonitorSpeech.StripTotal(dir == CompactMonitorItems.DownloadTotal, CompactTraffic.Of(dir, s), traffic.TotalPeriod) is { Length: > 0 } bothSaid)
                                parts.Add(bothSaid);
                        }
                    }
                    else if (MonitorSpeech.StripTotal(item == CompactMonitorItems.DownloadTotal, CompactTraffic.Of(item, s), traffic.TotalPeriod) is { Length: > 0 } said)
                    {
                        parts.Add(said);
                    }
                    break;
                case CompactMonitorItems.Power when s?.Power.OrDefault is { } power:
                    parts.Add(Loc.S("monitorstrip.system_power") + PowerText.Watts(power.Watts) + Loc.S("common.text_5") + (power.Estimated ? Loc.S("monitorstrip.estimated") : Loc.S("monitorstrip.measured"))); break;
                case CompactMonitorItems.Frames when FrameOf(s) is { } frames: parts.Add(Loc.S("monitorstrip.frame_rate") + FramesFigure(frames.PerSecond) + " FPS" + Loc.S("common.text_5") + frames.Program); break;
                case CompactMonitorItems.Storage:
                    foreach (var group in _driveGroups) parts.Add(SpokenDrive(group, s));
                    break;
                case CompactMonitorItems.Charge when s?.Battery.OrDefault is { } own:
                    parts.Add(Loc.S("monitorstrip.this_pc_s_battery") + PowerText.Percent(own.Percent) + Loc.S("common.text_5") + PowerText.State(own) + LevelWords(BatteryModel.Level(own, BatteryModel.LowPercent))); break;
            }
        }
        return string.Join(Loc.S("common.text_8"), parts);
    }
    private string SpokenDrive(DriveGroup group, MonitorSnapshot? s)
    {
        string[] letters = group.Highest ? [Highest(group, s)] : group.Letters;
        string said = Loc.S("monitorstrip.drive") + string.Join(" ", letters.Select(CompactSources.Tag));
        var shares = letters.Take(group.Spaces).Select(letter => CompactSources.Share(letter, s, _free)).ToList();
        if (shares.Any(share => share is not null))
            said += Loc.S("common.text_5") + (_free ? Loc.S("monitorstrip.free") : Loc.S("monitorstrip.used"))
                + string.Join(Loc.S("common.text_4"), shares.Select(share => share is { } value ? MonitorFormat.Percent(value.Share) + "%" : "—"));
        if (group.Busy && CompactSources.Gauge(letters[0], s, DriveGauge.Activity) is { } busy)
            said += Loc.S("monitorstrip.active") + MonitorFormat.Percent(busy.Share) + "%";
        if (group.Rates && CompactSources.Activity(letters[0], s) is { } activity)
            said += Loc.S("monitorstrip.read") + MonitorFormat.Rate(activity.ReadBytesPerSecond).Text + Loc.S("monitorstrip.write") + MonitorFormat.Rate(activity.WriteBytesPerSecond).Text;
        if (group.Heat && CompactSources.Heat(letters[0], s) is { } heat)
            said += Loc.S("monitorstrip.text") + Temperatures.Detail(heat.Celsius);
        return said;
    }
    private static string LevelWords(MemoryLevel level) => level switch
    { MemoryLevel.Critical => Loc.S("devicestrip.low"), MemoryLevel.Elevated => Loc.S("devicestrip.getting_low"), _ => "" };
}
