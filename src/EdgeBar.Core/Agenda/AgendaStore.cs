using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;

namespace EdgeBar.Core.Agenda;

public enum AgendaReadState { Empty, Loaded, Recovered, Unavailable, Denied }

public sealed record AgendaRead(AgendaReadState State, AgendaData Data, string? KeptAs = null)
{
    public bool Writable => State is AgendaReadState.Empty or AgendaReadState.Loaded or AgendaReadState.Recovered;
}

public sealed class AgendaStore(string directory)
{
    public const string FileName = "agenda.json";
    public const int Format = 1;
    public string DirectoryPath { get; } = directory;
    public string FilePath => Path.Combine(DirectoryPath, FileName);

    private static readonly JsonSerializerOptions Written = new() { WriteIndented = true, Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    public AgendaRead Read(DateTime now)
    {
        string text;
        try
        {
            if (!File.Exists(FilePath)) return new(AgendaReadState.Empty, new());
            text = File.ReadAllText(FilePath);
        }
        catch (UnauthorizedAccessException) { return new(AgendaReadState.Denied, new()); }
        catch (IOException) { return new(AgendaReadState.Unavailable, new()); }
        AgendaData data;
        try { data = Parse(text); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            try { return new(AgendaReadState.Recovered, new(), KeepBroken(now)); }
            catch (UnauthorizedAccessException) { return new(AgendaReadState.Denied, new()); }
            catch (IOException) { return new(AgendaReadState.Unavailable, new()); }
        }
        return new(AgendaReadState.Loaded, data);
    }

    private string KeepBroken(DateTime now)
    {
        var stamp = now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var name = $"agenda.broken-{stamp}.json";
        for (int i = 2; File.Exists(Path.Combine(DirectoryPath, name)); i++) name = $"agenda.broken-{stamp}-{i}.json";
        File.Move(FilePath, Path.Combine(DirectoryPath, name));
        return name;
    }

    private static readonly System.Text.Encoding Utf8NoBom = new System.Text.UTF8Encoding(false);

    public void Write(AgendaData data) => Write(Serialize(data));
    public void Write(string text)
    {
        Directory.CreateDirectory(DirectoryPath);
        var temporary = FilePath + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            using (var writer = new StreamWriter(stream, Utf8NoBom, leaveOpen: true)) writer.Write(text);
            stream.Flush(true);
        }
        File.Move(temporary, FilePath, true);
    }

    public static string Serialize(AgendaData data)
    {
        var root = data.Extra?.DeepClone().AsObject() ?? [];
        root["format"] = Format;
        root["events"] = new JsonArray([.. data.Events.Select(Node)]);
        root["todos"] = new JsonArray([.. data.Todos.Select(Node)]);
        var notes = new JsonObject();
        foreach (var (day, text) in data.Notes.Where(pair => !string.IsNullOrWhiteSpace(pair.Value)).OrderBy(pair => pair.Key)) notes[AgendaTime.Text(day)] = text;
        root["notes"] = notes;
        if (data.RemindedTo is { } reminded) root["remindedTo"] = AgendaTime.Text(AgendaTime.Second(reminded));
        else root.Remove("remindedTo");
        return root.ToJsonString(Written);
    }

    public static AgendaData Parse(string text)
    {
        var root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject
            ?? throw new JsonException("agenda.json is not an object");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var data = new AgendaData { Extra = Rest(root, "format", "events", "todos", "notes", "remindedTo"), RemindedTo = AgendaTime.Parse(Text(root["remindedTo"])) };
        foreach (var node in root["events"] as JsonArray ?? [])
            if (node is JsonObject item && Event(item) is { } read && ids.Add(read.Id)) data.Events.Add(read);
        foreach (var node in root["todos"] as JsonArray ?? [])
            if (node is JsonObject item && Todo(item) is { } read && ids.Add(read.Id)) data.Todos.Add(read);
        if (root["notes"] is JsonObject notes)
            foreach (var (key, value) in notes)
                if (AgendaTime.ParseDay(key) is { } day && Text(value) is { } note && !string.IsNullOrWhiteSpace(note)) data.Notes[day] = note;
        return data;
    }

