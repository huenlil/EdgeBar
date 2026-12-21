using System.IO;
using EdgeBar;
using EdgeBar.Native;

// Run with "music-launchers". No player installation, running process or registry changes are needed.
internal static class MusicLauncherChecks
{
    public static int Run()
    {
        foreach (var kind in Enum.GetValues<MusicPlayerKind>())
            if (MusicLauncher.Art(kind) is not { IsFrozen: true } art || MusicLauncher.Art(kind) != art)
                throw new InvalidOperationException($"Missing or uncached launcher icon for {kind}.");
        if (MusicLauncher.FullName(MusicPlayerKind.AppleMusic) != "Apple Music")
            throw new InvalidOperationException("The Apple Music tile should identify its player.");
        Console.WriteLine("PASS: every launcher has a cached icon and Apple Music has its own name");
        return 0;
    }
}
