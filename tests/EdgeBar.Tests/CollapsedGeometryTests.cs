using EdgeBar.Core;

internal static class CollapsedGeometryTests
{
    internal static void Run(string root, Action<string, bool> check)
    {
        static bool Near(double a, double b) => Math.Abs(a - b) < 1e-9;
        var monitor = new DipRect(0, 0, 1920, 1080);
        var work = new DipRect(0, 0, 1920, 1032);
        var defaults = new AppSettings();

        var notch = CollapsedGeometry.Resolve(defaults, CompactStyle.Notch, monitor, work);
        var capsule = CollapsedGeometry.Resolve(defaults, CompactStyle.Capsule, monitor, work);
        var line = CollapsedGeometry.Resolve(defaults, CompactStyle.Line, monitor, work);
        var moved = new AppSettings { NotchOffsetX = 3000, CapsuleOffsetX = -3000, LineOffsetX = 100, NotchWidth = 300 };
        var movedNotch = CollapsedGeometry.Resolve(moved, CompactStyle.Notch, monitor, work);
        var movedCapsule = CollapsedGeometry.Resolve(moved, CompactStyle.Capsule, monitor, work);
        var movedLine = CollapsedGeometry.Resolve(moved, CompactStyle.Line, monitor, work);
        check("Offsets stop at the monitor edge without altering saved values, and the notch stays at y=0 over a top taskbar",
            Near(movedNotch.Surface.X, 1620) && Near(movedCapsule.Surface.X, 0) && Near(movedLine.Surface.X, 1032)
            && moved.NotchOffsetX == 3000 && moved.CapsuleOffsetX == -3000
            && CollapsedGeometry.Resolve(moved, CompactStyle.Notch, monitor, new DipRect(0, 48, 1920, 1032)).Surface.Y == 0);

        var leftBar = new DipRect(60, 40, 1860, 1040);
        var capsuleInWork = CollapsedGeometry.Resolve(new AppSettings { CapsuleOffsetX = -3000 }, CompactStyle.Capsule, monitor, leftBar);
        var lineInWork = CollapsedGeometry.Resolve(defaults, CompactStyle.Line, monitor, leftBar);
        var capsuleOverTop = CollapsedGeometry.Resolve(new AppSettings { CapsuleTop = -3000 }, CompactStyle.Capsule, monitor, leftBar);
        var low = CollapsedGeometry.Resolve(new AppSettings { CapsuleTop = 200, CapsuleHeight = 64 }, CompactStyle.Capsule, new DipRect(0, 0, 800, 240), new DipRect(0, 0, 800, 220));
        check("The line stays in the work area; the capsule can reach monitor edges over side, top and bottom taskbars",
            Near(capsuleInWork.Surface.X, 0) && Near(capsuleInWork.Surface.Y, 45) && Near(capsuleOverTop.Surface.Y, 0)
            && Near(lineInWork.Surface.Y, 44) && Near(lineInWork.Surface.X, 60 + (1860 - 56) / 2.0)
            && CollapsedGeometry.OffsetXRange(CompactStyle.Capsule, 196, monitor, leftBar) == (-(60 + (1860 - 196) / 2.0), 1920 - 196 - (60 + (1860 - 196) / 2.0))
            && CollapsedGeometry.CapsuleTopRange(32, monitor, leftBar) == (-40, 1080 - 40 - 32)
            && Near(low.Surface.Y, 240 - 64) && Near(low.Surface.Bottom, 240));

        var topBar = new DipRect(0, 48, 1920, 1032);
        var lowered = CollapsedGeometry.Resolve(new AppSettings { CapsuleTop = 40 }, CompactStyle.Capsule, monitor, work);
        var overTopBar = CollapsedGeometry.Resolve(new AppSettings { CapsuleTop = -40 }, CompactStyle.Capsule, monitor, topBar);
        var topBarNear = CollapsedGeometry.Resolve(new AppSettings { CapsuleTop = 5 }, CompactStyle.Capsule, monitor, topBar);
        var topBarLowered = CollapsedGeometry.Resolve(new AppSettings { CapsuleTop = 52 }, CompactStyle.Capsule, monitor, topBar);
        check("The open panel hangs from the screen or work-area edge unless lowered beyond the bridge, including over a top taskbar",
            CollapsedGeometry.PanelTop(notch, work, 200) == 0 && CollapsedGeometry.PanelTop(line, work, 200) == 0 && CollapsedGeometry.PanelTop(capsule, work, 200) == 0
            && CollapsedGeometry.PanelTop(lowered, work, 200) == 34
            && overTopBar.Surface.Y == 8 && CollapsedGeometry.Panel(overTopBar, topBar, 200) == new PanelPlacement(0, 0)
            && CollapsedHover.HasBridge(CompactStyle.Capsule, overTopBar.Surface, topBar.Y) && CollapsedHover.Zone(CompactStyle.Capsule, overTopBar.Surface, topBar.Y).Y == 0
            && !CollapsedHover.HasBridge(CompactStyle.Capsule, CollapsedGeometry.Resolve(new AppSettings { CapsuleTop = -20 }, CompactStyle.Capsule, monitor, topBar).Surface, topBar.Y)
            && topBarNear.Surface.Y == 53 && CollapsedGeometry.PanelTop(topBarNear, topBar, 200) == 48
            && topBarLowered.Surface.Y == 100 && CollapsedGeometry.PanelTop(topBarLowered, topBar, 200) == 94);

        var userWork = new DipRect(0, 0, 2560, 1392);
        var user = CollapsedGeometry.Resolve(new AppSettings { CapsuleTop = 384 }, CompactStyle.Capsule, new DipRect(0, 0, 2560, 1440), userWork);
        var fullHeight = new DipRect(0, 0, 1920, 1080);
        var bottomed = CollapsedGeometry.Resolve(new AppSettings { CapsuleTop = 4000 }, CompactStyle.Capsule, monitor, fullHeight);
        var bottomTaskbar = CollapsedGeometry.Resolve(new AppSettings { CapsuleTop = 4000 }, CompactStyle.Capsule, monitor, work);
        var aboveTaskbar = CollapsedGeometry.Resolve(new AppSettings { CapsuleTop = 1000 }, CompactStyle.Capsule, monitor, work);
        check("A floating panel shifts up by 6 DIPs, respects bottom limits and taskbar boundaries, and docks when too tall",
            CollapsedGeometry.Panel(user, userWork, 220, 1392) == new PanelPlacement(378, 6)
            && CollapsedGeometry.PanelTop(bottomed, fullHeight, 400) == 674 && CollapsedGeometry.PanelTop(bottomed, fullHeight, 400, 1080 - 12) == 662
            && CollapsedGeometry.PanelTop(bottomed, fullHeight, 2000, 1068) == 0 && CollapsedGeometry.PanelTop(bottomed, fullHeight, 400, double.NaN) == 674
            && CollapsedGeometry.Panel(bottomed, fullHeight, 1063, 1068) == new PanelPlacement(0, 0) && CollapsedGeometry.Panel(bottomed, fullHeight, 1055) == new PanelPlacement(19, 6)
            && CollapsedGeometry.Panel(bottomed, fullHeight, 220, fullHeight.Bottom) == new PanelPlacement(854, 6) && bottomed.Surface.Bottom == 1080
            && CollapsedGeometry.Panel(aboveTaskbar, work, 220, work.Bottom) == new PanelPlacement(806, 6) && aboveTaskbar.Surface.Bottom == 1032
            && CollapsedGeometry.Panel(bottomTaskbar, work, 220, work.Bottom) == new PanelPlacement(806, 6) && bottomTaskbar.Surface.Y == 1048);

        var narrowTall = CollapsedGeometry.Resolve(new AppSettings { NotchWidth = 180, NotchHeight = 64 }, CompactStyle.Notch, monitor, work);
        check("Content width is never negative and maximum widths span the monitor (notch) or work area (capsule)",
            Near(narrowTall.ContentWidth, 60)
            && CollapsedGeometry.Resolve(new AppSettings { NotchWidth = 180, NotchHeight = 64 }, CompactStyle.Notch, new DipRect(0, 0, 100, 600), new DipRect(0, 0, 100, 560)).ContentWidth == 0
            && CollapsedGeometry.Resolve(new AppSettings { NotchWidth = 1920 }, CompactStyle.Notch, monitor, work).Surface == new DipRect(0, 0, 1920, 32)
            && CollapsedGeometry.Resolve(new AppSettings { CapsuleWidth = 8000 }, CompactStyle.Capsule, monitor, leftBar) is { Surface: var wide } && Near(wide.X, leftBar.X) && Near(wide.Width, leftBar.Width));

        bool degenerate = true;
        foreach (var style in Enum.GetValues<CompactStyle>())
        {
            try
            {
                foreach (var (m, w) in new[] { (new DipRect(0, 0, 0, 0), new DipRect(0, 0, 0, 0)), (new DipRect(0, 0, double.NaN, -5), new DipRect(double.NaN, 0, 10, 10)),
                    (new DipRect(0, 0, 100, 20), new DipRect(500, 500, 10, 10)) })
                {
                    var shape = CollapsedGeometry.Resolve(defaults, style, m, w);
                    var r = shape.Surface;
                    double[] values = [r.X, r.Y, r.Width, r.Height, shape.Scale, shape.Inset, shape.ContentWidth];
                    degenerate &= values.All(double.IsFinite) && values.All(v => v >= 0);
                }
            }
            catch (Exception) { degenerate = false; }
        }
        check("Empty or invalid monitors give an empty shape instead of an error", degenerate);

        // Panel header alignment across pages (merged from PanelHeaderTests, regression e9b1ae13).
        var firstHeader = PanelHeader.ForPanel(200);
        var musicHeader = PanelHeader.Music(MusicMetrics.At(1));
        var sharedHeader = musicHeader.WithControlsOf(firstHeader);
        check("Changing pages keeps toolbar controls in place while preserving music bounds, and invalid measurements have zero height",
            sharedHeader.Height == firstHeader.Height && sharedHeader.SwitchTop == firstHeader.SwitchTop && sharedHeader.Side == firstHeader.Side
            && sharedHeader.SettingsHeight == firstHeader.SettingsHeight && sharedHeader.Row == musicHeader.Row && sharedHeader.ContentSide == musicHeader.ContentSide
            && PanelHeader.For(double.NaN, double.PositiveInfinity).Height == 0);

        // Page switcher narrowing and overflow (merged from PageSwitchFitTests, regression ac0df373).
        const int pages = 8, normal = 28, minimum = 24, padding = 4;
        double room = PageSwitchFit.Width(pages, minimum, padding);
        double fitted = PageSwitchFit.ButtonWidth(pages, room, normal, minimum, padding);
        double tighter = room - 1;
        double width = PageSwitchFit.ButtonWidth(pages, tighter, normal, minimum, padding);
        int slots = PageSwitchFit.Slots(pages, tighter, width, padding);
        check("Page buttons narrow to fit before showing fewer slots, which take the usual width, and empty switch has zero slots",
            fitted < normal && PageSwitchFit.Slots(pages, room, fitted, padding) == pages
            && width == normal && slots is > 0 and < pages && PageSwitchFit.Width(slots, width, padding) <= tighter
            && PageSwitchFit.Width(slots + 1, width, padding) > tighter
            && PageSwitchFit.Slots(0, 300, normal, padding) == 0 && PageSwitchFit.Slots(pages, 1, normal, padding) == 1);

        // At 150% layout rounding draws a 1 DIP gap as 2 pixels: the window measured with the snapped gap is as wide as the row
        // as drawn (8 buttons of 42 pixels and 7 gaps of 2), so the last button is not cut off.
        double gapAt150 = PageSwitchFit.Snap(1, 1.5), buttonAt150 = PageSwitchFit.Snap(normal, 1.5);
        check("Page switch gaps and buttons take whole device pixels",
            Math.Abs(PageSwitchFit.Width(pages, buttonAt150, 0, gapAt150) * 1.5 - (8 * 42 + 7 * 2)) < 1e-9
            && PageSwitchFit.Snap(1, 1.25) * 1.25 == 1 && PageSwitchFit.Snap(1, 1) == 1 && PageSwitchFit.Snap(27, 1.5, down: true) * 1.5 == 40
            && PageSwitchFit.Width(pages, normal, padding) == PageSwitchFit.Width(pages, normal, padding, 1));

        // The window of slots keeps the chosen page in the middle (left of the middle for an even count), stands against an end
        // rather than leave a slot empty, and moves no further than needed to show a page the keyboard moves to.
        int[] sixOfEight = Enumerable.Range(0, 8).Select(chosen => PageSwitchFit.Start(8, 6, chosen)).ToArray();
        int[] fiveOfEight = Enumerable.Range(0, 8).Select(chosen => PageSwitchFit.Start(8, 5, chosen)).ToArray();
        check("Page window centres the chosen page and stands against the ends",
            sixOfEight.SequenceEqual([0, 0, 0, 1, 2, 2, 2, 2]) && fiveOfEight.SequenceEqual([0, 0, 0, 1, 2, 3, 3, 3])
            && PageSwitchFit.Start(8, 8, 5) == 0 && PageSwitchFit.Start(3, 6, 2) == 0
            && PageSwitchFit.Reveal(2, 5, 0) == 0 && PageSwitchFit.Reveal(0, 5, 7) == 3 && PageSwitchFit.Reveal(1, 5, 3) == 1);

        var store = new SettingsStore(Path.Combine(root, "collapsed-legacy"), "1.0.4");
        Directory.CreateDirectory(store.DirectoryPath);
        File.WriteAllText(store.FilePath, """{"AppVersion":"1.0.4","Style":1,"Width":600}""");
        var old = store.Load();
        bool legacyDefaults = old.Style == CompactStyle.Capsule && old.NotchWidth == 238 && old.NotchHeight == 32 && old.NotchOffsetX == 0 && old.CapsuleWidth == 196
            && old.CapsuleHeight == 32 && old.CapsuleOffsetX == 0 && old.CapsuleTop == 5 && old.LineLength == 56 && old.LineThickness == 4
            && old.LineTop == 4 && old.LineOffsetX == 0;
        old.CapsuleWidth = 420; old.LineThickness = 5.5; old.NotchOffsetX = -120;
        store.Save(old);
        var again = store.Load();
        check("Collapsed sizes load legacy defaults and survive saving and loading",
            legacyDefaults && again.CapsuleWidth == 420 && again.LineThickness == 5.5 && again.NotchOffsetX == -120
            && File.ReadAllText(store.FilePath).Contains("\"CapsuleTop\": 5"));

        var iconNotch = CollapsedGeometry.Icon(defaults, CompactStyle.Notch, monitor, work);
        var iconCapsule = CollapsedGeometry.Icon(defaults, CompactStyle.Capsule, monitor, work);
        var iconLine = CollapsedGeometry.Icon(defaults, CompactStyle.Line, monitor, work);
        var movedIconNotch = CollapsedGeometry.Icon(moved, CompactStyle.Notch, monitor, work);
        var movedIconCapsule = CollapsedGeometry.Icon(moved, CompactStyle.Capsule, monitor, work);
        var movedIconLine = CollapsedGeometry.Icon(moved, CompactStyle.Line, monitor, work);
        var offsetNotch = new AppSettings { NotchOffsetX = 120 };
        var scaledNotch = CollapsedGeometry.Icon(new AppSettings { NotchHeight = 40 }, CompactStyle.Notch, monitor, work, panelScale: 1.5);
        var tallCapsule = CollapsedGeometry.Icon(new AppSettings { CapsuleHeight = 48 }, CompactStyle.Capsule, monitor, work);
        var iconLineWork = CollapsedGeometry.Icon(defaults, CompactStyle.Line, monitor, leftBar);
        var iconLineScreen = CollapsedGeometry.Icon(defaults, CompactStyle.Line, monitor, leftBar, lineOverTaskbar: true);
        var (placedOffset, placedTop) = CollapsedMove.CapsulePlace(200, 80, iconCapsule.Surface.Width, work);
        var placedSettings = new AppSettings { CapsuleOffsetX = placedOffset, CapsuleTop = placedTop };
        var placedIcon = CollapsedGeometry.Icon(placedSettings, CompactStyle.Capsule, monitor, work);
        var placedFull = CollapsedGeometry.Resolve(placedSettings, CompactStyle.Capsule, monitor, work);
        check("Single-icon geometry matches style defaults, preserves centers and offsets, scales, and respects taskbar docking",
            iconNotch.Surface == new DipRect(928, 0, 64, 32) && iconNotch.Shoulder == 16 && iconNotch.ContentWidth == 32 && iconNotch.BottomRadius == 12 && iconNotch.TopRadius == 0
            && iconCapsule.Surface == new DipRect(944, 5, 32, 32) && iconCapsule.Shoulder == 0 && iconCapsule.BottomRadius == 16 && iconCapsule.TopRadius == 16
            && iconLine.Surface == new DipRect(944, 4, 32, 32) && iconLine.Shoulder == 0 && iconLine.BottomRadius == 16 && iconLine.TopRadius == 16
            && Near(movedIconNotch.Surface.X, 1856) && Near(movedIconCapsule.Surface.X, 0) && Near(movedIconLine.Surface.X + 16, 1060)
            && Near(CollapsedGeometry.Icon(offsetNotch, CompactStyle.Notch, monitor, work).Surface.X + 32,
                CollapsedGeometry.Resolve(offsetNotch, CompactStyle.Notch, monitor, work).Surface.X + CollapsedGeometry.Resolve(offsetNotch, CompactStyle.Notch, monitor, work).Surface.Width / 2)
            && scaledNotch.Surface == new DipRect((1920 - 108) / 2.0, 0, 108, 60) && Near(scaledNotch.Shoulder, 24) && Near(scaledNotch.ContentWidth, 60)
            && tallCapsule.Surface.Width == 48 && tallCapsule.Surface.Height == 48 && tallCapsule.BottomRadius == 24 && tallCapsule.TopRadius == 24
            && Near(iconLineWork.Surface.Y, 44) && Near(iconLineWork.Surface.X, 60 + (1860 - 32) / 2.0)
            && Near(iconLineScreen.Surface.Y, 4) && Near(iconLineScreen.Surface.X, (1920 - 32) / 2.0)
            && Near(placedIcon.Surface.X, 200) && Near(placedIcon.Surface.Y, 80)
            && Near(placedIcon.Surface.X + placedIcon.Surface.Width / 2, placedFull.Surface.X + placedFull.Surface.Width / 2)
            && Near(placedIcon.Surface.Y, placedFull.Surface.Y));

        bool iconDegenerate = true;
        foreach (var style in Enum.GetValues<CompactStyle>())
        {
            try
            {
                foreach (var (m, w) in new[] { (new DipRect(0, 0, 0, 0), new DipRect(0, 0, 0, 0)), (new DipRect(0, 0, double.NaN, -5), new DipRect(double.NaN, 0, 10, 10)),
                    (new DipRect(0, 0, 100, 20), new DipRect(500, 500, 10, 10)) })
                {
                    var shape = CollapsedGeometry.Icon(defaults, style, m, w);
                    var r = shape.Surface;
                    double[] values = [r.X, r.Y, r.Width, r.Height, shape.Scale, shape.Inset, shape.ContentWidth];
                    iconDegenerate &= values.All(double.IsFinite) && values.All(v => v >= 0);
                }
            }
            catch (Exception) { iconDegenerate = false; }
        }
        check("Single-icon geometry handles empty or invalid monitors without throwing", iconDegenerate);
    }
}
