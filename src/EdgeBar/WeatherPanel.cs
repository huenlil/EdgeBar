using System.Windows;
using System.Windows.Controls;
using EdgeBar.Core;
using EdgeBar.Core.Notices;
namespace EdgeBar;

public partial class MainWindow
{
    private WeatherView? _weatherView;
    private WeatherLive? _liveWeather;
    private System.Windows.Threading.DispatcherTimer? _weatherRelease;
    private DateTime? _weatherHiddenSince;

    internal void WeatherSelectionChanged(WeatherView? source = null)
    {
        var previous = _liveWeather;
        UpdateWeatherDemand();
        if (previous != _liveWeather)
        {
            if (_expanded) _compactWeatherDirty = true;
            else if (IsVisible) RenderCompact();
        }
        if (_weatherView is { } view && !ReferenceEquals(view, source) && IsVisible) view.ReloadSettings();
    }

    private void UpdateWeatherDemand()
    {
        var settings = _app.Settings;
        bool badge = IsVisible && !IsSuppressed && Settings.ShowsWeather(EffectiveStyle);
        bool alerts = settings.NoticesEnabled && (settings.Weather.Warnings || settings.Weather.RainAlerts);
        bool page = settings.MemoryMode == MemoryMode.Smooth && settings.WeatherPage;
        var key = !_app.Exiting && !_preview && IsLoaded && !WeatherData.Offline && (badge || alerts || page)
            ? WeatherSelection(settings) : null;
        if (_liveWeather?.Key == key) return;
        _liveWeather?.Release(CompactWeatherChanged);
        var app = _app;
        _liveWeather = key is null ? null : WeatherLive.Acquire(key, () => app.Settings.Weather, CompactWeatherChanged);
    }

    private static WeatherLive.Selection? WeatherSelection(AppSettings settings)
    {
        var city = settings.WeatherCities.ElementAtOrDefault(settings.WeatherSelected);
        if (city is null && !settings.Weather.UseLocation) return null;
        var source = settings.Weather.SourceFor(city);
        return new(city, source);
    }

    private void WeatherVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        _weatherHiddenSince = _weatherView?.IsVisible == false ? DateTime.UtcNow : null;
        ScheduleWeatherRelease();
    }

    internal void ScheduleWeatherRelease()
    {
        _weatherRelease?.Stop();
        if (_weatherHiddenSince is not { } hidden || _app.Exiting || Settings.MemoryMode == MemoryMode.Smooth) return;
        _weatherRelease ??= new(System.Windows.Threading.DispatcherPriority.ApplicationIdle, Dispatcher);
        _weatherRelease.Tick -= ReleaseWeatherTick;
        _weatherRelease.Tick += ReleaseWeatherTick;
        var remaining = hidden + _app.MemoryPlan.ReleaseAfter - DateTime.UtcNow;
        _weatherRelease.Interval = remaining > TimeSpan.Zero ? remaining : TimeSpan.FromMilliseconds(1);
        _weatherRelease.Start();
    }

    private void ReleaseWeatherTick(object? sender, EventArgs args)
    {
        _weatherRelease?.Stop();
        if (_weatherView?.IsVisible == false && ReleaseWeatherView()) _app.WeatherReleased();
    }

    private bool ReleaseWeatherView()
    {
        _weatherRelease?.Stop();
        _weatherHiddenSince = null;
        if (_weatherView is null) return false;
        _weatherView.IsVisibleChanged -= WeatherVisibilityChanged;
        _weatherView.Release();
        WeatherContent.Children.Clear();
        _weatherView = null;
        return true;
    }

#if MEM_BENCH
    internal void BenchReleaseHiddenTransientViews()
    {
        if (_weatherView?.IsVisible == false) ReleaseWeatherView();
        if (_agenda?.IsVisible == false) ReleaseAgendaPage();
    }
