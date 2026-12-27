using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using EdgeBar.Core.Agenda;
using EdgeBar.Core.Notices;

namespace EdgeBar.Core;

public enum CompactStyle { Notch, Capsule, Line }
public enum ScreenEdge { Top, Bottom, Left, Right }
public enum EdgeAnchor { Screen, Taskbar }
public enum WindowBehavior { Normal, Line, Hide, PassThrough }
public enum IndicatorOpens { Panel, Capsule, Notch }
public enum ScreenContext { Desktop, Maximized, Borderless, Exclusive, BackgroundFullscreen, Occupied }
public enum DisplayPlacement { Primary, Chosen }
public sealed record ChosenDisplay(string Id, string Name)
{
    public Guid? Profile { get; init; }
}
public sealed record FullscreenRule(string Name = "", string Path = "")
{
    public WindowBehavior? Maximized { get; init; }
    public WindowBehavior? Borderless { get; init; }
    public WindowBehavior? Exclusive { get; init; }
}
public sealed record IgnoredMediaApp(string AppId = "", string Name = "", string Path = "");
public enum ProviderId { Claude, Codex, Antigravity, Cursor, Custom = 7, GrokBot = 14, OpenCode = 17, OpenCodeGo = 18, OpenRouter = 19, Pi = 20, CommandCode = 22, CommandCodeApi = 23, Hermes = 43, Muse = 47 }
public enum SettingsTheme { System, Light, Dark }
public enum PanelPage { Usage, Music, Monitor, Clipboard, Devices, Notices, Agenda, Weather, Dock }
public enum DefaultPanelPage { Last, Usage, Music, Monitor, Clipboard, Devices, Hover, Notices, Agenda, Weather, Dock }
public enum MouseWheelAction { None, Pages, Volume }
public enum GripDoubleClick { AutoWidth, Move, Off }
public enum CompactMusicText { None, Title, Lyrics }
public enum PausedMusicHide { None, Text, Cover, Both }
public enum EqualizerMode { Flow = 0, Spectrum = 1 }
public enum QuotaRingStyle { Nested = 0, Single = 1, None = 2 }

public sealed record City(string Name, double Latitude, double Longitude, string LocationId = "")
{
    public string StorageKey() => FormattableString.Invariant($"city/{Uri.EscapeDataString(Name)}/{Latitude:R}/{Longitude:R}/{Uri.EscapeDataString(LocationId)}");

    public string? TimeZoneId { get; init; }
    public const string Separator = " · ";
    public static string[] SplitLevels(string full)
        => full.Split(Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    public static string Compose(params string?[] levels)
        => string.Join(Separator, levels.Where(level => !string.IsNullOrWhiteSpace(level)));

    [JsonIgnore] public string Brief => BriefOf(Name);
    public static string BriefOf(string full)
    {
        var levels = SplitLevels(full);
        return levels.Length <= 2 ? full : string.Join(Separator, levels[..2]);
    }
    public static string FirstOf(string full)
    {
        var levels = SplitLevels(full);
        return levels.Length == 0 ? "" : levels[0];
    }
    public static string WithoutDistrict(string full)
    {
        var levels = SplitLevels(full);
        return string.Join(Separator, levels.Length >= 4 ? levels[1..] : levels);
    }
    [JsonIgnore] public (string City, string Province) GeoParts => GeoPartsOf(Name);
    public string? CountryCode { get; init; }
    public static (string City, string Province) GeoPartsOf(string full)
    {
        var levels = SplitLevels(full);
        if (levels.Length >= 2) levels = levels[..^1];
        string province = levels.Length >= 2 ? levels[^1] : "";
        string city = levels.Length >= 3 ? levels[^2] : levels.Length > 0 ? levels[0] : "";
        return (city, province);
    }
}

public enum WeatherDomain { Current, Hourly, Daily, Minutely, Warning, Indices, Air, History }

public enum WeatherPane { Hours, Days, Details }
public enum TemperatureUnit { Celsius, Fahrenheit }
public enum WindUnit { Scale, Kmh, Ms, Mph }
public enum WeatherViewStyle { Standard = 0, DotMatrix = 1 }

public sealed class WeatherSettings
{
    public const string AutoSource = "auto";
    public string Source { get; set; } = AutoSource;
    public bool UseLocation { get; set; } = true;
    public bool LocationChosen { get; set; }
    public TemperatureUnit Temperature { get; set; }
    public WindUnit Wind { get; set; }
    public WeatherPane Pane { get; set; }
    public WeatherViewStyle Style { get; set; } = WeatherViewStyle.Standard;
    public WeatherDotBackdropMode DotBackdrop { get; set; } = WeatherDotBackdropMode.Auto;
    public bool Warnings { get; set; } = true;
    public bool RainAlerts { get; set; } = true;
    public bool CompactCity { get; set; }
    public bool CompactCondition { get; set; }
    public bool CompactFeelsLike { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string CwaApiKey { get; set; } = "";
    public string SourceFor(City? city) => AutoSource;

    public WeatherSettings Copy() => (WeatherSettings)MemberwiseClone();
    public void Normalize()
    {
        Source = AutoSource;
        if (!Enum.IsDefined(Temperature)) Temperature = TemperatureUnit.Celsius;
        if (!Enum.IsDefined(Wind)) Wind = WindUnit.Scale;
        if (!Enum.IsDefined(Pane)) Pane = WeatherPane.Hours;
        if (!Enum.IsDefined(Style)) Style = WeatherViewStyle.Standard;
        if (!Enum.IsDefined(DotBackdrop)) DotBackdrop = WeatherDotBackdropMode.Auto;
    }
}

public enum CompactPart { Rings, Music, Monitor, Equalizer, Clock, Transfer, Devices, Notices, Agents, Agenda, Weather, Dock }
public static class CompactParts
{
    public static IReadOnlyList<CompactPart> Default { get; } = [CompactPart.Rings, CompactPart.Music, CompactPart.Monitor, CompactPart.Transfer, CompactPart.Devices, CompactPart.Notices, CompactPart.Agenda, CompactPart.Weather, CompactPart.Equalizer, CompactPart.Clock, CompactPart.Dock];
    private static readonly IReadOnlyList<CompactPart> Missing = [CompactPart.Rings, CompactPart.Music, CompactPart.Monitor, CompactPart.Equalizer, CompactPart.Clock, CompactPart.Transfer, CompactPart.Devices, CompactPart.Notices, CompactPart.Agenda, CompactPart.Weather, CompactPart.Dock];
    public static List<CompactPart> Normalize(IEnumerable<CompactPart>? order) => [.. (order ?? []).Where(part => Enum.IsDefined(part) && part != CompactPart.Agents).Concat(Missing).Distinct()];
}
public enum ClockStyle { Minimal = 0, Digits = 2, Dots, Segment, Neon, Serif, Wide, Condensed, Pixel, Rounded }
public static class ClockStyles
{
    public static bool TryParse(string? name, out ClockStyle style)
    {
        style = ClockStyle.Minimal;
        if (string.Equals(name, "stacked", StringComparison.OrdinalIgnoreCase)) return true;
        return !string.IsNullOrEmpty(name) && char.IsAsciiLetter(name[0]) && Enum.TryParse(name, true, out style) && Enum.IsDefined(style);
    }
}
public enum ClockDatePosition { Right, Left, Above, Below }
public enum ClockDateFormat { MonthDaySlash, MonthDayDash, MonthDayWords, YearSlash, YearDash, YearWords, WorkWeek }
public enum ClockWeekday { After, Before, Hidden }
public enum ClockWeekdayFormat { Default, WorkWeek }
public static class ClockDates
{
    public static string Weekday(DateTime date, ClockWeekdayFormat weekdayFormat, bool english)
    {
        if (weekdayFormat == ClockWeekdayFormat.WorkWeek)
        {
            int week = System.Globalization.ISOWeek.GetWeekOfYear(date);
            int dayOfWeek = date.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)date.DayOfWeek;
            return $"WW{week:00}.{dayOfWeek}";
        }
        return english ? date.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture) : (Loc.IsTraditional ? "週" : "周") + "日一二三四五六"[(int)date.DayOfWeek];
    }
    public static string Text(DateTime date, ClockDateFormat format, ClockWeekday weekday, bool english, ClockWeekdayFormat weekdayFormat = ClockWeekdayFormat.Default)
    {
        if (format == ClockDateFormat.WorkWeek) return Weekday(date, ClockWeekdayFormat.WorkWeek, english);
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        string day = format switch
        {
            ClockDateFormat.MonthDayDash => date.ToString("MM-dd", invariant),
            ClockDateFormat.MonthDayWords => english ? date.ToString("MMM d", invariant) : $"{date.Month}月{date.Day}日",
            ClockDateFormat.YearSlash => english ? date.ToString("M/d/yyyy", invariant) : date.ToString("yyyy/M/d", invariant),
            ClockDateFormat.YearDash => date.ToString("yyyy-MM-dd", invariant),
            ClockDateFormat.YearWords => english ? date.ToString("MMM d, yyyy", invariant) : $"{date.Year}年{date.Month}月{date.Day}日",
            _ => date.ToString("M/d", invariant)
        };
        if (weekday == ClockWeekday.Hidden) return day;
        string name = Weekday(date, weekdayFormat, english);
        return weekday == ClockWeekday.Before ? name + " " + day : day + " " + name;
    }
}
public enum ClockColor { White, Amber, Cyan, Pink, Lime, Gradient, Cover, Custom }

public static class ClockColors
{
    public const string DefaultCustom = "#B9A8FF";
    public static readonly IReadOnlyList<ClockColor> Swatches = [ClockColor.Amber, ClockColor.Cyan, ClockColor.Pink, ClockColor.Lime];
    public static string Key(ClockColor color) => color.ToString().ToLowerInvariant();
    public static string Preset(ClockColor color) => color switch
    { ClockColor.Amber => "#FF9F43", ClockColor.Cyan => "#5CE1E6", ClockColor.Pink => "#FF8FB1", ClockColor.Lime => "#E4FF6A", _ => "#F5F5F7" };
    public static readonly string[] Sunset = ["#FFB38A", "#FF7EB3", "#B69CFF"];
    public static IReadOnlyList<(string Name, string[] Stops)> Gradients =>
    [
        (Loc.S("settings.sunset"), Sunset),
        (Loc.S("settings.ocean"), ["#7CF3FF", "#4FA8FF", "#6A6CFF"]),
        (Loc.S("settings.aurora"), ["#8BFFB0", "#5CE1E6", "#B69CFF"]),
        (Loc.S("settings.ember"), ["#FFE27A", "#FF9F43", "#FF5E5E"]),
        (Loc.S("clockface.neon"), ["#FF5CF0", "#A66BFF", "#5CE1E6"])
    ];
    public static ClockColor Shown(ClockColor chosen, bool highContrast) => highContrast ? ClockColor.White : chosen;
    public static bool Glows(ClockStyle style, bool highContrast) => !highContrast && style is ClockStyle.Neon or ClockStyle.Segment;
}

