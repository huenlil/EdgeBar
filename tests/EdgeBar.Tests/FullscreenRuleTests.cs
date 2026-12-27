using System.Text.Json;
using EdgeBar.Core;

internal static class FullscreenRuleTests
{
    internal static void Run(Action<string, bool> check)
    {
        var byName = new FullscreenRule("Sahhpire");
        var byPath = new FullscreenRule("Other", @"F:\Apps\Sahhpire\Sahhpire.exe");
        check("Fullscreen rule matches process name (case- and .exe-insensitive) and path (either slash, with name fallback)",
            ScreenPolicy.Matches(byName, "sahhpire", "") && ScreenPolicy.Matches(byName, "Sahhpire.exe", "")
            && ScreenPolicy.Matches(new FullscreenRule("Sahhpire.exe"), "Sahhpire", "") && !ScreenPolicy.Matches(byName, "Sahhpire2", "")
            && ScreenPolicy.Matches(byPath, "unrelated", @"f:\apps\sahhpire\SAHHPIRE.EXE") && ScreenPolicy.Matches(byPath, "unrelated", "F:/Apps/Sahhpire/Sahhpire.exe")
            && ScreenPolicy.Matches(byPath, "Other", null) && !ScreenPolicy.Matches(byPath, "unrelated", @"F:\Other\Sahhpire.exe"));

        var global = new AppSettings();
        var exempt = new FullscreenRule("Sahhpire") { Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal, Exclusive = WindowBehavior.Normal };
        var blanket = new AppSettings { FullscreenRules = [exempt] };
        var mixed = new AppSettings { FullscreenRules = [new FullscreenRule("Sahhpire") { Maximized = WindowBehavior.Hide, Exclusive = WindowBehavior.Line }] };
        check("App rules override global behaviors per context while leaving Follow and Desktop on global/normal",
            global.Behavior(ScreenContext.Maximized) == WindowBehavior.Line && global.Behavior(ScreenContext.Borderless) == WindowBehavior.Hide && global.Behavior(ScreenContext.Desktop) == WindowBehavior.Normal
            && blanket.Behavior(ScreenContext.Maximized, "sahhpire", "") == WindowBehavior.Normal && blanket.Behavior(ScreenContext.Borderless, "Sahhpire", @"F:\x\Sahhpire.exe") == WindowBehavior.Normal
            && blanket.Behavior(ScreenContext.Exclusive, "sahhpire") == WindowBehavior.Normal && blanket.Behavior(ScreenContext.Borderless, "Other", "") == WindowBehavior.Hide
            && mixed.Behavior(ScreenContext.Maximized, "Sahhpire") == WindowBehavior.Hide && mixed.Behavior(ScreenContext.Borderless, "Sahhpire") == WindowBehavior.Hide
            && mixed.Behavior(ScreenContext.Exclusive, "Sahhpire") == WindowBehavior.Line && mixed.Behavior(ScreenContext.Desktop, "Sahhpire") == WindowBehavior.Normal);

        var ordinary = new AppSettings
        {
            AlwaysOnTop = false, Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Line, Exclusive = WindowBehavior.Hide,
            FullscreenRules = [new FullscreenRule("Sahhpire") { Maximized = WindowBehavior.Line }]
        };
        check("A non-topmost panel follows global and per-app rules, including background fullscreen",
            ordinary.Behavior(ScreenContext.Maximized) == WindowBehavior.Normal && ordinary.Behavior(ScreenContext.Borderless) == WindowBehavior.Line
            && ordinary.Behavior(ScreenContext.Exclusive) == WindowBehavior.Hide
            && ordinary.Behavior(ScreenContext.Maximized, "Sahhpire") == WindowBehavior.Line
            && ordinary.Behavior(ScreenContext.BackgroundFullscreen, "Sahhpire", "", ScreenContext.Maximized) == WindowBehavior.Line
            && ordinary.Behavior(ScreenContext.Maximized, "Other") == WindowBehavior.Normal);

        // 1.3.0 migration compatibility: pre-1.3.0 non-topmost settings keep Normal in all three global rules.
        var before = SettingsMigrations.Read("""{"AppVersion":"1.2.5","AlwaysOnTop":false,"Maximized":1,"Borderless":2,"Exclusive":2}""", new Version(1, 3, 0), out _);
        var beforeDefaults = SettingsMigrations.Read("""{"AppVersion":"1.2.5","AlwaysOnTop":false}""", new Version(1, 3, 0), out _);
        var above = SettingsMigrations.Read("""{"AppVersion":"1.2.5","Maximized":1,"Borderless":2,"Exclusive":0}""", new Version(1, 3, 0), out _);
        var later = SettingsMigrations.Read("""{"AppVersion":"1.3.0","AlwaysOnTop":false,"Maximized":1}""", new Version(1, 3, 0), out _);
        check("1.3.0 migration keeps pre-1.3.0 ordinary panels Normal while preserving topmost and post-1.3.0 rules",
            !before.AlwaysOnTop && before.Maximized == WindowBehavior.Normal && before.Borderless == WindowBehavior.Normal && before.Exclusive == WindowBehavior.Normal
            && beforeDefaults.Maximized == WindowBehavior.Normal && beforeDefaults.Borderless == WindowBehavior.Normal && beforeDefaults.Exclusive == WindowBehavior.Normal
            && above.AlwaysOnTop && above.Maximized == WindowBehavior.Line && above.Borderless == WindowBehavior.Hide && above.Exclusive == WindowBehavior.Normal
            && later.Maximized == WindowBehavior.Line && JsonSerializer.Deserialize<AppSettings>("{}")!.AlwaysOnTop);

        // Serialization and legacy FullscreenExceptions migration.
        var saved = JsonSerializer.Deserialize<AppSettings>("""{"FullscreenRules":[{"Name":"Sahhpire","Path":"","Maximized":2,"Borderless":null,"Exclusive":1}]}""")!;
        saved.Normalize();
        var legacy = JsonSerializer.Deserialize<AppSettings>("""{"FullscreenExceptions":[{"Name":"Sahhpire","Path":"D:\\Sapphire\\Sapphire.exe"}]}""")!;
        legacy.Normalize();
        check("Fullscreen rules round-trip and legacy FullscreenExceptions migrate to Normal rules",
            saved.FullscreenRules is [var round] && round.Name == "Sahhpire" && round.Maximized == WindowBehavior.Hide && round.Borderless is null && round.Exclusive == WindowBehavior.Line
            && legacy.FullscreenRules is [var moved] && moved.Name == "Sahhpire" && moved.Maximized == WindowBehavior.Normal && moved.Borderless == WindowBehavior.Normal && moved.Exclusive == WindowBehavior.Normal
            && legacy.FullscreenExceptions.Count == 0 && legacy.Behavior(ScreenContext.Borderless, "Sapphire", @"D:\Sapphire\Sapphire.exe") == WindowBehavior.Normal);

        var settings = new AppSettings
        {
            FullscreenRules = [new(" Sahhpire ", @"F:\Apps\Sahhpire\Sahhpire.EXE"), new("sahhpire", @"f:\apps\sahhpire\sahhpire.exe"), new("", ""), new("", @"F:\Apps\Other\Other.exe")]
        };
        settings.Normalize();
        var copy = settings.Copy(); copy.FullscreenRules.Add(new FullscreenRule("Extra"));
        var many = new AppSettings { FullscreenRules = Enumerable.Range(0, 40).Select(i => new FullscreenRule("App" + i)).ToList() };
        many.Normalize();
        check("Normalization deduplicates, drops empty rules, derives path-only names, caps count and isolates copies",
            settings.FullscreenRules.Count == 2 && settings.FullscreenRules[0] is { Name: "Sahhpire", Maximized: null } && settings.FullscreenRules[1] is { Name: "Other" }
            && copy.FullscreenRules.Count == 3 && many.FullscreenRules.Count == AppPresets.MaximumFullscreenExceptions);

        check("WhatChanged ranks context above app above none, including panel-observed unseen context changes",
            ScreenPolicy.WhatChanged(ScreenContext.Maximized, "a", "p", ScreenContext.Desktop, "b", "q") == ScreenPolicy.ForegroundChange.Context
            && ScreenPolicy.WhatChanged(ScreenContext.Maximized, "app2", "p", ScreenContext.Maximized, "app1", "p") == ScreenPolicy.ForegroundChange.App
            && ScreenPolicy.WhatChanged(ScreenContext.Maximized, "app", "q", ScreenContext.Maximized, "app", "p") == ScreenPolicy.ForegroundChange.App
            && ScreenPolicy.WhatChanged(ScreenContext.Desktop, "app", "p", ScreenContext.Desktop, "app", "p") == ScreenPolicy.ForegroundChange.None
            && ScreenPolicy.WhatChanged(ScreenContext.Desktop, "", "", ScreenContext.Desktop, "", "", ScreenContext.Borderless) == ScreenPolicy.ForegroundChange.Context
            && ScreenPolicy.WhatChanged(ScreenContext.Desktop, "app", "p", ScreenContext.Desktop, "app", "p", ScreenContext.Desktop) == ScreenPolicy.ForegroundChange.None
            && ScreenPolicy.WhatChanged(ScreenContext.Desktop, "app2", "p", ScreenContext.Desktop, "app", "p", ScreenContext.Desktop) == ScreenPolicy.ForegroundChange.App);

        var browser = new AppSettings
        {
            Maximized = WindowBehavior.Line, Borderless = WindowBehavior.Hide,
            FullscreenRules = [new FullscreenRule("chrome") { Maximized = WindowBehavior.Normal }]
        };
        check("Background fullscreen follows app rule first, then global rule, and defaults to Normal without kind",
            browser.Behavior(ScreenContext.BackgroundFullscreen, "chrome", "", ScreenContext.Maximized) == WindowBehavior.Normal
            && browser.Behavior(ScreenContext.BackgroundFullscreen, "firefox", "", ScreenContext.Maximized) == WindowBehavior.Line
            && browser.Behavior(ScreenContext.BackgroundFullscreen, "chrome", "", ScreenContext.Borderless) == WindowBehavior.Hide
            && browser.Behavior(ScreenContext.BackgroundFullscreen) == WindowBehavior.Normal);

        var occupied = new AppSettings
        {
            Occupied = WindowBehavior.Line, AlwaysOnTop = false,
            FullscreenRules = [new FullscreenRule("chrome") { Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal, Exclusive = WindowBehavior.Normal }]
        };
        var savedChoice = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(new AppSettings { Occupied = WindowBehavior.Hide }))!;
        var broken = JsonSerializer.Deserialize<AppSettings>("""{"Occupied":7}""")!; broken.Normalize();
        check("Occupied context defaults to Line, ignores per-app rules, persists and falls back from unknown values",
            new AppSettings().Behavior(ScreenContext.Occupied, "Any", "") == WindowBehavior.Line
            && occupied.Behavior(ScreenContext.Occupied, "chrome", "") == WindowBehavior.Line
            && savedChoice.Occupied == WindowBehavior.Hide && broken.Occupied == WindowBehavior.Line
            && JsonSerializer.Deserialize<AppSettings>("{}")!.Occupied == WindowBehavior.Line);

