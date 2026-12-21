using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EdgeBar.Core;
using Microsoft.Win32;

namespace EdgeBar;

internal sealed class LiquidGlassSurface : IDisposable
{
    private const int Srccopy = 0x00CC0020;
    private const uint SpiGetDeskWallpaper = 0x0073;
    private const int ColorDesktop = 1;
    private const int MaxBufferDim = 900;
    private const int BlurPasses = 3;
    private const int BlurRadiusHalf = 5;

    private IntPtr _memDc;
    private IntPtr _dib;
    private IntPtr _oldObj;
    private IntPtr _dibBits;
    private int _dibW, _dibH;

    private uint[] _scene = [];
    private int _capW, _capH;
    private uint[] _frosted = [];
    private uint[] _blurTemp = [];
    private int _fw, _fh;

    private string? _wallpaperPath;
    private string? _wallpaperStyle;
    private bool _wallpaperTile;
    private int _wpW, _wpH;
    private uint[]? _wallpaperPixels;
    private bool _wallpaperDirty = true;

    private readonly record struct FieldKey(
        int BufW, int BufH, double Width, double Height,
        double Shoulder, double Tl, double Tr, double Bl, double Br, bool TopDocked);

    private struct GlassPixel
    {
        public float D;
        public float Height;
        public float Nx;
        public float Ny;
        public float T;
        public float DispDip;
        public float SpecDip;
        public float Meniscus;
        public float RimFactor;
        public float SubFactor;
    }

    private FieldKey _fieldKey;
    private GlassPixel[] _field = [];
    private int[] _causticIndices = [];

    private uint[] _basePixels = [];
    private WriteableBitmap? _bitmap;
    private int _bufW, _bufH;
    private double _bufDpi = 1;

    private readonly record struct ThemeKey(float Glass, bool Dark, byte Sr, byte Sg, byte Sb, int UserTransparency, bool Expanded);
    private readonly record struct LightKey(int Lx, int Ly);
    private ulong _lastSceneHash;
    private FieldKey _lastRenderedField;
    private ThemeKey _lastThemeKey;
    private LightKey _lastLightKey;
    private bool _hasBase;
    private bool _disposed;

    public WriteableBitmap? Image => _bitmap;

    public void InvalidateWallpaper()
    {
        _wallpaperDirty = true;
        _lastSceneHash = 0;
        _hasBase = false;
    }

    public void ResetCache()
    {
        _lastSceneHash = 0;
        _hasBase = false;
    }

