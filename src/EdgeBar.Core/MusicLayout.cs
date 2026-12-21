namespace EdgeBar.Core;

public enum MusicLyricsLayout { Stacked, Columns }

public enum MusicLyricsAlign { Left, Center }

public enum MusicBackdrop { Glow, Cover, None }

public enum MusicCaptionOrder { TitleArtist, ArtistTitle }

public enum MusicLyricsState { Ready, Loading, None, Unavailable, Offline }

public sealed record MusicMetrics(double Toolbar, double Top, double Bottom, double Side, double Gap, double MinColumn,
    double Title, double TitleLine, double Artist, double ArtistLine, double Lyric, double LyricLine, double MiddleGap,
    double Time, double TimeLine, double SeekRow, double Bar, double BarHover, double SectionGap, double ControlsGap,
    double Play, double Skip, double Mode, double Equalizer)
{
    public static MusicMetrics At(double density)
    {
        double d = Math.Clamp(density, 0, 3);
        int i = Math.Min(2, (int)d);
        double Value(double compact, double standard, double spacious, double largest)
        {
            double[] values = [compact, standard, spacious, largest];
            return values[i] + (values[i + 1] - values[i]) * (d - i);
        }
        double Whole(double compact, double standard, double spacious, double largest) => Math.Round(Value(compact, standard, spacious, largest), MidpointRounding.AwayFromZero);
        double Half(double compact, double standard, double spacious, double largest) => Math.Round(Value(compact, standard, spacious, largest) * 2, MidpointRounding.AwayFromZero) / 2;
        double side = Whole(16, 20, 24, 28);
        return new(
            Toolbar: Whole(28, 36, 40, 40), Top: Whole(4, 8, 10, 12), Bottom: side, Side: side,
            Gap: Whole(18, 24, 30, 36), MinColumn: Whole(200, 220, 260, 300),
            Title: Half(15.5, 19, 25, 31), TitleLine: Whole(21, 25, 32, 40), Artist: Half(12, 13, 15.5, 19), ArtistLine: Whole(16, 18, 21, 26),
            Lyric: Half(12, 12.5, 14, 16.5), LyricLine: Whole(16, 19, 23, 28), MiddleGap: Whole(4, 8, 12, 16),
            Time: Half(10, 11, 11.5, 12.5), TimeLine: Whole(12, 15, 16, 18), SeekRow: Whole(12, 16, 18, 20), Bar: Half(3, 4, 4, 5), BarHover: Whole(6, 8, 8, 10),
            SectionGap: Whole(6, 10, 14, 18), ControlsGap: Whole(2, 6, 8, 10),
            Play: Whole(24, 30, 38, 44), Skip: Whole(18, 22, 28, 32), Mode: Whole(14, 17, 21, 24), Equalizer: Whole(12, 15, 19, 23));
    }
}

