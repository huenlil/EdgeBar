using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

internal static class MonitorThemeColors
{
    private static readonly Dictionary<(MonitorPalette Palette, string CustomKey, PanelLook Look, int Generation), MonitorColors> BaseCache = [];
    private static readonly Dictionary<(MonitorPalette Palette, string CustomKey, string Warning, string Critical, PanelLook Look, int Generation), MonitorColors> SettingsCache = [];

    internal static void ClearStaticCaches()
    {
        BaseCache.Clear();
        SettingsCache.Clear();
    }

    public static MonitorColors For(AppSettings settings, PanelLook? look = null)
    {
        var Look = look ?? PanelTheme.Main;
        var palette = settings.MonitorPalette;
        var key = (palette, palette == MonitorPalette.Custom ? settings.MonitorCustomColors.Key : "",
            settings.CompactWarningColor ?? "", settings.CompactCriticalColor ?? "", Look, Look.Generation);
        if (SettingsCache.TryGetValue(key, out var cached)) return cached;
        if (SettingsCache.Count >= 32) SettingsCache.Clear();
        return SettingsCache[key] = For(palette, settings.MonitorCustomColors, Look) with
        {
            Warning = Warning(settings, Look), Critical = Critical(settings, Look)
        };
    }
    public static string Warning(AppSettings settings, PanelLook? look = null)
    { var Look = look ?? PanelTheme.Main; return Drawn(Look, settings.CompactWarningColor ?? Look.WarningDefault, PanelThemes.LevelContrast); }
    public static string Critical(AppSettings settings, PanelLook? look = null)
    { var Look = look ?? PanelTheme.Main; return Drawn(Look, settings.CompactCriticalColor ?? Look.CriticalDefault, PanelThemes.LevelContrast); }

    public static MonitorColors For(MonitorPalette palette, MonitorCustomColors custom, PanelLook? look = null)
    {
        var Look = look ?? PanelTheme.Main;
        var key = (palette, palette == MonitorPalette.Custom ? custom.Key : "", Look, Look.Generation);
        if (BaseCache.TryGetValue(key, out var cached)) return cached;
        if (BaseCache.Count >= 32) BaseCache.Clear();
        string Shown(string color) => Drawn(Look, color, PanelThemes.GraphicContrast);
        MonitorColors result;
        if (palette == MonitorPalette.Custom)
            result = custom.Over(For(custom.Base == MonitorPalette.Custom ? MonitorPalette.Theme : custom.Base, custom, Look), Shown);
        else
        {
            var theme = Look.Current;
            result = palette == MonitorPalette.Theme
                ? MonitorColors.FromTheme(Shown(theme["accent"].ToString()),
                    [.. new[] { ClockColor.Cyan, ClockColor.Pink, ClockColor.Lime, ClockColor.Amber }.Select(color => Shown(theme.ClockPreset(color).ToString()))],
                    Shown(Look.WarningDefault), Shown(Look.CriticalDefault))
                : MonitorColors.For(palette, theme.IsDark).Map(Shown);
        }
        return BaseCache[key] = result;
    }
    private static string Drawn(PanelLook look, string color, double minimum) => ThemeColor.Opaque(look.Readable(ThemeColor.Opaque(color), minimum));

    public static StripColors Strip(AppSettings settings, PanelLook? look = null) => new(For(settings, look));
}