    private static readonly string[] EventKeys = ["id", "title", "start", "end", "allDay", "detail", "source", "created", "remind", "rule", "changes", "repeat", "until", "skipped"];
    private static readonly Dictionary<AgendaRepeat, string> RepeatNames = new()
    {
        [AgendaRepeat.Daily] = "daily", [AgendaRepeat.Weekdays] = "weekdays", [AgendaRepeat.Weekly] = "weekly", [AgendaRepeat.Monthly] = "monthly", [AgendaRepeat.Yearly] = "yearly"
    };
    private static readonly string[] TodoKeys = ["id", "text", "day", "due", "done", "doneAt", "source", "created"];
    private static readonly string[] SourceKeys = ["notice", "app", "appName", "sender", "icon"];

    internal static JsonObject Node(AgendaEvent item)
    {
        var node = item.Extra?.DeepClone().AsObject() ?? [];
        node["id"] = item.Id; node["title"] = item.Title;
        node["start"] = item.AllDay ? AgendaTime.Text(item.FirstDay) : AgendaTime.Text(item.Start);
        node["end"] = item.AllDay ? AgendaTime.Text(DateOnly.FromDateTime(item.End)) : AgendaTime.Text(item.End);
        node["allDay"] = item.AllDay; node["detail"] = item.Detail; node["source"] = Node(item.Source); node["created"] = AgendaTime.Text(item.Created);
        if (item.Remind is { } remind) node["remind"] = remind; else node.Remove("remind");
        if (RepeatNames.TryGetValue(item.Repeat, out var repeat) || item.Rule is not null)
        {
            node["repeat"] = item.Rule is { } rule ? "rule" : repeat;
            if (item.Rule is not null) node["rule"] = item.Rule.Text;
            if (item.Changes.Count > 0) node["changes"] = new JsonArray([.. item.Changes.OrderBy(change => change.Day).Select(change => (JsonNode)Node(change))]);
            node["until"] = item.Until is { } until ? AgendaTime.Text(until) : null;
            node["skipped"] = new JsonArray([.. item.Skipped.Order().Select(day => (JsonNode)AgendaTime.Text(day))]);
        }
        return node;
    }

    private static JsonObject Node(AgendaChange change)
    {
        var node = new JsonObject { ["day"] = AgendaTime.Text(change.Day), ["title"] = change.Title, ["detail"] = change.Detail };
        node["start"] = change.AllDay ? AgendaTime.Text(DateOnly.FromDateTime(change.Start)) : AgendaTime.Text(change.Start);
        node["end"] = change.AllDay ? AgendaTime.Text(DateOnly.FromDateTime(change.End)) : AgendaTime.Text(change.End);
        node["allDay"] = change.AllDay;
        if (change.Remind is { } remind) node["remind"] = remind;
        return node;
    }

    internal static JsonObject Node(AgendaTodo item)
    {
        var node = item.Extra?.DeepClone().AsObject() ?? [];
        node["id"] = item.Id; node["text"] = item.Text;
        node["day"] = item.Day is { } day ? AgendaTime.Text(day) : null;
        node["done"] = item.Done; node["doneAt"] = item.DoneAt is { } at ? AgendaTime.Text(at) : null;
        node["source"] = Node(item.Source); node["created"] = AgendaTime.Text(item.Created);
        return node;
    }

    private static JsonObject? Node(AgendaSource? source)
    {
        if (source is null) return null;
        var node = source.Extra?.DeepClone().AsObject() ?? [];
        node["notice"] = source.NoticeId; node["app"] = source.AppKey; node["appName"] = source.AppName;
        node["sender"] = source.Sender; node["icon"] = source.Icon;
        return node;
    }

