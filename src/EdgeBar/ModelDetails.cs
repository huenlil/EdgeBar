using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private readonly HashSet<ProviderId> _modelApps = [];
    private readonly HashSet<ProviderId> _knownModelApps = [];
    private UsageDateRange? _customRange;
    private DateTime? _historyStart;
    private ScrollViewer? _modelScroll;
    private double _modelScrollOffset;
    private Window? _detailPopup;
    private bool _popupAtOnce;
    private bool _trendCost;
    private bool _trendHourly;
    private bool _modelChart;
    internal UsageDateRange ModelRange => _customRange ?? UsageDateRange.Recent(_days, DateTime.Today);

    private Button DetailLink(UIElement content, string name, Action click)
    {
        var button = new Button { Content = content, Style = (Style)FindResource("DetailLinkButton") };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    private void SynchronizeModelSelection(IReadOnlyList<ProviderId> apps)
    {
        bool all = _knownModelApps.SetEquals(_modelApps);
        var enabled = apps.ToHashSet();
        _modelApps.IntersectWith(enabled);
        if (all || _modelApps.Count == 0) _modelApps.UnionWith(enabled);
        _knownModelApps.Clear(); _knownModelApps.UnionWith(enabled);
    }

    internal void OpenModelDetails(ProviderId provider, int days)
    {
        if (!IsUsagePage && Settings.UsagePage) SelectPage(PanelPage.Usage, remember: false);
        _modelApps.Clear(); _modelApps.Add(provider);
        _knownModelApps.Clear(); _knownModelApps.UnionWith(Settings.StatisticsProviders);
        _usageHandover = _details ? Handover.Dissolve : Handover.Forward;
        _customRange = null; _historyStart = null; _days = days; _details = true; _trendHourly = days == 1;
        ResetModelScroll(); RenderUsage();
    }

    private void ResetModelScroll() { _modelScroll?.ScrollToTop(); _modelScroll = null; _modelScrollOffset = 0; }
    internal void ToggleModelApp(ProviderId provider)
    {
        if (!_modelApps.Contains(provider)) _modelApps.Add(provider);
        else if (_modelApps.Count > 1) _modelApps.Remove(provider);
        _usageHandover = Handover.Dissolve; ResetModelScroll(); RenderUsage();
    }
    internal void SelectModelPeriod(int days)
    {
        _ = UsageDateRange.Recent(days, DateTime.Today);
        _days = days; _customRange = null; _historyStart = null; _trendHourly = days == 1; _usageHandover = Handover.Dissolve; ResetModelScroll(); RenderUsage();
    }
    internal void SelectModelRange(UsageDateRange range)
    {
        if (range.End > DateTime.Today) throw new ArgumentException(Loc.S("modeldetails.the_end_date_cannot_be_later"));
        _customRange = range; _trendHourly = range.Start == range.End; _usageHandover = Handover.Dissolve; ResetModelScroll();
        var earliest = _historyStart ?? DateTime.Today.AddDays(-29);
        _historyStart = range.Start < DateTime.Today.AddDays(-29) ? range.Start : null;
        if (range.Start < earliest) _ = RefreshAsync();
        RenderUsage();
    }

    private string ModelPeriodLabel => _customRange is { } range ? $"{range.Start:MM-dd}–{range.End:MM-dd}" : PeriodName(_days);
    private static string PeriodName(int days) => days == 1 ? Loc.S("modeldetails.today") : Loc.S("modeldetails.days", days);

    private System.Windows.Controls.ToolTip? _backToolTip;
    private Button ModelAction(string text, string name, Action click, bool active = false, bool icon = false,
        string style = "ToolbarActionButton", double height = 24, bool toolTip = true, Func<TextBlock, UIElement>? content = null)
    {
        var label = UI.Centered(text, icon ? 14 : 12, Look.Secondary, font: icon ? Fonts.IconMdl2 : null);
        label.ClearValue(TextBlock.ForegroundProperty); label.ClearValue(TextBlock.FontWeightProperty);
        var button = new Button { Content = content is null ? label : content(label), Height = height, Padding = new Thickness(icon ? 6 : 9, 0, icon ? 6 : 9, 0),
            Style = (Style)FindResource(style), Tag = active ? "Selected" : null, ToolTip = toolTip ? name : null };
        if (style == "ToolbarActionButton") button.Resources["SegmentCorner"] = new CornerRadius(Look.Corner(6));
        AutomationProperties.SetName(button, name); button.Click += (_, _) => click(); return button;
    }

    private string StatisticsTheme(ProviderId id) => Settings.EnabledApps.FirstOrDefault(app => app.UsageSource == id) is { } app ? Look.AppTheme(app) : Look.DefaultAppColor(id);

    private FrameworkElement ModelApplicationFilter(IReadOnlyList<ProviderId> apps, int stage)
    {
        if (stage == 4)
            return ModelAction(Loc.S("modeldetails.apps", _modelApps.Count), Loc.S("modeldetails.filter_apps"), () => OpenModelApplications(apps), toolTip: false);
        var strip = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var app in apps)
        {
            var name = AppPresets.Name(app);
            var label = stage == 0 ? name : stage == 1 ? name.Length > 3 ? name[..3] + "…" : name : name[..1];
            UIElement Tab(TextBlock shown)
            {
                var reserve = UI.Centered(label, 12, Look.Secondary, FontWeights.SemiBold); reserve.Visibility = Visibility.Hidden;
                var text = new Grid { Children = { reserve, shown } };
                if (stage < 2) return text;
                var dot = new Ellipse { Width = 6, Height = 6, Fill = UI.Brush(StatisticsTheme(app)), Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
                return new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, text } };
            }
            var button = ModelAction(label, Loc.S("modeldetails.filter") + name, () => ToggleModelApp(app), _modelApps.Contains(app),
                style: "SegmentButton", height: 22, toolTip: false, content: Tab);
            button.Padding = new Thickness(stage >= 2 ? 5 : 8, 0, stage >= 2 ? 5 : 8, 0);
            strip.Children.Add(button);
        }
        return new Border { Child = strip, Background = UI.Brush(Look.Fill), CornerRadius = new CornerRadius(Look.Corner(6)), Padding = new Thickness(1) };
    }

    private Button ModelDateButton(bool iconOnly)
    {
        Button button = null!;
        button = ModelAction(iconOnly ? "\uE787" : ModelPeriodLabel, Loc.S("modeldatewindow.by_date"), () => OpenModelDates(button), _customRange is not null, iconOnly, toolTip: false);
        if (!iconOnly)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = UI.Centered("\uE787", 12, Look.Secondary, font: Fonts.IconMdl2);
            icon.Margin = new Thickness(0, 4.0 / 3, 0, 0); content.Children.Add(icon);
            var label = UI.Centered(_customRange is null ? Loc.S("modeldatewindow.by_date") : ModelPeriodLabel, 12, _customRange is null ? Look.Secondary : Look.Primary);
            label.Margin = new Thickness(6, 0, 0, 0); content.Children.Add(label); button.Content = content;
        }
        return button;
    }

    private double ModelToolbarRoom => Math.Max(0, ContentCanvas.Width - ModelToolbar.Margin.Left - ModelToolbar.Margin.Right - 36);
    private (bool Expanded, bool Compact, bool Tiny) ModelTiers =>
        (ContentCanvas.Width >= 600, ContentCanvas.Width < 640 || ContentCanvas.Height < 170, ContentCanvas.Height < 170);
    private ((bool Expanded, bool Compact, bool Tiny) Tiers, double Header)? _modelTiersBuilt;
    private (double Need, double Wider) _modelToolbarFits;

    private bool ModelDetailsFit()
    {
        double room = ModelToolbarRoom;
        return _modelTiersBuilt == (ModelTiers, PanelHeader.ToolbarFor(ContentCanvas.Height)) && room >= _modelToolbarFits.Need && room < _modelToolbarFits.Wider;
    }

    private void RenderModelToolbar(IReadOnlyList<ProviderId> apps)
    {
        ModelToolbar.ColumnDefinitions.Clear();
        ModelToolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        ModelToolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        ModelToolbar.ColumnDefinitions.Add(new ColumnDefinition());
        string chartName = _modelChart ? Loc.S("modeldetails.show_details") : Loc.S("modeldetails.show_chart");
        ModelChartButton.ToolTip = chartName; AutomationProperties.SetName(ModelChartButton, chartName);
        if (_modelChart) ModelChartButton.SetResourceReference(ForegroundProperty, "PanelPrimary"); else ModelChartButton.ClearValue(ForegroundProperty);
        var back = ModelAction("\uE76B", Loc.S("modeldetails.back_to_usage"), () => ShowModelDetails(false), icon: true);
        _backToolTip ??= UI.LeftwardToolTip(null!);
        _backToolTip.Content = back.ToolTip; back.ToolTip = _backToolTip;
        ModelToolbar.Children.Add(back);
        var filters = new Grid { Name = "ModelFilters", HorizontalAlignment = HorizontalAlignment.Left };
        for (int i = 0; i < 5; i++) filters.ColumnDefinitions.Add(new ColumnDefinition
        { Width = i % 2 == 0 ? GridLength.Auto : new GridLength(8) });
        Border Periods(double padding) => Segmented(new[] { 1, 7, 30 }.Select(days => new SegmentItem(PeriodName(days), PeriodName(days),
            _customRange is null && days == _days, () => SelectModelPeriod(days))).ToList(), 12, 22, padding, centerText: true, glide: "periods");
        var periods = Periods(7);
        FrameworkElement applications = null!; Button dates = null!;
        double available = ModelToolbarRoom;
        double need = 0, wider = double.PositiveInfinity;
        for (int stage = 0; stage <= 4; stage++)
        {
            applications = ModelApplicationFilter(apps, stage);
            dates = ModelDateButton(stage >= 3);
            if (stage == 4) periods = Periods(3);
            foreach (var element in new[] { applications, periods, dates }) element.Measure(new Size(double.PositiveInfinity, 28));
            double width = applications.DesiredSize.Width + periods.DesiredSize.Width + dates.DesiredSize.Width + 16;
            if (width <= available) { need = width; break; }
            wider = width;
            if (stage == 4)
                applications = ModelAction(Loc.S("modeldetails.apps_2"), Loc.S("modeldetails.filter_apps"), () => OpenModelApplications(apps), toolTip: false);
        }
        _modelToolbarFits = (need, wider);
        Grid.SetColumn(periods, 2); Grid.SetColumn(dates, 4);
        filters.Children.Add(applications); filters.Children.Add(periods); filters.Children.Add(dates);
        Grid.SetColumn(filters, 2); ModelToolbar.Children.Add(filters);
    }

    private void ModelChart_Click(object sender, RoutedEventArgs e)
    {
        _modelChart = !_modelChart; _usageHandover = Handover.Dissolve; RenderUsage();
    }

    private void OpenModelDates(FrameworkElement anchor)
    {
        var range = ModelRange;
        var popup = new ModelDateWindow(range, Look);
        void PreserveReturnArea() => _popupReturnArea = new Rect(popup.PointToScreen(new Point()), popup.PointToScreen(new Point(popup.ActualWidth, popup.ActualHeight)));
        popup.Applied += selected =>
        {
            PreserveReturnArea();
            SelectModelRange(selected);
        };
        popup.Cancelled += PreserveReturnArea;
        ShowModelPopup(popup, anchor);
    }

    private void OpenModelApplications(IReadOnlyList<ProviderId> apps)
    {
        var stack = new StackPanel();
        var popup = new Window { Title = Loc.S("modeldetails.filter_apps"), Width = 210, SizeToContent = SizeToContent.Height, WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, Topmost = true }; Look.Text(popup);
        foreach (var app in apps)
        {
            Button button = null!;
            button = ModelAction(AppPresets.Name(app), Loc.S("modeldetails.filter") + AppPresets.Name(app), () =>
            { ToggleModelApp(app); button.Tag = _modelApps.Contains(app) ? "Selected" : null; }, _modelApps.Contains(app), toolTip: false);
            button.Margin = new Thickness(0, 3, 0, 3); stack.Children.Add(button);
        }
        popup.Content = new Border { Child = stack, Background = UI.Brush(Look.Glass("popup")), CornerRadius = new CornerRadius(Look.Corner(10)), Padding = new Thickness(8), BorderBrush = UI.Brush(Look.Hex("popupBorder")), BorderThickness = new Thickness(1) };
        ShowModelPopup(popup, ModelToolbar);
    }

    private void ShowModelPopup(Window popup, FrameworkElement anchor)
    {
        if (_detailPopup is not null) { _detailPopup.Activate(); return; }
        _leave.Stop(); _popupReturnArea = null; _detailPopup = popup; popup.Owner = this;
        if (popup.Content is FrameworkElement scaled) UI.Scale(scaled, _scale);
        if (double.IsFinite(popup.Width)) popup.Width *= _scale;
        Look.GlassText(popup);
        var point = anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight));
        var transform = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        point = transform.Transform(point);
        var (_, panelWork, _) = Native.WindowsHost.MonitorScreen(MonitorHandle) ?? Native.WindowsHost.PrimaryScreen();
        var work = new Rect(transform.Transform(panelWork.TopLeft), transform.Transform(panelWork.BottomRight));
        popup.Left = Math.Clamp(point.X - popup.Width, work.Left, Math.Max(work.Left, work.Right - popup.Width)); popup.Top = point.Y + 3;
        popup.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { popup.Close(); SetExpanded(false, keyboard: true); e.Handled = true; } };
        bool closing = false, left = false;
        popup.Closing += (_, e) =>
        {
            closing = true; if (ReferenceEquals(_detailPopup, popup)) _detailPopup = null;
            if (left || _popupAtOnce || _app.Exiting || popup.Content is not UIElement content || !Animates) return;
            e.Cancel = true; left = true; popup.IsHitTestVisible = false;
            Soft.Leave(content, () => popup.Close());
            var fallback = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Soft.Quick + 250) };
            fallback.Tick += (_, _) => { fallback.Stop(); if (popup.IsLoaded) popup.Close(); };
            fallback.Start();
            RenderUsage();
        };
        popup.Deactivated += (_, _) => { if (!closing && popup.IsVisible) popup.Close(); };
        popup.Closed += (_, _) =>
        {
            if (ReferenceEquals(_detailPopup, popup)) _detailPopup = null;
            if (!left) RenderUsage();
            if (_expanded && !IsMouseOver) PointerChanged(false);
        };
        if (Animates && popup.Content is UIElement entering)
        {
            entering.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 0, TimeSpan.Zero));
            EventHandler? enter = null;
            enter = (_, _) => { popup.ContentRendered -= enter; if (!left && popup.IsVisible) Soft.Enter(entering); };
            popup.ContentRendered += enter;
        }
        popup.Show(); popup.Activate();
    }

    private readonly record struct TokenTotals(long Input, long CacheWrite, long CacheRead, long Output, long Total);

    private static TokenTotals SumTokens(IReadOnlyList<TokenEntry> entries)
    {
        long input = 0, write = 0, read = 0, output = 0, total = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            var t = entries[i];
            input += t.Input;
            write += t.CacheWrite + t.CacheWriteHour;
            read += t.CacheRead;
            output += t.Output;
            total += t.Total;
        }
        return new(input, write, read, output, total);
    }

    private static string TokenBreakdown(TokenTotals totals) =>
        Loc.S("modeldetails.input_cache_write_cache_read_output", totals.Input, totals.CacheWrite, totals.CacheRead, totals.Output, totals.Total);

    internal static void ClearModelDetailsStaticCaches()
    {
        TextWidths.Clear();
        ClearUsagePanelCaches();
    }

    private FrameworkElement PriceBreakdown(ModelUsageRow record, ProviderSnapshot? source)
    {
        var grid = new Grid();
        void Cell(string text, int row, int column, string? color = null, bool right = false, int span = 1, Thickness margin = default)
        {
            var block = new BrowserLabel { Text = text, TextAlignment = right ? TextAlignment.Right : TextAlignment.Left, Margin = margin };
            if (color is not null) block.Foreground = UI.Brush(color);
            Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
            while (grid.RowDefinitions.Count <= row) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(block, row); Grid.SetColumn(block, column); Grid.SetColumnSpan(block, span); grid.Children.Add(block);
        }
        var listed = source?.ListedPrices is { } prices && prices.TryGetValue(record.Entries[0].Model, out var own) ? own : null;
        bool shared = listed is null && source?.WeeklyShares == true && record.Entries.All(t => t.FittedCost || t.ReportedCostUsd is null);
        var recovery = listed is null && !shared && record.Entries.All(t => t.ReportedCostUsd is not null) ? Pricing.FromReported(record.Entries) : null;
        var derived = shared ? source!.WeeklyPrices : recovery?.Prices;
        var model = listed ?? (recovery is null && !shared ? _app.Prices.Match(record.Entries[0]) : null);
        var tiers = model?.Tiers.Where(t => t.MinimumPromptTokens > 0).ToArray() ?? [];
        var columns = derived is not null ? [derived] : model is null ? [] : tiers.Select(t => t.Prices).Prepend(model.Tiers.LastOrDefault(t => t.MinimumPromptTokens <= 0)?.Prices ?? model.Prices)
            .Select(prices => _app.Prices.Effective(model, prices)).ToArray();
        bool peak = derived is null && tiers.Length == 0 && model?.OffPeakPrices is not null;
        if (peak) columns = [.. columns, _app.Prices.Effective(model!, model!.OffPeakPrices!)];
        for (int i = 0; i <= columns.Length; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        int span = columns.Length + 1, line = 0;
        Cell($"{AppPresets.Name(record.Provider)} · {record.Model}", line++, 0, span: span, margin: new Thickness(0, 0, 0, 3));
        string[] headings = tiers.Length > 0 ? [.. Enumerable.Range(0, columns.Length).Select(i => i == 0 ? $"< {UI.Number(tiers[0].MinimumPromptTokens)}"
                : i < tiers.Length ? $"{UI.Number(tiers[i - 1].MinimumPromptTokens)}–{UI.Number(tiers[i].MinimumPromptTokens)}" : $"≥ {UI.Number(tiers[i - 1].MinimumPromptTokens)}")]
            : peak ? [Loc.S("modeldetails.peak"), Loc.S("modeldetails.off_peak")] : [];
        for (int i = 0; i < headings.Length; i++) Cell(headings[i], line, i + 1, Look.Secondary, true, margin: new Thickness(16, 0, 0, 0));
        if (headings.Length > 0) line++;
        (string Label, Func<TokenPrices, decimal?> Price)[] kinds =
        [
            (Loc.S("modeldetails.input"), p => p.Input), (Loc.S("modeldetails.output"), p => p.Output), (Loc.S("modeldetails.cache_write"), p => peak ? null : p.CacheWrite),
            (Loc.S("modeldetails.cache_write_1_hour"), p => p.CacheWriteHour == p.CacheWrite ? null : p.CacheWriteHour), (Loc.S("modeldetails.cache_read"), p => p.CacheRead),
        ];
        foreach (var (label, price) in kinds.Where(kind => columns.Any(prices => kind.Price(prices) is not null)))
        {
            Cell(label, line, 0, Look.Secondary);
            for (int i = 0; i < columns.Length; i++)
                Cell(price(columns[i]) is { } value ? "$" + (value * 1_000_000m).ToString("0.00####", System.Globalization.CultureInfo.InvariantCulture) : "—",
                    line, i + 1, right: true, margin: new Thickness(16, 0, 0, 0));
            line++;
        }
        string note = shared ? derived is null ? Loc.S("modeldetails.the_prices_have_not_been_worked")
            : Loc.S("modeldetails.usd_per_million_tokens_worked_out_2") : recovery switch
        {
            { Status: RecoveryStatus.Recovered } => Loc.S("modeldetails.usd_per_million_tokens_worked_out"),
            { Status: RecoveryStatus.TooFewRecords, Records: var count } => Loc.T($"所选时段只有 {count} 条记录，不足以推算单价",
                $"The selected period has only {Loc.Count(count, "record", "records")}, too few to work out the prices"),
            { Status: RecoveryStatus.Undetermined } => Loc.S("modeldetails.the_records_in_the_selected_period"),
            { Status: RecoveryStatus.Inconsistent } => Loc.S("modeldetails.the_amounts_of_the_records_do"),
            _ => model is null ? Loc.S("modeldetails.no_unit_price_was_found_for")
                : Loc.S("modeldetails.usd_per_million_tokens") + (listed is null ? "" : Loc.S("modeldetails.list_prices", AppPresets.Name(record.Provider)))
                    + (tiers.Length > 0 ? Loc.S("modeldetails.tiered_by_the_input_of_each") : peak ? Loc.S("modeldetails.deepseek_list_prices") : ""),
        };
        Cell(note, line++, 0, Look.Secondary, span: span, margin: new Thickness(0, columns.Length == 0 ? 0 : 3, 0, 0));
        if (peak) Cell(Pricing.PeakHours, line, 0, Look.Secondary, span: span);
        return grid;
    }

    private static readonly Dictionary<(string Text, string Font, double Size, int Weight), double> TextWidths = [];
    private static double ModelTextWidth(string text, double size, FontWeight weight)
    {
        var key = (text, UI.PanelFont.Source, size, weight.ToOpenTypeWeight());
        if (TextWidths.TryGetValue(key, out var width)) return width;
        if (TextWidths.Count >= 4096) TextWidths.Clear();
        var block = UI.Centered(text, size, "#FFFFFF", weight);
        block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return TextWidths[key] = Math.Ceiling(block.DesiredSize.Width);
    }

    private void RenderModels(IReadOnlyList<ProviderSnapshot> snapshots)
    {
        var result = ModelUsage.Filter(snapshots, _modelApps, ModelRange);
        var (expanded, compact, tiny) = ModelTiers;
        _modelTiersBuilt = ((expanded, compact, tiny), PanelHeader.ToolbarFor(ContentCanvas.Height));
        double font = tiny ? 11.5 : 12.5, rowHeight = tiny ? 22 : 27, headerHeight = tiny ? 18 : 22, totalHeight = tiny ? 24 : 29;
        double rowPadding = _modelChart ? 0 : tiny ? 4 : 6;
        double inset = (tiny ? 14 : 20) - rowPadding, gap = expanded ? 8 : 12;
        UsageContent.Margin = new Thickness(inset, 0, inset, tiny ? 8 : 10);
        bool incomplete = result.IncompleteProviders.Count > 0;
        TextBlock? Empty()
        {
            if (result.Rows.Count > 0) return null;
            var message = UI.Centered(incomplete ? Refreshing ? Loc.S("modeldetails.reading_the_selected_period") : Loc.S("modeldetails.usage_details_for_the_selected_apps")
                : Loc.S("modeldetails.no_usage_records_in_the_selected"), 12, Look.Tertiary);
            message.HorizontalAlignment = HorizontalAlignment.Center; message.VerticalAlignment = VerticalAlignment.Center; Grid.SetRow(message, 1);
            return message;
        }
        if (_modelChart)
        {
            var chart = ModelTrendChart(result, ModelRange);
            if (Empty() is { } none) chart.Children.Add(none);
            UsageContent.Children.Add(chart);
            return;
        }
        string[] FormatValues(TokenTotals t, CostSummary cost) => expanded
            ? [UI.Number(t.Input), UI.Number(t.CacheWrite), UI.Number(t.CacheRead), UI.Number(t.Output), UI.Number(t.Total), UI.Cost(cost)]
            : [UI.Number(t.Total), UI.Cost(cost)];

        void AttachLazyTip(FrameworkElement element, Func<object?> build)
        {
            element.ToolTip = "";
            bool built = false;
            element.ToolTipOpening += (_, e) =>
            {
                if (built) return;
                built = true;
                var content = build();
                if (content is null) { element.ToolTip = null; e.Handled = true; }
                else element.ToolTip = content;
            };
        }

        var grandTotals = SumTokens(result.Entries);
        var grandCost = _app.Prices.Summarize(result.Entries);
        var totals = FormatValues(grandTotals, grandCost);
        var restored = snapshots.Where(snapshot => snapshot.LastSeenAt is not null && snapshot.UsageAvailable && _modelApps.Contains(snapshot.Id)).ToList();
        var restoredIds = restored.Select(snapshot => snapshot.Id).ToHashSet();
        if (incomplete && result.Entries.Count == 0) totals = totals.Select(_ => "—").ToArray();
        double[] widths = expanded ? [compact ? 72 : 80, 0, ..Enumerable.Repeat(compact ? 52d : 56d, 4), compact ? 58 : 62, compact ? 64 : 78] : [84, 0, 84, 84];
        var rowTotals = new TokenTotals[result.Rows.Count];
        var values = new string[result.Rows.Count][];
        for (int i = 0; i < result.Rows.Count; i++)
        {
            var t = SumTokens(result.Rows[i].Entries);
            rowTotals[i] = t;
            values[i] = FormatValues(t, _app.Prices.Summarize(result.Rows[i].Entries));
        }
        var snapshotByProvider = new Dictionary<ProviderId, ProviderSnapshot>(snapshots.Count);
        foreach (var snap in snapshots) snapshotByProvider.TryAdd(snap.Id, snap);
        var headings = expanded
            ? new[] { Loc.S("modeldetails.input"), Loc.S("modeldetails.cache_write"), Loc.S("modeldetails.cache_read"), Loc.S("modeldetails.output"), Loc.S("modeldetails.total_tokens"), Loc.S("modeldetails.cost_usd") }
            : [Loc.S("modeldetails.total_tokens"), Loc.S("modeldetails.cost_usd")];
        for (int n = 0; n < totals.Length; n++)
        {
            widths[n + 2] = Math.Max(widths[n + 2], ModelTextWidth(headings[n], tiny ? 10 : 11, FontWeights.Normal));
            foreach (var value in values.Select(row => row[n]).Append(totals[n]))
                widths[n + 2] = Math.Max(widths[n + 2], ModelTextWidth(value, font, FontWeights.SemiBold));
        }
        var panel = new Grid { Name = "ModelTable" };
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(headerHeight + 1) });
        panel.RowDefinitions.Add(new RowDefinition()); panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(totalHeight + 1) });
        double figuresWidth = widths.Skip(2).Sum() + gap * (widths.Length - 3);
        (Grid Row, FrameworkElement[] Cells) Row(string app, string model, string[] numbers, bool header, bool total, ProviderId? provider = null)
        {
            double height = header ? headerHeight : total ? totalHeight : rowHeight;
            var row = new Grid { Height = height, Margin = new Thickness(rowPadding, 0, rowPadding, 0),
                Name = header ? "ModelHeader" : total ? "ModelTotal" : "ModelDataRow" };
            foreach (var width in new[] { new GridLength(widths[0]), new GridLength(gap), new GridLength(1, GridUnitType.Star), new GridLength(gap), new GridLength(figuresWidth) })
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            var figures = new Grid();
            for (int i = 2; i < widths.Length; i++)
            {
                if (i > 2) figures.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
                figures.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[i]) });
            }
            Grid.SetColumn(figures, 4); row.Children.Add(figures);
            string[] labels = [app, model, ..numbers];
            var cells = new FrameworkElement[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                var text = UI.Centered(labels[i], header ? tiny ? 10 : 11 : font,
                    header || total && i < 2 ? Look.Tertiary : i == 1 || i >= 2 && i < widths.Length - 2 && !total ? Look.Secondary : Look.Primary,
                    !header && (total && i >= 2 || !total && i == 0 || i == widths.Length - 1) ? FontWeights.SemiBold : FontWeights.Normal);
                text.TextAlignment = i >= 2 ? TextAlignment.Right : TextAlignment.Left;
                FrameworkElement cell = text;
                if (i == 0 && provider is { } id)
                {
                    cell = new CapDot(text, UI.Brush(StatisticsTheme(id)), 7, 13);
                    text.ToolTip = labels[i];
                    text.ToolTipOpening += (_, e) => { if (!UI.IsCut(text)) e.Handled = true; };
                }
                cells[i] = cell;
                if (i < 2) { Grid.SetColumn(cell, i * 2); row.Children.Add(cell); }
                else { Grid.SetColumn(cell, (i - 2) * 2); figures.Children.Add(cell); }
            }
            return (row, cells);
        }
        panel.Children.Add(new Border { Child = Row(Loc.S("modeldetails.app"), Loc.S("modeldetails.model"), headings, true, false).Row, BorderBrush = UI.Brush(Look.Hairline), BorderThickness = new Thickness(0, 0, 0, 1) });
        var list = new RowsInView();
        for (int i = 0; i < result.Rows.Count; i++)
        {
            var record = result.Rows[i];
            var rowTotal = rowTotals[i];
            var sourceSnapshot = snapshotByProvider.GetValueOrDefault(record.Provider);
            var (row, cells) = Row(AppPresets.Name(record.Provider), record.Model, values[i], false, false, record.Provider);
            AttachLazyTip(cells[1], () => PriceBreakdown(record, sourceSnapshot));
            if (expanded)
            {
                AttachLazyTip(cells[2], () => rowTotal.Input.ToString("N0"));
                AttachLazyTip(cells[3], () => rowTotal.CacheWrite.ToString("N0"));
                AttachLazyTip(cells[4], () => rowTotal.CacheRead.ToString("N0"));
                AttachLazyTip(cells[5], () => rowTotal.Output.ToString("N0"));
                AttachLazyTip(cells[6], () => rowTotal.Total.ToString("N0"));
            }
            else
            {
                AttachLazyTip(cells[2], () => TokenBreakdown(rowTotal));
            }
            double divider = i > 0 ? 1 : 0;
            var item = new Border { Child = row, Height = rowHeight + divider, Background = Brushes.Transparent, BorderBrush = UI.Brush(Look.Hex("rowDivider")), BorderThickness = new Thickness(0, divider, 0, 0) };
            item.MouseEnter += (_, _) => item.Background = UI.Brush(Look.Hex("rowHover")); item.MouseLeave += (_, _) => item.Background = Brushes.Transparent;
            if (restoredIds.Contains(record.Provider)) row.Opacity = UsageLastSeen.Dimmed;
            list.Children.Add(item);
        }
        var scroll = new ScrollViewer { Content = list, Style = (Style)FindResource("ModelScrollViewer"), Focusable = true, FocusVisualStyle = null };
        _modelScroll = scroll;
        var offset = _modelScrollOffset;
        scroll.Loaded += (_, _) => scroll.ScrollToVerticalOffset(offset);
        Grid.SetRow(scroll, 1); panel.Children.Add(scroll);
        if (Empty() is { } empty) panel.Children.Add(empty);
        string selected = _modelApps.SetEquals(Settings.StatisticsProviders) ? Loc.S("common.all") : _modelApps.Count == 1 ? AppPresets.Name(_modelApps.Single()) : Loc.T($"{_modelApps.Count} 个应用", Loc.Count(_modelApps.Count, "app", "apps"));
        string summary = $"{selected} · {ModelPeriodLabel} · " + Loc.T($"{result.Rows.Count} 项", Loc.Count(result.Rows.Count, "item", "items"));
        var (totalRow, totalCells) = Row(incomplete ? Loc.S("modeldetails.known_total") : Loc.S("modeldetails.total"), summary, totals, false, true);
        string missing = incomplete ? Loc.S("modeldetails.some_details_are_not_fully_read") + string.Join(Loc.S("common.text_4"), result.IncompleteProviders.Select(AppPresets.Name)) : "";
        string? totalTip = incomplete ? missing : null;
        if (restored.Count > 0)
            totalTip = (totalTip is null ? "" : totalTip + "\n") + string.Join("\n", restored.Select(snapshot => AppPresets.Name(snapshot.Id) + " · " + snapshot.UsageNote));
        totalRow.ToolTip = totalTip;
        totalCells[0].ToolTip = totalTip;
        totalCells[1].ToolTip = totalTip;
        if (incomplete && result.Entries.Count == 0)
        {
            for (int column = 2; column < totalCells.Length; column++) totalCells[column].ToolTip = missing;
        }
        else
        {
            if (expanded)
            {
                AttachLazyTip(totalCells[2], () => grandTotals.Input.ToString("N0"));
                AttachLazyTip(totalCells[3], () => grandTotals.CacheWrite.ToString("N0"));
                AttachLazyTip(totalCells[4], () => grandTotals.CacheRead.ToString("N0"));
                AttachLazyTip(totalCells[5], () => grandTotals.Output.ToString("N0"));
                AttachLazyTip(totalCells[6], () => grandTotals.Total.ToString("N0"));
            }
            else
            {
                AttachLazyTip(totalCells[2], () => TokenBreakdown(grandTotals));
            }
            AttachLazyTip(totalCells[^1], () =>
            {
                var note = UI.CostNote(grandCost, _app.Prices);
                return incomplete && result.Entries.Count > 0 ? (note is not null ? note + "\n" + missing : missing) : note;
            });
        }
        if (restored.Count > 0) totalRow.Opacity = UsageLastSeen.Dimmed;
        var footer = new Border { Child = totalRow, BorderBrush = UI.Brush(Look.Outline), BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetRow(footer, 2); panel.Children.Add(footer);
        UsageContent.Children.Add(panel);
    }

    private Grid ModelTrendChart(ModelUsageResult result, UsageDateRange range)
    {
        var series = Settings.StatisticsProviders.Where(_modelApps.Contains).Select(id => new UsageTrendSeries(AppPresets.Name(id), StatisticsTheme(id),
            UsageTrend.Points(result.Rows.Where(row => row.Provider == id).SelectMany(row => row.Entries), range, _trendHourly, list => _app.Prices.Summarize(list)))).ToList();
        var totals = UsageTrend.Sum([.. series.Select(s => s.Points)]);
        var (peakTokens, peakCost, unpriced) = UsageTrend.Peak(totals);
        string amount = UI.Amount(new CostSummary(peakCost, peakCost > 0 ? 1 : 0, 0, 0));
        string peak = _trendCost
            ? unpriced == 0 ? Loc.S("modeldetails.peak_2", amount)
                : peakCost > 0 ? Loc.S("modeldetails.known_peak", amount)
                : Loc.S("modeldetails.peak_unknown")
            : Loc.S("modeldetails.peak_2", UI.Number(peakTokens));
        var head = new Grid { Margin = new Thickness(0, 2, 0, 6) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = UI.Centered(Loc.S("modeldetails.usage_trend"), 11, Look.Tertiary);
        title.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(title);
        var scale = UI.Centered(peak, 11, Look.Secondary);
        scale.HorizontalAlignment = HorizontalAlignment.Left; scale.VerticalAlignment = VerticalAlignment.Center;
        scale.Margin = new Thickness(10, 0, 8, 0); Grid.SetColumn(scale, 1); head.Children.Add(scale);
        var toggle = Segmented(
        [
            new(Loc.S("modeldetails.tokens"), Loc.S("modeldetails.by_tokens"), !_trendCost, () => { _trendCost = false; _usageHandover = Handover.Dissolve; RenderUsage(); }),
            new(Loc.S("modeldetails.cost"), Loc.S("modeldetails.by_cost"), _trendCost, () => { _trendCost = true; _usageHandover = Handover.Dissolve; RenderUsage(); }),
        ], 11, 20, 8, centerText: true, glide: "trend");
        Grid.SetColumn(toggle, 4); head.Children.Add(toggle);
        var step = Segmented(
        [
            new(Loc.S("modeldetails.day"), Loc.S("modeldetails.by_day"), !_trendHourly, () => { _trendHourly = false; _usageHandover = Handover.Dissolve; RenderUsage(); }),
            new(Loc.S("modeldetails.hour"), Loc.S("modeldetails.by_hour"), _trendHourly, () => { _trendHourly = true; _usageHandover = Handover.Dissolve; RenderUsage(); }),
        ], 11, 20, 8, centerText: true, glide: "trend-step");
        Grid.SetColumn(step, 2); head.Children.Add(step);
        var graph = new UsageTrendGraph(series, totals, _trendCost, _trendHourly);
        Grid.SetRow(graph, 1);
        var block = new Grid { Name = "ModelChart" };
        block.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        block.RowDefinitions.Add(new RowDefinition());
        block.Children.Add(head);
        block.Children.Add(graph);
        return block;
    }
}

internal static class ModelDetails
{
    internal static void ClearStaticCaches() => MainWindow.ClearModelDetailsStaticCaches();
}