internal sealed partial class MonitorView : Grid
{
    private PanelLook Look => PanelLook.Of(this);
    private readonly MonitorLayout _layout;
    private readonly MonitorColors _colors;
    private readonly MonitorMain _main;
    private FigureGauge? _cpuGauge, _gpuGauge;
    private ColumnGraph? _cpuGraph, _gpuGraph;
    private BlockGauge? _gpuBlock;
    private MemoryBlock? _memory;
    private readonly NetworkBlock? _network;
    private readonly StorageBlock? _storage;
    private readonly List<(string Letter, StorageBlock Block)> _driveCards = [];
    private NetworkBlock? _downloadCard, _uploadCard;
    private readonly ScrollViewer? _cardScroll;
    private readonly IReadOnlyList<ExpandedCard> _cards = [];
    private (ExpandedCard Card, double WithinRow)? _pendingCardScroll;
    private PowerBlock? _power;
    private FramesBlock? _frames;
    private readonly bool _temperatures;
    private readonly Grid _readings = new();
    private readonly FootAlignment _foot = new();
    private ProcessListView? _list;
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private ProcessCard? _card;
    private ProcessList? _processes;
    private int _cores = Environment.ProcessorCount;
    private bool _motion;
    private GpuSample? _nextGpu;
    private readonly Dictionary<(int Group, int Groups), string> _coreBaseColors = [];
    private readonly Dictionary<(int Group, int Groups, MemoryLevel Level), string> _coreHotColors = [];
    private string CoreBaseColor(int group, int groups)
    {
        if (!_coreBaseColors.TryGetValue((group, groups), out var color))
            _coreBaseColors[(group, groups)] = color = _colors.Core(group, groups);
        return color;
    }
    private string CoreHotColor(int group, int groups, MemoryLevel level)
    {
        if (!_coreHotColors.TryGetValue((group, groups, level), out var color))
            _coreHotColors[(group, groups, level)] = color = _colors.Level(level, CoreBaseColor(group, groups));
        return color;
    }

