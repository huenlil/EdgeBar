using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vortice;
using Vortice.DirectWrite;

namespace EdgeBar;

internal static partial class BrowserRaster
{
    private static readonly IDWriteFactory3 Write = DWrite.DWriteCreateFactory<IDWriteFactory3>();
    private static readonly GridFitMode Fit = GridFitMode.Default;

    private sealed class Runs(byte[] pixels, int width, int height, float scale, float scaleX, float originX, bool preserveAdvances) : TextRendererBase
    {
        public override void DrawGlyphRun(nint context, float x, float y, Vortice.DCommon.MeasuringMode measuring, Vortice.DirectWrite.GlyphRun run, GlyphRunDescription description, SharpGen.Runtime.IUnknown effect)
        {
            using (run) Paint(x, y, measuring, run);
        }

        internal void Paint(float x, float y, Vortice.DCommon.MeasuringMode measuring, Vortice.DirectWrite.GlyphRun run)
        {
            if (run.FontFace is null || run.Indices is not { Length: > 0 } indices) return;
            float deviceSize = run.FontEmSize * scale;
            float size = MathF.Floor(deviceSize * 100) / 100;
            float ratio = preserveAdvances ? 1 : size / deviceSize;
            var mode = Mode(run.FontFace, size);
            y = MathF.Floor(y * scale + .5f);
            long pen = Fixed(originX + (x * scaleX - originX) * ratio);
            GlyphMetrics[]? metrics = null;
            int units = run.FontFace.Metrics.DesignUnitsPerEm;
            if (mode == RenderingMode1.GdiClassic && !preserveAdvances)
            {
                size = MathF.Floor(size * 64 + .5f) / 64;
                metrics = run.FontFace.GetGdiCompatibleGlyphMetrics(size, 1, null, false, indices, run.IsSideways);
            }
            int direction = (run.BidiLevel & 1) == 0 ? 1 : -1;
            var advances = new float[indices.Length];
            var offsets = new GlyphOffset[indices.Length];
            float first = 0, previous = 0;
            for (int i = 0; i < indices.Length; i++)
            {
                var offset = run.Offsets is { Length: > 0 } source ? source[i] : default;
                long position = pen + direction * Fixed(offset.AdvanceOffset * scaleX);
                float quarter = ((position + 8192) >> 14) * .25f;
                if (i == 0) first = quarter;
                else advances[i - 1] = direction * (quarter - previous);
                previous = quarter;
                offsets[i].AscenderOffset = offset.AscenderOffset * scale;
                if (metrics != null)
                    pen += direction * Fixed(MathF.Floor(size * metrics[i].AdvanceWidth / units + .5f));
                else if (run.Advances is { Length: > 0 } widths) pen += direction * Fixed(widths[i] * scaleX * ratio);
            }
            var glyphs = new Vortice.DirectWrite.GlyphRun
            {
                FontFace = run.FontFace, FontEmSize = size,
                Indices = indices, Advances = advances, Offsets = offsets,
                IsSideways = run.IsSideways, BidiLevel = run.BidiLevel
            };
            using var analysis = Write.CreateGlyphRunAnalysis(glyphs, null, mode, measuring, Fit, TextAntialiasMode.Cleartype, first, y);
            BlitAnalysis(analysis, pixels, width, height);
        }
        private static long Fixed(double value) => (long)(value * 65536);

        public override float GetPixelsPerDip(nint context) => scale;
        public override SharpGen.Runtime.RawBool IsPixelSnappingDisabled(nint context) => true;
        public override System.Numerics.Matrix3x2 GetCurrentTransform(nint context) => System.Numerics.Matrix3x2.Identity;
    }

    [ThreadStatic] private static byte[]? _alphaScratch;

