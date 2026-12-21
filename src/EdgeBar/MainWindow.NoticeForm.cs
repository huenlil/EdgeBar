using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;
using EdgeBar.Core.Agenda;
using EdgeBar.Core.Notices;

namespace EdgeBar;

public partial class MainWindow
{
    private NoticeFormState? _noticeForm;
    private const double EditorColumn = 360;

    private sealed record NoticeFormState(string NoticeId, AgendaEditor Editor, string? EventId, string? TodoId);

    private void OpenNoticeForm(Notice notice, NoticeAgendaTime time, bool typing = true, bool select = false)
    {
        var moment = time.Moment;
        var habits = AgendaCenter.Habits;
        var end = moment.End ?? (moment.AllDay ? moment.Start : AgendaCalendar.NewEventEnd(moment.Start, habits.AgendaEventMinutes));
        var text = NoticeAgenda.EventText(notice, time);
        ShowNoticeForm(notice, null, null, AgendaEditor.Kind.Event, text, moment.Start, end, moment.AllDay, AgendaRepeat.None, habits.AgendaRemind(moment.AllDay),
            NoticeAgenda.TodoText(notice), DateOnly.FromDateTime(moment.Start), typing, select || text.Confirm);
    }

    private void OpenNoticeForm(Notice notice, bool typing = true)
    {
        var now = DateTime.Now;
        var habits = AgendaCenter.Habits;
        var start = AgendaCalendar.NewEventStart(DateOnly.FromDateTime(now), now);
        var text = NoticeAgenda.EventText(notice, null);
        ShowNoticeForm(notice, null, null, AgendaEditor.Kind.Event, text, start, AgendaCalendar.NewEventEnd(start, habits.AgendaEventMinutes), false, AgendaRepeat.None,
            habits.AgendaRemind(false), NoticeAgenda.TodoText(notice), DateOnly.FromDateTime(now), typing, text.Confirm);
    }

    private void OpenNoticeForm(Notice notice, AgendaEvent? item, AgendaTodo? todo, bool typing = true)
    {
        var habits = AgendaCenter.Habits;
        if (item is not null)
            ShowNoticeForm(notice, item.Id, null, AgendaEditor.Kind.Event, new NoticeEventText(item.Title, item.Detail, false), item.Start, item.End, item.AllDay, item.Repeat, item.Remind,
                item.Title, item.FirstDay, typing, false);
        else if (todo is not null)
        {
            var start = AgendaCalendar.NewEventStart(todo.Day ?? DateOnly.FromDateTime(DateTime.Now), DateTime.Now);
            ShowNoticeForm(notice, null, todo.Id, AgendaEditor.Kind.Todo, NoticeAgenda.Untitled(todo.Text), start, AgendaCalendar.NewEventEnd(start, habits.AgendaEventMinutes), false,
                AgendaRepeat.None, habits.AgendaRemind(false), todo.Text, todo.Day, typing, false);
        }
    }

    private void ShowNoticeForm(Notice notice, string? eventId, string? todoId, AgendaEditor.Kind kind, NoticeEventText text, DateTime start, DateTime end, bool allDay,
        AgendaRepeat repeat, int? remind, string words, DateOnly? day, bool typing, bool select)
    {
        CloseNoticeForm();
        bool existing = eventId is not null || todoId is not null;
        var source = AgendaSource.From(notice);
        var editor = new AgendaEditor(Look, AgendaKeyboard, () => DateOnly.FromDateTime(DateTime.Now), kind, null,
            existing ? Loc.S("common.save") : Loc.S("common.add_event"), existing ? Loc.S("common.save") : Loc.S("mainwindow_noticeform.add_to_do"),
            source: () => NoticeSourceLine(source));
        editor.FillEvent(text.Title, text.Body, start, end, allDay, repeat, remind);
        editor.FillTodo(words, day);
        var state = new NoticeFormState(notice.Id, editor, eventId, todoId);
        editor.Submitted += () => SaveNoticeForm(state);
        editor.Cancelled += () => { CloseNoticeForm(); RenderNotices(); };
        _noticeForm = state;
        RenderNotices();
        if (typing) editor.FocusText(AgendaBeginTyping, select);
    }

    private FrameworkElement NoticeSourceLine(AgendaSource source)
    {
        var line = AgendaDraw.Words("", 11.5, 16, Look.Tertiary);
        var icon = AgendaSourceIcon(source, 13);
        icon.Margin = new Thickness(0, 0, 5, 0);
        line.Inlines.Add(new InlineUIContainer(icon) { BaselineAlignment = BaselineAlignment.Center });
        line.Inlines.Add(new Run(Loc.S("mainwindow_noticeform.from") + AgendaText.Source(source)));
        return line;
    }