    public MonitorView(ExpandedPlan plan, MonitorColors colors, MonitorMain main, ProcessSort sort,
        Action<MonitorMain> mainChanged, Action<ProcessSort> sortChanged, Action<bool> hold, Action<GpuSample> gpuChanged, bool temperatures, bool smallTemperature,
        PowerOptions power, FrameworkElement? message = null, CoreDisplay coreDisplay = CoreDisplay.Auto, bool free = false, int matrixColumns = 0)
    {
        var layout = plan.Steps;
        _layout = layout; _colors = colors; _temperatures = temperatures;
        _main = main;
        if (plan.Kind is ExpandedKind.Empty or ExpandedKind.Unavailable)
        {
            if (message is not null) Children.Add(message);
            return;
        }
        bool hasCpu = plan.Part(ExpandedItem.Cpu) is not null, hasGpu = plan.Part(ExpandedItem.Gpu) is not null, pair = hasCpu && hasGpu;
        bool cpuMain = hasCpu && (!hasGpu || main == MonitorMain.Cpu);
        _main = cpuMain ? MonitorMain.Cpu : MonitorMain.Gpu;
        string swapToGpu = Loc.S("monitorview.show_the_gpu_large"), swapToCpu = Loc.S("monitorview.show_the_cpu_large");
        string cores = Loc.S("monitorview_grid.cpu_usage_by_core");
        var readings = _readings;
        var bands = new List<(ExpandedItem Kind, FrameworkElement Element)>();

        if (hasCpu || hasGpu)
        {
            var band = new Grid();
            band.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            band.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 16 });
            double mini = Math.Round(Math.Clamp(layout.Figure * 3.4, 54, 84));
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition());
            if (pair)
            {
                double headMini = Math.Max(mini, temperatures && smallTemperature ? SmallLine(layout, gpu: cpuMain) : Math.Round(layout.Figure * 4.6));
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(headMini) });
            }
            if (hasCpu) _cpuGauge = new FigureGauge("C", colors.Performance, cpuMain ? layout.Figure : layout.Body + 1, layout.Caption, right: !cpuMain, button: cpuMain ? null : swapToCpu);
            if (hasGpu) _gpuGauge = new FigureGauge("G", colors.Gpu, cpuMain ? layout.Body + 1 : layout.Figure, layout.Caption, right: cpuMain, button: cpuMain ? swapToGpu : null);
            var big = cpuMain ? _cpuGauge! : _gpuGauge!; var small = pair ? (cpuMain ? _gpuGauge : _cpuGauge) : null;
            head.Children.Add(big);
            if (small is not null)
            {
                small.VerticalAlignment = VerticalAlignment.Center;
                SetColumn(small, 1); head.Children.Add(small);
                small.Clicked += () => mainChanged(cpuMain ? MonitorMain.Gpu : MonitorMain.Cpu);
            }
            if (!cpuMain) _gpuGauge!.Clicked += () => { if (_nextGpu is { } next) gpuChanged(next); };
            band.Children.Add(head);

            var graphs = new Grid { Margin = new Thickness(0, layout.CompactMetrics ? 4 : 6, 0, layout.CompactMetrics ? 6 : 10) };
            graphs.ColumnDefinitions.Add(new ColumnDefinition());
            if (pair)
            {
                graphs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
                graphs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(mini) });
            }
            if (cpuMain)
            {
                _cpuGraph = new ColumnGraph(double.PositiveInfinity, layout.Caption, labels: false, name: cores, display: coreDisplay, matrixColumns: matrixColumns);
                graphs.Children.Add(_cpuGraph);
                if (pair)
                {
                    _gpuBlock = new BlockGauge(colors.Gpu, swapToGpu, layout.Caption);
                    _gpuBlock.Clicked += () => mainChanged(MonitorMain.Gpu);
                    SetColumn(_gpuBlock, 2); graphs.Children.Add(_gpuBlock);
                }
            }
            else
            {
                _gpuGraph = new ColumnGraph(EngineColumn, layout.Caption, !layout.CompactMetrics, gap: 6, name: Loc.S("monitorview_grid.gpu_usage_by_engine"));
                graphs.Children.Add(_gpuGraph);
                if (pair)
                {
                    _cpuGraph = new ColumnGraph(6, layout.Caption, false, gap: 1.5, button: swapToCpu, name: cores, display: coreDisplay, matrixColumns: matrixColumns);
                    _cpuGraph.Clicked += () => mainChanged(MonitorMain.Cpu);
                    SetColumn(_cpuGraph, 2); graphs.Children.Add(_cpuGraph);
                }
            }
            SetRow(graphs, 1); band.Children.Add(graphs);
            bands.Add((ExpandedItem.Cpu, band));
        }

        if (plan.CardContent is { } custom && (custom.Cards.Count > 0 || custom.AwaitingDrives))
        {
            _cards = custom.Cards;
            var cards = new Grid();
            cards.ColumnDefinitions.Add(new ColumnDefinition());
            cards.ColumnDefinitions.Add(new ColumnDefinition());
            var slots = ExpandedCards.Place(custom.Cards, plan.CardsTwoColumns);
            double line = ExpandedCards.LineHeight(layout.Body);
            for (int i = 0; i < custom.Cards.Count; i++)
            {
                var card = custom.Cards[i];
                var (row, column, span) = slots[i];
                while (cards.RowDefinitions.Count <= row) cards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                FrameworkElement reading;
                if (card.Item == ExpandedItem.Memory)
                    reading = _memory = new MemoryBlock(colors, false, layout.Body, layout.Caption, free, compactBar: card.CompactMemoryBar);
                else if (card.Item == ExpandedItem.Power)
                    reading = _power = new PowerBlock(colors, power, layout.Body, layout.Caption, line);
                else if (card.Item == ExpandedItem.Frames)
                    reading = _frames = new FramesBlock(colors[MonitorRole.Frames], layout.Body, layout.Caption, line);
                else if (card.Letter is { } letter)
                {
                    var drive = new StorageBlock(colors, layout.Body, layout.Caption, line, 1, 1, free, alignCardBaseline: true, temperatures: _temperatures);
                    _driveCards.Add((letter, drive));
                    reading = drive;
                }
                else if (card.Item == ExpandedItem.Download)
                    reading = _downloadCard = new NetworkBlock(colors, MetricsMode.Lines, layout.Body, layout.Caption, upload: false);
                else if (card.Item == ExpandedItem.Upload)
                    reading = _uploadCard = new NetworkBlock(colors, MetricsMode.Lines, layout.Body, layout.Caption, download: false);
                else continue;
                reading.VerticalAlignment = VerticalAlignment.Top;
                var frame = new Border { Child = reading, ClipToBounds = true,
                    Padding = new Thickness(6, ExpandedCards.VerticalPadding, 6, ExpandedCards.VerticalPadding),
                    Margin = new Thickness(column == 1 ? 3 : 0, 0, span == 1 && column == 0 ? 3 : 0, ExpandedCards.RowGap) };
                SetRow(frame, row); SetColumn(frame, column); SetColumnSpan(frame, span);
                cards.Children.Add(frame);
            }
            if (custom.AwaitingDrives)
            {
                var waiting = new BrowserLabel { Text = Loc.S("monitorview.reading_drives"), FontSize = layout.Caption, Margin = new Thickness(5, 2, 0, 2) };
                waiting.SetResourceReference(TextBlock.ForegroundProperty, "PanelSecondary");
                SetRow(waiting, cards.RowDefinitions.Count); SetColumnSpan(waiting, 2);
                cards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                cards.Children.Add(waiting);
            }
            _cardScroll = new ScrollViewer { Content = cards, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly,
                Focusable = true, MaxHeight = plan.CardsHeight };
            var scroll = _cardScroll;
            scroll.AddHandler(MouseWheelEvent, new MouseWheelEventHandler((_, e) => { if (scroll.ScrollableHeight < 1) e.Handled = false; }), true);
            AutomationProperties.SetName(_cardScroll, Loc.S("monitorview.monitor_cards"));
            bands.Add((ExpandedItem.Memory, _cardScroll));
        }
        bool hasMemory = plan.CardContent is null && plan.Part(ExpandedItem.Memory) is not null, hasNetwork = plan.Downloads || plan.Uploads;
        if (hasMemory || hasNetwork)
        {
            if (hasMemory) _memory = new MemoryBlock(colors, layout.Metrics != MetricsMode.Blocks, layout.Body, layout.Caption, free);
            if (hasNetwork) _network = new NetworkBlock(colors, layout.Metrics, layout.Body, layout.Caption, plan.Downloads, plan.Uploads, plan.UploadFirst);
            var order = plan.Parts.Select(part => part.Item).ToList();
            bool memoryFirst = !hasNetwork || hasMemory && order.FindIndex(item => item == ExpandedItem.Memory) < order.FindIndex(item => item is ExpandedItem.Download or ExpandedItem.Upload);
            var first = (FrameworkElement)(memoryFirst ? _memory! : _network!);
            var second = hasMemory && hasNetwork ? (FrameworkElement)(memoryFirst ? _network! : _memory!) : null;
            var metrics = new Grid();
            if (layout.Metrics == MetricsMode.Line)
            {
                metrics.ColumnDefinitions.Add(new ColumnDefinition());
                metrics.Children.Add(first);
                if (second is not null)
                {
                    metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) }); metrics.ColumnDefinitions.Add(new ColumnDefinition());
                    SetColumn(second, 2); metrics.Children.Add(second);
                }
            }
            else
            {
                metrics.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                metrics.Children.Add(first);
                if (second is not null)
                {
                    metrics.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    second.Margin = new Thickness(0, layout.Metrics == MetricsMode.Blocks ? 10 : 6, 0, 0);
                    SetRow(second, 1); metrics.Children.Add(second);
                }
            }
            bands.Add((ExpandedItem.Memory, metrics));
        }
        if (plan.Part(ExpandedItem.Frames) is not null && layout.FrameLine)
        {
            _frames = new FramesBlock(colors[MonitorRole.Frames], layout.Body, layout.Caption, layout.StorageRow);
            bands.Add((ExpandedItem.Frames, _frames));
        }
        if (plan.Part(ExpandedItem.Storage) is not null && layout.StorageLines > 0)
        {
            _storage = new StorageBlock(colors, layout.Body, layout.Caption, layout.StorageRow, layout.StorageLines, layout.StorageColumns, free, temperatures: _temperatures);
            bands.Add((ExpandedItem.Storage, _storage));
        }
        if (plan.Part(ExpandedItem.Power) is not null && layout.PowerLines > 0)
        {
            _power = new PowerBlock(colors, power, layout.Body, layout.Caption, layout.StorageRow);
            bands.Add((ExpandedItem.Power, _power));
        }
        var planned = plan.Parts.Select(part => part.Item).ToList();
        int PlanIndex(ExpandedItem kind) => planned.FindIndex(item => kind switch
        {
            ExpandedItem.Cpu => item is ExpandedItem.Cpu or ExpandedItem.Gpu,
            ExpandedItem.Memory => item is ExpandedItem.Memory or ExpandedItem.Download or ExpandedItem.Upload,
            _ => item == kind
        });
        bands.Sort((a, b) => PlanIndex(a.Kind).CompareTo(PlanIndex(b.Kind)));
        double lineGap = layout.Metrics switch { MetricsMode.Line => 2, MetricsMode.Lines => 4, _ => 8 };
        for (int i = 0; i < bands.Count; i++)
        {
            bool flex = bands[i].Kind == ExpandedItem.Cpu;
            readings.RowDefinitions.Add(new RowDefinition { Height = flex ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            if (i > 0 && bands[i - 1].Kind != ExpandedItem.Cpu)
            {
                var margin = bands[i].Element.Margin;
                bands[i].Element.Margin = new Thickness(margin.Left, lineGap, margin.Right, margin.Bottom);
            }
            SetRow(bands[i].Element, i); readings.Children.Add(bands[i].Element);
        }
        if (!hasCpu && !hasGpu) readings.VerticalAlignment = _cardScroll is null ? VerticalAlignment.Center : VerticalAlignment.Top;

        if (plan.List == ExpandedList.Full)
        {
            _list = new ProcessListView(layout, sort, sortChanged, hold, Open);
            Children.Add(_list);
        }
        else if (layout.List == ListPlacement.None) { if (bands.Count > 0) Children.Add(readings); }
        else
        {
            _list = new ProcessListView(layout, sort, sortChanged, hold, Open);
            if (layout.List == ListPlacement.Side)
            {
                ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 260 });
                ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
                ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MonitorLayout.ListShare / (1 - MonitorLayout.ListShare), GridUnitType.Star),
                    MinWidth = MonitorLayout.ListMinimum, MaxWidth = MonitorLayout.ListMaximum });
                SetColumn(_list, 2);
                if (_cardScroll is null) SizeChanged += (_, _) => AlignFoot();
            }
            else
            {
                RowDefinitions.Add(new RowDefinition { Height = new GridLength(MonitorLayout.StackedReadings) });
                RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
                RowDefinitions.Add(new RowDefinition());
                SetRow(_list, 2);
            }
            Children.Add(readings); Children.Add(_list);
        }
        SetColumnSpan(_overlay, 3); SetRowSpan(_overlay, 3);
        Children.Add(_overlay);
    }

    public void ResizeCards(ExpandedPlan plan)
    {
        if (_cardScroll is not null && _cardScroll.MaxHeight != plan.CardsHeight) _cardScroll.MaxHeight = plan.CardsHeight;
    }

    public void KeepCardScrollFrom(MonitorView previous)
    {
        var scroll = _cardScroll;
        if (scroll?.Content is not Grid grid || previous.CardScrollAnchor() is not { } anchor) return;
        int index = 0;
        while (index < _cards.Count && (_cards[index].Item != anchor.Card.Item || _cards[index].Letter != anchor.Card.Letter)) index++;
        if (index == _cards.Count || grid.Children[index] is not FrameworkElement card) return;
        _pendingCardScroll = anchor;
        scroll.Loaded += Restore;

        void Restore(object sender, RoutedEventArgs e)
        {
            scroll.Loaded -= Restore;
            double rowTop = card.TranslatePoint(new Point(), grid).Y;
            double withinRow = Math.Min(anchor.WithinRow, Math.Max(0, card.ActualHeight - 1));
            scroll.ScrollToVerticalOffset(rowTop + withinRow);
            Dispatcher.InvokeAsync(() => { _pendingCardScroll = null; }, System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    private (ExpandedCard Card, double WithinRow)? CardScrollAnchor()
    {
        if (_pendingCardScroll is { } pending) return pending;
        if (_cardScroll?.Content is not Grid grid || _cardScroll.VerticalOffset <= 0) return null;
        double offset = _cardScroll.VerticalOffset;
        for (int i = 0; i < _cards.Count; i++)
        {
            if (grid.Children[i] is not FrameworkElement card) continue;
            double top = card.TranslatePoint(new Point(), grid).Y;
            if (top + card.ActualHeight > offset) return (_cards[i], Math.Max(0, offset - top));
        }
        return null;
    }

    public void WindowPressed()
    {
        if (_card is not null && !_card.IsMouseOver && _list?.PointerOnRow != true) CloseCard(animate: true);
    }
    public bool ShowsPower => _power is not null;
    public bool ShowsFrames => _frames is not null;
    public const double EngineColumn = 1000;

    private static double SmallLine(MonitorLayout layout, bool gpu)
    {
        double figure = layout.Body + 1, gap = Math.Round(figure * .4);
        double Width(string text, double size, bool display = false) => MonitorDraw.Text(text, size, PanelTheme.Main.Primary, 1, display: display).WidthIncludingTrailingWhitespace;
        string hottest = Temperatures.Detail(Temperatures.Highest - 20);
        double detail = gpu ? Math.Max(Width(Temperatures.AdapterKind(0) + " " + hottest, layout.Caption), Width(Temperatures.AdapterKind(ulong.MaxValue) + " " + hottest, layout.Caption))
            : Width(hottest, layout.Caption);
        return Math.Ceiling(Math.Round(figure + 3) + gap + Width("100", figure, display: true) + 2 + Width("%", layout.Caption) + gap + detail + 2);
    }

    private void AlignFoot()
    {
        if (_list is null || ActualHeight <= 0) return;
        var (rows, _) = MonitorLayout.ListGrid(_list.ActualWidth, ActualHeight, _layout.RowHeight);
        double now = Eased.Now;
        _foot.Resize(rows > 0 ? ActualHeight - MonitorLayout.ListHead - rows * _layout.RowHeight : 0, now);
        PlaceFoot(now);
        Motion.Start(this, frame => { bool moving = _foot.Step(frame, _motion); PlaceFoot(frame); return moving; });
    }
    private void PlaceFoot(double now) => _readings.Margin = new Thickness(0, 0, 0, Math.Round(_foot.At(now)));

    public void Update(MonitorSnapshot snapshot, bool motion)
    {
        _motion = motion;
        _cores = Math.Max(1, snapshot.LogicalProcessors);
        bool cpuMain = _main == MonitorMain.Cpu;
        if (_cpuGauge is null) { }
        else if (snapshot.Cpu.TryGet(out var cpu))
        {
            string frequency = cpu.FrequencyMhz.TryGet(out var mhz) ? MonitorFormat.Gigahertz(mhz) + " GHz" : "";
            double? heat = _temperatures ? cpu.Temperature : null;
            string temperature = heat is { } celsius ? Temperatures.Format(celsius) + "°C" : "";
            _cpuGauge.Set(cpu.Usage, MonitorFormat.Percent(cpu.Usage), "%", temperature,
                "CPU " + MonitorFormat.Percent(cpu.Usage) + "%" + (frequency.Length > 0 ? " · " + frequency : "") + Loc.S("monitorview.logical_processors", cpu.Cores.Count)
                + (temperature.Length > 0 ? "\n" + TemperatureLine(cpu, temperature) : ""),
                motion, heat is { } c ? Hot(Temperatures.OfCpu(c)) : null);
            if (_cpuGraph is not null)
            {
                int groups = Math.Max(1, cpu.GroupCount);
                int count = cpu.Cores.Count;
                var columns = new GraphColumn[count];
                bool showClock = cpuMain || _gridMode;
                for (int i = 0; i < count; i++)
                {
                    var core = cpu.Cores[i];
                    var baseColor = CoreBaseColor(core.Group, groups);
                    var hotColor = CoreHotColor(core.Group, groups, ReadingLevels.OfShare(core.Usage));
                    columns[i] = new GraphColumn(core.Usage, showClock ? core.FrequencyFraction : null, baseColor, core.Group, "", Hot: hotColor, Describe: () => core.Describe());
                }
                _cpuGraph.Set(columns, motion);
            }
        }
        else { _cpuGauge.Set(null, "—", "", "", Loc.S("monitorgauges.no_reading") + snapshot.Cpu.Reason, motion); _cpuGraph?.Set([], motion); }

        if (_gpuGauge is null) { }
        else if (snapshot.Gpu.TryGet(out var gpu))
        {
            string memory = gpu.DedicatedBytes.TryGet(out var used)
                ? Loc.S("monitorgauges.vram") + MonitorFormat.Gigabytes(used) + (gpu.DedicatedTotal is { } total ? " / " + MonitorFormat.GigabytesCompact(total) : "") + " GB" : "";
            bool several = snapshot.Gpus.Count > 1;
            _nextGpu = several && (!cpuMain || _gridMode) ? GpuChoice.Next(snapshot.Gpus, gpu) : null;
            double? heat = _temperatures ? gpu.Temperature : null;
            string temperature = heat is { } celsius ? Temperatures.Format(celsius) + "°C" : "";
            bool idle = gpu.NoReadings;
            string usage = MonitorFormat.Percent(gpu.Usage) + "%" + (gpu.UsageSource is { } source ? Loc.S("common.text_2", source) : "");
            string tip = (several ? GpuChoice.Describe(gpu.Name, gpu.Kind) : gpu.Name ?? "GPU") + " · " + (idle ? Loc.S("common.no_reading") : usage) + (memory.Length > 0 ? " · " + memory : "")
                + (gpu.SharedBytes.TryGet(out var shared) ? Loc.S("monitorview.shared") + MonitorFormat.Gigabytes(shared) + " GB" : "")
                + (temperature.Length > 0 ? " · " + temperature + (gpu.TemperatureFrom is { } from ? Loc.S("monitorview.s_temperature", from) : "") : "");
            string switchTo = _nextGpu is { } next ? Loc.S("monitorview.click_to_show") + GpuChoice.Describe(next.Name, next.Kind) : "";
            if (!cpuMain || _gridMode) _gpuGauge.Button = switchTo.Length > 0 ? Loc.S("monitorview.switch_gpu") : null;
            string kind = several && (!cpuMain || _gridMode) ? GpuChoice.KindName(gpu.Kind) : "";
            string heatText = temperature.Length > 0 && gpu.TemperatureKind is { } from2 ? from2 + " " + temperature : temperature;
            string detail = kind.Length > 0 && heatText.Length > 0 ? kind + " · " + heatText : kind + heatText;
            var memoryShare = (_gridMode ? _gpuBlock is null : !cpuMain) && !idle ? gpu.DedicatedFraction : null;
            string memoryText = memoryShare is { } m ? Loc.S("monitorgauges.vram") + MonitorFormat.Percent(m) + "%" : "";
            _gpuGauge.Set(idle ? null : gpu.Usage, idle ? "—" : MonitorFormat.Percent(gpu.Usage), idle ? "" : "%", detail, switchTo.Length > 0 ? tip + "\n" + switchTo : tip, motion,
                heat is { } c ? Hot(Temperatures.OfGpu(c)) : null, memoryText, memoryShare is { } level ? Hot(ReadingLevels.OfShare(level)) : null);
            _gpuBlock?.Set(idle ? null : gpu.Usage, idle ? null : gpu.DedicatedFraction, tip, motion);
            if (_gpuGraph is not null)
            {
                int count = gpu.Engines.Count;
                var columns = new GraphColumn[count];
                for (int i = 0; i < count; i++)
                {
                    var engine = gpu.Engines[i];
                    columns[i] = new GraphColumn(engine.Usage, null, _colors.Gpu, 0, "", GpuEngines.Short(engine.Kind),
                        Describe: () => GpuEngines.Label(engine.Kind) + " · " + MonitorFormat.Percent(engine.Usage) + "%");
                }
                _gpuGraph.Set(columns, motion);
            }
        }
        else
        {
            string reason = Loc.S("monitorgauges.no_reading") + snapshot.Gpu.Reason;
            _nextGpu = null;
            if (!cpuMain || _gridMode) _gpuGauge.Button = null;
            _gpuGauge.Set(null, "—", "", "", reason, motion);
            _gpuBlock?.Set(null, null, reason, motion);
            _gpuGraph?.Set([], motion);
        }

        if (_gridMode)
        {
            if (_cpuTrend && _cpuGauge is { } cpuTile) cpuTile.Trend = snapshot.CpuHistory;
            if (_gpuTrend && _gpuGauge is { } gpuTile) gpuTile.Trend = snapshot.GpuHistory;
        }
        else if ((cpuMain ? _cpuGauge : _gpuGauge) is { } large) large.Trend = cpuMain ? snapshot.CpuHistory : snapshot.GpuHistory;
        _memory?.Set(snapshot.Memory, motion);
        _network?.Set(snapshot.Network, snapshot.DownHistory, snapshot.UpHistory);
        _downloadCard?.Set(snapshot.Network, snapshot.DownHistory, snapshot.UpHistory);
        _uploadCard?.Set(snapshot.Network, snapshot.DownHistory, snapshot.UpHistory);
        _storage?.Set(snapshot.Storage, motion);
        foreach (var (letter, block) in _driveCards)
        {
            var found = Storage.Find(snapshot.Storage, letter);
            block.Set(found is { } volume ? [volume.Drive with { Volumes = [volume.Volume] }] : [], motion);
            SetGridDrivePresence(letter, found is not null);
        }
        _power?.Set(snapshot, motion);
        _frames?.Set(snapshot);
        _list?.Set(snapshot.Processes, _cores, motion);
        _processes = snapshot.Processes.OrDefault;
        if (_card is not null)
        {
            var sample = _processes?.For(_card.Id, _list?.Sort ?? ProcessSort.Cpu);
            if (sample is null) CloseCard(animate: true); else _card.Show(sample, _cores, _layout.Body, _layout.Caption, _processes!.GpuReadable);
        }
    }

    private string? Hot(MemoryLevel level) => level == MemoryLevel.Normal ? null : _colors.Level(level, Look.Tertiary);

    private static string TemperatureLine(CpuSample cpu, string temperature)
    {
        string cores = cpu.CoreTemperatures.Count == 0 ? ""
            : cpu.CoreTemperaturesAreCcds ? " · CCD " + string.Join(" / ", cpu.CoreTemperatures.Select(Temperatures.Format)) + "°C"
            : Loc.S("monitorview.cores") + Temperatures.Format(cpu.CoreTemperatures.Min()) + "–" + Temperatures.Format(cpu.CoreTemperatures.Max()) + "°C";
        return cpu.TemperatureSource switch
        {
            CpuTemperatureSource.Processor => Loc.S("monitorview.temperature_processor_sensors", temperature) + cores,
            CpuTemperatureSource.HwInfo => Loc.S("monitorview.temperature_hwinfo", temperature),
            CpuTemperatureSource.LibreHardwareMonitor => Loc.S("monitorview.temperature_librehardwaremonitor", temperature),
            _ => Loc.S("monitorview.temperature_acpi_thermal_zone_possibly_t", temperature, cpu.TemperatureZone)
        };
    }

    private void Open(ProcessSample sample, Rect row)
    {
        if (_list is null) return;
        if (_card?.Id == sample.Id) { CloseCard(animate: true); return; }
        CloseCard(animate: true);
        var card = new ProcessCard(_layout.Body, _layout.Caption, Look);
        card.Show(sample, _cores, _layout.Body, _layout.Caption, _processes?.GpuReadable ?? true);
        card.MouseLeftButtonUp += (_, e) => { e.Handled = true; CloseCard(animate: true); };
        card.Switched += () => CloseCard(animate: true);
        card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var origin = _list.TranslatePoint(new Point(row.X, row.Y), this);
        double width = card.DesiredSize.Width, height = card.DesiredSize.Height;
        double x = _layout.List == ListPlacement.Side ? origin.X - width - 12 : Math.Min(origin.X + 36, ActualWidth - width);
        double y = Math.Clamp(origin.Y + row.Height / 2 - height / 2, 0, Math.Max(0, ActualHeight - height));
        Canvas.SetLeft(card, Math.Max(0, x)); Canvas.SetTop(card, y);
        _overlay.Children.Add(card); _overlay.IsHitTestVisible = true;
        _card = card;
        card.Appear(_motion);
    }

    public void CloseCard(bool animate = false)
    {
        if (_card is not { } card) return;
        _overlay.IsHitTestVisible = false; _card = null;
        if (animate && _motion) card.Leave(() => _overlay.Children.Remove(card));
        else _overlay.Children.Remove(card);
    }

    public void SetSort(ProcessSort sort) => _list?.SetSort(sort, _motion);
}

internal static class MonitorCrossfade
{
    private const double Seconds = Eased.Seconds * .6;

    public static void Swap(Panel host, FrameworkElement next, FrameworkElement old, bool motion)
    {
        if (!motion || !host.Children.Contains(old)) { host.Children.Clear(); host.Children.Add(next); return; }
        var leaving = host.Children.OfType<UIElement>().Select(child => (Element: child, From: child.Opacity)).ToList();
        foreach (var (element, _) in leaving) { element.IsHitTestVisible = false; element.BeginAnimation(UIElement.OpacityProperty, null); }
        leaving = [.. leaving.Select(page => (page.Element, page.Element.Opacity))];
        next.Opacity = 0;
        host.Children.Add(next);
        var fade = new Eased(0, Seconds);
        fade.Set(1, true);
        Motion.Start(host, now =>
        {
            double t = Math.Clamp(fade.At(now), 0, 1);
            next.Opacity = t;
            foreach (var (element, from) in leaving) element.Opacity = from * (1 - t);
            if (fade.Moving(now)) return true;
            next.Opacity = 1;
            foreach (var (element, _) in leaving) host.Children.Remove(element);
            return false;
        });
    }
}