#endif

    private void CompactWeatherChanged() => Dispatcher.InvokeAsync(() =>
    {
        if (_expanded) { _compactWeatherDirty = true; return; }
        if (IsVisible && Settings.ShowsWeather(EffectiveStyle)) RenderCompact();
    });

    internal bool ShowsWeatherBadge => Settings.ShowsWeather(EffectiveStyle);

    internal WeatherLive.Reading? ReadingShown { get; set; }

    private FrameworkElement? CompactWeather(double scale)
    {
        if (!Settings.ShowsWeather(EffectiveStyle)) return null;
        var reading = ReadingShown ?? _liveWeather?.Displayed;
        if (reading is null && _preview && WeatherSelection(_app.Settings) is { } key)
            reading = WeatherLive.ForPreview(key);
        if (reading is null) return null;
        var phen = WeatherPhenomenon.Resolve(reading.Code, windKmh: reading.WindKmh, tempC: reading.Temperature, feelsLikeC: reading.Feels);
        var badge = CompactWeatherBadge.Build(reading.Name, reading.Temperature, reading.Feels, reading.Code, reading.Day, Settings.Weather, scale, Look.Primary, Look.Secondary, WeatherInks.For(Look),
            System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX, Look, reading.Warning, phen, CollapsedSurfaceOpacity);
        string help = reading.Warning is { } warn
            ? $"{reading.Name} · {warn.Summary} · {reading.At.ToLocalTime():g}"
            : $"{reading.Name} · {reading.At.ToLocalTime():g}";
        System.Windows.Automation.AutomationProperties.SetHelpText(badge, help);
        badge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        badge.Width = Math.Ceiling(badge.DesiredSize.Width);
        badge.Height = badge.DesiredSize.Height;
        return badge;
    }

    private void WeatherPage_Click(object sender, RoutedEventArgs e) => SelectPage(PanelPage.Weather);

    private void RenderWeather()
    {
        RefreshStatus();
        ShowPageContent(PanelPage.Weather);
        ModelToolbar.Visibility = ApplicationPages.Visibility = Visibility.Collapsed;
        ClockLabel.Visibility = Visibility.Visible;
        double width = ContentCanvas.Width, height = ContentCanvas.Height;
        if (!double.IsFinite(width) || !double.IsFinite(height)) return;
        ApplyPageHeader(PanelHeader.ForPanel(height));
        WeatherContent.Margin = new Thickness(_header.ContentSide, 0, _header.ContentSide, 14);
        if (_weatherView is null)
        {
            if (!_expanded && !_preview) return;
            _weatherView = new WeatherView(_app, this);
            _weatherView.IsVisibleChanged += WeatherVisibilityChanged;
            WeatherContent.Children.Add(_weatherView);
        }
        FitWeather();
    }

    internal void FitWeather()
    {
        if (_weatherView is null || !double.IsFinite(ContentCanvas.Width) || !double.IsFinite(ContentCanvas.Height)) return;
        double height = ContentCanvas.Height;
        var margin = WeatherContent.Margin;
        _weatherView.Render(ContentCanvas.Width, height, ContentCanvas.Width - margin.Left - margin.Right, height - _header.Row - margin.Top - margin.Bottom);
    }

    internal void OpenWeatherSettings(bool addCity = false)
    {
        if (addCity) _app.OpenWeatherAddCity(); else _app.OpenSettingsPage(SettingsWindow.WeatherSettingsPage);
    }

    internal bool HasActiveWeatherWarning(string? title)
    {
        if (!PanelPages.Shown(Settings, PanelPage.Weather)) return false;
        WeatherSnapshot? snapshot = _weatherView?.CurrentSnapshot;
        if (snapshot is null && WeatherData.TryReadActiveSnapshot(Settings, out var saved))
            snapshot = saved;
        return WeatherView.FindActiveWarningIndex(snapshot, title, _weatherView?.Clock?.Invoke()) >= 0;
    }

    internal void OpenWeatherWarningPage(bool byKey, EdgeBar.Core.Notices.Notice notice)
    {
        _app.Notices.Hub.MarkViewed(notice.Id);
        if (!HasActiveWeatherWarning(notice.Title))
        {
            OpenNoticesPage(byKey, notice.Id);
            return;
        }
        if (!_expanded)
        {
            SelectPage(PanelPage.Weather, remember: false);
            _keepPageOnOpen = true;
            try { OpenFromHotkey(byKey: byKey); } finally { _keepPageOnOpen = false; }
        }
        else
        {
            SelectPage(PanelPage.Weather);
        }
        _weatherView?.OpenWarningFor(notice.Title);
    }

    internal void ShowWeatherMenu(Button anchor, ContextMenu menu)
    {
        if (ReferenceEquals(anchor.ContextMenu, _toolbarMenu) && ToolbarMenuOpen) { CloseSourceMenu(); return; }
        ShowToolbarMenu(anchor, menu);
    }
    internal void CloseWeatherMenu() => CloseSourceMenu();
}

