using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdgeBar.Protocol;

public sealed class NoticeMessage
{
    public int Version { get; set; } = NoticeProtocol.Version;
    public string Type { get; set; } = NoticeTypes.Notify;
    public string? EventId { get; set; }
    public string? ReplaceId { get; set; }
    public string? NativeId { get; set; }
    public string? Origin { get; set; }
    public string? AppName { get; set; }
    public string? AppId { get; set; }
    public string? Distro { get; set; }
    public string? Session { get; set; }
    public string? Icon { get; set; }
    public string? Title { get; set; }
    public string? Body { get; set; }
    public string? Category { get; set; }
    public string? Priority { get; set; }
    public string? Level { get; set; }
    public string? Align { get; set; }
    public double? Progress { get; set; }
    public int? ExitCode { get; set; }
    public long? DurationMs { get; set; }
    public string? Command { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public long? AgeMs { get; set; }
    public string? Kind { get; set; }
    public string? At { get; set; }
    public long? InMs { get; set; }
    public string? Until { get; set; }
    public long? LeadMs { get; set; }
    public bool? Stop { get; set; }
    public bool? Transient { get; set; }
    public List<NoticeActionInfo>? Actions { get; set; }
    public string? ActionKey { get; set; }
    public string? State { get; set; }
    public string? Detail { get; set; }
    public int? Reason { get; set; }
    public string? Result { get; set; }
    public string? Slot { get; set; }
    public string? Glow { get; set; }
    public string? Context { get; set; }
    public string? Picture { get; set; }
    public bool? HideIcon { get; set; }
    public bool? History { get; set; }
    public bool? Wait { get; set; }
    public long? TimeoutMs { get; set; }
    public bool? Waiting { get; set; }
    public string? NoticeId { get; set; }
    public string? Cursor { get; set; }
    public List<NoticeEntry>? Notices { get; set; }
    public string? Scope { get; set; }
    public List<NoticeQuestion>? Questions { get; set; }
    public string? Code { get; set; }
    public List<NoticeAnswer>? Answers { get; set; }
    public string? Call { get; set; }
    public string? Transcript { get; set; }
    public bool? Holds { get; set; }
}

public sealed class NoticeQuestion
{
    public string Id { get; set; } = "";
    public string? Header { get; set; }
    public string Question { get; set; } = "";
    public bool? MultiSelect { get; set; }
    public bool? AllowOther { get; set; }
    public List<NoticeOption>? Options { get; set; }
}

public sealed class NoticeOption
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string? Description { get; set; }
}

public sealed class NoticeAnswer
{
    public string Id { get; set; } = "";
    public List<string>? Keys { get; set; }
    public string? Text { get; set; }
}

public static class AgentSessionStates
{
    public const string Started = "started", Working = "working", Approval = "approval", Question = "question", Done = "done", Idle = "idle", Ended = "ended";
    public static readonly IReadOnlySet<string> All = new HashSet<string> { Started, Working, Approval, Question, Done, Idle, Ended };
}

public sealed class NoticeEntry
{
    public string Id { get; set; } = "";
    public string Origin { get; set; } = "";
    public string Source { get; set; } = "";
    public string? Distro { get; set; }
    public string? Key { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string? Context { get; set; }
    public string Category { get; set; } = "";
    public string? Kind { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public bool Unread { get; set; }
    public bool Shown { get; set; }
    public bool Waiting { get; set; }
    public bool Closed { get; set; }
}

public static class NoticeScopes
{
    public const string Cli = "cli", All = "all";
}

public sealed class NoticeListing
{
    public string Scope { get; set; } = NoticeScopes.Cli;
    public List<NoticeEntry> Notices { get; set; } = [];
}

public sealed class NoticeActionInfo
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string? Type { get; set; }
    public string? Value { get; set; }
    public string? Style { get; set; }
}

public static class NoticeActionTypes
{
    public const string Reply = "reply", Copy = "copy", Open = "open";
    public const string Primary = "primary";
}

public static class NoticeWaits
{
    public const string Action = "action", Dismissed = "dismissed", Expired = "expired", Replaced = "replaced";
}

public static class NoticeSlots
{
    public const string Island = "island", Usage = "usage", Music = "music", Monitor = "monitor", Clock = "clock", Transfer = "transfer", Devices = "devices";
    public static readonly IReadOnlySet<string> All = new HashSet<string> { Island, Usage, Music, Monitor, Clock, Transfer, Devices };
}

public static class NoticeTypes
{
    public const string Notify = "notify", Close = "close", Status = "status", Action = "action", Dismissed = "dismissed", Reply = "reply";
    public const string Result = "result";
    public const string List = "list", Remove = "remove";
    public const string Agent = "agent";
}

public static class NoticeResults
{
    public const string Accepted = "accepted", Updated = "updated", Duplicate = "duplicate", Filtered = "filtered", Rejected = "rejected";
}

public static class AgentStates
{
    public const string Server = "server", Monitor = "monitor", MonitorDenied = "monitor-denied", NoBus = "no-bus", Error = "error";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(NoticeMessage))]
