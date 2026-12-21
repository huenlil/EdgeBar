using System.Buffers.Binary;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EdgeBar.Native;

internal static class ClipboardPicture
{
    internal static readonly string[] PngFormats = ["PNG", "image/png"];
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private const int MaxSide = 8192, MaxPixels = 16_777_216, MaxBytes = 32 * 1024 * 1024;

    internal static (byte[] Png, int Width, int Height)? Picture(IDataObject data)
    {
        foreach (var format in PngFormats)
        {
            if (!data.GetDataPresent(format, false) || data.GetData(format, false) is not MemoryStream stream || stream.Length is < 33 or > MaxBytes) continue;
            var bytes = stream.ToArray();
            if (!TryReadPngHeader(bytes, out int width, out int height)) continue;
            if (width is <= 0 or > MaxSide || height is <= 0 or > MaxSide || (long)width * height > MaxPixels) return null;
            return (bytes, width, height);
        }
        BitmapSource? image = data.GetDataPresent(DataFormats.Bitmap) ? data.GetData(DataFormats.Bitmap) as BitmapSource : null;
        if (image is null || image.PixelWidth is <= 0 or > MaxSide || image.PixelHeight is <= 0 or > MaxSide || (long)image.PixelWidth * image.PixelHeight > MaxPixels) return null;
        image = Opaque(image);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = new MemoryStream(); encoder.Save(output);
        return output.Length > MaxBytes ? null : (output.ToArray(), image.PixelWidth, image.PixelHeight);
    }

    private static bool TryReadPngHeader(ReadOnlySpan<byte> bytes, out int width, out int height)
    {
        width = height = 0;
        if (bytes.Length < 33 || !bytes.StartsWith(PngSignature)) return false;
        if (BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(8, 4)) != 13) return false;
        if (!bytes.Slice(12, 4).SequenceEqual("IHDR"u8)) return false;
        width = BinaryPrimitives.ReadInt32BigEndian(bytes.Slice(16, 4));
        height = BinaryPrimitives.ReadInt32BigEndian(bytes.Slice(20, 4));
        return true;
    }

    private static BitmapSource Opaque(BitmapSource image)
    {
        if (image.Format != PixelFormats.Bgra32) return image;
        int stride = image.PixelWidth * 4, rows = Math.Clamp(65536 / stride, 1, image.PixelHeight);
        var band = new byte[stride * rows];
        for (int top = 0; top < image.PixelHeight; top += rows)
        {
            int height = Math.Min(rows, image.PixelHeight - top);
            image.CopyPixels(new Int32Rect(0, top, image.PixelWidth, height), band, stride, 0);
            for (int i = 3, end = stride * height; i < end; i += 4) if (band[i] != 0) return image;
        }
        return new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0);
    }

    internal static DataObject ImageData(byte[] png, BitmapSource image, DataObject? data = null)
    {
        data ??= new DataObject();
        data.SetData(DataFormats.Dib, new MemoryStream(Dib(image)), false);
        data.SetData("PNG", new MemoryStream(png, writable: false), false);
        return data;
    }

    private static byte[] Dib(BitmapSource image)
    {
        var source = image.Format == PixelFormats.Bgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int width = source.PixelWidth, height = source.PixelHeight, stride = width * 4;
        var dib = new byte[40 + stride * height];
        BitConverter.TryWriteBytes(dib.AsSpan(0), 40);
        BitConverter.TryWriteBytes(dib.AsSpan(4), width);
        BitConverter.TryWriteBytes(dib.AsSpan(8), height);
        BitConverter.TryWriteBytes(dib.AsSpan(12), (short)1);
        BitConverter.TryWriteBytes(dib.AsSpan(14), (short)32);
        BitConverter.TryWriteBytes(dib.AsSpan(20), stride * height);
        source.CopyPixels(new Int32Rect(0, 0, width, height), dib, stride, 40);
        var temp = new byte[stride];
        for (int top = 0, bottom = height - 1; top < bottom; top++, bottom--)
        {
            int topOff = 40 + top * stride, bottomOff = 40 + bottom * stride;
            Buffer.BlockCopy(dib, topOff, temp, 0, stride);
            Buffer.BlockCopy(dib, bottomOff, dib, topOff, stride);
            Buffer.BlockCopy(temp, 0, dib, bottomOff, stride);
        }
        return dib;
    }
}