    public bool Update(
        IslandBorder island,
        bool liveCapture,
        double glassStrength,
        bool isDark,
        Color surfaceColor,
        int userTransparency,
        bool expanded,
        Point lightVec,
        Rect monitorBoundsPx,
        bool force = false)
    {
        if (_disposed) return false;
        double w = island.ActualWidth;
        double h = island.ActualHeight;
        if (w < 8 || h < 8 || !double.IsFinite(w) || !double.IsFinite(h)) return false;
        if (PresentationSource.FromVisual(island) is null) return false;

        double dpi = VisualTreeHelper.GetDpi(island).PixelsPerDip;
        if (!(dpi > 0) || !double.IsFinite(dpi)) dpi = 1;

        double targetScale = (w * h <= 30000) ? Math.Min(dpi, 1.5) : 1.0;
        double maxSide = Math.Max(w, h) * targetScale;
        if (maxSide > MaxBufferDim) targetScale *= MaxBufferDim / maxSide;
        int bufW = Math.Clamp((int)Math.Round(w * targetScale), 8, MaxBufferDim);
        int bufH = Math.Clamp((int)Math.Round(h * targetScale), 8, MaxBufferDim);

        Point p00, p10, p01, p11;
        try
        {
            p00 = island.PointToScreen(new Point(0, 0));
            p10 = island.PointToScreen(new Point(w, 0));
            p01 = island.PointToScreen(new Point(0, h));
            p11 = island.PointToScreen(new Point(w, h));
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        double minX = Math.Min(Math.Min(p00.X, p10.X), Math.Min(p01.X, p11.X));
        double maxX = Math.Max(Math.Max(p00.X, p10.X), Math.Max(p01.X, p11.X));
        double minY = Math.Min(Math.Min(p00.Y, p10.Y), Math.Min(p01.Y, p11.Y));
        double maxY = Math.Max(Math.Max(p00.Y, p10.Y), Math.Max(p01.Y, p11.Y));

        int padPx = Math.Max(8, (int)Math.Ceiling(40 * dpi));
        int capX = (int)Math.Floor(minX) - padPx;
        int capY = (int)Math.Floor(minY) - padPx;
        int capW = Math.Clamp((int)Math.Ceiling(maxX) + padPx - capX, 8, 2600);
        int capH = Math.Clamp((int)Math.Ceiling(maxY) + padPx - capY, 8, 2600);

        bool captured = false;
        if (liveCapture)
            captured = CaptureScreen(capX, capY, capW, capH);
        if (!captured)
            CaptureWallpaper(capX, capY, capW, capH, monitorBoundsPx, isDark, surfaceColor);

        var shapeRaw = new GlassShape(
            w, h, island.ShoulderRadius,
            island.CornerRadius.TopLeft, island.CornerRadius.TopRight,
            island.CornerRadius.BottomLeft, island.CornerRadius.BottomRight,
            IslandBorder.IsTopDocked(island.ShoulderRadius, island.CornerRadius)).Normalize();
        var fieldKey = new FieldKey(
            bufW, bufH,
            Math.Round(shapeRaw.Width, 1), Math.Round(shapeRaw.Height, 1),
            Math.Round(shapeRaw.Shoulder, 1),
            Math.Round(shapeRaw.TopLeft, 1), Math.Round(shapeRaw.TopRight, 1),
            Math.Round(shapeRaw.BottomLeft, 1), Math.Round(shapeRaw.BottomRight, 1),
            shapeRaw.TopDocked);

        float glass = (float)Math.Clamp(glassStrength, 0, 1);
        var themeKey = new ThemeKey(
            MathF.Round(glass, 2), isDark,
            surfaceColor.R, surfaceColor.G, surfaceColor.B,
            Math.Clamp(userTransparency, 0, 95), expanded);

        float lx = (float)Math.Clamp(lightVec.X, -1, 1);
        float ly = (float)Math.Clamp(lightVec.Y, -1, 1);
        var lightKey = new LightKey((int)MathF.Round(lx * 100), (int)MathF.Round(ly * 100));

        ulong sceneHash = ComputeSparseHash(_scene, _capW * _capH);
        if (!force && _hasBase && _bitmap is not null
            && sceneHash == _lastSceneHash
            && fieldKey == _lastRenderedField
            && themeKey == _lastThemeKey
            && lightKey == _lastLightKey)
        {
            return false;
        }

        bool sizeChanged = _bitmap is null || _bufW != bufW || _bufH != bufH || Math.Abs(_bufDpi - dpi) > 0.01;
        if (sizeChanged)
        {
            _bufW = bufW;
            _bufH = bufH;
            _bufDpi = dpi;
            _bitmap = new WriteableBitmap(bufW, bufH, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32, null);
            _basePixels = new uint[bufW * bufH];
        }

        bool needBase = force || !_hasBase || sizeChanged
            || sceneHash != _lastSceneHash
            || fieldKey != _lastRenderedField
            || themeKey != _lastThemeKey;

        if (needBase)
        {
            EnsureField(fieldKey, shapeRaw);
            BuildFrosted();

            float oX = (float)(p00.X - capX);
            float oY = (float)(p00.Y - capY);
            float uX = (float)(p10.X - p00.X);
            float uY = (float)(p10.Y - p00.Y);
            float vX = (float)(p01.X - p00.X);
            float vY = (float)(p01.Y - p00.Y);

            float uLen = MathF.Sqrt(uX * uX + uY * uY);
            float vLen = MathF.Sqrt(vX * vX + vY * vY);
            float jUx = uLen > 1e-4f ? uX / uLen : 1f;
            float jUy = uLen > 1e-4f ? uY / uLen : 0f;
            float jVx = vLen > 1e-4f ? vX / vLen : 0f;
            float jVy = vLen > 1e-4f ? vY / vLen : 1f;

            RenderStage1(
                bufW, bufH, (float)dpi,
                oX, oY, uX, uY, vX, vY,
                jUx, jUy, jVx, jVy,
                glass, isDark,
                surfaceColor.R / 255f, surfaceColor.G / 255f, surfaceColor.B / 255f,
                userTransparency, expanded);

            _lastSceneHash = sceneHash;
            _lastRenderedField = fieldKey;
            _lastThemeKey = themeKey;
            _hasBase = true;
        }

        RenderStage2(lx, ly, glass, isDark, writeFullBase: needBase);
        _lastLightKey = lightKey;
        return true;
    }

    private void EnsureField(FieldKey key, GlassShape shape)
    {
        if (_fieldKey == key && _field.Length == key.BufW * key.BufH) return;
        _fieldKey = key;

        int bufW = key.BufW, bufH = key.BufH;
        int count = bufW * bufH;
        if (_field.Length != count) _field = new GlassPixel[count];

        var sdf = new GlassSdf(shape);
        float w = sdf.Width, h = sdf.Height;
        float minHalfDim = MathF.Min(w, h) * 0.5f;
        float bend = 1.0f;
        float invW = w / bufW;
        float invH = h / bufH;

        var caustics = new List<int>(count / 4);
        for (int y = 0; y < bufH; y++)
        {
            float ly = (y + 0.5f) * invH;
            int row = y * bufW;
            for (int x = 0; x < bufW; x++)
            {
                float lx = (x + 0.5f) * invW;
                var s = sdf.Sample(lx, ly);
                float d = s.Distance;
                var lip = LiquidGlassOptics.ComputeLip(MathF.Max(0f, d), minHalfDim, bend);

                float meniscus = 0f;
                float rimFactor = 0f;
                float subFactor = 0f;
                if (d >= -0.5f && d <= lip.Height * 0.72f + 3f)
                {
                    meniscus = LiquidGlassOptics.Band(d - 2.6f, 2.3f);
                    rimFactor = LiquidGlassOptics.Band(d - 0.65f, 0.85f);
                    subFactor = LiquidGlassOptics.Band(d - 1.55f, 2.0f);
                    caustics.Add(row + x);
                }

                _field[row + x] = new GlassPixel
                {
                    D = d,
                    Height = lip.Height,
                    Nx = s.NormalX,
                    Ny = s.NormalY,
                    T = lip.T,
                    DispDip = lip.DispDip,
                    SpecDip = lip.SpecDip,
                    Meniscus = meniscus,
                    RimFactor = rimFactor,
                    SubFactor = subFactor
                };
            }
        }
        _causticIndices = [.. caustics];
    }

    private void RenderStage1(
        int bufW, int bufH, float dpi,
        float oX, float oY, float uX, float uY, float vX, float vY,
        float jUx, float jUy, float jVx, float jVy,
        float glass, bool isDark,
        float sr, float sg, float sb,
        int userTransparency, bool expanded)
    {
        float frostBase = expanded ? 0.84f : 0.72f;
        float coatScale = Math.Clamp(1f - userTransparency / 95f, 0.25f, 1f);
        float invBufW = 1f / bufW;
        float invBufH = 1f / bufH;
        float maxSx = _capW - 1.001f;
        float maxSy = _capH - 1.001f;
        float maxFx = _fw - 1.001f;
        float maxFy = _fh - 1.001f;
        float toFrostX = (float)_fw / _capW;
        float toFrostY = (float)_fh / _capH;
        int total = bufW * bufH;

        for (int idx = 0; idx < total; idx++)
        {
            int y = idx / bufW;
            int x = idx - y * bufW;
            ref readonly var px = ref _field[idx];

            float u = (x + 0.5f) * invBufW;
            float v = (y + 0.5f) * invBufH;
            float sx = oX + u * uX + v * vX;
            float sy = oY + u * uY + v * vY;

            float r, g, b;
            if (px.T <= 0.001f)
            {
                SampleBilinear(_frosted, _fw, _fh, sx * toFrostX, sy * toFrostY, maxFx, maxFy, out float fr, out float fg, out float fb);
                SampleBilinear(_scene, _capW, _capH, sx, sy, maxSx, maxSy, out float cr, out float cg, out float cb);
                r = cr + (fr - cr) * frostBase;
                g = cg + (fg - cg) * frostBase;
                b = cb + (fb - cb) * frostBase;
                (r, g, b) = LiquidGlassOptics.Rich(r, g, b, 1.28f);
            }
            else
            {
                float snx = px.Nx * jUx + px.Ny * jVx;
                float sny = px.Nx * jUy + px.Ny * jVy;
                float dispPx = px.DispDip * dpi * glass;
                float rx = sx - snx * dispPx;
                float ry = sy - sny * dispPx;

                SampleBilinear(_frosted, _fw, _fh, rx * toFrostX, ry * toFrostY, maxFx, maxFy, out float fr, out float fg, out float fb);
                SampleBilinear(_scene, _capW, _capH, rx, ry, maxSx, maxSy, out float cr, out float cg, out float cb);
                float edgeFrost = frostBase * (1f - 0.46f * px.T);
                r = cr + (fr - cr) * edgeFrost;
                g = cg + (fg - cg) * edgeFrost;
                b = cb + (fb - cb) * edgeFrost;

                float specPx = px.SpecDip * dpi * glass;
                if (specPx > 0.2f)
                {
                    SampleBilinear(_scene, _capW, _capH, rx + snx * specPx, ry + sny * specPx, maxSx, maxSy, out float rr, out _, out _);
                    SampleBilinear(_scene, _capW, _capH, rx - snx * specPx, ry - sny * specPx, maxSx, maxSy, out _, out _, out float bb);
                    float mixSpec = px.T * 0.85f * glass;
                    r += (rr - r) * mixSpec;
                    b += (bb - b) * mixSpec;
                }

                (r, g, b) = LiquidGlassOptics.Rich(r, g, b, 1.34f);
            }

            float luma = r * LiquidGlassOptics.LumR + g * LiquidGlassOptics.LumG + b * LiquidGlassOptics.LumB;
            if (isDark)
            {
                float bright = LiquidGlassOptics.Smoothstep(0.24f, 0.92f, luma);
                float dim = 1f - bright * 0.44f;
                r *= dim; g *= dim; b *= dim;
                float coat = 0.26f * coatScale;
                r += (sr - r) * coat;
                g += (sg - g) * coat;
                b += (sb - b) * coat;
            }
            else
            {
                float darkness = 1f - LiquidGlassOptics.Smoothstep(0.05f, 0.55f, luma);
                float coat = (0.14f + 0.16f * darkness) * coatScale;
                r += (sr - r) * coat;
                g += (sg - g) * coat;
                b += (sb - b) * coat;
            }

            if (px.T > 0.001f || px.Meniscus > 0.001f)
            {
                float thickness = 1f - (0.14f * px.T * px.T + 0.15f * px.Meniscus) * glass;
                r *= thickness; g *= thickness; b *= thickness;
            }

            _basePixels[idx] = PackBgra(r, g, b);
        }
    }

    private unsafe void RenderStage2(float lx, float ly, float glass, bool isDark, bool writeFullBase)
    {
        if (_bitmap is null) return;
        var (sunX, sunY) = LiquidGlassOptics.SunDirection(lx, ly);
        float daylight = isDark ? 0.18f : 0.85f;
        const float tr = 0.94f, tg = 0.98f, tb = 1.00f;

        _bitmap.Lock();
        try
        {
            int count = _bufW * _bufH;
            var dst = new Span<uint>(_bitmap.BackBuffer.ToPointer(), count);
            if (writeFullBase)
                _basePixels.AsSpan(0, count).CopyTo(dst);

            int[] indices = _causticIndices;
            for (int i = 0; i < indices.Length; i++)
            {
                int idx = indices[i];
                uint basePx = _basePixels[idx];
                float br = ((basePx >> 16) & 0xFF) * (1f / 255f);
                float bg = ((basePx >> 8) & 0xFF) * (1f / 255f);
                float bb = (basePx & 0xFF) * (1f / 255f);

                ref readonly var f = ref _field[idx];
                var (gr, gg, gb) = LiquidGlassOptics.PerimeterCaustic(f.D, f.Height, f.Nx, f.Ny, sunX, sunY, glass, isDark);

                float thin = MathF.Max(f.RimFactor, f.SubFactor * 0.56f);
                var (r, g, b) = LiquidGlassOptics.Temper(br, bg, bb, gr, gg, gb, tr, tg, tb, daylight, thin);

                if (!isDark)
                {
                    float edge = 1f - (0.105f * f.RimFactor + 0.058f * f.SubFactor) * glass;
                    r *= edge; g *= edge; b *= edge;
                }

                dst[idx] = PackBgra(r, g, b);
            }

            _bitmap.AddDirtyRect(new Int32Rect(0, 0, _bufW, _bufH));
        }
        finally
        {
            _bitmap.Unlock();
        }
    }

    private void BuildFrosted()
    {
        int fw = Math.Max(2, _capW / 2);
        int fh = Math.Max(2, _capH / 2);
        int fCount = fw * fh;
        if (_frosted.Length < fCount) _frosted = new uint[fCount];
        if (_blurTemp.Length < fCount) _blurTemp = new uint[fCount];
        _fw = fw;
        _fh = fh;

        for (int y = 0; y < fh; y++)
        {
            int sy0 = Math.Min(y * 2, _capH - 1);
            int sy1 = Math.Min(sy0 + 1, _capH - 1);
            int row0 = sy0 * _capW;
            int row1 = sy1 * _capW;
            int fRow = y * fw;
            for (int x = 0; x < fw; x++)
            {
                int sx0 = Math.Min(x * 2, _capW - 1);
                int sx1 = Math.Min(sx0 + 1, _capW - 1);
                uint p0 = _scene[row0 + sx0];
                uint p1 = _scene[row0 + sx1];
                uint p2 = _scene[row1 + sx0];
                uint p3 = _scene[row1 + sx1];
                uint r = (((p0 >> 16) & 0xFF) + ((p1 >> 16) & 0xFF) + ((p2 >> 16) & 0xFF) + ((p3 >> 16) & 0xFF)) >> 2;
                uint g = (((p0 >> 8) & 0xFF) + ((p1 >> 8) & 0xFF) + ((p2 >> 8) & 0xFF) + ((p3 >> 8) & 0xFF)) >> 2;
                uint b = ((p0 & 0xFF) + (p1 & 0xFF) + (p2 & 0xFF) + (p3 & 0xFF)) >> 2;
                _frosted[fRow + x] = 0xFF000000u | (r << 16) | (g << 8) | b;
            }
        }

        int radius = Math.Min(BlurRadiusHalf, Math.Max(1, Math.Min(fw, fh) / 2 - 1));
        for (int pass = 0; pass < BlurPasses; pass++)
        {
            BoxBlurH(_frosted, _blurTemp, fw, fh, radius);
            BoxBlurV(_blurTemp, _frosted, fw, fh, radius);
        }
    }

    private static void BoxBlurH(uint[] src, uint[] dst, int w, int h, int radius)
    {
        int window = radius * 2 + 1;
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            uint first = src[row];
            uint last = src[row + w - 1];
            int sr = (int)((first >> 16) & 0xFF) * (radius + 1);
            int sg = (int)((first >> 8) & 0xFF) * (radius + 1);
            int sb = (int)(first & 0xFF) * (radius + 1);
            for (int i = 1; i <= radius; i++)
            {
                uint p = src[row + Math.Min(i, w - 1)];
                sr += (int)((p >> 16) & 0xFF);
                sg += (int)((p >> 8) & 0xFF);
                sb += (int)(p & 0xFF);
            }

            for (int x = 0; x < w; x++)
            {
                dst[row + x] = 0xFF000000u
                    | ((uint)(sr / window) << 16)
                    | ((uint)(sg / window) << 8)
                    | (uint)(sb / window);

                uint addP = x + radius + 1 < w ? src[row + x + radius + 1] : last;
                uint remP = x - radius >= 0 ? src[row + x - radius] : first;
                sr += (int)((addP >> 16) & 0xFF) - (int)((remP >> 16) & 0xFF);
                sg += (int)((addP >> 8) & 0xFF) - (int)((remP >> 8) & 0xFF);
                sb += (int)(addP & 0xFF) - (int)(remP & 0xFF);
            }
        }
    }