public sealed record MusicLayout(MusicMetrics Metrics, double Density, double BodyWidth, double BodyHeight, double Cover, double CoverY, double CoverRadius,
    double TextX, double TextWidth, bool MergeTitle, double HeaderHeight, double MiddleHeight, int LyricLines, bool ShowMessage,
    double ProgressY, double ProgressHeight, double TimesY, double ControlsY, double ControlGap, double TripletX, double TripletWidth,
    double ModeX, bool ShowFullControl, double FullControlRoom)
{
    public static string[] FullControlLabels => Loc.IsEnglish ? ["Enable full control", "Full control", "Enable…", "En…"]
        : Loc.IsTraditional ? ["啟用完整控制", "啟用完整…", "啟用…", "啟…"]
        : ["启用完整控制", "启用完整…", "启用…", "启…"];
    public const double FullControlGap = 8, FullControlChrome = 14, FullControlMinimum = 38;
    public static double DensityFor(double width, double height)
    {
        var (compact, standard, spacious) = (MusicSizes.For(PanelSize.Compact), MusicSizes.For(PanelSize.Standard), MusicSizes.For(PanelSize.Spacious));
        double byHeight = Math.Clamp(height <= standard.Height ? (height - compact.Height) / (standard.Height - compact.Height)
            : 1 + (height - standard.Height) / (spacious.Height - standard.Height), 0, 3);
        double byWidth = Math.Clamp(1 + 2 * (width - standard.Width) / (spacious.Width - standard.Width), 1, 3);
        return Math.Min(byHeight, byWidth);
    }
    public double UpperHeight { get; init; }
    public int LyricRoom { get; init; }
    public int ColumnLines { get; init; }
    public int LyricOthers { get; init; }
    public static int LinesBefore(int others) => Math.Max(0, others) / 2;
    public static MusicLayout Calculate(double width, double height, bool lyrics, bool timeline, bool message = false, bool fullControlEntry = false, bool transport = true,
        bool lyricsExpected = false)
    {
        height = Math.Floor(height);
        var layout = Measure(width, height, lyrics, timeline, message, fullControlEntry, transport, lyricsExpected);
        int room = RoomOf(layout), columns = ColumnLinesOf(layout), others = StackedOthersOf(layout);
        double settled = DensityFor(width, double.MaxValue);
        static bool Settled(MusicLayout l, double density) =>
            l.Density >= density && l.Cover >= Math.Max(40, l.BodyWidth - l.Metrics.Gap - l.Metrics.MinColumn);
        for (double taller = height + 1; !Settled(layout, settled) && taller <= height + 2000; taller++)
        {
            var next = Measure(width, taller, lyrics, timeline, message, fullControlEntry, transport, lyricsExpected);
            room = Math.Min(room, RoomOf(next)); columns = Math.Min(columns, ColumnLinesOf(next)); others = Math.Min(others, StackedOthersOf(next));
            if (Settled(next, settled)) break;
        }
        return layout with { LyricRoom = room, LyricLines = lyrics ? room : 0, ColumnLines = columns, LyricOthers = lyrics ? others : 0 };
    }
    private static int RoomOf(MusicLayout l) => Math.Max(0, (int)Math.Floor((l.MiddleHeight - l.Metrics.MiddleGap) / l.Metrics.LyricLine));
    private static int ColumnLinesOf(MusicLayout l) => 1 + OtherLines(l.Metrics, Math.Max(0, l.UpperHeight));
    private static int StackedOthersOf(MusicLayout l) => OtherLines(l.Metrics, Math.Max(0, l.MiddleHeight - l.Metrics.MiddleGap));
    private static MusicLayout Measure(double width, double height, bool lyrics, bool timeline, bool message, bool fullControlEntry, bool transport,
        bool lyricsExpected)
    {
        double density = DensityFor(width, height);
        var c = MusicMetrics.At(density);
        double bodyW = width - 2 * c.Side, bodyH = height - c.Toolbar - c.Top - c.Bottom;
        double controlsY = Math.Round(bodyH - c.Play * 7 / 8), inkTop = controlsY + c.Play / 8;
        double timesY = Math.Round(inkTop - c.ControlsGap - c.TimeLine);
        double progressY = Math.Round(timesY - c.BarHover / 2 - 2 - c.SeekRow / 2), barTop = progressY + (c.SeekRow - c.Bar) / 2;
        double upper = Math.Floor((timeline ? barTop : inkTop) - c.SectionGap);
        double cover = Math.Max(40, Math.Min(upper, bodyW - c.Gap - c.MinColumn));
        double coverY = Math.Floor((upper - cover) / 2), textX = cover + c.Gap, textW = bodyW - textX;
        double separate = c.TitleLine + c.ArtistLine;
        double Room(double header) => cover - header - c.MiddleGap;
        bool below = lyrics || lyricsExpected || message;
        bool merge = below ? Room(separate) < c.LyricLine : cover < separate;
        double headH = merge ? c.TitleLine : separate, room = Room(headH);
        int lines = !lyrics ? 0 : Math.Max(0, (int)Math.Floor(room / c.LyricLine));
        bool showMessage = message && room >= c.LyricLine;
        double gap = Math.Round(Math.Clamp(bodyW * .14, c.Play * 1.2, c.Play * 2.6));
        gap = Math.Max(4, Math.Min(gap, Math.Round((bodyW - 2 * c.Skip - c.Play - 4 * c.Mode) / 6)));
        double tripletW = c.Skip * 2 + c.Play + 2 * gap;
        double tripletX = Math.Floor((bodyW - tripletW) / 2 + .5), modeX = tripletX - gap - c.Mode;
        double fullControlRoom = !fullControlEntry ? 0 : transport ? bodyW - (tripletX + tripletW) - FullControlGap : bodyW;
        bool enable = fullControlRoom >= FullControlMinimum;
        if (!enable) fullControlRoom = 0;
        double radius = Math.Clamp(Math.Round(cover * .08), 5, 16);
        return new(c, density, bodyW, bodyH, cover, coverY, radius, textX, textW, merge, headH, cover - headH, lines, showMessage,
            timeline ? progressY : 0, timeline ? c.SeekRow : 0, timesY, controlsY, gap, tripletX, tripletW, modeX, enable, fullControlRoom) { UpperHeight = upper };
    }

    public const double CoverShare = .45, MinimumColumnCover = 24;
    public const double DefaultInfoShare = .36, MinInfoShare = .22, MaxInfoShare = .55;
    public static double ClampInfoShare(double share) => Math.Clamp(share, MinInfoShare, MaxInfoShare);
    public static (double Font, double Line, int WrapLines) CurrentLyricMetrics(MusicMetrics c, double height, bool lyrics)
    {
        double font = Math.Round(c.Lyric * 1.35 * 2, MidpointRounding.AwayFromZero) / 2;
        double line = Math.Round(c.LyricLine * 1.35, MidpointRounding.AwayFromZero);
        int wrap = !lyrics ? 1 : height >= line * 3 + c.LyricLine ? 3 : 2;
        return (font, line, wrap);
    }
    public static int OtherLines(MusicMetrics c, double height)
    {
        var (_, line, wrap) = CurrentLyricMetrics(c, height, lyrics: true);
        return Math.Max(0, (int)Math.Floor((height - line * wrap) / c.LyricLine));
    }
    public MusicColumns Columns(bool lyrics, bool cover = false, double? infoShare = null)
    {
        var c = Metrics;
        double height = Math.Max(0, UpperHeight), gap = c.Gap;
        double share = ClampInfoShare(infoShare ?? DefaultInfoShare);
        double info = lyrics ? Math.Round(Math.Clamp(BodyWidth * share, 120, Math.Max(120, BodyWidth * MaxInfoShare)), MidpointRounding.AwayFromZero) : BodyWidth;
        double lyricsX = lyrics ? info + 2 * gap + 1 : BodyWidth, lyricsW = Math.Max(0, BodyWidth - lyricsX);
        var (currentFont, currentLine, wrapLines) = CurrentLyricMetrics(c, height, lyrics);
        double currentSlot = currentLine * wrapLines;
        int others = !lyrics ? 0 : Math.Min(Math.Max(0, ColumnLines - 1), Math.Max(0, (int)Math.Floor((height - currentSlot) / c.LyricLine)));
        int before = LinesBefore(others), after = others - before;
        double bars = c.SectionGap + c.Equalizer;
        bool below = !cover && c.TitleLine + c.ArtistLine + bars <= height;
        bool album = c.TitleLine + 2 * c.ArtistLine + (below ? bars : 0) <= height;
        double above = 0, beside = 0;
        if (cover)
        {
            double widest = Math.Min(Cover, info);
            double Above(bool twoLines) => Math.Floor(Math.Min(widest, height - c.TitleLine - (twoLines ? 2 : 1) * c.ArtistLine - c.MiddleGap));
            double wanted = Math.Max(MinimumColumnCover, Math.Min(widest, Math.Round(height * CoverShare)));
            double side = Math.Floor(Math.Min(height, info * .42));
            if (Above(false) >= wanted) { album = Above(true) >= wanted; above = Above(album); }
            else if (side >= MinimumColumnCover && info >= side + c.MiddleGap + 40) beside = side;
            else if (Above(false) >= MinimumColumnCover) { album = false; above = Above(false); }
        }
        return new(height, info, gap, lyricsX, lyricsW, currentFont, currentLine, before, after, album, below, c.SectionGap)
        { Cover = above, SideCover = beside, WrapLines = lyrics ? wrapLines : 1 };
    }
}

