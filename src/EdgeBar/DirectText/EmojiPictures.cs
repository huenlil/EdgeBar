using System.IO;

namespace EdgeBar;

internal static class EmojiPictures
{
    public static readonly bool Enabled = !File.Exists(Path.Combine(AppContext.BaseDirectory, "emoji-png-off"));
    public static int FontSize { get; private set; } = 64;

    private static readonly object Gate = new();
    private static Dictionary<string, (nint Data, int Length)>? _index;
    private static UnmanagedMemoryStream? _blob;

    public static (nint Data, int Length)? Find(string text)
    {
        var index = Index();
        return index.TryGetValue(text, out var found) ? found : null;
    }

    private static unsafe Dictionary<string, (nint Data, int Length)> Index()
    {
        lock (Gate)
        {
            if (_index is not null) return _index;
            _index = [];
            _blob = typeof(EmojiPictures).Assembly.GetManifestResourceStream("EdgeBar.EmojiPng.bin") as UnmanagedMemoryStream;
            if (_blob is null) return _index;
            byte* start = _blob.PositionPointer, p = start, end = start + _blob.Length;
            if (_blob.Length < 12 || p[0] != 'B' || p[1] != 'D' || p[2] != 'E' || p[3] != 'P') return _index;
            FontSize = *(int*)(p + 4);
            int count = *(int*)(p + 8);
            p += 12;
            for (int i = 0; i < count && p < end; i++)
            {
                int nameLength = *(ushort*)p; p += 2;
                string text = System.Text.Encoding.UTF8.GetString(p, nameLength); p += nameLength;
                int length = *(int*)p; p += 4;
                _index[text] = ((nint)p, length);
                p += length;
            }
            return _index;
        }
    }
}