    private static void BoxBlurV(uint[] src, uint[] dst, int w, int h, int radius)
    {
        int window = radius * 2 + 1;
        int lastRow = (h - 1) * w;
        for (int x = 0; x < w; x++)
        {
            uint first = src[x];
            uint last = src[lastRow + x];
            int sr = (int)((first >> 16) & 0xFF) * (radius + 1);
            int sg = (int)((first >> 8) & 0xFF) * (radius + 1);
            int sb = (int)(first & 0xFF) * (radius + 1);
            for (int i = 1; i <= radius; i++)
            {
                uint p = src[Math.Min(i, h - 1) * w + x];
                sr += (int)((p >> 16) & 0xFF);
                sg += (int)((p >> 8) & 0xFF);
                sb += (int)(p & 0xFF);
            }

            for (int y = 0; y < h; y++)
            {
                dst[y * w + x] = 0xFF000000u
                    | ((uint)(sr / window) << 16)
                    | ((uint)(sg / window) << 8)
                    | (uint)(sb / window);

                uint addP = y + radius + 1 < h ? src[(y + radius + 1) * w + x] : last;
                uint remP = y - radius >= 0 ? src[(y - radius) * w + x] : first;
                sr += (int)((addP >> 16) & 0xFF) - (int)((remP >> 16) & 0xFF);
                sg += (int)((addP >> 8) & 0xFF) - (int)((remP >> 8) & 0xFF);
                sb += (int)(addP & 0xFF) - (int)(remP & 0xFF);
            }
        }
    }

