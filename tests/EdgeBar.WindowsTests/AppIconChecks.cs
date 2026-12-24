using System.Windows.Media;
using System.Windows.Media.Imaging;
using EdgeBar;
using EdgeBar.Native;

// Regression (8c599687): distinguishes a shell-centered small icon inside a 128px square from a real app icon.
internal static class AppIconChecks
{
    public static void Run(Action<string, bool> check)
    {
        check("app icon: a 48px icon centered in a 128px square with faint frame is detected as small-in-middle",
            ShellAppIcon.SmallInMiddle(Square(128, 40, 48, frameAlpha: 38)));
        check("app icon: full-bleed, off-center, and empty icons are not misclassified as small-in-middle",
            !ShellAppIcon.SmallInMiddle(Square(128, 12, 104, frameAlpha: 0))
            && !ShellAppIcon.SmallInMiddle(Square(128, 30, 48, frameAlpha: 0))
            && !ShellAppIcon.SmallInMiddle(Square(128, 0, 0, frameAlpha: 0)));

        bool iconFramesOk = true;
        foreach (int wanted in new[] { 16, 20, 32, 48 })
        {
            var icon = EdgeBarIcon.Load(wanted);
            iconFramesOk &= icon is not null && icon.IsFrozen && icon.PixelWidth >= wanted && icon.PixelHeight == icon.PixelWidth;
        }
        check("edgebar icon: embedded icon loads frozen square frames at requested sizes", iconFramesOk);
    }

    private static BitmapSource Square(int size, int start, int length, byte frameAlpha)
    {
        int stride = size * 4;
        var pixels = new byte[stride * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                bool block = x >= start && x < start + length && y >= start && y < start + length;
                bool edge = x == 0 || y == 0 || x == size - 1 || y == size - 1;
                byte alpha = block ? (byte)255 : edge ? frameAlpha : (byte)0;
                int i = y * stride + x * 4;
                pixels[i] = pixels[i + 1] = pixels[i + 2] = (byte)(alpha * 200 / 255);
                pixels[i + 3] = alpha;
            }
        var source = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        source.Freeze();
        return source;
    }
}
