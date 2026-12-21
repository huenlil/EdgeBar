using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EdgeBar.Core;
using EdgeBar.Core.Notices;
using EdgeBar.Native;
using EdgeBar.Protocol;

namespace EdgeBar;

internal sealed class NoticeIcons(System.Windows.Threading.Dispatcher dispatcher, Func<string, Task<byte[]?>> windowsLogo, Func<string, bool> distributionRunning)
{
    private const int Capacity = 160;
    private const int StoredCapacity = 200;
    private readonly Dictionary<string, (BitmapSource? Image, Color? Accent, LinkedListNode<string> Node)> _cache = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _order = new();
    private readonly HashSet<string> _loading = new(StringComparer.Ordinal);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Color> s_colors = new(StringComparer.Ordinal);
    private static readonly Color[] s_palette = AppPresets.Palette.Take(9).Select(hex => (Color)ColorConverter.ConvertFromString(hex)).ToArray();
    public string Folder { get; set; } = "";
    public event Action<string>? Loaded;

    public BitmapSource? Get(string? iconRef, out Color? accent)
    {
        accent = null;
        if (string.IsNullOrEmpty(iconRef) || NoticeGlyphs.IsGlyphRef(iconRef)) return null;
        if (_cache.TryGetValue(iconRef, out var entry))
        {
            _order.Remove(entry.Node); _order.AddFirst(entry.Node);
            accent = entry.Accent; return entry.Image;
        }
        if (_loading.Add(iconRef)) _ = LoadAsync(iconRef);
        return null;
    }

    public bool IsLoading(string? iconRef) => iconRef is not null && _loading.Contains(iconRef);

    internal void TrimCache(int maxCount)
    {
        int limit = Math.Max(0, maxCount);
        while (_order.Count > limit) { _cache.Remove(_order.Last!.Value); _order.RemoveLast(); }
    }

    internal void Clear()
    {
        _cache.Clear();
        _order.Clear();
    }

    private async Task LoadAsync(string iconRef)
    {
        BitmapSource? image = null;
        Color? accent = null;
        try
        {
            BitmapSource? sample;
            (image, sample) = await Task.Run(async () =>
            {
                var bytes = await ReadAsync(iconRef).ConfigureAwait(false);
                return bytes is not null && Decode(bytes) is { } decoded ? (decoded, Sample(decoded)) : ((BitmapSource?)null, (BitmapSource?)null);
            });
            if (sample is not null) accent = AccentOf(sample);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException
                                   or FormatException or System.Runtime.InteropServices.COMException or OverflowException) { }
        catch (Exception ex) { NoticeCenter.Log(ex); image = null; accent = null; }
        await dispatcher.InvokeAsync(() =>
        {
            _loading.Remove(iconRef);
            if (image is null && WslDistribution(iconRef) is { } distro && !distributionRunning(distro)) return;
            if (_cache.Remove(iconRef, out var earlier)) _order.Remove(earlier.Node);
            _cache[iconRef] = (image, accent, _order.AddFirst(iconRef));
            while (_order.Count > Capacity) { _cache.Remove(_order.Last!.Value); _order.RemoveLast(); }
            Loaded?.Invoke(iconRef);
        });
    }

