namespace EdgeBar.Core;

public enum MediaState { Stopped, Paused, Playing, Unknown }
public enum MediaRepeat { None, Track, List }
public enum MediaCommand { PlayPause, Previous, Next, Shuffle, Repeat }
public sealed record MediaTrack
{
    public string Id { get; init; } = "";
    public string Source { get; init; } = "";
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    public bool IsAppleMusic => Source == "Apple Music";
    public MediaState State { get; init; }
    public bool PositionKnown { get; init; } = true;
    public bool TimelinePending { get; init; }
    public bool HasTimeline => PositionKnown && Duration > TimeSpan.Zero;
    public bool CanToggle { get; init; }
    public bool CanPrevious { get; init; }
    public bool CanNext { get; init; }
    public bool CanSeek { get; init; }
    public bool CanShuffle { get; init; }
    public bool CanRepeat { get; init; }
    public bool Shuffle { get; init; }
    public MediaRepeat Repeat { get; init; }
    public bool SeparateModes { get; init; }
    public TimeSpan Start { get; init; }
    public TimeSpan End { get; init; }
    public TimeSpan MinSeek { get; init; }
    public TimeSpan MaxSeek { get; init; }
    public TimeSpan ReportedPosition { get; init; }
    public DateTimeOffset PositionAt { get; init; } = DateTimeOffset.UtcNow;
    public double Rate { get; init; } = 1;
    public bool Advancing => State == MediaState.Playing && Rate != 0;
    public TimeSpan Duration => End > Start ? End - Start : TimeSpan.Zero;
    public string SongKey => $"{Title}\n{Artist}\n{Album}\n{Math.Round(Duration.TotalSeconds)}";
    public string SongCacheKey => SongKey;
    public string Caption => CaptionFor(MusicCaptionOrder.TitleArtist);
    public string CaptionFor(MusicCaptionOrder order)
    {
        if (string.IsNullOrWhiteSpace(Artist)) return Title;
        return order == MusicCaptionOrder.ArtistTitle ? $"{Artist} · {Title}" : $"{Title} · {Artist}";
    }
    public TimeSpan Position(DateTimeOffset now)
    {
        if (!HasTimeline) return TimeSpan.Zero;
        double elapsed = State == MediaState.Playing ? Math.Max(0, (now - PositionAt).TotalSeconds) * (double.IsFinite(Rate) ? Rate : 1) : 0;
        return TimeSpan.FromSeconds(Math.Clamp((ReportedPosition - Start).TotalSeconds + elapsed, 0, Duration.TotalSeconds));
    }
    public long SeekTicks(double fraction)
    {
        var target = Start + TimeSpan.FromSeconds(Duration.TotalSeconds * Math.Clamp(fraction, 0, 1));
        var min = MinSeek > Start ? MinSeek : Start;
        var max = MaxSeek > min && MaxSeek <= End ? MaxSeek : End;
        return Math.Clamp(target.Ticks, min.Ticks, Math.Max(min.Ticks, max.Ticks));
    }
}

public sealed record CompactMusicLayout(double MiddleWidth, double RingSize, double RingGap, int VisibleRings, double RingWidth, double TextWidth, bool ScrollRings)
{
    public const double MinimumText = 18;
    public double Scale { get; init; } = 1;
    public double ContentWidth { get; init; }
    public double RowHeight { get; init; } = 24;
    public double CoverWidth { get; init; }
    public double CoverSize { get; init; } = 20;
    public double CoverRadius { get; init; } = 4;
    public double EqualizerWidth { get; init; }
    public double EqualizerSize { get; init; } = 18;
    public double EqualizerHeight { get; init; } = 14;
    public double EqualizerBar { get; init; } = 3;
    public double MonitorWidth { get; init; }
    public bool MonitorAlone { get; init; }
    public double ClockWidth { get; init; }
    public double ClockFace { get; init; }
    public bool ClockAlone { get; init; }
    public double Between { get; init; }
    public double RingThickness { get; init; } = 2;
    public double RingScale { get; init; } = 1;
    public double RingEdge { get; init; } = 3;
    public double TextEdge { get; init; } = 6;
    public double TextFont { get; init; } = 11.5;
    public double TextHeight { get; init; } = 22;
    public bool TextScrolls { get; init; }