public sealed record MusicColumns(double Height, double InfoWidth, double DividerGap, double LyricsX, double LyricsWidth,
    double CurrentLyric, double CurrentLine, int Before, int After, bool ShowAlbum, bool EqualizerBelow, double EqualizerGap)
{
    public int LyricLines => LyricsWidth > 0 ? Before + 1 + After : 0;
    public int WrapLines { get; init; } = 2;
    public double Cover { get; init; }
    public double SideCover { get; init; }
}

public static class MusicTitleFit
{
    public const double EqualizerGap = 16;
    public static double EqualizerWidth(double equalizerHeight, int bars)
    {
        double fiveBars = Math.Max(27, Math.Round(equalizerHeight * 1.7));
        return Math.Round(3 + (CompactMusicLayout.SafeBars(bars) - 1) * (fiveBars - 3) / 4);
    }
    public static double CenteredInset(double equalizerWidth) => Math.Max(0, equalizerWidth) + EqualizerGap;
    public static double CenteredRoom(double line, double equalizerWidth) => Math.Max(0, line - 2 * CenteredInset(equalizerWidth));
    public static string ReadAs(string title, string tail = "") => Loc.S("musiclayout.title") + title + tail;
    public static double Overflow(double textWidth, double room, double scale)
    {
        if (scale <= 0 || double.IsNaN(textWidth) || double.IsNaN(room)) return 0;
        return Math.Max(0, Math.Ceiling((textWidth - room) * scale - .01) / scale);
    }
}

