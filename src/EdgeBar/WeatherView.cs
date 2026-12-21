using System.Collections.Concurrent;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Core.Notices;
using City = EdgeBar.Core.City;
using State = EdgeBar.WeatherData.State;

namespace EdgeBar;

internal sealed partial class WeatherView : Grid
{
    private const double NowWidth = 272, NowGap = 14, PaneGap = 14;
    internal static readonly TimeSpan AutoInterval = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(5);

    private readonly App _app;
    private readonly MainWindow _panel;
    private PanelLook Look => _panel.Look;
    private WeatherSettings Prefs => _app.Settings.Weather;
    private State state;

    private WeatherSnapshot? _snapshot;
    private string _shownKey = "";
    private bool _fetching, _failed, _tried;
    private string? _reason;
    internal Func<DateTimeOffset>? Clock { get; set; }
    internal bool Frozen { get; set; }

    private int? _warning;
    private double _width, _height, _panelWidth, _panelHeight;
    private string _drawnKey = "";

    private CancellationTokenSource? _token;
    private int _generation;
    private readonly DispatcherTimer _timer = new() { Interval = AutoInterval };
    private readonly DispatcherTimer _minute = new() { Interval = TimeSpan.FromMinutes(1) };
    private DateTimeOffset _due;
    private RotateTransform? _refreshTurn;
    private Button? _refreshButton;
    private (WeatherSnapshot? Snapshot, long Minute, TemperatureUnit Unit, string Language, RainOutlook? Outlook, List<string>? Sentences) _summaryCache;
    private static readonly ConcurrentDictionary<(string Data, double Stroke), (Geometry Geometry, TranslateTransform Offset)> LineCache = new();
    private static readonly ConcurrentDictionary<string, Geometry> StateIconCache = new(StringComparer.Ordinal);
    private static readonly TranslateTransform Shift960 = CreateShift960();
    private static TranslateTransform CreateShift960() { var t = new TranslateTransform(0, 960); t.Freeze(); return t; }

    public WeatherView(App app, MainWindow panel)
    {
        _app = app;
        _panel = panel;
        state = WeatherData.Load(() => _app.Settings);
        ClipToBounds = false;
        Background = Brushes.Transparent;
        _timer.Tick += async (_, _) => { _timer.Stop(); if (IsVisible && !_fetching) await Refresh(); };
        _minute.Tick += (_, _) => { if (!IsVisible) return; Show(); MoveNow?.Invoke(); };
        IsVisibleChanged += async (_, _) =>
        {
            if (!IsVisible) { Pause(); return; }
            _hourShift = HourDefault; DropMove();
            if (!IsLoaded) return;
            state = WeatherData.Load(() => _app.Settings);
            await ResumeAsync();
        };
        Loaded += async (_, _) =>
        {
            NetworkChange.NetworkAvailabilityChanged += NetworkChanged;
            if (IsVisible) await ResumeAsync();
        };
        Unloaded += (_, _) =>
        {
            NetworkChange.NetworkAvailabilityChanged -= NetworkChanged;
            Pause();
        };
    }

