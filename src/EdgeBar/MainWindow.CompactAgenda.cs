using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using EdgeBar.Core;
using EdgeBar.Core.Agenda;
using EdgeBar.Native;

namespace EdgeBar;

public partial class MainWindow
{
    private FrameworkElement? _compactAgenda;
    private IReadOnlyList<(AgendaStripKind Kind, double Left, double Right)> _compactAgendaKinds = [];
    private bool _compactAgendaDown;
    private string _agendaStripShown = "";
    private PromptTimer? _agendaStripClock;
    private string? _agendaStripRested;
    private (AgendaStripContent Content, IReadOnlyList<AgendaStripKind> Shown, DateTime Now)? _agendaStripState;

    private void InitializeAgendaStrip()
    {
        if (_app.Agenda is not { } agenda) return;
        agenda.Changed += AgendaStripChanged;
        _agendaStripClock = new PromptTimer(Dispatcher, AgendaStripTick);
        Closed += (_, _) => { agenda.Changed -= AgendaStripChanged; _agendaStripClock?.Stop(); };
    }

    private DateTime AgendaStripNow => (_agendaClock ?? (() => DateTime.Now))();

    private (AgendaStripContent Content, IReadOnlyList<AgendaStripKind> Shown, DateTime Now)? AgendaStripContent()
    {
        if (_app.Agenda is not { } agenda || !Settings.ShowsAgenda(EffectiveStyle)) return null;
        var now = AgendaStripNow;
        var book = agenda.Book;
        var content = AgendaStrip.Content(book.Events, book.Todos, book.Notes, now);
        var shown = AgendaStrip.Shown(content, Settings.AgendaStripMode, Settings.AgendaStripEvents, Settings.AgendaStripTodos, Settings.AgendaStripNote);
        return shown.Count == 0 ? null : (content, shown, now);
    }

    private string AgendaStripKey((AgendaStripContent Content, IReadOnlyList<AgendaStripKind> Shown, DateTime Now)? state)
    {
        if (state is not var (content, shown, now)) return "";
        var parts = new List<string> { Settings.AgendaStripEventForm.ToString(), Settings.AgendaStripTodoForm.ToString() };
        foreach (var kind in shown)
        {
            parts.Add(kind switch
            {
                AgendaStripKind.Event when content.Event is { } item => $"e:{item.State}:{AgendaStrip.Time(item, now)}:{Math.Round(item.Progress * 24)}:{item.Event.Title}",
                AgendaStripKind.Todo when content.Todos is { } todos => $"t:{todos.Open}:{todos.Overdue}:{todos.OverdueDays}:{todos.Text}",
                AgendaStripKind.Note => "n:" + content.Note,
                _ => ""
            });
        }
        return string.Join('\u001f', parts);
    }

    private void AgendaStripChanged()
    {
        if (_expanded) return;
        if (AgendaStripKey(AgendaStripContent()) != _agendaStripShown) RenderCompact();
        else ScheduleAgendaStrip();
    }

    private void AgendaStripTick()
    {
        _agendaStripClock?.Stop();
        if (!_expanded) AgendaStripChanged();
    }

    private void ScheduleAgendaStrip()
    {
        if (_agendaStripClock is not { } clock) return;
        clock.Stop();
        if (_app.Agenda is not { } agenda || !Settings.ShowsAgenda(EffectiveStyle) || !Settings.AgendaStripEvents && _agendaStripShown.Length == 0 && agenda.Book.Todos.Count == 0 && agenda.Book.Notes.Count == 0) return;
        var now = AgendaStripNow;
        var wait = AgendaStrip.NextChange(Settings.AgendaStripEvents ? agenda.Book.Events : [], now) - now;
        clock.Interval = (wait < TimeSpan.Zero ? TimeSpan.Zero : wait) + TimeSpan.FromMilliseconds(200);
        clock.Start();
    }

    private FrameworkElement? CompactAgenda(double scale, int level = 0, double slot = 0)
    {
        var state = _agendaStripState = AgendaStripContent();
        _agendaStripShown = AgendaStripKey(state); _compactAgenda = null; _compactAgendaKinds = []; _compactAgendaDown = false;
        ScheduleAgendaStrip();
        return BuildCompactAgenda(state, scale, level, slot);
    }

