using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EdgeBar;

internal enum InkKind { Wide, Digits, Letters }

internal static class CompactText
{
    public const double Tolerance = .52;

    internal readonly record struct Piece(Visual Owner, string Text, Typeface? Face, double Size, InkKind Kind, double Middle, double Left, double Width, bool Outline, double Ink);
    internal static Action<Piece>? Drawn;
    internal static void Record(Piece piece) => Drawn?.Invoke(piece);

    public static double InkHeight(Typeface face, double size, InkKind kind)
    {
        KeepFresh();
        return Rise(face, size, kind, 1).Height;
    }

    public static double InkRise(Typeface face, double size, InkKind kind, double dpi)
    {
        KeepFresh();
        return Rise(face, size, kind, Scale(dpi)).Drawn;
    }

    public static string Sample(InkKind kind) => kind switch { InkKind.Wide => "国中永", InkKind.Digits => "0123456789", _ => "HEXZ" };

    public static List<(string Text, InkKind Kind)> Split(string text)
    {
        var pieces = new List<(string, InkKind)>();
        if (string.IsNullOrEmpty(text)) return pieces;
        int start = 0;
        bool? wide = null;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c)) continue;
            bool w = Wide(c);
            if (wide is { } current && current != w)
            {
                int end = i;
                pieces.Add(Piece(text[start..end], current));
                start = end;
            }
            wide = w;
        }
        pieces.Add(Piece(text[start..], wide ?? false));
        return pieces;

        static (string, InkKind) Piece(string part, bool wide) => (part, wide ? InkKind.Wide : Kind(part));
    }

    public static bool Wide(char c) => c is >= '⺀' and <= '鿿' or >= '가' and <= '힯' or >= '豈' and <= '﫿' or >= '＀' and <= '￯';
    public static bool Wide(string text)
    {
        for (int i = 0; i < text.Length; i++) if (Wide(text[i])) return true;
        return false;
    }

    private static bool TrySinglePiece(string text, out InkKind kind)
    {
        bool? wide = null;
        bool hasDigit = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c)) continue;
            bool w = Wide(c);
            if (wide is { } current && current != w) { kind = default; return false; }
            wide = w;
            if (!w && char.IsAsciiDigit(c)) hasDigit = true;
        }
        kind = wide == true ? InkKind.Wide : hasDigit ? InkKind.Digits : InkKind.Letters;
        return true;
    }

    public static double Width(string text, Typeface face, double size, double dpi)
    {
        KeepFresh();
        if (string.IsNullOrEmpty(text)) return 0;
        if (TrySinglePiece(text, out _))
            return DirectTextRenderer.Current.Layout(CompactRaster.Request(text, face, size)).Metrics.WidthIncludingTrailingWhitespace;
        double width = 0;
        foreach (var (piece, _) in Split(text)) width += DirectTextRenderer.Current.Layout(CompactRaster.Request(piece, face, size)).Metrics.WidthIncludingTrailingWhitespace;
        return width;
    }

    public static double[] CharEdges(string text, Typeface face, double size, double dpi)
    {
        KeepFresh();
        int total = text.Length;
        var edges = new double[total + 1];
        if (total == 0) return edges;
        if (TrySinglePiece(text, out _))
        {
            var layout = DirectTextRenderer.Current.Layout(CompactRaster.Request(text, face, size));
            FillPieceEdges(layout, text, 0, 0, edges);
            edges[total] = layout.Metrics.WidthIncludingTrailingWhitespace;
            return edges;
        }
        double x = 0;
        int offset = 0;
        foreach (var (piece, _) in Split(text))
        {
            var layout = DirectTextRenderer.Current.Layout(CompactRaster.Request(piece, face, size));
            FillPieceEdges(layout, piece, offset, x, edges);
            x += layout.Metrics.WidthIncludingTrailingWhitespace;
            offset += piece.Length;
        }
        edges[total] = x;
        return edges;

        static void FillPieceEdges(DirectLayout layout, string piece, int offset, double baseX, double[] dest)
        {
            for (int i = 0; i < piece.Length;)
            {
                int len = i + 1 < piece.Length && char.IsHighSurrogate(piece[i]) && char.IsLowSurrogate(piece[i + 1]) ? 2 : 1;
                layout.Native.HitTestTextPosition((uint)i, false, out var pos);
                double left = baseX + pos.X;
                dest[offset + i] = left;
                if (len == 2)
                {
                    layout.Native.HitTestTextPosition((uint)i, true, out var end);
                    dest[offset + i + 1] = baseX + (pos.X + end.X) * 0.5;
                }
                i += len;
            }
        }
    }

    internal readonly record struct KaraokeMask(byte[] Coverage, int Width, int Height, Rect Destination, double ScaleX, double ScaleY, double OriginLeftPx, double TextWidth);

    internal static KaraokeMask? BuildKaraokeMask(Visual owner, string text, Typeface face, double size, double x, double middle, double dpi, byte lum)
    {
        KeepFresh();
        if (string.IsNullOrEmpty(text) || string.IsNullOrWhiteSpace(text)) return null;
        var grid = CompactRaster.Grid(owner, Scale(dpi));
        bool aliased = TextOptions.GetTextRenderingMode(owner) == TextRenderingMode.Aliased;
        if (TrySinglePiece(text, out var singleKind))
        {
            var request = CompactRaster.Request(text, face, size);
            double baseline = Place(request, singleKind, grid, x, middle, aliased);
            var layout = DirectTextRenderer.Current.Layout(request);
            var img = TextImage.At(layout, request, grid, x, baseline - layout.Baseline, Colors.White, aliased, compact: true);
            var cov = BrowserRaster.RenderGrayCoverage(img.Key, layout, lum);
            if (Drawn is { } record) record(new Piece(owner, text, face, size, singleKind, middle, x, layout.Metrics.WidthIncludingTrailingWhitespace, false, InkHeight(face, size, singleKind)));
            return new KaraokeMask(cov, img.Key.Width, img.Key.Height, img.Destination, grid.X, grid.Y, img.Destination.Left * grid.X, layout.Metrics.WidthIncludingTrailingWhitespace);
        }
        var parts = Split(text);
        var rendered = new List<(TextImage Img, byte[] Cov, double Width)>(parts.Count);
        double curX = x;
        int minL = int.MaxValue, minT = int.MaxValue, maxR = int.MinValue, maxB = int.MinValue;
        foreach (var (piece, kind) in parts)
        {
            var request = CompactRaster.Request(piece, face, size);
            var layout = DirectTextRenderer.Current.Layout(request);
            double w = layout.Metrics.WidthIncludingTrailingWhitespace;
            if (!string.IsNullOrWhiteSpace(piece))
            {
                double baseline = Place(request, kind, grid, curX, middle, aliased);
                var img = TextImage.At(layout, request, grid, curX, baseline - layout.Baseline, Colors.White, aliased, compact: true);
                var cov = BrowserRaster.RenderGrayCoverage(img.Key, layout, lum);
                int pl = (int)Math.Round(img.Destination.Left * grid.X + grid.PhaseX);
                int pt = (int)Math.Round(img.Destination.Top * grid.Y + grid.PhaseY);
                minL = Math.Min(minL, pl); minT = Math.Min(minT, pt);
                maxR = Math.Max(maxR, pl + img.Key.Width); maxB = Math.Max(maxB, pt + img.Key.Height);
                rendered.Add((img, cov, w));
                if (Drawn is { } record) record(new Piece(owner, piece, face, size, kind, middle, curX, w, false, InkHeight(face, size, kind)));
            }
            curX += w;
        }
        if (rendered.Count == 0 || maxR <= minL || maxB <= minT) return null;
        int totalW = maxR - minL, totalH = maxB - minT;
        var merged = new byte[checked(totalW * totalH)];
        foreach (var (img, cov, _) in rendered)
        {
            int ox = (int)Math.Round(img.Destination.Left * grid.X + grid.PhaseX) - minL;
            int oy = (int)Math.Round(img.Destination.Top * grid.Y + grid.PhaseY) - minT;
            int pw = img.Key.Width, ph = img.Key.Height;
            for (int row = 0; row < ph; row++)
            {
                int dy = oy + row;
                if ((uint)dy >= (uint)totalH) continue;
                int sOff = row * pw, dOff = dy * totalW + ox;
                for (int col = 0; col < pw; col++)
                {
                    int dx = ox + col;
                    if ((uint)dx >= (uint)totalW) continue;
                    byte s = cov[sOff + col];
                    if (s == 0) continue;
                    byte d = merged[dOff + col];
                    merged[dOff + col] = d == 0 ? s : (byte)(d + s - (d * s + 127) / 255);
                }
            }
        }
        var dest = new Rect((minL - grid.PhaseX) / grid.X, (minT - grid.PhaseY) / grid.Y, totalW / grid.X, totalH / grid.Y);
        return new KaraokeMask(merged, totalW, totalH, dest, grid.X, grid.Y, dest.Left * grid.X, curX - x);
    }

    public static double Draw(DrawingContext drawing, Visual owner, string text, Typeface face, double size, Brush brush, double x, double middle, double dpi,
        IReadOnlyList<(int Start, int Length, Brush Brush)>? runs = null)
    {
        KeepFresh();
        if (string.IsNullOrEmpty(text)) return 0;
        var grid = CompactRaster.Grid(owner, Scale(dpi));
        if (TrySinglePiece(text, out var singleKind))
        {
            var request = CompactRaster.Request(text, face, size);
            if (string.IsNullOrWhiteSpace(text)) return DirectTextRenderer.Current.Layout(request).Metrics.WidthIncludingTrailingWhitespace;
            double w = CompactRaster.Draw(drawing, owner, request, singleKind, brush, x, middle, grid,
                runs is null ? null : Ranges(text.Length, 0, brush, runs));
            if (Drawn is { } record) record(new Piece(owner, text, face, size, singleKind, middle, x, w, false, InkHeight(face, size, singleKind)));
            return w;
        }
        double start = x;
        int offset = 0;
        foreach (var (piece, kind) in Split(text))
        {
            var request = CompactRaster.Request(piece, face, size);
            double width;
            if (string.IsNullOrWhiteSpace(piece)) width = DirectTextRenderer.Current.Layout(request).Metrics.WidthIncludingTrailingWhitespace;
            else
            {
                width = CompactRaster.Draw(drawing, owner, request, kind, brush, x, middle, grid,
                    runs is null ? null : Ranges(piece.Length, offset, brush, runs));
                if (Drawn is { } record) record(new Piece(owner, piece, face, size, kind, middle, x, width, false, InkHeight(face, size, kind)));
            }
            x += width;
            offset += piece.Length;
        }
        return x - start;
    }

    private static List<(int Start, int Length, Brush Brush)> Ranges(int length, int offset, Brush brush, IReadOnlyList<(int Start, int Length, Brush Brush)> runs)
    {
        var each = new Brush[length];
        Array.Fill(each, brush);
        foreach (var (start, count, own) in runs)
            for (int i = Math.Max(start - offset, 0); i < Math.Min(start + count - offset, length); i++) each[i] = own;
        var ranges = new List<(int, int, Brush)>();
        for (int i = 0; i < length;)
        {
            int end = i + 1;
            while (end < length && ReferenceEquals(each[end], each[i])) end++;
            ranges.Add((i, end - i, each[i]));
            i = end;
        }
        return ranges;
    }

    internal static double Place(LayoutRequest request, InkKind kind, PixelGrid grid, double x, double middle, bool aliased)
        => middle + CompactRaster.Rise(request, kind, grid, x, middle, aliased);

    public static double PlaceClockText(Typeface face, double size, InkKind kind, double middle, double dpi)
    {
        KeepFresh();
        dpi = Scale(dpi);
        var (_, drawnRise, _) = Rise(face, size, kind, dpi);
        return CompactRaster.Higher((middle + drawnRise) * dpi) / dpi;
    }

    public static InkKind Kind(string piece)
    {
        bool hasDigit = false;
        for (int i = 0; i < piece.Length; i++)
        {
            char c = piece[i];
            if (Wide(c)) return InkKind.Wide;
            if (char.IsAsciiDigit(c)) hasDigit = true;
        }
        return hasDigit ? InkKind.Digits : InkKind.Letters;
    }

    private static double Scale(double dpi) => double.IsFinite(dpi) && dpi > 0 ? dpi : 1;

    private static readonly Dictionary<(Typeface, double, InkKind, double), (double Outline, double Drawn, double Height)> Rises = [];
    private static int _fontSeen = -1;
    private static void KeepFresh()
    {
        if (_fontSeen == Fonts.Version) return;
        _fontSeen = Fonts.Version; Rises.Clear();
    }

    internal static void ClearCaches()
    {
        DirectTextRenderer.ReleaseImages();
        CompactRaster.ClearRises();
        Rises.Clear();
        Rises.TrimExcess(0);
    }

    private static (double Outline, double Drawn, double Height) Rise(Typeface face, double size, InkKind kind, double dpi)
    {
        var key = (face, size, kind, dpi);
        if (Rises.TryGetValue(key, out var known)) return known;
        string sample = Sample(kind);
        var text = new FormattedText(sample, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, Brushes.White, dpi);
        var bounds = text.BuildGeometry(new Point()).Bounds;
        double outline = bounds.IsEmpty ? .35 * size : text.Baseline - (bounds.Top + bounds.Bottom) / 2;
        double drawn = DrawnRise(text, dpi) ?? outline;
        if (Rises.Count > 256) Rises.Clear();
        return Rises[key] = (outline, drawn, bounds.IsEmpty ? .7 * size : bounds.Height);
    }

    private static double? DrawnRise(FormattedText text, double dpi)
    {
        double baseline = Math.Ceiling(text.Baseline * dpi + 4) / dpi;
        int width = (int)Math.Ceiling((text.WidthIncludingTrailingWhitespace + 8) * dpi), height = (int)Math.Ceiling((text.Height + 8) * dpi);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen()) GlyphPaint.Draw(context, text, new Point(4, baseline - text.Baseline));
        var picture = new RenderTargetBitmap(width, height, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
        picture.Render(visual);
        var pixels = new byte[width * height * 4];
        picture.CopyPixels(pixels, width * 4, 0);
        var rows = new double[height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++) rows[y] = Math.Max(rows[y], pixels[(y * width + x) * 4 + 3] / 255.0);
        int first = Array.FindIndex(rows, v => v > .02), last = Array.FindLastIndex(rows, v => v > .02);
        if (first < 0) return null;
        return baseline - (first + 1 - rows[first] + last + rows[last]) / 2 / dpi;
    }

    internal static (int First, int Last, double FirstAlpha, double LastAlpha) AlphaSpan(byte[] pixels, int width, int height, double threshold)
    {
        int first = -1, last = -1;
        double firstAlpha = 0, lastAlpha = 0;
        for (int y = 0; y < height; y++)
        {
            byte max = 0;
            int row = y * width * 4 + 3;
            for (int x = 0; x < width; x++, row += 4)
                if (pixels[row] > max) max = pixels[row];
            double alpha = max / 255.0;
            if (alpha > threshold)
            {
                if (first < 0) { first = y; firstAlpha = alpha; }
                last = y; lastAlpha = alpha;
            }
        }
        return (first, last, firstAlpha, lastAlpha);
    }
}

