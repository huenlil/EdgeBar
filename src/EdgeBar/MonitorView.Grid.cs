using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

internal sealed partial class MonitorView
{
    private readonly bool _gridMode;
    private ScrollViewer? _gridScroll;
    private Grid? _gridSurface;
    private readonly Dictionary<string, TextBlock> _gridMissingDrives = new(StringComparer.OrdinalIgnoreCase);
    private bool _cpuTrend, _gpuTrend;

    public MonitorView(IReadOnlyList<ExpandedGridTile> tiles, int columns, MonitorLayout layout, MonitorColors colors, MonitorMain main, ProcessSort sort,
        Action<ProcessSort> sortChanged, Action<bool> hold, Action<GpuSample> gpuChanged, bool temperatures,
        PowerOptions power, CoreDisplay coreDisplay = CoreDisplay.Auto, bool free = false, int matrixColumns = 0,
        FrameworkElement? emptyMessage = null)
    {
        _gridMode = true;
        _layout = layout;
        _colors = colors;
        _main = main;
        _temperatures = temperatures;
        ClipToBounds = true;

        if (tiles.Count == 0)
        {
            if (emptyMessage is not null) Children.Add(emptyMessage);
            return;
        }

        int rowCount = Math.Max(1, tiles.Max(tile => tile.Row + tile.Rows));
        var surface = _gridSurface = new Grid { ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Center };
        for (int column = 0; column < columns; column++)
            surface.ColumnDefinitions.Add(new ColumnDefinition());
        double rowHeight = Math.Max(34, Math.Ceiling(layout.Figure * 1.4) + 6), leastHeight = Math.Max(26, Math.Ceiling(layout.Figure * 1.4) + 4);
        for (int row = 0; row < rowCount; row++)
            surface.RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowHeight) });
        surface.Height = rowCount * rowHeight;
        surface.VerticalAlignment = VerticalAlignment.Center;

        foreach (var tile in tiles)
        {
            var reading = GridReading(tile, layout, colors, sort, sortChanged, hold, gpuChanged, temperatures,
                power, coreDisplay, free, matrixColumns);
            if (tile.Item is not (ExpandedItem.Cpu or ExpandedItem.Gpu or ExpandedItem.Processes))
                reading.VerticalAlignment = VerticalAlignment.Center;
            var frame = new Border
            {
                Child = reading,
                BorderThickness = new Thickness(0),
                ClipToBounds = true,
                Margin = new Thickness(2),
                Padding = new Thickness(5, 0, 5, 0)
            };
            Grid.SetRow(frame, tile.Row);
            Grid.SetColumn(frame, tile.Column);
            Grid.SetRowSpan(frame, tile.Rows);
            Grid.SetColumnSpan(frame, tile.Columns);
            surface.Children.Add(frame);
        }

        var scroll = _gridScroll = new ScrollViewer
        {
            Content = surface,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            PanningMode = PanningMode.VerticalOnly,
            Focusable = true,
            ClipToBounds = true
        };
        scroll.AddHandler(MouseWheelEvent, new MouseWheelEventHandler((_, e) =>
        {
            if (scroll.ScrollableHeight < 1) e.Handled = false;
        }), true);
        scroll.ScrollChanged += (_, e) =>
        {
            if (e.VerticalChange != 0) CloseCard();
        };
        scroll.SizeChanged += (_, _) =>
        {
            double height = Math.Clamp(Math.Floor(scroll.ActualHeight / rowCount), leastHeight, rowHeight);
            foreach (var row in surface.RowDefinitions) row.Height = new GridLength(height);
            surface.Height = rowCount * height;
            surface.Width = Math.Max(0, scroll.ActualWidth * columns / ExpandedGrid.ColumnCount);
        };
        AutomationProperties.SetName(scroll, Loc.S("monitorview_grid.expanded_monitor_grid"));
        Children.Add(scroll);
        SetColumnSpan(_overlay, columns);
        Children.Add(_overlay);
    }

    private FrameworkElement GridReading(ExpandedGridTile tile, MonitorLayout layout, MonitorColors colors, ProcessSort sort,
        Action<ProcessSort> sortChanged, Action<bool> hold, Action<GpuSample> gpuChanged, bool temperatures,
        PowerOptions power, CoreDisplay coreDisplay, bool free, int matrixColumns)
    {
        switch (tile.Item)
        {
            case ExpandedItem.Cpu:
            {
                var content = GaugeTile(cpu: true, tile.Columns, tile.Rows, layout, colors, coreDisplay, matrixColumns, gpuChanged);
                return content;
            }
            case ExpandedItem.Gpu:
                return GaugeTile(cpu: false, tile.Columns, tile.Rows, layout, colors, coreDisplay, matrixColumns, gpuChanged);
            case ExpandedItem.Memory:
                return _memory = new MemoryBlock(colors, compact: tile.Rows < 2, layout.Body, layout.Caption, free)
                { VerticalAlignment = VerticalAlignment.Top };
            case ExpandedItem.Download:
                return _downloadCard = new NetworkBlock(colors, MetricsMode.Lines, layout.Body, layout.Caption, download: true, upload: false, steady: true)
                { VerticalAlignment = VerticalAlignment.Top };
            case ExpandedItem.Upload:
                return _uploadCard = new NetworkBlock(colors, MetricsMode.Lines, layout.Body, layout.Caption, download: false, upload: true, steady: true)
                { VerticalAlignment = VerticalAlignment.Top };
            case ExpandedItem.Frames:
                return _frames = new FramesBlock(colors[MonitorRole.Frames], layout.Body, layout.Caption, layout.StorageRow)
                { VerticalAlignment = VerticalAlignment.Top };
            case ExpandedItem.Storage when tile.Letter is { } letter:
            {
                var drive = new StorageBlock(colors, layout.Body, layout.Caption, layout.StorageRow, 1, 1, free, alignCardBaseline: true, temperatures: temperatures)
                { VerticalAlignment = VerticalAlignment.Top };
                _driveCards.Add((letter, drive));
                var host = new Grid();
                host.Children.Add(drive);
                var missing = new BrowserLabel
                {
                    Text = Loc.S("monitorview_grid.no_drive_reading", letter),
                    FontSize = layout.Caption,
                    Foreground = UI.Brush(Look.Tertiary),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                };
                _gridMissingDrives[letter] = missing;
                host.Children.Add(missing);
                return host;
            }
            case ExpandedItem.Power:
                return _power = new PowerBlock(colors, power, layout.Body, layout.Caption, layout.StorageRow)
                { VerticalAlignment = VerticalAlignment.Top };
            case ExpandedItem.Processes:
                _list = new ProcessListView(layout, sort, sortChanged, hold, Open);
                return _list!;
            default:
                return new BrowserLabel { Text = Loc.S("common.no_reading"), Foreground = UI.Brush(Look.Tertiary),
                    FontSize = layout.Caption, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }
    }

    private FrameworkElement GaugeTile(bool cpu, int columns, int rows, MonitorLayout layout, MonitorColors colors, CoreDisplay coreDisplay,
        int matrixColumns, Action<GpuSample> gpuChanged)
    {
        bool graph = rows >= 2;
        var content = new Grid();
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (columns >= 2 && !graph) { if (cpu) _cpuTrend = true; else _gpuTrend = true; }
        if (!graph) content.VerticalAlignment = VerticalAlignment.Center;
        if (graph)
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 16 });

        if (cpu)
        {
            var gauge = _cpuGauge = new FigureGauge("C", colors.Performance, layout.Figure, layout.Caption);
            gauge.VerticalAlignment = VerticalAlignment.Top;
            content.Children.Add(gauge);
            if (graph)
            {
                var cores = _cpuGraph = new ColumnGraph(double.PositiveInfinity, layout.Caption, labels: false,
                    name: Loc.S("monitorview_grid.cpu_usage_by_core"), display: coreDisplay, matrixColumns: matrixColumns, fill: true)
                { Margin = new Thickness(0, 4, 0, 2) };
                Grid.SetRow(cores, 1);
                content.Children.Add(cores);
            }
        }
        else
        {
            var gauge = _gpuGauge = new FigureGauge("G", colors.Gpu, layout.Figure, layout.Caption);
            gauge.VerticalAlignment = VerticalAlignment.Top;
            gauge.Clicked += () => { if (_nextGpu is { } next) gpuChanged(next); };
            content.Children.Add(gauge);
            if (graph && columns < 2)
            {
                var block = _gpuBlock = new BlockGauge(colors.Gpu, "", layout.Caption) { Margin = new Thickness(0, 4, 0, 2), Cursor = null, IsHitTestVisible = false };
                Grid.SetRow(block, 1);
                content.Children.Add(block);
            }
            else if (graph)
            {
                var engines = _gpuGraph = new ColumnGraph(EngineColumn, layout.Caption, labels: !layout.CompactMetrics, gap: 6,
                    name: Loc.S("monitorview_grid.gpu_usage_by_engine"))
                { Margin = new Thickness(0, 4, 0, 2) };
                Grid.SetRow(engines, 1);
                content.Children.Add(engines);
            }
        }
        return content;
    }

    public void KeepGridScrollFrom(MonitorView previous)
    {
        var scroll = _gridScroll;
        if (scroll is null || previous._gridScroll is not { } old || old.VerticalOffset <= 0) return;
        double offset = old.VerticalOffset;
        RoutedEventHandler? restore = null;
        restore = (_, _) =>
        {
            scroll.Loaded -= restore;
            scroll.ScrollToVerticalOffset(Math.Min(offset, scroll.ScrollableHeight));
        };
        scroll.Loaded += restore;
    }

    private void SetGridDrivePresence(string letter, bool present)
    {
        if (_gridMissingDrives.TryGetValue(letter, out var placeholder))
            placeholder.Visibility = present ? Visibility.Collapsed : Visibility.Visible;
    }
}
