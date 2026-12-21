namespace EdgeBar.Core.Agenda;

public sealed record AgendaFromNotice(IReadOnlyList<AgendaEvent> Events, IReadOnlyList<AgendaTodo> Todos)
{
    public bool Any => Events.Count > 0 || Todos.Count > 0;
}

public sealed record AgendaImport(int Events, int Todos, int Notes)
{
    public bool Any => Events > 0 || Todos > 0 || Notes > 0;
}

public sealed class AgendaBook
{
    private readonly AgendaData _items = new();
    private List<AgendaEvent> _events => _items.Events;
    private List<AgendaTodo> _todos => _items.Todos;
    private Dictionary<DateOnly, string> _notes => _items.Notes;
    private Dictionary<DateOnly, IReadOnlyList<AgendaPicture>> _pictures => _items.NotePictures;
    private Dictionary<string, byte[]> _pictureBytes => _items.PictureBytes;
    private System.Text.Json.Nodes.JsonObject? _extra;

    public AgendaBook() { }
    public AgendaBook(AgendaData data) { Load(data); }

    public IReadOnlyList<AgendaEvent> Events => _events;
    public IReadOnlyList<AgendaTodo> Todos => _todos;
    public IReadOnlyDictionary<DateOnly, string> Notes => _notes;
    public int Revision { get; private set; }
    public DateTime? RemindedTo { get; set; }
    public event Action? Changed;

    public AgendaData Snapshot() => new()
    {
        Events = [.. _events], Todos = [.. _todos], Notes = new(_notes), NotePictures = new(_pictures), PictureBytes = new(_pictureBytes, StringComparer.Ordinal),
        RemindedTo = RemindedTo, Extra = _extra
    };

    public void Load(AgendaData data)
    {
        _events.Clear(); _todos.Clear(); _notes.Clear(); _pictures.Clear(); _pictureBytes.Clear();
        Merge(data, mine: false);
    }

    public void MergeLoaded(AgendaData file)
    {
        Merge(file, mine: true);
        Raise();
    }

