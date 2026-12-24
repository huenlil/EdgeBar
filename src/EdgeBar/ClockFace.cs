using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using EdgeBar.Core;

namespace EdgeBar;

internal readonly record struct ClockDate(ClockDatePosition Position, ClockDateFormat Format, ClockWeekday Weekday, ClockWeekdayFormat WeekdayFormat = ClockWeekdayFormat.Default)
{
    public static ClockDate? Of(AppSettings settings) => settings.ClockDate ? new(settings.ClockDatePosition, settings.ClockDateFormat, settings.ClockWeekday, settings.ClockWeekdayFormat) : null;
}

internal sealed class ClockFace : FrameworkElement
{
    public const double FaceHeight = 24;
    public static readonly Color White = Color.FromRgb(0xF5, 0xF5, 0xF7);
    private static readonly FontFamily Orbitron = Bundled("Orbitron"), InstrumentSerif = Bundled("Instrument Serif"), Unbounded = Bundled("Unbounded"), BebasNeue = Bundled("Bebas Neue"), Fredoka = Bundled("Fredoka");
    private static FontFamily Bundled(string name) => Fonts.Bundled(name);
    private static Typeface Plain => Fonts.Face(UiFontRole.Panel);
    private static Typeface Bold => Fonts.Face(UiFontRole.Panel, FontWeights.SemiBold);
    private static Typeface Face(FontFamily family, FontWeight? weight = null, bool italic = false)
        => new(family, italic ? FontStyles.Italic : FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal);

    private const double DateOpacity = .62, BesideRatio = .76, BesideGap = 6, TwoLineTime = 10, TwoLineDate = 6.6, TwoLineGap = 3.5;

    private readonly ClockStyle _style;
    private readonly bool _h24, _seconds;
    private readonly Color[] _colors;
    private readonly ClockDate? _date;
    private DateTime _time;
    private double? _reserved;
    private int _reservedFont = -1;
    private double _reservedDevice;
    private readonly double _scale;
    private readonly bool _plain;
    private double _paintStart, _paintWidth = 1;

    public ClockFace(ClockStyle style, bool h24, bool seconds, Color[] colors, DateTime time, double scale = 1, PanelLook? look = null, ClockDate? date = null)
    {
        var Look = look ?? PanelTheme.Main;
        _style = style; _h24 = h24; _seconds = seconds; _colors = colors.Length > 0 ? colors : [ThemeWhite(Look)]; _time = time; _date = date;
        _scale = CompactMusicLayout.SafeScale(scale);
        Height = FaceHeight * _scale; IsHitTestVisible = false;
        _plain = Look.HighContrast;
        if (!ClockColors.Glows(style, _plain)) return;
        var glow = _colors[_colors.Length / 2];
        bool dark = Look.Current.IsDark;
        if (style == ClockStyle.Neon) Effect = new DropShadowEffect { Color = glow, ShadowDepth = 0, BlurRadius = (dark ? 9 : 4) * _scale, Opacity = dark ? .85 : .3 };
        else if (style == ClockStyle.Segment) Effect = new DropShadowEffect { Color = glow, ShadowDepth = 0, BlurRadius = (dark ? 5 : 3) * _scale, Opacity = dark ? .6 : .2 };
    }

