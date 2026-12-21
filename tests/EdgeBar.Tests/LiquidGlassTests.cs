using System;
using EdgeBar.Core;

internal static class LiquidGlassTests
{
    public static void Run(Action<string, bool> check)
    {
        // 1. Capsule / RoundedRect SDF
        var capsule = new GlassShape(200, 40, 0, 20, 20, 20, 20, TopDocked: false);
        var sdf = new GlassSdf(capsule);

        var center = sdf.Sample(100, 20);
        check("LiquidGlass capsule center inside d≈20", Math.Abs(center.Distance - 20f) < 0.05f);

        var leftEdge = sdf.Sample(0, 20);
        check("LiquidGlass capsule left boundary |d|<0.05", Math.Abs(leftEdge.Distance) < 0.05f);
        check("LiquidGlass capsule left normal (-1,0)", leftEdge.NormalX < -0.99f && Math.Abs(leftEdge.NormalY) < 0.05f);

        var rightEdge = sdf.Sample(200, 20);
        check("LiquidGlass capsule right boundary |d|<0.05", Math.Abs(rightEdge.Distance) < 0.05f);
        check("LiquidGlass capsule right normal (+1,0)", rightEdge.NormalX > 0.99f && Math.Abs(rightEdge.NormalY) < 0.05f);

        var topEdge = sdf.Sample(100, 0);
        check("LiquidGlass capsule top boundary |d|<0.05", Math.Abs(topEdge.Distance) < 0.05f);
        check("LiquidGlass capsule top normal (0,-1)", topEdge.NormalY < -0.99f && Math.Abs(topEdge.NormalX) < 0.05f);

        var bottomEdge = sdf.Sample(100, 40);
        check("LiquidGlass capsule bottom boundary |d|<0.05", Math.Abs(bottomEdge.Distance) < 0.05f);
        check("LiquidGlass capsule bottom normal (0,+1)", bottomEdge.NormalY > 0.99f && Math.Abs(bottomEdge.NormalX) < 0.05f);

        var outside = sdf.Sample(-5, 20);
        check("LiquidGlass capsule outside d≈-5", Math.Abs(outside.Distance + 5f) < 0.05f);

        // 2. Top-Docked Notch SDF (concave shoulders + open top edge)
        var notch = new GlassShape(240, 36, 16, 0, 0, 12, 12, TopDocked: true);
        var notchSdf = new GlassSdf(notch);

        var notchTopCenter = notchSdf.Sample(120, 1);
        check("LiquidGlass notch top-center has no fake top lip", notchTopCenter.Distance > 10f);

        var notchBottom = notchSdf.Sample(120, 36);
        check("LiquidGlass notch bottom boundary |d|<0.05", Math.Abs(notchBottom.Distance) < 0.05f);
        check("LiquidGlass notch bottom normal (0,+1)", notchBottom.NormalY > 0.99f);

        var notchLeftWall = notchSdf.Sample(16, 20);
        check("LiquidGlass notch left neck wall |d|<0.05", Math.Abs(notchLeftWall.Distance) < 0.05f);
        check("LiquidGlass notch left neck normal (-1,0)", notchLeftWall.NormalX < -0.99f);

        var notchShoulderOut = notchSdf.Sample(2, 10);
        check("LiquidGlass notch outside shoulder d<0", notchShoulderOut.Distance < 0f);

        // Shoulder curve midpoint check: at t=0.5 of right first cubic (240,0)->(240-16*0.82, 7*0.18)
        var notchRightMid = notchSdf.Sample(240 - 16 * 0.82f, 7 * 0.18f);
        float rnLen = MathF.Sqrt(notchRightMid.NormalX * notchRightMid.NormalX + notchRightMid.NormalY * notchRightMid.NormalY);
        check("LiquidGlass notch shoulder curve |d|<0.2", Math.Abs(notchRightMid.Distance) < 0.2f);
        check("LiquidGlass notch shoulder normal unit length", Math.Abs(rnLen - 1f) < 0.05f);

        // 3. Rolled-lip metrics
        var lipCenter = LiquidGlassOptics.ComputeLip(25f, 120f, 1f);
        check("LiquidGlass lip center has zero displacement", lipCenter.T == 0f && lipCenter.Roll == 0f && lipCenter.DispDip == 0f && lipCenter.SpecDip == 0f);

        var lipMid = LiquidGlassOptics.ComputeLip(10f, 120f, 1f);
        var lipNear = LiquidGlassOptics.ComputeLip(2f, 120f, 1f);
        check("LiquidGlass lip monotonically increases toward edge", lipNear.Roll > lipMid.Roll && lipNear.DispDip > lipMid.DispDip && lipNear.SpecDip > lipMid.SpecDip);

        // 4. Perimeter caustics (ZERO interior spotlight!)
        var (sunX, sunY) = LiquidGlassOptics.SunDirection(0f, 0f);
        var innerCaustic = LiquidGlassOptics.PerimeterCaustic(lipNear.Height * 0.72f + 5f, lipNear.Height, sunX, sunY, sunX, sunY, 1f, dark: true);
        check("LiquidGlass interior caustic strictly zero (no flashlight)", innerCaustic.R == 0f && innerCaustic.G == 0f && innerCaustic.B == 0f);

        var entryCaustic = LiquidGlassOptics.PerimeterCaustic(1.0f, lipNear.Height, sunX, sunY, sunX, sunY, 1f, dark: true);
        var exitCaustic = LiquidGlassOptics.PerimeterCaustic(lipNear.Height * 0.24f, lipNear.Height, -sunX, -sunY, sunX, sunY, 1f, dark: true);
        float entryLum = entryCaustic.R * LiquidGlassOptics.LumR + entryCaustic.G * LiquidGlassOptics.LumG + entryCaustic.B * LiquidGlassOptics.LumB;
        float exitLum = exitCaustic.R * LiquidGlassOptics.LumR + exitCaustic.G * LiquidGlassOptics.LumG + exitCaustic.B * LiquidGlassOptics.LumB;
        check("LiquidGlass strong entry caustic facing sun", entryLum > 0.6f);
        check("LiquidGlass cool exit caustic opposite sun", exitLum > 0.15f && exitCaustic.B > exitCaustic.R);

        // Cursor light tilts sun vector and moves perimeter caustic peak
        var (tiltedX, tiltedY) = LiquidGlassOptics.SunDirection(1f, 0.8f);
        check("LiquidGlass cursor light tilts sun direction", MathF.Abs(tiltedX - sunX) > 0.2f || MathF.Abs(tiltedY - sunY) > 0.2f);
        var sideBefore = LiquidGlassOptics.PerimeterCaustic(1.0f, lipNear.Height, 1f, 0f, sunX, sunY, 1f, dark: true);
        var sideAfter = LiquidGlassOptics.PerimeterCaustic(1.0f, lipNear.Height, 1f, 0f, tiltedX, tiltedY, 1f, dark: true);
        check("LiquidGlass tilted light changes side-edge caustic", MathF.Abs(sideAfter.R - sideBefore.R) > 0.05f);

        // 5. Rich() and Temper() bounds & grayscale invariance
        var (rr, rg, rb) = LiquidGlassOptics.Rich(0.5f, 0.5f, 0.5f, 1.4f);
        check("LiquidGlass Rich preserves neutral gray", MathF.Abs(rr - 0.5f) < 0.01f && MathF.Abs(rg - 0.5f) < 0.01f && MathF.Abs(rb - 0.5f) < 0.01f);

        var (tr, tg, tb) = LiquidGlassOptics.Temper(0.2f, 0.3f, 0.4f, 0.9f, 0.95f, 1.0f, 0.94f, 0.98f, 1.0f, 0.5f, 1.0f);
        check("LiquidGlass Temper stays finite [0,1] and brightens body",
            float.IsFinite(tr) && float.IsFinite(tg) && float.IsFinite(tb)
            && tr >= 0.2f && tr <= 1f && tg >= 0.3f && tg <= 1f && tb >= 0.4f && tb <= 1f);
    }
}
