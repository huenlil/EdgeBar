using System.Text.Json;
using System.Text.Json.Nodes;
using NodeValue = System.Text.Json.Nodes.JsonValue;

namespace EdgeBar.Core;

public static class SettingsMigrations
{
    private static readonly (Version Version, Action<JsonObject> Apply)[] Steps =
    [
        (new Version(0, 1, 0), To0_1_0),
        (new Version(1, 2, 3), To1_2_3),
        (new Version(1, 3, 0), To1_3_0),
    ];

    public static AppSettings Read(JsonObject root, Version running, out Version saved)
    {
        saved = VersionOf(root);
        var profiles = (root[nameof(AppSettings.Profiles)] as JsonArray ?? []).OfType<JsonObject>()
            .Select(profile => profile[nameof(AppProfile.Values)]).OfType<JsonObject>().ToList();
        foreach (var (version, apply) in Steps)
            if (version > saved && version <= running) { apply(root); foreach (var values in profiles) apply(values); }
        MemoryModeFromSwitch(root);
        DateFromTwoLineClock(root);
        NoticeSwitchesPerProfile(root);
        NoticesWithoutIslandSwitch(root);
        AgentNoticeRules(root);
        WeatherWithoutPerCity(root);
        WeatherDefaultSize(root);
        DriveBoxes(root);
        DriveFigures(root);
        SurfaceTransparencyApart(root);
        var settings = root.Deserialize<AppSettings>() ?? new();
        settings.Normalize();
        return settings;
    }

    public static AppSettings Read(string json, Version running, out Version saved) => Read(Parse(json), running, out saved);

    public static AppSettings Read(string json) => Read(json, ApplicationVersion.Parse(ApplicationVersion.Current), out _);

    public static JsonObject Parse(string json) => JsonNode.Parse(json) as JsonObject ?? throw new JsonException("Settings must be a JSON object.");

    public static Version VersionOf(JsonObject settings) =>
        ApplicationVersion.Parse(settings["AppVersion"] is NodeValue value && value.TryGetValue(out string? text) ? text : null);

    private static void To0_1_0(JsonObject root)
    {
        Split(root, "CompactSummary", "NotchSummary", "CapsuleSummary");
        Split(root, "CompactMusic", "NotchMusic", "CapsuleMusic");
        if (!root.ContainsKey("Language")) root["Language"] = Loc.Chinese;
        string[] switches = ["Claude", "Codex", "Antigravity", "Cursor"];
        if (root["Apps"] is not JsonArray && switches.Any(root.ContainsKey))
            root["Apps"] = new JsonArray(ProviderCatalog.BuiltIns.Select((id, i) =>
                JsonSerializer.SerializeToNode(new AppEntry { QuotaSource = id, UsageSource = id, Enabled = Flag(root, switches[i]) })).ToArray());
        foreach (var name in switches) root.Remove(name);
        if (root["Apps"] is not JsonArray apps) return;
        foreach (var app in apps.OfType<JsonObject>())
        {
            if (app["Id"] is { } id && !app.ContainsKey("QuotaSource")) app["QuotaSource"] = id.DeepClone();
            app.Remove("Id");
            if (app["UsageSource"] is NodeValue usage && usage.TryGetValue(out int source) && source is 8 or 9)
                app["UsageSource"] = (int)ProviderId.Claude;
        }
    }

    private static void To1_2_3(JsonObject root)
    {
        foreach (var style in new[] { "Notch", "Capsule" })
            if (!root.ContainsKey(style + "Equalizer")) root[style + "Equalizer"] = Flag(root, style + "Music");
        if (!root.ContainsKey("EqualizerColor")) root["EqualizerColor"] = (int)(Flag(root, "MusicCoverColor") ? ClockColor.Cover : ClockColor.White);
        root.Remove("MusicCoverColor");
    }

    private static void To1_3_0(JsonObject root)
    {
        if (root["CompactReadings"] is JsonArray readings)
        {
            var battery = readings.OfType<JsonObject>().FirstOrDefault(reading => reading["Item"] is NodeValue item && item.TryGetValue(out int number) && number == 256);
            bool shown = battery is not null && (battery["Visible"] is not NodeValue visible || !visible.TryGetValue(out bool on) || on);
            if (shown)
                foreach (var style in new[] { "Notch", "Capsule" })
                    if (!root.ContainsKey(style + "Devices")) root[style + "Devices"] = root[style + "Monitor"] is NodeValue monitor && monitor.TryGetValue(out bool showing) && showing;
            if (battery is not null) readings.Remove(battery);
        }
        if (!root.ContainsKey("DeviceWarningPercent") && root["DeviceLowPercent"] is NodeValue low && low.TryGetValue(out int percent)) root["DeviceWarningPercent"] = percent + 10;
        if (root["HiddenDevices"] is JsonArray hidden && !root.ContainsKey("DeviceChoices"))
            root["DeviceChoices"] = new JsonArray([.. hidden.OfType<JsonObject>().Select(device => (JsonNode)new JsonObject
            {
                ["Key"] = device["Key"]?.DeepClone(), ["Name"] = device["Name"]?.DeepClone(), ["Collapsed"] = false, ["Expanded"] = false
            })]);
        root.Remove("HiddenDevices");
        OrdinaryPanelRules(root);
    }