internal static class CompactWeatherBadge
{
    internal static FrameworkElement Build(
        string name,
        double temperature,
        double? feels,
        int? code,
        bool day,
        WeatherSettings weather,
        double scale,
        string ink,
        string secondary,
        WeatherInks inks,
        double dpi = 1,
        PanelLook? look = null,
        WeatherLive.WarningDigest? warning = null,
        WeatherPhenomenon? phenomenon = null,
        double? surfaceOpacity = null)
    {
        double height = 16 * scale, gap = 5 * scale;
        var badge = new StackPanel { Orientation = Orientation.Horizontal, Height = height };
        void Add(FrameworkElement child, double before)
        {
            child.VerticalAlignment = VerticalAlignment.Center;
            if (badge.Children.Count > 0) child.Margin = new Thickness(before, 0, 0, 0);
            badge.Children.Add(child);
        }
        if (weather.CompactCity && City.FirstOf(name) is { Length: > 0 } place)
            Add(new CompactWords(place, 12 * scale, secondary) { Height = height }, 0);
        double iconSide = 15 * scale;
        var activeLook = look ?? inks.Look;
        var dotPalette = WeatherDotPalette.For(activeLook, surfaceOpacity ?? activeLook.SurfaceOpacity);
        FrameworkElement glyph = weather.Style == WeatherViewStyle.DotMatrix
            ? new WeatherDotGlyph(phenomenon ?? WeatherPhenomenon.Resolve(code, tempC: temperature, feelsLikeC: feels), day, dotPalette) { Width = iconSide, Height = iconSide }
            : new WeatherIcon(WeatherIcons.For(code, day), inks, iconSide);
        if (warning is not null)
        {
            double dotSize = Math.Max(4.0, 4.5 * scale);
            var dotColor = warning.Tone switch
            {
                WarningTone.Red => activeLook.Hex("danger"),
                WarningTone.Orange => activeLook.Readable(NoticeTones.Warning, PanelThemes.TextContrast),
                WarningTone.Yellow => activeLook.Hex("caution"),
                _ => activeLook.Accent
            };
            var box = new Grid { Width = iconSide, Height = iconSide, IsHitTestVisible = false };
            box.Children.Add(glyph);
            box.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = dotSize,
                Height = dotSize,
                Fill = UI.Brush(dotColor),
                Stroke = UI.Brush(activeLook.Hex("surface")),
                StrokeThickness = Math.Max(0.8, 0.9 * scale),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false
            });
            glyph = box;
        }
        Add(new CompactMark(glyph) { Height = height }, gap);
        double shown = weather.CompactFeelsLike ? feels ?? temperature : temperature;
        string figure = WeatherText.Degree(shown, weather.Temperature) ?? "";
        string words = weather.CompactCondition && code is { } known ? WeatherText.Condition(known, day) + " " + figure : figure;
        Add(new CompactWords(words, 12.5 * scale, ink, FontWeights.SemiBold) { Height = height }, 4 * scale);
        return badge;
    }
}