    private static void SampleBilinear(
        uint[] buf, int w, int h, float x, float y, float maxX, float maxY,
        out float r, out float g, out float b)
    {
        float cx = Math.Clamp(x, 0f, maxX);
        float cy = Math.Clamp(y, 0f, maxY);
        int x0 = (int)cx;
        int y0 = (int)cy;
        float fx = cx - x0;
        float fy = cy - y0;
        int x1 = x0 + 1 < w ? x0 + 1 : x0;
        int y1 = y0 + 1 < h ? y0 + 1 : y0;

        int row0 = y0 * w;
        int row1 = y1 * w;
        uint p00 = buf[row0 + x0];
        uint p10 = buf[row0 + x1];
        uint p01 = buf[row1 + x0];
        uint p11 = buf[row1 + x1];

        float w00 = (1f - fx) * (1f - fy);
        float w10 = fx * (1f - fy);
        float w01 = (1f - fx) * fy;
        float w11 = fx * fy;

        const float inv = 1f / 255f;
        r = (((p00 >> 16) & 0xFF) * w00 + ((p10 >> 16) & 0xFF) * w10 + ((p01 >> 16) & 0xFF) * w01 + ((p11 >> 16) & 0xFF) * w11) * inv;
        g = (((p00 >> 8) & 0xFF) * w00 + ((p10 >> 8) & 0xFF) * w10 + ((p01 >> 8) & 0xFF) * w01 + ((p11 >> 8) & 0xFF) * w11) * inv;
        b = ((p00 & 0xFF) * w00 + (p10 & 0xFF) * w10 + (p01 & 0xFF) * w01 + (p11 & 0xFF) * w11) * inv;
    }