internal sealed class CompactWords : RasterTextElement
{
    private readonly List<Run> _runs = [];
    private sealed record Run(string Text, double Size, FontWeight Weight, Brush Brush, FontFamily? Font);

    public CompactWords(string text, double size, string color, FontWeight? weight = null, FontFamily? font = null) => Add(text, size, color, weight, font);

    public CompactWords Add(string text, double size, string color, FontWeight? weight = null, FontFamily? font = null)
    {
        _runs.Add(new Run(text, size, weight ?? FontWeights.Normal, UI.Brush(color), font));
        InvalidateMeasure(); InvalidateVisual();
        return this;
    }

    public string Text
    {
        get => string.Concat(_runs.Select(run => run.Text));
        set { if (_runs.Count == 0 || _runs[0].Text == value) return; _runs[0] = _runs[0] with { Text = value }; InvalidateMeasure(); InvalidateVisual(); }
    }

    public void SetTextInPlace(string value)
    {
        if (_runs.Count == 0 || _runs[0].Text == value) return;
        _runs[0] = _runs[0] with { Text = value };
        InvalidateVisual();
    }
    public double FontSize => _runs.Count > 0 ? _runs.Max(run => run.Size) : 0;

    public double? Middle { get; set; }
    public bool ExactMiddle { get; init; }