    private void SaveNoticeForm(NoticeFormState state)
    {
        if (!ReferenceEquals(_noticeForm, state)) return;
        var editor = state.Editor;
        bool asTodo = editor.Showing == AgendaEditor.Kind.Todo;
        var todo = editor.Todo;
        var item = editor.Event;
        if (asTodo ? todo is null : item is null) return;
        var notice = _app.Notices.Hub.Notices.FirstOrDefault(n => n.Id == state.NoticeId);
        CloseNoticeForm();
        var book = _app.Agenda.Book;
        var now = DateTime.Now;
        if (state.EventId is { } eventId && book.FindEvent(eventId) is not null)
        {
            if (asTodo) { if (book.EventToTodo(eventId, todo!.Value.Day) is { } made) book.SetTodoText(made.Id, todo.Value.Text); }
            else { var v = item!.Value; book.UpdateEvent(eventId, v.Title, v.Start, v.End, v.AllDay, v.Body, v.Repeat, v.Remind); }
        }
        else if (state.TodoId is { } todoId && book.FindTodo(todoId) is not null)
        {
            if (asTodo) { book.SetTodoText(todoId, todo!.Value.Text); book.SetTodoDay(todoId, todo.Value.Day); }
            else { var v = item!.Value; book.TodoToEvent(todoId, v.Title, v.Start, v.End, v.AllDay, v.Body, v.Repeat, v.Remind); }
        }
        else if (notice is not null)
        {
            var source = AgendaSource.From(notice);
            if (asTodo) book.AddTodo(todo!.Value.Text, todo.Value.Day, now, source);
            else { var v = item!.Value; book.AddEvent(v.Title, v.Start, v.End, v.AllDay, now, v.Body, source, v.Repeat, v.Remind); }
        }
        RenderNotices();
    }

    private void CloseNoticeForm()
    {
        if (_noticeForm is not { } state) return;
        _noticeForm = null;
        _pageKey = "";
        bool typing = state.Editor.IsKeyboardFocusWithin;
        state.Editor.ClosePopups();
        Detach(state.Editor);
        if (typing) AgendaEndTyping();
    }

    private void KeepNoticeForm(Notice? focus)
    {
        if (_noticeForm is { } state && state.NoticeId != focus?.Id) CloseNoticeForm();
    }

    private bool NoticeFormKeepsPage(NoticeCenter center) => _noticeForm is { } state && FocusedNotice(center)?.Id == state.NoticeId;

    private FrameworkElement? NoticeFormColumn(Notice notice, out bool wide)
    {
        wide = true;
        if (_noticeForm is not { } state || state.NoticeId != notice.Id) return null;
        Detach(state.Editor);
        wide = FocusColumnWidth() >= EditorColumn;
        return new Grid { Margin = new Thickness(0, 4, wide ? 20 : 0, 0), Children = { state.Editor } };
    }

    private double FocusColumnWidth()
    {
        double total = ContentCanvas.Width - PageMargin.Left - PageMargin.Right;
        if (!double.IsFinite(total) || total <= 0) return EditorColumn;
        double list = NoticeListWidth(total);
        return Math.Max(FocusMinimum, total - list) - 20;
    }

    private static void Detach(FrameworkElement form)
    {
        if (form.Parent is Panel panel) panel.Children.Remove(form);
        else if (form.Parent is ContentControl holder) holder.Content = null;
    }

    private bool NoticeFormOpen(Notice notice) => _noticeForm?.NoticeId == notice.Id;

    private bool NoticeFormHolds => _noticeForm is { } state && (state.Editor.PopupOpen || IsActive);

    private bool NoticeFormEscape()
    {
        if (_noticeForm is not { } state) return false;
        if (state.Editor.PopupOpen) { state.Editor.ClosePopups(); return true; }
        CloseNoticeForm(); RenderNotices();
        return true;
    }

    private void NoticeFormPressedAt(object? source)
    {
        if (_noticeForm is not { } state || !state.Editor.IsKeyboardFocusWithin || source is not DependencyObject pressed) return;
        bool inForm = false;
        for (var node = pressed; node is not null; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is TextBoxBase) return;
            if (ReferenceEquals(node, state.Editor)) { inForm = true; break; }
        }
        if (inForm) { Keyboard.ClearFocus(); return; }
        AgendaEndTyping();
        Keyboard.ClearFocus();
    }
}
