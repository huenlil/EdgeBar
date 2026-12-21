using System;

namespace EdgeBar.Core;

public readonly record struct GlassShape(
    double Width,
    double Height,
    double Shoulder,
    double TopLeft,
    double TopRight,
    double BottomLeft,
    double BottomRight,
    bool TopDocked)
{
    public GlassShape Normalize()
    {
        double w = Math.Max(0, Width);
        double h = Math.Max(0, Height);
        if (w <= 0 || h <= 0) return new(0, 0, 0, 0, 0, 0, 0, TopDocked);

        double shoulder = Math.Clamp(Shoulder, 0, Math.Min(w / 4, h / 2));
        double depth = shoulder * (7d / 16);
        double left = shoulder, right = w - shoulder;
        double limit = Math.Max(0, Math.Min(shoulder > 0 ? Math.Min(h - depth, h / 2) : h / 2, (right - left) / 2));
        double bl = Math.Clamp(BottomLeft, 0, limit);
        double br = Math.Clamp(BottomRight, 0, limit);
        double tl = shoulder > 0 ? 0 : Math.Clamp(TopLeft, 0, Math.Min(w, h) / 2);
        double tr = shoulder > 0 ? 0 : Math.Clamp(TopRight, 0, Math.Min(w, h) / 2);
        bool topDocked = TopDocked || shoulder > 0 || (tl <= 0 && tr <= 0);
        return new(w, h, shoulder, tl, tr, bl, br, topDocked);
    }
}

public readonly record struct SdfSample(float Distance, float NormalX, float NormalY);

public readonly record struct LipMetrics(float Height, float Travel, float T, float Roll, float DispDip, float SpecDip);

public sealed class GlassSdf
{
    private const int ShoulderSamplesPerCubic = 16;
    public GlassShape Shape { get; }
    public float Width { get; }
    public float Height { get; }
    public float Shoulder { get; }
    public float Depth { get; }
    public float Left { get; }
    public float Right { get; }
    public float TopLeft { get; }
    public float TopRight { get; }
    public float BottomLeft { get; }
    public float BottomRight { get; }
    public bool TopDocked { get; }

    private readonly (float X, float Y)[] _leftCurve;
    private readonly (float X, float Y)[] _rightCurve;

    public GlassSdf(GlassShape shape)
    {
        var n = shape.Normalize();
        Shape = n;
        Width = (float)n.Width;
        Height = (float)n.Height;
        Shoulder = (float)n.Shoulder;
        Depth = Shoulder * (7f / 16f);
        Left = Shoulder;
        Right = Width - Shoulder;
        TopLeft = (float)n.TopLeft;
        TopRight = (float)n.TopRight;
        BottomLeft = (float)n.BottomLeft;
        BottomRight = (float)n.BottomRight;
        TopDocked = n.TopDocked;

        if (Shoulder > 0)
        {
            _rightCurve = BuildRightShoulder(Width, Shoulder, Depth);
            _leftCurve = BuildLeftShoulder(Shoulder, Depth);
        }
        else
        {
            _rightCurve = [];
            _leftCurve = [];
        }
    }

    public SdfSample Sample(float x, float y)
    {
        if (Width <= 0 || Height <= 0) return new(0, 0, 1);
        if (Shoulder > 0) return SampleNotch(x, y);
        return SampleRoundedRect(x, y);
    }

