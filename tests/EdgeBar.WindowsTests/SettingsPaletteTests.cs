using EdgeBar;
using EdgeBar.Core;

// Verifies SettingsPalette color hierarchy and WCAG AA (>= 4.5:1) legibility in both dark and light modes.
internal static class SettingsPaletteTests
{
    public static void Run(Action<string, bool> check)
    {
        foreach (bool dark in new[] { true, false })
        {
            string mode = dark ? "dark" : "light";
            var palette = new SettingsPalette(dark);
            ThemeColor sidebar = ThemeColor.Parse(palette.Sidebar);
            ThemeColor surface = ThemeColor.Parse(palette.Surface);
            ThemeColor subPanel = ThemeColor.Parse(palette.SubPanelBg);
            ThemeColor subText = ThemeColor.Parse(palette.SubItemText);

            foreach (var group in Enum.GetValues<SettingsGroupKind>())
            {
                ThemeColor accent = ThemeColor.Parse(palette.GroupColor(group));
                double vsSidebar = ThemeColor.Contrast(accent, sidebar);
                double vsSurface = ThemeColor.Contrast(accent, surface);
                check($"SettingsPalette ({mode}) {group} contrast >= 4.5 on sidebar ({vsSidebar:F2}) and surface ({vsSurface:F2})",
                    vsSidebar >= 4.5 && vsSurface >= 4.5);
            }

            double subContrast = ThemeColor.Contrast(subText, subPanel);
            bool distinct = !string.Equals(palette.SubItemText, palette.Primary, StringComparison.OrdinalIgnoreCase);
            bool subPanelDistinct = !string.Equals(palette.SubPanelBg, palette.Surface, StringComparison.OrdinalIgnoreCase);
            check($"SettingsPalette ({mode}) SubItemText contrast >= 4.5 on SubPanelBg ({subContrast:F2}) and distinct from Primary/Surface",
                subContrast >= 4.5 && distinct && subPanelDistinct);
        }

        string previousLanguage = Loc.Language;
        try
        {
            static Dictionary<string, string> ReadCatalog(string language)
            {
                using var stream = typeof(Loc).Assembly.GetManifestResourceStream($"EdgeBar.Core.i18n.{language}.json")
                    ?? throw new InvalidOperationException($"Missing embedded catalog for {language}.");
                return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
                    ?? throw new InvalidOperationException($"Empty catalog for {language}.");
            }

            var tw = ReadCatalog(Loc.TraditionalChinese);
            var cn = ReadCatalog(Loc.Chinese);
            var en = ReadCatalog(Loc.English);
            check($"i18n catalogs loaded ({en.Count} keys) with identical key sets across zh-TW/zh-CN/en-US",
                en.Count > 1000
                && tw.Count == en.Count
                && cn.Count == en.Count
                && tw.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(en.Keys)
                && cn.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(en.Keys));

            Loc.Use(Loc.TraditionalChinese);
            check("Traditional Chinese weather condition names use 雲/陰/陣雨",
                WeatherText.Condition(1) == "少雲"
                && WeatherText.Condition(2) == "多雲"
                && WeatherText.Condition(3) == "陰"
                && WeatherText.Condition(80) == "陣雨"
                && WeatherText.Condition(95) == "雷陣雨");
            check("Loc.ToTraditional converts weather phrases 多云转阵雨 -> 多雲轉陣雨",
                Loc.ToTraditional("多云转阵雨") == "多雲轉陣雨");
            check("Loc.S returns localized strings and falls back to key when missing",
                Loc.S("weathertext.partly_cloudy") == "多雲"
                && Loc.S("settingsweather.san_francisco_california") == "信義區 · 臺北市"
                && Loc.S("nonexistent.i18n.key") == "nonexistent.i18n.key");
        }
        finally
        {
            Loc.Use(previousLanguage);
        }
    }
}
