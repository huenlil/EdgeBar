using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

internal enum MusicPlayerKind { AppleMusic }

internal sealed record MusicPlayerTarget(MusicPlayerKind Kind, string? Executable, string? AppUserModelId)
{
    public bool IsStoreApp => AppUserModelId is not null;
}

internal readonly record struct MusicLaunchResult(bool Ok, string? Error);

internal static class MusicLauncher
{
    private static readonly int PlayerCount = Enum.GetValues<MusicPlayerKind>().Length;
    private static readonly object Gate = new();
    private static IReadOnlyList<MusicPlayerTarget>? _players;
    private static long _playersAt = long.MinValue / 2;
    private static Task<IReadOnlyList<MusicPlayerTarget>>? _loading;
    private const long CacheFor = 300_000;

    public static Task<IReadOnlyList<MusicPlayerTarget>> DetectAsync()
    {
        lock (Gate)
        {
            if (_players is not null && Environment.TickCount64 - _playersAt < CacheFor) return Task.FromResult(_players);
            if (_loading is not null) return _loading;
            var done = new TaskCompletionSource<IReadOnlyList<MusicPlayerTarget>>(TaskCreationOptions.RunContinuationsAsynchronously);
            _loading = done.Task;
            _ = LoadAsync(done);
            return done.Task;
        }
    }

    private static async Task LoadAsync(TaskCompletionSource<IReadOnlyList<MusicPlayerTarget>> done)
    {
        try
        {
            var players = await Task.Run(DetectAsyncCore).ConfigureAwait(false);
            lock (Gate) { _players = players; _playersAt = Environment.TickCount64; _loading = null; }
            done.TrySetResult(players);
        }
        catch (Exception ex)
        {
            lock (Gate) _loading = null;
            done.TrySetException(ex);
        }
    }

    private static async Task<IReadOnlyList<MusicPlayerTarget>> DetectAsyncCore()
    {
        var players = new List<MusicPlayerTarget>(PlayerCount);
        string? apple = null;
        try { apple = await AppleMusicInstall.FindAppUserModelIdAsync().ConfigureAwait(false); } catch { }
        if (apple is not null)
            players.Add(new(MusicPlayerKind.AppleMusic, null, apple));
        return players;
    }

    public static string FullName(MusicPlayerKind kind) => kind switch
    {
        MusicPlayerKind.AppleMusic => "Apple Music",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static ImageSource? Art(MusicPlayerKind kind)
    {
        int index = (int)kind;
        lock (ArtGate)
        {
            if (ArtLoaded[index]) return ArtCache[index];
            ArtLoaded[index] = true;
            string name = kind.ToString().ToLowerInvariant();
            try
            {
                using var stream = typeof(MusicLauncher).Assembly.GetManifestResourceStream("EdgeBar.MusicPlayers." + name + ".png");
                if (stream is null) return null;
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = ArtPixels;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return ArtCache[index] = image;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or ArgumentException)
            {
                return null;
            }
        }
    }

    private static readonly object ArtGate = new();
    private static readonly ImageSource?[] ArtCache = new ImageSource?[PlayerCount];
    private const int ArtPixels = 88;
    private static readonly bool[] ArtLoaded = new bool[PlayerCount];

    public static Task<MusicLaunchResult> LaunchAsync(MusicPlayerTarget player) => Task.Run(() =>
    {
        try
        {
            if (player.AppUserModelId is { Length: > 0 } aumid)
            {
                var shell = new ProcessStartInfo(@"shell:AppsFolder\" + aumid) { UseShellExecute = true };
                using var started = Process.Start(shell);
                return new(true, null);
            }
            if (player.Executable is not { Length: > 0 } path || !File.Exists(path))
                return new(false, Loc.S("musiclauncher.the_player_s_program_could_not"));
            var info = new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) };
            using var process = Process.Start(info);
            return process is null ? new MusicLaunchResult(false, Loc.S("musiclauncher.windows_did_not_start_the_program")) : new(true, null);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException or IOException
            or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new MusicLaunchResult(false, ex.Message);
        }
    });
}