    private static void OrdinaryPanelRules(JsonObject root)
    {
        if (root["AlwaysOnTop"] is not NodeValue above || !above.TryGetValue(out bool on) || on) return;
        foreach (var name in new[] { "Maximized", "Borderless", "Exclusive" }) root[name] = (int)WindowBehavior.Normal;
    }

    private static void MemoryModeFromSwitch(JsonObject root)
    {
        if (root.ContainsKey("MemoryMode") || root["TrimMemoryWhenIdle"] is not NodeValue trim || !trim.TryGetValue(out bool on)) return;
        root["MemoryMode"] = (int)(on ? MemoryMode.Saver : MemoryMode.Balanced);
    }

    private static void DateFromTwoLineClock(JsonObject root)
    {
        static bool TwoLine(JsonObject values) => values["ClockStyle"] is NodeValue style && style.TryGetValue(out int number) && number == 1;
        var profiles = (root[nameof(AppSettings.Profiles)] as JsonArray ?? []).OfType<JsonObject>().Select(profile => profile[nameof(AppProfile.Values)]).OfType<JsonObject>();
        foreach (var values in profiles.Prepend(root))
        {
            if (TwoLine(values))
            {
                values["ClockStyle"] = (int)ClockStyle.Minimal; values["ClockDate"] = true; values["ClockDatePosition"] = (int)ClockDatePosition.Below;
                values["ClockDateFormat"] = (int)ClockDateFormat.MonthDaySlash; values["ClockWeekday"] = (int)ClockWeekday.After;
            }
            if (values["ThemeChoices"] is JsonObject choices)
                foreach (var choice in choices.Select(pair => pair.Value).OfType<JsonObject>().Where(TwoLine)) choice["ClockStyle"] = (int)ClockStyle.Minimal;
        }
    }

    private static void AgentNoticeRules(JsonObject root)
    {
        if (root[nameof(AppSettings.NoticeApps)] is not JsonArray rules) return;
        var keys = Agents.AgentHarnesses.All.Select(harness => Notices.NoticeKeys.Cli(null, harness.Name)).ToHashSet(StringComparer.Ordinal);
        foreach (var rule in rules.OfType<JsonObject>().Where(rule => rule["Key"] is NodeValue key && key.TryGetValue(out string? text) && keys.Contains(text!)).ToList())
            rules.Remove(rule);
    }

    private static void NoticeSwitchesPerProfile(JsonObject root)
    {
        if (root["NoticesEnabled"] is not NodeValue enabled) return;
        bool received = enabled.TryGetValue(out bool on) && on;
        bool island = received && Flag(root, "NoticeIsland");
        var profiles = (root[nameof(AppSettings.Profiles)] as JsonArray ?? []).OfType<JsonObject>().Select(profile => profile[nameof(AppProfile.Values)]).OfType<JsonObject>();
        foreach (var values in profiles.Prepend(root))
        {
            values["NoticeIsland"] = island;
            values["NoticesPage"] = received && Flag(values, "NoticesPage");
        }
        root.Remove("NoticesEnabled"); root.Remove("NoticeScreen");
    }

    private static void NoticesWithoutIslandSwitch(JsonObject root)
    {
        var profiles = (root[nameof(AppSettings.Profiles)] as JsonArray ?? []).OfType<JsonObject>().Select(profile => profile[nameof(AppProfile.Values)]).OfType<JsonObject>();
        foreach (var values in profiles.Prepend(root))
        {
            if (!values.ContainsKey("NoticeIsland")) continue;
            if (Flag(values, "NoticeIsland")) values[nameof(AppSettings.NoticesPage)] = true;
            values.Remove("NoticeIsland");
        }
    }

    private static void WeatherWithoutPerCity(JsonObject root)
    {
        var profiles = (root[nameof(AppSettings.Profiles)] as JsonArray ?? []).OfType<JsonObject>().Select(profile => profile[nameof(AppProfile.Values)]).OfType<JsonObject>();
        foreach (var values in profiles.Prepend(root))
        {
            if (values[nameof(AppSettings.Weather)] is not JsonObject weather || !weather.ContainsKey("CitySources") && !weather.ContainsKey("MutedWarningCities")) continue;
            if (weather["CitySources"] is JsonObject)
            {
                if (!weather.ContainsKey(nameof(WeatherSettings.Source))) weather[nameof(WeatherSettings.Source)] = WeatherSettings.AutoSource;
            }
            if (weather["MutedWarningCities"] is JsonArray muted && !weather.ContainsKey(nameof(WeatherSettings.Warnings)))
                weather[nameof(WeatherSettings.Warnings)] = !muted.Any(key => key is NodeValue value && value.TryGetValue(out string? text) && text == "auto");
            foreach (var old in new[] { "CitySources", "MutedWarningCities", "Chips", "LifestyleIndices", "HeFengHost", "HeFengDailyLimit", "HeFengMonthlyLimit", "CompactGlyph", "CompactTemperature" })
                weather.Remove(old);
        }
    }