public sealed class AppEntry
{
    private ProviderId? _usageSource;
    private bool _usageSourceSet;
    public Guid InstanceId { get; set; } = Guid.NewGuid();
    [JsonConverter(typeof(QuotaSourceConverter))]
    public ProviderId QuotaSource { get; set; }
    public ProviderId? UsageSource
    {
        get => _usageSourceSet ? _usageSource : (ProviderCatalog.IsUsageSource(QuotaSource) ? QuotaSource : null);
        set { _usageSource = value; _usageSourceSet = true; }
    }
    public string Site { get; set; } = "";
    public string Script { get; set; } = "";
    public Guid SecretRevision { get; set; }
    public bool QuotaOnline { get; set; } = false;
    public bool AntigravityCli { get; set; }
    public bool AllowHttp { get; set; }
    public decimal? BalanceTarget { get; set; } = 100;
    [JsonIgnore] public string ConfigurationKey => ProviderCatalog.ConfigurationKey(this);
    [JsonIgnore] public ProviderId Id { get => QuotaSource; set => QuotaSource = value; }
    public string DisplayName { get; set; } = "";
    [JsonIgnore] public string Name => string.IsNullOrWhiteSpace(DisplayName) ? AppPresets.Name(QuotaSource) : DisplayName;
    public bool Enabled { get; set; } = true;
    public string ThemeColor { get; set; } = "";
    public string WarningColor { get; set; } = "";
    public string CriticalColor { get; set; } = "";
    [JsonIgnore] public string Theme => ThemeColor.Length > 0 ? ThemeColor : AppPresets.ThemeColor(QuotaSource);
    [JsonIgnore] public string Warning => WarningColor.Length > 0 ? WarningColor : AppPresets.WarningColor;
    [JsonIgnore] public string Critical => CriticalColor.Length > 0 ? CriticalColor : AppPresets.CriticalColor;
    public List<OffPeakPeriod> OffPeak { get; set; } = [];
    public string OffPeakColor { get; set; } = "";
    public string OffPeakWarningColor { get; set; } = "";
    public string OffPeakCriticalColor { get; set; } = "";
    public string SingleRingQuota { get; set; } = "";
    public List<string> RingQuotas { get; set; } = [];
    public List<string> CompactQuotas { get; set; } = [];
    public List<string> QuotaGroupOrder { get; set; } = [];
    public Dictionary<string, decimal> QuotaTargets { get; set; } = [];
    public bool IsOffPeak(DateTime local) => OffPeak?.Any(period => period.Contains(local)) == true;
    public DateTime? NextOffPeakChange(DateTime local)
    {
        if (OffPeak is not { Count: > 0 }) return null;
        bool now = IsOffPeak(local);
        var minute = local.Date.AddMinutes(local.Hour * 60 + local.Minute);
        return OffPeak.SelectMany(period => new[] { period.Start, period.End }).Distinct()
            .Select(boundary => local.Date.AddMinutes(boundary)).Select(at => at <= minute ? at.AddDays(1) : at)
            .Order().Cast<DateTime?>().FirstOrDefault(at => IsOffPeak(at!.Value) != now);
    }
    public AppEntry Copy()
    {
        var copy = (AppEntry)MemberwiseClone();
        copy.UsageSource = UsageSource;
        copy.OffPeak = [.. (OffPeak ?? []).Select(period => period.Copy())];
        copy.RingQuotas = [.. RingQuotas ?? []];
        copy.CompactQuotas = [.. CompactQuotas ?? []];
        copy.QuotaGroupOrder = [.. QuotaGroupOrder ?? []];
        copy.QuotaTargets = new(QuotaTargets ?? []);
        return copy;
    }
    public void Normalize()
    {
        UsageSource = UsageSource is { } usage && ProviderCatalog.IsUsageSource(usage) ? usage : null;
        Site = ProviderCatalog.NormalizeSite(Site ?? "", QuotaSource != ProviderId.Custom);
        Script ??= "";
        if (QuotaSource == ProviderId.Custom && Script.Trim().Length == 0) Script = ProviderScripts.Example;
        DisplayName = Regex.Replace(DisplayName ?? "", @"\s+", " ").Trim();
        if (DisplayName.Length > 64) DisplayName = DisplayName[..64];
        ThemeColor = AppPresets.NormalizeColor(ThemeColor);
        WarningColor = AppPresets.NormalizeColor(WarningColor);
        CriticalColor = AppPresets.NormalizeColor(CriticalColor);
        BalanceTarget = BalanceTarget is { } target && decimal.Round(target, 2, MidpointRounding.AwayFromZero) is > 0 and <= AppPresets.MaximumBalanceTarget and var rounded ? rounded : null;
        OffPeak = [.. (OffPeak ?? []).Where(period => period is not null).Take(AppPresets.MaximumOffPeakPeriods).Select(period => period.Normalized())];
        OffPeakColor = AppPresets.NormalizeColor(OffPeakColor);
        OffPeakWarningColor = AppPresets.NormalizeColor(OffPeakWarningColor);
        OffPeakCriticalColor = AppPresets.NormalizeColor(OffPeakCriticalColor);
        SingleRingQuota = (SingleRingQuota ?? "").Trim();
        if (SingleRingQuota.Length > 500) SingleRingQuota = "";
        RingQuotas = QuotaRing.Slots(RingQuotas);
        CompactQuotas = (CompactQuotas ?? []).Select(id => id?.Trim() ?? "").Where(id => id.Length is > 0 and <= 500).Distinct(StringComparer.Ordinal).Take(100).ToList();
        QuotaGroupOrder = (QuotaGroupOrder ?? []).Select(group => group?.Trim() ?? "").Where(group => group.Length is > 0 and <= 100).Distinct(StringComparer.Ordinal).Take(32).ToList();
        QuotaTargets = (QuotaTargets ?? []).Where(pair => pair.Key.Length is > 0 and <= 500 && pair.Value > 0 && pair.Value <= AppPresets.MaximumBalanceTarget).Take(32)
            .ToDictionary(pair => pair.Key, pair => decimal.Round(pair.Value, 2, MidpointRounding.AwayFromZero));
    }
}

public sealed class OffPeakPeriod
{
    public const int Day = 24 * 60;
    public int Start { get; set; }
    public int End { get; set; } = 8 * 60;
    public OffPeakPeriod Copy() => (OffPeakPeriod)MemberwiseClone();
    public OffPeakPeriod Normalized() => new() { Start = Math.Clamp(Start, 0, Day - 1), End = Math.Clamp(End, 0, Day - 1) };
    public bool Contains(DateTime local)
    {
        int minute = local.Hour * 60 + local.Minute;
        return Start < End ? minute >= Start && minute < End : Start == End || minute >= Start || minute < End;
    }
    public static string Format(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";
    public static bool TryParse(string text, out int minutes)
    {
        minutes = 0;
        var match = Regex.Match(text.Trim().Replace('：', ':'), @"^(\d{1,2})(?::?(\d{2}))?$");
        if (!match.Success) return false;
        int hour = int.Parse(match.Groups[1].Value), minute = match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : 0;
        if (hour > 23 || minute > 59) return false;
        minutes = hour * 60 + minute;
        return true;
    }
}

public static class AppPresets
{
    public const int MaximumShownApps = 7;
    public const int MaximumFullscreenExceptions = 32;
    public const int MaximumIgnoredMediaApps = 32;
    public const string WarningColor = "#E5C890", CriticalColor = "#E78284";
    public const int MaximumOffPeakPeriods = 6;
    public const decimal MaximumBalanceTarget = 1_000_000_000;
    public const double WarningPercent = 70, CriticalPercent = 90;
    public const double MinimumColumnWidth = 150;
    public static readonly string[] Palette =
    [
        "#E5A385", "#F0B37E", "#E5C890", "#98DBB0", "#7FD1C4", "#9CB9FF",
        "#B9A8FF", "#E7A0D0", "#E78284", "#D4D5DF", "#8E8E93", "#F5F5F7"
    ];
    public static string Name(ProviderId id) => ProviderCatalog.Name(id);
    public static string ThemeColor(ProviderId id) => id switch
    { ProviderId.Claude => "#E5A385", ProviderId.Codex => "#98DBB0", ProviderId.Antigravity => "#9CB9FF", ProviderId.OpenCode => "#8E8E93", ProviderId.CommandCode => "#7A60E3", ProviderId.Muse => "#3D8BFF",
      ProviderId.OpenCodeGo or ProviderId.CommandCodeApi or ProviderId.OpenRouter or ProviderId.Custom => ManualColor, _ => "#D4D5DF" };
    public const string ManualColor = "#CC9EED";
    public static int Level(double usedPercent) => usedPercent >= CriticalPercent ? 2 : usedPercent >= WarningPercent ? 1 : 0;
    public static bool IsColor(string value) => Regex.IsMatch(value, "^#[0-9A-Fa-f]{6}$");
    public static string NormalizeColor(string? value)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 6 && Regex.IsMatch(text, "^[0-9A-Fa-f]{6}$")) text = "#" + text;
        return IsColor(text) ? "#" + text[1..].ToUpperInvariant() : "";
    }
}

public enum PanelSize { Compact, Standard, Spacious }

public static class PanelSizes
{
    public static (double Width, double Height) For(PanelSize size, int apps)
    {
        int columns = Math.Max(1, apps);
        static double Round(double value) => Math.Ceiling(value / 10) * 10;
        var (width, height) = (size, columns) switch
        {
            (PanelSize.Compact, 1) => (500d, 170d), (PanelSize.Standard, 1) => (550d, 200d), (PanelSize.Spacious, 1) => (630d, 220d),
            (PanelSize.Compact, 2) => (500d, 150d), (PanelSize.Standard, 2) => (520d, 200d), (PanelSize.Spacious, 2) => (760d, 310d),
            (PanelSize.Compact, 3) => (530d, 160d), (PanelSize.Standard, 3) => (730d, 240d), (PanelSize.Spacious, 3) => (860d, 310d),
            (PanelSize.Compact, 4) => (700d, 170d), (PanelSize.Standard, 4) => (760d, 240d), (PanelSize.Spacious, 4) => (1100d, 310d),
            (PanelSize.Compact, _) => (Round(columns * 170 + 12), 170d),
            (PanelSize.Spacious, _) => (Round(columns * 270 + 12), 310d),
            _ => (Round(columns * 187 + 12), 240d)
        };
        return (Math.Clamp(width, 440, 1200), Math.Clamp(height, 140, 400));
    }
    public static string Name(PanelSize size) => size switch { PanelSize.Compact => Loc.S("settings.compact"), PanelSize.Spacious => Loc.S("settings.spacious"), _ => Loc.S("settings.standard") };
}

public static class ShelfSizes
{
    public static readonly (double Width, double Height) Default = (620, 220);
    public static (double Width, double Height) For(PanelSize size) => size switch
    { PanelSize.Compact => (480, 160), PanelSize.Spacious => (860, 320), _ => Default };
}

public static class MonitorSizes
{
    public static readonly (double Width, double Height) Default = (620, 220);
    public static (double Width, double Height) For(PanelSize size) => size switch
    { PanelSize.Compact => (480, 160), PanelSize.Spacious => (860, 320), _ => Default };
}

