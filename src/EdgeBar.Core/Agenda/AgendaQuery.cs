namespace EdgeBar.Core.Agenda;

public sealed record AgendaSegment(AgendaEvent Event, DateOnly Day, DateTime Start, DateTime End, bool AllDay, bool FromEarlier, bool ContinuesLater, int DayIndex, int DayCount)
{
    public bool MultiDay => DayCount > 1;
}

public sealed record AgendaPlacement(AgendaSegment Segment, int Column, int Columns);

public sealed record AgendaTodoDay(IReadOnlyList<AgendaTodo> Main, IReadOnlyList<AgendaTodo> LongTerm, int Open);

public sealed record AgendaCounts(int Events, int OpenTodos, bool Note);

public sealed record AgendaDayMark(DateOnly Day, bool Events, bool DayEvents, bool OpenTodos, bool Note, bool InSpan, bool SpanStart, bool SpanEnd);

public enum AgendaPhase { Upcoming, Ongoing, Past }

public static class AgendaQuery
{
    public static IReadOnlyList<AgendaSegment> Segments(IEnumerable<AgendaEvent> events, DateOnly day)
    {
        var list = new List<(AgendaSegment Segment, int Order)>();
        int order = 0;
        foreach (var item in events)
        {
            foreach (var time in item.Occurrences(day, day)) if (Segment(time, day) is { } segment) list.Add((segment, order));
            order++;
        }
        return list.OrderBy(pair => pair.Segment.AllDay ? 0 : 1)
            .ThenBy(pair => pair.Segment.AllDay ? pair.Segment.Event.Start : pair.Segment.Start)
            .ThenBy(pair => pair.Segment.AllDay ? pair.Segment.Event.End : pair.Segment.End)
            .ThenBy(pair => pair.Segment.Event.Created).ThenBy(pair => pair.Order)
            .Select(pair => pair.Segment).ToList();
    }

    public static AgendaSegment? Segment(AgendaEvent item, DateOnly day)
    {
        if (!item.Covers(day)) return null;
        DateTime midnight = AgendaTime.Midnight(day), next = midnight.AddDays(1);
        int index = day.DayNumber - item.FirstDay.DayNumber + 1;
        bool earlier = day > item.FirstDay, later = day < item.LastDay;
        if (item.AllDay) return new(item, day, midnight, next, true, earlier, later, index, item.DayCount);
        var start = item.Start > midnight ? item.Start : midnight;
        var end = item.End < next ? item.End : next;
        return new(item, day, start, end, start == midnight && end == next, earlier, later, index, item.DayCount);
    }

    public static IReadOnlyList<AgendaPlacement> Columns(IEnumerable<AgendaSegment> segments, TimeSpan minimum)
    {
        var timed = segments.Where(segment => !segment.AllDay).ToList();
        var sorted = Enumerable.Range(0, timed.Count).OrderBy(i => timed[i].Start).ThenBy(i => timed[i].End).ThenBy(i => i).ToList();
        var column = new int[timed.Count];
        var columns = new int[timed.Count];
        DateTime Until(int i) => timed[i].End - timed[i].Start < minimum ? timed[i].Start + minimum : timed[i].End;
        var group = new List<int>();
        var ends = new List<DateTime>();
        DateTime groupEnd = DateTime.MinValue;
        void Close() { foreach (var i in group) columns[i] = ends.Count; group.Clear(); ends.Clear(); }
        foreach (var i in sorted)
        {
            if (group.Count > 0 && timed[i].Start >= groupEnd) Close();
            int free = ends.FindIndex(end => end <= timed[i].Start);
            if (free < 0) { free = ends.Count; ends.Add(Until(i)); } else ends[free] = Until(i);
            column[i] = free;
            group.Add(i);
            if (group.Count == 1 || Until(i) > groupEnd) groupEnd = Until(i);
        }
        Close();
        return timed.Select((segment, i) => new AgendaPlacement(segment, column[i], columns[i])).ToList();
    }

