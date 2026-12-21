using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class Program
{
    private static readonly int[] Sizes = [16, 20, 24, 28, 30, 32, 36, 40, 42, 48, 54, 56, 60, 64, 72, 80, 96, 128, 256];
    private static readonly Color Coral = Color.FromRgb(0xE5, 0xA3, 0x85);
    private static readonly Color Ink = Color.FromRgb(0xE8, 0xE9, 0xEF);

    [STAThread]
    private static void Main(string[] args)
    {
        string icoPath = args.Length > 0 ? args[0] : "EdgeBar.ico";
        string previewPath = args.Length > 1 ? args[1] : "icon-preview.png";
        string? docsIconPath = args.Length > 2 ? args[2] : null;

        var frames = Sizes.Select(size => (Size: size, Png: Encode(Render(size)))).ToList();
        WriteIco(icoPath, frames);
        File.WriteAllBytes(previewPath, Encode(Preview(frames.Select(f => Decode(f.Png)).ToList())));
        if (!string.IsNullOrWhiteSpace(docsIconPath))
            File.WriteAllBytes(docsIconPath, frames.First(f => f.Size == 128).Png);

        Console.WriteLine($"icon: {icoPath} ({new FileInfo(icoPath).Length} bytes); preview: {previewPath}" + (docsIconPath is null ? "" : $"; docs: {docsIconPath}"));
    }

    private static RenderTargetBitmap Render(int size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / 256d, size / 256d));

            var baseRect = new Rect(0, 0, 256, 256);
            var baseGeo = new RectangleGeometry(baseRect, 48, 48);
            var bgFill = new LinearGradientBrush(Color.FromRgb(0x1E, 0x21, 0x2B), Color.FromRgb(0x0B, 0x0C, 0x10), 90);
            dc.DrawGeometry(bgFill, null, baseGeo);

            dc.PushClip(baseGeo);
            var topSheen = new RadialGradientBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF))
            {
                Center = new Point(0.5, 0.08),
                GradientOrigin = new Point(0.5, 0.04),
                RadiusX = 0.65,
                RadiusY = 0.48
            };
            dc.DrawRectangle(topSheen, null, baseRect);

            if (size >= 36)
            {
                var underglow = new RadialGradientBrush(Color.FromArgb(0x26, Coral.R, Coral.G, Coral.B), Color.FromArgb(0x00, Coral.R, Coral.G, Coral.B))
                {
                    Center = new Point(0.32, 0.46),
                    GradientOrigin = new Point(0.32, 0.46),
                    RadiusX = 0.42,
                    RadiusY = 0.24
                };
                dc.DrawRectangle(underglow, null, baseRect);
            }
            dc.Pop();

            if (size >= 36)
                dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)), 2), new Rect(1, 1, 254, 254), 47, 47);

            if (size <= 24)
            {
                var capsule = new Rect(26, 40, 204, 84);
                var capsuleFill = new LinearGradientBrush(Color.FromRgb(0xF2, 0xF4, 0xF8), Color.FromRgb(0xD7, 0xDB, 0xE5), 90);
                dc.DrawRoundedRectangle(capsuleFill, null, capsule, 42, 42);

                var wellCenter = new Point(68, 82);
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x10, 0x12, 0x18)), null, wellCenter, 27, 27);
                if (size <= 16)
                    dc.DrawEllipse(new SolidColorBrush(Coral), null, wellCenter, 14, 14);
                else
                    dc.DrawEllipse(null, new Pen(new SolidColorBrush(Coral), 10), wellCenter, 14, 14);

                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x18, 0x1B, 0x24)), null, new Rect(110, 72, 90, 20), 10, 10);

                var cardPen = new Pen(new SolidColorBrush(Color.FromArgb(0x88, Ink.R, Ink.G, Ink.B)), 6);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)), cardPen, new Rect(34, 142, 188, 70), 22, 22);
            }
            else
            {
                var capsule = new Rect(32, 48, 192, 68);
                var capsuleFill = new LinearGradientBrush(Color.FromRgb(0xF2, 0xF4, 0xF8), Color.FromRgb(0xD7, 0xDB, 0xE5), 90);
                dc.DrawRoundedRectangle(capsuleFill, null, capsule, 34, 34);

                var wellCenter = new Point(66, 82);
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x12, 0x14, 0x1B)), null, wellCenter, 22, 22);
                DrawRing(dc, wellCenter, 12.5, size > 40 ? 4.5 : 5.5, progress: size > 40);

                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x1A, 0x1D, 0x26)), null, new Rect(102, 68, 92, 12), 6, 6);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x5C, 0x1A, 0x1D, 0x26)), null, new Rect(102, 88, 60, 10), 5, 5);

                var cardRect = new Rect(40, 132, 176, 78);
                var cardFill = new LinearGradientBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF), 90);
                var cardBorder = new LinearGradientBrush(Color.FromArgb(0x7A, Ink.R, Ink.G, Ink.B), Color.FromArgb(0x1E, Ink.R, Ink.G, Ink.B), 90);
                dc.DrawRoundedRectangle(cardFill, new Pen(cardBorder, size <= 36 ? 4 : 2.5), cardRect, 22, 22);

                if (size >= 36)
                {
                    var miniTile = new Rect(56, 148, 52, 46);
                    dc.DrawRoundedRectangle(
                        new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)),
                        new Pen(new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)), 1.5),
                        miniTile, 10, 10);
                    dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0xDC, Coral.R, Coral.G, Coral.B)), null, new Point(74, 165), 5, 5);

                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x48, Ink.R, Ink.G, Ink.B)), null, new Rect(122, 156, 76, 10), 5, 5);
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x26, Ink.R, Ink.G, Ink.B)), null, new Rect(122, 176, 52, 10), 5, 5);
                }
            }

            dc.Pop();
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    // 72% counter-clockwise coral arc on a translucent track; solid coral ring below 41 px so the track never muddies.
    private static void DrawRing(DrawingContext dc, Point c, double r, double width, bool progress)
    {
        if (!progress)
        {
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(Coral), width), c, r, r);
            return;
        }
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), width), c, r, r);
        double angle = .72 * Math.PI * 2;
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(new Point(c.X, c.Y - r), false, false);
            g.ArcTo(new Point(c.X - r * Math.Sin(angle), c.Y - r * Math.Cos(angle)), new Size(r, r), 0, true, SweepDirection.Counterclockwise, true, false);
        }
        arc.Freeze();
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Coral), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
    }

    private static RenderTargetBitmap Preview(IReadOnlyList<BitmapSource> frames)
    {
        const int band = 300, panelHeight = 120;
        int width = 48 + frames.Sum(f => f.PixelWidth + 22);
        int height = band * 2 + panelHeight;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x22, 0x28)), null, new Rect(0, 0, width, band));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xEE, 0xF0, 0xF3)), null, new Rect(0, band, width, band));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x46, 0x56, 0x6C)), null, new Rect(0, band * 2, width, panelHeight));
            double x = 24;
            foreach (var frame in frames)
            {
                foreach (int row in new[] { 0, 1 })
                {
                    double y = row * band + (band - frame.PixelHeight) / 2;
                    dc.DrawImage(frame, new Rect(Math.Round(x), Math.Round(y), frame.PixelWidth, frame.PixelHeight));
                }
                x += frame.PixelWidth + 22;
            }
            var tray = frames.First(f => f.PixelWidth == 24);
            for (int i = 0; i < 5; i++)
                dc.DrawImage(tray, new Rect(24 + i * 40 + 8, band * 2 + 48, 24, 24));
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private static byte[] Encode(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static BitmapSource Decode(byte[] png)
    {
        var decoder = new PngBitmapDecoder(new MemoryStream(png), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        return decoder.Frames[0];
    }

    private static void WriteIco(string path, IReadOnlyList<(int Size, byte[] Png)> frames)
    {
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)frames.Count);
        int offset = 6 + 16 * frames.Count;
        foreach (var (size, png) in frames)
        {
            writer.Write((byte)(size >= 256 ? 0 : size)); writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)0); writer.Write((byte)0);
            writer.Write((ushort)1); writer.Write((ushort)32);
            writer.Write(png.Length); writer.Write(offset);
            offset += png.Length;
        }
        foreach (var (_, png) in frames) writer.Write(png);
    }
}