    private void NetworkChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (!e.IsAvailable) return;
        Dispatcher.BeginInvoke(async () => { if (IsVisible && _failed && !_fetching) await Refresh(); });
    }

    private async Task ResumeAsync()
    {
        _minute.Start();
        if (Frozen) { Show(force: true); return; }
        var key = CurrentKey();
        if (_shownKey != key) ShowKey(key);
        Show();
        if (_snapshot is not null && _shownKey == key && !_failed)
        {
            var age = DateTimeOffset.Now - _snapshot.FetchedAt;
            if (age < AutoInterval)
            {
                _tried = true;
                Schedule(AutoInterval - age);
                return;
            }
        }
        if (!_fetching && (!_tried || _snapshot is null || _shownKey != key || DateTimeOffset.Now - _snapshot.FetchedAt >= AutoInterval || _failed && DateTimeOffset.Now >= _due))
            await Refresh();
        else Schedule(_due - DateTimeOffset.Now);
    }

    private void Pause()
    {
        PauseDotMatrix();
        _timer.Stop(); _minute.Stop();
        _refreshTurn?.BeginAnimation(RotateTransform.AngleProperty, null);
        _refreshTurn = null;
        _refreshButton = null;
        DropMove();
        CloseMenu();
        Cancel();
    }

    internal void Release()
    {
        NetworkChange.NetworkAvailabilityChanged -= NetworkChanged;
        Pause();
        ReleaseDotMatrix();
        _summaryCache = default;
        _snapshot = null;
        _hover = null; MoveNow = null; _hoursHead = null; _hoursStep = null; _moveHours = null;
        _hoursTools = null; _place = null; _note = null; _refreshButton = null;
        Children.Clear(); RowDefinitions.Clear(); ColumnDefinitions.Clear();
    }

    internal void Cancel() { _token?.Cancel(); _generation++; }

    private void Schedule(TimeSpan wait)
    {
        _due = DateTimeOffset.Now + (wait > TimeSpan.Zero ? wait : TimeSpan.Zero);
        _timer.Stop();
        _timer.Interval = wait > TimeSpan.FromSeconds(1) ? wait : TimeSpan.FromSeconds(1);
        if (IsVisible && IsLoaded && !Frozen) _timer.Start();
    }

    private bool HasPlace => Prefs.UseLocation || state.Cities.Count > 0;
    private bool AutoSelected => state.Selected < 0 || state.Selected >= state.Cities.Count;
    private City? ChosenCity => AutoSelected ? null : state.Cities[state.Selected];
    private string CurrentKey() => ChosenCity is { } city ? state.KeyFor(city) : state.AutoKey;

    internal WeatherSnapshot? CurrentSnapshot => _snapshot;

    internal static int FindActiveWarningIndex(WeatherSnapshot? snapshot, string? title, DateTimeOffset? nowOverride = null)
    {
        if (snapshot is null) return -1;
        var active = WeatherText.Active(snapshot.Warnings, nowOverride ?? WeatherClock.Now(snapshot), snapshot.FetchedAt);
        if (active.Length == 0) return -1;
        if (string.IsNullOrWhiteSpace(title)) return 0;
        return Array.FindIndex(active, w =>
            string.Equals(WeatherText.WarningName(w), title, StringComparison.OrdinalIgnoreCase)
            || string.Equals(w.Title, title, StringComparison.OrdinalIgnoreCase));
    }

    internal bool OpenWarningFor(string? title = null)
    {
        if (_snapshot is null)
        {
            var key = CurrentKey();
            if (key.Length > 0 && _shownKey != key) ShowKey(key);
        }
        int idx = FindActiveWarningIndex(_snapshot, title, Clock?.Invoke());
        if (idx < 0) return false;
        _warning = idx;
        _dotMode = DotRightMode.Warning;
        Show(force: true);
        return true;
    }

    internal void ReloadSettings()
    {
        if (!IsLoaded || !IsVisible || Frozen) return;
        state = WeatherData.Load(() => _app.Settings);
        _ = Refresh();
    }

    internal async Task ChooseCityAsync(int index)
    {
        CloseMenu();
        if (state.Selected == index) return;
        state.Selected = index; _app.QueueSave();
        _warning = null; _dotMode = DotRightMode.Forecast; _hourShift = HourDefault; DropMove();
        foreach (var panel in _app.Panels) panel.WeatherSelectionChanged(this);
        await Refresh();
    }

    private void ShowKey(string key)
    {
        if (key.Length > 0 && state.TrySnapshot(key, out var cached)) { _snapshot = cached; _shownKey = key; }
        else { _snapshot = null; _shownKey = key; }
        _warning = null; _dotMode = DotRightMode.Forecast; _hourShift = HourDefault; DropMove();
    }

    internal Task ManualRefresh() => _fetching || Frozen ? Task.CompletedTask : Refresh(force: true);

    private async Task Refresh(bool force = false)
    {
        if (Frozen || WeatherData.Offline) return;
        _token?.Cancel();
        var cts = new CancellationTokenSource();
        _token = cts;
        var token = cts.Token;
        int request = ++_generation;
        int selected = state.Selected;
        bool Still() => request == _generation && selected == state.Selected && !token.IsCancellationRequested;
        _fetching = true;
        if (_snapshot is null) Show(force: true);
        else if (_refreshButton is not null) Spin(_refreshButton);
        bool ok = false;
        try
        {
            if (!HasPlace) { _reason = Loc.S("weatherview.there_is_no_place_to_show"); return; }
            string key = CurrentKey();
            if (_shownKey != key) ShowKey(key);
            using var fresh = force ? WeatherCache.Fresh() : null;
            City city;
            if (ChosenCity is { } chosen) city = chosen;
            else
            {
                var located = await WeatherData.LocateAsync(Prefs, token);
                token.ThrowIfCancellationRequested();
                if (!Still()) return;
                if (located is null) { _reason = Loc.S("weatherview.the_current_location_could_not_be"); return; }
                city = located;
                state.LocatedCity = city;
                WeatherLive.Located(city);
            }
            string sourceId = Prefs.SourceFor(ChosenCity);
            if (WeatherSources.Find(sourceId) is not { } source || !source.CanServe(city, Prefs))
            {
                _reason = Loc.S("weatherview.the_weather_source_is_unavailable");
                return;
            }
            key = WeatherData.CacheKey(city, sourceId);
            if (_shownKey != key) ShowKey(key);
            var (snapshot, isFresh) = await WeatherData.CurrentAsync(city, Prefs, sourceId, token, partial =>
            {
                if (Still() && _snapshot is null) Dispatcher.BeginInvoke(() => { if (Still() && _snapshot is null) { _snapshot = partial; Show(); } });
            });
            if (!Still()) return;
            if (WeatherData.HasWeather(snapshot) || snapshot.Hours.Any(hour => hour.HasData()))
            {
                _snapshot = snapshot; _shownKey = key;
                if (isFresh) WeatherData.SaveSnapshot(key, snapshot, AutoSelected ? key : null);
            }
            ok = isFresh;
            if (!ok) _reason = Offline() ? Loc.S("weatherview.no_network_connection_edgebar_tries_agai")
                : Loc.S("weatherview.the_weather_service_did_not_respond");
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("[WeatherView] " + ex);
            _reason = Offline() ? Loc.S("weatherview.no_network_connection_edgebar_tries_agai")
                : Loc.S("weatherview.the_weather_service_did_not_respond");
        }
        finally
        {
            if (ReferenceEquals(_token, cts))
            {
                _token = null; _fetching = false;
                if (!token.IsCancellationRequested)
                {
                    _tried = true;
                    _failed = !ok;
                    if (ok) _reason = null;
                    _refreshTurn?.BeginAnimation(RotateTransform.AngleProperty, null);
                    _refreshTurn = null;
                    Schedule(ok ? AutoInterval : RetryInterval);
                    Show();
                }
            }
            cts.Dispose();
        }
    }

    private static bool Offline()
    {
        try { return !System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable(); } catch { return false; }
    }

    internal void Present(WeatherSnapshot? snapshot, bool failed = false, bool fetching = false, string? reason = null)
    {
        Frozen = true;
        _snapshot = snapshot; _failed = failed; _fetching = fetching; _reason = reason; _tried = true;
        Show(force: true);
    }

    public void Render(double panelWidth, double panelHeight, double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0) return;
        _width = width; _height = height;
        _panelWidth = panelWidth; _panelHeight = panelHeight;
        if (_snapshot is null && !_fetching) { var key = CurrentKey(); if (key.Length > 0 && _shownKey != key) ShowKey(key); }
        Show();
    }

    private DateTimeOffset Now(WeatherSnapshot s) => Clock?.Invoke() ?? WeatherClock.Now(s);
    private bool Narrow => _panelWidth < 600;
    private bool Short => _panelHeight < 220;

    private bool Outdated(WeatherSnapshot s) => (Clock?.Invoke() ?? DateTimeOffset.Now) - s.FetchedAt > TimeSpan.FromHours(1);
    private bool Unreachable(WeatherSnapshot s) => _failed && Outdated(s);

    private (RainOutlook? Outlook, List<string> Sentences) SummaryFor(WeatherSnapshot s, DateTimeOffset now)
    {
        long minute = now.UtcTicks / TimeSpan.TicksPerMinute;
        var unit = Unit;
        string lang = Loc.Language;
        if (ReferenceEquals(_summaryCache.Snapshot, s) && _summaryCache.Minute == minute && _summaryCache.Unit == unit && _summaryCache.Language == lang && _summaryCache.Sentences is not null)
            return (_summaryCache.Outlook, _summaryCache.Sentences);
        var outlook = WeatherSummary.Outlook(s, now);
        var sentences = WeatherSummary.Sentences(s, now, unit);
        _summaryCache = (s, minute, unit, lang, outlook, sentences);
        return (outlook, sentences);
    }

    private string ShownKey()
    {
        var s = _snapshot;
        string timed = "";
        if (s is not null)
        {
            var now = Now(s);
            var (rain, sentences) = SummaryFor(s, now);
            var activeWarnings = WeatherText.Active(s.Warnings, now, s.FetchedAt);
            bool countdownTick = activeWarnings.Any(w =>
                (w.EffectiveAt is { } eff && eff > now && eff - now <= TimeSpan.FromMinutes(60))
                || (w.ExpireTime is { } exp && exp > now && exp - now <= TimeSpan.FromMinutes(30)));
            string warnSig = string.Join(",", activeWarnings.Select(w => w.Id + ":" + w.Level + ":" + WeatherText.WarningStatusText(w, now)));
            string minuteBucket = countdownTick ? now.ToString("mm", CultureInfo.InvariantCulture) : "";
            timed = string.Join('/', now.ToString("yyyyMMddHH", CultureInfo.InvariantCulture), Outdated(s), Unreachable(s) ? Age(s) : "",
                warnSig, minuteBucket, string.Concat(sentences),
                rain is not null ? string.Join(",", rain.Bars.Select(bar => bar.ToString("0.##", CultureInfo.InvariantCulture))) : "");
        }
        return string.Join('|', _width, _height, _panelHeight, Look.Generation, (int)Math.Round(_panel.ExpandedSurfaceOpacity * 100), Loc.Language, s?.GetHashCode() ?? 0, s?.FetchedAt.Ticks ?? 0, timed,
            s is null && _fetching, _failed, _reason, _warning, _hourShift, Prefs.Pane, Prefs.Temperature, Prefs.Wind, Prefs.Style, _dotMode, Soft.At(this), Prefs.LocationChosen, HasPlace, state.Selected,
            WeatherData.Located, WeatherData.LocatedByWindows, SystemParameters.HighContrast);
    }

    internal void Show(bool force = false)
    {
        if (_width <= 0 || _height <= 0) return;
        if (_chartMoving) return;
        string key = ShownKey();
        if (!force && key == _drawnKey)
        {
            ResumeDotMatrix();
            return;
        }
        _drawnKey = key;
        _refreshTurn?.BeginAnimation(RotateTransform.AngleProperty, null);
        _refreshTurn = null;
        _refreshButton = null;
        _hover = null; MoveNow = null; _hoursHead = null; _hoursStep = null;
        Inks = WeatherInks.For(Look);
        Children.Clear(); RowDefinitions.Clear(); ColumnDefinitions.Clear();
        try
        {
            if (_snapshot is not { } s) { PauseDotMatrix(); Children.Add(Empty()); return; }
            if (IsDotMatrixStyle) { BuildDotMatrix(s); return; }
            PauseDotMatrix();
            if (Narrow) BuildNarrow(s);
            else BuildWide(s);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("[WeatherView] " + ex);
            Children.Clear(); RowDefinitions.Clear(); ColumnDefinitions.Clear();
        }
    }

    private FrameworkElement Empty()
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (_fetching || !_tried && HasPlace)
        {
            stack.Children.Add(StateIcon(CloudDim));
            stack.Children.Add(Centered(Words(Loc.S("weatherview.getting_the_weather"), 12.5, 19, Look.Secondary)));
            return Fitting(stack);
        }
        stack.Children.Add(StateIcon(CloudOff));
        stack.Children.Add(Centered(Words(Loc.S("weatherview.weather_unavailable"), 15, 22, Look.Primary, FontWeights.SemiBold)));
        var reason = Words(_reason ?? Loc.S("weatherview.the_weather_service_did_not_respond"), 12.5, 19, Look.Secondary, wrap: true);
        reason.MaxWidth = 420; reason.TextAlignment = TextAlignment.Center; reason.Margin = new Thickness(0, 6, 0, 0);
        stack.Children.Add(Centered(reason));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
        var retry = Pill(Loc.S("datastartup.try_again"), () => _ = Refresh(force: true), main: true, height: 28);
        var settings = Pill(Loc.S("weatherview.open_weather_settings"), () => _panel.OpenWeatherSettings(), height: 28);
        settings.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(retry); buttons.Children.Add(settings);
        stack.Children.Add(buttons);
        return Fitting(stack);
    }

    private const string CloudOff = "M248-171q-88 0-148-59T40-377q0-80 50.5-134T217-577q2-14 6.5-31.5T236-640L91-785q-9-9-9-21t9-21q9-9 21-9t21 9l707 707q9 9 9 21t-9 21q-9 9-21.5 9T797-78l-94-93H248Zm606-31L316-733q36-29 77.5-42.5T478-789q111 0 190.5 79T748-520v21q72-1 122 45t50 117q0 35-16.5 73.5T854-202Z",
        CloudDim = "M251-160q-88 0-149.5-61.5T40-371q0-78 50-137t127-71q20-97 94-158.5T482-799q112 0 189 81.5T748-522v24q72-2 122 46.5T920-329q0 69-50 119t-119 50H251Z";

    private FrameworkElement StateIcon(string data)
    {
        var geometry = StateIconCache.GetOrAdd(data, static d => { var g = Geometry.Parse(d); g.Freeze(); return g; });
        var path = new System.Windows.Shapes.Path { Data = geometry, Fill = UI.Brush(Look.Secondary), RenderTransform = Shift960 };
        return new Viewbox { Width = 40, Height = 40, Child = new Canvas { Width = 960, Height = 960, Children = { path } }, Margin = new Thickness(0, 0, 0, 10), HorizontalAlignment = HorizontalAlignment.Center, Tag = "state" };
    }

    private static FrameworkElement Fitting(StackPanel stack)
    {
        var host = new Grid { Children = { stack } };
        stack.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double needed = stack.DesiredSize.Height;
        var icon = (FrameworkElement)stack.Children[0];
        host.SizeChanged += (_, e) => icon.Visibility = e.NewSize.Height >= needed ? Visibility.Visible : Visibility.Collapsed;
        return host;
    }

    private static FrameworkElement Centered(FrameworkElement element) { element.HorizontalAlignment = HorizontalAlignment.Center; return element; }

    private void BuildWide(WeatherSnapshot s)
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NowWidth - NowGap) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NowGap) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PaneGap) });
        ColumnDefinitions.Add(new ColumnDefinition());
        Children.Add(Glow(s));
        var now = NowColumn(s, NowWidth - NowGap, _height);
        Children.Add(now);
        var line = new Border { Background = UI.Brush(Look.Hairline) };
        SetColumn(line, 2); Children.Add(line);
        double paneWidth = Math.Max(0, _width - NowWidth - 1 - PaneGap);
        var pane = Pane(s, paneWidth, _height);
        SetColumn(pane, 4); Children.Add(pane);
    }

    private void BuildNarrow(WeatherSnapshot s)
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        Children.Add(Glow(s));
        bool low = Short;
        var head = NarrowHead(s, _width, hints: !low);
        Children.Add(head);
        head.Measure(new Size(_width, double.PositiveInfinity));
        double used = head.DesiredSize.Height + (low ? 6 : 8);
        double left = Math.Max(0, _height - used);
        FrameworkElement below;
        var now = Now(s);
        var activeWarnings = WeatherText.Active(s.Warnings, now, s.FetchedAt);
        if (activeWarnings.Length == 0) _warning = null;
        if (!low) below = Pane(s, _width, left);
        else if (_warning is not null && activeWarnings.Length > 0) below = BuildWarningPane(activeWarnings, now, () => { _warning = null; Show(force: true); });
        else if (activeWarnings.Length > 0 || left < CellsHeight(false)) below = Hints(s, now, _width, 1, compact: true);
        else below = Hours(s, now, _width, left, out _);
        below.Margin = new Thickness(0, low ? 6 : 8, 0, 0);
        SetRow(below, 1); Children.Add(below);
    }

    private FrameworkElement Glow(WeatherSnapshot s)
    {
        if (Look.HighContrast) return new Border { IsHitTestVisible = false };
        int code = s.WeatherCode ?? 3;
        string color = WeatherText.Snow(code) ? Look.Primary
            : WeatherText.Precipitation(code) ? Look.Accent
            : code is 0 or 1 && s.IsDay ? Look.Hex("caution")
            : AgendaDraw.Mix(WeatherInks.Flat(Look, Look.Secondary), Look.Accent, .35);
        var c = (Color)ColorConverter.ConvertFromString(color);
        c = Color.FromRgb(c.R, c.G, c.B);
        byte center = NoticeGlow.Center(new ThemeColor(255, c.R, c.G, c.B), Look.Current);
        var holder = new TextGlow(new Rect(-76, -80, 400, 300), Color.FromArgb(center, c.R, c.G, c.B), NoticeGlow.Stops);
        SetColumnSpan(holder, 5); SetRowSpan(holder, 2);
        return holder;
    }

    private static TextBlock Words(string text, double size, double line, string color, FontWeight? weight = null, bool wrap = false)
        => AgendaDraw.Words(text, size, line, color, weight, wrap);

    private Button Pill(string text, Action click, bool main = false, double height = 24)
    {
        string fill = main ? Look.Primary : Look.Fill;
        var label = Text(text, 12, main ? Look.Hex("surface") : Look.Primary, FontWeights.SemiBold);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var face = new Border { Height = height, CornerRadius = new CornerRadius(Look.Corner(height / 2)), Padding = new Thickness(height > 24 ? 16 : 12, 0, height > 24 ? 16 : 12, 0), Background = UI.Brush(fill), Child = label };
        var button = AgendaDraw.Bare(face, text, click, (over, down) =>
        {
            if (main) face.Opacity = down ? .76 : over ? .88 : 1;
            else face.Background = UI.Brush(down ? Look.Hex("pressed") : over ? Look.FillSelected : fill);
        });
        return button;
    }

    private Viewbox Line(string data, double size, string color, double stroke = 1.65)
    {
        var (geometry, offset) = LineCache.GetOrAdd((data, stroke), static key =>
        {
            var g = Geometry.Parse(key.Data);
            g.Freeze();
            var pen = new Pen(Brushes.Black, key.Stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            var ink = g.GetRenderBounds(pen);
            var t = new TranslateTransform(12 - (ink.Left + ink.Right) / 2, 12 - (ink.Top + ink.Bottom) / 2);
            t.Freeze();
            return (g, t);
        });
        var path = new System.Windows.Shapes.Path
        {
            Data = geometry, Stroke = UI.Brush(color), StrokeThickness = stroke, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            RenderTransform = offset
        };
        var canvas = new Canvas { Width = 24, Height = 24, Children = { path } };
        return new Viewbox { Width = size, Height = size, Child = canvas, IsHitTestVisible = false, UseLayoutRounding = false, VerticalAlignment = VerticalAlignment.Center };
    }

    private Button IconButton(string data, string name, Action click)
    {
        var glyph = Line(data, 13, Look.Secondary);
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var button = AgendaDraw.Face(Look, new Grid { Width = 24, Children = { glyph } }, name, click, 20, 6, new Thickness(0));
        button.ToolTip = name;
        return button;
    }

    private static WeatherInkText Text(string text, double size, string color, FontWeight? weight = null) => WeatherInkText.Of(text, size, color, weight);

    private static double InkLeft(string text, double size, FontWeight? weight = null)
        => text.Length == 0 ? 0 : WeatherInkText.MeasureGeometry(text, UI.PanelFont, size, weight ?? FontWeights.Normal, FontStyles.Normal, CultureInfo.CurrentUICulture, 1).Left;

    private string ToneColor(WarningTone tone) => tone switch
    {
        WarningTone.Yellow => Look.Hex("caution"),
        WarningTone.Orange => Look.Readable(NoticeTones.Warning, PanelThemes.TextContrast),
        WarningTone.Red => Look.Hex("danger"),
        _ => Look.Accent
    };

    private string AirColor(int aqi) => Look.Readable(WeatherText.AirColors[Math.Clamp(WeatherCodes.AqiBand(aqi), 1, 6) - 1]);

    private TemperatureUnit Unit => Prefs.Temperature;
    private WeatherInks Inks { get; set; } = null!;
    private string Degree(double? celsius) => WeatherText.Degree(celsius, Unit) ?? "";

    private static int TodayIndex(WeatherSnapshot s, DateTimeOffset now)
    {
        string today = WeatherClock.DateKey(now.DateTime);
        int index = Array.FindIndex(s.Days, day => day.Date == today);
        return index >= 0 ? index : Array.FindIndex(s.Days, day => day.Date == s.Today);
    }

    private static (DateTime? Rise, DateTime? Set) Sun(WeatherSnapshot s, DateTime date)
    {
        var day = s.Days.FirstOrDefault(point => point.Date == WeatherClock.DateKey(date));
        return day is null ? (null, null) : (WeatherText.Local(day.Sunrise), WeatherText.Local(day.Sunset));
    }
}
