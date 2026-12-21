using System.Net;
using System.Text.Json;
using EdgeBar.Core;

// Which provider song a track takes (LyricsService.FitOf).
internal static class LyricMatchTests
{
    public static async Task Run(Action<string, bool> check)
    {
        await Matching(check);
    }

    private static object Row(string title, string artist, double duration, string lyric) => new { trackName = title, artistName = artist, duration, syncedLyrics = lyric };

    private static async Task<(Lyrics Lyrics, List<Uri> Requested)> Searched(MediaTrack track, params object[] rows)
    {
        using var handler = new Handler(uri => uri.Host == "lrclib.net" && uri.AbsolutePath == "/api/search"
            ? new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(rows)) }
            : uri.Host == "lrclib.net" ? new(HttpStatusCode.NotFound) : new(HttpStatusCode.OK) { Content = new StringContent("{}") });
        using var http = new HttpClient(handler); using var service = new LyricsService(http);
        return (await service.FindAsync(track, true, default), handler.Requested);
    }

    private static async Task Matching(Action<string, bool> check)
    {
        var track = new MediaTrack { Source = "Spotify", Title = "Song", Artist = "Artist", End = TimeSpan.FromSeconds(200) };
        string Current(Lyrics lyrics) => lyrics.At(1.5).Current;

        var original = await Searched(track, Row("Song (Live)", "Artist", 200, "[00:01]live"), Row("Song", "Artist", 201, "[00:01]original"));
        var version = await Searched(track with { Title = "Song - Remastered 2011 (feat. Guest)" }, Row("Song (Live)", "Artist", 200, "[00:01]live"));
        check("Title matching prefers exact title, allows trailing version notes, and rejects distinct titles or name dashes",
            Current(original.Lyrics) == "original" && Current(version.Lyrics) == "live"
            && (await Searched(track, Row("Song Two", "Artist", 200, "[00:01]x"))).Lyrics.Lines.Count == 0
            && (await Searched(track with { Title = "Back - Home" }, Row("Back", "Artist", 200, "[00:01]x"))).Lyrics.Lines.Count == 0);

        check("Accompaniment tracks match only when requested, and >2s duration differences are rejected",
            (await Searched(track, Row("Song (伴奏)", "Artist", 200, "[00:01]x"), Row("Song (Instrumental)", "Artist", 200, "[00:01]x"))).Lyrics.Lines.Count == 0
            && Current((await Searched(track with { Title = "Song (伴奏)" }, Row("Song (伴奏)", "Artist", 200, "[00:01]accompaniment"))).Lyrics) == "accompaniment"
            && (await Searched(track, Row("Song", "Artist", 203, "[00:01]x"))).Lyrics.Lines.Count == 0);

        var chinese = new MediaTrack { Source = "Spotify", Title = "晴天", Artist = "周杰伦", End = TimeSpan.FromSeconds(269) };
        var duet = track with { Artist = "Artist / Guest" };
        var shared = await Searched(duet, Row("Song", "Artist", 200, "[00:01]lead"), Row("Song", "Guest & Artist", 200, "[00:01]both"));
        check("Artist matching handles Traditional/Simplified, duet overlap preference, and short/long artist forms",
            Current((await Searched(chinese, Row("晴天", "周杰倫", 270, "[00:01]故事的小黄花"))).Lyrics) == "故事的小黄花"
            && Current(shared.Lyrics) == "both"
            && Current((await Searched(duet, Row("Song", "Artist", 200, "[00:01]lead"))).Lyrics) == "lead"
            && (await Searched(duet, Row("Song", "Someone", 200, "[00:01]x"))).Lyrics.Lines.Count == 0
            && Current((await Searched(track with { Artist = "G.E.M. 邓紫棋" }, Row("Song", "邓紫棋", 200, "[00:01]gem"))).Lyrics) == "gem");

        var anonymous = track with { Artist = "" };
        var found = await Searched(anonymous, Row("Song", "Whoever", 200, "[00:01]anonymous"));
        var unknown = await Searched(anonymous with { End = TimeSpan.Zero }, Row("Song", "Whoever", 200, "[00:01]x"));
        check("Artistless tracks search by title and duration only, and skip lookup when both artist and duration are missing",
            Current(found.Lyrics) == "anonymous" && found.Requested.All(uri => uri.AbsolutePath != "/api/get")
            && found.Requested.Any(uri => uri.AbsolutePath == "/api/search")
            && unknown.Lyrics.Lines.Count == 0 && unknown.Requested.Count == 0);
    }

    private sealed class Handler(Func<Uri, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public readonly List<Uri> Requested = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requested) Requested.Add(request.RequestUri!);
            return Task.FromResult(reply(request.RequestUri!));
        }
    }
}