    private static void BlitAnalysis(IDWriteGlyphRunAnalysis analysis, byte[] pixels, int width, int height)
    {
        var bounds = analysis.GetAlphaTextureBounds(TextureType.Cleartype3x1);
        int bw = bounds.Right - bounds.Left, bh = bounds.Bottom - bounds.Top;
        bool cleartype = bw > 0 && bh > 0;
        if (!cleartype)
        {
            bounds = analysis.GetAlphaTextureBounds(TextureType.Aliased1x1);
            bw = bounds.Right - bounds.Left; bh = bounds.Bottom - bounds.Top;
            if (bw <= 0 || bh <= 0) return;
        }
        int channels = cleartype ? 3 : 1;
        int need = checked(bw * bh * channels);
        byte[] alpha;
        if (need <= 64 * 1024) alpha = _alphaScratch ??= new byte[64 * 1024];
        else alpha = new byte[need];
        analysis.CreateAlphaTexture(cleartype ? TextureType.Cleartype3x1 : TextureType.Aliased1x1, bounds, alpha, (uint)need);

        int x0 = Math.Max(0, bounds.Left), y0 = Math.Max(0, bounds.Top);
        int x1 = Math.Min(width, bounds.Right), y1 = Math.Min(height, bounds.Bottom);
        if (x0 >= x1 || y0 >= y1) return;

        int dstStride = width * 4;
        if (cleartype)
        {
            int srcStride = bw * 3;
            for (int py = y0; py < y1; py++)
            {
                int srcRow = (py - bounds.Top) * srcStride + (x0 - bounds.Left) * 3;
                int dstRow = py * dstStride + x0 * 4;
                for (int px = x0; px < x1; px++, srcRow += 3, dstRow += 4)
                {
                    int sr = alpha[srcRow], sg = alpha[srcRow + 1], sb = alpha[srcRow + 2];
                    if ((sr | sg | sb) == 0) continue;
                    int db = pixels[dstRow], dg = pixels[dstRow + 1], dr = pixels[dstRow + 2];
                    pixels[dstRow] = db == 0 ? (byte)sb : (byte)(db + sb - (db * sb + 127) / 255);
                    pixels[dstRow + 1] = dg == 0 ? (byte)sg : (byte)(dg + sg - (dg * sg + 127) / 255);
                    pixels[dstRow + 2] = dr == 0 ? (byte)sr : (byte)(dr + sr - (dr * sr + 127) / 255);
                }
            }
        }
        else
        {
            for (int py = y0; py < y1; py++)
            {
                int srcRow = (py - bounds.Top) * bw + (x0 - bounds.Left);
                int dstRow = py * dstStride + x0 * 4;
                for (int px = x0; px < x1; px++, srcRow++, dstRow += 4)
                {
                    int sa = alpha[srcRow];
                    if (sa == 0) continue;
                    int db = pixels[dstRow], dg = pixels[dstRow + 1], dr = pixels[dstRow + 2];
                    pixels[dstRow] = db == 0 ? (byte)sa : (byte)(db + sa - (db * sa + 127) / 255);
                    pixels[dstRow + 1] = dg == 0 ? (byte)sa : (byte)(dg + sa - (dg * sa + 127) / 255);
                    pixels[dstRow + 2] = dr == 0 ? (byte)sa : (byte)(dr + sa - (dr * sa + 127) / 255);
                }
            }
        }
    }

    private static RenderingMode1 Mode(IDWriteFontFace face, float size)
    {
        if (!Modes.TryGetValue(face.NativePointer, out var data))
        {
            if (Modes.Count >= 128) ClearModes();
            Modes.Add(face.NativePointer, data = new FaceModes(face));
        }
        if (data.Sizes.TryGetValue(size, out var mode)) return mode;
        if (data.Sizes.Count >= 256) data.Sizes.Clear();
        return data.Sizes[size] = SelectMode(data.Gasp, data.Eblc, data.Maxp, size);
    }

    private sealed class FaceModes(IDWriteFontFace face)
    {
        internal readonly IDWriteFontFace Hold = face.QueryInterface<IDWriteFontFace>();
        internal readonly byte[]? Gasp = ReadTable(face, "gasp", 4100);
        internal readonly byte[]? Eblc = ReadTable(face, "EBLC", 49160);
        internal readonly byte[]? Maxp = ReadTable(face, "maxp", 32);
        internal readonly Dictionary<float, RenderingMode1> Sizes = [];
    }
    private static readonly Dictionary<nint, FaceModes> Modes = [];

    internal static void ClearModes()
    {
        foreach (var data in Modes.Values) data.Hold.Dispose();
        Modes.Clear();
    }

    private static RenderingMode1 SelectMode(byte[]? gasp, byte[]? eblc, byte[]? maxp, float size)
    {
        static int U16(byte[] b, int at) => (b[at] << 8) | b[at + 1];
        static long U32(byte[] b, int at) => ((long)b[at] << 24) | ((long)b[at + 1] << 16) | ((long)b[at + 2] << 8) | b[at + 3];

        (int Min, int Max, int Version, int Flags)? Range(int ppem)
        {
            if (gasp is not { Length: >= 4 } || U16(gasp, 0) > 1) return null;
            int count = U16(gasp, 2), min = -1;
            if (count > 1024 || gasp.Length < 4 + count * 4) return null;
            for (int i = 0; i < count; i++)
            {
                int max = U16(gasp, 4 + i * 4);
                if (min < ppem && ppem <= max) return (min + 1, max, U16(gasp, 0), U16(gasp, 6 + i * 4));
                min = max;
            }
            return null;
        }

        float gdiSize = MathF.Round(size * 64) / 64;
        int bitmapPpem = (int)gdiSize;
        var (low, high) = Range(bitmapPpem) is { Flags: 1 } r ? (r.Min, r.Max) : (bitmapPpem, bitmapPpem);
        if (eblc is { Length: >= 8 } && U32(eblc, 0) == 0x00020000)
        {
            long sizes = U32(eblc, 4);
            if (sizes <= 1024 && eblc.Length >= 8 + sizes * 48)
                for (int i = 0; i < sizes; i++)
                {
                    int at = 8 + i * 48;
                    int first = U16(eblc, at + 40), last = U16(eblc, at + 42), x = eblc[at + 44], y = eblc[at + 45];
                    if (x == y && low <= x && x <= high && last >= first + 3) return RenderingMode1.GdiClassic;
                }
        }
        if (Range((int)MathF.Round(gdiSize)) is { Version: >= 1 } v)
            return (v.Flags & 8) != 0 ? RenderingMode1.NaturalSymmetric : RenderingMode1.Natural;
        bool hinted = maxp is { Length: >= 28 } && U32(maxp, 0) == 0x00010000 && U16(maxp, 26) != 0;
        return size > 20 || !hinted ? RenderingMode1.NaturalSymmetric : RenderingMode1.Natural;
    }