[JsonSerializable(typeof(AgentBridgeConfig))]
[JsonSerializable(typeof(NoticeListing))]
[JsonSerializable(typeof(string))]
public sealed partial class NoticeJson : JsonSerializerContext;

public sealed class AgentBridgeConfig
{
    public string? Helper { get; set; }
    public string? Version { get; set; }
}

public static class NoticeProtocol
{
    public const int Version = 1;
    public const int MaxFrame = 64 * 1024;
    public const int MaxTitle = 256, MaxBody = 4000, MaxActions = 8, MaxField = 256, MaxActionValue = 2048;
    public const int MaxQuestions = 4, MaxOptions = 12, MaxOptionText = 512, MaxAnswerText = 4000, MaxCode = 4000;
    public const long MaxTimeoutMs = 30L * 60 * 1000, MinTimeoutMs = 1000;
    public const long MaxDurationMs = 36500L * 24 * 60 * 60 * 1000;

    public static string PipeName(int sessionId, string userSid)
        => $"EdgeBar.Notices.{sessionId}.{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(userSid)))[..16]}";

    public static byte[] Serialize(NoticeMessage message) => JsonSerializer.SerializeToUtf8Bytes(message, NoticeJson.Default.NoticeMessage);
    public static NoticeMessage? Deserialize(ReadOnlySpan<byte> json)
    {
        try { return JsonSerializer.Deserialize(json, NoticeJson.Default.NoticeMessage); }
        catch (JsonException) { return null; }
    }
    public static void Stamp(NoticeMessage message, DateTimeOffset now)
    {
        message.CreatedAt ??= now;
        message.AgeMs = Math.Clamp((long)(now - message.CreatedAt.Value).TotalMilliseconds, 0, MaxDurationMs);
    }

    public static NoticeMessage Reply(string result, string? reason = null, string? id = null)
        => new() { Type = NoticeTypes.Reply, Result = result, Detail = reason, EventId = id };

    public const int PageBudget = 48 * 1024;

    public static NoticeMessage ListPage(IReadOnlyList<NoticeEntry> entries, string? cursor, string scope, string? id)
    {
        int start = 0;
        if (ReadCursor(cursor) is var (ticks, after))
            while (start < entries.Count && ListOrder(entries[start], ticks, after) <= 0) start++;
        var page = new List<NoticeEntry>();
        int size = 512;
        for (int i = start; i < entries.Count; i++)
        {
            int length = JsonSerializer.SerializeToUtf8Bytes(entries[i], NoticeJson.Default.NoticeEntry).Length + 1;
            if (page.Count > 0 && size + length > PageBudget) break;
            page.Add(entries[i]);
            size += length;
        }
        bool more = start + page.Count < entries.Count;
        string? next = more ? page[^1].ReceivedAt.UtcTicks.ToString(CultureInfo.InvariantCulture) + ":" + page[^1].Id : null;
        return new() { Type = NoticeTypes.Reply, Result = NoticeResults.Accepted, EventId = id, Scope = scope, Notices = page, Cursor = next };
    }

    public static int ListOrder(NoticeEntry a, NoticeEntry b) => ListOrder(a, b.ReceivedAt.UtcTicks, b.Id);

    private static int ListOrder(NoticeEntry entry, long ticks, string id)
    {
        int byTime = ticks.CompareTo(entry.ReceivedAt.UtcTicks);
        return byTime != 0 ? byTime : string.CompareOrdinal(entry.Id, id);
    }