    private SdfSample SampleRoundedRect(float x, float y)
    {
        float halfW = Width * 0.5f;
        float halfH = Height * 0.5f;
        float px = x - halfW;
        float py = y - halfH;

        float sx = px < 0 ? -1f : 1f;
        float sy = py < 0 ? -1f : 1f;

        if (TopDocked)
        {
            float r = px < 0 ? BottomLeft : BottomRight;
            float ax = MathF.Abs(px);
            float dx = ax - halfW;
            float dy = y - Height;

            if (y > Height - r && ax > halfW - r && r > 0)
            {
                float cx = ax - (halfW - r);
                float cy = y - (Height - r);
                float len = MathF.Sqrt(cx * cx + cy * cy);
                float d = r - len;
                if (len > 1e-5f)
                    return new(d, (cx / len) * sx, cy / len);
                return new(d, sx * 0.70710677f, 0.70710677f);
            }

            float dLeft = x;
            float dRight = Width - x;
            float dBottom = Height - y;
            if (dx > 0 || dy > 0)
            {
                float ox = MathF.Max(dx, 0f);
                float oy = MathF.Max(dy, 0f);
                float len = MathF.Sqrt(ox * ox + oy * oy);
                if (len > 1e-5f)
                    return new(-len, (ox / len) * sx, oy / len);
            }

            float best = dLeft;
            float nx = -1f, ny = 0f;
            if (dRight < best) { best = dRight; nx = 1f; ny = 0f; }
            if (dBottom < best) { best = dBottom; nx = 0f; ny = 1f; }
            return new(best, nx, ny);
        }

        float rad = py < 0
            ? (px < 0 ? TopLeft : TopRight)
            : (px < 0 ? BottomLeft : BottomRight);
        float qx = MathF.Abs(px) - (halfW - rad);
        float qy = MathF.Abs(py) - (halfH - rad);
        float mx = MathF.Max(qx, 0f);
        float my = MathF.Max(qy, 0f);
        float outsideLen = MathF.Sqrt(mx * mx + my * my);
        float insideMax = MathF.Min(MathF.Max(qx, qy), 0f);
        float signedOutside = outsideLen + insideMax - rad;
        float dist = -signedOutside;

        if (outsideLen > 1e-5f)
            return new(dist, (mx / outsideLen) * sx, (my / outsideLen) * sy);

        if (qx > qy)
            return new(dist, sx, 0f);
        return new(dist, 0f, sy);
    }

    private SdfSample SampleNotch(float x, float y)
    {
        float halfW = Width * 0.5f;
        bool onRight = x >= halfW;

        float bodyDist;
        float bnx, bny;
        if (!onRight && y >= Height - BottomLeft && x <= Left + BottomLeft && BottomLeft > 0)
        {
            float cx = x - (Left + BottomLeft);
            float cy = y - (Height - BottomLeft);
            float len = MathF.Sqrt(cx * cx + cy * cy);
            bodyDist = BottomLeft - len;
            if (len > 1e-5f) { bnx = cx / len; bny = cy / len; }
            else { bnx = -0.70710677f; bny = 0.70710677f; }
        }
        else if (onRight && y >= Height - BottomRight && x >= Right - BottomRight && BottomRight > 0)
        {
            float cx = x - (Right - BottomRight);
            float cy = y - (Height - BottomRight);
            float len = MathF.Sqrt(cx * cx + cy * cy);
            bodyDist = BottomRight - len;
            if (len > 1e-5f) { bnx = cx / len; bny = cy / len; }
            else { bnx = 0.70710677f; bny = 0.70710677f; }
        }
        else
        {
            float dLeft = x - Left;
            float dRight = Right - x;
            float dBottom = Height - y;
            bodyDist = dLeft; bnx = -1f; bny = 0f;
            if (dRight < bodyDist) { bodyDist = dRight; bnx = 1f; bny = 0f; }
            if (dBottom < bodyDist) { bodyDist = dBottom; bnx = 0f; bny = 1f; }
        }

        if (y >= Depth && (x >= Left && x <= Right))
        {
            float minShoulderYGap = y - Depth;
            if (minShoulderYGap > MathF.Max(bodyDist, 0f) + 2f || (x - Left > 28f && Right - x > 28f))
                return new(bodyDist, bnx, bny);
        }

        var curve = onRight ? _rightCurve : _leftCurve;
        ClosestOnPolyline(curve, x, y, out float sqDist, out float qx, out float qy, out float segNx, out float segNy);
        float cDist = MathF.Sqrt(sqDist);

        bool insideShoulderX = true;
        if (y < Depth)
        {
            if (y < 0f)
            {
                insideShoulderX = false;
            }
            else if (onRight)
            {
                insideShoulderX = x <= SampleShoulderX(curve, y, onRight: true);
            }
            else
            {
                insideShoulderX = x >= SampleShoulderX(curve, y, onRight: false);
            }
        }

        float cnx, cny;
        if (cDist > 1e-4f)
        {
            float inv = 1f / cDist;
            float vx = (x - qx) * inv;
            float vy = (y - qy) * inv;
            bool inside = y >= Depth ? (x >= Left && x <= Right && y <= Height) : insideShoulderX;
            cnx = inside ? -vx : vx;
            cny = inside ? -vy : vy;
        }
        else
        {
            cnx = segNx;
            cny = segNy;
        }

        if (y < Depth)
        {
            float signedCurve = insideShoulderX ? cDist : -cDist;
            float dBottom = Height - y;
            if (insideShoulderX && dBottom < signedCurve)
                return new(dBottom, 0f, 1f);
            return new(signedCurve, cnx, cny);
        }

        float bodyAbs = MathF.Abs(bodyDist);
        if (bodyDist >= 0f && x >= Left && x <= Right && y <= Height)
        {
            if (cDist < bodyAbs)
                return new(cDist, cnx, cny);
            return new(bodyDist, bnx, bny);
        }

        return new(bodyDist, bnx, bny);
    }