    private static uint PackBgra(float r, float g, float b)
    {
        uint ri = (uint)Math.Clamp((int)(r * 255f + 0.5f), 0, 255);
        uint gi = (uint)Math.Clamp((int)(g * 255f + 0.5f), 0, 255);
        uint bi = (uint)Math.Clamp((int)(b * 255f + 0.5f), 0, 255);
        return 0xFF000000u | (ri << 16) | (gi << 8) | bi;
    }

    private static ulong ComputeSparseHash(uint[] pixels, int count)
    {
        if (count <= 0 || pixels.Length < count) return 0;
        const ulong offset = 14695981039346656037ul;
        const ulong prime = 1099511628211ul;
        ulong hash = offset;
        int step = Math.Max(1, count / 64);
        for (int i = 0; i < count; i += step)
        {
            hash ^= pixels[i];
            hash *= prime;
        }
        hash ^= (uint)count;
        hash *= prime;
        return hash;
    }

    private bool CaptureScreen(int srcX, int srcY, int width, int height)
    {
        EnsureCaptureSurface(width, height);
        if (_memDc == IntPtr.Zero || _dibBits == IntPtr.Zero) return false;

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return false;
        try
        {
            if (!BitBlt(_memDc, 0, 0, width, height, screenDc, srcX, srcY, Srccopy))
                return false;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }

        int count = width * height;
        if (_scene.Length < count) _scene = new uint[count];
        _capW = width;
        _capH = height;
        unsafe
        {
            new ReadOnlySpan<uint>(_dibBits.ToPointer(), count).CopyTo(_scene.AsSpan(0, count));
        }
        return true;
    }

