using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using EdgeBar.Core;

namespace EdgeBar;

internal enum SettingsGroupKind { Basics, Usage, Music, Monitor, Shelf, Devices, Notices, Agenda, About }

internal sealed record SettingsPalette(bool Dark)
{
    public string Surface => Dark ? "#141416" : "#FCFCFD";
    public string Sidebar => Dark ? "#0D0D0F" : "#F3F3F5";
    public string Primary => Dark ? "#F1F1F4" : "#202027";
    public string Secondary => Dark ? "#A5A5AF" : "#62626F";
    public string Tertiary => Dark ? "#8E8E9A" : "#6B6B78";
    public string SubPanelBg => Dark ? "#1B1C22" : "#F4F6FA";
    public string SubItemText => Dark ? "#C4C9D6" : "#474B5C";
    public string GroupColor(SettingsGroupKind group) => group switch
    {
        SettingsGroupKind.Basics => Dark ? "#74B0FF" : "#1E60C8",
        SettingsGroupKind.Usage => Dark ? "#C09BFF" : "#6E40C9",
        SettingsGroupKind.Music => Dark ? "#FF8FB8" : "#C0265B",
        SettingsGroupKind.Monitor => Dark ? "#5ED494" : "#177E49",
        SettingsGroupKind.Shelf => Dark ? "#67D8E6" : "#0C7490",
        SettingsGroupKind.Devices => Dark ? "#56DEC7" : "#0E766E",
        SettingsGroupKind.Notices => Dark ? "#F5B95B" : "#B45309",
        SettingsGroupKind.Agenda => Dark ? "#FF9680" : "#C2410C",
        _ => Dark ? "#A8B2C8" : "#475569",
    };
    public SolidColorBrush Tinted(string hex, double opacity)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255), color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }
    public string Divider => Dark ? "#2D2D33" : "#E0E0E6";
    public string RowDivider => Dark ? "#242429" : "#EDEDF1";
    public string Inset => Dark ? "#25252B" : "#EFF0F4";
    public string InsetTrack => Dark ? "#18181C" : "#E3E4EA";
    public string Input => Dark ? "#202026" : "#FFFFFF";
    public string Popup => Dark ? "#222227" : "#FCFCFD";
    public string Border => Dark ? "#42424B" : "#CED1DA";
    public string InputBorder => Dark ? "#6F6F79" : "#848997";
    public string Accent => Dark ? "#88B0EE" : "#347BDF";
    public string Negative => Dark ? "#F0A6AA" : "#B12E3A";
    public string Caution => Dark ? "#E8B04B" : "#B7791F";
    public string Positive => Dark ? "#5DC98C" : "#2F9E5E";
    public string Link => Dark ? "#88B0EE" : "#2374DE";
    public void Apply(ResourceDictionary resources)
    {
        void Brush(string key, string color) => resources[key] = UI.Brush(color);
        Brush("SettingsTextPrimary", Primary); Brush("SettingsTextSecondary", Secondary);
        Brush("SettingsFillHover", Dark ? "#25252B" : "#E8E9EF");
        Brush("SettingsFillPressed", Dark ? "#363640" : "#DDDFE8");
        Brush("SettingsFillSelected", Dark ? "#41414A" : "#FFFFFF");
        Brush("SettingsNavSelected", Dark ? "#27272D" : "#FFFFFF");
        Brush("SettingsAccent", Dark ? "#348AEB" : "#2374DE");
        Brush("SettingsAccentFill", "#2374DE");
        Brush("SettingsAccentText", Accent); Brush("SettingsAccentTint", Dark ? "#24324A" : "#E4EEFC");
        Brush("SettingsAccentTintStrong", Dark ? "#2F4A75" : "#C8DCFA");
        Brush("SettingsAccentHover", "#1964C7");
        Brush("SettingsSliderAccent", Accent); Brush("SettingsTrackBrush", Dark ? "#42424A" : "#D3D6DF");
        Brush("SettingsBorder", Border); Brush("SettingsInput", Input); Brush("SettingsPopup", Popup);
        Brush("SettingsSwatchBorder", Dark ? "#65656F" : "#B0B3BE");
        Brush("SettingsScrollThumb", Dark ? "#62626D" : "#C4C7D0");
        Brush("SettingsScrollThumbHover", Dark ? "#858591" : "#A4A9B5");
        Brush("SettingsScrollThumbPressed", Dark ? "#A5A5AF" : "#8C929F");
        resources[SystemParameters.VerticalScrollBarWidthKey] = 12d;
        resources[SystemParameters.VerticalScrollBarButtonHeightKey] = 56d;
        Brush("SettingsInset", Inset); Brush("SettingsSurface", Surface);
        Brush("SettingsSubPanelBg", SubPanelBg); Brush("SettingsSubItemText", SubItemText);
        Brush("SettingsSwitchOff", InputBorder); Brush("SettingsInputBorder", InputBorder);
        Brush("SettingsError", Dark ? "#F0A6AA" : "#B12E3A");
        Brush("SettingsCaution", Caution);
    }
    public static bool IsDark(SettingsTheme theme)
    {
        if (theme != SettingsTheme.System) return theme == SettingsTheme.Dark;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { return false; }
    }
}