public sealed class AppSettings
{
    private List<AppEntry>? _apps;
    private List<CompactReading>? _readings;
    private List<ExpandedReading>? _expanded;
    private List<CompactPart> _notchOrder = [.. CompactParts.Default], _capsuleOrder = [.. CompactParts.Default];
    private List<PanelPage> _pageOrder = [.. PanelPages.Order];
    private int _equalizerBars = CompactMusicLayout.DefaultBars, _musicEqualizerBars = 5;
    private EqualizerMode _equalizerMode = EqualizerMode.Flow;
    private PausedMusicHide _musicPausedHide;
    private MusicGestureAction _musicDragLeft = MusicGestureAction.PreviousTrack, _musicDragRight = MusicGestureAction.NextTrack,
        _musicDragUp = MusicGestureAction.PlayerVolumeUp, _musicDragDown = MusicGestureAction.PlayerVolumeDown,
        _musicSwipeLeft = MusicGestureAction.PreviousTrack, _musicSwipeRight = MusicGestureAction.NextTrack;
    public string AppVersion { get; set; } = "";
    public bool LaunchAtStartup { get; set; }
    public bool ShowTrayIcon { get; set; } = true;
    public SettingsTheme Theme { get; set; } = SettingsTheme.System;
    public string PanelTheme { get; set; } = PanelThemes.Dark;
    public Dictionary<string, ThemeChoices> ThemeChoices { get; set; } = [];
    public string ThemeDaylight { get; set; } = "";
    public string Language { get; set; } = Loc.TraditionalChinese;
    public string UiFont { get; set; } = "";
    public bool SettingsFollowsFont { get; set; }
    public CompactStyle Style { get; set; } = CompactStyle.Notch;
    public CompactStyle ShapeStyle { get; set; } = CompactStyle.Notch;
    public double NotchWidth { get; set; } = CollapsedLimits.NotchWidthDefault;
    public double NotchHeight { get; set; } = CollapsedLimits.NotchHeightDefault;
    public double NotchOffsetX { get; set; } = CollapsedLimits.OffsetDefault;
    public ScreenEdge NotchEdge { get; set; } = ScreenEdge.Top;
    public EdgeAnchor? NotchAnchor { get; set; }
    public ScreenEdge LineEdge { get; set; } = ScreenEdge.Top;
    public EdgeAnchor? LineAnchor { get; set; }
    public (ScreenEdge Edge, bool OverTaskbar) Dock(CompactStyle style) => style switch
    {
        CompactStyle.Notch => (NotchEdge, Anchor(style, NotchEdge, NotchAnchor) == EdgeAnchor.Screen),
        CompactStyle.Line => (LineEdge, Anchor(style, LineEdge, LineAnchor) == EdgeAnchor.Screen),
        _ => (ScreenEdge.Top, true)
    };
    public static EdgeAnchor Anchor(CompactStyle style, ScreenEdge edge, EdgeAnchor? chosen)
        => chosen ?? (style == CompactStyle.Notch && edge == ScreenEdge.Top ? EdgeAnchor.Screen : EdgeAnchor.Taskbar);
    public ScreenEdge CompactEdge(CompactStyle style) => style == CompactStyle.Line ? LineEdge : style == CompactStyle.Notch ? NotchEdge : ScreenEdge.Top;
    public double CapsuleWidth { get; set; } = CollapsedLimits.CapsuleWidthDefault;
    public double CapsuleHeight { get; set; } = CollapsedLimits.CapsuleHeightDefault;
    public double CapsuleOffsetX { get; set; } = CollapsedLimits.OffsetDefault;
    public double CapsuleTop { get; set; } = CollapsedLimits.CapsuleTopDefault;
    public double LineLength { get; set; } = CollapsedLimits.LineLengthDefault;
    public double LineThickness { get; set; } = CollapsedLimits.LineThicknessDefault;
    public double LineTop { get; set; } = CollapsedLimits.LineTopDefault;
    public double LineOffsetX { get; set; } = CollapsedLimits.OffsetDefault;
    public IndicatorOpens LineOpens { get; set; }
    public string HideHotkey { get; set; } = "";
    public string ExpandHotkey { get; set; } = "";
    public string ResizeHotkey { get; set; } = "";
    public string MoveHotkey { get; set; } = "";
    public string ClickThroughHotkey { get; set; } = "";
    public string SettingsHotkey { get; set; } = "";
    public string Page1Hotkey { get; set; } = "";
    public string Page2Hotkey { get; set; } = "";
    public string Page3Hotkey { get; set; } = "";
    public string Page4Hotkey { get; set; } = "";
    public string Page5Hotkey { get; set; } = "";
    public string Page6Hotkey { get; set; } = "";
    public string Page7Hotkey { get; set; } = "";
    public string Page8Hotkey { get; set; } = "";
    public string Page9Hotkey { get; set; } = "";
    public string Page10Hotkey { get; set; } = "";
    public string RefreshHotkey { get; set; } = "";
    public string CycleStyleHotkey { get; set; } = "";
    public string LineStyleHotkey { get; set; } = "";
    public string NextProfileHotkey { get; set; } = "";
    public string HoldClickThroughHotkey { get; set; } = "";
    public string ReleaseMemoryHotkey { get; set; } = "";
    public string DockMenuHotkey { get; set; } = "";
    public string Hotkey(HotkeyKind kind) => (kind switch
    {
        HotkeyKind.Hide => HideHotkey, HotkeyKind.Expand => ExpandHotkey, HotkeyKind.Resize => ResizeHotkey, HotkeyKind.Move => MoveHotkey,
        HotkeyKind.ClickThrough => ClickThroughHotkey, HotkeyKind.OpenSettings => SettingsHotkey, HotkeyKind.Page1 => Page1Hotkey,
        HotkeyKind.Page2 => Page2Hotkey, HotkeyKind.Page3 => Page3Hotkey, HotkeyKind.Page4 => Page4Hotkey,
        HotkeyKind.Page5 => Page5Hotkey, HotkeyKind.Page6 => Page6Hotkey, HotkeyKind.Page7 => Page7Hotkey, HotkeyKind.Page8 => Page8Hotkey,
        HotkeyKind.Page9 => Page9Hotkey, HotkeyKind.Page10 => Page10Hotkey, HotkeyKind.Refresh => RefreshHotkey,
        HotkeyKind.CycleStyle => CycleStyleHotkey, HotkeyKind.LineStyle => LineStyleHotkey, HotkeyKind.NextProfile => NextProfileHotkey,
        HotkeyKind.HoldClickThrough => HoldClickThroughHotkey,
        HotkeyKind.Notices => NoticeHotkey, HotkeyKind.ReleaseMemory => ReleaseMemoryHotkey, HotkeyKind.DockMenu => DockMenuHotkey, _ => ""
    }) ?? "";
    public void SetHotkey(HotkeyKind kind, string value)
    {
        switch (kind)
        {
            case HotkeyKind.Hide: HideHotkey = value; break;
            case HotkeyKind.Expand: ExpandHotkey = value; break;
            case HotkeyKind.Resize: ResizeHotkey = value; break;
            case HotkeyKind.Move: MoveHotkey = value; break;
            case HotkeyKind.ClickThrough: ClickThroughHotkey = value; break;
            case HotkeyKind.OpenSettings: SettingsHotkey = value; break;
            case HotkeyKind.Page1: Page1Hotkey = value; break;
            case HotkeyKind.Page2: Page2Hotkey = value; break;
            case HotkeyKind.Page3: Page3Hotkey = value; break;
            case HotkeyKind.Page4: Page4Hotkey = value; break;
            case HotkeyKind.Page5: Page5Hotkey = value; break;
            case HotkeyKind.Page6: Page6Hotkey = value; break;
            case HotkeyKind.Page7: Page7Hotkey = value; break;
            case HotkeyKind.Page8: Page8Hotkey = value; break;
            case HotkeyKind.Page9: Page9Hotkey = value; break;
            case HotkeyKind.Page10: Page10Hotkey = value; break;
            case HotkeyKind.Refresh: RefreshHotkey = value; break;
            case HotkeyKind.CycleStyle: CycleStyleHotkey = value; break;
            case HotkeyKind.LineStyle: LineStyleHotkey = value; break;
            case HotkeyKind.NextProfile: NextProfileHotkey = value; break;
            case HotkeyKind.HoldClickThrough: HoldClickThroughHotkey = value; break;
            case HotkeyKind.Notices: NoticeHotkey = value; break;
            case HotkeyKind.ReleaseMemory: ReleaseMemoryHotkey = value; break;
            case HotkeyKind.DockMenu: DockMenuHotkey = value; break;
        }
    }
    public bool ClickThrough { get; set; }
    public bool ClickThroughByRule { get; set; }
    public bool ClickThroughPanel { get; set; }
    public bool ClickThroughKeyboard { get; set; }
    public bool MusicPage { get; set; } = true;
    public double MusicWidth { get; set; } = 440;
    public double MusicHeight { get; set; } = 200;
    public bool NotchSummary { get; set; } = true;
    public bool NotchMusic { get; set; } = true;
    public bool CapsuleSummary { get; set; } = true;
    public bool QuotaRingLetters { get; set; }
    public bool QuotaRingNames { get; set; }
    public bool QuotaRingLabels { get; set; }
    public bool QuotaRingFigures { get; set; }
    public bool QuotaRingResets { get; set; }
    [JsonIgnore] public bool ShowsQuotaRings => QuotaRingStyle != QuotaRingStyle.None;
    [JsonIgnore] private bool ChoosesQuotaDetails => QuotaRingNames || QuotaRingLabels || QuotaRingFigures || QuotaRingResets;
    [JsonIgnore] public bool ShowsQuotaDetails => !ShowsQuotaRings || ChoosesQuotaDetails;
    [JsonIgnore] public bool WritesQuotaName => QuotaRingNames || !ShowsQuotaRings && !ChoosesQuotaDetails;
    [JsonIgnore] public bool WritesQuotaFigure => QuotaRingFigures || !ShowsQuotaRings && !ChoosesQuotaDetails;
    public QuotaRingStyle QuotaRingStyle { get => _quotaRingStyle; set => _quotaRingStyle = Enum.IsDefined(value) ? value : QuotaRingStyle.Single; }
    private QuotaRingStyle _quotaRingStyle = QuotaRingStyle.Single;
    public bool QuotaRingRemaining { get; set; }
    public bool CapsuleMusic { get; set; } = true;
    public bool NotchEqualizer { get; set; } = true;
    public bool CapsuleEqualizer { get; set; } = true;
    public bool EqualizerAlways { get; set; }
    public int EqualizerBars { get => _equalizerBars; set => _equalizerBars = CompactMusicLayout.SafeBars(value); }
    public ClockColor EqualizerColor { get; set; } = ClockColor.Cover;
    public string EqualizerCustomColor { get; set; } = ClockColors.DefaultCustom;
    public bool NotchClock { get; set; } = true;
    public bool CapsuleClock { get; set; } = true;
    public bool NotchTransfer { get; set; }
    public bool CapsuleTransfer { get; set; }
    public ClockStyle ClockStyle { get; set; }
    public ClockColor ClockColor { get; set; }
    public string ClockCustomColor { get; set; } = ClockColors.DefaultCustom;
    public List<string> ClockGradient { get; set; } = [.. ClockColors.Sunset];
    public bool Clock24Hour { get; set; } = true;
    public bool ClockSeconds { get; set; }
    public bool ClockDate { get; set; }
    public ClockDatePosition ClockDatePosition { get; set; }
    public ClockDateFormat ClockDateFormat { get; set; }
    public ClockWeekday ClockWeekday { get; set; }
    public ClockWeekdayFormat ClockWeekdayFormat { get; set; }
    public CompactMusicText MusicText { get; set; }
    public bool MusicTrackNotice { get; set; } = true;
    public bool MusicTrackNoticeInPart { get; set; }
    public bool MusicInstrumentalTitle { get; set; }
    public bool MusicLyricAutoWidth { get; set; }
    public bool MusicTitleAutoWidth { get; set; }
    public PausedMusicHide MusicPausedHide { get => _musicPausedHide; set => _musicPausedHide = Enum.IsDefined(value) ? value : PausedMusicHide.None; }
    public bool MusicCompactCover { get; set; } = true;
    public bool MusicPageCover { get; set; } = true;
    public bool MusicIndicatorProgress { get; set; } = true;
    public bool LyricsEnabled { get; set; } = true;
    public bool MusicSimulatedKaraoke { get; set; }
    public MusicLyricsLayout MusicLyricsLayout { get; set; } = MusicLyricsLayout.Columns;
    public MusicLyricsAlign MusicLyricsAlign { get; set; } = MusicLyricsAlign.Left;
    public MusicCaptionOrder MusicCaptionOrder { get => _musicCaptionOrder; set => _musicCaptionOrder = Enum.IsDefined(value) ? value : MusicCaptionOrder.TitleArtist; }
    private MusicCaptionOrder _musicCaptionOrder = MusicCaptionOrder.TitleArtist;
    public MusicBackdrop MusicCompactBackdrop { get => _musicCompactBackdrop; set => _musicCompactBackdrop = Enum.IsDefined(value) ? value : MusicBackdrop.None; }
    private MusicBackdrop _musicCompactBackdrop = MusicBackdrop.None;
    public MusicBackdrop MusicBackdrop { get => _musicBackdrop; set => _musicBackdrop = Enum.IsDefined(value) ? value : MusicBackdrop.None; }
    private MusicBackdrop _musicBackdrop = MusicBackdrop.None;
    public MusicGestureAction MusicDragLeft { get => _musicDragLeft; set => _musicDragLeft = Gesture(value); }
    public MusicGestureAction MusicDragRight { get => _musicDragRight; set => _musicDragRight = Gesture(value); }
    public MusicGestureAction MusicDragUp { get => _musicDragUp; set => _musicDragUp = Gesture(value); }
    public MusicGestureAction MusicDragDown { get => _musicDragDown; set => _musicDragDown = Gesture(value); }
    public MusicGestureAction MusicSwipeLeft { get => _musicSwipeLeft; set => _musicSwipeLeft = Gesture(value); }
    public MusicGestureAction MusicSwipeRight { get => _musicSwipeRight; set => _musicSwipeRight = Gesture(value); }
    private static MusicGestureAction Gesture(MusicGestureAction value) => Enum.IsDefined(value) ? value : MusicGestureAction.None;
    public int MusicEqualizerBars { get => _musicEqualizerBars; set => _musicEqualizerBars = CompactMusicLayout.SafeBars(value); }
    public EqualizerMode EqualizerMode { get => _equalizerMode; set => _equalizerMode = Enum.IsDefined(value) ? value : EqualizerMode.Flow; }
    public ClockColor MusicLyricColor { get; set; } = ClockColor.Cover;
    public string MusicLyricCustomColor { get; set; } = ClockColors.DefaultCustom;
    public bool AppleMusicFullControl { get; set; }
    public List<IgnoredMediaApp> IgnoredMediaApps { get; set; } = [];
    public DefaultPanelPage DefaultPage { get; set; }
    public bool RightClickSettings { get; set; } = true;
    public bool PanelHandles { get; set; } = true;
    public bool ExpandAtPointer { get; set; }
    public MouseWheelAction MouseWheel { get; set; } = MouseWheelAction.Pages;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? MouseWheelPages { get; set; }
    public PanelPage LastPage { get; set; }
    public double Width { get; set; } = 520;
    public double Height { get; set; } = 200;
    public PanelSize? QuickSize { get; set; }
    public int PanelScale { get; set; } = PanelScales.Default;
    public int CompactSurfaceTransparency { get; set; }
    public int ExpandedSurfaceTransparency { get; set; }
    public int CompactRimTransparency { get; set; }
    public int ExpandedRimTransparency { get; set; }
    public int CompactContentTransparency { get; set; }
    public int ExpandedContentTransparency { get; set; }
    public const int MaxSurfaceTransparency = 100;
    public const int MaxContentTransparency = 70;
    public const int MaxGlassTransparency = 90;
    public int SurfaceTransparencyOf(bool expanded) => expanded ? ExpandedSurfaceTransparency : CompactSurfaceTransparency;
    public int RimTransparencyOf(bool expanded) => expanded ? ExpandedRimTransparency : CompactRimTransparency;
    public int ContentTransparencyOf(bool expanded) => expanded ? ExpandedContentTransparency : CompactContentTransparency;
    [JsonIgnore] public bool SeeThrough => CompactSurfaceTransparency > 0 || ExpandedSurfaceTransparency > 0
        || CompactContentTransparency > 0 || ExpandedContentTransparency > 0;
    public int OpenDelay { get; set; } = 0;
    public bool ClickToExpand { get; set; }
    public int CloseDelay { get; set; } = 0;
    public int AnimationDuration { get; set; } = 360;
    public bool Animations { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = true;
    public bool ForceTopmost { get; set; }
    public bool WindowCapture { get; set; }
    public bool PixelShift { get; set; }
    public WindowBehavior Maximized { get; set; } = WindowBehavior.Line;
    public WindowBehavior Borderless { get; set; } = WindowBehavior.Hide;
    public WindowBehavior Exclusive { get; set; } = WindowBehavior.Hide;
    public WindowBehavior Occupied { get; set; } = WindowBehavior.Line;
    public bool BackgroundWindows { get; set; } = true;
    public List<FullscreenRule> FullscreenRules { get; set; } = [];
    public sealed record LegacyFullscreenException(string Name = "", string Path = "");
    public List<LegacyFullscreenException> FullscreenExceptions { get; set; } = [];
    public DisplayPlacement Display { get; set; }
    public List<ChosenDisplay> DisplayMonitors { get; set; } = [];
    public bool UsagePage { get; set; } = true;
    public bool MonitorPage { get; set; } = true;
    public double MonitorWidth { get; set; } = MonitorSizes.Default.Width;
    public bool ClipboardPage { get; set; } = true;
    public double ClipboardWidth { get; set; } = ShelfSizes.Default.Width;
    public double ClipboardHeight { get; set; } = ShelfSizes.Default.Height;
    public bool ClipboardRecord { get; set; } = true;
    public bool ClipboardCopyNotice { get; set; } = true;
    public bool ClipboardClickCopyOnly { get; set; }
    public List<string> ClipboardExcluded { get; set; } = [];
    public bool ClipboardKeepHistory { get; set; }
    public HistoryLength ClipboardKeepFor { get; set; } = HistoryLength.Month;
    public TransferDragOut TransferDragOut { get; set; } = TransferDragOut.Copy;
    public bool TransferRemoveAfterCopyDrop { get; set; }
    public ShelfShown ShelfShown { get; set; } = ShelfShown.Both;
    public ShelfArrangement ShelfArrangement { get; set; } = ShelfArrangement.Split;
    public bool ShelfSameSideStack { get; set; } = true;
    public double ShelfFileShare { get; set; } = ShelfLayout.DefaultShare;
    public bool ShelfStripWheelSwitch { get; set; }
    public bool ShelfMiddleSwitch { get; set; } = true;
    public bool ShelfSwipeSwitch { get; set; } = true;
    public ClipView ShelfClipView { get; set; } = ClipView.Single;
    public FileView ShelfFileView { get; set; } = FileView.Two;
    public double MonitorHeight { get; set; } = MonitorSizes.Default.Height;
    public MonitorPalette MonitorPalette { get; set; } = MonitorPalette.Theme;
    public MonitorCustomColors MonitorCustomColors { get; set; } = new();
    public string? CompactWarningColor { get; set; }
    public string? CompactCriticalColor { get; set; }
    public CoreDisplay CoreDisplay { get; set; } = CoreDisplay.Auto;
    public int CoreMatrixColumns { get; set; }
    [JsonPropertyName("ExpandedLayoutGrid")]
    public List<ExpandedGridTile>? ExpandedGridTiles { get; set; }
    public bool ExpandedCustomCards { get; set; }
    public List<ExpandedCard> ExpandedCardOrder { get; set; } = [];
    public List<MonitorPreset> MonitorPresets { get; set; } = [];
    public TrafficPeriod MonitorTrafficPeriod { get; set; } = TrafficPeriod.Today;
    public bool MonitorShowFree { get; set; }
    public bool MonitorProcesses { get; set; } = true;
    public ProcessSort MonitorSort { get; set; }
    public MonitorMain MonitorMain { get; set; }
    public string? MonitorGpu { get; set; }
    public string? MonitorGpuName { get; set; }
    public GpuUsageSource MonitorGpuUsage { get; set; }
    public bool MonitorTemperatures { get; set; } = true;
    public bool MonitorStorage { get; set; } = true;
    public bool MonitorPower { get; set; } = true;
    // The maximum number of saved cities. Kept as one constant so the settings page and Normalize enforce the same limit.
    public const int MaxWeatherCities = 10;
    public bool WeatherPage { get; set; } = true;
    public double WeatherWidth { get; set; } = 760;
    public double WeatherHeight { get; set; } = 350;
    public double WeatherDotWidth { get; set; } = 650;
    public double WeatherDotHeight { get; set; } = 250;
    public int WeatherLayout { get; set; } = 2;
    public List<City> WeatherCities { get; set; } = [];
    public int WeatherSelected { get; set; } = -1;
    public WeatherSettings Weather { get; set; } = new();
    public bool DevicesPage { get; set; } = true;
    public double DevicesWidth { get; set; } = 460;
    public double DevicesHeight { get; set; } = 200;
    public bool AgendaPage { get; set; } = true;
    public double AgendaWidth { get; set; } = 760;
    public double AgendaHeight { get; set; } = 330;
    public bool DockPage { get; set; } = true;
    public double DockWidth { get; set; } = 560;
    public double DockHeight { get; set; } = 190;
    public DockViewMode DockView { get; set; } = DockViewMode.Grid;
    public List<DockItem> DockItems { get; set; } = [];
    public AgendaView AgendaView { get; set; }
    public bool AgendaBlocks { get; set; }
    public bool NotchAgenda { get; set; }
    public bool CapsuleAgenda { get; set; }
    public AgendaStripMode AgendaStripMode { get; set; }
    public bool AgendaStripEvents { get; set; } = true;
    public bool AgendaStripTodos { get; set; } = true;
    public bool AgendaStripNote { get; set; } = true;
    public AgendaStripEventForm AgendaStripEventForm { get; set; }
    public AgendaStripTodoForm AgendaStripTodoForm { get; set; }
    public AgendaWeekStart AgendaWeekStart { get; set; }
    public int AgendaEventMinutes { get; set; } = AgendaCalendar.DefaultEventLength;
    public int? AgendaRemindTimed { get; set; } = AgendaReminders.DefaultTimed;
    public int? AgendaRemindAllDay { get; set; } = AgendaReminders.DefaultAllDay;
    public int AgendaSnoozeMinutes { get; set; } = AgendaReminders.DefaultSnooze;
    public AgendaLeftTodos AgendaLeftTodos { get; set; }
    public AgendaDoneTodos AgendaDoneTodos { get; set; }
    public bool AgendaFromNotices { get; set; } = true;
    public bool AgendaRemindOthers { get; set; }
    public int? AgendaRemind(bool allDay) => allDay ? AgendaRemindAllDay : AgendaRemindTimed;
    public List<DeviceChoice> DeviceChoices { get; set; } = [];
    public bool DeviceFigures { get; set; } = true;
    public int DeviceLowPercent { get; set; } = Devices.DefaultLowPercent;
    public int DeviceWarningPercent { get; set; } = Devices.DefaultWarningPercent;
    public bool DeviceBatteryEstimates { get; set; }
    public bool DeviceConnectNotice { get; set; } = true;
    public bool DeviceBatteryNotice { get; set; } = true;
    public bool NotchWeather { get; set; } = true;
    public bool CapsuleWeather { get; set; } = true;
    public bool NotchDock { get; set; } = true;
    public bool CapsuleDock { get; set; } = true;
    public bool NotchDevices { get; set; }
    public bool CapsuleDevices { get; set; }
    public bool NotchNotices { get; set; }
    public bool CapsuleNotices { get; set; }
    public List<string> AgentHarnessesFound { get; set; } = [];
    public List<EdgeBar.Core.Agents.WslAgentEntry> AgentWslFound { get; set; } = [];
    public List<string> AgentApprovalsHeld { get; set; } = [];
    public List<string> AgentQuestionsHeld { get; set; } = [];
    public List<string> AgentHarnessesSeen { get; set; } = [];
    public List<EdgeBar.Core.Agents.AgentStyle> AgentStyles { get; set; } = [EdgeBar.Core.Agents.AgentStyle.Default()];
    public Dictionary<string, string> AgentStyleOf { get; set; } = new(StringComparer.Ordinal);

    public EdgeBar.Core.Agents.AgentStyle AgentStyleFor(string? harness)
    {
        var styles = AgentStyles is { Count: > 0 } ? AgentStyles : [EdgeBar.Core.Agents.AgentStyle.Default()];
        return harness is not null && AgentStyleOf is not null && AgentStyleOf.TryGetValue(harness, out var id) && styles.FirstOrDefault(style => style.Id == id) is { } chosen ? chosen : styles[0];
    }
    public bool MonitorFrames { get; set; }
    [JsonPropertyName("ExpandedReadings"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ExpandedReading>? ExpandedTable { get => _expanded; set => _expanded = value; }
    public bool ShowsExpanded(ExpandedItem item) => ExpandedReadings.Any(reading => reading.Item == item && reading.Visible);
    [JsonIgnore]
    public List<ExpandedReading> ExpandedReadings
    {
        get => _expanded ?? ExpandedMonitor.Defaults(MonitorProcesses, MonitorStorage, MonitorPower, MonitorFrames);
        set => _expanded = value;
    }
    public bool NotchMonitor { get; set; }
    public bool CapsuleMonitor { get; set; }
    public List<CompactPart> NotchOrder { get => _notchOrder; set => _notchOrder = CompactParts.Normalize(value); }
    public List<CompactPart> CapsuleOrder { get => _capsuleOrder; set => _capsuleOrder = CompactParts.Normalize(value); }
    public List<PanelPage> PageOrder { get => _pageOrder; set => _pageOrder = PanelPages.Normalize(value); }
    public bool NotchAutoWidth { get; set; } = true;
    private MemoryMode _memoryMode = MemoryMode.Balanced;
    public MemoryMode MemoryMode { get => _memoryMode; set => _memoryMode = Enum.IsDefined(value) ? value : MemoryMode.Balanced; }
    public bool TrimMemoryWhenIdle => MemoryMode == MemoryMode.Saver;
    public bool CapsuleAutoWidth { get; set; } = true;
    public GripDoubleClick GripDoubleClick { get; set; } = GripDoubleClick.AutoWidth;
    public CompactMonitorMode CompactMonitor { get; set; }
    public CompactMonitorItems CompactMonitorItems { get; set; } = CompactMonitorItems.Cpu | CompactMonitorItems.Memory | CompactMonitorItems.Download | CompactMonitorItems.Upload;
    public List<CompactReading> CompactReadings
    {
        get => _readings ??= Core.CompactMonitor.Readings(CompactMonitor, CompactMonitorItems);
        set => _readings = value;
    }
    public bool CompactCombineRates { get; set; }
    public bool CompactCombineTotals { get; set; }
    public bool UsageAutoSync { get; set; } = true;
    public double? SettingsWindowWidth { get; set; }
    public double? SettingsWindowHeight { get; set; }
    public bool SettingsWindowMaximized { get; set; }
    public bool QuotaAlerts { get; set; } = true;
    public bool IncludeWsl { get; set; }
    [JsonIgnore] public bool NoticesOn => NoticesPage || ShowsNoticePart(NoticeForm(Style, LineOpens));
    [JsonIgnore] public bool NoticesEnabled => NoticesOn || (Profiles ?? []).Any(profile => profile.Id != CurrentProfile && profile.Values is { } values
        && ValuesShowNotices(values));
    private static CompactStyle? NoticeForm(CompactStyle style, IndicatorOpens opens) => style != CompactStyle.Line ? style
        : opens switch { IndicatorOpens.Capsule => CompactStyle.Capsule, IndicatorOpens.Notch => CompactStyle.Notch, _ => null };
    private bool ShowsNoticePart(CompactStyle? style) => style switch { CompactStyle.Notch => NotchNotices, CompactStyle.Capsule => CapsuleNotices, _ => false };
    private static bool ValuesShowNotices(JsonObject values)
    {
        if (Switched(values, nameof(NoticesPage))) return true;
        return NoticeForm((CompactStyle)Number(values, nameof(Style)), (IndicatorOpens)Number(values, nameof(LineOpens))) switch
        {
            CompactStyle.Notch => Switched(values, nameof(NotchNotices)),
            CompactStyle.Capsule => Switched(values, nameof(CapsuleNotices)),
            _ => false
        };
    }
    private static bool Switched(JsonObject values, string name) => values[name] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue(out bool on) && on;
    private static int Number(JsonObject values, string name) => values[name] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue(out int number) ? number : 0;
    public List<string> NoticeWslDistros { get; set; } = [];
    public bool NoticeCommandAccess { get; set; }
    public NoticeLevelStyles NoticeStyles { get; set; } = new();
    public int NoticeStaySeconds { get; set; } = 60;
    public const int MinNoticeStay = 10, MaxNoticeStay = 180;
    public int NoticeSoundVolume { get; set; } = NoticeSounds.DefaultVolume;
    public bool NoticeStripIcons { get; set; } = true;
    public bool NoticeStripSummary { get; set; }
    public bool NoticeLineDot { get; set; } = true;
    public bool NoticeStripAgents { get; set; } = true;
    public bool NoticeAgentsMerged { get; set; }
    public bool NoticeHoverStays { get; set; }
    public bool NoticeCodeCopy { get; set; } = true;
    public bool NoticeCodes { get; set; }
    [JsonIgnore] public bool CodesHidden => NoticeCodeCopy && NoticeCodes;
    public bool NoticeRespectFocus { get; set; } = true;
    public DateTimeOffset? NoticesPausedUntil { get; set; }
    public bool NoticeHistory { get; set; } = true;
    public int NoticeHistoryHours { get; set; } = 24;
    public string NoticeHotkey { get; set; } = "";
    public bool NoticesPage { get; set; } = true;
    public double NoticesWidth { get; set; } = 460;
    public double NoticesHeight { get; set; } = 280;
    public double NoticeListShare { get; set; } = NoticeColumns.DefaultShare;
    public List<NoticeAppRule> NoticeApps { get; set; } = [];
    public bool NoticeClockUnlisted { get; set; }
    public List<EdgeBar.Core.Mail.MailAccount> MailAccounts { get; set; } = [];
    public List<AppProfile> Profiles { get; set; } = [];
    public Guid CurrentProfile { get; set; }
    public Guid? ReturnProfile { get; set; }
    public List<ProfileRule> ProfileRules { get; set; } = [];
    public List<AppEntry> Apps
    {
        get => _apps ??= ProviderCatalog.BuiltIns.Select(id => new AppEntry { QuotaSource = id, UsageSource = id, Enabled = id is ProviderId.Claude or ProviderId.Codex }).ToList();
        set => _apps = value;
    }

    public bool ShowsSummary(CompactStyle style) => style switch { CompactStyle.Notch => NotchSummary, CompactStyle.Capsule => CapsuleSummary, _ => false };
    public bool ShowsMusic(CompactStyle style) => style switch { CompactStyle.Notch => NotchMusic, CompactStyle.Capsule => CapsuleMusic, _ => false };
    public bool ShowsEqualizer(CompactStyle style) => style switch { CompactStyle.Notch => NotchEqualizer, CompactStyle.Capsule => CapsuleEqualizer, _ => false };
    [JsonIgnore] public bool EqualizerAlwaysShown => EqualizerAlways && (ShowsEqualizer(Style) || IslandFromIndicator is { } island && ShowsEqualizer(island));
    public bool ShowsClock(CompactStyle style) => style switch { CompactStyle.Notch => NotchClock, CompactStyle.Capsule => CapsuleClock, _ => false };
    public bool ShowsMonitor(CompactStyle style) => style switch { CompactStyle.Notch => NotchMonitor, CompactStyle.Capsule => CapsuleMonitor, _ => false };
    public bool ShowsWeather(CompactStyle style) => style switch { CompactStyle.Notch => NotchWeather, CompactStyle.Capsule => CapsuleWeather, _ => false };
    public bool ShowsDock(CompactStyle style) => DockPage && style switch { CompactStyle.Notch => NotchDock, CompactStyle.Capsule => CapsuleDock, _ => false };
    public bool ShowsDevices(CompactStyle style) => style switch { CompactStyle.Notch => NotchDevices, CompactStyle.Capsule => CapsuleDevices, _ => false };
    public bool ShowsAgents(CompactStyle style) => NoticeStripAgents && ShowsNoticePart(style);
    public bool ShowsNotices(CompactStyle style) => NoticesOn && ShowsNoticePart(style);
    public bool ShowsAgenda(CompactStyle style) => PanelPages.Shown(this, PanelPage.Agenda) && (AgendaStripEvents || AgendaStripTodos || AgendaStripNote)
        && style switch { CompactStyle.Notch => NotchAgenda, CompactStyle.Capsule => CapsuleAgenda, _ => false };
    public bool ShowsTransfer(CompactStyle style) => ClipboardPage && ShelfShown != ShelfShown.Clipboard && style switch { CompactStyle.Notch => NotchTransfer, CompactStyle.Capsule => CapsuleTransfer, _ => false };
    public bool ShelfStacked() => ShelfShown == ShelfShown.Both && ShelfArrangement == ShelfArrangement.Stacked;
    public IReadOnlyList<CompactPart> CompactOrder(CompactStyle style) => style == CompactStyle.Capsule ? CapsuleOrder : NotchOrder;
    public void SetCompactOrder(CompactStyle style, IEnumerable<CompactPart> order) { if (style == CompactStyle.Notch) NotchOrder = [.. order]; else if (style == CompactStyle.Capsule) CapsuleOrder = [.. order]; }
    public bool CompactAutoWidth(CompactStyle style) => style switch { CompactStyle.Notch => NotchAutoWidth, CompactStyle.Capsule => CapsuleAutoWidth, _ => false };
    public void SetCompactAutoWidth(CompactStyle style, bool value) { if (style == CompactStyle.Notch) NotchAutoWidth = value; else if (style == CompactStyle.Capsule) CapsuleAutoWidth = value; }
    public void SetCompactWidth(CompactStyle style, double width)
    {
        if (style == CompactStyle.Notch) NotchWidth = width; else if (style == CompactStyle.Capsule) CapsuleWidth = width; else LineLength = width;
    }
    [JsonIgnore] public bool MediaWanted => MusicPage || ShowsMusic(Style) || ShowsEqualizer(Style) || MusicIndicatorProgress
        && IndicatorMayShow
        || IslandFromIndicator is { } island && (ShowsMusic(island) || ShowsEqualizer(island));
    [JsonIgnore] public bool IndicatorMayShow => Style == CompactStyle.Line || Maximized == WindowBehavior.Line || Borderless == WindowBehavior.Line
        || Exclusive == WindowBehavior.Line || Occupied == WindowBehavior.Line
        || FullscreenRules.Any(rule => rule.Maximized == WindowBehavior.Line || rule.Borderless == WindowBehavior.Line || rule.Exclusive == WindowBehavior.Line);
    [JsonIgnore] public CompactStyle? IslandFromIndicator => !IndicatorMayShow ? null
        : LineOpens switch { IndicatorOpens.Capsule => CompactStyle.Capsule, IndicatorOpens.Notch => CompactStyle.Notch, _ => null };
    [JsonIgnore] public IReadOnlyList<AppEntry> ConfiguredApps => Apps.Where(app => app.Enabled).Take(AppPresets.MaximumShownApps).ToList();
    [JsonIgnore] public bool ShownAppsFull => ConfiguredApps.Count >= AppPresets.MaximumShownApps;
    [JsonIgnore] public bool QuotaWanted => UsagePage || ShowsSummary(Style) || IslandFromIndicator is { } island && ShowsSummary(island);
    [JsonIgnore] public IReadOnlyList<AppEntry> EnabledApps => QuotaWanted ? ConfiguredApps : [];
    [JsonIgnore] public IReadOnlySet<ProviderId> RequiredProviders => EnabledApps
        .SelectMany(app => app.UsageSource is { } usage ? new[] { app.QuotaSource, usage } : [app.QuotaSource]).ToHashSet();
    [JsonIgnore] public IReadOnlyList<ProviderId> StatisticsProviders => EnabledApps
        .Select(app => app.UsageSource).OfType<ProviderId>().Distinct().ToList();
    [JsonIgnore] public double MinimumWidth => Math.Clamp(Math.Max(440, AppPresets.MinimumColumnWidth * Math.Max(1, ConfiguredApps.Count) + 40), 440, 1200);
    public (double Width, double Height) PresetSize(PanelSize size)
    {
        var (width, height) = PanelSizes.For(size, ConfiguredApps.Count);
        return (Math.Max(width, MinimumWidth), height);
    }
    [JsonIgnore] public PanelSize? CurrentPreset => Enum.GetValues<PanelSize>().Cast<PanelSize?>().FirstOrDefault(size => PresetSize(size!.Value) == (Width, Height));
    public AppEntry? Entry(ProviderId id) => Apps.FirstOrDefault(app => app.QuotaSource == id);
    public AppEntry? Entry(Guid instanceId) => Apps.FirstOrDefault(app => app.InstanceId == instanceId);
    public bool Enabled(ProviderId id) => RequiredProviders.Contains(id);
    public void SetEnabled(ProviderId id, bool enabled)
    {
        var entries = Apps.Where(app => app.QuotaSource == id || app.UsageSource == id).ToList();
        if (entries.Count == 0) { if (enabled) Apps.Add(new AppEntry { QuotaSource = id, UsageSource = ProviderCatalog.IsUsageSource(id) ? id : null, Enabled = !ShownAppsFull }); }
        else foreach (var entry in entries) entry.Enabled = enabled;
    }
    public WindowBehavior Behavior(ScreenContext context, string? processName = null, string? imagePath = null,
        ScreenContext? backgroundKind = null)
    {
        var kind = context == ScreenContext.BackgroundFullscreen ? backgroundKind ?? ScreenContext.Desktop : context;
        if (processName is not null || imagePath is not null)
            foreach (var rule in FullscreenRules)
                if (ScreenPolicy.Matches(rule, processName, imagePath))
                {
                    var own = kind switch
                    {
                        ScreenContext.Maximized => rule.Maximized, ScreenContext.Borderless => rule.Borderless,
                        ScreenContext.Exclusive => rule.Exclusive, _ => null
                    };
                    if (own is { } choice) return choice;
                    break;
                }
        return kind switch
        {
            ScreenContext.Maximized => Maximized, ScreenContext.Borderless => Borderless,
            ScreenContext.Exclusive => Exclusive, ScreenContext.Occupied => Occupied, _ => WindowBehavior.Normal
        };
    }
    public AppSettings Copy()
    {
        var copy = (AppSettings)MemberwiseClone();
        copy._apps = _apps?.Select(app => app.Copy()).ToList();
        copy._readings = _readings?.Select(reading => reading?.Copy()!).ToList();
        copy._expanded = _expanded?.Select(reading => reading?.Copy()!).ToList();
        copy.ExpandedGridTiles = ExpandedGridTiles is null ? null : [.. ExpandedGridTiles];
        copy.ExpandedCardOrder = [.. ExpandedCardOrder ?? []];
        copy.MonitorCustomColors = (MonitorCustomColors ?? new()).Copy();
        copy._notchOrder = [.. _notchOrder]; copy._capsuleOrder = [.. _capsuleOrder]; copy._pageOrder = [.. _pageOrder];
        copy.ClockGradient = [.. ClockGradient ?? [.. ClockColors.Sunset]];
        copy.DisplayMonitors = [.. DisplayMonitors ?? []];
        copy.AgentHarnessesFound = [.. AgentHarnessesFound ?? []];
        copy.AgentWslFound = [.. (AgentWslFound ?? []).Select(entry => entry with { })];
        copy.AgentApprovalsHeld = [.. AgentApprovalsHeld ?? []];
        copy.AgentQuestionsHeld = [.. AgentQuestionsHeld ?? []];
        copy.AgentHarnessesSeen = [.. AgentHarnessesSeen ?? []];
        copy.AgentStyles = [.. (AgentStyles ?? []).Select(style => style.Copy())];
        copy.AgentStyleOf = new(AgentStyleOf ?? [], StringComparer.Ordinal);
        copy.MailAccounts = (MailAccounts ?? []).Select(account => account.Copy()).ToList();
        copy.ThemeChoices = (ThemeChoices ?? []).ToDictionary(pair => pair.Key, pair => pair.Value.Copy());
        copy.FullscreenRules = FullscreenRules.Select(rule => rule with { }).ToList();
        copy.NoticeWslDistros = [.. NoticeWslDistros ?? []];
        copy.NoticeApps = (NoticeApps ?? []).Select(rule => rule.Copy()).ToList();
        copy.NoticeStyles = (NoticeStyles ?? new()).Copy();
        copy.IgnoredMediaApps = [.. IgnoredMediaApps ?? []];
        copy.DeviceChoices = [.. (DeviceChoices ?? []).Select(device => device.Copy())];
        copy.WeatherCities = [.. (WeatherCities ?? []).Select(city => city with { })];
        copy.Weather = (Weather ?? new()).Copy();
        copy.Profiles = [.. (Profiles ?? []).Select(profile => profile.Copy())];
        copy.ProfileRules = [.. (ProfileRules ?? []).Select(rule => rule.Copy())];
        copy.DockItems = [.. (DockItems ?? []).Select(item => item.Copy())];
        copy.MonitorPresets = [.. (MonitorPresets ?? []).Select(preset => preset.Copy())];
        return copy;
    }
    public void Normalize()
    {
        AgentHarnessesFound = [.. (AgentHarnessesFound ?? []).Where(id => id is { Length: > 0 }).Distinct(StringComparer.Ordinal)];
        AgentWslFound = [.. (AgentWslFound ?? [])
            .Where(e => e is { HarnessId.Length: > 0, Distro.Length: > 0, Home.Length: > 0 } && e.Home.StartsWith('/'))
            .DistinctBy(e => e.Key, StringComparer.Ordinal)];
        AgentApprovalsHeld = [.. (AgentApprovalsHeld ?? []).Where(id => id is { Length: > 0 }).Distinct(StringComparer.Ordinal)];
        AgentQuestionsHeld = [.. (AgentQuestionsHeld ?? []).Where(id => id is { Length: > 0 }).Distinct(StringComparer.Ordinal)];
        AgentHarnessesSeen = [.. (AgentHarnessesSeen ?? []).Where(id => id is { Length: > 0 }).Distinct(StringComparer.Ordinal)];
        AgentStyles = EdgeBar.Core.Agents.AgentStyle.Normalize(AgentStyles);
        AgentStyleOf = (AgentStyleOf ?? []).Where(pair => pair.Key is { Length: > 0 } && pair.Value != EdgeBar.Core.Agents.AgentStyle.DefaultId && AgentStyles.Any(style => style.Id == pair.Value))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        MailAccounts = EdgeBar.Core.Mail.MailAccount.Normalize(MailAccounts);
        ThemeChoices = (ThemeChoices ?? []).Where(pair => pair.Value is not null && pair.Key.Length > 0).GroupBy(pair => PanelThemes.NormalizeId(pair.Key))
            .ToDictionary(group => group.Key, group =>
            {
                var choices = group.Last().Value;
                choices.Apps ??= []; choices.ClockGradient ??= []; choices.ClockCustomColor ??= ClockColors.DefaultCustom;
                if (!Enum.IsDefined(choices.ClockStyle)) choices.ClockStyle = ClockStyle.Minimal;
                return choices;
            });
        var seen = new HashSet<Guid>();
        Apps = Apps.Where(app => app is not null && ProviderCatalog.Sources.Contains(app.QuotaSource)).ToList();
        int shown = 0;
        foreach (var app in Apps)
        {
            // Rows switched on past the limit are kept with their settings but switched off.
            if (app.Enabled && ++shown > AppPresets.MaximumShownApps) app.Enabled = false;
            if (app.InstanceId == Guid.Empty || !seen.Add(app.InstanceId))
            {
                do { app.InstanceId = Guid.NewGuid(); } while (!seen.Add(app.InstanceId));
            }
            app.Normalize();
        }
        Width = double.IsFinite(Width) ? Math.Clamp(Width, PanelPages.MinWidth, PanelPages.MaxWidth) : 760;
        Width = Math.Max(Width, MinimumWidth);
        Height = double.IsFinite(Height) ? Math.Clamp(Height, PanelPages.MinHeight, PanelPages.MaxHeight) : 240;
        MusicWidth = double.IsFinite(MusicWidth) ? Math.Clamp(MusicWidth, PanelPages.MinWidth, PanelPages.MaxWidth) : 440;
        MusicHeight = double.IsFinite(MusicHeight) ? Math.Clamp(MusicHeight, PanelPages.MinHeight, PanelPages.MaxHeight) : 200;
        MonitorWidth = double.IsFinite(MonitorWidth) ? Math.Clamp(MonitorWidth, PanelPages.MinWidth, PanelPages.MaxWidth) : MonitorSizes.Default.Width;
        DevicesWidth = double.IsFinite(DevicesWidth) ? Math.Clamp(DevicesWidth, PanelPages.MinWidth, PanelPages.MaxWidth) : 460;
        DevicesHeight = double.IsFinite(DevicesHeight) ? Math.Clamp(DevicesHeight, PanelPages.MinHeight, PanelPages.MaxHeight) : 200;
        AgendaWidth = double.IsFinite(AgendaWidth) ? Math.Clamp(AgendaWidth, PanelPages.MinWidth, PanelPages.MaxWidth) : 760;
        AgendaHeight = double.IsFinite(AgendaHeight) ? Math.Clamp(AgendaHeight, PanelPages.MinHeight, PanelPages.MaxHeight) : 330;
        DockWidth = double.IsFinite(DockWidth) ? Math.Clamp(DockWidth, PanelPages.MinWidth, PanelPages.MaxWidth) : 560;
        DockHeight = double.IsFinite(DockHeight) ? Math.Clamp(DockHeight, PanelPages.MinHeight, PanelPages.MaxHeight) : 190;
        if (!Enum.IsDefined(DockView)) DockView = DockViewMode.Grid;
        DockItems = Core.DockItems.Normalize(DockItems);
        if (!Enum.IsDefined(AgendaView)) AgendaView = AgendaView.Events;
        if (!Enum.IsDefined(AgendaStripMode)) AgendaStripMode = AgendaStripMode.Auto;
        if (!Enum.IsDefined(AgendaStripEventForm)) AgendaStripEventForm = AgendaStripEventForm.Title;
        if (!Enum.IsDefined(AgendaStripTodoForm)) AgendaStripTodoForm = AgendaStripTodoForm.Count;
        if (!Enum.IsDefined(AgendaWeekStart)) AgendaWeekStart = AgendaWeekStart.Monday;
        if (!AgendaCalendar.EventLengths.Contains(AgendaEventMinutes)) AgendaEventMinutes = AgendaCalendar.DefaultEventLength;
        AgendaRemindTimed = AgendaReminders.Normalize(AgendaRemindTimed, false);
        AgendaRemindAllDay = AgendaReminders.Normalize(AgendaRemindAllDay, true);
        if (!AgendaReminders.SnoozeChoices.Contains(AgendaSnoozeMinutes)) AgendaSnoozeMinutes = AgendaReminders.DefaultSnooze;
        if (!Enum.IsDefined(AgendaLeftTodos)) AgendaLeftTodos = AgendaLeftTodos.Stay;
        if (!Enum.IsDefined(AgendaDoneTodos)) AgendaDoneTodos = AgendaDoneTodos.Stay;
        DeviceChoices = [.. (DeviceChoices ?? []).OfType<DeviceChoice>().Where(device => !string.IsNullOrWhiteSpace(device.Key)).DistinctBy(device => device.Key).Take(256)];
        foreach (var device in DeviceChoices)
        {
            device.Name ??= "";
            device.Kind = Enum.IsDefined(device.Kind) ? device.Kind : DeviceKind.Other;
            var label = device.Label?.Trim();
            device.Label = string.IsNullOrEmpty(label) ? null : label.Length > DeviceLists.MaximumLabel ? label[..DeviceLists.MaximumLabel] : label;
            static string? Hex(string? color) => AppPresets.NormalizeColor(color) is { Length: > 0 } valid ? valid : null;
            device.Color = Hex(device.Color); device.ChargeColor = Hex(device.ChargeColor); device.WarningColor = Hex(device.WarningColor); device.CriticalColor = Hex(device.CriticalColor);
        }
        DeviceLowPercent = Devices.LowChoices.Contains(DeviceLowPercent) ? DeviceLowPercent : Devices.DefaultLowPercent;
        DeviceWarningPercent = Devices.WarningChoices.Contains(DeviceWarningPercent) ? DeviceWarningPercent : Devices.DefaultWarningPercent;
        if (DeviceWarningPercent <= DeviceLowPercent) DeviceWarningPercent = Devices.WarningChoices.First(percent => percent > DeviceLowPercent);
        MonitorHeight = double.IsFinite(MonitorHeight) ? Math.Clamp(MonitorHeight, PanelPages.MinHeight, PanelPages.MaxHeight) : MonitorSizes.Default.Height;
        ClipboardWidth = double.IsFinite(ClipboardWidth) ? Math.Clamp(ClipboardWidth, PanelPages.MinWidth, PanelPages.MaxWidth) : ShelfSizes.Default.Width;
        ClipboardHeight = double.IsFinite(ClipboardHeight) ? Math.Clamp(ClipboardHeight, PanelPages.MinHeight, PanelPages.MaxHeight) : ShelfSizes.Default.Height;
        WeatherWidth = double.IsFinite(WeatherWidth) ? Math.Clamp(WeatherWidth, PanelPages.MinWidth, PanelPages.MaxWidth) : 760;
        WeatherHeight = double.IsFinite(WeatherHeight) ? Math.Clamp(WeatherHeight, PanelPages.MinHeight, PanelPages.MaxHeight) : 350;
        WeatherDotWidth = double.IsFinite(WeatherDotWidth) ? Math.Clamp(WeatherDotWidth, PanelPages.MinWidth, PanelPages.MaxWidth) : 650;
        WeatherDotHeight = double.IsFinite(WeatherDotHeight) ? Math.Clamp(WeatherDotHeight, PanelPages.MinHeight, PanelPages.MaxHeight) : 250;
        if (!Enum.IsDefined(TransferDragOut)) TransferDragOut = TransferDragOut.Copy;
        if (!Enum.IsDefined(ShelfShown)) ShelfShown = ShelfShown.Both;
        if (!Enum.IsDefined(ShelfArrangement)) ShelfArrangement = ShelfArrangement.Split;
        if (!Enum.IsDefined(ShelfClipView)) ShelfClipView = ClipView.Single;
        if (!Enum.IsDefined(ShelfFileView)) ShelfFileView = FileView.Two;
        ShelfFileShare = ShelfLayout.ClampShare(Math.Round(ShelfFileShare, 1), ShelfFileView);
        if (!Enum.IsDefined(ClipboardKeepFor)) ClipboardKeepFor = HistoryLength.Month;
        ClipboardExcluded = ClipboardExclusions.Normalize(ClipboardExcluded);
        PanelScale = PanelScales.Fit(PanelScale);
        CompactSurfaceTransparency = Math.Clamp(CompactSurfaceTransparency, 0, MaxSurfaceTransparency);
        ExpandedSurfaceTransparency = Math.Clamp(ExpandedSurfaceTransparency, 0, MaxSurfaceTransparency);
        CompactRimTransparency = Math.Clamp(CompactRimTransparency, 0, 100);
        ExpandedRimTransparency = Math.Clamp(ExpandedRimTransparency, 0, 100);
        CompactContentTransparency = Math.Clamp(CompactContentTransparency, 0, MaxContentTransparency);
        ExpandedContentTransparency = Math.Clamp(ExpandedContentTransparency, 0, MaxContentTransparency);
        if (!Enum.IsDefined(MonitorPalette)) MonitorPalette = MonitorPalette.Theme;
        MonitorCustomColors ??= new();
        MonitorCustomColors.Normalize();
        CompactWarningColor = AppPresets.NormalizeColor(CompactWarningColor) is { Length: > 0 } warning ? warning : null;
        CompactCriticalColor = AppPresets.NormalizeColor(CompactCriticalColor) is { Length: > 0 } critical ? critical : null;
        if (!Enum.IsDefined(MonitorTrafficPeriod)) MonitorTrafficPeriod = TrafficPeriod.Today;
        if (!Enum.IsDefined(MonitorSort)) MonitorSort = ProcessSort.Cpu;
        if (!Enum.IsDefined(MonitorMain)) MonitorMain = MonitorMain.Cpu;
        if (!Enum.IsDefined(MonitorGpuUsage)) MonitorGpuUsage = GpuUsageSource.Driver;
        MonitorGpu = string.IsNullOrWhiteSpace(MonitorGpu) ? null : MonitorGpu.Trim();
        MonitorGpuName = MonitorGpu is null || string.IsNullOrWhiteSpace(MonitorGpuName) ? null : MonitorGpuName.Trim();
        if (!Enum.IsDefined(CoreDisplay)) CoreDisplay = CoreDisplay.Auto;
        CoreMatrixColumns = CoreMatrix.NormalizeColumns(CoreMatrixColumns);
        if (ExpandedGridTiles is not null) ExpandedGridTiles = ExpandedGrid.Normalize(ExpandedGridTiles);
        ExpandedCardOrder = ExpandedCards.Normalize(ExpandedCardOrder);
        if (!Enum.IsDefined(CompactMonitor)) CompactMonitor = CompactMonitorMode.Full;
        CompactMonitorItems &= CompactMonitorItems.All;
        if (CompactMonitorItems == CompactMonitorItems.None) CompactMonitorItems = CompactMonitorItems.Cpu;
        if (_expanded is not null)
        {
            _expanded = ExpandedMonitor.Normalize(_expanded);
            (MonitorProcesses, MonitorStorage, MonitorPower, MonitorFrames) = ExpandedMonitor.Switches(_expanded);
        }
        CompactReadings = Core.CompactMonitor.Normalize(CompactReadings);
        Core.CompactMonitor.MoveColors(this);
        CompactMonitor = Core.CompactMonitor.Preset(CompactReadings) ?? CompactMonitorMode.Custom;
        CompactMonitorItems = Core.CompactMonitor.Shown(CompactReadings);
        MonitorPresets = Core.MonitorPresets.Normalize(MonitorPresets);
        if (!Enum.IsDefined(MusicText)) MusicText = CompactMusicText.None;
        if (!Enum.IsDefined(MusicLyricsLayout)) MusicLyricsLayout = MusicLyricsLayout.Columns;
        if (!Enum.IsDefined(MusicLyricsAlign)) MusicLyricsAlign = MusicLyricsAlign.Left;
        if (!Enum.IsDefined(MusicCaptionOrder)) MusicCaptionOrder = MusicCaptionOrder.TitleArtist;
        if (!Enum.IsDefined(MusicCompactBackdrop)) MusicCompactBackdrop = MusicBackdrop.None;
        if (!Enum.IsDefined(MusicBackdrop)) MusicBackdrop = MusicBackdrop.None;
        if (!Enum.IsDefined(ClockStyle)) ClockStyle = ClockStyle.Minimal;
        if (!Enum.IsDefined(ClockColor)) ClockColor = ClockColor.White;
        if (!Enum.IsDefined(ClockDatePosition)) ClockDatePosition = ClockDatePosition.Right;
        if (!Enum.IsDefined(ClockDateFormat)) ClockDateFormat = ClockDateFormat.MonthDaySlash;
        if (!Enum.IsDefined(ClockWeekday)) ClockWeekday = ClockWeekday.After;
        if (!Enum.IsDefined(ClockWeekdayFormat)) ClockWeekdayFormat = ClockWeekdayFormat.Default;
        ClockCustomColor = AppPresets.NormalizeColor(ClockCustomColor) is { Length: > 0 } custom ? custom : ClockColors.DefaultCustom;
        var stops = (ClockGradient ?? []).Select(AppPresets.NormalizeColor).ToList();
        ClockGradient = stops.Count == 3 && stops.All(stop => stop.Length > 0) ? stops : [.. ClockColors.Sunset];
        if (!Enum.IsDefined(DefaultPage)) DefaultPage = DefaultPanelPage.Last;
        if (!Enum.IsDefined(LastPage)) LastPage = PanelPage.Usage;
        OpenDelay = Math.Clamp(OpenDelay, 0, 2000);
        CloseDelay = Math.Clamp(CloseDelay, 0, 2000);
        AnimationDuration = Math.Clamp(AnimationDuration, 100, 1000);
        if (!Enum.IsDefined(Theme)) Theme = SettingsTheme.System;
        PanelTheme = PanelThemes.NormalizeId(PanelTheme) is { Length: > 0 } panelTheme ? panelTheme : PanelThemes.Dark;
        ThemeDaylight = PanelThemes.NormalizeDaylightSetting(ThemeDaylight);
        Language = Loc.Normalize(Language);
        UiFont = UiFonts.Normalize(UiFont);
        if (!Enum.IsDefined(Style)) Style = CompactStyle.Notch;
        if (Style != CompactStyle.Line) ShapeStyle = Style;
        else if (ShapeStyle is not (CompactStyle.Notch or CompactStyle.Capsule)) ShapeStyle = CompactStyle.Notch;
        static double Fit(double value, double min, double max, double fallback) => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
        static double Offset(double value) => Fit(value, -CollapsedLimits.OffsetLimit, CollapsedLimits.OffsetLimit, CollapsedLimits.OffsetDefault);
        NotchWidth = Fit(NotchWidth, CollapsedLimits.NotchWidthMin, CollapsedLimits.NotchWidthMax, CollapsedLimits.NotchWidthDefault);
        NotchHeight = Fit(NotchHeight, CollapsedLimits.NotchHeightMin, CollapsedLimits.NotchHeightMax, CollapsedLimits.NotchHeightDefault);
        NotchOffsetX = Offset(NotchOffsetX);
        if (!Enum.IsDefined(NotchEdge)) NotchEdge = ScreenEdge.Top;
        if (!Enum.IsDefined(LineEdge)) LineEdge = ScreenEdge.Top;
        if (!Enum.IsDefined(LineOpens)) LineOpens = IndicatorOpens.Panel;
        if (NotchAnchor is { } notchAnchor && !Enum.IsDefined(notchAnchor)) NotchAnchor = null;
        if (LineAnchor is { } lineAnchor && !Enum.IsDefined(lineAnchor)) LineAnchor = null;
        if (!Enum.IsDefined(GripDoubleClick)) GripDoubleClick = GripDoubleClick.AutoWidth;
        CapsuleWidth = Fit(CapsuleWidth, CollapsedLimits.CapsuleWidthMin, CollapsedLimits.CapsuleWidthMax, CollapsedLimits.CapsuleWidthDefault);
        CapsuleHeight = Fit(CapsuleHeight, CollapsedLimits.CapsuleHeightMin, CollapsedLimits.CapsuleHeightMax, CollapsedLimits.CapsuleHeightDefault);
        CapsuleOffsetX = Offset(CapsuleOffsetX);
        CapsuleTop = Fit(CapsuleTop, CollapsedLimits.CapsuleTopMin, CollapsedLimits.CapsuleTopMax, CollapsedLimits.CapsuleTopDefault);
        LineLength = Fit(LineLength, CollapsedLimits.LineLengthMin, CollapsedLimits.LineLengthMax, CollapsedLimits.LineLengthDefault);
        LineThickness = CollapsedGeometry.RoundLineThickness(LineThickness);
        LineTop = Fit(LineTop, CollapsedLimits.LineTopMin, CollapsedLimits.LineTopMax, CollapsedLimits.LineTopDefault);
        LineOffsetX = Offset(LineOffsetX);
        foreach (var kind in Enum.GetValues<HotkeyKind>()) SetHotkey(kind, Hotkey(kind));
        if (QuickSize is { } quick && !Enum.IsDefined(quick)) QuickSize = null;
        if (!Enum.IsDefined(Maximized)) Maximized = WindowBehavior.Line;
        if (!Enum.IsDefined(Borderless)) Borderless = WindowBehavior.Hide;
        if (!Enum.IsDefined(Exclusive)) Exclusive = WindowBehavior.Hide;
        if (!Enum.IsDefined(Occupied)) Occupied = WindowBehavior.Line;
        if (!Enum.IsDefined(Display)) Display = DisplayPlacement.Primary;
        if (MouseWheelPages is false) MouseWheel = MouseWheelAction.None;
        MouseWheelPages = null;
        if (!Enum.IsDefined(MouseWheel)) MouseWheel = MouseWheelAction.Pages;
        if (FullscreenExceptions is { Count: > 0 } legacy)
        {
            var carried = legacy.Where(entry => entry is not null)
                .Select(entry => new FullscreenRule(ScreenPolicy.NormalizeName(entry.Name), ScreenPolicy.NormalizePath(entry.Path))
                    { Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal, Exclusive = WindowBehavior.Normal });
            FullscreenRules = carried.Concat(FullscreenRules ?? []).ToList();
            FullscreenExceptions = [];
        }
        FullscreenRules = (FullscreenRules ?? []).OfType<FullscreenRule>()
            .Select(r => new FullscreenRule(ScreenPolicy.NormalizeName(r.Name), ScreenPolicy.NormalizePath(r.Path))
                { Maximized = Valid(r.Maximized), Borderless = Valid(r.Borderless), Exclusive = Valid(r.Exclusive) })
            .Select(r => r.Name.Length == 0 && r.Path.Length > 0 ? r with { Name = System.IO.Path.GetFileNameWithoutExtension(r.Path) } : r)
            .Where(r => r.Name.Length > 0 || r.Path.Length > 0)
            .DistinctBy(ScreenPolicy.Key, StringComparer.OrdinalIgnoreCase)
            .Take(AppPresets.MaximumFullscreenExceptions).ToList();
        static WindowBehavior? Valid(WindowBehavior? choice) => choice is null || Enum.IsDefined(choice.Value) ? choice : null;
        IgnoredMediaApps = (IgnoredMediaApps ?? []).OfType<IgnoredMediaApp>().Where(app => !string.IsNullOrWhiteSpace(app.AppId))
            .Select(app => new IgnoredMediaApp(app.AppId.Trim(), (app.Name ?? "").Trim(), (app.Path ?? "").Trim()))
            .DistinctBy(app => app.AppId, StringComparer.OrdinalIgnoreCase).Take(AppPresets.MaximumIgnoredMediaApps).ToList();
        DisplayMonitors = (DisplayMonitors ?? []).OfType<ChosenDisplay>().Where(d => !string.IsNullOrWhiteSpace(d.Id))
            .Select(d => d with { Id = d.Id.Trim(), Name = (d.Name ?? "").Trim() }).DistinctBy(d => d.Id).ToList();
        if (Display == DisplayPlacement.Chosen && DisplayMonitors.Count == 0) Display = DisplayPlacement.Primary;
        int selectedBefore = WeatherSelected;
        var kept = new List<(int Original, City City)>();
        var cities = WeatherCities ?? [];
        for (int i = 0; i < cities.Count; i++)
        {
            var city = cities[i];
            if (city is null || string.IsNullOrWhiteSpace(city.Name)) continue;
            kept.Add((i, city with { Name = city.Name.Trim(), LocationId = (city.LocationId ?? "").Trim() }));
        }
        WeatherCities = kept.Take(MaxWeatherCities).Select(entry => entry.City).ToList();
        int selectedAt = selectedBefore >= 0 ? kept.FindIndex(entry => entry.Original == selectedBefore) : -1;
        WeatherSelected = selectedAt >= 0 && selectedAt < WeatherCities.Count ? selectedAt : -1;
        Weather ??= new(); Weather.Normalize();
        if (!Weather.UseLocation && WeatherSelected < 0 && WeatherCities.Count > 0) WeatherSelected = 0;
        NoticeWslDistros = (NoticeWslDistros ?? []).Where(name => name is not null).Select(name => name.Trim()).Where(NoticeIntake.IsDistroName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        NoticeStaySeconds = Math.Clamp(NoticeStaySeconds, MinNoticeStay, MaxNoticeStay);
        NoticeStyles ??= new();
        NoticeStyles.Normalize();
        NoticeSoundVolume = Math.Clamp(NoticeSoundVolume, 0, 100);
        NoticeHistoryHours = Math.Clamp(NoticeHistoryHours, 1, 24 * 30);
        NoticesWidth = double.IsFinite(NoticesWidth) ? Math.Clamp(NoticesWidth, 440, 1200) : 460;
        NoticesHeight = double.IsFinite(NoticesHeight) ? Math.Clamp(NoticesHeight, 140, 400) : 280;
        NoticeListShare = NoticeColumns.Clamp(NoticeListShare);
        NoticeApps = (NoticeApps ?? []).Where(rule => rule is not null && !string.IsNullOrWhiteSpace(rule.Key) && !rule.Key.StartsWith("flash:", StringComparison.Ordinal)).DistinctBy(rule => rule.Key).Take(500).ToList();
        foreach (var rule in NoticeApps)
        {
            rule.Name = (rule.Name ?? "").Trim();
            rule.AccentColor = AppPresets.NormalizeColor(rule.AccentColor);
            rule.Level = rule.Level == NoticeLevel.Silent ? NoticeLevel.Silent : NoticeLevel.Auto;
            rule.Styles?.Normalize(own: true);
            if (rule.Styles is not null) rule.SavedStyles = null;
            rule.SavedStyles?.Normalize(own: true);
        }
        if (!NoticeClockUnlisted)
        {
            NoticeApps.RemoveAll(rule => rule.Key == OldDefaultClock && rule.Enabled && rule.Level == NoticeLevel.Auto && rule.Styles is null && rule.AccentColor == "");
            NoticeClockUnlisted = true;
        }
        Core.Profiles.Normalize(this);
    }
    public NoticeAppRule? NoticeRule(string appKey) => NoticeApps.FirstOrDefault(rule => rule.Key == appKey);
    public bool NoticeReceives(string appKey) => NoticeRule(appKey)?.Enabled ?? true;
    private const string OldDefaultClock = "windows:Microsoft.WindowsAlarms_8wekyb3d8bbwe!App";
}

public sealed class SettingsKeepException(string path, Exception reason, Exception inner) : IOException(inner.Message, inner)
{
    public string FilePath { get; } = path;
    public Exception Reason { get; } = reason;
}

public sealed class SettingsStore(string directory, string? appVersion = null)
{
    private const string SnapshotsKey = "Snapshots";
    private const int KeptSnapshots = 5;
    private readonly string _appVersion = ApplicationVersion.Parse(appVersion ?? ApplicationVersion.Current).ToString(3);
    private JsonObject _snapshots = [];
    private JsonObject? _newerFile;
    private JsonObject _unknown = [];
    public string DirectoryPath { get; } = directory;
    public string FilePath => Path.Combine(DirectoryPath, "settings.json");
    private Func<string>? _loadWarning;
    public string? LoadWarning => _loadWarning?.Invoke();
    public bool IsFirstStart { get; private set; }
    private AppSettings FirstStart()
    {
        IsFirstStart = true;
        var settings = new AppSettings { Language = Loc.TraditionalChinese };
        settings.Normalize();
        return settings;
    }
    internal static TimeSpan ReadPatience { get; set; } = TimeSpan.FromSeconds(3);
    private string? ReadFile()
    {
        for (long start = Environment.TickCount64; ;)
        {
            try { return File.ReadAllText(FilePath); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && Environment.TickCount64 - start < ReadPatience.TotalMilliseconds) { Thread.Sleep(50); }
        }
    }
    public AppSettings Load()
    {
        _snapshots = []; _newerFile = null; _unknown = []; IsFirstStart = false; _loadWarning = null;
        if (ReadFile() is not { } text) return FirstStart();
        try
        {
            var root = SettingsMigrations.Parse(text);
            var running = ApplicationVersion.Parse(_appVersion);
            var saved = SettingsMigrations.VersionOf(root);
            var snapshots = root[SnapshotsKey] as JsonObject ?? [];
            root.Remove(SnapshotsKey);
            if (saved > running)
            {
                _newerFile = SettingsMigrations.Parse(text);
                var own = snapshots.Where(pair => pair.Value is JsonObject && ApplicationVersion.Parse(pair.Key) <= running)
                    .OrderByDescending(pair => ApplicationVersion.Parse(pair.Key)).Select(pair => (JsonObject)pair.Value!.DeepClone()).FirstOrDefault();
                _loadWarning = own is null
                    ? () => Loc.S("settings.the_settings_file_was_saved_by", saved.ToString(3), _appVersion)
                    : () => Loc.S("settings.the_settings_file_was_saved_by_2", saved.ToString(3), _appVersion);
                return SettingsMigrations.Read(own ?? root, running, out _);
            }
            _snapshots = snapshots;
            if (saved < running && saved > new Version(0, 0, 0)) _snapshots[saved.ToString(3)] = root.DeepClone();
            var settings = SettingsMigrations.Read(root, running, out _);
            if (saved == running)
            {
                var known = JsonSerializer.SerializeToNode(new AppSettings())!.AsObject();
                _unknown = new JsonObject(root.Where(pair => !known.ContainsKey(pair.Key)).Select(pair => KeyValuePair.Create(pair.Key, pair.Value?.DeepClone())));
            }
            return settings;
        }
        catch (Exception ex)
        {
            var kept = KeepUnreadable(ex);
            _loadWarning = () => Loc.S("settings.the_saved_settings_could_not_be", kept);
            return Recovered(text);
        }
    }

    private AppSettings Recovered(string text)
    {
        var settings = FirstStart();
        if (Saved(text, nameof(AppSettings.ClipboardKeepHistory), "true|false") is { } keep) settings.ClipboardKeepHistory = keep == "true";
        if (Saved(text, nameof(AppSettings.ClipboardKeepFor), @"\d+") is { } length && int.TryParse(length, out var days) && Enum.IsDefined((HistoryLength)days))
            settings.ClipboardKeepFor = (HistoryLength)days;
        if (Saved(text, nameof(AppSettings.NoticeHistory), "true|false") is { } notices) settings.NoticeHistory = notices == "true";
        if (Saved(text, nameof(AppSettings.NoticeHistoryHours), @"\d+") is { } hours && int.TryParse(hours, out var number)) settings.NoticeHistoryHours = number;
        settings.Normalize();
        return settings;
    }

    private static string? Saved(string text, string name, string value)
        => System.Text.RegularExpressions.Regex.Match(text, $"(?<!\\\\)\"{name}\"\\s*:\\s*({value})(?![\\w.])") is { Success: true } match ? match.Groups[1].Value : null;

    private string KeepUnreadable(Exception reason)
    {
        var name = $"settings.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}.json";
        try { File.Copy(FilePath, Path.Combine(DirectoryPath, name), true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new SettingsKeepException(FilePath, reason, ex); }
        return name;
    }
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public void Save(AppSettings settings) => Write(Serialize(settings));

    public string Serialize(AppSettings settings)
    {
        settings.AppVersion = _appVersion;
        settings.Normalize();
        var own = JsonSerializer.SerializeToNode(settings)!.AsObject();
        foreach (var (key, value) in _unknown) if (!own.ContainsKey(key)) own[key] = value?.DeepClone();
        JsonObject file;
        if (_newerFile is not null)
        {
            file = (JsonObject)_newerFile.DeepClone();
            var snapshots = file[SnapshotsKey] as JsonObject ?? [];
            file.Remove(SnapshotsKey);
            snapshots[_appVersion] = own;
            file[SnapshotsKey] = snapshots;
        }
        else
        {
            file = own;
            var running = ApplicationVersion.Parse(_appVersion);
            var kept = _snapshots.Where(pair => pair.Value is JsonObject && ApplicationVersion.Parse(pair.Key) < running)
                .OrderByDescending(pair => ApplicationVersion.Parse(pair.Key)).Take(KeptSnapshots)
                .Select(pair => KeyValuePair.Create(pair.Key, pair.Value!.DeepClone())).ToList();
            if (kept.Count > 0) file[SnapshotsKey] = new JsonObject(kept!);
        }
        return file.ToJsonString(Indented);
    }

    public void Write(string text)
    {
        Directory.CreateDirectory(DirectoryPath);
        var temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, text);
        File.Move(temporary, FilePath, true);
    }
}

public static class NoticeColumns
{
    public const double DefaultShare = 40.5, MinShare = 28, MaxShare = 60;
    public static double Clamp(double share) => double.IsFinite(share) ? Math.Clamp(Math.Round(share, 1), MinShare, MaxShare) : DefaultShare;
}