    private void EnsureCaptureSurface(int width, int height)
    {
        if (_memDc != IntPtr.Zero && _dib != IntPtr.Zero && width <= _dibW && height <= _dibH)
            return;

        ReleaseGdi();
        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return;
        try
        {
            _memDc = CreateCompatibleDC(screenDc);
            if (_memDc == IntPtr.Zero) return;
            var bi = new BITMAPINFOHEADER
            {
                Size = Marshal.SizeOf<BITMAPINFOHEADER>(),
                Width = width,
                Height = -height,
                Planes = 1,
                BitCount = 32,
                Compression = 0
            };
            _dib = CreateDIBSection(screenDc, ref bi, 0, out _dibBits, IntPtr.Zero, 0);
            if (_dib == IntPtr.Zero || _dibBits == IntPtr.Zero)
            {
                ReleaseGdi();
                return;
            }
            _oldObj = SelectObject(_memDc, _dib);
            _dibW = width;
            _dibH = height;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private void CaptureWallpaper(int capX, int capY, int capW, int capH, Rect monitorBoundsPx, bool isDark, Color surfaceColor)
    {
        int count = capW * capH;
        if (_scene.Length < count) _scene = new uint[count];
        _capW = capW;
        _capH = capH;

        int monW = Math.Max(64, (int)Math.Round(monitorBoundsPx.Width > 0 ? monitorBoundsPx.Width : 1920));
        int monH = Math.Max(64, (int)Math.Round(monitorBoundsPx.Height > 0 ? monitorBoundsPx.Height : 1080));
        EnsureWallpaperLoaded(monW, monH, isDark, surfaceColor);

        if (_wallpaperPixels is null || _wpW <= 0 || _wpH <= 0)
        {
            uint solid = GetDesktopSolidColor(isDark, surfaceColor);
            _scene.AsSpan(0, count).Fill(solid);
            return;
        }

        int originX = (int)Math.Round(monitorBoundsPx.X);
        int originY = (int)Math.Round(monitorBoundsPx.Y);
        for (int y = 0; y < capH; y++)
        {
            int wy = Math.Clamp(capY + y - originY, 0, _wpH - 1);
            int wRow = wy * _wpW;
            int dRow = y * capW;
            for (int x = 0; x < capW; x++)
            {
                int wx = Math.Clamp(capX + x - originX, 0, _wpW - 1);
                _scene[dRow + x] = _wallpaperPixels[wRow + wx];
            }
        }
    }

    private void EnsureWallpaperLoaded(int monW, int monH, bool isDark, Color surfaceColor)
    {
        if (!_wallpaperDirty && _wallpaperPixels is not null && _wpW == monW && _wpH == monH)
            return;

        _wallpaperDirty = false;
        _wpW = monW;
        _wpH = monH;

        string path = ReadWallpaperPath();
        string style = "10";
        bool tile = false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            if (key is not null)
            {
                style = key.GetValue("WallpaperStyle")?.ToString() ?? "10";
                tile = key.GetValue("TileWallpaper")?.ToString() == "1";
            }
        }
        catch {  }

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            _wallpaperPixels = null;
            _wallpaperPath = null;
            return;
        }

        if (path == _wallpaperPath && style == _wallpaperStyle && tile == _wallpaperTile
            && _wallpaperPixels is not null && _wallpaperPixels.Length == monW * monH)
            return;

        try
        {
            var src = new BitmapImage();
            src.BeginInit();
            src.CacheOption = BitmapCacheOption.OnLoad;
            src.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            src.UriSource = new Uri(path, UriKind.Absolute);
            src.DecodePixelWidth = Math.Min(monW, 1920);
            src.EndInit();
            src.Freeze();

            BitmapSource converted = src.Format == PixelFormats.Bgra32 || src.Format == PixelFormats.Pbgra32
                ? src
                : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            int sw = converted.PixelWidth, sh = converted.PixelHeight;
            if (sw <= 0 || sh <= 0) { _wallpaperPixels = null; return; }

            var srcPixels = new uint[sw * sh];
            converted.CopyPixels(srcPixels, sw * 4, 0);

            uint bg = GetDesktopSolidColor(isDark, surfaceColor);
            var dst = new uint[monW * monH];
            if (tile)
            {
                for (int y = 0; y < monH; y++)
                {
                    int sy = y % sh;
                    for (int x = 0; x < monW; x++)
                        dst[y * monW + x] = srcPixels[sy * sw + (x % sw)];
                }
            }
            else if (style == "0")
            {
                dst.AsSpan().Fill(bg);
                int ox = (monW - sw) / 2, oy = (monH - sh) / 2;
                for (int y = 0; y < monH; y++)
                {
                    int sy = y - oy;
                    if ((uint)sy >= (uint)sh) continue;
                    for (int x = 0; x < monW; x++)
                    {
                        int sx = x - ox;
                        if ((uint)sx < (uint)sw) dst[y * monW + x] = srcPixels[sy * sw + sx];
                    }
                }
            }
            else if (style == "2")
            {
                for (int y = 0; y < monH; y++)
                {
                    int sy = Math.Clamp((int)((long)y * sh / monH), 0, sh - 1);
                    for (int x = 0; x < monW; x++)
                    {
                        int sx = Math.Clamp((int)((long)x * sw / monW), 0, sw - 1);
                        dst[y * monW + x] = srcPixels[sy * sw + sx];
                    }
                }
            }
            else if (style == "6")
            {
                dst.AsSpan().Fill(bg);
                double scale = Math.Min((double)monW / sw, (double)monH / sh);
                int dw = Math.Max(1, (int)Math.Round(sw * scale));
                int dh = Math.Max(1, (int)Math.Round(sh * scale));
                int ox = (monW - dw) / 2, oy = (monH - dh) / 2;
                for (int y = 0; y < dh; y++)
                {
                    int dy = y + oy;
                    if ((uint)dy >= (uint)monH) continue;
                    int sy = Math.Clamp((int)((long)y * sh / dh), 0, sh - 1);
                    for (int x = 0; x < dw; x++)
                    {
                        int dx = x + ox;
                        if ((uint)dx >= (uint)monW) continue;
                        int sx = Math.Clamp((int)((long)x * sw / dw), 0, sw - 1);
                        dst[dy * monW + dx] = srcPixels[sy * sw + sx];
                    }
                }
            }
            else
            {
                double scale = Math.Max((double)monW / sw, (double)monH / sh);
                double cropW = monW / scale;
                double cropH = monH / scale;
                double ox = (sw - cropW) * 0.5;
                double oy = (sh - cropH) * 0.5;
                for (int y = 0; y < monH; y++)
                {
                    int sy = Math.Clamp((int)(oy + y * cropH / monH), 0, sh - 1);
                    for (int x = 0; x < monW; x++)
                    {
                        int sx = Math.Clamp((int)(ox + x * cropW / monW), 0, sw - 1);
                        dst[y * monW + x] = srcPixels[sy * sw + sx];
                    }
                }
            }

            _wallpaperPixels = dst;
            _wallpaperPath = path;
            _wallpaperStyle = style;
            _wallpaperTile = tile;
        }
        catch
        {
            _wallpaperPixels = null;
        }
    }