    public static string Title(ClockStyle style) => style switch
    {
        ClockStyle.Digits => Loc.S("clockface.stacked_digits"), ClockStyle.Dots => Loc.S("clockface.dot_matrix"),
        ClockStyle.Segment => Loc.S("clockface.seven_segment"), ClockStyle.Neon => Loc.S("clockface.neon"), ClockStyle.Serif => Loc.S("clockface.serif"),
        ClockStyle.Wide => Loc.S("clockface.wide"), ClockStyle.Condensed => Loc.S("clockface.condensed"), ClockStyle.Pixel => Loc.S("clockface.pixel"),
        ClockStyle.Rounded => Loc.S("clockface.rounded"), _ => Loc.S("clockface.simple")
    };
    public static Color[] Palette(AppSettings settings, Color? cover, PanelLook? look = null)
    {
        var Look = look ?? PanelTheme.Main;
        return (ClockColors.Shown(settings.ClockColor, Look.HighContrast) switch
        {
            ClockColor.Gradient => settings.ClockGradient.Select(Parse).ToArray(),
            ClockColor.Custom => [Parse(settings.ClockCustomColor)],
            ClockColor.Cover => [cover ?? ThemeWhite(Look)],
            var preset => [Preset(preset, Look)]
        }).Select(color => Look.Readable(color, PanelThemes.TextContrast)).ToArray();
    }
    private static Color ThemeWhite(PanelLook look) => look.ColorOf("clock");
    public static Color Preset(ClockColor color, PanelLook? look = null) => PanelTheme.ToColor((look ?? PanelTheme.Main).Current.ClockPreset(color));
    public static Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);
    public static Brush Fill(IReadOnlyList<Color> colors, bool diagonal = true)
    {
        if (colors.Count == 1) return new SolidColorBrush(colors[0]);
        var stops = new GradientStopCollection(colors.Select((color, i) => new GradientStop(color, (double)i / (colors.Count - 1))));
        return new LinearGradientBrush(stops, new Point(0, 0), diagonal ? new Point(1, 1) : new Point(1, 0));
    }

    public DateTime Time
    {
        get => _time;
        set { if (value == _time) return; _time = value; InvalidateVisual(); }
    }
    public double ReservedWidth => _scale == 1 ? UnitReserved : Math.Ceiling(UnitReserved * _scale - .001);
    private double UnitReserved
    {
        get
        {
            if (_reserved is null || _reservedFont != Fonts.Version || _reservedDevice != Device)
            {
                _reservedFont = Fonts.Version; _reservedDevice = Device;
                var key = (_style, _h24, _seconds, _date, Loc.Language, Fonts.Version, Device);
                if (!Reserved.TryGetValue(key, out var width)) { if (Reserved.Count > 256) Reserved.Clear(); Reserved[key] = width = MeasureReserved(); }
                _reserved = width;
            }
            return _reserved.Value;
        }
    }
    private static readonly Dictionary<(ClockStyle, bool, bool, ClockDate?, string, int, double), double> Reserved = [];
    private double Mid => CompactLine.Middle(FaceHeight * _scale, PixelsPerDip) / _scale;

    private double MeasureReserved()
    {
        double middle = Mid;
        var widest = new[] { 10, 22 }.Select(hour => new DateTime(2025, 12, 22, hour, 0, 0)).MaxBy(time => TimeLine(null, time, 0, Brushes.White, 1, middle));
        if (_date is not { } date) return Layout(null, widest, 0, Brushes.White);
        bool months = Loc.IsEnglish && date.Format is ClockDateFormat.MonthDayWords or ClockDateFormat.YearWords;
        int[] shown = months ? [.. Enumerable.Range(1, 12)] : [12];
        var text = shown.SelectMany(month => Enumerable.Range(22, 7).Select(day => DateText(new DateTime(2025, month, day), date)))
            .Distinct().MaxBy(text => DateLine(null, text, 0, Brushes.White, 10, middle))!;
        return Layout(null, widest, 0, Brushes.White, text);
    }

    private string DateText(DateTime day, ClockDate date)
    {
        if (Loc.IsEnglish || date.Format == ClockDateFormat.WorkWeek || date.Weekday == ClockWeekday.Hidden || date.WeekdayFormat == ClockWeekdayFormat.WorkWeek || !ChineseFonts.ContainsKey(_style))
            return ClockDates.Text(day, date.Format, date.Weekday, Loc.IsEnglish, date.WeekdayFormat);
        string text = ClockDates.Text(day, date.Format, ClockWeekday.Hidden, false), name = day.ToString("ddd", CultureInfo.InvariantCulture).ToUpperInvariant();
        return date.Weekday == ClockWeekday.Before ? name + " " + text : text + " " + name;
    }

    protected override Size MeasureOverride(Size availableSize) => new(ReservedWidth, FaceHeight * _scale);

    protected override void OnRender(DrawingContext dc)
    {
        double width = Layout(null, _time, 0, Brushes.White), scale = PixelsPerDip;
        double x = Math.Round((ReservedWidth - width * _scale) / 2 * scale) / scale / _scale;
        _paintStart = x; _paintWidth = Math.Max(1, width);
        Brush paint = Fill(_colors);
        if (paint is LinearGradientBrush gradient) { gradient.MappingMode = BrushMappingMode.Absolute; gradient.StartPoint = new Point(x, 0); gradient.EndPoint = new Point(x + width, 0); }
        paint.Freeze();
        if (_scale != 1) dc.PushTransform(new ScaleTransform(_scale, _scale));
        Layout(dc, _time, x, paint);
        if (_scale != 1) dc.Pop();
    }

    private double Device => _scale * PixelsPerDip;

    public double? Dpi { get; init; }
    private double PixelsPerDip => VisualTreeHelper.GetParent(this) is null && Dpi is { } dpi ? dpi : VisualTreeHelper.GetDpi(this).PixelsPerDip;
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) { base.OnDpiChanged(oldDpi, newDpi); InvalidateMeasure(); InvalidateVisual(); }

    private double Layout(DrawingContext? dc, DateTime time, double x, Brush paint, string? dateText = null)
    {
        double middle = Mid;
        if (_date is not { } date) return TimeLine(dc, time, x, paint, 1, middle);
        string text = dateText ?? DateText(time, date);
        var position = _style != ClockStyle.Digits ? date.Position : date.Position switch
        {
            ClockDatePosition.Above => ClockDatePosition.Left, ClockDatePosition.Below => ClockDatePosition.Right, var beside => beside
        };
        double device = Device, full = TimeInk(device);
        if (position is ClockDatePosition.Left or ClockDatePosition.Right)
        {
            double ink = _style switch
            {
                ClockStyle.Pixel => 7 * Math.Max(1, Math.Floor(full / 7 * device * BesideRatio)) / device,
                ClockStyle.Digits => full,
                _ => full * BesideRatio
            };
            double dateMiddle = middle;
            double timeWidth = TimeLine(null, time, 0, paint, 1, middle), dateWidth = DateLine(null, text, 0, paint, ink, dateMiddle);
            if (position == ClockDatePosition.Left)
            {
                DateLine(dc, text, x, paint, ink, dateMiddle);
                TimeLine(dc, time, x + dateWidth + BesideGap, paint, 1, middle);
            }
            else
            {
                TimeLine(dc, time, x, paint, 1, middle);
                DateLine(dc, text, x + timeWidth + BesideGap, paint, ink, dateMiddle);
            }
            return timeWidth + BesideGap + dateWidth;
        }
        double k, timeInk, dateInk, gap;
        if (_style == ClockStyle.Pixel)
        {
            var (blocks, dateBlocks, gapPixels) = PixelLines(device);
            k = blocks / device / 2; timeInk = 7 * blocks / device; dateInk = 7 * dateBlocks / device; gap = gapPixels / device;
        }
        else
        {
            k = Math.Min(1, TwoLineTime / full); timeInk = full * k; dateInk = _style switch { ClockStyle.Dots => 7.5, ClockStyle.Segment => 7.2, _ => TwoLineDate }; gap = TwoLineGap;
        }
        double top = middle - (timeInk + gap + dateInk) / 2;
        bool above = position == ClockDatePosition.Above;
        double timeMiddle = above ? top + dateInk + gap + timeInk / 2 : top + timeInk / 2;
        double dateMiddle2 = above ? top + dateInk / 2 : top + timeInk + gap + dateInk / 2;
        double timeWide = TimeLine(null, time, 0, paint, k, timeMiddle), dateWide = DateLine(null, text, 0, paint, dateInk, dateMiddle2);
        double timeReal = _style is ClockStyle.Dots or ClockStyle.Pixel or ClockStyle.Segment ? timeInk : DigitsInk(MainRun("0", k)).Height, dateReal = _dateExtent > 0 ? _dateExtent : dateInk;
        double upper = Math.Min(timeMiddle - timeReal / 2, dateMiddle2 - dateReal / 2), lower = Math.Max(timeMiddle + timeReal / 2, dateMiddle2 + dateReal / 2);
        double shift = middle - (upper + lower) / 2;
        timeMiddle += shift; dateMiddle2 += shift;
        double width = Math.Max(timeWide, dateWide);
        TimeLine(dc, time, x + (width - timeWide) / 2, paint, k, timeMiddle);
        DateLine(dc, text, x + (width - dateWide) / 2, paint, dateInk, dateMiddle2);
        return width;
    }

    private static (int Time, int Date, int Gap) PixelLines(double device)
    {
        double room = FaceHeight * device;
        int gap = (int)Math.Max(2, Math.Round(2.5 * device, MidpointRounding.AwayFromZero));
        for (int time = (int)Math.Round(PixelStairs.Step(2, device) * device); time > 1; time--)
            for (int date = Math.Max(1, (int)Math.Round(time * .62)); date >= 1; date--)
                if (7 * (time + date) + gap <= room) return (time, date, gap);
        return (1, 1, gap);
    }

    private double TimeInk(double device) => _style switch
    {
        ClockStyle.Dots => 6 * 2 + 1.7,
        ClockStyle.Segment => SegmentHeight,
        ClockStyle.Pixel => 7 * PixelStairs.Step(2, device),
        ClockStyle.Digits => Ink(new Run("0", Bold, 11)).Height,
        _ => Ink(MainRun("0", 1)).Height
    };

    private double TimeLine(DrawingContext? dc, DateTime time, double x, Brush paint, double k, double middle)
    {
        string hour = _h24 ? time.ToString("HH", CultureInfo.InvariantCulture) : (time.Hour % 12 == 0 ? 12 : time.Hour % 12).ToString(CultureInfo.InvariantCulture);
        string minute = time.ToString("mm", CultureInfo.InvariantCulture), secs = time.ToString("ss", CultureInfo.InvariantCulture);
        string clock = hour + ":" + minute + (_seconds ? ":" + secs : "");
        string? period = _h24 ? null : time.Hour < 12 ? "AM" : "PM";
        switch (_style)
        {
            case ClockStyle.Dots: return Note(dc, clock, null, 12 * k, middle, x, Dots(dc, clock, x, 2 * k, middle), ink: (6 * 2 + 1.7) * k);
            case ClockStyle.Pixel: return Note(dc, clock, null, 12 * k, middle, x, Blocks(dc, clock, x, PixelStairs.Step(2 * k, Device), middle), ink: 7 * PixelStairs.Step(2 * k, Device));
            case ClockStyle.Segment: return Note(dc, clock, null, 12 * k, middle, x, Segments(dc, clock, x, k, middle), ink: SegmentHeight * k);
            case ClockStyle.Digits:
            {
                var hours = new Run(hour.PadLeft(2, '0'), Bold, 11 * k, -.02);
                var minutes = hours with { Text = minute, Opacity = .55 };
                double width = Math.Max(RunWidth(hours), RunWidth(minutes));
                Draw(dc, x + (width - RunWidth(hours)) / 2, Baseline(hours, middle - 5.75 * k), paint, hours);
                Draw(dc, x + (width - RunWidth(minutes)) / 2, Baseline(minutes, middle + 5.75 * k), paint, minutes);
                Note(dc, hours.Text, hours.Face, hours.Size, middle - 5.75 * k, x, width);
                Note(dc, minutes.Text, minutes.Face, minutes.Size, middle + 5.75 * k, x, width);
                if (!_seconds) return width;
                var seconds = new Run(secs, Bold, 8.5 * k, Opacity: .55);
                double after = x + width + 2.5 * k;
                return Note(dc, secs, seconds.Face, seconds.Size, middle, after, Draw(dc, after, Baseline(seconds, middle), paint, seconds) - after) + after - x;
            }
            default:
            {
                var main = MainRun(clock, k);
                Run? label = period is null ? null : _style switch
                {
                    ClockStyle.Neon => new Run(period, Face(Orbitron, FontWeights.SemiBold), 8 * k, .04, Cells: false),
                    ClockStyle.Rounded => new Run(period, Face(Fredoka, FontWeights.SemiBold), 8.5 * k, .03, Opacity: .8, Cells: false),
                    ClockStyle.Minimal => new Run(period, Plain, 10 * k, Opacity: .62, Cells: false),
                    _ => new Run(period, Plain, 10 * k, Opacity: .7, Cells: false)
                };
                double start = x;
                x = Draw(dc, x, Baseline(main, middle), paint, main);
                Note(dc, clock, main.Face, main.Size, middle, start, x - start);
                if (label is { } after)
                {
                    double at = x + 3 * k;
                    x = Draw(dc, at, ClockBaseline(after, InkKind.Letters, middle), paint, after);
                    Note(dc, after.Text, after.Face, after.Size, middle, at, x - at, InkKind.Letters);
                }
                return x - start;
            }
        }
    }
    private Run MainRun(string clock, double k) => _style switch
    {
        ClockStyle.Neon => new Run(clock, Face(Orbitron, FontWeights.SemiBold), 11.5 * k, .06),
        ClockStyle.Serif => new Run(clock, Face(InstrumentSerif, italic: true), 19 * k, .01),
        ClockStyle.Wide => new Run(clock, Face(Unbounded, FontWeights.SemiBold), 11.5 * k, .01),
        ClockStyle.Condensed => new Run(clock, Face(BebasNeue), 19 * k, .05),
        ClockStyle.Rounded => new Run(clock, Face(Fredoka, FontWeights.SemiBold), 11.5 * k, .02),
        _ => new Run(clock, Bold, 12.5 * k)
    };

    private double DateLine(DrawingContext? dc, string text, double x, Brush paint, double ink, double middle)
    {
        bool dim = dc is not null && !_plain;
        Brush letters = paint;
        if (dim) { letters = paint.Clone(); letters.Opacity = DateOpacity; letters.Freeze(); }
        bool drawn = _style is ClockStyle.Dots or ClockStyle.Pixel or ClockStyle.Segment;
        var (face, spacing) = DateFace();
        _dateExtent = 0;
        double start = x, pad = drawn ? ink * .15 : 0, space = ink * .5, other = drawn ? .8 : face.Equals(Plain) ? 1 : .88;
        int i = 0;
        while (i < text.Length)
        {
            if (text[i] == ' ') { x += space; i++; continue; }
            bool word = drawn && char.IsAsciiLetter(text[i]);
            bool glyphs = drawn && Drawable(text[i]), own = !drawn && text[i] < 0x80;
            int end = i + 1;
            while (end < text.Length && text[end] != ' ' && (word || (drawn ? Drawable(text[end]) == glyphs : text[end] < 0x80 == own))) end++;
            string part = text[i..end];
            if (glyphs)
            {
                _dateExtent = Math.Max(_dateExtent, ink);
                if (i > 0 && text[i - 1] != ' ') x += pad;
                if (i == 0) x -= DrawnLead(part[0], ink) - DrawnLead('0', ink);
                if (dim) dc!.PushOpacity(DateOpacity);
                x += Note(dc, part, null, ink, middle, x, ink: ink, width: _style switch
                {
                    ClockStyle.Dots => Dots(dc, part, x, ink / 6.85, middle),
                    ClockStyle.Pixel => Blocks(dc, part, x, ink / 7, middle),
                    _ => Segments(dc, part, x, ink / SegmentHeight, middle)
                });
                if (dim) dc!.Pop();
                if (end < text.Length && text[end] != ' ') x += pad;
            }
            else
            {
                var run = own ? new Run(part, face, ink / InkPerEm(face), spacing)
                    : ChineseFace() is { } chinese ? new Run(part, chinese, ink / InkPerEm(chinese, "日"), Cells: false)
                    : new Run(part, Plain, ink / InkPerEm(Plain) * other, Cells: false);
                double baseline = CompactText.PlaceClockText(run.Face, run.Size * _scale, CompactText.Kind(part), middle * _scale, PixelsPerDip);
                var kind = CompactText.Kind(part);
                _dateExtent = Math.Max(_dateExtent, kind == InkKind.Digits ? DigitsInk(run).Height : CompactText.InkHeight(run.Face, run.Size, kind));
                if (i == 0 && own && char.IsAsciiDigit(part[0])) x -= FontLead(part[0], run) - FontLead('0', run);
                double from = x;
                x = Draw(dc, x, baseline / _scale, letters, run);
                Note(dc, part, run.Face, run.Size, middle, from, x - from, CompactText.Kind(part));
            }
            i = end;
        }
        return x - start;
    }
    private static bool Drawable(char ch) => char.IsAsciiDigit(ch) || ch is '/' or '-';
    private double _dateExtent;

    private double Note(DrawingContext? dc, string text, Typeface? face, double size, double middle, double x, double width, InkKind kind = InkKind.Digits, bool outline = false, double ink = 0)
    {
        if (dc is not null && CompactText.Drawn is not null)
        {
            if (ink <= 0 && face is { } font) ink = kind == InkKind.Digits ? DigitsInk(new Run(text, font, size)).Height : CompactText.InkHeight(font, size, kind);
            CompactText.Record(new CompactText.Piece(this, text, face, size * _scale, kind, middle * _scale, x * _scale, width * _scale, outline, ink * _scale));
        }
        return width;
    }

    private double DrawnLead(char ch, double ink)
    {
        if (!char.IsAsciiDigit(ch)) return 0;
        if (_style == ClockStyle.Segment) return SegmentMap[ch - '0'].Min(key => Segments7[key].X) * ink / SegmentHeight;
        var rows = DotFont[ch];
        int column = rows.Min(row => row.IndexOf('1') is var at and >= 0 ? at : row.Length);
        return column * (_style == ClockStyle.Dots ? ink / 6.85 : ink / 7);
    }
    private double FontLead(char ch, Run run)
    {
        var text = Text(ch.ToString(), run, Brushes.White);
        double advance = text.WidthIncludingTrailingWhitespace, cell = run.Cells ? DigitCell(run) : advance;
        return (cell - advance) / 2 + text.BuildGeometry(new Point()).Bounds.Left;
    }
    private static readonly Dictionary<ClockStyle, (string Family, bool Bold)> ChineseFonts = new()
    {
        [ClockStyle.Serif] = ("KaiTi", false), [ClockStyle.Rounded] = ("YouYuan", true), [ClockStyle.Condensed] = ("Microsoft YaHei UI", true),
        [ClockStyle.Wide] = ("Microsoft YaHei UI", true), [ClockStyle.Neon] = ("DengXian", true)
    };
    private Typeface? ChineseFace() => ChineseFonts.TryGetValue(_style, out var font)
        ? new Typeface(new FontFamily(font.Family + (Loc.IsTraditional ? ", Microsoft JhengHei UI, Microsoft YaHei UI" : ", Microsoft YaHei UI")), FontStyles.Normal, font.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal)
        : null;
    private (Typeface Face, double Spacing) DateFace() => _style switch
    {
        ClockStyle.Neon => (Face(Orbitron, FontWeights.SemiBold), .04),
        ClockStyle.Serif => (Face(InstrumentSerif, italic: true), .01),
        ClockStyle.Wide => (Face(Unbounded, FontWeights.SemiBold), .01),
        ClockStyle.Condensed => (Face(BebasNeue), .04),
        ClockStyle.Rounded => (Face(Fredoka, FontWeights.SemiBold), .02),
        _ => (Plain, 0)
    };

    private readonly record struct Run(string Text, Typeface Face, double Size, double Spacing = 0, double Opacity = 1, bool Cells = true);
    private double RunWidth(Run run) => Draw(null, 0, 0, Brushes.White, run);
    private double Draw(DrawingContext? dc, double x, double baseline, Brush paint, Run run)
    {
        KeepClockCachesFresh();
        double spacing = run.Spacing * run.Size, cell = run.Cells ? DigitCell(run) : 0;
        bool dim = dc is not null && run.Opacity < 1 && !_plain;
        if (dim) dc!.PushOpacity(run.Opacity);
        if (!run.Cells && run.Spacing == 0)
        {
            var glyph = GlyphOf(run.Text, run);
            PaintGlyph(dc, glyph.Text, new Point(x, baseline - glyph.Baseline), paint);
            x += glyph.Advance;
        }
        else for (int i = 0; i < run.Text.Length; i++)
        {
            string ch = run.Text[i] is >= '0' and <= '9' ? DigitStrings[run.Text[i] - '0'] : run.Text[i] == ':' ? ":" : run.Text[i].ToString();
            var glyph = GlyphOf(ch, run);
            double advance = glyph.Advance, box = run.Cells && char.IsAsciiDigit(run.Text[i]) ? cell : advance;
            PaintGlyph(dc, glyph.Text, new Point(x + (box - advance) / 2, baseline - glyph.Baseline), paint);
            x += box + (i < run.Text.Length - 1 ? spacing : 0);
        }
        if (dim) dc!.Pop();
        return x;
    }
    private static readonly string[] DigitStrings = ["0", "1", "2", "3", "4", "5", "6", "7", "8", "9"];
    private static readonly Dictionary<(string, Typeface, double, double), (double Advance, double Baseline, FormattedText Text)> GlyphCache = [];
    private static int s_cacheFontVersion = -1;
    private static void KeepClockCachesFresh()
    {
        if (s_cacheFontVersion == Fonts.Version) return;
        s_cacheFontVersion = Fonts.Version;
        GlyphCache.Clear(); DigitCells.Clear(); Inks.Clear(); DigitsInks.Clear(); DigitHeights.Clear(); SampleHeights.Clear();
    }
    private (double Advance, double Baseline, FormattedText Text) GlyphOf(string text, Run run)
    {
        var key = (text, run.Face, run.Size, PixelsPerDip);
        if (GlyphCache.TryGetValue(key, out var cached)) return cached;
        var formatted = Text(text, run, Brushes.White);
        if (GlyphCache.Count >= 512) GlyphCache.Clear();
        return GlyphCache[key] = (formatted.WidthIncludingTrailingWhitespace, formatted.Baseline, formatted);
    }
    private void PaintGlyph(DrawingContext? dc, FormattedText text, Point origin, Brush paint)
    {
        if (dc == null) return;
        var grid = CompactRaster.Grid(this, PixelsPerDip);
        grid = grid with { X = grid.X * _scale, Y = grid.Y * _scale };
        GlyphPaint.Draw(dc, text, origin, grid, paint is SolidColorBrush ? TextSurface.Behind(this) : null, paint);
    }
    private static readonly Dictionary<(Typeface, double, double), double> DigitCells = [];
    private double DigitCell(Run run)
    {
        KeepClockCachesFresh();
        var key = (run.Face, run.Size, PixelsPerDip);
        if (!DigitCells.TryGetValue(key, out var cell))
        {
            if (DigitCells.Count >= 256) DigitCells.Clear();
            DigitCells[key] = cell = DigitStrings.Max(digit => GlyphOf(digit, run).Advance);
        }
        return cell;
    }
    private FormattedText Text(string text, Run run, Brush paint)
        => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, run.Face, run.Size, paint, PixelsPerDip);
    private static readonly Dictionary<(Typeface, double, double), Rect> Inks = [];
    private Rect Ink(Run run)
    {
        KeepClockCachesFresh();
        var key = (run.Face, run.Size, PixelsPerDip);
        if (Inks.TryGetValue(key, out var ink)) return ink;
        var zero = Text("0", run, Brushes.White);
        ink = zero.BuildGeometry(new Point()).Bounds;
        ink.Offset(0, -zero.Baseline);
        if (Inks.Count > 512) Inks.Clear();
        return Inks[key] = ink;
    }
    private double Baseline(Run run, double middle)
    {
        return ClockBaseline(run, InkKind.Digits, middle);
    }
    private double ClockBaseline(Run run, InkKind kind, double middle) =>
        CompactText.PlaceClockText(run.Face, run.Size * _scale, kind, middle * _scale, PixelsPerDip) / _scale;
    private Rect DigitsInk(Run run)
    {
        KeepClockCachesFresh();
        var key = (run.Face, run.Size, PixelsPerDip);
        if (!DigitsInks.TryGetValue(key, out var ink))
        {
            var digits = Text("0123456789", run, Brushes.White);
            ink = digits.BuildGeometry(new Point()).Bounds;
            ink.Offset(0, -digits.Baseline);
            if (ink.IsEmpty) ink = Ink(run);
            if (DigitsInks.Count > 512) DigitsInks.Clear();
            DigitsInks[key] = ink;
        }
        return ink;
    }
    private static readonly Dictionary<(Typeface, double, double), Rect> DigitsInks = [];
    private static readonly Dictionary<Typeface, double> DigitHeights = [];
    private double InkPerEm(Typeface face)
    {
        KeepClockCachesFresh();
        if (!DigitHeights.TryGetValue(face, out var height))
        {
            if (DigitHeights.Count >= 256) DigitHeights.Clear();
            DigitHeights[face] = height = Ink(new Run("0", face, 100)).Height / 100;
        }
        return height;
    }
    private static readonly Dictionary<(Typeface, string), double> SampleHeights = [];
    private double InkPerEm(Typeface face, string sample)
    {
        KeepClockCachesFresh();
        if (!SampleHeights.TryGetValue((face, sample), out var height))
        {
            if (SampleHeights.Count >= 256) SampleHeights.Clear();
            SampleHeights[(face, sample)] = height = Text(sample, new Run(sample, face, 100), Brushes.White).BuildGeometry(new Point()).Bounds.Height / 100;
        }
        return height;
    }

    private static readonly Dictionary<char, string[]> DotFont = new()
    {
        ['0'] = ["01110", "10001", "10011", "10101", "11001", "10001", "01110"], ['1'] = ["00100", "01100", "00100", "00100", "00100", "00100", "01110"],
        ['2'] = ["01110", "10001", "00001", "00010", "00100", "01000", "11111"], ['3'] = ["11111", "00010", "00100", "00010", "00001", "10001", "01110"],
        ['4'] = ["00010", "00110", "01010", "10010", "11111", "00010", "00010"], ['5'] = ["11111", "10000", "11110", "00001", "00001", "10001", "01110"],
        ['6'] = ["00110", "01000", "10000", "11110", "10001", "10001", "01110"], ['7'] = ["11111", "00001", "00010", "00100", "01000", "01000", "01000"],
        ['8'] = ["01110", "10001", "10001", "01110", "10001", "10001", "01110"], ['9'] = ["01110", "10001", "10001", "01111", "00001", "00010", "01100"],
        [':'] = ["0", "0", "1", "0", "1", "0", "0"], ['/'] = ["001", "001", "010", "010", "010", "100", "100"], ['-'] = ["000", "000", "000", "111", "000", "000", "000"]
    };
    private double Dots(DrawingContext? dc, string text, double x, double pitch, double middle)
    {
        double dot = .85 * pitch, gap = .9 * pitch;
        double top = middle - (6 * pitch + dot) / 2, start = x;
        for (int i = 0; i < text.Length; i++)
        {
            var rows = DotFont[text[i]];
            double width = (rows[0].Length - 1) * pitch + dot;
            if (dc is not null)
            {
                var brush = GlyphBrush(x + width / 2);
                for (int row = 0; row < rows.Length; row++)
                    for (int column = 0; column < rows[row].Length; column++)
                        if (rows[row][column] == '1') dc.DrawEllipse(brush, null, new Point(x + column * pitch + dot / 2, top + row * pitch + dot / 2), dot / 2, dot / 2);
            }
            x += width + (i < text.Length - 1 ? gap : 0);
        }
        return x - start;
    }

    private double Blocks(DrawingContext? dc, string text, double x, double block, double middle)
    {
        double device = Device;
        double Snap(double value) => Math.Round(value * device, MidpointRounding.AwayFromZero) / device;
        double gap = block, top = CompactRaster.Higher((middle - 7 * block / 2) * device) / device, start = x;
        for (int i = 0; i < text.Length; i++)
        {
            var rows = DotFont[text[i]];
            if (dc is not null)
            {
                var brush = GlyphBrush(x + rows[0].Length * block / 2);
                for (int row = 0; row < rows.Length; row++)
                    for (int column = 0; column < rows[row].Length; column++)
                        if (rows[row][column] == '1')
                        {
                            double left = Snap(x + column * block), right = Snap(x + (column + 1) * block);
                            double y = Snap(top + row * block), bottom = Snap(top + (row + 1) * block);
                            dc.DrawRectangle(brush, null, new Rect(left, y, right - left, bottom - y));
                        }
            }
            x += rows[0].Length * block + (i < text.Length - 1 ? gap : 0);
        }
        return x - start;
    }

    private const double Stroke = 1.5, Segment = 4.6, SegmentGlyph = Segment + 2 * Stroke - .1, SegmentHeight = 12, Slash = 4;
    private static readonly Dictionary<char, Rect> Segments7 = new()
    {
        ['a'] = new(Stroke - .05, 0, Segment, Stroke), ['b'] = new(Segment + Stroke - .1, Stroke - .25, Stroke, Segment),
        ['c'] = new(Segment + Stroke - .1, Segment + Stroke + .05, Stroke, Segment), ['d'] = new(Stroke - .05, 2 * Segment + Stroke - .2, Segment, Stroke),
        ['e'] = new(0, Segment + Stroke + .05, Stroke, Segment), ['f'] = new(0, Stroke - .25, Stroke, Segment),
        ['g'] = new(Stroke - .05, (2 * Segment + Stroke - .2) / 2, Segment, Stroke)
    };
    private static readonly string[] SegmentMap = ["abcdef", "bc", "abged", "abgcd", "fgbc", "afgcd", "afgedc", "abc", "abcdefg", "abcdfg"];
    private double Segments(DrawingContext? dc, string text, double x, double k, double middle)
    {
        const double gap = 1.4;
        static double Advance(char ch) => ch switch { ':' => Stroke, '/' => Slash, _ => SegmentGlyph };
        double width = text.Sum(Advance) + gap * (text.Length - 1);
        if (dc is null) return width * k;
        dc.PushTransform(new TranslateTransform(x, middle - SegmentHeight / 2 * k));
        dc.PushTransform(new ScaleTransform(k, k));
        dc.PushTransform(new SkewTransform(-7, 0, width / 2, SegmentHeight / 2));
        double left = 0;
        foreach (var ch in text)
        {
            var brush = GlyphBrush(x + (left + Advance(ch) / 2) * k);
            if (ch == ':')
            {
                dc.DrawRoundedRectangle(brush, null, new Rect(left, 3.3, Stroke, Stroke), .6, .6);
                dc.DrawRoundedRectangle(brush, null, new Rect(left, 7.6, Stroke, Stroke), .6, .6);
            }
            else if (ch == '/')
            {
                var slash = new StreamGeometry();
                using (var line = slash.Open())
                {
                    line.BeginFigure(new Point(left, SegmentHeight - .2), true, true);
                    line.LineTo(new Point(left + Stroke, SegmentHeight - .2), false, false);
                    line.LineTo(new Point(left + Slash, 0), false, false);
                    line.LineTo(new Point(left + Slash - Stroke, 0), false, false);
                }
                slash.Freeze();
                dc.DrawGeometry(brush, null, slash);
            }
            else foreach (var key in ch == '-' ? "g" : SegmentMap[ch - '0'])
            {
                var rect = Segments7[key]; rect.Offset(left, 0);
                dc.DrawRoundedRectangle(brush, null, rect, .6, .6);
            }
            left += Advance(ch) + gap;
        }
        dc.Pop(); dc.Pop(); dc.Pop();
        return width * k;
    }

    private Brush GlyphBrush(double center)
    {
        if (_colors.Length == 1) return UI.Brush(_colors[0].ToString());
        double t = Math.Clamp((center - _paintStart) / _paintWidth, 0, 1) * (_colors.Length - 1);
        int segment = Math.Min((int)t, _colors.Length - 2);
        var (from, to, f) = (_colors[segment], _colors[segment + 1], t - segment);
        byte Mix(byte a, byte b) => (byte)Math.Round(a * (1 - f) + b * f);
        return UI.Brush(Color.FromRgb(Mix(from.R, to.R), Mix(from.G, to.G), Mix(from.B, to.B)).ToString());
    }
}