    private static float SampleShoulderX((float X, float Y)[] curve, float y, bool onRight)
    {
        if (onRight)
        {
            if (y <= curve[0].Y) return curve[0].X;
            for (int i = 0; i + 1 < curve.Length; i++)
            {
                var a = curve[i];
                var b = curve[i + 1];
                if (y <= b.Y)
                {
                    float dy = b.Y - a.Y;
                    float t = dy > 1e-6f ? (y - a.Y) / dy : 0f;
                    return a.X + (b.X - a.X) * t;
                }
            }
            return curve[^1].X;
        }

        if (y >= curve[0].Y) return curve[0].X;
        for (int i = 0; i + 1 < curve.Length; i++)
        {
            var a = curve[i];
            var b = curve[i + 1];
            if (y >= b.Y)
            {
                float dy = a.Y - b.Y;
                float t = dy > 1e-6f ? (a.Y - y) / dy : 0f;
                return a.X + (b.X - a.X) * t;
            }
        }
        return curve[^1].X;
    }

    private static void ClosestOnPolyline((float X, float Y)[] pts, float px, float py,
        out float bestSq, out float bestX, out float bestY, out float bestNx, out float bestNy)
    {
        bestSq = float.MaxValue;
        bestX = pts[0].X;
        bestY = pts[0].Y;
        bestNx = 0f;
        bestNy = 1f;

        for (int i = 0; i + 1 < pts.Length; i++)
        {
            float ax = pts[i].X, ay = pts[i].Y;
            float bx = pts[i + 1].X, by = pts[i + 1].Y;
            float abx = bx - ax, aby = by - ay;
            float abSq = abx * abx + aby * aby;
            float t = abSq > 1e-9f ? Math.Clamp(((px - ax) * abx + (py - ay) * aby) / abSq, 0f, 1f) : 0f;
            float qx = ax + abx * t;
            float qy = ay + aby * t;
            float dx = px - qx, dy = py - qy;
            float sq = dx * dx + dy * dy;
            if (sq < bestSq)
            {
                bestSq = sq;
                bestX = qx;
                bestY = qy;
                float len = MathF.Sqrt(abSq);
                if (len > 1e-5f)
                {
                    bestNx = aby / len;
                    bestNy = -abx / len;
                }
            }
        }
    }