    private static (long Ticks, string Id)? ReadCursor(string? cursor)
    {
        int at = cursor?.IndexOf(':') ?? -1;
        return at > 0 && long.TryParse(cursor.AsSpan(0, at), NumberStyles.None, CultureInfo.InvariantCulture, out long ticks) ? (ticks, cursor![(at + 1)..]) : null;
    }

    public static NoticeMessage? ToAgent(string type, string instanceKey, string? actionKey = null)
    {
        var parts = instanceKey.Split(':');
        if (parts is not ["wsl", _, .., var session, var id] || !uint.TryParse(id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _)) return null;
        return new() { Type = type, Session = session.Length > 0 ? session : null, NativeId = id, ActionKey = actionKey };
    }

    public static string? Validate(NoticeMessage message)
    {
        if (message.Version < 1 || message.Version > Version) return "unsupported-version";
        if (message.Type is not (NoticeTypes.Notify or NoticeTypes.Close or NoticeTypes.Status or NoticeTypes.Action or NoticeTypes.Dismissed or NoticeTypes.Reply or NoticeTypes.Result
            or NoticeTypes.List or NoticeTypes.Remove or NoticeTypes.Agent))
            return "unknown-type";
        if (message.Type == NoticeTypes.Agent && (string.IsNullOrWhiteSpace(message.AppId) || string.IsNullOrWhiteSpace(message.Session) || message.State is null || !AgentSessionStates.All.Contains(message.State)))
            return "bad-agent";
        if (message.Type == NoticeTypes.Remove && string.IsNullOrWhiteSpace(message.NoticeId) && string.IsNullOrWhiteSpace(message.ReplaceId)) return "no-target";
        if (message.Type == NoticeTypes.Notify && string.IsNullOrWhiteSpace(message.Title) && string.IsNullOrWhiteSpace(message.Body) && message.ExitCode is null
            && message.Kind is not (NoticeTimes.Countdown or NoticeTimes.Stopwatch or NoticeTimes.Event) && message.Stop != true)
            return "empty";
        if ((message.Kind?.Length ?? 0) > NoticeTimes.MaxText || (message.At?.Length ?? 0) > NoticeTimes.MaxText || (message.Until?.Length ?? 0) > NoticeTimes.MaxText)
            return "bad-time";
        if (NoticeTimes.Check(message, DateTimeOffset.UtcNow, TimeZoneInfo.Local) is { } timeProblem) return timeProblem;
        if (message.Progress is { } progress && !(double.IsFinite(progress) && progress >= 0 && progress <= 1)) return "bad-progress";
        if (message.DurationMs is < 0 or > MaxDurationMs) return "bad-duration";
        if (message.AgeMs is < 0 or > MaxDurationMs) return "bad-age";
        if (message.TimeoutMs is < MinTimeoutMs or > MaxTimeoutMs) return "bad-timeout";
        ClipTexts(message);
        return null;
    }