    private static string ReadWallpaperPath()
    {
        var buffer = new char[260];
        if (!SystemParametersInfo(SpiGetDeskWallpaper, buffer.Length, buffer, 0))
            return "";
        int end = Array.IndexOf(buffer, '\0');
        return end >= 0 ? new string(buffer, 0, end) : new string(buffer);
    }

    private static uint GetDesktopSolidColor(bool isDark, Color surfaceColor)
    {
        uint colorRef = GetSysColor(ColorDesktop);
        byte r = (byte)(colorRef & 0xFF);
        byte g = (byte)((colorRef >> 8) & 0xFF);
        byte b = (byte)((colorRef >> 16) & 0xFF);
        if (r == 0 && g == 0 && b == 0)
            return isDark ? 0xFF0E1B2Eu : PackBgra(surfaceColor.R / 255f, surfaceColor.G / 255f, surfaceColor.B / 255f);
        return 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
    }

    private void ReleaseGdi()
    {
        if (_memDc != IntPtr.Zero)
        {
            if (_oldObj != IntPtr.Zero) { SelectObject(_memDc, _oldObj); _oldObj = IntPtr.Zero; }
            if (_dib != IntPtr.Zero) { DeleteObject(_dib); _dib = IntPtr.Zero; }
            DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
        }
        else if (_dib != IntPtr.Zero)
        {
            DeleteObject(_dib);
            _dib = IntPtr.Zero;
        }
        _dibBits = IntPtr.Zero;
        _dibW = _dibH = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseGdi();
        _wallpaperPixels = null;
        _bitmap = null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    [DllImport("user32")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
    [DllImport("gdi32")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("gdi32")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32")] private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int width, int height, IntPtr hdcSrc, int xSrc, int ySrc, int rop);
    [DllImport("user32", EntryPoint = "SystemParametersInfoW", CharSet = CharSet.Unicode)]
    private static extern bool SystemParametersInfo(uint uiAction, int uiParam, char[] pvParam, uint fWinIni);
    [DllImport("user32")] private static extern uint GetSysColor(int nIndex);
}