    private void Merge(AgendaData data, bool mine)
    {
        _extra = data.Extra;
        RemindedTo = mine && RemindedTo is { } here && !(data.RemindedTo > here) ? here : data.RemindedTo;
        var events = _events.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var todos = _todos.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var item in data.Events) if (events.Add(item.Id) && !todos.Contains(item.Id)) _events.Add(item);
        foreach (var item in data.Todos) if (todos.Add(item.Id) && !events.Contains(item.Id)) _todos.Add(item);
        HashSet<DateOnly> made = mine ? [.. _notes.Keys, .. _pictures.Keys] : [];
        foreach (var (day, text) in data.Notes) if (!string.IsNullOrWhiteSpace(text) && !made.Contains(day)) _notes[day] = text;
        foreach (var (day, pictures) in data.NotePictures) if (pictures.Count > 0 && !made.Contains(day)) _pictures[day] = pictures;
        foreach (var (key, bytes) in data.PictureBytes) _pictureBytes.TryAdd(key, bytes);
    }

    public AgendaImport Import(AgendaData other)
    {
        var ids = _events.Select(item => item.Id).Concat(_todos.Select(item => item.Id)).ToHashSet(StringComparer.Ordinal);
        int events = 0, todos = 0, notes = 0;
        foreach (var item in other.Events) if (ids.Add(item.Id)) { _events.Add(item); events++; }
        foreach (var item in other.Todos) if (ids.Add(item.Id)) { _todos.Add(item); todos++; }
        foreach (var day in other.Notes.Keys.Concat(other.NotePictures.Keys).Distinct().ToList())
        {
            bool added = false;
            if (other.Notes.GetValueOrDefault(day) is { } text && !string.IsNullOrWhiteSpace(text))
            {
                if (!_notes.TryGetValue(day, out var mine)) { _notes[day] = text; added = true; }
                else if (!mine.Contains(text.Trim(), StringComparison.Ordinal)) { _notes[day] = mine.TrimEnd() + "\n" + text.Trim(); added = true; }
            }
            var have = NotePictures(day);
            var fresh = (other.NotePictures.GetValueOrDefault(day) ?? []).Where(each => other.PictureBytes.ContainsKey(each.Key) && have.All(kept => kept.Key != each.Key)).ToList();
            if (fresh.Count > 0)
            {
                foreach (var each in fresh) _pictureBytes[each.Key] = other.PictureBytes[each.Key];
                _pictures[day] = [.. have, .. fresh];
                added = true;
            }
            if (added) notes++;
        }
        var taken = new AgendaImport(events, todos, notes);
        if (taken.Any) Raise();
        return taken;
    }

    public bool MergeExternal(IReadOnlyList<AgendaEvent> events, IReadOnlyList<AgendaTodo> todos, IReadOnlyCollection<string> drop, IReadOnlyDictionary<DateOnly, AgendaNote?> notes)
    {
        bool changed = false;
        foreach (var id in drop) changed |= _events.RemoveAll(item => item.Id == id) + _todos.RemoveAll(item => item.Id == id) > 0;
        foreach (var item in events)
        {
            int at = _events.FindIndex(each => each.Id == item.Id);
            if (at >= 0) _events[at] = item;
            else { _todos.RemoveAll(each => each.Id == item.Id); _events.Add(item); }
            changed = true;
        }
        foreach (var item in todos)
        {
            int at = _todos.FindIndex(each => each.Id == item.Id);
            if (at >= 0) _todos[at] = item;
            else { _events.RemoveAll(each => each.Id == item.Id); _todos.Add(item); }
            changed = true;
        }
        foreach (var (day, note) in notes)
        {
            var wanted = note is { Blank: false } ? note : null;
            if (AgendaNote.Same(DayNote(day), wanted)) continue;
            PutNote(day, wanted);
            changed = true;
        }
        if (changed) Raise();
        return changed;
    }

    private void Raise() { Revision++; Changed?.Invoke(); }
    private static string NewId() => Guid.NewGuid().ToString("N");
    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    public AgendaEvent? FindEvent(string id) => _events.Find(item => item.Id == id);
    public AgendaTodo? FindTodo(string id) => _todos.Find(item => item.Id == id);
    public string? Note(DateOnly day) => _notes.GetValueOrDefault(day);
    public AgendaNote? DayNote(DateOnly day) => _items.Note(day);
    public IReadOnlyList<AgendaPicture> NotePictures(DateOnly day) => _pictures.GetValueOrDefault(day) ?? [];
    public byte[]? PendingPicture(string key) => _pictureBytes.GetValueOrDefault(key);

    public static AgendaEvent? Shape(string id, string title, DateTime start, DateTime? end, bool allDay, string? detail, AgendaSource? source, DateTime created,
        AgendaRepeat repeat = AgendaRepeat.None, DateOnly? until = null, IReadOnlyList<DateOnly>? skipped = null, int? remind = null,
        AgendaRule? rule = null, IReadOnlyList<AgendaChange>? changes = null)
    {
        if (Clean(title) is not { } name) return null;
        DateTime from, to;
        if (allDay)
        {
            from = AgendaTime.Midnight(DateOnly.FromDateTime(start));
            to = AgendaTime.Midnight(DateOnly.FromDateTime(end ?? start));
            if (to < from) return null;
        }
        else
        {
            from = AgendaTime.Minute(start);
            to = end is { } given ? AgendaTime.Minute(given) : from.AddHours(1);
            if (to <= from) return null;
        }
        var first = DateOnly.FromDateTime(from);
        if (!Enum.IsDefined(repeat)) repeat = AgendaRepeat.None;
        if (repeat != AgendaRepeat.None) rule = null;
        if (repeat == AgendaRepeat.None && rule is null) { until = null; skipped = null; changes = null; }
        if (until < first) until = null;
        IReadOnlyList<DateOnly> skip = skipped is null ? [] : skipped.Any(day => day < first) ? skipped.Where(day => day >= first).ToList() : skipped;
        IReadOnlyList<AgendaChange> changed = changes is null ? [] : changes.Any(change => change.Day < first || change.Day > until || skip.Contains(change.Day))
            ? changes.Where(change => change.Day >= first && !(change.Day > until) && !skip.Contains(change.Day)).ToList() : changes;
        return new AgendaEvent
        {
            Id = id, Title = name, Start = from, End = to, AllDay = allDay, Detail = Clean(detail), Source = source, Created = AgendaTime.Second(created),
            Repeat = repeat, Until = until, Skipped = skip, Remind = AgendaReminders.Normalize(remind, allDay), Rule = rule, Changes = changed
        };
    }

    public AgendaEvent? AddEvent(string title, DateTime start, DateTime? end, bool allDay, DateTime now, string? detail = null, AgendaSource? source = null, AgendaRepeat repeat = AgendaRepeat.None,
        int? remind = null)
    {
        if (Shape(NewId(), title, start, end, allDay, detail, source, now, repeat, remind: remind) is not { } item) return null;
        _events.Add(item); Raise();
        return item;
    }

    public AgendaEvent? UpdateEvent(string id, string title, DateTime start, DateTime? end, bool allDay, string? detail, AgendaRepeat? repeat = null)
        => Update(id, title, start, end, allDay, detail, repeat, null, keepRemind: true);

    public AgendaEvent? UpdateEvent(string id, string title, DateTime start, DateTime? end, bool allDay, string? detail, AgendaRepeat? repeat, int? remind)
        => Update(id, title, start, end, allDay, detail, repeat, remind, keepRemind: false);

    private AgendaEvent? Update(string id, string title, DateTime start, DateTime? end, bool allDay, string? detail, AgendaRepeat? repeat, int? remind, bool keepRemind)
    {
        int index = _events.FindIndex(item => item.Id == id);
        if (index < 0) return null;
        var old = _events[index];
        if (keepRemind) remind = old.Remind;
        var kind = repeat ?? old.Repeat;
        var changes = kind == old.Repeat ? old.Changes : null;
        if (Shape(id, title, start, end, allDay, detail, old.Source, old.Created, kind, old.Until, old.Skipped, remind, old.Rule, changes) is not { } shaped) return null;
        var item = shaped with { Extra = _events[index].Extra };
        if (item == _events[index]) return item;
        _events[index] = item; Raise();
        return item;
    }

    public AgendaEvent? SkipOccurrence(string id, DateOnly day)
    {
        int index = _events.FindIndex(item => item.Id == id);
        if (index < 0 || _events[index].DueDay(day) is not { } due) return null;
        var item = _events[index];
        if (!item.Repeats) { RemoveEvent(id); return null; }
        day = due;
        var changed = item with { Skipped = [.. item.Skipped, day], Changes = item.Changes.Where(change => change.Day != day).ToList() };
        if (changed.Until is { } until && !changed.OccursBefore(until.AddDays(1))) { RemoveEvent(id); return null; }
        _events[index] = changed; Raise();
        return changed;
    }

    public AgendaEvent? EndBefore(string id, DateOnly day)
    {
        int index = _events.FindIndex(item => item.Id == id);
        if (index < 0) return null;
        var item = _events[index];
        if (item.Repeats && item.DueDay(day) is { } due) day = due;
        if (!item.Repeats || !item.OccursBefore(day)) { RemoveEvent(id); return null; }
        var changed = item with
        {
            Until = day.AddDays(-1), Skipped = item.Skipped.Where(skip => skip < day).ToList(), Changes = item.Changes.Where(change => change.Day < day).ToList()
        };
        _events[index] = changed; Raise();
        return changed;
    }

    public AgendaEvent? RemoveEvent(string id)
    {
        int index = _events.FindIndex(item => item.Id == id);
        if (index < 0) return null;
        var item = _events[index];
        _events.RemoveAt(index); Raise();
        return item;
    }

    public AgendaTodo? AddTodo(string text, DateOnly? day, DateTime now, AgendaSource? source = null)
    {
        if (Clean(text) is not { } words) return null;
        var item = new AgendaTodo { Id = NewId(), Text = words, Day = day, Source = source, Created = AgendaTime.Second(now) };
        _todos.Add(item); Raise();
        return item;
    }

    private AgendaTodo? ChangeTodo(string id, Func<AgendaTodo, AgendaTodo> change)
    {
        int index = _todos.FindIndex(item => item.Id == id);
        if (index < 0) return null;
        var item = change(_todos[index]);
        if (item != _todos[index]) { _todos[index] = item; Raise(); }
        return item;
    }

    public AgendaTodo? SetDone(string id, bool done, DateTime now, DateOnly? shown = null)
        => ChangeTodo(id, item => item.Done == done ? item : item with { Done = done, DoneAt = done ? AgendaTime.Second(shown is { } day ? day.ToDateTime(TimeOnly.FromDateTime(now)) : now) : null });

    public AgendaTodo? SetTodoText(string id, string text)
        => Clean(text) is { } words ? ChangeTodo(id, item => item with { Text = words }) : null;

    public AgendaTodo? SetTodoDay(string id, DateOnly? day) => ChangeTodo(id, item => item with { Day = day });

    public AgendaTodo? RemoveTodo(string id)
    {
        int index = _todos.FindIndex(item => item.Id == id);
        if (index < 0) return null;
        var item = _todos[index];
        _todos.RemoveAt(index); Raise();
        return item;
    }

    public int MoveToToday(DateOnly today, Func<AgendaTodo, bool>? which = null)
    {
        int moved = 0;
        for (int i = 0; i < _todos.Count; i++)
            if (AgendaQuery.Overdue(_todos[i], today) && (which is null || which(_todos[i]))) { _todos[i] = _todos[i] with { Day = today }; moved++; }
        if (moved > 0) Raise();
        return moved;
    }

    private void PutNote(DateOnly day, AgendaNote? note)
    {
        if (note is null || string.IsNullOrWhiteSpace(note.Text)) _notes.Remove(day); else _notes[day] = note.Text;
        if (note is null || note.Pictures.Count == 0) _pictures.Remove(day); else _pictures[day] = note.Pictures;
    }

    public bool AddNotePictures(DateOnly day, IEnumerable<(string Type, byte[] Bytes)> pictures)
    {
        var have = NotePictures(day);
        var added = new List<AgendaPicture>();
        foreach (var (type, bytes) in pictures)
        {
            var picture = AgendaPicture.Of(type, bytes);
            if (have.Concat(added).Any(each => each.Key == picture.Key)) continue;
            _pictureBytes[picture.Key] = bytes;
            added.Add(picture);
        }
        if (added.Count == 0) return false;
        _pictures[day] = [.. have, .. added];
        Raise();
        return true;
    }

    public bool RemoveNotePicture(DateOnly day, string key)
    {
        var have = NotePictures(day);
        if (have.All(each => each.Key != key)) return false;
        var left = have.Where(each => each.Key != key).ToList();
        if (left.Count == 0) _pictures.Remove(day); else _pictures[day] = left;
        if (!_pictures.Values.Any(list => list.Any(each => each.Key == key))) _pictureBytes.Remove(key);
        Raise();
        return true;
    }

    public bool SetNoteContent(DateOnly day, string? text, IReadOnlyList<AgendaPicture> pictures, IReadOnlyDictionary<string, byte[]> bytes)
    {
        var have = NotePictures(day);
        var kept = new List<AgendaPicture>();
        foreach (var picture in pictures)
        {
            if (kept.All(each => each.Key != picture.Key) && have.All(each => each.Key != picture.Key) && !_pictureBytes.ContainsKey(picture.Key))
            {
                if (!bytes.TryGetValue(picture.Key, out var found)) continue;
                _pictureBytes[picture.Key] = found;
            }
            kept.Add(picture);
        }
        var want = new AgendaNote(string.IsNullOrWhiteSpace(text) ? "" : text, kept);
        if (AgendaNote.Same(DayNote(day) ?? new AgendaNote("", []), want)) return false;
        PutNote(day, want.Blank ? null : want);
        foreach (var gone in have.Where(each => kept.All(left => left.Key != each.Key)))
            if (!_pictures.Values.Any(list => list.Any(each => each.Key == gone.Key))) _pictureBytes.Remove(gone.Key);
        Raise();
        return true;
    }

    public void PicturesWritten(IEnumerable<string> keys)
    {
        foreach (var key in keys) _pictureBytes.Remove(key);
    }

    public bool SetNote(DateOnly day, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            if (!_notes.Remove(day)) return false;
        }
        else
        {
            if (_notes.TryGetValue(day, out var old) && old == text) return false;
            _notes[day] = text;
        }
        Raise();
        return true;
    }

    public AgendaEvent? TodoToEvent(string todoId, string? title, DateTime start, DateTime? end, bool allDay, string? detail = null, AgendaRepeat repeat = AgendaRepeat.None, int? remind = null)
    {
        int index = _todos.FindIndex(item => item.Id == todoId);
        if (index < 0) return null;
        var todo = _todos[index];
        if (Shape(todo.Id, title ?? todo.Text, start, end, allDay, detail, todo.Source, todo.Created, repeat, remind: remind) is not { } item) return null;
        _todos.RemoveAt(index); _events.Add(item); Raise();
        return item;
    }

    public AgendaTodo? EventToTodo(string eventId, DateOnly? day)
    {
        int index = _events.FindIndex(item => item.Id == eventId);
        if (index < 0) return null;
        var item = _events[index];
        var todo = new AgendaTodo { Id = item.Id, Text = item.Title, Day = day, Source = item.Source, Created = item.Created };
        _events.RemoveAt(index); _todos.Add(todo); Raise();
        return todo;
    }

    public bool Restore(AgendaEvent item)
    {
        if (FindEvent(item.Id) is not null || FindTodo(item.Id) is not null) return false;
        _events.Add(item); Raise();
        return true;
    }
    public bool Restore(AgendaTodo item)
    {
        if (FindEvent(item.Id) is not null || FindTodo(item.Id) is not null) return false;
        _todos.Add(item); Raise();
        return true;
    }

    public AgendaFromNotice FromNotice(string noticeId)
        => new(_events.Where(item => item.Source?.NoticeId == noticeId).ToList(), _todos.Where(item => item.Source?.NoticeId == noticeId).ToList());

    public int RemoveFromNotice(string noticeId)
    {
        int removed = _events.RemoveAll(item => item.Source?.NoticeId == noticeId) + _todos.RemoveAll(item => item.Source?.NoticeId == noticeId);
        if (removed > 0) Raise();
        return removed;
    }

    public IReadOnlyList<AgendaSegment> Segments(DateOnly day) => AgendaQuery.Segments(_events, day);
    public AgendaTodoDay TodosOf(DateOnly day, DateOnly today) => AgendaQuery.Todos(_todos, day, today);
    public AgendaCounts Counts(DateOnly day, DateOnly today) => AgendaQuery.Counts(_items, day, today);
    public IReadOnlyList<AgendaDayMark> Marks(DateOnly first, int count) => AgendaQuery.Marks(_items, first, count);
}