    public void Recolor(string color)
    {
        var brush = UI.Brush(color);
        for (int i = 0; i < _runs.Count; i++) _runs[i] = _runs[i] with { Brush = brush };
        InvalidateVisual();
    }

    private Typeface Face(Run run) => new(run.Font ?? UI.PanelFont, FontStyles.Normal, run.Weight, FontStretches.Normal);
    private double Dpi => VisualTreeHelper.GetDpi(this).PixelsPerDip;

    public double WordsWidth => _runs.Sum(run => CompactText.Width(run.Text, Face(run), run.Size, Dpi));
    public double RunWidth(int index) => CompactText.Width(_runs[index].Text, Face(_runs[index]), _runs[index].Size, Dpi);

    public void TrimRun(int index, double width)
    {
        var run = _runs[index];
        if (RunWidth(index) <= width) return;
        var face = Face(run);
        double dpi = Dpi;
        var info = new StringInfo(run.Text.TrimEnd());
        string Cut(int kept) => info.SubstringByTextElements(0, kept).TrimEnd() + "…";
        int low = 0, high = info.LengthInTextElements - 1;
        while (low < high)
        {
            int mid = (low + high + 1) / 2;
            if (CompactText.Width(Cut(mid), face, run.Size, dpi) <= width) low = mid; else high = mid - 1;
        }
        _runs[index] = run with { Text = low <= 0 ? "" : Cut(low) };
        InvalidateMeasure(); InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available)
        => new(WordsWidth, double.IsFinite(Height) ? Height : _runs.Count == 0 ? 0 : _runs.Max(run => UI.PanelFont.LineSpacing * run.Size));

    protected override void OnRender(DrawingContext drawing)
    {
        double dpi = Dpi, middle = Middle ?? (ExactMiddle ? RenderSize.Height / 2 : CompactLine.Middle(RenderSize.Height, dpi)), x = 0;
        foreach (var run in _runs) x += CompactText.Draw(drawing, this, run.Text, Face(run), run.Size, run.Brush, x, middle, dpi);
    }
}