    private FrameworkElement? BuildCompactAgenda((AgendaStripContent Content, IReadOnlyList<AgendaStripKind> Shown, DateTime Now)? state, double scale, int level, double slot)
    {
        if (state is not var (content, shown, now)) return null;
        var built = AgendaStripView.Row(content, shown, now, Settings.AgendaStripEventForm, Settings.AgendaStripTodoForm, level, slot, scale, VisualTreeHelper.GetDpi(this).DpiScaleX, Look, _agendaStripRested, inkFade: MarqueeInkFade(compact: true));
        if (built.Marquee is { } marquee)
        {
            if (_agendaStripRested != marquee.Text) _agendaStripRested = null;
            marquee.Finished += () => { if (ReferenceEquals(_compactAgenda, built.Element)) _agendaStripRested = marquee.Text; };
        }
        return AgendaStripPart(built, content, shown, now);
    }

    private FrameworkElement? CompactAgendaColumn(double scale, double column)
    {
        var state = AgendaStripContent();
        _agendaStripShown = AgendaStripKey(state); _compactAgenda = null; _compactAgendaKinds = []; _compactAgendaDown = true; _agendaStripRested = null;
        ScheduleAgendaStrip();
        if (state is not var (content, shown, now)) return null;
        return AgendaStripPart(AgendaStripView.Column(content, shown, now, column, scale, VisualTreeHelper.GetDpi(this).DpiScaleX, Look), content, shown, now);
    }

    private FrameworkElement AgendaStripPart(AgendaStripView.Built built, AgendaStripContent content, IReadOnlyList<AgendaStripKind> shown, DateTime now)
    {
        string tip = AgendaStrip.Describe(content, shown, now);
        AutomationProperties.SetName(built.Element, tip.Replace("\n", Loc.S("common.text_8")));
        _compactAgenda = built.Element; _compactAgendaKinds = built.Kinds;
        return built.Element;
    }

    private FrameworkElement? CompactAgendaFitted(double scale, FrameworkElement whole, double room)
    {
        if (whole.Width <= room + .5) return whole;
        var state = _agendaStripState ?? AgendaStripContent();
        FrameworkElement? part = whole;
        for (int level = 1; level < AgendaStripView.Levels; level++)
        {
            if (level == AgendaStripView.ScrollLevel)
            {
                double rest = BuildCompactAgenda(state, scale, level, 0)?.Width ?? 0, slot = room - rest - CompactMusicLayout.Whole(5 * CompactMusicLayout.SafeScale(scale));
                if (slot < AgendaStripView.MinimumSlot(scale)) continue;
                part = BuildCompactAgenda(state, scale, level, slot);
            }
            else part = BuildCompactAgenda(state, scale, level, 0);
            if (part is null || part.Width <= room + .5) return part;
        }
        return part;
    }

    private double CompactAgendaLeast(double scale)
    {
        if ((_agendaStripState ?? AgendaStripContent()) is not var (content, shown, now)) return 0;
        return AgendaStripView.Row(content, shown, now, Settings.AgendaStripEventForm, Settings.AgendaStripTodoForm, AgendaStripView.Levels - 1, 0, scale,
            VisualTreeHelper.GetDpi(this).DpiScaleX, Look, null, inkFade: MarqueeInkFade(compact: true)).Element.Width;
    }

    private AgendaView? PointerAgendaView()
    {
        if (_compactAgenda is not { IsVisible: true } part || _compactAgendaKinds.Count == 0 || PresentationSource.FromVisual(part) is null) return null;
        var rect = new Rect(part.PointToScreen(new Point()), part.PointToScreen(new Point(part.ActualWidth, part.ActualHeight)));
        var cursor = WindowsHost.Cursor();
        var near = rect; near.Inflate(4, 6);
        if (!near.Contains(cursor) || rect.Width <= 0 || rect.Height <= 0) return null;
        double along = _compactAgendaDown ? (cursor.Y - rect.Top) / rect.Height * part.ActualHeight : (cursor.X - rect.Left) / rect.Width * part.ActualWidth;
        var kind = _compactAgendaKinds[^1].Kind;
        for (int i = 0; i < _compactAgendaKinds.Count - 1; i++)
            if (along < (_compactAgendaKinds[i].Right + _compactAgendaKinds[i + 1].Left) / 2) { kind = _compactAgendaKinds[i].Kind; break; }
        return kind switch { AgendaStripKind.Todo => AgendaView.Todos, AgendaStripKind.Note => AgendaView.Note, _ => AgendaView.Events };
    }

    private void OpenAgendaFromStrip(AgendaView view) => _app.Agenda?.Reveal(DateOnly.FromDateTime(AgendaStripNow), view, null, this);
}
