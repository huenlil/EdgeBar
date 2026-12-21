using EdgeBar.Core;

static class AudioAppTrackerTests
{
    public static void Run(Action<string, bool> check)
    {
        // CleanDisplayName priority and filtering
        check("clean display ignores indirect resource strings",
            AudioAppNames.CleanDisplayName("@%SystemRoot%\\System32\\AudioSrv.Dll,-202", "Google Chrome", "Chrome", "chrome") == "Google Chrome");
        check("clean display prefers valid session display name",
            AudioAppNames.CleanDisplayName("Discord Voice", "Discord", "Discord", "Discord") == "Discord Voice");
        check("clean display skips raw exe and generic boilerplate",
            AudioAppNames.CleanDisplayName("game.exe", "BootstrapPackagedGame", "Elden Ring", "eldenring") == "Elden Ring");
        check("clean display falls back to stripped process name",
            AudioAppNames.CleanDisplayName(null, "", "   ", "foobar2000.exe") == "foobar2000");

        // NormalizeKey & compact label
        check("normalize key prefers lowercased image path",
            AudioAppNames.NormalizeKey(@" C:\Program Files\Discord\Discord.exe ", "Discord") == @"c:\program files\discord\discord.exe");
        check("normalize key falls back to process name",
            AudioAppNames.NormalizeKey("", "Chrome") == "chrome");

        // Multi-session grouping by app key
        var tracker = new AudioAppTracker();
        var merged = tracker.Update(
        [
            new AudioAppSample("c:\\chrome.exe", "Google Chrome", "C:\\chrome.exe", 0.001f, 0.8f, false, true),
            new AudioAppSample("c:\\chrome.exe", "Google Chrome", "C:\\chrome.exe", 0.25f, 0.5f, false, true),
            new AudioAppSample("c:\\discord.exe", "Discord", "C:\\discord.exe", 0.0f, 1.0f, false, true),
        ], 1000);
        check("groups multi-session app into single entry", merged.Count == 2);
        check("sounding app sorted before non-sounding", merged[0].Key == "c:\\chrome.exe" && merged[0].Sounding);
        check("grouped peak uses max session peak", Math.Abs(merged[0].Peak - 0.25f) < 0.0001f);

        // Hold window keeps Sounding = true for 2500ms, drops afterwards
        var held = tracker.Update(
        [
            new AudioAppSample("c:\\chrome.exe", "Google Chrome", "C:\\chrome.exe", 0.0f, 0.8f, false, true),
            new AudioAppSample("c:\\discord.exe", "Discord", "C:\\discord.exe", 0.0f, 1.0f, false, true),
        ], 3000);
        check("hold keeps sounding active within 2500ms", held[0].Key == "c:\\chrome.exe" && held[0].Sounding);

        var expired = tracker.Update(
        [
            new AudioAppSample("c:\\chrome.exe", "Google Chrome", "C:\\chrome.exe", 0.0f, 0.8f, false, true),
            new AudioAppSample("c:\\discord.exe", "Discord", "C:\\discord.exe", 0.0f, 1.0f, false, true),
        ], 3600);
        check("hold expires after 2500ms and alphabetical sort applies",
            !expired[0].Sounding && !expired[1].Sounding && expired[0].Name == "Discord" && expired[1].Name == "Google Chrome");

        // Muted app is never sounding or primary, yet stays listed while active
        var mutedState = tracker.Update(
        [
            new AudioAppSample("c:\\game.exe", "Game", "C:\\game.exe", 0.8f, 0.9f, true, true),
            new AudioAppSample("c:\\discord.exe", "Discord", "C:\\discord.exe", 0.1f, 1.0f, false, true),
        ], 4000);
        var primary = AudioAppTracker.SelectPrimary(mutedState, null, out int extra);
        check("muted app excluded from sounding and primary",
            mutedState.Any(a => a.Key == "c:\\game.exe" && !a.Sounding && a.Muted)
            && primary?.Key == "c:\\discord.exe"
            && extra == 0);

        // SelectPrimary hysteresis & multi-app compact label
        var dual = tracker.Update(
        [
            new AudioAppSample("c:\\game.exe", "Game", "C:\\game.exe", 0.20f, 0.9f, false, true),
            new AudioAppSample("c:\\discord.exe", "Discord", "C:\\discord.exe", 0.35f, 1.0f, false, true),
        ], 4500);
        var p1 = AudioAppTracker.SelectPrimary(dual, null, out int extra1);
        check("loudest app chosen as primary with extra count",
            p1?.Key == "c:\\discord.exe" && extra1 == 1 && AudioAppNames.FormatCompactLabel(p1!, extra1) == "Discord +1");

        // When game momentarily becomes slightly louder while discord still clearly outputs audio, hysteresis holds discord
        var swapped = tracker.Update(
        [
            new AudioAppSample("c:\\game.exe", "Game", "C:\\game.exe", 0.45f, 0.9f, false, true),
            new AudioAppSample("c:\\discord.exe", "Discord", "C:\\discord.exe", 0.05f, 1.0f, false, true),
        ], 4800);
        var p2 = AudioAppTracker.SelectPrimary(swapped, p1!.Key, out int extra2);
        check("hysteresis holds previous active sounding primary", p2?.Key == "c:\\discord.exe" && extra2 == 1);

        // Reset clears hold history
        tracker.Reset();
        var afterReset = tracker.Update(
        [
            new AudioAppSample("c:\\chrome.exe", "Google Chrome", "C:\\chrome.exe", 0.0f, 0.8f, false, true),
        ], 4900);
        check("reset clears prior sounding timestamps", afterReset.Count == 1 && !afterReset[0].Sounding);
    }
}
