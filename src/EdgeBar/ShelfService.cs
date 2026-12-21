using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

internal enum PasteResult { Pasted, Copied, Elevated, Busy }

internal sealed class ShelfService : IDisposable
{
    private readonly string _folder, _file, _pictures;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _save;
    private ClipboardWatch? _watch;
    private bool _unreadable;
    private readonly bool _apart;
    private readonly DispatcherTimer _lookForFolder;
    public bool Offline { get; private set; }
    public event Action? OfflineChanged;
    public ShelfData Data { get; private set; } = new();
    public event Action? Changed;
    public event Action<ClipEntry>? CopyCaptured;
    public Guid? ClipTab { get; private set; }
    public Guid? FileTab { get; private set; }
    public event Action? TabChanged;
    public void ShowTab(ShelfSide side, Guid? category)
    {
        if ((side == ShelfSide.Clipboard ? ClipTab : FileTab) == category) return;
        if (side == ShelfSide.Clipboard) ClipTab = category; else FileTab = category;
        TabChanged?.Invoke();
    }
    private Func<AppSettings> _settings = () => new();

    public ShelfService(string folder, Dispatcher dispatcher) : this(folder, dispatcher, false) { }
    public ShelfService(string folder, Dispatcher dispatcher, bool apart)
    {
        _folder = folder; _file = Path.Combine(folder, "shelf.dat"); _pictures = Path.Combine(folder, "shelf");
        _dispatcher = dispatcher; _apart = apart;
        _lookForFolder = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(30) };
        _lookForFolder.Tick += (_, _) => LookForFolder();
        _save = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(600) };
        _save.Tick += (_, _) => { _save.Stop(); Save(); };
        _expire = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMinutes(10) };
        _expire.Tick += (_, _) => Expire(raise: true);
        Load();
    }
    private readonly DispatcherTimer _expire;
    private bool _applied;

    public void Apply(AppSettings settings)
    {
        bool first = !_applied, kept = !first && _settings().ClipboardKeepHistory;
        _settings = () => settings; _applied = true;
        if (first && !settings.ClipboardKeepHistory && !_unreadable && Shelf.History(Data) is { Count: > 0 } left) Remove(left, raise: false);
        if (settings.ClipboardKeepHistory) { Expire(raise: !first); _expire.Start(); } else _expire.Stop();
        if (settings.ClipboardKeepHistory && !kept && !first) QueueSave();
        bool record = settings.ClipboardPage && settings.ClipboardRecord;
        if (record && _watch is null)
        {
            try { _watch = new ClipboardWatch(Copied, name => ClipboardExclusions.Excludes(_settings().ClipboardExcluded, name)); }
            catch (System.ComponentModel.Win32Exception) { _watch = null; }
        }
        else if (!record && _watch is not null) { _watch.Dispose(); _watch = null; }
    }

    private (Guid Id, uint Sequence) _original;

    internal void Copied(ClipCopy copy, ClipFormats formats)
    {
        if (Offline) return;
        var now = DateTimeOffset.Now;
        ClipEntry entry;
        bool replaced = false;
        if (copy.Png is { } png)
        {
            if (Shelf.RecentPicture(Data, copy.PixelWidth, copy.PixelHeight, now) is { } recent && PictureBytes(recent.Id) is { } known && known.AsSpan().SequenceEqual(png))
            {
                _original = (recent.Id, copy.Sequence);
                WriteRich(recent.Id, formats);
                return;
            }
            entry = new ClipEntry { Kind = ClipKind.Image, PixelWidth = copy.PixelWidth, PixelHeight = copy.PixelHeight, Copied = now, Source = copy.Source };
            if (!WritePicture(entry.Id, png)) return;
            Data.Clips.Insert(0, entry);
        }
        else
        {
            var incoming = new ClipEntry { Kind = Shelf.Classify(copy.Text), Text = copy.Text, Copied = now, Source = copy.Source };
            entry = Shelf.Add(Data, incoming);
            replaced = entry != incoming;
        }
        _original = (entry.Id, copy.Sequence);
        if (replaced || !formats.Empty) WriteRich(entry.Id, formats);
        ShelfRules.Apply(Data, entry);
        Changed?.Invoke();
        CopyCaptured?.Invoke(entry);
        if (_settings().ClipboardKeepHistory || entry.Kind == ClipKind.Image || Data.Kept(entry)) QueueSave();
    }

    private void Expire(bool raise)
    {
        var settings = _settings();
        if (!settings.ClipboardKeepHistory || _unreadable) return;
        if (Shelf.Expired(Data, settings.ClipboardKeepFor, DateTimeOffset.Now) is { Count: > 0 } gone) Remove(gone, raise);
    }

    public void Raise() => Changed?.Invoke();
    public void Edited() { Changed?.Invoke(); QueueSave(); }

    public void Remove(IEnumerable<ClipEntry> entries, bool raise = true)
    {
        var ids = new HashSet<Guid>();
        var filesToDelete = new List<string>();
        foreach (var entry in entries)
        {
            if (!ids.Add(entry.Id)) continue;
            if (entry.Kind == ClipKind.Image)
            {
                _pendingPictures.TryRemove(entry.Id, out _);
                _thumbs.Remove(entry.Id);
                filesToDelete.Add(PicturePath(entry.Id));
            }
            _pendingRich.TryRemove(entry.Id, out _);
            filesToDelete.AddRange(FormatPaths(entry.Id));
            if (_original.Id == entry.Id) _original = default;
        }
        if (ids.Count > 0) Data.Clips.RemoveAll(clip => ids.Contains(clip.Id));
        if (filesToDelete.Count > 0) QueueFileIo(() => DeleteFiles(filesToDelete));
        if (raise) Changed?.Invoke();
        QueueSave();
    }

    public void AddFiles(IEnumerable<string> paths, Guid? category)
    {
        var added = Shelf.AddFiles(Data, paths, category, DateTimeOffset.Now);
        foreach (var file in added) ShelfRules.Apply(Data, file);
        Edited();
    }
    public void RemoveFiles(IEnumerable<TransferFile> files)
    {
        var ids = files.Select(file => file.Id).ToHashSet();
        if (ids.Count > 0) Data.Files.RemoveAll(file => ids.Contains(file.Id));
        Edited();
    }

    private readonly Dictionary<Guid, (BitmapSource? Image, int Width, long Tick)> _thumbs = [];
    private readonly Dictionary<Guid, (int Width, List<Action<BitmapSource?>> Waiting)> _decoding = [];
    private readonly ConcurrentDictionary<Guid, byte[]> _pendingPictures = new();
    private readonly ConcurrentDictionary<Guid, ClipFormats> _pendingRich = new();
    private readonly object _fileIoGate = new();
    private Task _fileIo = Task.CompletedTask;
    private long _thumbClock;
    private int _thumbGen;
    private static int _reading;
    public static int Reading => Volatile.Read(ref _reading);
    private string PicturePath(Guid id) => Path.Combine(_pictures, id.ToString("N") + ".dat");
    private void QueueFileIo(Action work)
    {
        lock (_fileIoGate)
        {
            _fileIo = _fileIo.ContinueWith(_ => work(), TaskScheduler.Default);
        }
    }
    private static void DeleteFiles(List<string> paths)
    {
        foreach (var path in paths)
            try { File.Delete(path); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
    private bool WritePicture(Guid id, byte[] png)
    {
        if (_unreadable) return false;
        _pendingPictures[id] = png;
        QueueFileIo(() =>
        {
            try
            {
                Directory.CreateDirectory(_pictures);
                File.WriteAllBytes(PicturePath(id), png);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            finally { _pendingPictures.TryRemove(new KeyValuePair<Guid, byte[]>(id, png)); }
        });
        return true;
    }
    public byte[]? PictureBytes(Guid id)
    {
        if (_pendingPictures.TryGetValue(id, out var pending)) return pending;
        try
        {
            var path = PicturePath(id);
            if (!File.Exists(path)) return null;
            var bytes = File.ReadAllBytes(path);
            return bytes.AsSpan().StartsWith(PngSignature) ? bytes : ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException) { return null; }
    }
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    public BitmapSource? Picture(Guid id, int decodeWidth = 0)
    {
        if (decodeWidth > 0 && _thumbs.TryGetValue(id, out var known) && known.Width >= decodeWidth)
        {
            _thumbs[id] = (known.Image, known.Width, ++_thumbClock);
            return known.Image;
        }
        var image = Decode(id, decodeWidth);
        if (decodeWidth > 0) Keep(id, image, decodeWidth);
        return image;
    }
    public BitmapSource? CachedThumb(Guid id)
    {
        if (!_thumbs.TryGetValue(id, out var known)) return null;
        _thumbs[id] = (known.Image, known.Width, ++_thumbClock);
        return known.Image;
    }

    private readonly SemaphoreSlim _detailReader = new(1, 1);
    public async Task<BitmapSource?> ReadDetailPicture(Guid id, CancellationToken cancel)
    {
        await _detailReader.WaitAsync(cancel).ConfigureAwait(false);
        Interlocked.Increment(ref _reading);
        try { return await Task.Run(() => Decode(id, 0), cancel).ConfigureAwait(false); }
        finally { Interlocked.Decrement(ref _reading); _detailReader.Release(); }
    }
    private void Keep(Guid id, BitmapSource? image, int width)
    {
        _thumbs[id] = (image, width, ++_thumbClock);
        if (_thumbs.Count > 300) TrimCache(240);
    }
    internal void TrimCache(int maxThumbs)
    {
        int limit = Math.Max(0, maxThumbs);
        if (_thumbs.Count <= limit) return;
        if (limit == 0) { _thumbs.Clear(); return; }
        var victims = _thumbs.OrderBy(p => p.Value.Tick).Take(_thumbs.Count - limit).Select(p => p.Key).ToList();
        foreach (var key in victims) _thumbs.Remove(key);
    }
    public BitmapSource? Thumb(Guid id, int width, Action<BitmapSource?> arrived)
    {
        if (_thumbs.TryGetValue(id, out var known))
        {
            _thumbs[id] = (known.Image, known.Width, ++_thumbClock);
            if (known.Width >= width) return known.Image;
        }
        if (_decoding.TryGetValue(id, out var under) && under.Width >= width) { under.Waiting.Add(arrived); return known.Image; }
        var waiting = new List<Action<BitmapSource?>> { arrived };
        _decoding[id] = (width, waiting);
        var dispatcher = Dispatcher.CurrentDispatcher;
        int gen = Volatile.Read(ref _thumbGen);
        Interlocked.Increment(ref _reading);
        Task.Run(() =>
        {
            var image = gen == Volatile.Read(ref _thumbGen) ? Decode(id, width) : null;
            dispatcher.BeginInvoke(() =>
            {
                Interlocked.Decrement(ref _reading);
                if (gen != Volatile.Read(ref _thumbGen)) return;
                if (_decoding.TryGetValue(id, out var now) && now.Waiting == waiting) _decoding.Remove(id);
                Keep(id, image, width);
                foreach (var each in waiting) each(image);
            });
        });
        return known.Image;
    }
    private BitmapSource? Decode(Guid id, int decodeWidth)
    {
        try
        {
            if (_pendingPictures.TryGetValue(id, out var pending))
            {
                using var mem = new MemoryStream(pending, writable: false);
                return DecodeStream(mem, decodeWidth);
            }
            string path = PicturePath(id);
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> header = stackalloc byte[8];
            int read = stream.Read(header);
            stream.Position = 0;
            if (read == 8 && header.SequenceEqual(PngSignature))
                return DecodeStream(stream, decodeWidth);
            var raw = new byte[stream.Length];
            stream.ReadExactly(raw);
            var plain = ProtectedData.Unprotect(raw, null, DataProtectionScope.CurrentUser);
            using var decoded = new MemoryStream(plain, writable: false);
            return DecodeStream(decoded, decodeWidth);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException or NotSupportedException or ArgumentException or InvalidOperationException or FileFormatException)
        { return null; }
    }
    private static BitmapSource DecodeStream(Stream stream, int decodeWidth)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        if (decodeWidth > 0) bitmap.DecodePixelWidth = decodeWidth;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private string RichPath(Guid id, string format) => Path.Combine(_pictures, id.ToString("N") + "." + format);
    private List<string> FormatPaths(Guid id) => [RichPath(id, "formats"), RichPath(id, "html"), RichPath(id, "rtf")];

    private void WriteRich(Guid id, ClipFormats formats)
    {
        if (_unreadable) return;
        _pendingRich[id] = formats;
        QueueFileIo(() =>
        {
            try
            {
                DeleteFiles(FormatPaths(id));
                if (formats.Empty) return;
                Directory.CreateDirectory(_pictures);
                using var file = File.Create(RichPath(id, "formats"));
                formats.Write(file);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            finally { _pendingRich.TryRemove(new KeyValuePair<Guid, ClipFormats>(id, formats)); }
        });
    }

    private void ApplyRich(Guid id, DataObject data)
    {
        if (_pendingRich.TryGetValue(id, out var pending)) { pending.Apply(data); return; }
        try
        {
            var path = RichPath(id, "formats");
            if (File.Exists(path))
            {
                using var stream = File.OpenRead(path);
                ClipFormats.Read(stream).Apply(data);
                return;
            }
            foreach (var (suffix, format) in new[] { ("html", DataFormats.Html), ("rtf", DataFormats.Rtf) })
            {
                path = RichPath(id, suffix);
                if (File.Exists(path) && File.ReadAllText(path) is { Length: > 0 } text) data.SetData(format, text);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    public void DropRich(Guid id)
    {
        if (_original.Id == id) _original = default;
        WriteRich(id, new ClipFormats());
    }

    public bool Rest()
    {
        Interlocked.Increment(ref _thumbGen);
        _decoding.Clear();
        bool held = _thumbs.Count > 0 | ShelfFiles.Rest();
        _thumbs.Clear();
        return held;
    }

    private void Load()
    {
        if (_apart && !Directory.Exists(_folder))
        {
            Offline = true; Data = new(); _lookForFolder.Start();
            return;
        }
        try
        {
            byte[] bytes;
            try { bytes = File.ReadAllBytes(_file); }
            catch (FileNotFoundException) { return; }
            catch (DirectoryNotFoundException) when (!_apart) { return; }
            Data = ShelfData.Deserialize(bytes is [(byte)'{', ..] ? bytes : ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser));
            if (Shelf.TakeRich(Data) is { Count: > 0 } rich)
            {
                foreach (var (clip, html, rtf) in rich) WriteRich(clip.Id, ClipFormats.FromText(html, rtf));
                QueueSave();
            }
            RemoveStrays();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException or System.Text.Json.JsonException)
        { _unreadable = true; Data = new(); }
    }
    private void RemoveStrays()
    {
        try
        {
            if (!Directory.Exists(_pictures)) return;
            var ids = Data.Clips.Select(clip => clip.Id).ToHashSet();
            foreach (var file in Directory.EnumerateFiles(_pictures).ToList())
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var id) && !ids.Contains(id))
                    try { File.Delete(file); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
    public void QueueSave() { _save.Stop(); _save.Start(); }

    private void LookForFolder()
    {
        bool there;
        try { there = Directory.Exists(_folder); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { there = false; }
        if (!there) return;
        _lookForFolder.Stop();
        Offline = false;
        Load();
        if (_applied && _settings().ClipboardKeepHistory) Expire(raise: false);
        OfflineChanged?.Invoke();
        Changed?.Invoke();
    }
    internal Func<bool>? CanTrimAfterSave { get; set; }
    private Task _writing = Task.CompletedTask;
    public void Save(bool wait = false)
    {
        _save.Stop();
        if (_unreadable || Offline) return;
        var snapshot = Data.SnapshotForSave();
        bool trimAfter = !wait && HeapPages.Out && CanTrimAfterSave?.Invoke() == true;
        _writing = _writing.ContinueWith(_ => Write(snapshot, trimAfter), TaskScheduler.Default);
        if (wait)
        {
            Task fileIo;
            lock (_fileIoGate) fileIo = _fileIo;
            Task.WaitAll(fileIo, _writing);
        }
    }
    private void Write(ShelfData snapshot, bool trimAfter)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            var temp = _file + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 16384))
                snapshot.SerializeTo(stream);
            File.Move(temp, _file, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        if (trimAfter && HeapPages.Out) HeapPages.Trim();
    }
    public void Exit()
    {
        _expire.Stop();
        if (_settings().ClipboardKeepHistory) Expire(raise: false);
        else Remove(Shelf.History(Data), raise: false);
        Save(wait: true);
        try { if (Directory.Exists(DragFolder)) Directory.Delete(DragFolder, true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static string DragFolder => Path.Combine(Path.GetTempPath(), "EdgeBar", "Drag");
    public string? PictureFile(ClipEntry entry)
    {
        if (entry.Kind != ClipKind.Image || PictureBytes(entry.Id) is not { } png) return null;
        try
        {
            Directory.CreateDirectory(DragFolder);
            foreach (var old in Directory.EnumerateFiles(DragFolder).Where(file => DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromMinutes(10)).ToList())
                try { File.Delete(old); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            string path = Path.Combine(DragFolder, Loc.S("shelfservice.picture") + entry.Copied.ToLocalTime().ToString("yyyy-MM-dd HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".png");
            File.WriteAllBytes(path, png);
            return path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    public DataObject ClipData(ClipEntry entry, bool plain = false)
    {
        var data = new DataObject();
        if (!plain) ApplyRich(entry.Id, data);
        if (entry.Kind == ClipKind.Image)
        {
            if (PictureBytes(entry.Id) is { } png)
            {
                var image = BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                return Native.ClipboardPicture.ImageData(png, image, data);
            }
        }
        else data.SetText(entry.Text, TextDataFormat.UnicodeText);
        return data;
    }
    public static DataObject TextData(string text) { var data = new DataObject(); data.SetText(text, TextDataFormat.UnicodeText); return data; }
    public static DataObject FileData(IEnumerable<string> paths, bool move = false)
    {
        var list = new StringCollection(); list.AddRange(paths.ToArray());
        var data = new DataObject(); data.SetFileDropList(list);
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(move ? 2 : 1)));
        return data;
    }

    public bool Put(DataObject data)
    {
        try
        {
            Clipboard.SetDataObject(data, true);
            _watch?.IgnoreCurrent();
            return true;
        }
        catch (ExternalException) { return false; }
    }

    internal bool IsOriginal(ClipEntry entry, uint sequence) =>
        sequence != 0 && _original == (entry.Id, sequence);

    public bool Copy(ClipEntry entry, bool plain = false) =>
        (!plain && IsOriginal(entry, ClipboardWatch.GetClipboardSequenceNumber())) || Put(ClipData(entry, plain));

    public void Paste(ClipEntry entry, bool plain, Action<PasteResult> done)
    {
        if (!Copy(entry, plain)) { done(PasteResult.Busy); return; }
        PasteCurrent(done);
    }

    public IntPtr TypingTarget { get; set; }

    public void Paste(DataObject data, Action<PasteResult> done)
    {
        if (!Put(data)) { done(PasteResult.Busy); return; }
        PasteCurrent(done);
    }

    private void PasteCurrent(Action<PasteResult> done)
    {
        uint sequence = ClipboardWatch.GetClipboardSequenceNumber();
        var target = PasteInput.IsOther(PasteInput.Foreground) ? PasteInput.Foreground : TypingTarget;
        if (!PasteInput.IsOther(target)) target = WindowsHost.LastForeground;
        if (!PasteInput.IsOther(target)) { done(PasteResult.Copied); return; }
        bool helped = PasteInput.HasMoreRights(target);
        void Tried(bool sent) => done(helped ? PasteResult.Elevated : sent ? PasteResult.Pasted : PasteResult.Copied);
        long started = Environment.TickCount64;
        bool asked = false;
        var wait = new DispatcherTimer(DispatcherPriority.Input, _dispatcher) { Interval = TimeSpan.FromMilliseconds(20) };
        wait.Tick += (_, _) =>
        {
            bool late = Environment.TickCount64 - started > 1000;
            if (PasteInput.Foreground != target)
            {
                if (!asked) { asked = true; PasteInput.Activate(target); }
                if (late) { wait.Stop(); Tried(false); }
                return;
            }
            if (PasteInput.ModifiersDown) { if (late) { wait.Stop(); Tried(false); } return; }
            wait.Stop();
            if (sequence != ClipboardWatch.GetClipboardSequenceNumber()) { done(PasteResult.Busy); return; }
            if (helped) PasteThroughHelper(target, done);
            else Tried(PasteInput.SendPaste());
        };
        wait.Start();
    }

    public void Type(string text, Action<PasteResult> done)
    {
        var target = PasteInput.IsOther(PasteInput.Foreground) ? PasteInput.Foreground : TypingTarget;
        if (!PasteInput.IsOther(target)) target = WindowsHost.LastForeground;
        if (!PasteInput.IsOther(target)) { done(Put(TextData(text)) ? PasteResult.Copied : PasteResult.Busy); return; }
        bool helped = PasteInput.HasMoreRights(target);
        long started = Environment.TickCount64;
        bool asked = false;
        var wait = new DispatcherTimer(DispatcherPriority.Input, _dispatcher) { Interval = TimeSpan.FromMilliseconds(20) };
        void Copy() => done(Put(TextData(text)) ? PasteResult.Copied : PasteResult.Busy);
        wait.Tick += (_, _) =>
        {
            bool late = Environment.TickCount64 - started > 1000;
            if (PasteInput.Foreground != target)
            {
                if (!asked) { asked = true; PasteInput.Activate(target); }
                if (late) { wait.Stop(); Copy(); }
                return;
            }
            if (PasteInput.ModifiersDown) { if (late) { wait.Stop(); Copy(); } return; }
            wait.Stop();
            if (helped) TypeThroughHelper(target, text, done);
            else if (PasteInput.SendText(text)) done(PasteResult.Pasted);
            else Copy();
        };
        wait.Start();
    }

    private PasteHelper? _pasteHelper;
    private async void PasteThroughHelper(IntPtr target, Action<PasteResult> done)
    {
        _pasteHelper ??= new PasteHelper();
        bool pasted = await _pasteHelper.PasteAsync(target);
        _ = _dispatcher.BeginInvoke(() => done(pasted ? PasteResult.Pasted : PasteResult.Elevated));
    }
    private async void TypeThroughHelper(IntPtr target, string text, Action<PasteResult> done)
    {
        _pasteHelper ??= new PasteHelper();
        bool typed = await _pasteHelper.TypeAsync(target, text);
        _ = _dispatcher.BeginInvoke(() =>
        {
            if (typed) { done(PasteResult.Pasted); return; }
            done(Put(TextData(text)) ? PasteResult.Elevated : PasteResult.Busy);
        });
    }

    public void Dispose() { _expire.Stop(); _lookForFolder.Stop(); _watch?.Dispose(); _watch = null; _pasteHelper?.Dispose(); _pasteHelper = null; }
}
