using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EdgeBar.Core;

public sealed record LyricWord(double Time, int Count, double Duration = 0);
public readonly record struct LyricSweep(double Sung, double Rate, double Rest);
public sealed record LyricLine(double Seconds, string Text, IReadOnlyList<LyricWord>? Words = null);
public sealed record LyricWindow(IReadOnlyList<string> Before, string Current, IReadOnlyList<string> After)
{
    public static LyricWindow Empty { get; } = new([], "", []);
    public static LyricWindow Only(string current) => new([], current, []);
}
public sealed partial record Lyrics(IReadOnlyList<LyricLine> Lines, bool Synced, string Source, bool Instrumental = false)
{
    public static Lyrics Empty { get; } = new([], true, "");
    public const double AppleLead = 0.2;
    public const double Gap = 5;
    public bool Offline { get; init; }
    public bool CanSynchronize(MediaTrack track) => Synced && track.HasTimeline;
    public (string Previous, string Current, string Next) At(MediaTrack track, DateTimeOffset now, LyricHold? hold = null)
    {
        if (!CanSynchronize(track)) return ("", "", "");
        return At(track.Position(now).TotalSeconds + (track.IsAppleMusic ? AppleLead : 0), hold);
    }
    public (string Previous, string Current, string Next) At(double seconds, LyricHold? hold = null)
    {
        if (Lines.Count == 0) return ("", Instrumental ? "♪" : "", "");
        if (!Synced) return ("", "", "");
        int index = FindIndex(seconds, hold);
        if (index < 0) return ("", "♪", Lines[0].Text);
        string text = string.IsNullOrWhiteSpace(Lines[index].Text) ? "♪" : Lines[index].Text;
        return (index > 0 ? Lines[index - 1].Text : "", text, index + 1 < Lines.Count ? Lines[index + 1].Text : "");
    }
    public (string Text, double In)? Following(MediaTrack track, DateTimeOffset now, LyricHold? hold = null)
    {
        if (!CanSynchronize(track)) return null;
        return Following(track.Position(now).TotalSeconds + (track.IsAppleMusic ? AppleLead : 0), hold);
    }
    public (string Text, double In)? Following(double seconds, LyricHold? hold = null)
    {
        if (Lines.Count == 0 || !Synced) return null;
        int next = FindIndex(seconds, hold) + 1;
        if (next >= Lines.Count) return null;
        return (string.IsNullOrWhiteSpace(Lines[next].Text) ? "♪" : Lines[next].Text, Math.Max(0, Lines[next].Seconds - seconds));
    }
    public LyricWindow Around(MediaTrack track, DateTimeOffset now, int before, int after, LyricHold? hold = null)
        => Around(track, track.Position(now), before, after, hold);
    public LyricWindow Around(MediaTrack track, TimeSpan position, int before, int after, LyricHold? hold = null)
    {
        if (!CanSynchronize(track)) return LyricWindow.Empty;
        return Around(position.TotalSeconds + (track.IsAppleMusic ? AppleLead : 0), before, after, hold);
    }
    public int IndexAt(MediaTrack track, double seconds)
    {
        if (!CanSynchronize(track)) return -1;
        double shift = track.IsAppleMusic ? AppleLead : 0;
        return FindIndex(seconds + shift, null);
    }
    public LyricWindow Around(double seconds, int before, int after, LyricHold? hold = null)
    {
        before = Math.Max(0, before); after = Math.Max(0, after);
        if (Lines.Count == 0) return LyricWindow.Only(Instrumental ? "♪" : "");
        if (!Synced) return LyricWindow.Empty;
        int index = FindIndex(seconds, hold);
        string[] Texts(int from, int count)
        {
            int take = Math.Min(count, Lines.Count - from);
            if (take <= 0) return [];
            var result = new string[take];
            for (int i = 0; i < take; i++) result[i] = Lines[from + i].Text;
            return result;
        }
        if (index < 0) return new([], "♪", Texts(0, after));
        string text = string.IsNullOrWhiteSpace(Lines[index].Text) ? "♪" : Lines[index].Text;
        int first = Math.Max(0, index - before);
        return new(Texts(first, index - first), text, Texts(index + 1, after));
    }
    internal int FindIndex(double seconds, LyricHold? hold)
    {
        int lo = 0, hi = Lines.Count - 1, index = -1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (Lines[mid].Seconds <= seconds) { index = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return hold is null ? index : hold.Index(this, index, seconds);
    }
    public (IReadOnlyList<LyricWord>? Words, LyricSweep Sweep) Karaoke(MediaTrack track, DateTimeOffset now, LyricHold? hold = null, bool simulate = false)
        => Karaoke(track, track.Position(now), hold, simulate);
    public (IReadOnlyList<LyricWord>? Words, LyricSweep Sweep) Karaoke(MediaTrack track, TimeSpan position, LyricHold? hold = null, bool simulate = false)
    {
        if (!CanSynchronize(track)) return (null, default);
        double seconds = position.TotalSeconds + (track.IsAppleMusic ? AppleLead : 0);
        var (words, sweep) = Karaoke(seconds, hold, simulate, track.Duration.TotalSeconds);
        return (words, track.State == MediaState.Playing ? sweep : sweep with { Rate = 0 });
    }
    private readonly Dictionary<int, IReadOnlyList<LyricWord>> _simulatedWords = new();
    private (IReadOnlyList<LyricWord>? Words, LyricSweep Sweep) SimulatedKaraoke(double seconds, double duration, LyricHold? hold)
    {
        int index = FindIndex(seconds, hold);
        if (index < 0 || Instrumental || string.IsNullOrWhiteSpace(Lines[index].Text)) return (null, default);
        var line = Lines[index];
        double end = index + 1 < Lines.Count ? Lines[index + 1].Seconds : duration > line.Seconds ? duration : line.Seconds + 4.8;
        double span = Math.Clamp(TrimmedLength(line.Text) * CharacterSeconds(), .75, Math.Max(.75, end - line.Seconds));
        double progress = Math.Clamp((seconds - line.Seconds) / span, 0, 1);
        if (!_simulatedWords.TryGetValue(index, out var words) || words[0].Time != line.Seconds || words[0].Count != line.Text.Length)
            _simulatedWords[index] = words = new[] { new LyricWord(line.Seconds, line.Text.Length) };
        return (words, new(line.Text.Length * progress, progress < 1 ? line.Text.Length / span : 0, line.Text.Length));
    }
    private (IReadOnlyList<LyricLine> Lines, double Seconds)? _characterSeconds;
    internal double CharacterSeconds()
    {
        if (_characterSeconds is { } known && ReferenceEquals(known.Lines, Lines)) return known.Seconds;
        var paces = new List<double>();
        for (int i = 0; i + 1 < Lines.Count; i++)
        {
            int length = TrimmedLength(Lines[i].Text);
            double gap = Lines[i + 1].Seconds - Lines[i].Seconds;
            if (length > 0 && gap > 0) paces.Add(gap / length);
        }
        paces.Sort();
        double seconds = paces.Count > 0 ? paces[(paces.Count - 1) / 2] : .35;
        _characterSeconds = (Lines, seconds);
        return seconds;
    }
    public (IReadOnlyList<LyricWord>? Words, LyricSweep Sweep) Karaoke(double seconds, LyricHold? hold = null, bool simulate = false, double duration = 0)
    {
        int index = FindIndex(seconds, hold);
        if (index < 0 || index >= Lines.Count) return (null, default);
        if (Lines[index].Words is { Count: > 0 } words) return (words, Swept(words, seconds));
        if (!simulate) return (null, default);
        return SimulatedKaraoke(seconds, duration > 0 ? duration : Lines[^1].Seconds + 4.8, hold);
    }
    private static LyricSweep Swept(IReadOnlyList<LyricWord> words, double seconds)
    {
        int sung = 0, index = 0;
        while (index < words.Count && words[index].Time <= seconds) sung += words[index++].Count;
        if (index == 0) return new(0, 0, 0);
        var word = words[index - 1];
        double end = word.Duration > 0 ? word.Time + word.Duration : index < words.Count ? words[index].Time : 0;
        if (end <= word.Time) return new(sung, 0, sung);
        double part = Math.Clamp((seconds - word.Time) / (end - word.Time), 0, 1);
        return part >= 1 ? new(sung, 0, sung) : new(sung - (1 - part) * word.Count, word.Count / (end - word.Time), sung);
    }
    public static Lyrics Parse(string? lrc, string? plain, double duration, string source, bool instrumental = false)
    {
        var result = new List<LyricLine>();
        double offset = 0;
        var offsetMatch = OffsetRegex().Match(lrc ?? "");
        if (offsetMatch.Success && double.TryParse(offsetMatch.Groups[1].Value, CultureInfo.InvariantCulture, out var ms)) offset = ms / 1000;
        foreach (var row in (lrc ?? "").Split('\n'))
        {
            if (ParseCredit(row, offset) is { } credit) { result.Add(credit); continue; }
            var stamps = StampRegex().Matches(row);
            if (stamps.Count == 0) continue;
            var words = WordTimedRows(row[(stamps[^1].Index + stamps[^1].Length)..], offset, out string text);
            foreach (Match stamp in stamps)
                result.Add(new(Math.Max(0, StampSeconds(stamp) + offset), text, words));
        }
        if (result.Count > 0)
            return InstrumentalNotice(result.Select(l => l.Text)) ? new([], true, source, true) : new(WithoutShortGaps([.. result.OrderBy(l => l.Seconds).Distinct()]), true, source, instrumental);
        var lines = (plain ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        if (lines.Length == 0) return new([], true, source, instrumental);
        if (InstrumentalNotice(lines)) return new([], true, source, true);
        return new(lines.Select(line => new LyricLine(0, line)).ToArray(), false, source, instrumental);
    }
    private static double StampSeconds(Match stamp)
    {
        double time = int.Parse(stamp.Groups[1].Value) * 60 + int.Parse(stamp.Groups[2].Value);
        if (stamp.Groups[3].Success) time += double.Parse("0." + stamp.Groups[3].Value, CultureInfo.InvariantCulture);
        return time;
    }
    private static LyricLine? ParseCredit(string row, double offset)
    {
        if (!row.TrimStart().StartsWith('{')) return null;
        try
        {
            using var json = JsonDocument.Parse(row);
            var root = json.RootElement;
            if (!root.TryGetProperty("t", out var time) || time.ValueKind != JsonValueKind.Number || !time.TryGetDouble(out double milliseconds) || !double.IsFinite(milliseconds)
                || !root.TryGetProperty("c", out var parts) || parts.ValueKind != JsonValueKind.Array) return null;
            var text = string.Concat(parts.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object)
                .Select(p => p.TryGetProperty("tx", out var tx) && tx.ValueKind == JsonValueKind.String ? tx.GetString() : "")).Trim();
            return text.Length == 0 ? null : new(Math.Max(0, milliseconds / 1000 + offset), text);
        }
        catch (JsonException) { return null; }
    }
    private static List<LyricLine> WithoutShortGaps(List<LyricLine> lines)
    {
        var kept = new List<LyricLine>(lines.Count);
        double? next = null;
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            bool blank = string.IsNullOrWhiteSpace(lines[i].Text);
            if (blank && next is { } start && start - lines[i].Seconds < Gap) continue;
            kept.Add(lines[i]);
            if (!blank) next = lines[i].Seconds;
        }
        kept.Reverse();
        return kept;
    }
    private static IReadOnlyList<LyricWord>? WordTimedRows(string seed, double offset, out string text)
    {
        var matches = WordTagRegex().Matches(seed);
        if (matches.Count == 0) { text = seed.Trim(); return null; }
        var words = new List<LyricWord>();
        var builder = new StringBuilder();
        int lead = matches[0].Index;
        builder.Append(seed, 0, lead);
        for (int i = 0; i < matches.Count; i++)
        {
            var match = matches[i];
            string fragment = seed[(match.Index + match.Length)..(i + 1 < matches.Count ? matches[i + 1].Index : seed.Length)];
            double time = Math.Max(0, StampSeconds(match) + offset);
            if (fragment.Length == 0)
            {
                if (words.Count > 0 && words[^1].Duration <= 0 && time > words[^1].Time)
                    words[^1] = words[^1] with { Duration = time - words[^1].Time };
                continue;
            }
            words.Add(new LyricWord(time, fragment.Length + lead));
            lead = 0;
            builder.Append(fragment);
        }
        text = builder.ToString().Trim();
        if (words.Count > 0 && text.Length < builder.Length)
        {
            int droppedLead = 0;
            while (droppedLead < builder.Length && char.IsWhiteSpace(builder[droppedLead])) droppedLead++;
            int droppedTrail = 0;
            while (droppedTrail < builder.Length - droppedLead && char.IsWhiteSpace(builder[^(1 + droppedTrail)])) droppedTrail++;
            if (droppedLead > 0) words[0] = words[0] with { Count = Math.Max(0, words[0].Count - droppedLead) };
            if (droppedTrail > 0) words[^1] = words[^1] with { Count = Math.Max(0, words[^1].Count - droppedTrail) };
        }
        return words.Count > 0 ? words : null;
    }
    private static readonly string[][] InstrumentalNotices = Loc.AllValues("lyrics.instrumental_notice")
        .Select(value => value.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .Where(parts => parts.Length > 0)
        .ToArray();
    private static bool InstrumentalNotice(IEnumerable<string> lines)
    {
        var texts = lines.Select(text => text.Trim()).Where(text => text.Length > 0).ToArray();
        static bool Notice(string text) => InstrumentalNotices.Any(parts => parts.All(part => text.Contains(part, StringComparison.Ordinal)));
        return texts.Any(Notice) && texts.All(text => Notice(text) || CreditRegex().IsMatch(text));
    }
    private static int TrimmedLength(string text)
    {
        int start = 0, end = text.Length;
        while (start < end && char.IsWhiteSpace(text[start])) start++;
        while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
        return end - start;
    }
    [GeneratedRegex(@"\[offset:([+-]?\d+)\]", RegexOptions.IgnoreCase)] private static partial Regex OffsetRegex();
    [GeneratedRegex(@"\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]")] private static partial Regex StampRegex();
    [GeneratedRegex(@"<(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?>")] private static partial Regex WordTagRegex();
    [GeneratedRegex(@"\A[^:：]{1,16}[:：]")] private static partial Regex CreditRegex();
}

public sealed class LyricHold
{
    public const double StepBack = 1.5;
    private Lyrics? _lyrics;
    private int _index = -1;