        var through = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(new AppSettings { Borderless = WindowBehavior.PassThrough, Occupied = WindowBehavior.PassThrough }))!;
        through.Normalize();
        check("PassThrough preserves earlier enum numbers, persists across contexts and never shows the indicator",
            (int)WindowBehavior.Normal == 0 && (int)WindowBehavior.Line == 1 && (int)WindowBehavior.Hide == 2
            && through.Behavior(ScreenContext.Borderless, "Game", "") == WindowBehavior.PassThrough
            && through.Behavior(ScreenContext.Occupied) == WindowBehavior.PassThrough && through.Behavior(ScreenContext.Desktop) == WindowBehavior.Normal
            && !new AppSettings { Style = CompactStyle.Notch, Maximized = WindowBehavior.PassThrough, Borderless = WindowBehavior.PassThrough,
                Exclusive = WindowBehavior.PassThrough, Occupied = WindowBehavior.PassThrough }.IndicatorMayShow);

        check("HasCaption requires both WS_BORDER and WS_DLGFRAME bits",
            ScreenPolicy.HasCaption(0x00C00000L)
            && !ScreenPolicy.HasCaption(0x00800000L)
            && !ScreenPolicy.HasCaption(0x00400000L)
            && !ScreenPolicy.HasCaption(0x80000000L));

        check("CoversMonitor honors 2px tolerance and rejects work area or empty/inverted rects",
            ScreenPolicy.CoversMonitor(0, 0, 1920, 1080, 0, 0, 1920, 1080)
            && ScreenPolicy.CoversMonitor(2, 2, 1918, 1078, 0, 0, 1920, 1080)
            && !ScreenPolicy.CoversMonitor(0, 0, 1920, 1032, 0, 0, 1920, 1080)
            && !ScreenPolicy.CoversMonitor(0, 0, 0, 0, 0, 0, 0, 0)
            && !ScreenPolicy.CoversMonitor(100, 100, 50, 50, 0, 0, 1920, 1080));

        check("IgnoresBackground filters tool windows, transparent windows, and zero-alpha layered windows",
            ScreenPolicy.IgnoresBackground(0x80L, false)
            && ScreenPolicy.IgnoresBackground(0x20L, false)
            && ScreenPolicy.IgnoresBackground(0x00080000L, true)
            && !ScreenPolicy.IgnoresBackground(0x00080000L, false)
            && !ScreenPolicy.IgnoresBackground(0L, false));

        check("Classify matches zoomed borderless, captioned borderless, and captioned maximized consistently",
            ScreenPolicy.Classify(false, true, false, true) == ScreenContext.Borderless
            && ScreenPolicy.Classify(false, true, true, false) == ScreenContext.Borderless
            && ScreenPolicy.Classify(false, true, true, true) == ScreenContext.Maximized);

        check("WhatChanged detects BackgroundKind changes within BackgroundFullscreen",
            ScreenPolicy.WhatChanged(ScreenContext.BackgroundFullscreen, "chrome", "p", ScreenContext.BackgroundFullscreen, "chrome", "p",
                null, ScreenContext.Borderless, ScreenContext.Maximized) == ScreenPolicy.ForegroundChange.Context
            && ScreenPolicy.WhatChanged(ScreenContext.BackgroundFullscreen, "chrome", "p", ScreenContext.BackgroundFullscreen, "chrome", "p",
                null, ScreenContext.Maximized, ScreenContext.Borderless) == ScreenPolicy.ForegroundChange.Context
            && ScreenPolicy.WhatChanged(ScreenContext.BackgroundFullscreen, "chrome", "p", ScreenContext.BackgroundFullscreen, "chrome", "p",
                null, ScreenContext.Maximized, ScreenContext.Maximized, ScreenContext.Borderless) == ScreenPolicy.ForegroundChange.Context
            && ScreenPolicy.WhatChanged(ScreenContext.BackgroundFullscreen, "chrome", "p", ScreenContext.BackgroundFullscreen, "chrome", "p",
                null, ScreenContext.Borderless, ScreenContext.Borderless, ScreenContext.Borderless) == ScreenPolicy.ForegroundChange.None
            && ScreenPolicy.WhatChanged(ScreenContext.BackgroundFullscreen, "firefox", "p", ScreenContext.BackgroundFullscreen, "chrome", "p",
                null, ScreenContext.Borderless, ScreenContext.Borderless, ScreenContext.Borderless) == ScreenPolicy.ForegroundChange.App);
    }
}