    public static void ClipTexts(NoticeMessage message)
    {
        message.Title = Clip(message.Title, MaxTitle);
        message.Body = Clip(message.Body, MaxBody);
        message.EventId = Clip(message.EventId, MaxField);
        message.ReplaceId = Clip(message.ReplaceId, MaxField);
        message.NativeId = Clip(message.NativeId, MaxField);
        message.AppName = Clip(message.AppName, MaxField);
        message.AppId = Clip(message.AppId, MaxField);
        message.Distro = Clip(message.Distro, MaxField);
        message.Session = Clip(message.Session, MaxField);
        message.Icon = Clip(message.Icon, 1024);
        message.Command = Clip(message.Command, MaxField);
        message.Detail = Clip(message.Detail, 1024);
        message.Level = Clip(message.Level, NoticeTimes.MaxText);
        message.Align = Clip(message.Align, NoticeTimes.MaxText);
        message.Slot = Clip(message.Slot, NoticeTimes.MaxText);
        message.Glow = Clip(message.Glow, NoticeTimes.MaxText);
        message.Context = Clip(message.Context, MaxField);
        message.Picture = Clip(message.Picture, 1024);
        message.ActionKey = Clip(message.ActionKey, 64);
        message.NoticeId = Clip(message.NoticeId, MaxField);
        message.Cursor = Clip(message.Cursor, MaxField);
        message.Code = Clip(message.Code, MaxCode);
        message.Call = Clip(message.Call, 64);
        message.Transcript = Clip(message.Transcript, 1024);
        if (message.Questions is { } questions)
            message.Questions = questions.Where(q => q is not null && !string.IsNullOrWhiteSpace(q.Question)).Take(MaxQuestions).Select((q, i) => new NoticeQuestion
            {
                Id = Clip(string.IsNullOrWhiteSpace(q.Id) ? i.ToString(CultureInfo.InvariantCulture) : q.Id, 64)!, Header = Clip(q.Header, 64), Question = Clip(q.Question, MaxOptionText)!,
                MultiSelect = q.MultiSelect, AllowOther = q.AllowOther,
                Options = q.Options?.Where(o => o is not null && !string.IsNullOrWhiteSpace(o.Label)).Take(MaxOptions).Select((o, j) => new NoticeOption
                {
                    Key = Clip(string.IsNullOrWhiteSpace(o.Key) ? j.ToString(CultureInfo.InvariantCulture) : o.Key, 64)!, Label = Clip(o.Label, MaxOptionText)!, Description = Clip(o.Description, MaxOptionText)
                }).ToList()
            }).ToList();
        if (message.Answers is { } answers)
            message.Answers = answers.Where(a => a is not null && !string.IsNullOrWhiteSpace(a.Id)).Take(MaxQuestions).Select(a => new NoticeAnswer
            {
                Id = Clip(a.Id, 64)!, Keys = a.Keys?.Where(k => !string.IsNullOrWhiteSpace(k)).Take(MaxOptions).Select(k => Clip(k, 64)!).ToList(), Text = Clip(a.Text, MaxAnswerText)
            }).ToList();
        if (message.Actions is { } actions)
            message.Actions = actions.Where(a => a is not null && !string.IsNullOrWhiteSpace(a.Key) && !string.IsNullOrWhiteSpace(a.Label))
                .Take(MaxActions).Select(a => new NoticeActionInfo
                {
                    Key = Clip(a.Key, 64)!, Label = Clip(a.Label, 64)!, Type = Clip(a.Type, NoticeTimes.MaxText), Value = Clip(a.Value, MaxActionValue), Style = Clip(a.Style, NoticeTimes.MaxText)
                }).ToList();
    }

    public static bool Fits(NoticeMessage message) => Serialize(message).Length <= MaxFrame;

    // become a line break. Cuts at the limit without splitting a surrogate pair.
    public static string? Clip(string? text, int limit)
    {
        if (text is null) return null;
        var builder = new StringBuilder(Math.Min(text.Length, limit));
        int marks = 0;
        for (int i = 0; i < text.Length && builder.Length < limit; i++)
        {
            char c = text[i];
            bool pair = char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
            if (Unwanted(text, i, marks, out bool breaks)) { if (breaks) { builder.Append('\n'); marks = 0; } }
            else if (char.IsControl(c) && c is not ('\n' or '\t')) { if (c != '\r') { builder.Append(' '); marks = 0; } }
            else { builder.Append(c); if (pair) builder.Append(text[i + 1]); marks = Mark(text, i) ? marks + 1 : 0; }
            if (pair) i++;
        }
        if (builder.Length > limit) builder.Length = limit;
        if (builder.Length > 0 && char.IsHighSurrogate(builder[^1])) builder.Length--;
        return builder.ToString();
    }