    private static byte[]? ReadTable(IDWriteFontFace face, string tag, int limit)
    {
        uint name = tag[0] | ((uint)tag[1] << 8) | ((uint)tag[2] << 16) | ((uint)tag[3] << 24);
        if (!face.TryGetFontTable(name, out var bytes, out var context)) return null;
        try { return bytes[..Math.Min(bytes.Length, limit)].ToArray(); }
        finally { face.ReleaseFontTable(context); }
    }

    public static BitmapSource Render(DirectTextRenderer.RasterKey key, DirectLayout layout, Color color, Color? opaque = null, bool solid = false, bool preserveAdvances = false)
    {
        return RenderMask(key, color, opaque, solid, runs =>
            layout.Native.Draw(0, runs, (float)(key.OriginX / key.ScaleX), (float)(key.OriginY / key.ScaleY)), preserveAdvances);
    }

    [ThreadStatic] private static byte[]? _scratch;

    internal static void ReleaseScratchTarget()
    {
        _scratch = null;
        _alphaScratch = null;
    }

    internal static void WarmScratchTarget() { }

    private static byte[] RasterizeToBuffer(DirectTextRenderer.RasterKey key, Action<Runs> paint, bool preserveAdvances, out int length)
    {
        length = checked(key.Width * key.Height * 4);
        var pixels = length <= 64 * 1024 ? _scratch ??= new byte[64 * 1024] : new byte[length];
        Array.Clear(pixels, 0, length);
        using var runs = new Runs(pixels, key.Width, key.Height, (float)key.ScaleY, (float)key.ScaleX, (float)key.OriginX, preserveAdvances);
        paint(runs);
        return pixels;
    }

    internal static byte[] RenderGrayCoverage(DirectTextRenderer.RasterKey key, DirectLayout layout, byte lum)
    {
        var pixels = RasterizeToBuffer(key, runs =>
            layout.Native.Draw(0, runs, (float)(key.OriginX / key.ScaleX), (float)(key.OriginY / key.ScaleY)), preserveAdvances: false, out _);
        var table = Table(lum);
        int count = checked(key.Width * key.Height);
        var coverage = new byte[count];
        for (int i = 0, p = 0; i < count; i++, p += 4)
            coverage[i] = table[(pixels[p] + pixels[p + 1] + pixels[p + 2]) / 3];
        return coverage;
    }

    internal static double MeasureInkMiddle(DirectTextRenderer.RasterKey key, DirectLayout layout)
    {
        var pixels = RasterizeToBuffer(key, runs =>
            layout.Native.Draw(0, runs, (float)(key.OriginX / key.ScaleX), (float)(key.OriginY / key.ScaleY)), preserveAdvances: false, out _);
        var table = Table(255);
        int width = key.Width, height = key.Height, stride = width * 4;
        int first = -1, last = -1;
        byte upper = 0, lower = 0;
        for (int y = 0; y < height; y++)
        {
            byte coverage = 0;
            int rowStart = y * stride, rowEnd = rowStart + stride;
            for (int i = rowStart; i < rowEnd; i += 4)
            {
                byte c = table[(pixels[i] + pixels[i + 1] + pixels[i + 2]) / 3];
                if (c > coverage) coverage = c;
            }
            if (coverage <= 5) continue;
            if (first < 0) { first = y; upper = coverage; }
            last = y; lower = coverage;
        }
        return first < 0 ? double.NaN : (first + 1 - upper / 255d + last + lower / 255d) / 2;
    }

