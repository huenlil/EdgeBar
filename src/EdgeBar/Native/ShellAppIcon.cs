using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EdgeBar.Native;

internal static class ShellAppIcon
{
    public static Task<byte[]?> PngAsync(string appUserModelId, int size = 128)
        => string.IsNullOrWhiteSpace(appUserModelId) ? Task.FromResult<byte[]?>(null) : ReadAsync(@"shell:AppsFolder\" + appUserModelId, size);

    public static Task<byte[]?> FilePngAsync(string path, int size = 128) => ReadAsync(path, size, program: true);

    private static readonly object s_workerGate = new();
    private static readonly Queue<Action> s_queue = new();
    private static Thread? s_thread;
    private static readonly TimeSpan WorkerIdle = TimeSpan.FromSeconds(15);

    internal static Task<T> RunOnStaAsync<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (s_workerGate)
        {
            s_queue.Enqueue(() =>
            {
                try { done.SetResult(work()); }
                catch (Exception ex) { done.SetException(ex); }
            });
            if (s_thread is null)
            {
                s_thread = new Thread(RunWorker) { IsBackground = true, Name = "EdgeBar shell STA" };
                s_thread.SetApartmentState(ApartmentState.STA);
                s_thread.Start();
            }
            else
                Monitor.Pulse(s_workerGate);
        }
        return done.Task;
    }

    private static void RunWorker()
    {
        while (true)
        {
            Action job;
            lock (s_workerGate)
            {
                while (s_queue.Count == 0)
                {
                    if (!Monitor.Wait(s_workerGate, WorkerIdle))
                    {
                        s_thread = null;
                        return;
                    }
                }
                job = s_queue.Dequeue();
            }
            job();
        }
    }

    private static Task<byte[]?> ReadAsync(string parsingName, int size, bool program = false)
        => RunOnStaAsync(() =>
        {
            try { return (program ? FromResources(parsingName, size) : null) ?? Read(parsingName, size); }
            catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException or IOException or NotSupportedException) { return null; }
        });

    private static byte[]? Read(string parsingName, int size)
    {
        string? target = parsingName.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase) ? Target(parsingName) : null;
        if (target is not null && TargetMissing(target)) return null;
        var factoryId = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref factoryId, out var factory) != 0 || factory is null) return null;
        IntPtr bitmap = IntPtr.Zero;
        try
        {
            if (factory.GetImage(new NativeSize { Width = size, Height = size }, IconOnly | BiggerSizeOk, out bitmap) != 0 || bitmap == IntPtr.Zero) return null;
            if (Pixels(bitmap) is not { } source) return null;
            if (target is not null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && SmallInMiddle(source)
                && FromResources(target, size) is { } own)
                return own;
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }
        finally
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            Marshal.ReleaseComObject(factory);
        }
    }

    private static string? Target(string parsingName)
    {
        var itemId = typeof(IShellItem2).GUID;
        if (SHCreateItemFromParsingName2(parsingName, IntPtr.Zero, ref itemId, out var item) != 0 || item is null) return null;
        try
        {
            var key = new PropertyKey { Format = new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), Id = 2 };
            if (item.GetString(ref key, out var target) != 0 || target is not { Length: > 3 }) return null;
            return char.IsAsciiLetter(target[0]) && target[1] == ':' && target[2] == '\\' ? target : null;
        }
        finally { Marshal.ReleaseComObject(item); }
    }

    private static bool TargetMissing(string target) => !File.Exists(target) && !Directory.Exists(target);

    internal static bool SmallInMiddle(BitmapSource source)
    {
        int width = source.PixelWidth, height = source.PixelHeight, stride = width * 4;
        if (width < 8 || height < 8) return false;
        var pixels = new byte[stride * height];
        source.CopyPixels(pixels, stride, 0);
        int left = width, right = -1, top = height, bottom = -1;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                if (pixels[y * stride + x * 4 + 3] > 128)
                {
                    left = Math.Min(left, x); right = Math.Max(right, x);
                    top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                }
        return right >= 0 && left >= width / 4 && right < width - width / 4 && top >= height / 4 && bottom < height - height / 4;
    }

    private static byte[]? FromResources(string path, int size)
    {
        var icons = new IntPtr[1];
        if (PrivateExtractIcons(path, 0, size, size, icons, null, 1, 0) is 0 or uint.MaxValue || icons[0] == IntPtr.Zero) return null;
        try
        {
            var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icons[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }
        finally { DestroyIcon(icons[0]); }
    }

    private static BitmapSource? Pixels(IntPtr bitmap)
    {
        var section = new DibSection();
        if (GetObject(bitmap, Marshal.SizeOf<DibSection>(), ref section) == 0) return null;
        int width = section.Width, height = Math.Abs(section.Height);
        if (width <= 0 || height <= 0 || section.BitsPerPixel != 32 || section.Bits == IntPtr.Zero) return null;
        int stride = width * 4;
        var pixels = new byte[stride * height];
        bool bottomUp = section.HeaderHeight > 0;
        for (int row = 0; row < height; row++)
            Marshal.Copy(section.Bits + (bottomUp ? height - 1 - row : row) * stride, pixels, row * stride, stride);
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        source.Freeze();
        return source;
    }

    private const int BiggerSizeOk = 0x1, IconOnly = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize { public int Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DibSection
    {
        public int Type, Width, Height, WidthBytes;
        public ushort Planes, BitsPerPixel;
        public IntPtr Bits;
        public int HeaderSize, HeaderWidth, HeaderHeight;
        public ushort HeaderPlanes, HeaderBitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
        public int Mask0, Mask1, Mask2;
        public IntPtr Section;
        public int Offset;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, int flags, out IntPtr bitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Format; public uint Id; }

    [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
    {
        void BindToHandler(); void GetParent(); void GetDisplayName(); void GetAttributes(); void Compare();
        void GetPropertyStore(); void GetPropertyStoreWithCreateObject(); void GetPropertyStoreForKeys(); void GetPropertyDescriptionList();
        void Update(); void GetProperty(); void GetCLSID(); void GetFileTime(); void GetInt32();
        [PreserveSig] int GetString(ref PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] out string? value);
    }

    [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = true, EntryPoint = "SHCreateItemFromParsingName")]
    private static extern int SHCreateItemFromParsingName2(string path, IntPtr bindContext, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem2? item);

    [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? item);

    [DllImport("gdi32")] private static extern int GetObject(IntPtr handle, int size, ref DibSection section);
    [DllImport("gdi32")] private static extern bool DeleteObject(IntPtr handle);

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string file, int index, int width, int height, [Out] IntPtr[] icons, [Out] uint[]? ids, uint count, uint flags);

    [DllImport("user32")] private static extern bool DestroyIcon(IntPtr icon);
}
