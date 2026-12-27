using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    internal void ShowModelDetails(bool details)
    {
        if (!IsUsagePage && Settings.UsagePage) SelectPage(PanelPage.Usage, remember: false);
        bool wanted = details && Settings.UsagePage && Settings.StatisticsProviders.Count > 0;
        if (wanted != _details) _usageHandover = wanted ? Handover.Forward : Handover.Back;
        _details = wanted;
        bool closedPopup = false;
        if (_detailPopup is { } popup) { _popupAtOnce = true; try { popup.Close(); closedPopup = true; } finally { _popupAtOnce = false; } }
        if (!closedPopup || _usageDirty || _usageHandover != Handover.None) RenderUsage();
    }

    private const double ColumnTopInset = 2, EdgeInset = 6;

    private enum Tier { Grand, Roomy, Default, Dense, Compact, Tiny }
    internal sealed record SegmentItem(string Text, string Name, bool Active, Action Select, string? Tip = null);
    private sealed record QuotaView(List<UsageMetric> Quotas, int Pages, int Page, int Slots);

    private sealed record Layout(Tier Tier, double Name, double Number, double Label, double Reset, double Foot, double Plan, double Segment,
        double Head, double LabelRow, double QuotaGap, double RowGap, double Track, double ColumnPad, double FootTop, double FootBottom, double Bottom, bool Footer, bool UsedWord)
    {
        public static Layout For(Tier tier) => tier switch
        {
            Tier.Grand => new(tier, 20, 40, 15, 13, 14.5, 12.5, 12, 32, 20, 26, 8, 8, 24, 10, 8, 20, true, true),
            Tier.Roomy => new(tier, 18, 30, 14, 12.5, 14, 12, 12, 28, 18, 16, 6, 6, 20, 8, 7, 18, true, true),
            Tier.Default => new(tier, 17, 20, 12, 11, 12, 11, 10.5, 28, 16, 10, 4, 4, 14, 8, 7, 16, true, true),
            Tier.Dense => new(tier, 16, 18, 11.5, 10.5, 11, 10.5, 10.5, 26, 15, 8, 3, 4, 10, 6, 5, 14, true, true),
            Tier.Compact => new(tier, 16, 16, 11, 10, 11, 10, 9.5, 24, 13, 4, 2, 3, 10, 0, 0, 12, false, true),
            _ => new(tier, 14, 15, 10.5, 10, 10, 9.5, 9.5, 20, 13, 4, 2, 3, 8, 0, 0, 10, false, false)
        };
        public double CaptionWidth => Math.Ceiling(Foot * (Loc.IsEnglish ? 3.7 : 2.7));
        public Layout Wide() => this with
        {
            Name = Math.Max(Name, 17), Number = Math.Max(Number, 30), Label = Math.Max(Label, 13), Reset = Math.Max(Reset, 12),
            Foot = Math.Max(Foot, 13), LabelRow = Math.Max(LabelRow, 18), RowGap = Math.Max(RowGap, 6)
        };
        public double NumberRow => Math.Ceiling(Number * 1.2);
        public double FootRow => Math.Ceiling(Foot * 1.5);
        public double QuotaHeight => LabelRow + RowGap + NumberRow + RowGap + Track;
        public double FooterHeight(bool inline) => Footer ? FootTop + 1 + FootBottom + (inline ? 1 : 2) * FootRow : 0;
        public double Required(int slots, bool inline) => Head + slots * QuotaHeight + Math.Max(0, slots - 1) * QuotaGap + FooterHeight(inline);
    }

    private PanelHeader UnfittedHeader(double panelHeight) =>
        _details ? PanelHeader.ForPanel(panelHeight) : PanelHeader.For(ColumnsTop(panelHeight), EdgeInset + Layout.For(panelHeight < 150 ? Tier.Tiny : Tier.Default).ColumnPad);

    private double ColumnsTop(double panelHeight)
    {
        var shared = SharedHeader();
        return shared.SwitchTop + shared.SwitchHeight + (panelHeight < 150 ? 4 : 6);
    }

    private sealed record ColumnFit(IReadOnlyList<DashboardColumn> Columns, Layout Layout, bool Inline, bool Wide, int Count,
        int PageSize, double ColumnWidth, List<QuotaView> Views, double Top)
    {
        public string Form { get; } = $"{Layout.Tier}|{Layout.Footer}|{Layout.Name}|{Inline}|{Wide}|{Count}";
    }

    private ColumnFit? FitColumns()
    {
        if (_details || !Settings.UsagePage) return null;
        var columns = DashboardUsage.Columns(Settings, Snapshots);
        if (columns.Count == 0) return null;
        double width = ContentCanvas.Width, height = ContentCanvas.Height;
        int pageSize = Math.Max(1, (int)((width - 40) / AppPresets.MinimumColumnWidth));
        int count = Math.Min(columns.Count, pageSize);
        double columnWidth = (width - EdgeInset * 2) / count;
        var views = columns.Select(x => Quotas(x.Entry, x.Quota)).ToList();
        double top = ColumnsTop(height);
        var (layout, inline, wide) = Fit(count, views.Max(view => view.Slots), columnWidth, height, top, columns.Any(c => c.Usage is not null));
        return new ColumnFit(columns, layout, inline, wide, count, pageSize, columnWidth, views, top);
    }

    private static (Layout Layout, bool Inline, bool Wide) Fit(int count, int slots, double columnWidth, double panelHeight, double top, bool footerAllowed)
    {
        bool wide = count == 1 && columnWidth >= 480 && slots <= 2;
        var byWidth = columnWidth >= 220 ? Tier.Default : columnWidth >= 170 ? Tier.Dense : Tier.Compact;
        var start = panelHeight < 150 ? Tier.Tiny : panelHeight >= 350 && columnWidth >= 340 ? Tier.Grand : panelHeight >= 290 && columnWidth >= 260 ? Tier.Roomy : byWidth;
        for (var tier = start; tier <= Tier.Tiny; tier++)
        {
            var layout = Layout.For(tier); if (wide) layout = layout.Wide();
            bool inline = columnWidth >= (tier == Tier.Grand ? 440 : tier == Tier.Roomy ? 400 : tier == Tier.Default ? 340 : 300) && count <= 2;
            double available = panelHeight - top - layout.Bottom - ColumnTopInset;
            var candidates = !footerAllowed || panelHeight < 200 ? [layout with { Footer = false }]
                : layout.Footer ? new[] { layout } : [layout with { Footer = true, FootTop = 4, FootBottom = 3 },
                    layout with { Footer = true, FootTop = 4, FootBottom = 3, Name = Math.Min(layout.Name, 14), Head = Math.Min(layout.Head, 22) }, layout];
            foreach (var candidate in candidates)
                if (candidate.Required(wide ? 1 : slots, inline) <= available) return (candidate, inline, wide);
        }
        return (Layout.For(Tier.Tiny) with { Footer = false }, false, wide);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ProviderSnapshot, Dictionary<(int Days, DateTime Start), List<TokenEntry>>> EntryFilters = new();
    private static List<TokenEntry> Entries(ProviderSnapshot snapshot, int days)
    {
        var start = DateTime.Now.Date.AddDays(1 - days);
        var filters = EntryFilters.GetOrCreateValue(snapshot);
        if (filters.TryGetValue((days, start), out var kept)) return kept;
        if (filters.Count >= 4) filters.Clear();
        return filters[(days, start)] = snapshot.Entries.Where(x => x.Time.LocalDateTime >= start).ToList();
    }

    internal void RefreshStatus()
    {
        RenderSyncButton();
        RenderPageSwitch();
        ClockLabel.Text = DateTime.Now.ToString("HH:mm");
        var updates = _app.Updates;
        SettingsButton.ToolTip = updates.NoticeVersion is { } version ? Loc.S("usagepanel.version_is_available", version)
            : updates.UpdatedFrom is not null ? Loc.S("usagepanel.updated_to_click_to_see_what", updates.CurrentVersion) : null;
    }

    private Handover _usageHandover;
    private string _usageForm = "";
    private Guid? _flippedColumn;
    private UsageBuild? _usageBuilt;
    private bool _usageDirty;
    private PanelHeader _usageHeaderBuilt = PanelHeader.For(36, 20);
    private abstract record UsageBuild;
    private sealed record ColumnsUsageBuild(string Form, object Snapshots, object Settings, int ApplicationPage, string QuotaPages, int Theme, string Language, long Minute, double Dpi, double Scale) : UsageBuild;
    private sealed record ModelDetailsBuild(object Snapshots, object Settings, UsageDateRange Range, string Apps, bool Chart, bool TrendCost, bool TrendHourly,
        (bool Expanded, bool Compact, bool Tiny) Tiers, double Header, int Theme, string Language, bool Refreshing, bool FirstReadEnded) : UsageBuild;

    private UsageBuild? CurrentBuild(ColumnFit? fit)
    {
        if (_details && Settings.UsagePage && Settings.StatisticsProviders.Count > 0)
        {
            var apps = string.Join(",", _modelApps.Order());
            return new ModelDetailsBuild(Snapshots, Settings, ModelRange, apps, _modelChart, _trendCost, _trendHourly,
                ModelTiers, PanelHeader.ToolbarFor(ContentCanvas.Height), Look.Generation, Loc.Language, Refreshing, _firstReadEnded);
        }
        if (fit is null) return null;
        return new ColumnsUsageBuild(fit.Form, Snapshots, Settings, _applicationPage,
            string.Join(",", _quotaPages.OrderBy(page => page.Key).Select(page => $"{page.Key:N}:{page.Value}")), Look.Generation, Loc.Language,
            DateTime.Now.Ticks / TimeSpan.TicksPerMinute, VisualTreeHelper.GetDpi(this).DpiScaleY, _scale);
    }

    internal void OnUsagePageExpanded()
    {
        if (_usageDirty || UsageContent.Children.Count == 0)
        {
            _usageDirty = false;
            RenderUsage();
        }
        else RenderSyncButton();
    }

    internal void ReleaseUsagePageState()
    {
        StopSyncRing();
        _modelTiersBuilt = null;
        _modelToolbarFits = default;
        _backToolTip = null;
        _usageBuilt = null;
        _usageForm = "";
        _modelScroll = null;
        _usageDirty = true;
        ModelToolbar.Children.Clear();
        UsageContent.Children.Clear();
        ApplicationPages.Children.Clear();
        ApplicationPages.Visibility = Visibility.Collapsed;
    }

    internal static void ClearUsagePanelCaches()
    {
        SegmentFills.Clear();
        EntryFilters.Clear();
    }

    public void RenderUsage() => RenderUsage(resizingColumns: false);
    private void RenderUsage(bool resizingColumns)
    {
        if (UsageContent is null) return;
        if (IsWeatherPage) { RenderWeather(); return; }
        if (CurrentPage == PanelPage.Notices) { RenderNoticesPage(); return; }
        if (IsMusicPage) { RenderMusic(); return; }
        if (IsMonitorPage) { RenderMonitor(); return; }
        if (IsShelfPage) { RenderShelf(lazy: true); return; }
        if (CurrentPage == PanelPage.Devices) { RenderDevices(); return; }
        if (CurrentPage == PanelPage.Agenda) { RenderAgendaPage(); return; }
        if (CurrentPage == PanelPage.Dock) { RenderDockPage(); return; }
        if (!_expanded && !_preview)
        {
            _usageDirty = true;
            StopSyncRing();
            return;
        }
        _usageDirty = false;
        var fit = FitColumns();
        var build = CurrentBuild(fit);
        bool cacheHit = build is not null && Equals(build, _usageBuilt) && (!_details || ModelDetailsFit());
        if (resizingColumns && cacheHit) return;
        bool shown = UsageContent.IsVisible && _expanded && !_preview;
        ShowPageContent(PanelPage.Usage);
        if (!Settings.UsagePage || Settings.StatisticsProviders.Count == 0) _details = false;
        RefreshStatus();
        if (_detailPopup is not null) { _flippedColumn = null; return; }
        if (cacheHit && _usageHandover == Handover.None && UsageContent.Children.Count > 0)
        {
            ApplyPageHeader(_usageHeaderBuilt);
            ClockLabel.Visibility = _details ? Visibility.Collapsed : Visibility.Visible;
            ModelToolbar.Visibility = _details ? Visibility.Visible : Visibility.Collapsed;
            ApplicationPages.Visibility = !_details && ApplicationPages.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        var motion = _usageHandover; _usageHandover = Handover.None;
        string form = _usageForm;
        _handover.Hold(UsageContent);
        RenderUsagePage(fit);
        _usageBuilt = build; _usageHeaderBuilt = _header;
        if (motion == Handover.None && form.Length > 0 && form != _usageForm) motion = Handover.Morph;
        if (!shown) motion = Handover.None;
        _handover.Release(UsageContent, motion);
        if (_flippedColumn is { } flipped && shown && motion == Handover.None)
            foreach (var column in UsageContent.Children.OfType<Panel>().SelectMany(grid => grid.Children.OfType<Border>()).Where(border => Equals(border.Tag, flipped)))
                PageHandover.Brighten(column);
        _flippedColumn = null;
        foreach (var part in new UIElement[] { ModelToolbar, PageSwitch, ClockLabel }) PageHandover.Arrive(part, motion);
    }

    private void RenderUsagePage(ColumnFit? fit)
    {
        if (_modelScroll is { IsLoaded: true }) _modelScrollOffset = _modelScroll.VerticalOffset;
        _modelScroll = null;
        ModelToolbar.Children.Clear(); UsageContent.Children.Clear();
        ApplicationPages.Children.Clear(); ApplicationPages.Visibility = Visibility.Collapsed;
        double panelHeight = ContentCanvas.Height;
        ApplyPageHeader(UnfittedHeader(panelHeight));
        ClockLabel.Visibility = _details ? Visibility.Collapsed : Visibility.Visible;
        ModelToolbar.Visibility = _details ? Visibility.Visible : Visibility.Collapsed;

        IReadOnlyList<ProviderId> statistics = Settings.UsagePage ? Settings.StatisticsProviders : [];
        SynchronizeModelSelection(statistics);
        if (_details) RenderModelToolbar(statistics);
        if (fit is null && !(_details && Settings.UsagePage && Settings.EnabledApps.Count > 0))
        {
            _usageForm = "empty";
            var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            empty.Children.Add(UI.Fixed(Settings.UsagePage ? Loc.S("usagepanel.no_apps_selected") : Loc.S("usagepanel.ai_usage_is_off"), 14, 20, Look.Secondary));
            var openText = Loc.S("common.open_settings");
            var open = Segmented([new(openText, openText, false, _app.OpenSettings)], 12, 22, 12, centerText: true);
            open.Margin = new Thickness(0, 12, 0, 0); open.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(open); UsageContent.Children.Add(empty);
            return;
        }
        if (_details) { _usageForm = "details"; RenderModels(DashboardUsage.Statistics(Settings, Snapshots)); }
        else RenderColumns(fit!);
    }

    internal Border Segmented(IReadOnlyList<SegmentItem> items, double fontSize, double lineHeight, double padX, bool centerText = false, string? glide = null)
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var item in items)
        {
            var text = centerText ? UI.Centered(item.Text, fontSize, Look.Secondary) : UI.Fixed(item.Text, fontSize, lineHeight, Look.Secondary);
            text.ClearValue(TextBlock.ForegroundProperty); text.ClearValue(TextBlock.FontWeightProperty);
            var button = new Button { Style = (Style)Application.Current.FindResource("SegmentButton"), Content = text, Height = lineHeight, FontSize = fontSize,
                Padding = new Thickness(padX, 0, padX, 0), Tag = item.Active ? "Selected" : null, ToolTip = item.Tip };
            button.Click += (_, _) =>
            {
                if (glide is not null && SegmentFills.TryGetValue(glide, out var at)) SegmentFills[glide] = at with { At = Environment.TickCount64 };
                item.Select();
            };
            AutomationProperties.SetName(button, item.Name);
            strip.Children.Add(button);
        }
        if (glide is null) return new Border { Child = strip, Background = UI.Brush(Look.Fill), CornerRadius = new CornerRadius(Look.Corner(6)), Padding = new Thickness(1) };
        var shift = new TranslateTransform(); var stretch = new ScaleTransform();
        var fill = new Border { Background = UI.Brush(Look.FillSelected), CornerRadius = new CornerRadius(Look.Corner(5)), HorizontalAlignment = HorizontalAlignment.Left,
            IsHitTestVisible = false, RenderTransform = new TransformGroup { Children = { stretch, shift } }, Visibility = Visibility.Hidden };
        var host = new Grid { Children = { fill, strip } };
        int chosen = items.ToList().FindIndex(item => item.Active);
        strip.Loaded += (_, _) =>
        {
            if (chosen < 0 || chosen >= strip.Children.Count || strip.Children[chosen] is not FrameworkElement button || button.ActualWidth <= 0) return;
            double x = button.TranslatePoint(new Point(), host).X, width = button.ActualWidth;
            bool slide = SegmentFills.TryGetValue(glide, out var was) && Environment.TickCount64 - was.At < 1500 && Animates && strip.IsVisible && Math.Abs(was.X - x) > .5;
            SegmentFills[glide] = (x, width, 0);
            if (!slide) return;
            button.Tag = "Chosen";
            shift.X = x; fill.Width = width; fill.Height = button.ActualHeight; fill.Visibility = Visibility.Visible;
            var move = Soft.Fade(was.X, x, Soft.Choose, Soft.Follow);
            move.Completed += (_, _) =>
            {
                fill.Visibility = Visibility.Hidden;
                button.Tag = "Selected";
                BrowserLabel.RefreshBackground(strip);
            };
            shift.BeginAnimation(TranslateTransform.XProperty, move);
            if (StretchGlide.From(was.Width, width) is { } stretchFrom)
            {
                var widen = Soft.Fade(stretchFrom, 1, Soft.Choose, Soft.Follow); widen.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
                stretch.BeginAnimation(ScaleTransform.ScaleXProperty, widen);
            }
        };
        return new Border { Child = host, Background = UI.Brush(Look.Fill), CornerRadius = new CornerRadius(Look.Corner(6)), Padding = new Thickness(1) };
    }
    private static readonly Dictionary<string, (double X, double Width, long At)> SegmentFills = [];

    private QuotaView Quotas(AppEntry entry, ProviderSnapshot snapshot)
    {
        const int capacity = 2;
        var sets = snapshot.Id switch
        {
            ProviderId.Antigravity or ProviderId.Claude => QuotaRing.OrderGroups(snapshot.Metrics, m => m.Label, entry.QuotaGroupOrder, snapshot.Id, m => m.Window)
                .Select(group => group.OrderBy(x => x.Window is > 0 ? x.Window.Value : int.MaxValue).ToList())
                .ToList(),
            _ => [snapshot.Metrics.OrderBy(x => x.Window is > 0 ? x.Window.Value : int.MaxValue).ToList()]
        };
        var pages = sets.SelectMany(set => set.Chunk(capacity)).Select(x => x.ToList()).ToList();
        if (pages.Count == 0) pages.Add([]);
        int slots = Awaiting(snapshot) ? capacity : Math.Clamp(pages.Max(x => x.Count), 1, capacity);
        int page = Math.Clamp(_quotaPages.GetValueOrDefault(entry.InstanceId), 0, pages.Count - 1);
        return new QuotaView(pages[page], pages.Count, page, slots);
    }

    private void RenderColumns(ColumnFit fit)
    {
        var (columns, layout, inline, wide, count, pageSize, columnWidth, views, top) = fit;
        int pages = Math.Max(1, (columns.Count + pageSize - 1) / pageSize);
        _applicationPage = Math.Clamp(_applicationPage, 0, pages - 1);
        if (pages > 1)
        {
            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            Button PageButton(string label, string name, int step)
            {
                var button = ModelAction(label, name, () => { _applicationPage += step; _usageHandover = step > 0 ? Handover.Forward : Handover.Back; RenderUsage(); }, toolTip: false);
                button.IsEnabled = step < 0 ? _applicationPage > 0 : _applicationPage + 1 < pages;
                button.Padding = new Thickness(6, 0, 6, 0); return button;
            }
            controls.Children.Add(PageButton("‹", Loc.S("usagepanel.previous_apps"), -1));
            var page = UI.Centered($"{_applicationPage + 1}/{pages}", 11, Look.Secondary); page.Margin = new Thickness(4, 0, 4, 0);
            page.ToolTip = Loc.S("usagepanel.apps_in_total", columns.Count); controls.Children.Add(page);
            controls.Children.Add(PageButton("›", Loc.S("usagepanel.next_apps"), 1));
            ApplicationPages.Children.Add(controls); ApplicationPages.Visibility = Visibility.Visible;
        }
        _usageForm = fit.Form;
        int first = _applicationPage * pageSize;
        ApplyPageHeader(PanelHeader.For(top, EdgeInset + layout.ColumnPad));
        UsageContent.Margin = new Thickness(EdgeInset, 0, EdgeInset, layout.Bottom);
        const bool center = true;
        var grid = new UniformGrid { Columns = count, Rows = 1 };
        for (int i = first; i < Math.Min(first + pageSize, columns.Count); i++)
            grid.Children.Add(Column(columns[i].Entry, columns[i].Quota, columns[i].Usage, views[i], layout, inline, wide, center, i > first, columnWidth - layout.ColumnPad * 2 - (i > first ? 1 : 0)));
        UsageContent.Children.Add(grid);
    }

    private bool ReadComing => (_lead ?? this)._refreshing || Settings.UsageAutoSync;
    private bool Awaiting(ProviderSnapshot snapshot) => !_firstReadEnded && ReadComing && snapshot.Metrics.Count == 0 && !snapshot.LiveQuota && snapshot.QuotaTime is null && snapshot.Status == snapshot.StatusLabel;

    private FrameworkElement Column(AppEntry entry, ProviderSnapshot snapshot, ProviderSnapshot? usage, QuotaView view, Layout layout, bool inline, bool wide, bool center, bool separator, double innerWidth)
    {
        bool awaiting = Awaiting(snapshot);
        int blocks = awaiting ? view.Slots : view.Quotas.Count;
        FrameworkElement Block(int i) => awaiting ? SkeletonBlock(entry, layout, i) : QuotaBlock(entry, view.Quotas[i], layout, i, Settings.QuotaRingRemaining);
        bool off = blocks == 0;
        void NextQuotaPage() { _quotaPages[entry.InstanceId] = (view.Page + 1) % view.Pages; _flippedColumn = entry.InstanceId; RenderUsage(); }
        var column = new Grid();
        column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(layout.Head) });
        column.RowDefinitions.Add(new RowDefinition());
        column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        var (nameTop, chipTop, chipLift) = TitlePlaces(layout, VisualTreeHelper.GetDpi(this).DpiScaleY, _scale);
        var name = UI.Centered(entry.Name, layout.Name, off ? Look.Secondary : Look.Primary, FontWeights.SemiBold);
        name.HorizontalAlignment = HorizontalAlignment.Left;
        name.VerticalAlignment = VerticalAlignment.Top; name.Margin = new Thickness(0, nameTop, 0, 0);
        name.ToolTip = QuotaTooltip(snapshot);
        AutomationProperties.SetAutomationId(name, "quota-title-" + entry.InstanceId.ToString("N"));
        head.Children.Add(name);
        double occupied = 0;
        if (snapshot.Plan.Length > 0)
        {
            var chip = PlanChip(snapshot, layout, chipTop, chipLift);
            Grid.SetColumn(chip, 1); head.Children.Add(chip);
            chip.Measure(new Size(double.PositiveInfinity, layout.Head)); occupied += chip.DesiredSize.Width;
        }
        if (snapshot.LastSeenAt is { } seenAt && !off)
        {
            var marker = UI.Text(UsageLastSeen.Label(seenAt, DateTimeOffset.Now), Math.Max(10, layout.Reset), Look.Tertiary);
            marker.FontFamily = UI.PanelFont; marker.HorizontalAlignment = HorizontalAlignment.Right; marker.VerticalAlignment = VerticalAlignment.Top;
            double screen = VisualTreeHelper.GetDpi(this).DpiScaleY * _scale;
            double markerTop = Math.Round((nameTop + UI.Baseline(layout.Name) - UI.Baseline(marker.FontSize)) * screen) / screen;
            marker.Margin = new Thickness(8, markerTop, 0, 0); marker.TextTrimming = TextTrimming.CharacterEllipsis; marker.ToolTip = snapshot.Status;
            Grid.SetColumn(marker, 2); head.Children.Add(marker);
            marker.Measure(new Size(double.PositiveInfinity, layout.Head)); occupied += marker.DesiredSize.Width + 8;
        }
        name.MaxWidth = Math.Max(20, innerWidth - occupied);
        head.SizeChanged += (_, e) => name.MaxWidth = Math.Max(20, e.NewSize.Width - occupied);
        column.Children.Add(head);

        FrameworkElement body;
        if (off)
        {
            var status = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var label = UI.Fixed(snapshot.LastSeenAt is { } seen ? UsageLastSeen.Label(seen, DateTimeOffset.Now) : snapshot.StatusLabel, Math.Max(11, layout.Label + 1), Math.Ceiling(layout.Label * 1.5), Look.Secondary, FontWeights.SemiBold);
            label.TextAlignment = TextAlignment.Center; label.ToolTip = snapshot.Status;
            status.Children.Add(label);
            TextBlock? detail = null;
            if (snapshot.Status != snapshot.StatusLabel)
            {
                detail = UI.Text(snapshot.Status, Math.Max(10, layout.Reset), Look.Tertiary);
                detail.FontFamily = UI.PanelFont; detail.Margin = new Thickness(0, 3, 0, 0); detail.TextWrapping = TextWrapping.Wrap;
                detail.TextAlignment = TextAlignment.Center;
                status.Children.Add(detail);
            }
            var sync = new Button { Style = (Style)FindResource("PanelOutlineButton"), FontFamily = UI.TextFont, Padding = new Thickness(10, 2, 10, 2), Height = 24,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), Content = Loc.S("usagepanel.sync_now") };
            AutomationProperties.SetName(sync, Loc.S("settingshotkeys.sync_usage_now"));
            sync.Click += (_, _) => SyncNow();
            status.Children.Add(sync);
            var holder = new Grid { VerticalAlignment = VerticalAlignment.Stretch };
            holder.Children.Add(status);
            if (detail is not null)
                holder.SizeChanged += (_, _) =>
                {
                    detail.Visibility = Visibility.Visible;
                    status.Measure(new Size(Math.Max(1, holder.ActualWidth), double.PositiveInfinity));
                    detail.Visibility = status.DesiredSize.Height > holder.ActualHeight + .5 ? Visibility.Collapsed : Visibility.Visible;
                };
            body = holder;
        }
        else if (wide)
        {
            int cells = Math.Max(blocks, view.Slots);
            if (blocks < cells)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                for (int i = 0; i < blocks; i++)
                {
                    var block = Block(i);
                    block.Width = Math.Max(0, innerWidth / cells - 18);
                    row.Children.Add(block);
                }
                column.SizeChanged += (_, e) =>
                {
                    double width = Math.Max(0, e.NewSize.Width / cells - 18);
                    foreach (FrameworkElement block in row.Children) block.Width = width;
                };
                body = row;
            }
            else
            {
                var row = new UniformGrid { Rows = 1, Columns = cells, VerticalAlignment = VerticalAlignment.Center };
                for (int i = 0; i < blocks; i++)
                {
                    var block = Block(i);
                    block.Margin = new Thickness(i > 0 ? 18 : 0, 0, i < cells - 1 ? 18 : 0, 0);
                    row.Children.Add(block);
                }
                body = row;
            }
        }
        else
        {
            var stack = new StackPanel { VerticalAlignment = center ? VerticalAlignment.Center : VerticalAlignment.Top };
            for (int i = 0; i < blocks; i++)
            {
                var block = Block(i);
                if (i > 0) block.Margin = new Thickness(0, layout.QuotaGap, 0, 0);
                stack.Children.Add(block);
            }
            body = stack;
        }
        if (snapshot.LastSeenAt is not null) body.Opacity = UsageLastSeen.Dimmed;
        Grid.SetRow(body, 1); column.Children.Add(body);

        if (layout.Footer && usage is not null)
        {
            var footer = new StackPanel();
            footer.Children.Add(new Border { Height = 1, Background = UI.Brush(Look.Hairline), Margin = new Thickness(0, layout.FootTop, 0, layout.FootBottom) });
            string todayLabel = Loc.S("modeldetails.today"), weekLabel = Loc.S("usagepanel.week");
            double captionWidth = Math.Max(JustifiedText.NaturalWidth(todayLabel, layout.Foot), JustifiedText.NaturalWidth(weekLabel, layout.Foot));
            var today = TotalRow(entry, usage, todayLabel, 1, layout, captionWidth, inline); var week = TotalRow(entry, usage, weekLabel, 7, layout, captionWidth, inline);
            if (inline)
            {
                var rows = new Grid();
                today.HorizontalAlignment = HorizontalAlignment.Left; week.HorizontalAlignment = HorizontalAlignment.Right;
                rows.Children.Add(today); rows.Children.Add(week); footer.Children.Add(rows);
            }
            else
            {
                var rows = new StackPanel(); rows.Children.Add(today); rows.Children.Add(week); footer.Children.Add(rows);
            }
            if (usage.LastSeenAt is not null) footer.Opacity = UsageLastSeen.Dimmed;
            Grid.SetRow(footer, 2); column.Children.Add(footer);
        }
        var surface = new Border
        {
            Child = column, Padding = new Thickness(layout.ColumnPad, ColumnTopInset, layout.ColumnPad, 0),
            BorderThickness = new Thickness(separator ? 1 : 0, 0, 0, 0), BorderBrush = UI.Brush(Look.Hairline), Tag = entry.InstanceId
        };
        if (view.Pages > 1)
        {
            surface.Background = Brushes.Transparent; surface.Cursor = Cursors.Hand;
            AutomationProperties.SetHelpText(surface, Loc.S("usagepanel.click_this_column_to_switch_quotas", view.Page + 1, view.Pages));
            surface.MouseLeftButtonUp += (_, e) => { e.Handled = true; NextQuotaPage(); };
        }
        return surface;
    }

    private static (double Name, double Chip, double Lift) TitlePlaces(Layout layout, double dpi, double scale)
    {
        double pixel = 1 / dpi, screen = dpi * scale;
        double Snap(double value) => Math.Round(value / pixel) * pixel;
        double Capitals(double top, double size) => Math.Round((top + UI.Baseline(size)) * screen) / screen - UI.CapHeight(size) / 2;
        double name = Snap((layout.Head - UI.LineBox(layout.Name)) / 2), border = Snap(1);
        double target = Capitals(name, layout.Name), ideal = target - border - UI.Baseline(layout.Plan) + UI.CapHeight(layout.Plan) / 2;
        double Miss(double top) => Math.Abs(Capitals(top + border, layout.Plan) - target) + 1e-6 * Math.Abs(top - ideal);
        var chip = Enumerable.Range(-3, 7).Select(step => Snap(ideal) + step * pixel).MinBy(Miss);
        double lift = Math.Round((target - Capitals(chip + border, layout.Plan)) * screen) / screen;
        return (name, chip, lift);
    }

    private Border PlanChip(ProviderSnapshot snapshot, Layout layout, double top, double lift)
    {
        var text = UI.Centered(UI.DisplayPlan(snapshot.Plan), layout.Plan, Look.Tertiary);
        text.VerticalAlignment = VerticalAlignment.Top;
        if (lift != 0) text.RenderTransform = new TranslateTransform(0, lift);
        return new Border
        {
            Child = text, BorderBrush = UI.Brush(Look.Outline), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Look.Corner(4)),
            Padding = new Thickness(layout.Tier >= Tier.Dense ? 4 : 5, 0, layout.Tier >= Tier.Dense ? 4 : 5, 0),
            Margin = new Thickness(6, top, 0, 0), VerticalAlignment = VerticalAlignment.Top
        };
    }

    private Grid SkeletonBlock(AppEntry entry, Layout layout, int slot)
    {
        var block = new Grid();
        foreach (double height in new[] { layout.LabelRow, layout.RowGap, layout.NumberRow, layout.RowGap, layout.Track })
            block.RowDefinitions.Add(new RowDefinition { Height = new GridLength(height) });
        FrameworkElement label = slot == 0 ? UI.Fixed(Loc.S("usagepanel.reading"), layout.Label, layout.LabelRow, Look.Tertiary)
            : new Border { Width = Math.Round(layout.Label * 3.5), Height = Math.Max(4, Math.Round(layout.Label * .7)), CornerRadius = new CornerRadius(Look.Corner(3)),
                Background = UI.Brush(Look.Fill), VerticalAlignment = VerticalAlignment.Center };
        label.HorizontalAlignment = HorizontalAlignment.Left;
        block.Children.Add(label);
        var number = new BrowserLabel { FontFamily = UI.DisplayFont, LineHeight = layout.NumberRow, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Height = layout.NumberRow,
            TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        number.Inlines.Add(new Run("—%") { FontSize = layout.Number, FontWeight = FontWeights.SemiBold, Foreground = UI.Brush(Look.Tertiary) });
        Grid.SetRow(number, 2); block.Children.Add(number);
        var track = new QuotaBar($"{entry.InstanceId:N}:{slot}", 0, Look.AppTheme(entry), Animates); Grid.SetRow(track, 4);
        block.Children.Add(track);
        AutomationProperties.SetName(block, Loc.S("usagepanel.reading_the_quota"));
        return block;
    }

    private Grid QuotaBlock(AppEntry entry, UsageMetric quota, Layout layout, int slot, bool remaining = false)
    {
        double used = Math.Clamp(quota.UsedPercent ?? 100, 0, 100);
        bool left = remaining && quota.UsedPercent is not null;
        bool share = quota.Kind is MetricKind.Percent or MetricKind.Count;
        string valueText = left && share ? $"{100 - used:0.#}%" : quota.ValueText, valueSuffix = left && share ? Loc.S("usagepanel.left") : quota.ValueSuffix;
        string color = quota.UsedPercent is null ? Look.QuotaTheme(entry) : Look.QuotaColor(entry, used);
        int level = quota.UsedPercent is null ? 0 : AppPresets.Level(used);
        var block = new Grid();
        foreach (double height in new[] { layout.LabelRow, layout.RowGap, layout.NumberRow, layout.RowGap, layout.Track })
            block.RowDefinitions.Add(new RowDefinition { Height = new GridLength(height) });
        var labelRow = new Grid(); labelRow.ColumnDefinitions.Add(new ColumnDefinition()); labelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = UI.Fixed(MetricLabel(quota), layout.Label, layout.LabelRow, Look.Secondary); label.ToolTip = Loc.Label(quota.Label); label.HorizontalAlignment = HorizontalAlignment.Left;
        labelRow.Children.Add(label); block.Children.Add(labelRow);
        var numbers = new Grid(); numbers.ColumnDefinitions.Add(new ColumnDefinition()); numbers.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetRow(numbers, 2);
        var number = new BrowserLabel { FontFamily = UI.DisplayFont, LineHeight = layout.NumberRow, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Height = layout.NumberRow,
            TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        if (valueText.Length > 0) number.Inlines.Add(new Run(valueText) { FontSize = layout.Number, FontWeight = FontWeights.SemiBold, Foreground = UI.Brush(level > 0 ? color : Look.Primary) });
        if (layout.UsedWord && valueSuffix.Length > 0) number.Inlines.Add(new Run(" " + valueSuffix) { FontSize = 11, FontFamily = UI.PanelFont, Foreground = UI.Brush(Look.Tertiary) });
        number.ToolTip = quota.Kind switch
        {
            MetricKind.Balance => Loc.S("usagepanel.available", quota.ValueText)
                + (quota.Total is { } total ? quota.TotalIsTarget
                    ? Loc.S("usagepanel.target", quota.AmountText(total))
                    : Loc.S("usagepanel.total", quota.AmountText(total)) : ""),
            MetricKind.Spend => Loc.S("usagepanel.used_2", quota.ValueText) + (quota.Unlimited ? Loc.S("usagepanel.no_limit") : "")
                + (quota.Total is { } goal && quota.TotalIsTarget ? Loc.S("usagepanel.target_2", quota.AmountText(goal)) : ""),
            MetricKind.Count => CountTooltip(quota, left),
            _ => MetricPercentTooltip(quota, left)
        };
        numbers.Children.Add(number);
        var resetText = UI.ShortReset(quota.ResetAt);
        var expiryText = quota.ExpiresAt is { } expiry ? (expiry <= DateTimeOffset.Now ? Loc.S("usagepanel.expired") : Loc.S("usagepanel.expires", UI.ShortReset(expiry))) : "";
        var countText = CountLabel(quota, left);
        var sideText = countText.Length > 0 ? countText : quota.Kind is MetricKind.Balance or MetricKind.Spend && quota.UsedPercent is { } percent
            ? left ? Loc.S("usagepanel.left_2", 100 - used) : Loc.S("usagepanel.used", Math.Max(0, percent)) : quota.Unlimited ? Loc.S("usagemetric.no_limit") : quota.LeftText;
        bool expiryAbove = resetText.Length > 0 && expiryText.Length > 0;
        bool text = quota.Kind == MetricKind.Text;
        var clock = DateTime.Now;
        bool offPeak = quota.Kind == MetricKind.Balance && quota.Label == "账户余额" && entry.OffPeak.Count > 0, offPeakNow = offPeak && entry.IsOffPeak(clock);
        var change = offPeak ? entry.NextOffPeakChange(clock) : null;
        var upperText = text ? quota.Note : offPeak ? (offPeakNow ? Loc.S("usagepanel.off_peak") : Loc.S("usagepanel.peak")) : expiryAbove ? expiryText : sideText;
        if (upperText.Length > 0)
        {
            var reset = UI.Fixed(upperText, layout.Reset, layout.LabelRow, Look.Tertiary);
            reset.HorizontalAlignment = HorizontalAlignment.Right; reset.Margin = new Thickness(6, 0, 0, 0);
            reset.ToolTip = text ? null : offPeak ? OffPeakTooltip(entry) : expiryAbove ? quota.ExpiresAt!.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss")
                : countText.Length > 0 ? CountTooltip(quota, left) : MetricPercentTooltip(quota, left);
            Grid.SetColumn(reset, 1); labelRow.Children.Add(reset);
        }
        var rightText = text ? quota.ResetText : offPeak ? (change is { } next ? Loc.S("usagepanel.switches", UI.ShortReset(next)) : "")
            : resetText.Length > 0 ? resetText : expiryText;
        if (rightText.Length > 0)
        {
            var right = UI.Line(rightText, layout.Reset, Look.Tertiary);
            right.FontFamily = UI.PanelFont;
            right.ToolTip = text ? null : offPeak ? Loc.T($"{change:yyyy-MM-dd HH:mm} 转为" + (offPeakNow ? "高峰时段" : "低峰时段"), (offPeakNow ? "Peak" : "Off-peak") + $" from {change:yyyy-MM-dd HH:mm}")
                : (quota.ResetAt ?? quota.ExpiresAt)!.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss");
            right.VerticalAlignment = VerticalAlignment.Bottom; right.HorizontalAlignment = HorizontalAlignment.Right;
            right.Margin = new Thickness(6, 0, 0, 1); Grid.SetColumn(right, 1); numbers.Children.Add(right);
        }
        block.Children.Add(numbers);
        var track = new QuotaBar($"{entry.InstanceId:N}:{slot}", (left ? 100 - used : used) / 100, color, Animates); Grid.SetRow(track, 4);
        block.Children.Add(track);
        return block;
    }

    private static string OffPeakTooltip(AppEntry entry) => Loc.S("usagepanel.off_peak_time") + string.Join(Loc.S("common.text_4"), entry.OffPeak.Select(period =>
        OffPeakPeriod.Format(period.Start) + " – " + (period.End <= period.Start ? Loc.S("settingsproviders.next_day") : "") + OffPeakPeriod.Format(period.End)));

    private static string? CountTooltip(UsageMetric metric, bool left = false)
    {
        if (metric is not { Used: { } used, Total: { } total }) return MetricPercentTooltip(metric, left);
        var unit = metric.Unit.Length > 0 ? " " + Loc.Label(metric.Unit) : "";
        string usedText = $"{used:N0}{unit}", leftText = $"{Math.Max(0, total - used):N0}{unit}", totalText = $"{total:N0}{unit}";
        return left
            ? Loc.S("usagepanel.left_used_total", leftText, usedText, totalText)
            : Loc.S("usagepanel.used_left_total", usedText, leftText, totalText);
    }

    private static string CountLabel(UsageMetric metric, bool left) => metric is { Kind: MetricKind.Count, Total: { } total }
        ? total >= 100_000
            ? $"{UI.Number((long)(left ? metric.CountLeft : metric.Used ?? 0))} / {UI.Number((long)total)}"
            : metric.CountFigure(left)
        : "";

    private static string? MetricPercentTooltip(UsageMetric metric, bool left = false) => metric.UsedPercent is { } percent
        ? left
            ? Loc.S("usagepanel.left_used", Math.Max(0, 100 - percent), Math.Max(0, percent))
            : Loc.S("usagepanel.used_left", Math.Max(0, percent), Math.Max(0, 100 - percent)) : null;

    private static string? QuotaTooltip(ProviderSnapshot snapshot)
    {
        var lines = new List<string>();
        if (snapshot.QuotaTime is { } time) lines.Add(Loc.S("usagepanel.updated", time.LocalDateTime));
        if ((!snapshot.LiveQuota || snapshot.IsStale) && snapshot.Status.Length > 0 && snapshot.Status != Loc.S("common.connected")) lines.Add(snapshot.Status);
        return lines.Count > 0 ? string.Join("\n", lines) : snapshot.LiveQuota || snapshot.Metrics.Count > 0 ? null : Loc.S("usagepanel.quota_not_read_yet");
    }
    private static string MetricLabel(UsageMetric metric) => metric.Kind == MetricKind.Text ? metric.Label : UI.QuotaLabel(new Quota(metric.Label, 0, null, metric.Window));

    private FrameworkElement TotalRow(AppEntry entry, ProviderSnapshot snapshot, string label, int days, Layout layout, double captionWidth, bool grouped = false)
    {
        var entries = Entries(snapshot, days);
        var row = new Grid { Height = layout.FootRow };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(layout.CaptionWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = grouped ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        var caption = new JustifiedText(label, layout.Foot, Look.Tertiary, captionWidth)
        { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        row.Children.Add(caption);
        long total = entries.Sum(x => x.Total);
        var cost = snapshot.UsageAvailable ? _app.Prices.Summarize(entries) : null;
        FrameworkElement tokens = snapshot.UsageAvailable ? UI.Centered(UI.Number(total), layout.Foot, Look.Secondary)
            : UI.CenteredSymbol("—", layout.Foot, Look.Secondary);
        tokens.HorizontalAlignment = HorizontalAlignment.Left;
        tokens.ToolTip = ProviderCatalog.UsageTip(snapshot.Id) + "\n" + (snapshot.UsageAvailable ? Loc.S("usagepanel.tokens", label, total) : snapshot.UsageNote)
            + (snapshot.LastSeenAt is not null && snapshot.UsageAvailable ? "\n" + snapshot.UsageNote : ""); Grid.SetColumn(tokens, 1); row.Children.Add(tokens);
        FrameworkElement price = snapshot.UsageAvailable ? UI.Centered(UI.Amount(cost!), layout.Foot, Look.Primary, FontWeights.SemiBold)
            : UI.CenteredSymbol("—", layout.Foot, Look.Tertiary, FontWeights.SemiBold);
        price.Margin = new Thickness(grouped ? 12 : 8, 0, 0, 0); price.ToolTip = snapshot.UsageAvailable ? UI.CostNote(cost!, _app.Prices) : snapshot.UsageNote; Grid.SetColumn(price, 2); row.Children.Add(price);
        if (cost is { Unpriced: > 0 })
        {
            var plus = UI.Centered("+", layout.Foot, Look.Primary, FontWeights.SemiBold);
            plus.HorizontalAlignment = HorizontalAlignment.Left; plus.ToolTip = price.ToolTip; Grid.SetColumn(plus, 3); row.Children.Add(plus);
        }
        var arrow = UI.CenteredSymbol("›", layout.Foot + 1, Look.Tertiary); arrow.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(arrow, 3); row.Children.Add(arrow);
        var link = DetailLink(row, Loc.T($"查看 {entry.Name} {label}明细", $"Show {entry.Name} {label.ToLowerInvariant()} details"), () => OpenModelDetails(snapshot.Id, days));
        link.Padding = new Thickness(6, 0, 6, 0);
        link.Margin = new Thickness(-6, 0, -6, 0);
        AutomationProperties.SetAutomationId(link, $"usage-{days}-{entry.InstanceId:N}");
        return link;
    }

}