public static class KaraokeColors
{
    public const double FadedShare = .35;
    public static ThemeColor Faded(ThemeColor ink, bool highContrast, ThemeColor tertiary) =>
        highContrast ? tertiary : new((byte)(255 * FadedShare), ink.R, ink.G, ink.B);
}

public enum MusicPlaybackMode { List, Track, Shuffle, Order }

public static class MusicPlaybackModes
{
    public static MusicPlaybackMode Current(MediaTrack track) => track.Shuffle ? MusicPlaybackMode.Shuffle : FromRepeat(track.Repeat);
    private static MusicPlaybackMode FromRepeat(MediaRepeat repeat) => repeat switch
    { MediaRepeat.List => MusicPlaybackMode.List, MediaRepeat.Track => MusicPlaybackMode.Track, _ => MusicPlaybackMode.Order };
    public static IReadOnlyList<MusicPlaybackMode> Supported(MediaTrack track)
    {
        if (!track.CanRepeat && !track.CanShuffle) return [];
        return Enum.GetValues<MusicPlaybackMode>().Where(mode => mode == MusicPlaybackMode.Shuffle ? track.CanShuffle
            : track.CanRepeat && (!track.Shuffle || track.CanShuffle) || track.CanShuffle && mode == FromRepeat(track.Repeat)).ToArray();
    }
    public static MusicPlaybackMode Next(MediaTrack track)
    {
        var modes = Supported(track).ToList();
        return modes.Count == 0 ? Current(track) : modes[(modes.IndexOf(Current(track)) + 1) % modes.Count];
    }
    public static string Label(MusicPlaybackMode mode) => mode switch
    { MusicPlaybackMode.List => Loc.S("musiclayout.repeat_all"), MusicPlaybackMode.Track => Loc.S("musiclayout.repeat_one"), MusicPlaybackMode.Shuffle => Loc.S("musiclayout.shuffle"), _ => Loc.S("musiclayout.in_order") };
}

public static class MusicBackdropRules
{
    public static MusicBackdrop ActiveMode(bool preview, bool highContrast, bool expanded, bool isMusicPage, CompactStyle style, MusicBackdrop pageBackdrop, MusicBackdrop compactBackdrop)
        => preview || highContrast ? MusicBackdrop.None
            : expanded ? (isMusicPage ? pageBackdrop : MusicBackdrop.None)
            : style == CompactStyle.Line ? MusicBackdrop.None : compactBackdrop;

    public static double TargetOpacity(MusicBackdrop mode, int surfaceTransparency)
        => mode == MusicBackdrop.None ? 0 : Math.Clamp(1 - surfaceTransparency / 100d, 0, 1);
}