using System.Globalization;
using System.Text;

namespace EdgeBar.Core.Agenda;

public enum AgendaStripMode { Auto, All }
public enum AgendaStripEventForm { Title, Time }
public enum AgendaStripTodoForm { Count, Text }
public enum AgendaWeekStart { Monday, Sunday }
public enum AgendaLeftTodos { Stay, Move }
public enum AgendaDoneTodos { Stay, Last, Hidden }

public enum AgendaStripKind { Event, Todo, Note }

public enum AgendaStripState { Later, Soon, Running, AllDay }

public sealed record AgendaStripEvent(AgendaEvent Event, AgendaStripState State, double Progress);

public sealed record AgendaStripTodos(int Open, int Overdue, string Text, int OverdueDays)
{
    public int More => Open - 1;
}

public sealed record AgendaStripContent(AgendaStripEvent? Event, AgendaStripTodos? Todos, string? Note);

public static class AgendaStrip
{
    public static readonly TimeSpan Soon = TimeSpan.FromHours(1);
    public const int MaxUnits = 40;

    public static AgendaStripContent Content(IEnumerable<AgendaEvent> events, IEnumerable<AgendaTodo> todos, IReadOnlyDictionary<DateOnly, string> notes, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        return new(EventAt(events, now), TodosAt(todos, today), NoteOf(notes.GetValueOrDefault(today)));
    }

    public static AgendaStripEvent? EventAt(IEnumerable<AgendaEvent> events, DateTime now)
        => EventAt(AgendaQuery.Segments(events, DateOnly.FromDateTime(now)), now);

    private static AgendaStripEvent? EventAt(IReadOnlyList<AgendaSegment> segments, DateTime now)
    {
        var running = segments.Where(segment => !segment.AllDay && segment.Start <= now && now < segment.End).OrderBy(segment => segment.Event.End).ThenBy(segment => segment.Start).FirstOrDefault();
        if (running is not null)
        {
            var item = running.Event;
            double whole = (item.End - item.Start).TotalMinutes;
            return new(item, AgendaStripState.Running, whole > 0 ? Math.Clamp((now - item.Start).TotalMinutes / whole, 0, 1) : 0);
        }
        var next = segments.Where(segment => !segment.AllDay && !segment.FromEarlier && segment.Start > now).OrderBy(segment => segment.Start).FirstOrDefault();
        if (next is not null) return new(next.Event, next.Start - now <= Soon ? AgendaStripState.Soon : AgendaStripState.Later, 0);
        return segments.FirstOrDefault(segment => segment.AllDay) is { } allDay ? new(allDay.Event, AgendaStripState.AllDay, 0) : null;
    }

    public static AgendaStripTodos? TodosAt(IEnumerable<AgendaTodo> todos, DateOnly today)
    {
        var all = todos.ToList();
        var open = AgendaQuery.Todos(all, today, today).Main.Where(todo => !todo.Done).ToList();
        var late = all.Where(todo => AgendaQuery.Overdue(todo, today)).Select((todo, order) => (Todo: todo, Order: order))
            .OrderBy(pair => pair.Todo.Day).ThenBy(pair => pair.Todo.Created).ThenBy(pair => pair.Order).Select(pair => pair.Todo).ToList();
        if (open.Count + late.Count == 0) return null;
        if (open.Count > 0) return new(open.Count + late.Count, late.Count, OneLine(open[0].Text), 0);
        return new(late.Count, late.Count, OneLine(late[0].Text), today.DayNumber - late[0].Day!.Value.DayNumber);
    }

    public static string? NoteOf(string? note)
    {
        var line = OneLine(note ?? "");
        return line.Length == 0 ? null : line;
    }

