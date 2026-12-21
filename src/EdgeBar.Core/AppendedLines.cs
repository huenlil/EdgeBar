using System.Buffers;

namespace EdgeBar.Core;

internal static class AppendedLines
{
    public delegate void Line(ReadOnlyMemory<byte> line);

    internal sealed class Scratch
    {
        private byte[]? _large;
        internal byte[] For(int capacity)
        {
            if (_large is null || _large.Length < capacity) _large = new byte[capacity];
            return _large;
        }
    }

    public static void Read(Stream stream, ref long offset, int chunk, int maxLine, byte[][] keys, Line line, Action dropped, Scratch? scratch = null)
    {
        int keyTail = 0;
        foreach (var key in keys) if (key.Length > keyTail) keyTail = key.Length;
        keyTail = Math.Max(0, keyTail - 1);
        long remaining = stream.Length - offset;
        if (remaining <= 0) return;
        stream.Seek(offset, SeekOrigin.Begin);
        int maxChunk = Math.Min(Math.Min(chunk, maxLine), 64 << 10);
        int minChunk = Math.Min(4096, maxChunk);
        int capacity = (int)Math.Clamp(remaining, minChunk, maxChunk);
        var pooled = ArrayPool<byte>.Shared.Rent(capacity);
        var buffer = pooled;
        // The bytes passed over so far of a line over the limit.
        long skipped = 0;
        bool skipping = false, held = false;
        try
        {
            int filled = 0, read;
            while ((read = stream.Read(buffer, filled, capacity - filled)) > 0)
            {
                int scan = filled;
                filled += read;
                int start = 0, newline;
                while ((newline = Array.IndexOf(buffer, (byte)'\n', scan, filled - scan)) >= 0)
                {
                    if (skipping)
                    {
                        if (held || Holds(buffer.AsSpan(start, newline - start), keys)) dropped();
                        skipping = held = false; offset += skipped; skipped = 0;
                    }
                    else line(buffer.AsMemory(start, newline - start));
                    scan = start = newline + 1;
                }
                offset += start;
                if (start > 0 && start < filled) Buffer.BlockCopy(buffer, start, buffer, 0, filled - start);
                filled -= start;
                if (filled < capacity) continue;
                // A single line fills the buffer: it grows up to the limit, beyond which the line is passed over.
                if (capacity < maxLine)
                {
                    capacity = (int)Math.Min(maxLine, capacity * 2L);
                    if (capacity > buffer.Length)
                    {
                        var larger = scratch?.For(capacity) ?? new byte[capacity];
                        Buffer.BlockCopy(buffer, 0, larger, 0, filled);
                        buffer = larger;
                    }
                }
                else
                {
                    held |= Holds(buffer.AsSpan(0, filled), keys);
                    skipping = true; skipped += filled - keyTail;
                    Buffer.BlockCopy(buffer, filled - keyTail, buffer, 0, keyTail);
                    filled = keyTail;
                }
            }
        }
        finally { ArrayPool<byte>.Shared.Return(pooled); }
    }

    public static bool Holds(ReadOnlySpan<byte> span, byte[][] keys)
    {
        foreach (var key in keys) if (span.IndexOf(key) >= 0) return true;
        return false;
    }
}
