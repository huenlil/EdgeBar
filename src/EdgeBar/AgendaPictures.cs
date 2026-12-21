using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EdgeBar.Native;

namespace EdgeBar;

internal static class AgendaPictures
{
    public const int MaxSide = 1600;
    private const long MaxInput = 32 * 1024 * 1024;
    private const int PngKept = 300 * 1024;

    public sealed record Picture(string Type, byte[] Bytes);

    public static List<Picture> From(IDataObject data)
    {
        var found = new List<Picture>();
        if (data.GetDataPresent(DataFormats.FileDrop, false))
        {
            if (data.GetData(DataFormats.FileDrop, false) is string[] paths)
                foreach (var path in paths)
                    if (ReadFile(path) is { } bytes && Prepare(bytes) is { } picture) found.Add(picture);
            return found;
        }
        try
        {
            if (ClipboardPicture.Picture(data) is { } copied && Prepare(copied.Png) is { } picture) found.Add(picture);
        }
        catch (Exception error) when (error is IOException or NotSupportedException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.ExternalException) { }
        return found;
    }

    public static bool Offered(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop, false) || data.GetDataPresent(DataFormats.Bitmap) || data.GetDataPresent("PNG", false);

    private static readonly System.Net.Http.HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10), DefaultRequestHeaders = { { "User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) EdgeBar" } } };

    public static async Task<Picture?> FromAddress(string address, CancellationToken cancel)
    {
        try
        {
            byte[]? bytes = null;
            if (address.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = address.IndexOf(',');
                if (comma > 0 && address.AsSpan(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase) && (address.Length - comma) / 4 * 3 <= MaxInput)
                    bytes = Convert.FromBase64String(Uri.UnescapeDataString(address[(comma + 1)..]));
            }
            else if (Uri.TryCreate(address, UriKind.Absolute, out var uri))
            {
                if (uri.IsFile) bytes = ReadFile(uri.LocalPath);
                else if (uri.Scheme is "http" or "https")
                {
                    using var answer = await Http.GetAsync(uri, System.Net.Http.HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
                    if (answer.IsSuccessStatusCode && answer.Content.Headers.ContentLength is null or <= MaxInput)
                    {
                        await using var input = await answer.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
                        using var copy = new MemoryStream();
                        var buffer = new byte[81920];
                        int read;
                        while ((read = await input.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
                        {
                            if (copy.Length + read > MaxInput) return null;
                            copy.Write(buffer, 0, read);
                        }
                        bytes = copy.ToArray();
                    }
                }
            }
            return bytes is { Length: > 0 } ? Prepare(bytes) : null;
        }
        catch (Exception error) when (error is System.Net.Http.HttpRequestException or TaskCanceledException or OperationCanceledException or IOException
                                          or FormatException or UriFormatException or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    private static byte[]? ReadFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length is 0 or > MaxInput) return null;
            return File.ReadAllBytes(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    public static Picture? Prepare(byte[] encoded)
    {
        try
        {
            using var input = new MemoryStream(encoded, writable: false);
            var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];
            if (frame.PixelWidth <= 0 || frame.PixelHeight <= 0) return null;
            ushort orientation = 1;
            try { if ((frame.Metadata as BitmapMetadata)?.GetQuery("/app1/ifd/{ushort=274}") is ushort value) orientation = value; }
            catch (Exception error) when (error is NotSupportedException or InvalidOperationException or ArgumentException) { }
            double angle = orientation switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
            double scale = Math.Min(1, (double)MaxSide / Math.Max(frame.PixelWidth, frame.PixelHeight));
            bool jpeg = decoder is JpegBitmapDecoder, png = decoder is PngBitmapDecoder;
            if (angle == 0 && scale == 1 && (jpeg || png && encoded.Length <= PngKept))
                return new Picture(jpeg ? "image/jpeg" : "image/png", encoded);

            BitmapSource picture = frame;
            if (angle != 0 || scale < 1)
            {
                var turn = new TransformGroup();
                if (scale < 1) turn.Children.Add(new ScaleTransform(scale, scale));
                if (angle != 0) turn.Children.Add(new RotateTransform(angle));
                picture = new CachedBitmap(new TransformedBitmap(frame, turn), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
            picture.Freeze();
            if (jpeg) return new Picture("image/jpeg", Jpeg(picture));
            byte[] asPng = Png(picture);
            if (asPng.Length <= PngKept || Transparent(picture)) return new Picture("image/png", asPng);
            byte[] asJpeg = Jpeg(picture);
            return asJpeg.Length * 2 < asPng.Length ? new Picture("image/jpeg", asJpeg) : new Picture("image/png", asPng);
        }
        catch (Exception error) when (error is IOException or NotSupportedException or InvalidOperationException or ArgumentException or OverflowException or FileFormatException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    private static byte[] Png(BitmapSource picture)
    {
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(picture));
        using var output = new MemoryStream(); encoder.Save(output); return output.ToArray();
    }

    private static byte[] Jpeg(BitmapSource picture)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(picture, PixelFormats.Bgr24, null, 0)));
        using var output = new MemoryStream(); encoder.Save(output); return output.ToArray();
    }

    private static bool Transparent(BitmapSource picture)
    {
        if (!picture.Format.Equals(PixelFormats.Bgra32) && !picture.Format.Equals(PixelFormats.Pbgra32))
        {
            if (picture.Format.BitsPerPixel != 32 && picture.Format.Masks.Count < 4) return false;
            picture = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        }
        int stride = picture.PixelWidth * 4, rows = Math.Clamp(65536 / stride, 1, picture.PixelHeight);
        var band = new byte[stride * rows];
        for (int top = 0; top < picture.PixelHeight; top += rows)
        {
            int height = Math.Min(rows, picture.PixelHeight - top);
            picture.CopyPixels(new Int32Rect(0, top, picture.PixelWidth, height), band, stride, 0);
            for (int i = 3, end = stride * height; i < end; i += 4) if (band[i] != 255) return true;
        }
        return false;
    }

    public static (int Width, int Height)? Size(byte[] bytes)
    {
        try
        {
            using var input = new MemoryStream(bytes, writable: false);
            var frame = BitmapFrame.Create(input, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            return frame.PixelWidth > 0 && frame.PixelHeight > 0 ? (frame.PixelWidth, frame.PixelHeight) : null;
        }
        catch (Exception error) when (error is IOException or NotSupportedException or InvalidOperationException or ArgumentException or FileFormatException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    public static BitmapSource? Show(byte[] bytes, int pixels)
    {
        try
        {
            using var input = new MemoryStream(bytes, writable: false);
            var frame = BitmapFrame.Create(input, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            int width = frame.PixelWidth, height = frame.PixelHeight;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width >= height) image.DecodePixelWidth = Math.Min(width, pixels); else image.DecodePixelHeight = Math.Min(height, pixels);
            input.Position = 0;
            image.StreamSource = input;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception error) when (error is IOException or NotSupportedException or InvalidOperationException or ArgumentException or FileFormatException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}