    private static (float X, float Y)[] BuildRightShoulder(float w, float s, float depth)
    {
        float right = w - s;
        var pts = new (float X, float Y)[ShoulderSamplesPerCubic * 2 + 1];
        int idx = 0;
        for (int i = 0; i <= ShoulderSamplesPerCubic; i++)
        {
            float t = (float)i / ShoulderSamplesPerCubic;
            pts[idx++] = Cubic(w, 0, w - s * 0.28f, 0, w - s * 0.64f, 0, w - s * 0.82f, depth * 0.18f, t);
        }
        for (int i = 1; i <= ShoulderSamplesPerCubic; i++)
        {
            float t = (float)i / ShoulderSamplesPerCubic;
            pts[idx++] = Cubic(w - s * 0.82f, depth * 0.18f, right, depth * 0.36f, right, depth * 0.72f, right, depth, t);
        }
        return pts;
    }

    private static (float X, float Y)[] BuildLeftShoulder(float s, float depth)
    {
        float left = s;
        var pts = new (float X, float Y)[ShoulderSamplesPerCubic * 2 + 1];
        int idx = 0;
        for (int i = 0; i <= ShoulderSamplesPerCubic; i++)
        {
            float t = (float)i / ShoulderSamplesPerCubic;
            pts[idx++] = Cubic(left, depth, left, depth * 0.72f, left, depth * 0.36f, s * 0.82f, depth * 0.18f, t);
        }
        for (int i = 1; i <= ShoulderSamplesPerCubic; i++)
        {
            float t = (float)i / ShoulderSamplesPerCubic;
            pts[idx++] = Cubic(s * 0.82f, depth * 0.18f, s * 0.64f, 0, s * 0.28f, 0, 0, 0, t);
        }
        return pts;
    }

    private static (float X, float Y) Cubic(
        float x0, float y0, float x1, float y1,
        float x2, float y2, float x3, float y3, float t)
    {
        float u = 1f - t;
        float u2 = u * u, u3 = u2 * u;
        float t2 = t * t, t3 = t2 * t;
        return (
            u3 * x0 + 3f * u2 * t * x1 + 3f * u * t2 * x2 + t3 * x3,
            u3 * y0 + 3f * u2 * t * y1 + 3f * u * t2 * y2 + t3 * y3);
    }
}

public static class LiquidGlassOptics
{
    public const float LumR = 0.2126f;
    public const float LumG = 0.7152f;
    public const float LumB = 0.0722f;

    public static float Band(float x, float w)
    {
        float r = x / w;
        return MathF.Exp(-r * r);
    }

