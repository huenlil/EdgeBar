using System.Text.Json;
using EdgeBar.Core;

static class DockTests
{
    public static void Run(Action<string, bool> check)
    {
        // Hotkey normalization
        check("Dock hotkey normalize accepts digits/letters, '-', and rejects invalid",
            DockItems.NormalizeHotkey("a") == "A"
            && DockItems.NormalizeHotkey(" 5 ") == "5"
            && DockItems.NormalizeHotkey("-") == "-"
            && DockItems.NormalizeHotkey("Ctrl+1") == ""
            && DockItems.NormalizeHotkey("  ") == "");

        // Default name extraction
        check("Dock default name strips launcher extensions and trailing folder slashes",
            DockItems.DefaultNameForPath(@"C:\Program Files\Git\git-bash.exe") == "git-bash"
            && DockItems.DefaultNameForPath(@"C:\Users\me\Desktop\App.lnk") == "App"
            && DockItems.DefaultNameForPath(@"D:\Tools\Scripts\") == "Scripts"
            && DockItems.DefaultNameForPath(@"C:\") == "C:");

        // Auto-numbering (1-9), disabled ('-'), custom override, collision avoidance
        var items = new List<DockItem>();
        check("Dock TryAdd adds distinct items and rejects duplicate path+args",
            DockItems.TryAdd(items, new DockItem { Path = @"C:\Apps\A.exe" })
            && !DockItems.TryAdd(items, new DockItem { Path = @"c:\apps\a.exe" })
            && DockItems.TryAdd(items, new DockItem { Path = @"C:\Apps\A.exe", Arguments = "--profile dev" })
            && DockItems.TryAdd(items, new DockItem { Path = @"C:\Apps\C.exe", Hotkey = "1" })
            && DockItems.TryAdd(items, new DockItem { Path = @"C:\Apps\D.exe", Hotkey = "-" })
            && DockItems.TryAdd(items, new DockItem { Path = @"C:\Apps\E.exe", Hotkey = "e" }));

        check("Dock EffectiveHotkey avoids duplicate with explicit claim and respects disabled",
            DockItems.EffectiveHotkey(items, 0) == "" // '1' was explicitly claimed by index 2
            && DockItems.EffectiveHotkey(items, 1) == "2"
            && DockItems.EffectiveHotkey(items, 2) == "1"
            && DockItems.EffectiveHotkey(items, 3) == ""
            && DockItems.EffectiveHotkey(items, 4) == "E");

        check("Dock MatchHotkey resolves effective hotkeys case-insensitively",
            DockItems.MatchHotkey(items, "e")?.Path == @"C:\Apps\E.exe"
            && DockItems.MatchHotkey(items, "1")?.Path == @"C:\Apps\C.exe"
            && DockItems.MatchHotkey(items, "9") is null);

        // Move and Remove
        Guid secondId = items[1].Id;
        check("Dock Move and Remove update ordering cleanly",
            DockItems.Move(items, secondId, 0)
            && items[0].Id == secondId
            && !DockItems.Move(items, secondId, 0)
            && DockItems.Remove(items, secondId)
            && items.All(i => i.Id != secondId));

        // Beyond 9 items gets no auto-hotkey unless explicit
        var many = new List<DockItem>();
        for (int i = 0; i < 12; i++)
            DockItems.TryAdd(many, new DockItem { Path = $@"C:\Apps\App{i}.exe" });
        many[10].Hotkey = "k";
        check("Dock auto-hotkey stops after slot 9 unless explicit key assigned",
            DockItems.EffectiveHotkey(many, 8) == "9"
            && DockItems.EffectiveHotkey(many, 9) == ""
            && DockItems.EffectiveHotkey(many, 10) == "K");

        // AppSettings integration, copy, JSON round-trip, GlobalKeys, and HotkeyKind.DockMenu
        var settings = new AppSettings
        {
            DockPage = true,
            DockWidth = 620,
            DockHeight = 220,
            DockMenuHotkey = "Ctrl+Alt+D",
            DefaultPage = DefaultPanelPage.Dock,
            LastPage = PanelPage.Dock,
            DockItems = [new DockItem { Name = "Term", Path = @"C:\Windows\System32\cmd.exe", RunAsAdmin = true, Hotkey = "t" }]
        };
        var copy = settings.Copy();
        copy.DockItems[0].RunAsAdmin = false;
        var roundTrip = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
        roundTrip.Normalize();

        check("Dock settings round-trip, copy, global keys, and hotkey registration work",
            (int)PanelPage.Dock == 8 && (int)DefaultPanelPage.Dock == 10
            && PanelPages.Opening(DefaultPanelPage.Dock) == PanelPage.Dock
            && PanelPages.Size(roundTrip, PanelPage.Dock) == (620, 220)
            && roundTrip.DockItems.Count == 1
            && roundTrip.DockItems[0].RunAsAdmin
            && roundTrip.DockItems[0].Hotkey == "T"
            && settings.DockItems[0].RunAsAdmin
            && !copy.DockItems[0].RunAsAdmin
            && Profiles.GlobalKeys.Contains(nameof(AppSettings.DockItems))
            && Profiles.GlobalKeys.Contains(nameof(AppSettings.DockMenuHotkey))
            && HotkeyText.Plan(k => roundTrip.Hotkey(k), _ => true)[HotkeyKind.DockMenu] == (null, "Ctrl+Alt+D"));

        // DockFanLayout arc & direction tests
        var downLeft = DockFanLayout.Arrange(5, openDownward: true, curveLeft: true);
        var upRight = DockFanLayout.Arrange(4, openDownward: false, curveLeft: false);
        check("DockFanLayout generates monotonic arc offsets and tilt direction",
            DockFanLayout.Arrange(0, true, true).Count == 0
            && downLeft.Count == 5
            && downLeft.All(s => s.OffsetY > 0 && s.OffsetX < 0 && s.AngleDegrees < 0)
            && downLeft[4].OffsetY > downLeft[0].OffsetY
            && Math.Abs(downLeft[4].OffsetX) > Math.Abs(downLeft[0].OffsetX)
            && upRight.Count == 4
            && upRight.All(s => s.OffsetY < 0 && s.OffsetX > 0 && s.AngleDegrees < 0)
            && DockFanLayout.ShouldCurveLeft(1400, 0, 1920)
            && !DockFanLayout.ShouldCurveLeft(400, 0, 1920)
            && DockFanLayout.ShouldOpenDownward(100, 0, 1040)
            && !DockFanLayout.ShouldOpenDownward(900, 0, 1040));

        // DockViewMode ViewSpec and settings normalization
        var gridSpec = DockItems.ViewSpec(DockViewMode.Grid);
        var listSpec = DockItems.ViewSpec(DockViewMode.List);
        var bigSpec = DockItems.ViewSpec(DockViewMode.BigIcon);
        var viewSettings = new AppSettings { DockView = (DockViewMode)99 };
        viewSettings.Normalize();
        var bigSettings = new AppSettings { DockView = DockViewMode.BigIcon };
        var bigRoundTrip = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(bigSettings));
        check("DockViewMode ViewSpec and AppSettings serialization/normalization work",
            gridSpec.IconSize == 28 && gridSpec.FanIconSize == 36
            && listSpec.IconSize == 20 && listSpec.TileHeight == 34 && listSpec.FanIconSize == 28
            && bigSpec.IconSize == 48 && bigSpec.TileWidth == 112 && bigSpec.FanIconSize == 46
            && viewSettings.DockView == DockViewMode.Grid
            && bigRoundTrip?.DockView == DockViewMode.BigIcon);

        // DockFanLayout view-bottom anchoring & raised-cosine magnification curve
        var work = new DipRect(0, 0, 1920, 1040);
        var topView = new DipRect(680, 0, 560, 220);
        var bottomView = new DipRect(680, 820, 560, 220);
        var anchor = new DipRect(1100, 12, 28, 24);
        var (_, downTop) = DockFanLayout.PlaceWindow(anchor, topView, work, 340, 320, slot0IconCenterX: 280, slot0TopY: 42, iconSize: 36, openDownward: true, gap: 6);
        var (_, upTop) = DockFanLayout.PlaceWindow(anchor, bottomView, work, 340, 320, slot0IconCenterX: 280, slot0TopY: 242, iconSize: 36, openDownward: false, gap: 6);
        var (clampedLeft, clampedTop) = DockFanLayout.PlaceWindow(new DipRect(1900, 0, 20, 20), new DipRect(1800, 900, 100, 120), work, 340, 320, slot0IconCenterX: 280, slot0TopY: 242, iconSize: 36, openDownward: false, gap: 6);
        check("DockFanLayout.PlaceWindow anchors cleanly to current view edge and clamps to work area",
            DockFanLayout.ShouldOpenDownward(topView.Y, topView.Bottom, work.Y, work.Bottom, 320)
            && !DockFanLayout.ShouldOpenDownward(bottomView.Y, bottomView.Bottom, work.Y, work.Bottom, 320)
            && Math.Abs((downTop + 42) - (topView.Bottom + 6)) < 0.001
            && Math.Abs((upTop + 242 + 36) - (bottomView.Y - 6)) < 0.001
            && clampedLeft >= work.X + 4 && clampedLeft <= work.Right - 340 - 4
            && clampedTop >= work.Y + 4 && clampedTop <= work.Bottom - 320 - 4);

        double m0 = DockFanLayout.MagnifyScale(0, 100, 1.32);
        double m25 = DockFanLayout.MagnifyScale(25, 100, 1.32);
        double m50 = DockFanLayout.MagnifyScale(50, 100, 1.32);
        double m75 = DockFanLayout.MagnifyScale(75, 100, 1.32);
        double m100 = DockFanLayout.MagnifyScale(100, 100, 1.32);
        double mOver = DockFanLayout.MagnifyScale(150, 100, 1.32);
        check("DockFanLayout.MagnifyScale follows smooth monotonic raised-cosine curve",
            Math.Abs(m0 - 1.32) < 0.001
            && m0 > m25 && m25 > m50 && m50 > m75 && m75 > m100
            && Math.Abs(m50 - 1.16) < 0.001
            && m100 == 1.0 && mOver == 1.0);
    }
}