    internal static AgendaEvent? Event(JsonObject node)
    {
        if (Text(node["title"]) is not { } title || AgendaTime.Parse(Text(node["start"])) is not { } start) return null;
        bool allDay = node["allDay"] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<bool>(out var flag) && flag;
        var end = AgendaTime.Parse(Text(node["end"]));
        if (!allDay && end is null) return null;
        var created = AgendaTime.Parse(Text(node["created"])) ?? start;
        var repeat = RepeatNames.FirstOrDefault(pair => pair.Value == Text(node["repeat"])).Key;
        var rule = Text(node["repeat"]) == "rule" && Text(node["rule"]) is { } ruleText && AgendaRule.Parse(ruleText) is { } parsed ? parsed.Rule : null;
        bool unknown = repeat == AgendaRepeat.None && rule is null && node["repeat"] is not null;
        var changes = new List<AgendaChange>();
        foreach (var each in node["changes"] as JsonArray ?? [])
            if (each is JsonObject change && Change(change) is { } one) changes.Add(one);
        var skipped = (node["skipped"] as JsonArray ?? []).Select(day => AgendaTime.ParseDay(Text(day))).OfType<DateOnly>().Distinct().ToList();
        int? remind = node["remind"] is System.Text.Json.Nodes.JsonValue minutes && minutes.TryGetValue<int>(out var read) ? read : null;
        var item = AgendaBook.Shape(Id(node), title, start, end, allDay, Text(node["detail"]), Source(node["source"]), created, repeat, AgendaTime.ParseDay(Text(node["until"])), skipped, remind,
            rule, changes);
        return item is null ? null : item with { Extra = Rest(node, unknown ? EventKeys[..^5] : EventKeys) };
    }

    private static AgendaChange? Change(JsonObject node)
    {
        if (AgendaTime.ParseDay(Text(node["day"])) is not { } day || Text(node["title"]) is not { } title || AgendaTime.Parse(Text(node["start"])) is not { } start
            || AgendaTime.Parse(Text(node["end"])) is not { } end) return null;
        bool allDay = node["allDay"] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<bool>(out var flag) && flag;
        int? remind = node["remind"] is System.Text.Json.Nodes.JsonValue minutes && minutes.TryGetValue<int>(out var read) ? read : null;
        if (AgendaBook.Shape("change", title, start, end, allDay, Text(node["detail"]), null, start, remind: remind) is not { } shaped) return null;
        return new AgendaChange { Day = day, Title = shaped.Title, Detail = shaped.Detail, Start = shaped.Start, End = shaped.End, AllDay = shaped.AllDay, Remind = shaped.Remind };
    }

    internal static AgendaTodo? Todo(JsonObject node)
    {
        if (Text(node["text"]) is not { } text || string.IsNullOrWhiteSpace(text)) return null;
        bool done = node["done"] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<bool>(out var flag) && flag;
        if (!Day(node, "day", out var day) || !Day(node, "due", out var due)) return null;
        var created = AgendaTime.Parse(Text(node["created"])) ?? DateTime.MinValue;
        var doneAt = done ? AgendaTime.Parse(Text(node["doneAt"])) ?? created : (DateTime?)null;
        if (due is { } dueDay) day = done && doneAt is { } ticked ? DateOnly.FromDateTime(ticked) : dueDay;
        return new AgendaTodo
        {
            Id = Id(node), Text = text.Trim(), Day = day, Done = done, DoneAt = doneAt is { } at ? AgendaTime.Second(at) : null,
            Source = Source(node["source"]), Created = AgendaTime.Second(created), Extra = Rest(node, TodoKeys)
        };
    }

    private static bool Day(JsonObject node, string key, out DateOnly? day)
    {
        day = null;
        if (node[key] is null) return true;
        day = AgendaTime.ParseDay(Text(node[key]));
        return day is not null;
    }

    private static AgendaSource? Source(JsonNode? node)
    {
        if (node is not JsonObject source || Text(source["notice"]) is not { Length: > 0 } notice) return null;
        return new AgendaSource
        {
            NoticeId = notice, AppKey = Text(source["app"]) ?? "", AppName = Text(source["appName"]) ?? "",
            Sender = Text(source["sender"]), Icon = Text(source["icon"]), Extra = Rest(source, SourceKeys)
        };
    }

    private static string Id(JsonObject node) => Text(node["id"]) is { Length: > 0 } id ? id : Guid.NewGuid().ToString("N");
    private static string? Text(JsonNode? node) => node is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static JsonObject? Rest(JsonObject node, params string[] known)
    {
        var rest = node.Where(pair => !known.Contains(pair.Key)).ToList();
        return rest.Count == 0 ? null : new JsonObject(rest.Select(pair => KeyValuePair.Create(pair.Key, pair.Value?.DeepClone())));
    }
}