    public static double Whole(double value) => Math.Round(value, MidpointRounding.AwayFromZero);
    public const int DefaultBars = 4, MinimumBars = 3, MaximumBars = 20;
    public static int SafeBars(int bars) => Math.Clamp(bars, MinimumBars, MaximumBars);
    public static double BarsWidth(int bars, double scale) => Math.Max(1, Whole((3 + (SafeBars(bars) - 1) * 5) * SafeScale(scale)));
    public static double Half(double value) => Math.Round(value * 2, MidpointRounding.AwayFromZero) / 2;
    public static double SafeScale(double scale) => double.IsFinite(scale) && scale > 0 ? Math.Clamp(scale, .25, 8) : 1;
    private static double Safe(double width) => double.IsFinite(width) && width > 0 ? width : 0;
    public static string RingLetter(string? name)
    {
        foreach (var r in (name ?? "").EnumerateRunes()) if (System.Text.Rune.IsLetterOrDigit(r)) return System.Text.Rune.ToUpperInvariant(r).ToString();
        return "";
    }
    public static string RingLetterFor(bool enabled, string? name) => enabled ? RingLetter(name) : "";
    // descent) takes the nearest size of the cell's parity, never more than limit pixels (the ring's inner diameter less one), and
    public static (int Left, int Top, int Width, int Height) RingLetterBox(double inkWidth, double inkHeight, int twiceCenter, double centroidX, double centroidY, double limit)
    {
        int Size(double ink, int twice)
        {
            int parity = Math.Abs(twice) & 1, most = Math.Max(parity == 0 ? 2 : 1, (int)Math.Floor(double.IsFinite(limit) ? limit : twice / 2.0));
            if ((most & 1) != parity) most--;
            if (!double.IsFinite(ink) || ink <= 0) return Math.Max(1, parity == 0 ? 2 : 1);
            int near = (int)Math.Round(ink);
            if ((near & 1) != parity) near = Math.Abs(ink - (near - 1)) <= Math.Abs(ink - (near + 1)) ? near - 1 : near + 1;
            return Math.Clamp(near, parity == 0 ? 2 : 1, Math.Max(most, parity == 0 ? 2 : 1));
        }
        int width = Size(inkWidth, twiceCenter), height = Size(inkHeight, twiceCenter);
        static double Fraction(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : .5;
        int Move(int size, double fraction) => -(int)Math.Round((Fraction(fraction) - .5) * size / 2, MidpointRounding.ToEven);
        return ((twiceCenter - width) / 2 + Move(width, centroidX), (twiceCenter - height) / 2 + Move(height, centroidY), width, height);
    }
    public static double Gap(double scale) => Whole(8 * SafeScale(scale));

    public static double RequiredWidth(double scale, bool media, bool text, double clockFace, double ring = 0, double reading = 0, bool? equalizer = null, int bars = DefaultBars, bool cover = true)
    {
        double s = SafeScale(scale), gap = Gap(s), width = 0;
        int parts = 0;
        void Add(double part) { if (part <= 0) return; width += part; parts++; }
        if (media && cover) Add(Math.Max(1, Whole(20 * s)));
        if (equalizer ?? media) Add(BarsWidth(bars, s));
        if (media && text) Add(Whole(MinimumText * s));
        Add(Safe(ring)); Add(Safe(reading)); Add(Safe(clockFace));
        return parts == 0 ? 0 : Math.Ceiling(width + (parts - 1) * gap - 1e-9);
    }

    public const double TextSlot = 160;

    // the surface to a sliver. The room itself has no longest: only the screen ends it (FollowWidth's limit), and text longer
    public const double FollowSlotMin = 48;
    public static double MeasuredTextSlot(double textWidth)
        => double.IsFinite(textWidth) && textWidth > 0 ? Math.Ceiling(textWidth - 1e-9) + 1 : 0;

    public static double FollowSlot(double textWidth, double scale)
        => Math.Max(MeasuredTextSlot(textWidth), Whole(FollowSlotMin * SafeScale(scale)));
    // text's room (NaturalWidth with FollowSlot); steady, the width with the fixed slot (TextSlot); limit, the content width of
    // would pass the limit stops there, unless the content needs more with the fixed slot, whose width it then keeps; a
    // non-finite limit leaves the natural width.
    public static double FollowWidth(double natural, double steady, double limit)
    {
        if (!double.IsFinite(limit) || natural <= limit) return natural;
        return Math.Max(Math.Max(0, limit), Math.Min(steady, natural));
    }

    public static double NaturalWidth(double scale, bool media, int rings, bool text, double clockFace, double monitorFace, double dpi = 0, bool? equalizer = null, int bars = DefaultBars, bool cover = true, double ring = QuotaRing.Nested, double textSlot = 0, double ringsWidth = 0)
        => dpi > 0 ? DevicePixels.Up(Natural(scale, media, rings, text, clockFace, monitorFace, equalizer ?? media, bars, cover, ring, textSlot, ringsWidth), dpi) : Natural(scale, media, rings, text, clockFace, monitorFace, equalizer ?? media, bars, cover, ring, textSlot, ringsWidth);

    private static double Natural(double scale, bool media, int rings, bool text, double clockFace, double monitorFace, bool equalizer, int count, bool cover, double ring, double textSlot, double ringsWidth = 0)
    {
        double s = SafeScale(scale), face = Safe(clockFace), monitor = Safe(monitorFace), bars = BarsWidth(count, s);
        rings = Math.Max(0, rings);
        media &= cover;
        double width = media ? Whole(20 * s) + Whole(8 * s) : 0;
        width += RingsAndText(s, rings, text, RingSizeFor(ring, s), textSlot, ringsWidth);
        bool alone = monitor > 0 && !media && !equalizer && rings == 0 && !text && face == 0;
        width += monitor == 0 ? 0 : alone ? monitor : monitor + Whole(8 * s);
        width += !equalizer ? 0 : media || rings > 0 || text || monitor > 0 ? bars + Whole(8 * s) : bars;
        width += face == 0 ? 0 : !media && !equalizer && rings == 0 && !text && monitor == 0 ? face : face + Whole(8 * s);
        return width;
    }

    public static double RingSizeFor(double scale) => RingSizeFor(QuotaRing.Nested, scale);
    public static double RingSizeFor(double ring, double scale)
    {
        double diameter = double.IsFinite(ring) && ring > 0 ? ring : QuotaRing.Nested;
        return diameter == QuotaRing.Nested ? Math.Max(QuotaRing.NestedMinimum, Whole(16 * SafeScale(scale)))
            : Math.Max(1, Whole(diameter * SafeScale(scale)));
    }

    private static double RingsAndText(double s, int rings, bool text, double size, double textSlot = 0, double ringsWidth = 0)
    {
        double desired = double.IsFinite(textSlot) && textSlot > 0 ? Whole(textSlot) : Whole(TextSlot * s);
        if (rings == 0) return text ? desired : 0;
        double gap = Gap(s);
        if (double.IsFinite(ringsWidth) && ringsWidth > 0)
            return text ? ringsWidth + gap + desired : ringsWidth;
        double ringSpan = rings * size + (rings - 1) * gap;
        return text ? Math.Max(Math.Ceiling(ringSpan / .4), ringSpan + gap + desired) : ringSpan;
    }

    public static CompactMusicLayout Calculate(double contentWidth, bool media, int rings, bool text)
        => Calculate(contentWidth, 1, media, rings, text, 0);

    public static CompactMusicLayout Calculate(double contentWidth, double scale, bool media, int rings, bool text, double clockFace, double monitorFace = 0, bool? equalizer = null, int barCount = DefaultBars, bool showCover = true, double ring = QuotaRing.Nested)
    {
        double s = SafeScale(scale), width = Safe(contentWidth), face = Safe(clockFace), monitorWanted = Safe(monitorFace);
        rings = Math.Max(0, rings);
        bool bars = equalizer ?? media;
        media &= showCover;
        double cover = Math.Max(1, Whole(20 * s)), coverGap = Whole(8 * s);
        double eqW = BarsWidth(barCount, s), eqH = Math.Max(1, Whole(14 * s)), eqGap = Whole(8 * s), bar = Math.Max(1, Whole(3 * s));
        bool clockAlone = face > 0 && !media && !text && !bars && rings == 0 && monitorWanted == 0;
        bool barsGap = media || rings > 0 || text || monitorWanted > 0;
        double coverRegion = media ? cover + coverGap : 0, eqRegion = !bars ? 0 : barsGap ? eqGap + eqW : eqW;
        double clockRegion = face == 0 ? 0 : clockAlone ? face : face + Whole(8 * s);
        double deficit = Math.Max(0, coverRegion + eqRegion + clockRegion - width);
        double Take(double region) { double cut = Math.Min(region, deficit); deficit -= cut; return region - cut; }
        eqRegion = Take(eqRegion); coverRegion = Take(coverRegion); clockRegion = Take(clockRegion);
        double middle = Math.Max(0, width - coverRegion - eqRegion - clockRegion);
        bool monitorAlone = monitorWanted > 0 && !media && !bars && rings == 0 && !text && face == 0;
        double monitorNeed = monitorWanted + Whole(8 * s), size = RingSizeFor(ring, s);
        double monitorRegion = monitorWanted == 0 ? 0 : monitorAlone ? Math.Min(monitorWanted, middle)
            : Math.Min(Math.Min(monitorNeed, Math.Max(middle - RingsAndText(s, rings, text, size), middle / 2)),
                Math.Max(0, middle - (rings > 0 ? size : 0) - (text ? Whole(MinimumText * s) : 0)));
        middle = Math.Max(0, middle - monitorRegion);

        double gap = Whole(8 * s);
        double between = Whole(8 * s), desired = Whole(56 * s), minimum = Whole(MinimumText * s);
        static double Span(int count, double size, double gap) => count == 0 ? 0 : count * size + (count - 1) * gap;
        double all = Span(rings, size, gap);
        double ringWidth, textWidth, used = 0;
        if (!text) { ringWidth = Math.Min(middle, all); textWidth = 0; }
        else if (rings == 0) { ringWidth = 0; textWidth = middle; }
        else
        {
            textWidth = Math.Min(middle, minimum);
            used = Math.Min(middle - textWidth, between);
            double rest = middle - textWidth - used;
            ringWidth = Math.Min(all, Math.Max(Math.Min(rest, size), Math.Min(middle * .4, rest - (desired - minimum))));
            textWidth = middle - used - ringWidth;
        }
        textWidth = Math.Max(0, textWidth); ringWidth = Math.Max(0, ringWidth);
        int visible = Math.Clamp((int)Math.Floor((ringWidth + gap) / (size + gap) + 1e-9), 0, rings);
        double ringScale = ring == QuotaRing.Nested || !double.IsFinite(ring) || ring <= 0 ? size / QuotaRing.Nested : s;
        return new(middle, size, gap, visible, ringWidth, textWidth, rings > 0 && ringWidth >= size && ringWidth < all - 1e-9)
        {
            Scale = s, ContentWidth = width, RowHeight = Math.Max(size, Math.Max(1, Whole(24 * s))),
            CoverWidth = coverRegion, CoverSize = cover, CoverRadius = Whole(4 * s),
            EqualizerWidth = eqRegion, EqualizerSize = eqW, EqualizerHeight = eqH, EqualizerBar = bar,
            ClockWidth = clockRegion, ClockFace = face, ClockAlone = clockAlone,
            MonitorWidth = monitorRegion, MonitorAlone = monitorAlone,
            Between = used, RingScale = ringScale,
            RingThickness = Math.Max(.5, Half(2 * ringScale)), RingEdge = Whole(3 * s), TextEdge = Whole(6 * s),
            TextFont = Math.Max(1, Half(11.5 * s)), TextHeight = Math.Max(1, Whole(22 * s)), TextScrolls = text && textWidth >= minimum
        };
    }
}

public static class MusicSizes
{
    public static (double Width, double Height) For(PanelSize size) => size switch
    { PanelSize.Compact => (440, 140), PanelSize.Spacious => (760, 300), _ => (440, 200) };
}
