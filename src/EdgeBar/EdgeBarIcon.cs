using System.Windows.Media.Imaging;

namespace EdgeBar;

internal static class EdgeBarIcon
{
    private static readonly Lazy<BitmapSource[]> Frames = new(LoadFrames);

    public static BitmapSource? Load(int targetPixels)
    {
        var frames = Frames.Value;
        if (frames.Length == 0) return null;
        int want = Math.Max(1, targetPixels);
        foreach (var frame in frames)
            if (frame.PixelWidth >= want) return frame;
        return frames[^1];
    }

    private static BitmapSource[] LoadFrames()
    {
        using var stream = typeof(EdgeBarIcon).Assembly.GetManifestResourceStream("EdgeBar.Assets.EdgeBar.ico");
        if (stream is null) return [];
        var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var list = new List<BitmapSource>(decoder.Frames.Count);
        foreach (var frame in decoder.Frames)
        {
            BitmapSource copy = frame;
            if (!copy.IsFrozen)
            {
                if (copy.CanFreeze) copy.Freeze();
                else
                {
                    var converted = new WriteableBitmap(copy);
                    converted.Freeze();
                    copy = converted;
                }
            }
            list.Add(copy);
        }
        list.Sort((a, b) => a.PixelWidth.CompareTo(b.PixelWidth));
        return [.. list];
    }
}