    private async Task<byte[]?> ReadAsync(string iconRef)
    {
        if (AgentIcons.Sources(iconRef) is { } sources)
        {
            var stored = StoredPath(iconRef);
            foreach (var source in sources)
            {
                if (source.StartsWith("brand:", StringComparison.Ordinal))
                    return (stored is not null && sources.Length > 1 ? ReadImageFile(stored) : null) ?? AppBrandIcons.Read(source[6..]);
                var bytes = source.StartsWith("aumid:", StringComparison.Ordinal) ? await windowsLogo(source[6..])
                    : source.StartsWith("exe:", StringComparison.Ordinal) ? await ReadProgram(source[4..]) : null;
                if (bytes is null) continue;
                if (stored is not null) TryWrite(stored, bytes);
                return bytes;
            }
            return stored is not null ? ReadImageFile(stored) : null;
        }
        if (iconRef.StartsWith("aumid:", StringComparison.Ordinal))
        {
            string appId = iconRef[6..];
            var stored = StoredPath(iconRef);
            var bytes = await windowsLogo(appId);
            if (bytes is not null)
            {
                if (stored is not null) TryWrite(stored, bytes);
                return bytes;
            }
            return stored is not null ? ReadImageFile(stored) : null;
        }
        if (iconRef.StartsWith("brand:", StringComparison.Ordinal)) return AppBrandIcons.Read(iconRef[6..]);
        if (iconRef.StartsWith(AgentIconCopies.Prefix, StringComparison.Ordinal)) return AgentIconCopies.Read(iconRef);
        if (iconRef.StartsWith("file:", StringComparison.Ordinal)) return ReadLocal(iconRef[5..]);
        if (iconRef.StartsWith("exe:", StringComparison.Ordinal)) return await ReadProgram(iconRef[4..]);
        if (WslDistribution(iconRef) is { } distro)
        {
            string icon = iconRef[(5 + distro.Length)..];
            if (!distributionRunning(distro)) return null;
            string root = @"\\wsl.localhost\" + distro;
            foreach (var path in WslCandidates(icon))
            {
                string full = root + path.Replace('/', '\\');
                if (!File.Exists(full) || ThroughLinks(full, root)) continue;
                if (ReadImageFile(full) is { } found) return found;
            }
        }
        return null;
    }

    internal static byte[]? ReadLocal(string path)
    {
        if (!NoticeIntake.IsLocalWindowsPath(path)) return null;
        try { if (new DriveInfo(path[..1]).DriveType is not (DriveType.Fixed or DriveType.Removable)) return null; }
        catch (ArgumentException) { return null; }
        return ThroughLinks(path) ? null : ReadImageFile(path);
    }