    private static void WeatherDefaultSize(JsonObject root)
    {
        if (root.ContainsKey(nameof(AppSettings.WeatherLayout))) return;
        var profiles = (root[nameof(AppSettings.Profiles)] as JsonArray ?? []).OfType<JsonObject>().Select(profile => profile[nameof(AppProfile.Values)]).OfType<JsonObject>();
        foreach (var values in profiles.Prepend(root))
        {
            if (values[nameof(AppSettings.WeatherWidth)] is not NodeValue width || !width.TryGetValue(out double w)
                || values[nameof(AppSettings.WeatherHeight)] is not NodeValue height || !height.TryGetValue(out double h)) continue;
            if (w == 660 && h == 360 || w == 760 && h == 330) { values[nameof(AppSettings.WeatherWidth)] = 760.0; values[nameof(AppSettings.WeatherHeight)] = 350.0; }
        }
        root[nameof(AppSettings.WeatherLayout)] = 2;
    }

    private static void DriveBoxes(JsonObject root)
    {
        var profiles = (root[nameof(AppSettings.Profiles)] as JsonArray ?? []).OfType<JsonObject>().Select(profile => profile[nameof(AppProfile.Values)]).OfType<JsonObject>();
        foreach (var values in profiles.Prepend(root))
        {
            if (values[nameof(AppSettings.CompactReadings)] is not JsonArray readings) continue;
            foreach (var drives in readings.OfType<JsonObject>())
            {
                if (drives[nameof(CompactReading.Item)] is not NodeValue item || !item.TryGetValue(out int number) || number != (int)CompactMonitorItems.Storage
                    || drives.ContainsKey(nameof(CompactReading.Gauge))) continue;
                bool heat = drives[nameof(CompactReading.Figures)] is JsonArray figures
                    && figures.Any(figure => figure is NodeValue value && value.TryGetValue(out string? name) && string.Equals(name, CompactFigures.Temperature, StringComparison.OrdinalIgnoreCase));
                drives.Remove(nameof(CompactReading.Figures));
                if (heat) drives[nameof(CompactReading.Figures)] = new JsonArray(CompactFigures.Speed, CompactFigures.Temperature);
                drives[nameof(CompactReading.Gauge)] = (int)DriveGauge.Space;
                drives[nameof(CompactReading.ShowValue)] = true;
            }
        }
    }

    private static void DriveFigures(JsonObject root)
    {
        var profiles = (root[nameof(AppSettings.Profiles)] as JsonArray ?? []).OfType<JsonObject>().Select(profile => profile[nameof(AppProfile.Values)]).OfType<JsonObject>();
        foreach (var values in profiles.Prepend(root))
        {
            if (values[nameof(AppSettings.CompactReadings)] is not JsonArray readings) continue;
            foreach (var drives in readings.OfType<JsonObject>())
            {
                if (drives[nameof(CompactReading.Item)] is not NodeValue item || !item.TryGetValue(out int number) || number != (int)CompactMonitorItems.Storage
                    || drives[nameof(CompactReading.Figures)] is not JsonArray figures) continue;
                bool busy = drives[nameof(CompactReading.Gauge)] is NodeValue gauge && gauge.TryGetValue(out int traced) && traced == (int)DriveGauge.Activity;
                for (int i = 0; i < figures.Count; i++)
                    if (figures[i] is NodeValue value && value.TryGetValue(out string? name) && string.Equals(name, CompactFigures.Usage, StringComparison.OrdinalIgnoreCase))
                        figures[i] = busy ? CompactFigures.Activity : CompactFigures.Space;
            }
        }
    }

    private static void SurfaceTransparencyApart(JsonObject root)
    {
        var profiles = (root[nameof(AppSettings.Profiles)] as JsonArray ?? []).OfType<JsonObject>().Select(profile => profile[nameof(AppProfile.Values)]).OfType<JsonObject>();
        foreach (var values in profiles.Prepend(root))
            Split(values, "SurfaceTransparency", nameof(AppSettings.CompactSurfaceTransparency), nameof(AppSettings.ExpandedSurfaceTransparency));
    }

    private static bool Flag(JsonObject root, string name) => root[name] is not NodeValue value || !value.TryGetValue(out bool flag) || flag;

    private static void Split(JsonObject root, string old, params string[] names)
    {
        if (root[old] is not { } value) return;
        foreach (var name in names)
            if (!root.ContainsKey(name)) root[name] = value.DeepClone();
        root.Remove(old);
    }
}