    private static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static IReadOnlyList<AgendaStripKind> Shown(AgendaStripContent content, AgendaStripMode mode, bool events, bool todos, bool note)
    {
        bool hasEvent = events && content.Event is not null, hasTodos = todos && content.Todos is not null, hasNote = note && content.Note is not null;
        if (mode == AgendaStripMode.All)
        {
            var all = new List<AgendaStripKind>(3);
            if (hasEvent) all.Add(AgendaStripKind.Event);
            if (hasTodos) all.Add(AgendaStripKind.Todo);
            if (hasNote) all.Add(AgendaStripKind.Note);
            return all;
        }
        if (hasEvent && content.Event!.State is AgendaStripState.Running or AgendaStripState.Soon) return [AgendaStripKind.Event];
        if (hasNote) return [AgendaStripKind.Note];
        if (hasTodos) return [AgendaStripKind.Todo];
        return hasEvent ? [AgendaStripKind.Event] : [];
    }

    public static DateTime NextChange(IEnumerable<AgendaEvent> events, DateTime now)
    {
        var minute = AgendaTime.Minute(now).AddMinutes(1);
        var midnight = AgendaTime.Midnight(DateOnly.FromDateTime(now).AddDays(1));
        var segments = AgendaQuery.Segments(events, DateOnly.FromDateTime(now));
        if (EventAt(segments, now) is not { } shown) return midnight;
        if (shown.State is AgendaStripState.Running or AgendaStripState.Soon) return minute;
        var next = midnight;
        foreach (var segment in segments)
        {
            if (segment.AllDay) continue;
            foreach (var at in new[] { segment.Start - Soon, segment.Start, segment.End })
                if (at > now && at < next) next = at;
        }
        return next < minute ? minute : next;
    }

    public static string Time(AgendaStripEvent shown, DateTime now)
    {
        var item = shown.Event;
        return shown.State switch
        {
            AgendaStripState.AllDay => Loc.S("common.all_day"),
            AgendaStripState.Running when item.LastDay == DateOnly.FromDateTime(now) => Loc.S("agendastrip.left", AgendaText.Length(item.End - now)),
            AgendaStripState.Running => Loc.S("common.in_progress"),
            AgendaStripState.Soon => Loc.S("agendastrip.in", AgendaText.Length(item.Start - now)),
            _ => AgendaText.Clock(item.Start, item.FirstDay)
        };
    }

    public static string Overdue(int count) => Loc.S("agendastrip.overdue", count);
    public static string OverdueFor(int days) => Loc.T($"过期 {days} 天", $"{Loc.Count(days, "day", "days")} overdue");

    public static string Describe(AgendaStripContent content, IReadOnlyList<AgendaStripKind> shown, DateTime now)
    {
        var lines = new List<string>();
        foreach (var kind in shown)
        {
            switch (kind)
            {
                case AgendaStripKind.Event when content.Event is { } item:
                    lines.Add(Loc.S("agendastrip.event") + Time(item, now) + " " + item.Event.Title); break;
                case AgendaStripKind.Todo when content.Todos is { } todos:
                    lines.Add(Loc.S("agendastrip.to_dos_unfinished", todos.Open) + (todos.Overdue > 0 ? Loc.S("common.text_5") + Overdue(todos.Overdue) : "")); break;
                case AgendaStripKind.Note when content.Note is { } note:
                    lines.Add(Loc.S("agendastrip.note") + note); break;
            }
        }
        return string.Join("\n", lines);
    }

    public static int Units(string text)
    {
        int units = 0;
        foreach (var rune in text.EnumerateRunes()) units += Wide(rune.Value) ? 2 : 1;
        return units;
    }

    public static string Clip(string text, int units = MaxUnits)
    {
        if (Units(text) <= units) return text;
        var kept = new StringBuilder();
        int used = 0;
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            string element = elements.GetTextElement();
            int size = Units(element);
            if (used + size > units - 2) break;
            kept.Append(element); used += size;
        }
        return kept.ToString().TrimEnd() + "…";
    }

    private static bool Wide(int code) => code is 0x2026 or >= 0x1100 and <= 0x115F or >= 0x2E80 and <= 0xA4CF or >= 0xAC00 and <= 0xD7A3 or >= 0xF900 and <= 0xFAFF
        or >= 0xFE30 and <= 0xFE4F or >= 0xFF00 and <= 0xFF60 or >= 0xFFE0 and <= 0xFFE6 or >= 0x1F300 and <= 0x1FAFF or >= 0x20000 and <= 0x3FFFD;
}