    private static async Task<byte[]?> ReadProgram(string path)
    {
        if (!NoticeIntake.IsLocalWindowsPath(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        try { if (new DriveInfo(path[..1]).DriveType is not (DriveType.Fixed or DriveType.Removable)) return null; }
        catch (ArgumentException) { return null; }
        var file = new FileInfo(path);
        if (!file.Exists || file.LinkTarget is not null || (file.Attributes & FileAttributes.ReparsePoint) != 0 || ThroughLinks(path)) return null;
        return await ShellAppIcon.FilePngAsync(path);
    }

    private static string? WslDistribution(string iconRef)
    {
        if (!iconRef.StartsWith("wsl:", StringComparison.Ordinal)) return null;
        int colon = iconRef.IndexOf(':', 4);
        return colon > 4 && NoticeIntake.IsDistroName(iconRef[4..colon]) ? iconRef[4..colon] : null;
    }

    public static IEnumerable<string> WslCandidates(string icon)
        => NoticeIntake.IsLinuxIcon(icon) ? LinuxIcons.Candidates(icon) : [];

    private static bool ThroughLinks(string path, string? root = null)
    {
        try
        {
            int top = root?.Length ?? 3;
            for (var folder = Path.GetDirectoryName(Path.GetFullPath(path)); folder is not null && folder.TrimEnd('\\').Length > top; folder = Path.GetDirectoryName(folder))
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return true;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return true; }
    }

    private static byte[]? ReadImageFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0 || info.Length > 2_000_000) return null;
            string extension = info.Extension.ToLowerInvariant();
            if (extension.Length > 0 && extension is not (".png" or ".ico" or ".jpg" or ".jpeg" or ".bmp")) return null;
            if (info.LinkTarget is not null || (info.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            var bytes = File.ReadAllBytes(path);
            return extension.Length > 0 || IsPicture(bytes) ? bytes : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    private static bool IsPicture(byte[] bytes) => bytes is [0x89, (byte)'P', (byte)'N', (byte)'G', ..] or [0xFF, 0xD8, 0xFF, ..]
        or [(byte)'G', (byte)'I', (byte)'F', (byte)'8', ..] or [(byte)'B', (byte)'M', ..];

    private string? StoredPath(string iconRef)
        => Folder.Length == 0 ? null : Path.Combine(Folder, "icons", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(iconRef)))[..24] + ".png");

    public static void DeleteStored(string folder)
    {
        var icons = Path.Combine(folder, "icons");
        try
        {
            if (!Directory.Exists(icons) || NoticeHistory.Linked(icons)) return;
            foreach (var file in Directory.EnumerateFiles(icons, "*.png"))
                if (Path.GetFileNameWithoutExtension(file) is { Length: 24 } name && name.All(Uri.IsHexDigit)) File.Delete(file);
            if (!Directory.EnumerateFileSystemEntries(icons).Any()) Directory.Delete(icons);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryWrite(string path, byte[] bytes)
    {
        string? temporary = null;
        try
        {
            var folder = Path.GetDirectoryName(path)!;
            if (!Directory.Exists(Path.GetDirectoryName(folder))) return;
            Directory.CreateDirectory(folder);
            if (NoticeHistory.Linked(folder)) return;
            var existing = new FileInfo(path);
            if (existing.Exists && (existing.Attributes & FileAttributes.ReparsePoint) == 0 && existing.Length == bytes.Length)
            {
                var now = DateTime.UtcNow;
                if (NoticeIconStore.NeedsMark(existing.LastWriteTimeUtc, now)) existing.LastWriteTimeUtc = now;
                return;
            }
            temporary = Path.Combine(folder, ".icon." + Guid.NewGuid().ToString("N") + ".tmp");
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) stream.Write(bytes);
            File.Move(temporary, path, overwrite: true);
            temporary = null;
            if (!existing.Exists) TrimStored(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally
        {
            if (temporary is not null) try { File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void TrimStored(string folder)
    {
        var stored = new List<FileInfo>();
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
        {
            if (file.Name.StartsWith(".icon.", StringComparison.Ordinal) && file.Extension == ".tmp" && file.LastWriteTimeUtc < DateTime.UtcNow.AddMinutes(-1)) file.Delete();
            else if (file.Extension == ".png" && Path.GetFileNameWithoutExtension(file.Name) is { Length: 24 } name && name.All(Uri.IsHexDigit)) stored.Add(file);
        }
        foreach (var file in stored.OrderByDescending(f => f.LastWriteTimeUtc).Skip(StoredCapacity)) file.Delete();
    }

    private const int MaxPixels = 1024;

    internal const int MaxFrames = 64;

    internal static bool FewFrames(ReadOnlySpan<byte> bytes)
        => bytes is not [0x00, 0x00, 0x01, 0x00, ..] || bytes.Length >= 6 && System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes[4..]) <= MaxFrames;

    internal static BitmapSource? Decode(byte[] bytes)
    {
        if (!FewFrames(bytes)) return null;
        using var stream = new MemoryStream(bytes);
        if (DecoderFor(stream, bytes) is not { } decoder || decoder.Frames.Count > MaxFrames) return null;
        var frame = decoder.Frames.OrderBy(f => Math.Abs(f.PixelWidth - 128) + (f.PixelWidth < 32 ? 1000 : 0)).FirstOrDefault();
        if (frame is null || frame.PixelWidth == 0 || frame.PixelHeight == 0 || frame.PixelWidth > MaxPixels || frame.PixelHeight > MaxPixels) return null;
        BitmapSource working = frame;
        if (Math.Max(working.PixelWidth, working.PixelHeight) > 256)
        {
            double pre = 256d / Math.Max(working.PixelWidth, working.PixelHeight);
            working = new TransformedBitmap(working, new ScaleTransform(pre, pre));
        }
        BitmapSource result = Trim(new FormatConvertedBitmap(working, PixelFormats.Pbgra32, null, 0));
        if (Math.Max(result.PixelWidth, result.PixelHeight) > 128)
        {
            double scale = 128d / Math.Max(result.PixelWidth, result.PixelHeight);
            result = new TransformedBitmap(result, new ScaleTransform(scale, scale));
        }
        var copy = new WriteableBitmap(result);
        copy.Freeze();
        return copy;
    }

    internal static BitmapSource Trim(BitmapSource source)
    {
        int w = source.PixelWidth, h = source.PixelHeight;
        if (w < 8 || h < 8) return source;
        var pixels = new byte[w * h * 4];
        source.CopyPixels(pixels, w * 4, 0);
        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (pixels[(y * w + x) * 4 + 3] > 12)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
        if (maxX < 0) return source;
        int drawnW = maxX - minX + 1, drawnH = maxY - minY + 1;
        if (drawnW >= w * .85 && drawnH >= h * .85) return source;
        int side = Math.Max(drawnW, drawnH);
        side = Math.Min(Math.Min(w, h), side + 2 * (int)Math.Ceiling(side * .06));
        int x0 = Math.Clamp((minX + maxX + 1) / 2 - side / 2, 0, w - side), y0 = Math.Clamp((minY + maxY + 1) / 2 - side / 2, 0, h - side);
        return new CroppedBitmap(source, new System.Windows.Int32Rect(x0, y0, side, side));
    }

    private static BitmapDecoder? DecoderFor(Stream stream, ReadOnlySpan<byte> head)
    {
        const BitmapCreateOptions Options = BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.DelayCreation;
        const BitmapCacheOption Cache = BitmapCacheOption.None;
        return head switch
        {
            [0x89, 0x50, 0x4E, 0x47, ..] => new PngBitmapDecoder(stream, Options, Cache),
            [0x00, 0x00, 0x01, 0x00, ..] => new IconBitmapDecoder(stream, Options, Cache),
            [0xFF, 0xD8, 0xFF, ..] => new JpegBitmapDecoder(stream, Options, Cache),
            [0x42, 0x4D, ..] => new BmpBitmapDecoder(stream, Options, Cache),
            _ => null
        };
    }

    private static BitmapSource Sample(BitmapSource image)
    {
        var scaled = new TransformedBitmap(image, new ScaleTransform(16d / image.PixelWidth, 16d / image.PixelHeight));
        var sample = new WriteableBitmap(new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0));
        sample.Freeze();
        return sample;
    }

    private static Color? AccentOf(BitmapSource sample)
    {
        var pixels = new byte[sample.PixelWidth * sample.PixelHeight * 4];
        sample.CopyPixels(pixels, sample.PixelWidth * 4, 0);
        return ColorMath.Dominant(pixels) is { } main ? MusicVisuals.Toned(main.R / 255d, main.G / 255d, main.B / 255d, PanelTheme.Main) : null;
    }

    public static Color Fallback(string appKey)
        => Remembered("app\n" + appKey, key => s_palette[SHA256.HashData(Encoding.UTF8.GetBytes(key[4..]))[0] % s_palette.Length]);

    public Color AccentFor(Notice notice, NoticeAppRule? rule)
    {
        if (rule?.AccentColor is { Length: > 0 } chosen) return Remembered(chosen, text => (Color)ColorConverter.ConvertFromString(text));
        Get(notice.IconRef, out var accent);
        return accent ?? Fallback(notice.AppKey);
    }

    public Color? GlowFor(Notice notice, NoticeAppRule? rule, bool showsPicture)
    {
        if (rule?.AccentColor is { Length: > 0 }) return AccentFor(notice, rule);
        if (showsPicture && Get(notice.Picture, out var avatar) is not null) return avatar;
        if (Get(notice.IconRef, out var icon) is not null) return icon;
        return AccentFor(notice, rule);
    }

    private static Color Remembered(string key, Func<string, Color> make)
    {
        if (s_colors.TryGetValue(key, out var known)) return known;
        if (s_colors.Count >= 512) s_colors.Clear();
        return s_colors[key] = make(key);
    }
}
