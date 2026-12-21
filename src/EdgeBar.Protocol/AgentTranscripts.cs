using System.Text;
using System.Text.Json;

namespace EdgeBar.Protocol;

public static class AgentTranscripts
{
    public const string InterruptMark = "[Request interrupted by user";

    public static JsonDocument? Record(string line)
    {
        if (line.Length < 2 || line[0] != '{') return null;
        try { return JsonDocument.Parse(line); }
        catch (JsonException) { return null; }
    }

    private static IEnumerable<JsonElement> Parts(JsonElement record, string type)
    {
        if (record.ValueKind != JsonValueKind.Object || !record.TryGetProperty("type", out var kind) || kind.ValueKind != JsonValueKind.String || kind.GetString() != type) yield break;
        if (!record.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("content", out var content)) yield break;
        if (content.ValueKind == JsonValueKind.String) { yield return content; yield break; }
        if (content.ValueKind != JsonValueKind.Array) yield break;
        foreach (var part in content.EnumerateArray()) yield return part;
    }

    private static string? Word(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static bool Interrupted(JsonElement record)
    {
        foreach (var part in Parts(record, "user"))
        {
            string? text = part.ValueKind == JsonValueKind.String ? part.GetString() : Word(part, "type") == "text" ? Word(part, "text") : null;
            if (text is not null && text.StartsWith(InterruptMark, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    public static void Calls(JsonElement record, string tool, string call, ISet<string> ids)
    {
        foreach (var part in Parts(record, "assistant"))
            if (Word(part, "type") == "tool_use" && Word(part, "name") == tool && Word(part, "id") is { Length: > 0 } id
                && AgentHook.Stamp(tool, part.TryGetProperty("input", out var input) ? input : default) == call)
                ids.Add(id);
    }

    public static bool Result(JsonElement record, ISet<string> ids)
    {
        if (ids.Count == 0) return false;
        foreach (var part in Parts(record, "user"))
            if (Word(part, "type") == "tool_result" && Word(part, "tool_use_id") is { } id && ids.Contains(id)) return true;
        return false;
    }

    public static long Length(string file)
    {
        try { var info = new FileInfo(file); return info.Exists ? info.Length : -1; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException) { return -1; }
    }

    public static List<string> Lines(string file, long from, long to)
    {
        var tail = new TranscriptTail(file, from);
        var lines = new List<string>();
        while (tail.Position < to)
        {
            long before = tail.Position;
            lines.AddRange(tail.Read((int)Math.Min(TranscriptTail.Chunk, to - before)));
            if (tail.Position == before) break;
        }
        return lines;
    }
}

public static class CodexTranscripts
{
    private static readonly byte[] TurnMark = "\"type\":\"turn_context\""u8.ToArray();
    private const int Block = 1 << 20, LongestLine = 1 << 20;
    private const long Furthest = 64L << 20;

    public static bool AutoReviewed(string? file) => Reviewer(file) is "auto_review" or "guardian_subagent";

    public static string? Reviewer(string? file)
    {
        if (string.IsNullOrEmpty(file)) return null;
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long position = stream.Length, stop = Math.Max(0, position - Furthest);
            var block = new byte[Block];
            byte[] rest = [];
            bool skipping = false;
            while (position > stop)
            {
                int size = (int)Math.Min(Block, position - stop);
                position -= size;
                stream.Seek(position, SeekOrigin.Begin);
                stream.ReadExactly(block, 0, size);
                ReadOnlySpan<byte> read = block.AsSpan(0, size);
                byte[] text;
                if (skipping)
                {
                    int end = read.LastIndexOf((byte)'\n');
                    if (end < 0) continue;
                    text = read[..(end + 1)].ToArray();
                    skipping = false;
                }
                else text = [.. read, .. rest];
                int first = position > 0 ? Array.IndexOf(text, (byte)'\n') : -1;
                if (first >= 0 || position == 0)
                {
                    ReadOnlySpan<byte> lines = text.AsSpan(first + 1);
                    while (lines.LastIndexOf(TurnMark) is >= 0 and var at)
                    {
                        int start = lines[..at].LastIndexOf((byte)'\n') + 1, length = lines[at..].IndexOf((byte)'\n');
                        var line = length < 0 ? lines[start..] : lines[start..(at + length)];
                        if (TurnReviewer(line, out string? reviewer)) return reviewer;
                        lines = lines[..start];
                    }
                }
                rest = first >= 0 ? text[..first] : text;
                if (rest.Length > LongestLine) { rest = []; skipping = true; }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException) { }
        return null;
    }

    private static bool TurnReviewer(ReadOnlySpan<byte> line, out string? reviewer)
    {
        reviewer = null;
        try
        {
            using var record = JsonDocument.Parse(line.ToArray());
            var root = record.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || type.GetString() != "turn_context") return false;
            if (root.TryGetProperty("payload", out var payload) && payload.ValueKind == JsonValueKind.Object
                && payload.TryGetProperty("approvals_reviewer", out var value) && value.ValueKind == JsonValueKind.String)
                reviewer = value.GetString();
            return true;
        }
        catch (JsonException) { return false; }
    }
}

public sealed class TranscriptTail(string file, long from)
{
    public const int Chunk = 1 << 20;

    public long Position { get; private set; } = Math.Max(0, from);
    private bool _skipping;

    public List<string> Read(int limit = Chunk)
    {
        var lines = new List<string>();
        byte[] bytes;
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < Position) { Position = stream.Length; _skipping = false; return lines; }
            if (stream.Length == Position) return lines;
            stream.Seek(Position, SeekOrigin.Begin);
            bytes = new byte[(int)Math.Min(Math.Clamp(limit, 1, Chunk), stream.Length - Position)];
            int read = 0;
            while (read < bytes.Length && stream.Read(bytes, read, bytes.Length - read) is > 0 and var n) read += n;
            if (read < bytes.Length) Array.Resize(ref bytes, read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException) { return lines; }
        int start = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != (byte)'\n') continue;
            if (_skipping) _skipping = false;
            else lines.Add(Encoding.UTF8.GetString(bytes, start, i - start).TrimEnd('\r'));
            start = i + 1;
        }
        if (start == 0 && bytes.Length >= Chunk) { _skipping = true; start = bytes.Length; }
        Position += start;
        return lines;
    }
}