    public int Index(Lyrics lyrics, int index, double seconds)
    {
        if (ReferenceEquals(lyrics, _lyrics) && index < _index && _index < lyrics.Lines.Count && seconds > lyrics.Lines[_index].Seconds - StepBack)
            return _index;
        _lyrics = lyrics; _index = index;
        return index;
    }
}

public sealed partial class LyricsService : IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly Dictionary<string, Lyrics> _cache = new();
    private readonly LinkedList<string> _order = new();
    private readonly object _cacheGate = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _answered, _unanswered;
    public const int MaxResponseBytes = 2 * 1024 * 1024;
    private const int MaxRedirects = 2;
    public LyricsService(HttpClient? http = null, Func<IEnumerable<string>>? appleCacheRoots = null, string? appleLyricsFile = null)
    {
        _appleCacheRoots = appleCacheRoots ?? AppleCacheRoots;
        _appleLyricsFile = appleLyricsFile;
        _ownsHttp = http is null;
        _http = http ?? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(8) };
    }
    public async Task<Lyrics> FindAsync(MediaTrack track, bool enabled, CancellationToken token)
    {
        if (!enabled) return Lyrics.Empty;
        bool canSearch = !string.IsNullOrWhiteSpace(track.Title) && (!string.IsNullOrWhiteSpace(track.Artist) || track.Duration > TimeSpan.Zero);
        if (!canSearch) return Lyrics.Empty;
        await _gate.WaitAsync(token);
        try
        {
            _answered = _unanswered = 0;
            string cacheKey = $"{track.Source}\n{track.SongCacheKey}";
            bool hit;
            Lyrics? cached;
            lock (_cacheGate) hit = _cache.TryGetValue(cacheKey, out cached);
            if (hit && (!track.IsAppleMusic || cached!.Source == AppleSource))
            {
                lock (_cacheGate) { _order.Remove(cacheKey); _order.AddLast(cacheKey); }
                return cached!;
            }
            Func<CancellationToken, Task<Lyrics>>? own = track.IsAppleMusic ? stop => FindApple(track, stop) : null;
            bool shared = !(track.IsAppleMusic && hit);
            (var lyrics, bool expired) = await FindAll(track, own, shared, token);
            if (track.IsAppleMusic && hit && !Timed(lyrics)) lyrics = cached!;
            token.ThrowIfCancellationRequested();
            // answering at all, by failing or within the lookup's limit, is told as offline, which is looked up again.
            int answered = Volatile.Read(ref _answered);
            if (lyrics.Lines.Count > 0 || lyrics.Instrumental) Remember(cacheKey, lyrics);
            else if (answered == 0 && (expired || Volatile.Read(ref _unanswered) > 0)) return lyrics with { Offline = true };
            return lyrics;
        }
        finally { _gate.Release(); }
    }
    private static bool Timed(Lyrics lyrics) => lyrics.Instrumental || lyrics.Synced && lyrics.Lines.Count > 0;
    internal static readonly TimeSpan PreferredWait = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan LookupLimit = TimeSpan.FromSeconds(10);
    private async Task<(Lyrics Lyrics, bool Expired)> FindAll(MediaTrack track, Func<CancellationToken, Task<Lyrics>>? own, bool shared, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        async Task<Lyrics> Ask(Func<CancellationToken, Task<Lyrics>> find)
        {
            try { return await find(stop.Token); }
            catch (Exception) { return Lyrics.Empty; }
        }
        var asked = new List<Task<Lyrics>>();
        var preferred = own is null ? null : Ask(own);
        if (preferred is not null) asked.Add(preferred);
        if (shared) asked.Add(Ask(ct => FindLrclib(track, ct)));
        if (asked.Count == 0) return (Lyrics.Empty, false);
        Lyrics Untimed() => asked.Where(task => task.IsCompleted).Select(task => task.Result).FirstOrDefault(lyrics => lyrics.Lines.Count > 0) ?? Lyrics.Empty;
        var limit = Task.Delay(LookupLimit, stop.Token);
        Task? patience = null;
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int found = -1;
                bool earlierPending = false;
                for (int i = 0; i < asked.Count && found < 0; i++)
                {
                    if (!asked[i].IsCompleted) earlierPending = true;
                    else if (Timed(asked[i].Result)) found = i;
                }
                if (found >= 0 && (!earlierPending || patience?.IsCompleted == true || limit.IsCompleted)) return (asked[found].Result, false);
                var pending = asked.Where(task => !task.IsCompleted).ToList<Task>();
                if (pending.Count == 0) return (Untimed(), false);
                if (limit.IsCompleted) return (Untimed(), true);
                if (found >= 0) pending.Add(patience ??= Task.Delay(PreferredWait, stop.Token));
                pending.Add(limit);
                await Task.WhenAny(pending);
            }
        }
        finally { stop.Cancel(); }
    }
    private void Remember(string cacheKey, Lyrics lyrics)
    {
        lock (_cacheGate)
        {
            _cache[cacheKey] = lyrics; _order.Remove(cacheKey); _order.AddLast(cacheKey);
            while (_order.Count > 80) { _cache.Remove(_order.First!.Value); _order.RemoveFirst(); }
        }
    }
    public void TrimCache(int maxCount)
    {
        int cap = Math.Max(0, maxCount);
        lock (_cacheGate)
        {
            while (_order.Count > cap) { _cache.Remove(_order.First!.Value); _order.RemoveFirst(); }
            if (cap <= 16) _appleFileCache.Clear();
        }
    }
    public void Rest()
    {
        lock (_cacheGate)
        {
            _cache.Clear(); _order.Clear(); _appleFileCache.Clear();
            foreach (var watcher in _appleWatchers.Values) watcher.Dispose();
            _appleWatchers.Clear();
        }
    }
    private async Task<JsonElement?> Get(string url, CancellationToken token)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                var address = new Uri(url);
                for (int redirects = 0; ; redirects++)
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, address);
                    request.Headers.UserAgent.ParseAdd("EdgeBar/0.1.0");
                    using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                    Interlocked.Increment(ref _answered);
                    if ((int)response.StatusCode is >= 300 and < 400)
                    {
                        if (redirects >= MaxRedirects || response.Headers.Location is not { } location) return null;
                        var next = location.IsAbsoluteUri ? location : new Uri(address, location);
                        if (next.Scheme != Uri.UriSchemeHttps || !string.Equals(next.Host, address.Host, StringComparison.OrdinalIgnoreCase)) return null;
                        address = next;
                        continue;
                    }
                    if (response.StatusCode == HttpStatusCode.NotFound) return null;
                    response.EnsureSuccessStatusCode();
                    if (response.Content.Headers.ContentLength > MaxResponseBytes) return null;
                    await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                    var body = await ReadLimitedAsync(stream, timeout.Token);
                    if (body is null) return null;
                    using var json = JsonDocument.Parse(new MemoryStream(body, writable: false));
                    return json.RootElement.Clone();
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException || ex is OperationCanceledException && !token.IsCancellationRequested)
            {
                bool temporary = ex is JsonException or OperationCanceledException || ex is HttpRequestException http &&
                    (http.StatusCode is null or HttpStatusCode.RequestTimeout || (int)http.StatusCode >= 500);
                if (attempt != 0 && ex is OperationCanceledException or HttpRequestException { StatusCode: null }) Interlocked.Increment(ref _unanswered);
                if (attempt != 0 || !temporary) return null;
                await Task.Delay(200, token);
            }
        }
        return null;
    }
    private static async Task<byte[]?> ReadLimitedAsync(Stream stream, CancellationToken token)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(chunk, token)) > 0)
        {
            if (buffer.Length + read > MaxResponseBytes) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }
    private static string Str(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
    private static double Num(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) ? number : 0;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int LCMapStringEx(string locale, uint flags, string source, int sourceLength,
        StringBuilder destination, int destinationLength, IntPtr version, IntPtr reserved, IntPtr sortHandle);
    private const uint SimplifiedChinese = 0x02000000;
    private static string Simplify(string value)
    {
        if (value.Length == 0) return value;
        var result = new StringBuilder(value.Length + 1);
        return LCMapStringEx("zh-CN", SimplifiedChinese, value, -1, result, result.Capacity, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) > 0 ? result.ToString() : value;
    }

    private static string Normalize(string value) => NormalizeRegex().Replace(value, "").ToUpperInvariant();
    private static string MatchText(string value) => Normalize(Simplify(value));

    private readonly record struct Fit(int Title, int Artists, double Gap);
    [GeneratedRegex(@"[\s\p{P}\p{S}]")] private static partial Regex NormalizeRegex();
    private static string Alternation(string key) => string.Join("|", Loc.AllValues(key)
        .SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Select(word => Regex.Escape(word).Replace(@"\ ", @"\s*")));
    private static readonly Regex WordlessPattern = new(Alternation("lyrics.wordless_words"), RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static Regex WordlessRegex() => WordlessPattern;
    [GeneratedRegex(@"\s*(?:\([^()]*\)|（[^（）]*）|\[[^\[\]]*\]|【[^【】]*】)\s*$")] private static partial Regex TrailingNoteRegex();
    [GeneratedRegex(@"\s+(?:feat\.?|ft\.|featuring)\s.*$", RegexOptions.IgnoreCase)] private static partial Regex FeaturedNoteRegex();
    private static readonly Regex VersionNotePattern = new(@"\s[-–—]\s.*(?:" + Alternation("lyrics.version_words") + @")[^-–—]*$", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static Regex VersionNoteRegex() => VersionNotePattern;
    [GeneratedRegex(@"\s*(?:[/、,，&;；]|\s(?:feat\.?|ft\.|featuring)\s)\s*", RegexOptions.IgnoreCase)] private static partial Regex ArtistSplitRegex();
    private static string BareTitle(string title)
    {
        string text = title.Trim();
        while (true)
        {
            string next = VersionNoteRegex().Replace(FeaturedNoteRegex().Replace(TrailingNoteRegex().Replace(text, ""), ""), "").Trim();
            if (next == text || next.Length == 0) return text;
            text = next;
        }
    }
    private static string[] ArtistNames(string artist) => [.. ArtistSplitRegex().Split(artist)
        .Select(MatchText).Where(name => name.Length > 0).Distinct()];
    private static Fit? FitOf(MediaTrack track, string title, string artist, double seconds)
    {
        double gap = 0;
        if (track.Duration.TotalSeconds > 0 && (gap = Math.Abs(seconds - track.Duration.TotalSeconds)) > 2) return null;
        if (WordlessRegex().IsMatch(title) && !WordlessRegex().IsMatch(track.Title)) return null;
        string expected = MatchText(track.Title), found = MatchText(title);
        int titleFit = expected.Length > 0 && expected == found ? 0 : MatchText(BareTitle(track.Title)) is { Length: > 0 } bare && bare == MatchText(BareTitle(title)) ? 1 : -1;
        if (titleFit < 0) return null;
        var names = ArtistNames(track.Artist);
        if (names.Length == 0) return new(titleFit, 0, gap);
        var theirs = ArtistNames(artist);
        int shared = names.Count(name => theirs.Any(other => other.Contains(name, StringComparison.Ordinal) || name.Contains(other, StringComparison.Ordinal)));
        return shared == 0 ? null : new(titleFit, shared == names.Length ? 0 : 1, gap);
    }
    private static IEnumerable<T> Fitting<T>(MediaTrack track, IEnumerable<T> items, Func<T, (string Title, string Artist, double Seconds)> song) =>
        items.Select(item => (Item: item, Fit: song(item) is var (title, artist, seconds) ? FitOf(track, title, artist, seconds) : null))
            .Where(row => row.Fit is not null).OrderBy(row => row.Fit!.Value.Title).ThenBy(row => row.Fit!.Value.Artists).ThenBy(row => row.Fit!.Value.Gap)
            .Select(row => row.Item);
    private async Task<Lyrics> FindLrclib(MediaTrack track, CancellationToken token)
    {
        string query = $"track_name={Uri.EscapeDataString(track.Title)}&artist_name={Uri.EscapeDataString(track.Artist)}";
        Lyrics Parse(JsonElement value) => Lyrics.Parse(Str(value, "syncedLyrics"), Str(value, "plainLyrics"), track.Duration.TotalSeconds, "LRCLIB",
            value.TryGetProperty("instrumental", out var instrumental) && instrumental.ValueKind == JsonValueKind.True);
        if (track.Artist.Trim().Length > 0)
        {
            string duration = track.Duration.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
            var exact = await Get($"https://lrclib.net/api/get?{query}&album_name={Uri.EscapeDataString(track.Album)}&duration={duration}", token);
            if (exact is { ValueKind: JsonValueKind.Object } row && FitOf(track, Str(row, "trackName"), Str(row, "artistName"), Num(row, "duration")) is { Title: 0 })
            { var lyrics = Parse(row); if (lyrics.Lines.Count > 0 || lyrics.Instrumental) return lyrics; }
        }
        var search = await Get("https://lrclib.net/api/search?" + query, token);
        if (search is { ValueKind: JsonValueKind.Array } list)
            foreach (var item in Fitting(track, list.EnumerateArray().OrderByDescending(v => Str(v, "syncedLyrics").Length > 0), v => (Str(v, "trackName"), Str(v, "artistName"), Num(v, "duration"))))
            { var lyrics = Parse(item); if (lyrics.Lines.Count > 0 || lyrics.Instrumental) return lyrics; }
        return Lyrics.Empty;
    }
    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
        Rest();
    }
}