    public static float Smoothstep(float e0, float e1, float x)
    {
        float t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    public static LipMetrics ComputeLip(float d, float minHalfDim, float bend = 1f)
    {
        float height = Math.Clamp(MathF.Min(minHalfDim * 0.58f, 22f), 5f, MathF.Max(5f, minHalfDim));
        float travel = Math.Clamp(MathF.Min(minHalfDim * 0.86f, 36f), 6f, 36f);
        if (d >= height || d < 0f) return new(height, travel, 0f, 0f, 0f, 0f);

        float t = Math.Clamp(1f - d / height, 0f, 1f);
        float arc = t * (1f + 0.42f * (1f - t));
        float roll = 1f - MathF.Sqrt(MathF.Max(0f, 1f - arc * arc));
        float dispDip = bend * travel * roll;
        float specDip = bend * roll * (2.6f + 1.8f * Smoothstep(24f, 60f, minHalfDim));
        return new(height, travel, t, roll, dispDip, specDip);
    }

    public static (float R, float G, float B) Rich(float r, float g, float b, float k)
    {
        float y = r * LumR + g * LumG + b * LumB;
        float vr = r - y, vg = g - y, vb = b - y;
        float minV = MathF.Min(0f, MathF.Min(vr, MathF.Min(vg, vb)));
        float maxV = MathF.Max(0f, MathF.Max(vr, MathF.Max(vg, vb)));
        float headroom = MathF.Min(
            y / (0.0001f - minV),
            (1f - y) / (0.0001f + maxV));
        float gain = MathF.Min(k, MathF.Max(1f, headroom));
        return (
            Math.Clamp(y + vr * gain, 0f, 1f),
            Math.Clamp(y + vg * gain, 0f, 1f),
            Math.Clamp(y + vb * gain, 0f, 1f));
    }

    public static (float R, float G, float B) Temper(
        float br, float bg, float bb,
        float gr, float gg, float gb,
        float tr, float tg, float tb,
        float daylight, float thin, float faint = 0f)
    {
        float energy = MathF.Max(0f, gr * LumR + gg * LumG + gb * LumB);
        if (energy <= 1e-6f) return (br, bg, bb);

        float peak = Lerp(0.563f, 0.317f, faint) + Lerp(0.24f, 0.187f, faint) * daylight;
        float lobe = Lerp(Lerp(0.395f, 0.16f, faint), 1f, thin);
        float intensity = (1f - MathF.Exp(-energy * Lerp(1.41f, 1.23f, faint))) * peak * lobe;
        float sr = tr + 0.13f * (gr - energy);
        float sg = tg + 0.13f * (gg - energy);
        float sb = tb + 0.13f * (gb - energy);
        return (
            Math.Clamp(br + MathF.Max(0f, 1f - br) * intensity * sr, 0f, 1f),
            Math.Clamp(bg + MathF.Max(0f, 1f - bg) * intensity * sg, 0f, 1f),
            Math.Clamp(bb + MathF.Max(0f, 1f - bb) * intensity * sb, 0f, 1f));
    }

    public static (float SunX, float SunY) SunDirection(float lightX, float lightY)
    {
        float sx = -0.69f + Math.Clamp(lightX, -1f, 1f) * 0.55f;
        float sy = -0.74f + Math.Clamp(lightY, -1f, 1f) * 0.55f;
        float len = MathF.Sqrt(sx * sx + sy * sy);
        if (len < 1e-5f) return (-0.6819f, -0.7314f);
        return (sx / len, sy / len);
    }

    public static (float R, float G, float B) PerimeterCaustic(
        float d, float height, float nx, float ny,
        float sunX, float sunY, float glassStrength, bool dark)
    {
        if (glassStrength <= 0f || d < -0.5f || d > height * 0.72f + 3f)
            return (0f, 0f, 0f);

        float cosine = nx * sunX + ny * sunY;
        float alignment = MathF.Abs(cosine);
        float head = MathF.Max(cosine, 0f);
        float tail = MathF.Max(-cosine, 0f);

        float rim = Band(d - 0.65f, 0.85f);
        float sub = Band(d - 1.55f, 2.0f);
        float line1 = Band(d - 1.35f, 0.85f);
        float line2 = Band(d - height * 0.24f, 0.9f + 0.035f * height);
        float exitHalo = Band(d - 3.6f, 2.2f);

        float h2 = head * head;
        float entry = h2 * h2 * head;
        float t2 = tail * tail;
        float t4 = t2 * t2;
        float exitLight = t4 * t4 * tail;
        float a2 = alignment * alignment;
        float facet = a2 * a2;

        float rimBoost = dark ? 1.0f : 1.12f;
        float whiteRim = (rim * (0.08f + 0.78f * facet) + sub * (0.04f + 0.22f * h2 + 0.07f * tail)) * rimBoost;
        float entryLine = line1 * (0.68f * entry + 0.14f * exitLight) * rimBoost;
        float coolExit = (line2 * (0.58f * exitLight + 0.10f * entry) + exitHalo * 0.18f * tail) * rimBoost;

        float r = (whiteRim * 0.95f + entryLine * 1.00f + coolExit * 0.72f) * glassStrength;
        float g = (whiteRim * 0.98f + entryLine * 0.99f + coolExit * 0.89f) * glassStrength;
        float b = (whiteRim * 1.00f + entryLine * 0.96f + coolExit * 1.00f) * glassStrength;
        return (r, g, b);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
