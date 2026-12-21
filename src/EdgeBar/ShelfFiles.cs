using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EdgeBar;

internal static class ShelfFiles
{
    private sealed class CacheEntry
    {
        public ImageSource? Image;
        public long Tick;
        public CacheEntry(ImageSource? image, long tick) { Image = image; Tick = tick; }
    }
    private sealed class LargeKeyComparer : IEqualityComparer<(string Path, int Pixels)>
    {
        public static readonly LargeKeyComparer Instance = new();
        public bool Equals((string Path, int Pixels) x, (string Path, int Pixels) y)
            => x.Pixels == y.Pixels && StringComparer.OrdinalIgnoreCase.Equals(x.Path, y.Path);
        public int GetHashCode((string Path, int Pixels) obj)
            => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Path), obj.Pixels);
    }

    private static readonly ConcurrentDictionary<string, CacheEntry> Icons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, FolderStats> Folders = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<(string Path, int Pixels), CacheEntry> Larges = new(LargeKeyComparer.Instance);
    private static long _clock;
    private static int _iconGen, _folderGen;

    public static event Action? Changed;
    public static event Action? IconsChanged;
    public static event Action? FoldersChanged;

    private sealed class AskedKeyComparer : IEqualityComparer<object>
    {
        public static readonly AskedKeyComparer Instance = new();
        public new bool Equals(object? x, object? y) => (x, y) switch
        {
            (string sx, string sy) => StringComparer.OrdinalIgnoreCase.Equals(sx, sy),
            (ValueTuple<string, int> lx, ValueTuple<string, int> ly) => LargeKeyComparer.Instance.Equals(lx, ly),
            _ => object.Equals(x, y)
        };
        public int GetHashCode(object obj) => obj switch
        {
            string s => StringComparer.OrdinalIgnoreCase.GetHashCode(s),
            ValueTuple<string, int> l => LargeKeyComparer.Instance.GetHashCode(l),
            _ => obj.GetHashCode()
        };
    }

    private static readonly object ReaderGate = new();
    private static readonly Queue<(int Gen, Action Work)> Reads = new();
    private static readonly ConcurrentDictionary<object, bool> Asked = new(AskedKeyComparer.Instance);
    private static bool _readerRunning;
    private static int _pending, _raised, _pendingEvents;
    private const int EventIcons = 1, EventFolders = 2;
    private const int IconReaderIdleMs = 30_000;

    public static int Pending => Volatile.Read(ref _pending);
    private static void Read(object key, Action<int> read)
    {
        if (!Asked.TryAdd(key, true)) return;
        int gen = Volatile.Read(ref _iconGen);
        Interlocked.Increment(ref _pending);
        lock (ReaderGate)
        {
            Reads.Enqueue((gen, () => read(gen)));
            if (!_readerRunning)
            {
                _readerRunning = true;
                var thread = new Thread(RunIconReader) { IsBackground = true, Name = "EdgeBar file icons" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
            else
            {
                Monitor.Pulse(ReaderGate);
            }
        }
    }
    private static void RunIconReader()
    {
        while (true)
        {
            (int Gen, Action Work) next;
            lock (ReaderGate)
            {
                if (Reads.Count == 0)
                {
                    Monitor.Wait(ReaderGate, IconReaderIdleMs);
                    if (Reads.Count == 0)
                    {
                        _readerRunning = false;
                        return;
                    }
                }
                next = Reads.Dequeue();
            }
            bool ran = false;
            try
            {
                if (next.Gen == Volatile.Read(ref _iconGen)) { next.Work(); ran = true; }
            }
            catch (Exception error) when (error is COMException or ExternalException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { }
            finally { Interlocked.Decrement(ref _pending); }
            if (ran) Raise(folders: false);
        }
    }

    public sealed class FolderStats
    {
        public int? Items;
        public long? Size;
        private int _counting;
        public bool Counting => Volatile.Read(ref _counting) != 0;
        internal bool TryStartCounting() => Interlocked.CompareExchange(ref _counting, 1, 0) == 0;
        internal void StopCounting() => Volatile.Write(ref _counting, 0);
    }

    public static bool Exists(string path) => Facts(path).Exists;
    public static bool IsFolder(string path) => Facts(path).Folder;
    public static long? FileSize(string path) => Facts(path) is { Exists: true, Folder: false } facts ? facts.Size : null;
    public static DateTime? Modified(string path) => Facts(path).Modified;

    public readonly record struct PathFacts(bool Exists, bool Folder, long? Size, DateTime? Modified);
    private static readonly TimeSpan FactsFor = TimeSpan.FromMilliseconds(750);
    private static readonly ConcurrentDictionary<string, (long At, PathFacts Facts)> Known = new(StringComparer.OrdinalIgnoreCase);
    public static PathFacts Facts(string path)
    {
        long now = Environment.TickCount64;
        if (Known.TryGetValue(path, out var known) && now - known.At < FactsFor.TotalMilliseconds) return known.Facts;
        var facts = ReadFacts(path);
        if (Known.Count > 4096) Known.Clear();
        Known[path] = (now, facts);
        return facts;
    }
    private static PathFacts ReadFacts(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (file.Exists) return new PathFacts(true, false, file.Length, file.LastWriteTime);
            var folder = new DirectoryInfo(path);
            return folder.Exists ? new PathFacts(true, true, null, folder.LastWriteTime) : default;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException) { return default; }
    }

    private static readonly EnumerationOptions TopOnly = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint
    };
    private static readonly EnumerationOptions RootTopOnly = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true
    };
    private const int MaxFolderEntries = 10_000;
    private const long MaxFolderMs = 400;
    private static readonly ConcurrentQueue<(string Path, FolderStats Stats, int Gen)> FolderQueue = new();
    private static int _folderWorker;

    public static FolderStats Folder(string path)
    {
        var stats = Folders.GetOrAdd(path, _ => new FolderStats());
        if (stats.Items is null && stats.TryStartCounting())
        {
            int gen = Volatile.Read(ref _folderGen);
            FolderQueue.Enqueue((path, stats, gen));
            StartFolderWorker();
        }
        return stats;
    }
    private static void StartFolderWorker()
    {
        if (Interlocked.CompareExchange(ref _folderWorker, 1, 0) != 0) return;
        _ = Task.Run(DrainFolderQueue);
    }
    private static void DrainFolderQueue()
    {
        try
        {
            while (true)
            {
                while (FolderQueue.TryDequeue(out var work))
                {
                    if (work.Gen != Volatile.Read(ref _folderGen)) { work.Stats.StopCounting(); continue; }
                    CountFolder(work.Path, work.Stats, work.Gen);
                }
                Volatile.Write(ref _folderWorker, 0);
                if (FolderQueue.IsEmpty || Interlocked.CompareExchange(ref _folderWorker, 1, 0) != 0) return;
            }
        }
        catch
        {
            Volatile.Write(ref _folderWorker, 0);
            if (!FolderQueue.IsEmpty) StartFolderWorker();
        }
    }
    private static void CountFolder(string path, FolderStats stats, int gen)
    {
        var watch = Stopwatch.StartNew();
        int topItems = 0, entries = 0;
        long total = 0;
        bool exceeded = false;
        var stack = new Stack<string>();
        try
        {
            foreach (var info in new DirectoryInfo(path).EnumerateFileSystemInfos("*", RootTopOnly))
            {
                topItems++;
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                entries++;
                if (!exceeded)
                {
                    if (entries > MaxFolderEntries || ((entries & 63) == 0 && watch.ElapsedMilliseconds >= MaxFolderMs))
                    {
                        exceeded = true;
                        stack.Clear();
                    }
                    else if ((info.Attributes & FileAttributes.Directory) != 0)
                    {
                        stack.Push(info.FullName);
                    }
                    else if (info is FileInfo file)
                    {
                        total += file.Length;
                    }
                }
                if ((topItems & 63) == 0 && gen != Volatile.Read(ref _folderGen)) { stats.StopCounting(); return; }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            stats.Items = topItems;
            stats.StopCounting();
            if (gen == Volatile.Read(ref _folderGen)) Raise(folders: true);
            return;
        }
        if (gen != Volatile.Read(ref _folderGen)) { stats.StopCounting(); return; }
        stats.Items = topItems;
        Raise(folders: true);

        while (stack.Count > 0 && !exceeded)
        {
            if (gen != Volatile.Read(ref _folderGen)) { stats.StopCounting(); return; }
            if (watch.ElapsedMilliseconds >= MaxFolderMs) { exceeded = true; break; }
            string current = stack.Pop();
            try
            {
                foreach (var info in new DirectoryInfo(current).EnumerateFileSystemInfos("*", TopOnly))
                {
                    if (++entries > MaxFolderEntries) { exceeded = true; break; }
                    if ((entries & 63) == 0)
                    {
                        if (gen != Volatile.Read(ref _folderGen)) { stats.StopCounting(); return; }
                        if (watch.ElapsedMilliseconds >= MaxFolderMs) { exceeded = true; break; }
                    }
                    if ((info.Attributes & FileAttributes.Directory) != 0)
                    {
                        if ((info.Attributes & FileAttributes.ReparsePoint) == 0) stack.Push(info.FullName);
                    }
                    else if (info is FileInfo file)
                    {
                        total += file.Length;
                    }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) { }
        }
        if (!exceeded && gen == Volatile.Read(ref _folderGen)) stats.Size = total;
        stats.StopCounting();
        if (gen == Volatile.Read(ref _folderGen)) Raise(folders: true);
    }

    public static void Forget(string path) => Folders.TryRemove(path, out _);
    private static void Raise(bool folders)
    {
        Interlocked.Or(ref _pendingEvents, folders ? EventFolders : EventIcons);
        ScheduleRaise();
    }
    private static void ScheduleRaise()
    {
        if (Interlocked.Exchange(ref _raised, 1) != 0) return;
        if (Application.Current is not { } app) { Volatile.Write(ref _raised, 0); return; }
        app.Dispatcher.BeginInvoke(DispatchEvents);
    }
    private static void DispatchEvents()
    {
        int mask = Interlocked.Exchange(ref _pendingEvents, 0);
        Volatile.Write(ref _raised, 0);
        if (Volatile.Read(ref _pendingEvents) != 0) ScheduleRaise();
        if ((mask & EventIcons) != 0) IconsChanged?.Invoke();
        if ((mask & EventFolders) != 0) FoldersChanged?.Invoke();
        if (mask != 0) Changed?.Invoke();
    }

    public static bool Rest()
    {
        Interlocked.Increment(ref _iconGen);
        Interlocked.Increment(ref _folderGen);
        bool held = !Icons.IsEmpty || !Types.IsEmpty || !Folders.IsEmpty || !Larges.IsEmpty || !Known.IsEmpty;
        Icons.Clear(); Types.Clear(); Folders.Clear(); Larges.Clear(); Known.Clear(); Asked.Clear();
        return held;
    }

    internal static void TrimCache(int maxIcons, int maxLarges)
    {
        TrimIcons(Math.Max(0, maxIcons));
        TrimLarges(Math.Max(0, maxLarges));
        long now = Environment.TickCount64;
        foreach (var pair in Known)
            if (now - pair.Value.At >= FactsFor.TotalMilliseconds) Known.TryRemove(pair.Key, out _);
        if (Types.Count > Math.Max(maxIcons, 256)) Types.Clear();
        if (Folders.Count > 256) Folders.Clear();
    }
    private static void TrimIcons(int limit)
    {
        if (Icons.Count <= limit) return;
        if (limit == 0)
        {
            foreach (var key in Icons.Keys)
                if (Icons.TryRemove(key, out _)) Asked.TryRemove(key, out _);
            return;
        }
        var victims = Icons.Select(p => (p.Key, Tick: Volatile.Read(ref p.Value.Tick))).OrderBy(x => x.Tick).Take(Icons.Count - limit).ToList();
        foreach (var (key, _) in victims)
            if (Icons.TryRemove(key, out _)) Asked.TryRemove(key, out _);
    }
    private static void TrimLarges(int limit)
    {
        if (Larges.Count <= limit) return;
        if (limit == 0)
        {
            foreach (var key in Larges.Keys)
                if (Larges.TryRemove(key, out _)) Asked.TryRemove(key, out _);
            return;
        }
        var victims = Larges.Select(p => (p.Key, Tick: Volatile.Read(ref p.Value.Tick))).OrderBy(x => x.Tick).Take(Larges.Count - limit).ToList();
        foreach (var (key, _) in victims)
            if (Larges.TryRemove(key, out _)) Asked.TryRemove(key, out _);
    }

    public static ImageSource? Icon(string path)
    {
        if (Icons.TryGetValue(path, out var known))
        {
            Volatile.Write(ref known.Tick, Interlocked.Increment(ref _clock));
            return known.Image;
        }
        Read(path, gen =>
        {
            var image = ReadIcon(path);
            if (gen != Volatile.Read(ref _iconGen)) return;
            Icons[path] = new CacheEntry(image, Interlocked.Increment(ref _clock));
            if (Icons.Count > 1000) TrimIcons(800);
        });
        return null;
    }
    private static ImageSource? ReadIcon(string path)
    {
        ImageSource? icon = null;
        var info = new ShellFileInfo();
        uint flags = 0x100u | (Exists(path) ? 0 : 0x10u);
        if (SHGetFileInfoW(path, 0x80, ref info, (uint)Marshal.SizeOf<ShellFileInfo>(), flags) != IntPtr.Zero && info.Icon != IntPtr.Zero)
        {
            try
            {
                var made = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                int stride = made.PixelWidth * 4;
                var bits = new byte[stride * made.PixelHeight];
                new FormatConvertedBitmap(made, PixelFormats.Pbgra32, null, 0).CopyPixels(bits, stride, 0);
                var source = BitmapSource.Create(made.PixelWidth, made.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, bits, stride);
                source.Freeze(); icon = source;
            }
            catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException) { }
            finally { DestroyIcon(info.Icon); }
        }
        return icon;
    }
    public static string TypeName(string path)
    {
        if (Types.TryGetValue(path, out var known)) return known;
        var info = new ShellFileInfo();
        string name = SHGetFileInfoW(path, 0x80, ref info, (uint)Marshal.SizeOf<ShellFileInfo>(), 0x400u | (Exists(path) ? 0 : 0x10u)) != IntPtr.Zero ? info.TypeName ?? "" : "";
        Types[path] = name;
        return name;
    }

    private static readonly HashSet<string> PictureTypes = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".jfif", ".bmp", ".gif", ".webp", ".tif", ".tiff", ".ico" };
    public static ImageSource? Large(string path, int pixels)
    {
        pixels = pixels <= 32 ? 32 : pixels <= 48 ? 48 : pixels <= 64 ? 64 : pixels <= 96 ? 96 : 128;
        var key = (path, pixels);
        if (Larges.TryGetValue(key, out var known))
        {
            Volatile.Write(ref known.Tick, Interlocked.Increment(ref _clock));
            return known.Image;
        }
        Read(key, gen =>
        {
            var shellImage = ShellImage(path, pixels);
            if (gen != Volatile.Read(ref _iconGen)) return;
            Larges[key] = new CacheEntry(shellImage, Interlocked.Increment(ref _clock));
            if (Larges.Count > 600) TrimLarges(480);
            if (!File.Exists(path) || !PictureTypes.Contains(Path.GetExtension(path))) return;
            Interlocked.Increment(ref _pending);
            _ = Task.Run(() =>
            {
                bool updated = false;
                try
                {
                    if (gen == Volatile.Read(ref _iconGen) && Thumbnail(path, pixels) is { } picture && gen == Volatile.Read(ref _iconGen))
                    {
                        Larges[key] = new CacheEntry(picture, Interlocked.Increment(ref _clock));
                        updated = true;
                    }
                }
                finally { Interlocked.Decrement(ref _pending); }
                if (updated) Raise(folders: false);
            });
        });
        return null;
    }
    private static ImageSource? ShellImage(string path, int pixels)
    {
        IntPtr bitmap = IntPtr.Zero, screen = IntPtr.Zero;
        try
        {
            var id = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out var factory) != 0 || factory is null) return null;
            try { if (factory.GetImage(new ImageSize { Width = pixels, Height = pixels }, 4, out bitmap) != 0 || bitmap == IntPtr.Zero) return null; }
            finally { Marshal.ReleaseComObject(factory); }
            if (GetObjectW(bitmap, Marshal.SizeOf<BitmapShape>(), out var shape) == 0 || shape.Width <= 0 || shape.Height <= 0) return null;
            int width = shape.Width, height = shape.Height, stride = width * 4;
            var bits = new byte[stride * height];
            var header = new BitmapHeader { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            screen = GetDC(IntPtr.Zero);
            if (GetDIBits(screen, bitmap, 0, (uint)height, bits, ref header, 0) == 0) return null;
            bool clear = true;
            for (int i = 3; i < bits.Length && clear; i += 4) clear = bits[i] == 0;
            if (clear) for (int i = 3; i < bits.Length; i += 4) bits[i] = 255;
            var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bits, stride);
            source.Freeze();
            return source;
        }
        catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException or InvalidCastException) { return null; }
        finally
        {
            if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
        }
    }
    private static ImageSource? Thumbnail(string path, int pixels)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 64L * 1024 * 1024) return null;
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            int width = frame.PixelWidth, height = frame.PixelHeight;
            if (width <= 0 || height <= 0) return null;
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width >= height) image.DecodePixelWidth = Math.Min(width, pixels); else image.DecodePixelHeight = Math.Min(height, pixels);
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException
            or COMException or FileFormatException or OutOfMemoryException or OverflowException) { return null; }
    }
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(ImageSize size, int flags, out IntPtr bitmap);
    }
    [StructLayout(LayoutKind.Sequential)] private struct ImageSize { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapShape { public int Type, Width, Height, WidthBytes; public ushort Planes, BitsPixel; public IntPtr Bits; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapHeader { public int Size, Width, Height; public ushort Planes, BitCount; public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? item);
    [DllImport("gdi32.dll")] private static extern int GetObjectW(IntPtr handle, int size, out BitmapShape shape);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr context, IntPtr bitmap, uint start, uint lines, [Out] byte[] bits, ref BitmapHeader header, uint usage);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr context);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SHGetFileInfoW(string path, uint attributes, ref ShellFileInfo info, uint size, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
}