    public static AgendaTodoDay Todos(IEnumerable<AgendaTodo> todos, DateOnly day, DateOnly today)
    {
        var all = todos.Select((todo, order) => (Todo: todo, Order: order)).OrderBy(pair => pair.Todo.Created).ThenBy(pair => pair.Order).Select(pair => pair.Todo).ToList();
        var main = all.Where(todo => todo.Day == day).ToList();
        var longTerm = all.Where(todo => todo.Day is null && (!todo.Done || todo.DoneDay == day)).ToList();
        return new(main, longTerm, main.Count(todo => !todo.Done));
    }

    public static AgendaTodoDay Arranged(AgendaTodoDay todos, AgendaDoneTodos done)
    {
        IReadOnlyList<AgendaTodo> Arrange(IReadOnlyList<AgendaTodo> list) => done switch
        {
            AgendaDoneTodos.Last => [.. list.Where(todo => !todo.Done), .. list.Where(todo => todo.Done)],
            AgendaDoneTodos.Hidden => [.. list.Where(todo => !todo.Done)],
            _ => list
        };
        return done == AgendaDoneTodos.Stay ? todos : todos with { Main = Arrange(todos.Main), LongTerm = Arrange(todos.LongTerm) };
    }

    public static bool Overdue(AgendaTodo todo, DateOnly today) => !todo.Done && todo.Day is { } day && day < today;

    public static AgendaCounts Counts(AgendaData data, DateOnly day, DateOnly today)
    {
        int events = 0;
        foreach (var item in data.Events)
        {
            if (item.Repeats) events += item.Occurrences(day, day).Count();
            else if (item.Covers(day)) events++;
        }
        return new(events, data.Todos.Count(todo => todo.Day == day && !todo.Done), data.HasNote(day));
    }

    public static IReadOnlyList<AgendaDayMark> Marks(AgendaData data, DateOnly first, int count)
    {
        var last = first.AddDays(Math.Max(count, 1) - 1);
        var singleDays = new HashSet<DateOnly>();
        var spans = new List<(DateOnly First, DateOnly Last)>();
        foreach (var item in data.Events)
        {
            if (item.DayCount == 1 && item.Changes.Count == 0)
            {
                if (count > 0 && singleDays.Count == count) continue;
                foreach (var time in item.Occurrences(first, last)) singleDays.Add(time.FirstDay);
            }
            else
            {
                foreach (var time in item.Occurrences(first, last))
                    if (time.DayCount == 1) singleDays.Add(time.FirstDay); else spans.Add((time.FirstDay, time.LastDay));
            }
        }
        var lines = new List<(DateOnly First, DateOnly Last)>();
        spans.Sort((a, b) => a.First.CompareTo(b.First));
        foreach (var span in spans)
        {
            if (lines.Count == 0 || span.First > lines[^1].Last) lines.Add(span);
            else if (span.Last > lines[^1].Last) lines[^1] = (lines[^1].First, span.Last);
        }
        var open = data.Todos.Where(todo => !todo.Done && todo.Day is not null).Select(todo => todo.Day!.Value).ToHashSet();
        var marks = new List<AgendaDayMark>(count);
        int lineIndex = 0;
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            while (lineIndex < lines.Count && lines[lineIndex].Last < day) lineIndex++;
            var line = lineIndex < lines.Count ? lines[lineIndex] : default;
            bool inSpan = lineIndex < lines.Count && line.First <= day;
            bool single = singleDays.Contains(day);
            marks.Add(new(day, single || inSpan, single,
                open.Contains(day), data.HasNote(day), inSpan, inSpan && line.First == day, inSpan && line.Last == day));
        }
        return marks;
    }

    public static AgendaPhase Phase(AgendaSegment segment, DateTime now)
        => now >= segment.End ? AgendaPhase.Past : now >= segment.Start ? AgendaPhase.Ongoing : AgendaPhase.Upcoming;
    public static AgendaPhase Phase(AgendaEvent item, DateTime now)
    {
        var end = item.AllDay ? AgendaTime.Midnight(item.LastDay.AddDays(1)) : item.End;
        return now >= end ? AgendaPhase.Past : now >= item.Start ? AgendaPhase.Ongoing : AgendaPhase.Upcoming;
    }
}