    private static BitmapSource RenderMask(DirectTextRenderer.RasterKey key, Color color, Color? opaque, bool solid, Action<Runs> paint, bool preserveAdvances = false, TextGlow.Map? glow = null)
    {
#if MEM_BENCH
        long benchT0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
#endif
        var pixels = RasterizeToBuffer(key, paint, preserveAdvances, out int length);

        if (opaque is { } back && key.Request.Style.Size * key.ScaleY <= 48) return Lcd(key, pixels, color, back, solid, glow);
        var table = Table(Gray(color));
        for (int i = 0; i < length; i += 4)
        {
            int coverage = (table[(pixels[i] + pixels[i + 1] + pixels[i + 2]) / 3] * color.A + 127) / 255;
            pixels[i] = (byte)((color.B * coverage + 127) / 255);
            pixels[i + 1] = (byte)((color.G * coverage + 127) / 255);
            pixels[i + 2] = (byte)((color.R * coverage + 127) / 255);
            pixels[i + 3] = (byte)coverage;
        }
        return Image(key, pixels, PixelFormats.Pbgra32);
#if MEM_BENCH
        }
        finally { MemBench.RecordRaster(System.Diagnostics.Stopwatch.GetElapsedTime(benchT0).TotalMilliseconds); }
#endif
    }

    private static BitmapSource Lcd(DirectTextRenderer.RasterKey key, byte[] pixels, Color color, Color ground, bool solid, TextGlow.Map? glow)
    {
        int length = checked(key.Width * key.Height * 4);
        byte[] r = Table(color.R), g = Table(color.G), b = Table(color.B);
        static int Expand5(int v) { v >>= 3; return (v << 3) | (v >> 2); }
        static int Expand6(int v) { v >>= 2; return (v << 2) | (v >> 4); }
        for (int i = 0; i < length; i += 4)
        {
            int cr = (Expand5(r[pixels[i + 2]]) * color.A + 127) / 255, cg = (Expand6(g[pixels[i + 1]]) * color.A + 127) / 255, cb = (Expand5(b[pixels[i]]) * color.A + 127) / 255;
            var back = glow != null && (cr != cg || cg != cb)
                ? glow.At(i / 4 % key.Width + .5, i / 4 / key.Width + .5, ground) : ground;
            int or = (back.R * (255 - cr) + color.R * cr + 127) / 255, og = (back.G * (255 - cg) + color.G * cg + 127) / 255, ob = (back.B * (255 - cb) + color.B * cb + 127) / 255;
            if (solid) { pixels[i + 2] = (byte)or; pixels[i + 1] = (byte)og; pixels[i] = (byte)ob; pixels[i + 3] = 255; continue; }
            int a = Math.Max(cr, Math.Max(cg, cb));
            pixels[i + 2] = (byte)Math.Clamp(or - (back.R * (255 - a) + 127) / 255, 0, a);
            pixels[i + 1] = (byte)Math.Clamp(og - (back.G * (255 - a) + 127) / 255, 0, a);
            pixels[i] = (byte)Math.Clamp(ob - (back.B * (255 - a) + 127) / 255, 0, a);
            pixels[i + 3] = (byte)a;
        }
        return Image(key, pixels, solid ? PixelFormats.Bgr32 : PixelFormats.Pbgra32);
    }

    private static unsafe BitmapSource Image(DirectTextRenderer.RasterKey key, byte[] pixels, System.Windows.Media.PixelFormat format)
    {
        int stride = checked(key.Width * 4);
        fixed (byte* buffer = pixels)
        {
            var image = BitmapSource.Create(key.Width, key.Height, 96 * key.ScaleX, 96 * key.ScaleY, format,
                null, (nint)buffer, checked(stride * key.Height), stride);
            image.Freeze();
            return image;
        }
    }

    private static byte Gray(Color color) => (byte)((color.R * 54 + color.G * 183 + color.B * 19) >> 8);

    private static byte[] Table(byte lum)
    {
        return Tables[lum >> 5];
    }

    private static readonly byte[][] Tables = Enumerable.Range(0, 8).Select(BuildTable).ToArray();

    private static byte[] BuildTable(int bits)
    {
        int srcI = (bits << 5) | (bits << 2) | (bits >> 1);
        const float contrast = 1f;
        static float ToLinear(float v) => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
        static float FromLinear(float v) => v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - 0.055f;
        float src = srcI / 255f, linSrc = ToLinear(src);
        float dst = 1 - src, linDst = ToLinear(dst);
        float adjusted = contrast * linDst;
        var table = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            float raw = i / 255f;
            float a = raw + (1 - raw) * adjusted * raw;
            if (MathF.Abs(src - dst) < 1 / 256f) { table[i] = (byte)MathF.Round(255 * a); continue; }
            float linOut = linSrc * a + (1 - a) * linDst;
            float result = (FromLinear(linOut) - dst) / (src - dst);
            table[i] = (byte)Math.Clamp(MathF.Round(255 * result), 0, 255);
        }
        return table;
    }
}
