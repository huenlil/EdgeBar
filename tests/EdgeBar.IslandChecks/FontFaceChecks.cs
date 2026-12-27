using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EdgeBar;
using Vortice.DirectWrite;
using WpfFontWeight = System.Windows.FontWeight;

internal static class FontFaceChecks
{
    private const string Sample = "0123456789Hamburg";

    public static int Run()
    {
        int failures = 0;
        void Check(string what, bool ok)
        {
            Console.WriteLine((ok ? "PASS: " : "FAIL: ") + what);
            if (!ok) failures++;
        }

        (string Family, int Weight, bool Italic)[] cases =
        [
            ("Segoe UI Variable Text", 400, false), ("Segoe UI Variable Text", 600, false), ("Segoe UI Variable Display", 600, false),
            ("Segoe UI Variable Text", 600, true), ("Bahnschrift", 400, false), ("Bahnschrift", 700, false),
            ("Arial", 400, false), ("Arial", 700, false), ("Microsoft YaHei UI", 700, false), ("SimSun", 700, true),
        ];
        foreach (var (family, weight, italic) in cases)
        {
            string name = $"{family} {weight}{(italic ? " italic" : "")}";
            if (Find(family, weight, italic) is not { } type) { Console.WriteLine($"SKIP: {name}: the font is not installed"); continue; }
            using var face = BrowserRaster.Face(type).QueryInterface<IDWriteFontFace3>();
            Check($"{name}: drawn in the weight, slant and widths it is laid out in ({(int)face.Weight}, off by {WidthError(type, face):0.0000} em)",
                (int)face.Weight == type.Weight.ToOpenTypeWeight() && (int)face.Simulations == (int)type.StyleSimulations && WidthError(type, face) < .001);
        }

        if (Find("Arial", 400) is { } arial)
            Check("another GlyphTypeface of the same face uses the face already open",
                ReferenceEquals(BrowserRaster.Face(arial), BrowserRaster.Face(new GlyphTypeface(arial.FontUri))));

        if (Find("Bahnschrift", 400) is null) Console.WriteLine("SKIP: Bahnschrift is not installed: pictures of two weights are not compared");
        else
        {
            double regular = Ink("Bahnschrift", 400), bold = Ink("Bahnschrift", 700);
            Check($"the same digits in regular and bold do not share a picture (ink {regular:0} and {bold:0})", bold > regular * 1.1);
        }
        return failures == 0 ? 0 : 1;
    }

    private static GlyphTypeface? Find(string family, int weight, bool italic = false)
    {
        var typeface = new Typeface(new FontFamily(family), italic ? FontStyles.Italic : FontStyles.Normal, WpfFontWeight.FromOpenTypeWeight(weight), FontStretches.Normal);
        return typeface.TryGetGlyphTypeface(out var type) && type.Win32FamilyNames.Values.Any(name => name.StartsWith(family, StringComparison.OrdinalIgnoreCase)) ? type : null;
    }

    private static double WidthError(GlyphTypeface type, IDWriteFontFace face)
    {
        var glyphs = Sample.Select(c => type.CharacterToGlyphMap[c]).ToArray();
        var metrics = face.GetDesignGlyphMetrics(glyphs, false);
        double units = face.Metrics.DesignUnitsPerEm;
        return glyphs.Select((glyph, i) => Math.Abs(type.AdvanceWidths[glyph] - metrics[i].AdvanceWidth / units)).Max();
    }

    private static double Ink(string family, int weight)
    {
        var face = new Typeface(new FontFamily(family), FontStyles.Normal, WpfFontWeight.FromOpenTypeWeight(weight), FontStretches.Normal);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
            GlyphPaint.Draw(context, new FormattedText("0123456789", CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, face, 24, Brushes.White, 1), new Point(4, 4));
        var picture = new RenderTargetBitmap(200, 40, 96, 96, PixelFormats.Pbgra32);
        picture.Render(visual);
        var pixels = new byte[200 * 40 * 4];
        picture.CopyPixels(pixels, 200 * 4, 0);
        double ink = 0;
        for (int i = 3; i < pixels.Length; i += 4) ink += pixels[i] / 255d;
        return ink;
    }
}