    public static string Clean(string text, bool singleLine = false)
    {
        bool Pair(int index) => char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]);
        int i = 0, marks = 0;
        for (; i < text.Length; i++)
        {
            if (Unwanted(text, i, marks, out _) || singleLine && char.IsControl(text[i])) break;
            marks = Mark(text, i) ? marks + 1 : 0;
            if (Pair(i)) i++;
        }
        if (i == text.Length) return text;
        var builder = new StringBuilder(text.Length);
        builder.Append(text, 0, i);
        for (; i < text.Length; i++)
        {
            bool pair = Pair(i);
            if (Unwanted(text, i, marks, out bool breaks)) { if (breaks) { builder.Append(singleLine ? ' ' : '\n'); marks = 0; } }
            else if (singleLine && char.IsControl(text[i])) { if (text[i] != '\r') { builder.Append(' '); marks = 0; } }
            else { builder.Append(text[i]); if (pair) builder.Append(text[i + 1]); marks = Mark(text, i) ? marks + 1 : 0; }
            if (pair) i++;
        }
        return builder.ToString();
    }

    public const int MaxMarks = 4;

    private static bool Unwanted(string text, int index, int marks, out bool breaks)
    {
        var category = char.GetUnicodeCategory(text, index);
        breaks = category is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
        if (breaks) return true;
        char c = text[index];
        if (c is '\u115F' or '\u1160' or '\u3164' or '\uFFA0') return true;
        if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark) return marks >= MaxMarks;
        if (category != UnicodeCategory.Format || c is '\u200C' or '\u200D' or '\u200E' or '\u200F' or '\u061C') return false;
        return !(Tag(text, index) && AfterFlag(text, index));
    }

    private static bool Tag(string text, int index)
        => char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1])
            && char.ConvertToUtf32(text[index], text[index + 1]) is >= 0xE0020 and <= 0xE007F;

    private static bool AfterFlag(string text, int index)
    {
        int j = index, tags = 0;
        while (tags < MaxFlagTags - 1 && j >= 2 && Tag(text, j - 2) && !(text[j - 2] == '\uDB40' && text[j - 1] == '\uDC7F')) { j -= 2; tags++; }
        return j >= 2 && text[j - 2] == '\uD83C' && text[j - 1] == '\uDFF4';
    }

    public const int MaxFlagTags = 8;

    private static bool Mark(string text, int index) => char.GetUnicodeCategory(text, index) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark;
}

public static class NoticeFrames
{
    public static async Task WriteAsync(Stream stream, NoticeMessage message, CancellationToken cancellation = default)
    {
        var payload = NoticeProtocol.Serialize(message);
        if (payload.Length > NoticeProtocol.MaxFrame) throw new InvalidDataException("The message is larger than a frame may be.");
        var frame = new byte[4 + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, payload.Length);
        payload.CopyTo(frame, 4);
        await stream.WriteAsync(frame, cancellation).ConfigureAwait(false);
        await stream.FlushAsync(cancellation).ConfigureAwait(false);
    }

    // The next frame's payload, or null at the end of the stream. A frame over the limit, or a stream that ends inside a
    public static async Task<byte[]?> ReadAsync(Stream stream, CancellationToken cancellation = default)
    {
        var header = new byte[4];
        if (!await FillAsync(stream, header, cancellation).ConfigureAwait(false)) return null;
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 0 || length > NoticeProtocol.MaxFrame) throw new InvalidDataException("Frame length " + length + " is outside the limit.");
        var payload = new byte[length];
        if (length > 0 && !await FillAsync(stream, payload, cancellation).ConfigureAwait(false)) throw new InvalidDataException("The stream ended inside a frame.");
        return payload;
    }

    public static async Task<NoticeMessage?> ReadMessageAsync(Stream stream, CancellationToken cancellation = default)
    {
        var payload = await ReadAsync(stream, cancellation).ConfigureAwait(false);
        if (payload is null) return null;
        return NoticeProtocol.Deserialize(payload) ?? throw new InvalidDataException("A frame did not hold a notice message.");
    }

    public static async Task ReadEachAsync(Stream stream, Action<NoticeMessage> handle, Action<Exception> failed, CancellationToken cancellation = default)
    {
        while (await ReadMessageAsync(stream, cancellation).ConfigureAwait(false) is { } message)
        {
            try { handle(message); }
            catch (Exception ex) { failed(ex); }
        }
    }

    public static async Task<(NoticeMessage? Reply, bool Written)> ExchangeAsync(Stream stream, NoticeMessage message, TimeSpan wait, CancellationToken cancellation = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(wait);
        bool written = false;
        try
        {
            await WriteAsync(stream, message, limit.Token).ConfigureAwait(false);
            written = true;
            return (await ReadMessageAsync(stream, limit.Token).ConfigureAwait(false), true);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException) { return (null, written); }
    }

    private static async Task<bool> FillAsync(Stream stream, byte[] buffer, CancellationToken cancellation)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(read), cancellation).ConfigureAwait(false);
            if (n == 0)
            {
                if (read == 0) return false;
                throw new InvalidDataException("The stream ended inside a frame.");
            }
            read += n;
        }
        return true;
    }
}
