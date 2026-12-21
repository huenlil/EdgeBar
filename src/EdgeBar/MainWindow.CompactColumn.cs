using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using EdgeBar.Core;
using MediaState = EdgeBar.Core.MediaState;

namespace EdgeBar;

public partial class MainWindow
{
    private ColumnCarousel? _columnCarousel;
    private TimeSpan _columnElapsed;
    private readonly List<MonitorStrip> _columnStrips = [];
    private readonly List<ReadingsCarousel> _columnReadings = [];
    private readonly Dictionary<Guid, ReadingsCarousel> _columnQuotaCarousels = [];
    private readonly Dictionary<Guid, TimeSpan> _columnQuotaElapsed = [];

    private static double ColumnWidth(CollapsedShape shape)
        => Math.Max(0, (double.IsFinite(shape.Surface.Height) ? shape.Surface.Height : 0) - 2 * CollapsedLimits.ColumnPad * CompactMusicLayout.SafeScale(shape.Scale));

    private void RenderCompactColumn()
    {
        var shape = Collapsed; _compactRendered = shape;
        double scale = CompactMusicLayout.SafeScale(shape.Scale), dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double column = SnapDown(ColumnWidth(shape), dpi), room = SnapDown(CompactContentWidth(shape), dpi);
        var soundingApp = CompactSoundingApp;
        bool showingSounding = soundingApp is not null;
        bool media = Settings.ShowsMusic(EffectiveStyle) && _mediaTrack is { State: not MediaState.Stopped };
        bool hasMusic = media || showingSounding;
        bool cover = showingSounding ? Settings.MusicCompactCover : (media && !PausedHides(PausedMusicHide.Cover));
        bool hideText = !showingSounding && PausedHides(PausedMusicHide.Text);
        bool equalizer = CompactEqualizerShown;
        string text = showingSounding
            ? (Settings.MusicText == CompactMusicText.None ? "" : CompactSoundingLabel(soundingApp!))
            : (media && !hideText ? CompactMusicLine(_mediaTrack!) : "");
        _compactSoundingKey = showingSounding ? $"{soundingApp!.Key}|{CompactSoundingLabel(soundingApp)}" : "";
        var apps = Settings.ShowsSummary(EffectiveStyle) ? Settings.EnabledApps : [];
        var clock = Settings.ShowsClock(EffectiveStyle) ? new ClockFace(Settings.ClockStyle, Settings.Clock24Hour, Settings.ClockSeconds, ClockFace.Palette(Settings, CoverColor, Look), DateTime.Now, scale, Look, ClockDate.Of(Settings)) { Dpi = dpi } : null;
        var transfer = TransferBadge(scale);
        var devices = CompactDevices(scale);
        var weather = CompactWeather(scale);
        var notices = CompactAttention(scale, 1);
        for (int level = 2; level < AttentionLevels && (notices?.Width ?? 0) > column + .5; level++) notices = CompactAttention(scale, level);
        var agenda = CompactAgendaColumn(scale, column);
        var dock = CompactDockBadge(scale);
        var layout = CompactMusicLayout.Calculate(10000, scale, hasMusic, apps.Count, text.Length > 0, FixedFace(scale, clock?.ReservedWidth ?? 0, transfer?.Width ?? 0, devices?.PreferredWidth ?? 0, weather?.Width ?? 0, notices?.Width ?? 0, agenda?.Width ?? 0, dock?.Width ?? 0), 0, equalizer, Settings.EqualizerBars, ring: QuotaRing.Diameter(Settings.QuotaRingStyle));
        var strips = new List<MonitorStrip>();
        if (Settings.ShowsMonitor(EffectiveStyle))
        {
            var colors = MonitorThemeColors.Strip(Settings, Look);
            _stripUnavailable = _stripAdmission.Hidden;
            void Line(IReadOnlyList<CompactReading> items, bool combineRates = false, bool combineTotals = false)
            {
                var strip = new MonitorStrip(items, colors, scale, true, _stripPresence, dpi, _stripUnavailable, _stripAdmission, Settings.CoreDisplay, Settings.MonitorShowFree, Settings.CoreMatrixColumns,
                    _app.Monitor?.Latest?.Cpu.OrDefault?.Cores.Count ?? 0, combineRates: combineRates, combineTotals: combineTotals);
                if (strip.PreferredWidth > 0) strips.Add(strip);
            }
            var columnReadings = CompactColumn.Readings(Settings.CompactReadings);
            var columnShown = CompactMonitor.Shown(columnReadings);
            var columnOrder = columnReadings.Select(r => r.Item).ToList();
            var (combinedHost, combinedAbsorbed) = CompactMonitor.CombinedRates(columnOrder, columnShown, Settings.CompactCombineRates);
            var (combinedTotalHost, combinedTotalAbsorbed) = CompactMonitor.CombinedTotals(columnOrder, columnShown, Settings.CompactCombineTotals);
            foreach (var reading in columnReadings)
            {
                if (reading.Item == combinedAbsorbed || reading.Item == combinedTotalAbsorbed) continue;
                if (reading.Item == combinedHost)
                {
                    Line([reading, columnReadings.First(r => r.Item == combinedAbsorbed)], combineRates: true);
                    continue;
                }
                if (reading.Item == combinedTotalHost)
                {
                    Line([reading, columnReadings.First(r => r.Item == combinedTotalAbsorbed)], combineTotals: true);
                    continue;
                }
                if (reading.Item != CompactMonitorItems.Storage) { Line([reading]); continue; }
                foreach (var letter in CompactSources.Of(reading))
                {
                    var drive = reading.Copy(); drive.Sources = [letter];
                    Line([drive]);
                }
            }
        }
        _stripLayout = _stripAdmission.Layout;
        bool animate = Animates;
        double gap = CompactMusicLayout.Gap(scale), ringGap = CompactMusicLayout.Whole(CompactColumn.RingGap * scale);
        devices?.Stack(gap);
        double edge = Math.Min(Snap(layout.TextEdge, dpi), CompactMusicLayout.Whole(CollapsedLimits.ColumnPad * scale));

        double ringsColumnWidth = apps.Count > 0 ? layout.RingSize : 0;
        var lines = new List<(FrameworkElement Element, double Height)>();
        void Add(FrameworkElement element, double height, object part)
        {
            element.HorizontalAlignment = HorizontalAlignment.Center; element.VerticalAlignment = VerticalAlignment.Center;
            var line = new Grid { Width = column, Height = height, Tag = HoverPartOf(part) };
            line.SetValue(CompactPartOfProperty, part);
            line.Children.Add(element);
            lines.Add((line, height));
        }
        if (cover)
        {
            var image = showingSounding
                ? AudioAppCoverElement(soundingApp!, layout.CoverSize, layout.CoverRadius)
                : MusicVisuals.Cover(_mediaCover, layout.CoverSize, layout.CoverRadius, look: Look);
            System.Windows.Automation.AutomationProperties.SetName(image, showingSounding ? text : TrackCaption(_mediaTrack!));
            Add(image, layout.CoverSize, "cover");
        }
        foreach (var part in Settings.CompactOrder(EffectiveStyle))
        {
            switch (part)
            {
                case CompactPart.Rings when apps.Count > 0:
                    if (Settings.ShowsQuotaDetails)
                    {
                        var items = QuotaDetailItems(apps);
                        var quotaStrip = new QuotaStrip(items, layout, ringGap, dpi, Look);
                        double maxItemWidth = quotaStrip.ItemWidths.Count == 0 ? layout.RingSize : quotaStrip.ItemWidths.Max();
                        ringsColumnWidth = Math.Min(maxItemWidth, CompactColumn.ReadingCap * scale);
                        for (int i = 0; i < items.Count; i++)
                        {
                            if (quotaStrip.ItemWidths[i] > column + .5)
                            {
                                Guid appId = apps[i].InstanceId;
                                var elapsed = _columnQuotaElapsed.GetValueOrDefault(appId);
                                var pinnedRow = QuotaStrip.CreatePinnedRow(items[i], layout, dpi, column, edge, elapsed, animate, 0, Look, out var carousel);
                                if (carousel is not null) _columnQuotaCarousels[appId] = carousel;
                                Add(pinnedRow, quotaStrip.RowHeight, CompactPart.Rings);
                            }
                            else
                            {
                                var singleStrip = new QuotaStrip([items[i]], layout, ringGap, dpi, Look);
                                Add(singleStrip, singleStrip.RowHeight, CompactPart.Rings);
                            }
                        }
                    }
                    else
                        Add(ColumnRings(apps, layout, ringGap, column, out double ringsHeight), ringsHeight, CompactPart.Rings);
                    break;
                case CompactPart.Music when text.Length > 0:
                    Add(_compactMarquee = CompactTitle(text, column, layout), layout.TextHeight, CompactPart.Music); break;
                case CompactPart.Monitor:
                    foreach (var strip in strips)
                    {
                        strip.Margin = new Thickness(0);
                        if (strip.PreferredWidth > column + .5)
                        {
                            var carousel = new ReadingsCarousel(strip, column, strip.PreferredWidth - column, edge, _stripElapsed, animate);
                            _columnReadings.Add(carousel);
                            Add(carousel, strip.Height, CompactPart.Monitor);
                        }
                        else { strip.Width = column; Add(strip, strip.Height, CompactPart.Monitor); }
                    }
                    break;
                case CompactPart.Equalizer when equalizer:
                    _compactEqualizer = new MusicEqualizer { Bars = Settings.EqualizerBars, Width = layout.EqualizerSize, Height = layout.EqualizerHeight, BarWidth = layout.EqualizerBar, Color = EqualizerColor, OnRowLine = true };
                    Add(_compactEqualizer, layout.EqualizerHeight, CompactPart.Equalizer); break;
                case CompactPart.Weather when weather is not null:
                    Add(weather, weather.Height, CompactPart.Weather); break;
                case CompactPart.Clock when clock is not null:
                    clock.Width = clock.ReservedWidth; Add(clock, clock.Height, CompactPart.Clock); _compactClock = clock; break;
                case CompactPart.Transfer when transfer is not null:
                    Add(transfer, transfer.Height, CompactPart.Transfer); break;
                case CompactPart.Notices when notices is not null:
                    Add(notices, notices.Height, CompactPart.Notices); break;
                case CompactPart.Agenda when agenda is not null:
                    Add(agenda, agenda.Height, CompactPart.Agenda); break;
                case CompactPart.Dock when dock is not null:
                    Add(dock, dock.Height, CompactPart.Dock); break;
                case CompactPart.Devices when devices is not null:
                    if (devices.PreferredWidth > column + .5)
                    {
                        devices.Width = devices.PreferredWidth;
                        var carousel = new ReadingsCarousel(devices, column, devices.PreferredWidth - column, edge, _stripElapsed, animate);
                        _columnReadings.Add(carousel);
                        Add(carousel, devices.Height, CompactPart.Devices);
                    }
                    else { devices.Width = column; Add(devices, devices.Height, CompactPart.Devices); }
                    break;
            }
        }
        _columnStrips.AddRange(strips);
        _compactStrip = strips.FirstOrDefault();

        var stack = CompactColumn.Stack([.. lines.Select(line => line.Height)], gap);
        double wantedColumn = CompactColumn.Width(scale, [layout.CoverSize * (cover ? 1 : 0), equalizer ? layout.EqualizerSize : 0, clock?.ReservedWidth ?? 0, transfer?.Width ?? 0, devices?.PreferredWidth ?? 0, weather?.Width ?? 0, notices?.Width ?? 0, ringsColumnWidth],
            strips.Select(strip => strip.PreferredWidth));
        double wanted = DevicePixels.Up(stack.Length, dpi);
        double required = lines.Count == 0 ? 0 : Math.Ceiling(lines.Max(line => line.Height));
        if (double.IsNaN(_compactWanted) || Math.Abs(wanted - _compactWanted) > .5 || Math.Abs(required - _compactRequired) > .5 || double.IsNaN(_compactColumn) || Math.Abs(wantedColumn - _compactColumn) > .5)
        { _compactWanted = wanted; _compactRequired = required; _compactColumn = wantedColumn; Dispatcher.BeginInvoke(DispatcherPriority.Background, FitCompactToContent); }

        var panel = new StackPanel { Width = column };
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0) lines[i].Element.Margin = new Thickness(0, gap, 0, 0);
            panel.Children.Add(lines[i].Element);
        }
        var (_, travel) = CompactColumn.Place(stack.Length, room);
        FrameworkElement content = panel;
        if (travel > 0) content = _columnCarousel = new ColumnCarousel(panel, column, room, travel, edge, _columnElapsed, animate);
        else panel.VerticalAlignment = VerticalAlignment.Center;
        var host = new Grid { Width = column, Height = room };
        host.Children.Add(content);
        CompactRings.Children.Add(host); UpdateMusicTimer();
        _stripShowing = false; UpdateMonitorDemand();
    }

    private FrameworkElement ColumnRings(IReadOnlyList<AppEntry> apps, CompactMusicLayout layout, double gap, double column, out double height)
    {
        var rings = QuotaRings(apps);
        var (perLine, count) = CompactColumn.Rings(rings.Length, layout.RingSize, gap, column);
        height = count * layout.RingSize + Math.Max(0, count - 1) * gap;
        var canvas = new Canvas { Width = column, Height = height };
        for (int i = 0; i < rings.Length; i++)
        {
            int line = i / perLine, inLine = Math.Min(perLine, rings.Length - line * perLine);
            double start = (column - (inLine * layout.RingSize + (inLine - 1) * gap)) / 2;
            var ring = QuotaCarousel.Ring(rings[i], layout.RingSize, layout.RingThickness, layout.RingScale, Look);
            Canvas.SetLeft(ring, Math.Round(start + (i % perLine) * (layout.RingSize + gap)));
            Canvas.SetTop(ring, line * (layout.RingSize + gap));
            canvas.Children.Add(ring);
        }
        System.Windows.Automation.AutomationProperties.SetName(canvas, Loc.S("common.quota_rings") + string.Join("\n", rings.Select(ring => ring.Tip)));
        return canvas;
    }

    private void UpdateCompactStrips(MonitorSnapshot? snapshot, bool motion)
    {
        _compactStrip?.Update(snapshot, motion);
        foreach (var strip in _columnStrips) if (!ReferenceEquals(strip, _compactStrip)) strip.Update(snapshot, motion);
    }
}
