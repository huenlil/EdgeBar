namespace EdgeBar.Core;

public static class PanelPages
{
    public static readonly IReadOnlyList<PanelPage> Order = [PanelPage.Usage, PanelPage.Music, PanelPage.Monitor, PanelPage.Clipboard, PanelPage.Devices, PanelPage.Weather, PanelPage.Notices, PanelPage.Agenda, PanelPage.Dock];
    public static List<PanelPage> Normalize(IEnumerable<PanelPage>? order) => [.. (order ?? []).Where(page => Enum.IsDefined(page)).Concat(Order).Distinct()];

    public static bool Shown(AppSettings settings, PanelPage page) => page switch
    {
        PanelPage.Usage => settings.UsagePage, PanelPage.Music => settings.MusicPage, PanelPage.Monitor => settings.MonitorPage, PanelPage.Devices => settings.DevicesPage,
        PanelPage.Weather => settings.WeatherPage, PanelPage.Clipboard => settings.ClipboardPage, PanelPage.Notices => settings.NoticesPage, PanelPage.Agenda => settings.AgendaPage, PanelPage.Dock => settings.DockPage, _ => false
    };

    public static IReadOnlyList<PanelPage> Visible(AppSettings settings) => settings.PageOrder.Where(page => Shown(settings, page)).ToList();

    public static PanelPage FirstVisible(AppSettings settings)
    {
        foreach (var page in settings.PageOrder)
            if (Shown(settings, page)) return page;
        return PanelPage.Usage;
    }

    public static PanelPage Resolve(AppSettings settings, PanelPage wanted)
        => Shown(settings, wanted) ? wanted : FirstVisible(settings);

    public static PanelPage? Opening(DefaultPanelPage choice) => choice switch
    {
        DefaultPanelPage.Usage => PanelPage.Usage, DefaultPanelPage.Music => PanelPage.Music, DefaultPanelPage.Monitor => PanelPage.Monitor, DefaultPanelPage.Devices => PanelPage.Devices,
        DefaultPanelPage.Weather => PanelPage.Weather, DefaultPanelPage.Clipboard => PanelPage.Clipboard, DefaultPanelPage.Notices => PanelPage.Notices, DefaultPanelPage.Agenda => PanelPage.Agenda, DefaultPanelPage.Dock => PanelPage.Dock, _ => null
    };

    public const double MinWidth = 440, MaxWidth = 1200, MinHeight = 140, MaxHeight = 400;
    public static double MaxWidthOn(double workWidth, double scale = 1) => Math.Max(MinWidth, Math.Min(MaxWidth, Math.Floor((workWidth - 24) / scale)));

    public static (double MinWidth, double MaxWidth, double MinHeight, double MaxHeight) Limits(AppSettings settings, PanelPage page)
        => (page == PanelPage.Usage ? Math.Max(MinWidth, settings.MinimumWidth) : MinWidth, MaxWidth, MinHeight, MaxHeight);

    public static void SetSize(AppSettings settings, PanelPage page, double width, double height)
    {
        var (minWidth, maxWidth, minHeight, maxHeight) = Limits(settings, page);
        width = Math.Clamp(width, minWidth, Math.Max(minWidth, maxWidth)); height = Math.Clamp(height, minHeight, maxHeight);
        switch (page)
        {
            case PanelPage.Weather:
                if (settings.Weather.Style == WeatherViewStyle.DotMatrix) { settings.WeatherDotWidth = width; settings.WeatherDotHeight = height; }
                else { settings.WeatherWidth = width; settings.WeatherHeight = height; }
                break;
            case PanelPage.Music: settings.MusicWidth = width; settings.MusicHeight = height; break;
            case PanelPage.Monitor: settings.MonitorWidth = width; settings.MonitorHeight = height; break;
            case PanelPage.Devices: settings.DevicesWidth = width; settings.DevicesHeight = height; break;
            case PanelPage.Clipboard: settings.ClipboardWidth = width; settings.ClipboardHeight = height; break;
            case PanelPage.Notices: settings.NoticesWidth = width; settings.NoticesHeight = height; break;
            case PanelPage.Agenda: settings.AgendaWidth = width; settings.AgendaHeight = height; break;
            case PanelPage.Dock: settings.DockWidth = width; settings.DockHeight = height; break;
            default: settings.Width = width; settings.Height = height; break;
        }
    }

    public static (double Width, double Height) Size(AppSettings settings, PanelPage page) => page switch
    {
        PanelPage.Weather => settings.Weather.Style == WeatherViewStyle.DotMatrix
            ? (settings.WeatherDotWidth, settings.WeatherDotHeight)
            : (settings.WeatherWidth, settings.WeatherHeight),
        PanelPage.Music => (settings.MusicWidth, settings.MusicHeight),
        PanelPage.Monitor => (settings.MonitorWidth, settings.MonitorHeight),
        PanelPage.Devices => (settings.DevicesWidth, settings.DevicesHeight),
        PanelPage.Clipboard => (settings.ClipboardWidth, settings.ClipboardHeight),
        PanelPage.Notices => (settings.NoticesWidth, settings.NoticesHeight),
        PanelPage.Agenda => (settings.AgendaWidth, settings.AgendaHeight),
        PanelPage.Dock => (settings.DockWidth, settings.DockHeight),
        _ => (Math.Max(settings.Width, settings.MinimumWidth), settings.Height)
    };

    public static (double Width, double Height) Largest(AppSettings settings)
    {
        (double Width, double Height)? largest = null;
        foreach (var page in settings.PageOrder)
        {
            if (!Shown(settings, page)) continue;
            var size = Size(settings, page);
            largest = largest is { } previous ? (Math.Max(previous.Width, size.Width), Math.Max(previous.Height, size.Height)) : size;
        }
        return largest ?? Size(settings, PanelPage.Usage);
    }
}

public static class PanelScales
{
    public const int Default = 100;
    public static readonly IReadOnlyList<int> Choices = [100, 150];
    public static int Fit(int percent) => Choices.Contains(percent) ? percent : Default;
    public static double Factor(AppSettings settings) => Fit(settings.PanelScale) / 100d;
}
