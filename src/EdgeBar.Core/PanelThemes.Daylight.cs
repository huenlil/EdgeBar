using System.Globalization;

namespace EdgeBar.Core;

public enum DaylightLook { Day, Dusk, Night }
public enum DaylightMode { Clock, System }

public static partial class PanelThemes
{
    public static readonly TimeSpan DefaultDay = new(6, 30, 0), DefaultNight = new(18, 30, 0);
    public const int DefaultDuskMinutes = 60, MinDuskMinutes = 15, MaxDuskMinutes = 180;
    public const string ClockDaylight = "clock", SystemDaylight = "system";

    public static TimeSpan? ParseTimeOfDay(string? text)
        => TimeSpan.TryParseExact((text ?? "").Trim(), [@"h\:mm", @"hh\:mm"], CultureInfo.InvariantCulture, out var time) && time >= TimeSpan.Zero && time < TimeSpan.FromDays(1) ? time : null;
    public static string FormatTimeOfDay(TimeSpan time) => time.ToString(@"hh\:mm", CultureInfo.InvariantCulture);

    public static DaylightMode? ParseDaylightMode(string? text) => (text ?? "").Trim().ToLowerInvariant() switch
    {
        "" or ClockDaylight => DaylightMode.Clock,
        SystemDaylight => DaylightMode.System,
        _ => null
    };

    public static string NormalizeDaylightSetting(string? setting)
    {
        var text = (setting ?? "").Trim();
        if (string.Equals(text, SystemDaylight, StringComparison.OrdinalIgnoreCase)) return SystemDaylight;
        return SettingHours(text) is { } hours ? FormatDaylight(hours.Day, hours.Night) : "";
    }
    private static (TimeSpan Day, TimeSpan Night)? SettingHours(string? setting)
        => (setting ?? "").Split('-', 2) is [var day, var night] && ParseTimeOfDay(day) is { } d && ParseTimeOfDay(night) is { } n && d != n ? (d, n) : null;

    public static DaylightMode DaylightModeOf(PanelThemeFile file, string? setting = null)
    {
        if (string.Equals((setting ?? "").Trim(), SystemDaylight, StringComparison.OrdinalIgnoreCase)) return DaylightMode.System;
        if (SettingHours(setting) is not null) return DaylightMode.Clock;
        return ParseDaylightMode(file.Daylight?.Mode) ?? DaylightMode.Clock;
    }

    public static (TimeSpan Day, TimeSpan Night) DaylightHours(PanelThemeFile file, string? setting = null)
    {
        if (SettingHours(setting) is { } hours) return hours;
        var own = (Day: ParseTimeOfDay(file.Daylight?.Day) ?? DefaultDay, Night: ParseTimeOfDay(file.Daylight?.Night) ?? DefaultNight);
        return own.Day != own.Night ? own : (DefaultDay, DefaultNight);
    }

    public static TimeSpan DuskLength(PanelThemeFile file, string? setting = null)
    {
        if (file.Dusk is null || file.Night is null) return TimeSpan.Zero;
        var (day, night) = DaylightHours(file, setting);
        var dayLength = night > day ? night - day : night - day + TimeSpan.FromDays(1);
        var dusk = TimeSpan.FromMinutes(Math.Clamp(file.Daylight?.DuskMinutes ?? DefaultDuskMinutes, MinDuskMinutes, MaxDuskMinutes));
        return dusk < dayLength ? dusk : dayLength;
    }

    public static DaylightLook LookAt(PanelThemeFile file, DateTime local, bool appsLight, string? setting = null)
    {
        if (file.Night is null) return DaylightLook.Day;
        if (DaylightModeOf(file, setting) == DaylightMode.System) return appsLight ? DaylightLook.Day : DaylightLook.Night;
        var (day, night) = DaylightHours(file, setting);
        var now = local.TimeOfDay;
        if (!Within(day, night, now)) return DaylightLook.Night;
        var dusk = DuskLength(file, setting);
        return dusk > TimeSpan.Zero && Within(Wrap(night - dusk), night, now) ? DaylightLook.Dusk : DaylightLook.Day;
    }
    public static bool IsNight(PanelThemeFile file, DateTime local, string? setting = null) => LookAt(file, local, true, setting) == DaylightLook.Night;
    private static bool Within(TimeSpan from, TimeSpan to, TimeSpan time) => from < to ? time >= from && time < to : time >= from || time < to;
    private static TimeSpan Wrap(TimeSpan time) => time < TimeSpan.Zero ? time + TimeSpan.FromDays(1) : time;

    public static DateTime? NextDaylightChange(PanelThemeFile file, DateTime local, string? setting = null)
    {
        if (file.Night is null || DaylightModeOf(file, setting) == DaylightMode.System) return null;
        var (day, night) = DaylightHours(file, setting);
        DateTime Next(TimeSpan at) { var t = local.Date + at; return t > local ? t : t.AddDays(1); }
        var next = Next(day) < Next(night) ? Next(day) : Next(night);
        var dusk = DuskLength(file, setting);
        if (dusk > TimeSpan.Zero && Next(Wrap(night - dusk)) < next) next = Next(Wrap(night - dusk));
        return next;
    }

    public static string FormatDaylight(TimeSpan day, TimeSpan night) => FormatTimeOfDay(day) + "-" + FormatTimeOfDay(night);
}
