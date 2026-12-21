using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EdgeBar.Core;
using EdgeBar.Core.Agenda;
using EdgeBar.Core.Notices;

namespace EdgeBar;

internal sealed partial class PlannerPage
{
    private ScrollViewer? _eventScroll, _todoScroll, _blockScroll;
    private double _eventOffset, _todoOffset;
    private double? _blockMinute;
    private bool _rebuilding;
    private bool _pressing, _showAfterPress;
    private bool? _blocksDrawn;

    private AgendaEditor? _editor;
    private string? _editorFor;
    private DateOnly _editorTime;
    private AgendaEditor? _closing;
    private readonly Dictionary<string, FrameworkElement> _rows = new(StringComparer.Ordinal);
    private string? _editingTodo;
    private TextBox? _todoEdit;
    private Border? _todoBar;
    private TextBox? _todoInput;
    private AgendaDayChip? _addChip;
    private DateOnly? _addDay;
    private bool _addDayPicked;
    private DateOnly? AddDay => _addDayPicked ? _addDay : _day;
    private AgendaDatePopup? _dayPopup;
    private string? _dayFor;
    private Grid? _noteHost;
    private NoteEditor? _noteEditor;
    private FrameworkElement? _noteHint;
    private DateOnly? _noteDay;
    private AgendaNote? _noteLoaded;
    private bool _noteDirty;
    private bool _noteTyping;
    private readonly System.Windows.Threading.DispatcherTimer _noteSave;
    private static readonly TimeSpan NoteDelay = TimeSpan.FromSeconds(.8);

    private static readonly TimeSpan BlockSpan = TimeSpan.FromMinutes(Math.Ceiling(PlannerTimeline.MinBlock * 60 / AgendaCalendar.MinHourHeight));

    public bool Holds(bool active) => _dayPopup?.IsOpen == true || _addChip?.Popup.IsOpen == true || _editor?.PopupOpen == true
        || active && (_editor is not null || _editingTodo is not null || IsKeyboardFocusWithin);

    public bool Escape()
    {
        if (_dayPopup?.IsOpen == true) { _dayPopup.Close(); return true; }
        if (_addChip?.Popup.IsOpen == true) { _addChip.Popup.Close(); return true; }
        if (_editor?.PopupOpen == true) { _editor.ClosePopups(); return true; }
        if (_editor is not null) { CloseEditor(null); return true; }
        if (_editingTodo is not null && _todoEdit is { } box)
        {
            _editingTodo = null; _todoEdit = null;
            Detach(box);
            _panel.AgendaEndTyping();
            Show();
            return true;
        }
        if (IsKeyboardFocusWithin) { SaveNote(); _panel.AgendaEndTyping(); Keyboard.ClearFocus(); return true; }
        return false;
    }

    public void PressedAt(object? source)
    {
        _pressing = true;
        if (!IsKeyboardFocusWithin || source is not DependencyObject pressed) return;
        for (var node = pressed; node is not null; node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (node is TextBoxBase && AgendaDraw.Within(node, this)) return;
        if (_editor is { } editor && AgendaDraw.Within(pressed, editor)) { Keyboard.ClearFocus(); return; }
        SaveNote();
        CommitTodo();
        _panel.AgendaEndTyping();
        Keyboard.ClearFocus();
    }

    public void Released()
    {
        _pressing = false;
        if (!_showAfterPress) return;
        _showAfterPress = false;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => { if (IsVisible) Show(); });
    }

    public void Flush() { SaveNote(); CommitTodo(); }

    public void Closed()
    {
        Flush();
        _dayPopup?.Close(); _addChip?.Popup.Close();
        bool hadTransient = _editor is not null || _marked is not null;
        if (_editor is not null) { PlannerTrace.FormClosed("the panel closed"); DropEditor(); }
        Finish();
        _marked = null; _markTimer.Stop();
        if (hadTransient) { _shownKey = ""; _blocksFast = null; }
    }

    private static void Detach(FrameworkElement? element)
    {
        switch (element?.Parent)
        {
            case Panel panel: panel.Children.Remove(element); break;
            case Decorator decorator: decorator.Child = null; break;
            case ContentControl content: content.Content = null; break;
        }
    }

    private void Restyle()
    {
        SaveNote();
        CommitTodo();
        _dayPopup?.Close(); _dayPopup = null;
        if (_editor is not null) DropEditor();
        Finish();
        string typed = _todoInput?.Text ?? "";
        _addChip?.Popup.Close();
        Detach(_todoBar); Detach(_noteHost);
        _todoBar = null; _todoInput = null; _addChip = null;
        _noteHost = null; _noteEditor = null; _noteHint = null; _noteDay = null; _noteLoaded = null; _noteFull = null;
        if (typed.Length > 0) { TodoBar(); _todoInput!.Text = typed; }
        _eventScroll = _todoScroll = _blockScroll = null;
        _blocksFast = null;
    }

    private void DetachTyping()
    {
        Detach(_editor); Detach(_todoBar); Detach(_noteHost); Detach(_todoEdit);
        Finish();
    }

    private void ShowBody(string baseKey, DateTime now)
    {
        _rows.Clear();
        _blocksFast = null;
        FrameworkElement content = _view switch
        {
            AgendaView.Todos => TodoList(),
            AgendaView.Note => NoteView(),
            _ => _blocks ? Blocks(baseKey, now) : EventList(now)
        };
        if (!ReferenceEquals(_body.Child, content)) { _rebuilding = true; try { _body.Child = content; } finally { _rebuilding = false; } }
    }

    private void ShowFooter()
    {
        FrameworkElement? foot = _view switch { AgendaView.Events => AddRow(), AgendaView.Todos => TodoBar(), _ => null };
        _footer.Visibility = foot is null ? Visibility.Collapsed : Visibility.Visible;
        if (!ReferenceEquals(_footer.Child, foot)) { _rebuilding = true; try { Detach(foot); _footer.Child = foot; } finally { _rebuilding = false; } }
        PlaceEditor();
    }

    private ScrollViewer NewScroll(Action<double> remember)
    {
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
            PanningMode = PanningMode.VerticalOnly, Background = Brushes.Transparent
        };
        NoticeFade.Foot(scroll, 18);
        MainWindow.PassWheel(scroll);
        scroll.ScrollChanged += (_, e) => { if (!_rebuilding && e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0) remember(scroll.VerticalOffset); };
        return scroll;
    }

    private void Fill(ScrollViewer scroll, FrameworkElement content, double offset) => Fill(scroll, content, () => offset);

    private void Fill(ScrollViewer scroll, FrameworkElement content, Func<double> offset)
    {
        var focused = Keyboard.FocusedElement as UIElement;
        bool within = focused is not null && AgendaDraw.Within(focused, scroll);
        _rebuilding = true;
        try
        {
            scroll.Content = content;
            if (within && focused is not null && AgendaDraw.Within(focused, content)) focused.Focus();
            if (offset() > 0 && scroll.IsLoaded) { scroll.UpdateLayout(); scroll.ScrollToVerticalOffset(offset()); }
            else if (offset() > 0) scroll.Loaded += Restore;
        }
        finally { _rebuilding = false; }
        void Restore(object sender, RoutedEventArgs e) { scroll.Loaded -= Restore; scroll.ScrollToVerticalOffset(offset()); }
    }

    private TextBlock Empty(string text)
    {
        var line = AgendaDraw.Words(text, 12, 18, Look.Tertiary);
        line.Margin = new Thickness(RowInset, 4, 0, 4);
        return line;
    }

    private const double RowInset = 8;

    private FrameworkElement EventList(DateTime now)
    {
        var scroll = _eventScroll ??= NewScroll(offset => _eventOffset = offset);
        var list = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        var segments = Book.Segments(_day);
        if (segments.Count == 0) list.Children.Add(Empty(Loc.S("plannerpage_day.no_events")));
        foreach (var segment in segments) list.Children.Add(EventRow(segment, now));
        Fill(scroll, list, _eventOffset);
        return scroll;
    }

    private FrameworkElement EventRow(AgendaSegment segment, DateTime now)
    {
        var item = segment.Event;
        bool past = AgendaQuery.Phase(segment, now) == AgendaPhase.Past, marked = _marked == item.Id, editing = _editorFor == "event:" + item.Id;
        var grid = new Grid();
        foreach (var width in new[] { 36.0, 8, 2, 8 }) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        if (segment.AllDay)
        {
            var all = AgendaDraw.Words(Loc.S("common.all_day"), Loc.IsEnglish ? 10.5 : 12, 17, Look.Secondary);
            all.TextAlignment = TextAlignment.Right; all.TextTrimming = TextTrimming.None;
            grid.Children.Add(all);
        }
        else
        {
            var start = AgendaDraw.Words(AgendaText.Clock(segment.Start, segment.Day), 12, 17, past ? Look.Secondary : Look.Primary);
            var end = AgendaDraw.Words(AgendaText.Clock(segment.End, segment.Day), 11, 15, Look.Tertiary);
            start.TextAlignment = TextAlignment.Right; end.TextAlignment = TextAlignment.Right;
            grid.Children.Add(new StackPanel { Children = { start, end } });
        }
        var bar = new Border { Width = 2, CornerRadius = new CornerRadius(1), Background = UI.Brush(past ? Look.Track : Look.Accent) };
        Grid.SetColumn(bar, 2); grid.Children.Add(bar);
        var text = new StackPanel();
        text.Children.Add(AgendaDraw.Words(item.Title, 12.5, 17, past ? Look.Secondary : Look.Primary, past ? null : FontWeights.SemiBold));
        var phase = AgendaQuery.Phase(segment, now);
        string? status = AgendaText.Status(segment, now);
        string? repeat = AgendaText.Repeat(item);
        string? remind = item.RemindAt > now ? AgendaReminders.Text(item.Remind, item.AllDay) : null;
        string? body = item.Detail is { } detail ? NoticeText.Summary(detail) : null;
        if (Second(item.Source, [repeat, body], status, phase == AgendaPhase.Ongoing && segment.Day == Today, marked, 11.5, 15, Look.Secondary, remind) is { } second) text.Children.Add(second);
        Grid.SetColumn(text, 4); grid.Children.Add(text);

        string rest = marked ? AgendaDraw.Tint(Look.Accent, .16) : editing ? Look.Fill : "#00000000";
        var row = new Border { Padding = new Thickness(RowInset, 5, RowInset, 5), CornerRadius = new CornerRadius(Look.Corner(8)), Background = UI.Brush(rest), Child = grid, Cursor = Cursors.Hand };
        Hover(row, rest);
        row.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenEvent(item, row); };
        AutomationProperties.SetName(row, item.Title + " " + (segment.AllDay ? Loc.S("common.all_day") : AgendaText.Times(segment)));
        _rows[item.Id] = row;
        if (marked) RevealMarked(row);
        return row;
    }

    private void Hover(Border row, string rest)
    {
        Feedback.SetOwnHover(row, true);
        row.MouseEnter += (_, _) => row.Background = UI.Brush(Look.Hex("hover"));
        row.MouseLeave += (_, _) => row.Background = UI.Brush(rest);
    }

    private FrameworkElement? Second(AgendaSource? source, IEnumerable<string?> words, string? status, bool live, bool marked, double size, double line, string color, string? remind = null)
    {
        var lead = AgendaDraw.Words("", size, line, color);
        bool any = false;
        void Space() { if (any) lead.Inlines.Add(new Run(" · ")); any = true; }
        if (source is not null)
        {
            var icon = _panel.AgendaSourceIcon(source, 14);
            icon.Margin = new Thickness(0, 0, 5, 0);
            lead.Inlines.Add(new InlineUIContainer(icon) { BaselineAlignment = BaselineAlignment.Center });
            var run = new Run(AgendaText.Source(source));
            if (_panel.AgendaNoticeKept(source.NoticeId))
            {
                run.Cursor = Cursors.Hand;
                run.MouseEnter += (_, _) => run.TextDecorations = TextDecorations.Underline;
                run.MouseLeave += (_, _) => run.TextDecorations = null;
                run.MouseLeftButtonDown += (_, e) => e.Handled = true;
                run.MouseLeftButtonUp += (_, e) => { e.Handled = true; Flush(); _panel.AgendaOpenNotice(source.NoticeId); };
                run.ToolTip = Loc.S("plannerpage_day.show_this_notice");
            }
            lead.Inlines.Add(run);
            any = true;
        }
        foreach (var word in words) if (!string.IsNullOrWhiteSpace(word)) { Space(); lead.Inlines.Add(new Run(word.Trim())); }
        var block = AgendaDraw.Words("", size, line, color);
        bool tail = false;
        void Gap() { if (any || tail) block.Inlines.Add(new Run(" · ")); tail = true; }
        if (status is not null) { Gap(); block.Inlines.Add(new Run(status) { Foreground = live ? UI.Brush(Look.Reminder) : block.Foreground }); }
        if (remind is not null)
        {
            Gap();
            double bellSize = size - 0.5;
            var bell = AgendaDraw.Icon(AgendaRemindField.BellIcon, bellSize, Look.Reminder);
            bell.Margin = new Thickness(0, 0, 3, 0);
            bell.RenderTransform = new TranslateTransform(0, bellSize * (24 - 11.5) / 24 - Fonts.InkRise * size);
            block.Inlines.Add(new InlineUIContainer(bell) { BaselineAlignment = BaselineAlignment.Baseline });
            block.Inlines.Add(new Run(remind));
        }
        if (marked) { Gap(); block.Inlines.Add(new Run(Loc.S("plannerpage_day.just_added"))); }
        if (!tail) return any ? lead : null;
        if (!any) return block;
        return new PlannerLeadTail { ClipToBounds = true, Children = { lead, block } };
    }

    private static string BlocksState(IReadOnlyList<AgendaSegment> segments, DateTime now)
        => string.Join(';', segments.Where(segment => !segment.AllDay).Select(segment => ((int)AgendaQuery.Phase(segment, now)) + ":" + AgendaText.Left(segment, now)));

    private FrameworkElement Blocks(string baseKey, DateTime now)
    {
        var segments = Book.Segments(_day);
        if (_day == Today) _blocksFast = (baseKey, BlocksState(segments, now));
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        var whole = segments.Where(segment => segment.AllDay).ToList();
        if (whole.Count > 0)
        {
            var chips = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var segment in whole)
            {
                var item = segment.Event;
                bool marked = _marked == item.Id;
                string words = segment.MultiDay ? $"{item.Title} · {AgendaText.DayOf(segment)}" : item.Title;
                var label = AgendaDraw.Words(words, 11.5, 18, Look.Primary);
                label.VerticalAlignment = VerticalAlignment.Center;
                var chip = new Border
                {
                    Height = 20, CornerRadius = new CornerRadius(Look.Corner(6)), Padding = new Thickness(8, 0, 8, 0), MaxWidth = 280, Margin = new Thickness(0, 0, 6, 0),
                    Background = UI.Brush(AgendaDraw.Tint(Look.Accent, marked ? .32 : .2)), BorderBrush = UI.Brush(Look.Accent), BorderThickness = new Thickness(2, 0, 0, 0), Child = label, Cursor = Cursors.Hand
                };
                chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenEvent(item, chip); };
                AutomationProperties.SetName(chip, words);
                chips.Children.Add(chip);
            }
            grid.Children.Add(new Border { Height = 20, ClipToBounds = true, Child = chips, Margin = new Thickness(0, 0, 0, 6) });
        }
        var scroll = _blockScroll ??= BlockScroll();
        var line = new PlannerTimeline { Hour = AgendaCalendar.HourHeightFor(scroll.ActualHeight) };
        for (int hour = 0; hour <= 24; hour++)
        {
            line.Add(new Border { Height = 1, Background = UI.Brush(Look.Hairline) }, new(PlannerTimeline.Kind.Line, hour * 60, hour * 60));
            var label = AgendaDraw.Words($"{hour:00}:00", 10.5, 12, Look.Tertiary);
            label.TextAlignment = TextAlignment.Right;
            line.Add(label, new(PlannerTimeline.Kind.Label, hour * 60, hour * 60));
        }
        if (_day == Today)
        {
            double minute = now.TimeOfDay.TotalMinutes;
            var mark = new Grid { Height = 6, IsHitTestVisible = false };
            mark.Children.Add(new Border { Height = 1.5, Background = UI.Brush(Look.Hex("danger")), VerticalAlignment = VerticalAlignment.Center });
            mark.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = UI.Brush(Look.Hex("danger")), HorizontalAlignment = HorizontalAlignment.Left });
            line.Add(mark, new(PlannerTimeline.Kind.Now, minute, minute));
        }
        foreach (var placement in AgendaQuery.Columns(segments, BlockSpan)) line.Add(Block(placement.Segment, now), Slot(placement));
        _blockMinute ??= AgendaCalendar.OpeningMinute(segments);
        Grid.SetRow(scroll, 1);
        _rebuilding = true;
        try { Detach(scroll); grid.Children.Add(scroll); } finally { _rebuilding = false; }
        Fill(scroll, line, () => _blockMinute is { } top ? line.OffsetOf(top) : 0);
        return grid;
    }

    private ScrollViewer BlockScroll()
    {
        var scroll = NewScroll(offset => { if (_blockScroll?.Content is PlannerTimeline line) _blockMinute = line.MinuteAt(offset); });
        scroll.SizeChanged += (_, e) =>
        {
            if (!e.HeightChanged || scroll.Content is not PlannerTimeline line) return;
            double hour = AgendaCalendar.HourHeightFor(scroll.ActualHeight);
            if (hour == line.Hour) return;
            line.Hour = hour;
            if (_blockMinute is { } top) scroll.ScrollToVerticalOffset(line.OffsetOf(top));
        };
        return scroll;
    }

    private static PlannerTimeline.Slot Slot(AgendaPlacement placement)
    {
        var segment = placement.Segment;
        double from = (segment.Start - AgendaTime.Midnight(segment.Day)).TotalMinutes, to = (segment.End - AgendaTime.Midnight(segment.Day)).TotalMinutes;
        return new(PlannerTimeline.Kind.Block, from, Math.Max(to, from + 30), placement.Column, placement.Columns);
    }

    private FrameworkElement Block(AgendaSegment segment, DateTime now)
    {
        var item = segment.Event;
        bool past = AgendaQuery.Phase(segment, now) == AgendaPhase.Past, marked = _marked == item.Id;
        string surface = Look.Hex("surface");
        string rest = AgendaDraw.Mix(surface, Look.Accent, past ? .14 : marked ? .45 : .3), over = AgendaDraw.Mix(surface, Look.Accent, past ? .2 : marked ? .5 : .38);
        string title = past ? Look.Secondary : Look.Primary;
        var times = AgendaText.Times(segment);
        if (AgendaText.Left(segment, now) is { } left) times += " · " + left;
        if (marked) times += " · " + Loc.S("plannerpage_day.just_added");
        var name = AgendaDraw.Words(item.Title, 11.5, 15, title, FontWeights.SemiBold);
        var when = AgendaDraw.Words(times, 11, 14, Look.Secondary);
        var two = new StackPanel { Margin = new Thickness(0, 1, 0, 0), Children = { name, when } };
        var one = AgendaDraw.Words("", 11.5, 14, title, FontWeights.SemiBold);
        one.Inlines.Add(new Run(item.Title));
        one.Inlines.Add(new Run(" " + times) { FontSize = 11, FontWeight = FontWeights.Normal, Foreground = UI.Brush(Look.Secondary) });
        one.VerticalAlignment = VerticalAlignment.Center;
        var content = new PlannerBlockWords(two, one);
        var block = new Border
        {
            CornerRadius = new CornerRadius(Look.Corner(5)), Background = UI.Brush(rest), BorderBrush = UI.Brush(past ? AgendaDraw.Tint(Look.Accent, .5) : Look.Accent),
            BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(6, 0, 6, 0), Child = content, ClipToBounds = true, Cursor = Cursors.Hand
        };
        Feedback.SetOwnHover(block, true);
        block.MouseEnter += (_, _) => block.Background = UI.Brush(over);
        block.MouseLeave += (_, _) => block.Background = UI.Brush(rest);
        block.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenEvent(item, block); };
        _rows[item.Id] = block;
        AutomationProperties.SetName(block, item.Title + " " + times);
        if (marked) RevealMarked(block);
        return block;
    }

    private FrameworkElement AddRow()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var plus = AgendaDraw.CentredIcon(AgendaDraw.Plus, 13, Look.Tertiary);
        var words = AgendaDraw.Label(Loc.S("plannerpage_day.add_event"), 12, Look.Tertiary);
        words.Margin = new Thickness(8, 0, 0, 0);
        var add = AgendaDraw.Face(Look, new StackPanel { Orientation = Orientation.Horizontal, Children = { plus, words } }, Loc.S("plannerpage_day.add_event"), () => OpenEvent(null, _footer), 28, 8, new Thickness(8, 0, 8, 0), Look.Fill);
        AgendaDraw.Fit(add, words, 28);
        add.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        ((Border)add.Content).HorizontalAlignment = HorizontalAlignment.Stretch;
        grid.Children.Add(add);
        var segments = new List<Button>();
        foreach (var (blocks, data, name) in new[] { (false, "M8 6h13M8 12h13M8 18h13M3 6h.01M3 12h.01M3 18h.01", Loc.S("plannerpage_day.list")), (true, "M4 4h6v7H4zM14 8h6v9h-6zM4 15h6v5H4z", Loc.S("plannerpage_day.blocks")) })
        {
            bool on = blocks == _blocks;
            var icon = AgendaDraw.CentredIcon(data, 13, on ? Look.Primary : Look.Secondary);
            bool choice = blocks;
            var button = AgendaDraw.Segment(Look, icon, name, on, () => SetBlocks(choice), bright => ((Path)((Canvas)icon.Child).Children[0]).Stroke = UI.Brush(bright ? Look.Primary : Look.Secondary),
                24, new Thickness(7, 0, 7, 0));
            segments.Add(button);
        }
        int? from = _blocksDrawn is { } drawn && drawn != _blocks ? (drawn ? 1 : 0) : null;
        _blocksDrawn = _blocks;
        var group = AgendaDraw.Segments(Look, segments, _blocks ? 1 : 0, from, Soft.For(_panel.PanelSettings));
        group.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(group, 1);
        grid.Children.Add(group);
        return grid;
    }

    private void OpenEvent(AgendaEvent? item, FrameworkElement from)
    {
        var series = item is null ? null : Book.FindEvent(item.Id) ?? item;
        var editor = NewEditor(AgendaEditor.Kind.Event, item is null ? Loc.S("plannerpage_day.new_event") : Loc.S("plannerpage_day.edit_event"),
            item is null ? Loc.S("plannerpage_day.add") : Loc.S("common.save"), delete: item is not null, convert: false, series?.Source);
        if (series is not null)
        {
            editor.FillEvent(series.Title, series.Detail, series.Start, series.End, series.AllDay, series.Repeat, series.Remind);
            _editorTime = item!.FirstDay;
            editor.Series = series.Repeats;
            editor.SeriesHasEarlier = series.OccursBefore(_editorTime);
        }
        else
        {
            var habits = AgendaCenter.Habits;
            var start = AgendaCalendar.NewEventStart(_day, Now);
            editor.FillEvent("", null, start, AgendaCalendar.NewEventEnd(start, habits.AgendaEventMinutes), false, AgendaRepeat.None, habits.AgendaRemind(false));
        }
        Open(editor, item is null ? "new" : "event:" + item.Id, from, select: false);
    }

    private void OpenTodo(AgendaTodo todo, FrameworkElement from)
    {
        var editor = NewEditor(AgendaEditor.Kind.Todo, Loc.S("plannerpage_day.edit_to_do"), Loc.S("common.save"), delete: true, convert: true, todo.Source);
        editor.FillTodo(todo.Text, todo.Day);
        string id = todo.Id;
        editor.Converting += () => { if (Book.FindTodo(id) is { } kept) Convert(kept, editor.TodoText, editor.Todo is { } typed ? typed.Day : kept.Day, null); };
        Open(editor, "todo:" + id, from, select: false);
    }

    private void Convert(AgendaTodo todo, string text, DateOnly? day, FrameworkElement? from)
    {
        var words = NoticeAgenda.Untitled(text);
        var editor = NewEditor(AgendaEditor.Kind.Event, Loc.S("agendaeditor.make_it_an_event"), Loc.S("agendaeditor.make_it_an_event"), delete: false, convert: false, todo.Source);
        var habits = AgendaCenter.Habits;
        var start = AgendaCalendar.NewEventStart(day ?? _day, Now);
        editor.FillEvent(words.Title, words.Body, start, AgendaCalendar.NewEventEnd(start, habits.AgendaEventMinutes), false, AgendaRepeat.None, habits.AgendaRemind(false));
        Open(editor, "convert:" + todo.Id, from, select: words.Confirm);
    }

    private AgendaEditor NewEditor(AgendaEditor.Kind kind, string heading, string submit, bool delete, bool convert, AgendaSource? source)
        => new(Look, _panel.AgendaKeyboard, () => Today, kind, heading, submit, submit, delete, convert, source is null ? null : () => SourceLine(source));

    private FrameworkElement SourceLine(AgendaSource source)
    {
        var line = AgendaDraw.Words("", 11.5, 16, Look.Tertiary);
        var icon = _panel.AgendaSourceIcon(source, 13);
        icon.Margin = new Thickness(0, 0, 5, 0);
        line.Inlines.Add(new InlineUIContainer(icon) { BaselineAlignment = BaselineAlignment.Center });
        line.Inlines.Add(new Run(Loc.S("mainwindow_noticeform.from") + AgendaText.Source(source)));
        return line;
    }

    private void Open(AgendaEditor editor, string what, FrameworkElement? from, bool select)
    {
        CommitTodo();
        _dayPopup?.Close();
        var origin = from is not null && from.IsVisible && AgendaDraw.Within(from, this) ? Bounds(from) : Rect.Empty;
        if (_editor is not null) DropEditor();
        Finish();
        editor.Submitted += () => SubmitEditor(editor);
        editor.Cancelled += () => { if (ReferenceEquals(_editor, editor)) CloseEditor(null); };
        editor.Deleted += scope => DeleteEditor(editor, scope);
        _editor = editor; _editorFor = what;
        if (Look.Translucent)
        {
            editor.Swept += CutUnderEditorSoon;
            editor.SizeChanged += (_, _) => CutUnderEditorSoon();
        }
        PlannerTrace.FormOpened(what);
        PlaceEditor();
        editor.Grow(() => InEditor(editor, origin), !origin.IsEmpty && Soft.For(_panel.PanelSettings));
        Show(force: true);
        editor.FocusText(_panel.AgendaBeginTyping, select);
    }

    private void PlaceEditor()
    {
        foreach (var each in new[] { _editor, _closing })
        {
            if (each is null) continue;
            if (!ReferenceEquals(each.Parent, this)) { Detach(each); Children.Add(each); }
            Panel.SetZIndex(each, 10);
            bool beside = _layout == AgendaLayout.Wide && ColumnDefinitions.Count == 3;
            Grid.SetColumn(each, beside ? 2 : 0);
            Grid.SetColumnSpan(each, beside ? 1 : Math.Max(1, ColumnDefinitions.Count));
        }
        if (Look.Translucent && (_editor ?? _closing) is not null) CutUnderEditorSoon();
    }

    private Rect Bounds(FrameworkElement element) => element.TransformToAncestor(this).TransformBounds(new Rect(element.RenderSize));

    private Rect InEditor(AgendaEditor editor, Rect rect)
    {
        if (rect.IsEmpty || !editor.IsVisible) return Rect.Empty;
        var at = editor.TranslatePoint(new Point(), this);
        return new Rect(rect.X - at.X, rect.Y - at.Y, rect.Width, rect.Height);
    }

    private void SubmitEditor(AgendaEditor editor)
    {
        if (!ReferenceEquals(_editor, editor) || _editorFor is not { } what) return;
        var now = Now;
        string? saved = null;
        if (editor.Showing == AgendaEditor.Kind.Todo)
        {
            if (editor.Todo is not { } todo || !what.StartsWith("todo:", StringComparison.Ordinal)) return;
            string id = what[5..];
            Book.SetTodoText(id, todo.Text);
            Book.SetTodoDay(id, todo.Day);
            saved = id;
        }
        else
        {
            if (editor.Event is not { } value) return;
            if (what.StartsWith("event:", StringComparison.Ordinal))
            {
                string id = what[6..];
                saved = (Book.UpdateEvent(id, value.Title, value.Start, value.End, value.AllDay, value.Body, value.Repeat, value.Remind)
                    ?? Book.AddEvent(value.Title, value.Start, value.End, value.AllDay, now, value.Body, repeat: value.Repeat, remind: value.Remind))?.Id;
            }
            else if (what.StartsWith("convert:", StringComparison.Ordinal))
            {
                var made = Book.TodoToEvent(what[8..], value.Title, value.Start, value.End, value.AllDay, value.Body, value.Repeat, value.Remind)
                    ?? Book.AddEvent(value.Title, value.Start, value.End, value.AllDay, now, value.Body, repeat: value.Repeat, remind: value.Remind);
                if (made is not null) { ShowMade(made); saved = made.Id; }
            }
            else saved = Book.AddEvent(value.Title, value.Start, value.End, value.AllDay, now, value.Body, repeat: value.Repeat, remind: value.Remind)?.Id;
        }
        CloseEditor(saved);
    }

    private void ShowMade(AgendaEvent made)
    {
        SaveNote();
        _view = AgendaView.Events;
        var settings = _panel.PanelSettings;
        if (settings.AgendaView != _view) { settings.AgendaView = _view; _panel.AgendaSettingsEdited(); }
        _day = made.FirstDay; _month = new DateOnly(_day.Year, _day.Month, 1);
        _addDayPicked = false;
        _eventOffset = _todoOffset = 0; _blockMinute = null;
        _marked = made.Id; _markedDay = _day;
        _markTimer.Stop(); _markTimer.Start();
        _revealPending = true;
    }

    private void DeleteEditor(AgendaEditor editor, AgendaDeleteScope scope)
    {
        if (!ReferenceEquals(_editor, editor) || _editorFor is not { } what) return;
        var time = _editorTime;
        DropEditor();
        if (what.StartsWith("event:", StringComparison.Ordinal))
            _ = scope switch
            {
                AgendaDeleteScope.This => Book.SkipOccurrence(what[6..], time),
                AgendaDeleteScope.Later => Book.EndBefore(what[6..], time),
                _ => Book.RemoveEvent(what[6..])
            };
        else if (what.StartsWith("todo:", StringComparison.Ordinal)) Book.RemoveTodo(what[5..]);
        Show();
    }

    private void CloseEditor(string? saved)
    {
        if (_editor is not { } editor) return;
        string? what = _editorFor;
        bool typing = editor.IsKeyboardFocusWithin;
        PlannerTrace.FormClosed(typing ? "CloseEditor, typing" : "CloseEditor");
        editor.ClosePopups();
        _editor = null; _editorFor = null;
        if (typing) _panel.AgendaEndTyping();
        Finish();
        _closing = editor;
        Show(force: true);
        string? id = saved ?? (what is { } opened && opened.IndexOf(':') is var colon and > 0 ? opened[(colon + 1)..] : null);
        UpdateLayout();
        var target = id is not null && _rows.TryGetValue(id, out var row) && row.IsVisible ? Bounds(row) : _footer.IsVisible ? Bounds(_footer) : Rect.Empty;
        editor.Shrink(() => InEditor(editor, target), !target.IsEmpty && Soft.For(_panel.PanelSettings), () => { if (ReferenceEquals(_closing, editor)) Finish(); });
    }

    private void DropEditor()
    {
        if (_editor is not { } editor) return;
        bool typing = editor.IsKeyboardFocusWithin;
        editor.ClosePopups();
        _editor = null; _editorFor = null;
        Detach(editor);
        CutUnderEditor();
        if (typing) _panel.AgendaEndTyping();
    }

    private void Finish()
    {
        if (_closing is not { } closing) return;
        _closing = null;
        Detach(closing);
        CutUnderEditor();
    }

    private bool _cutPending;
    private void CutUnderEditorSoon()
    {
        if (_cutPending) return;
        _cutPending = true;
        Dispatcher.BeginInvoke(() => { _cutPending = false; CutUnderEditor(); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }
    private void CutUnderEditor()
    {
        var editor = _editor ?? _closing;
        bool cut = editor is not null && Look.Translucent && ReferenceEquals(editor.Parent, this) && editor.ActualWidth > 0 && editor.ActualHeight > 0;
        foreach (UIElement child in Children)
        {
            if (child is AgendaEditor) continue;
            if (!cut || child is not FrameworkElement element) { child.ClearValue(UIElement.ClipProperty); continue; }
            if (Grid.GetColumnSpan(editor!) == 1 && Grid.GetColumn(element) != Grid.GetColumn(editor!)) { element.ClearValue(UIElement.ClipProperty); continue; }
            Geometry shown = editor!.Clip as RectangleGeometry ?? new RectangleGeometry(new Rect(0, 0, editor.ActualWidth, editor.ActualHeight));
            var at = editor.TranslatePoint(new Point(), element);
            var under = new GeometryGroup { Children = { shown }, Transform = new TranslateTransform(at.X, at.Y) };
            var whole = new RectangleGeometry(new Rect(-4096, -4096, 8192 + element.ActualWidth, 8192 + element.ActualHeight));
            element.Clip = new CombinedGeometry(GeometryCombineMode.Exclude, whole, under);
        }
    }

    private FrameworkElement TodoList()
    {
        var scroll = _todoScroll ??= NewScroll(offset => _todoOffset = offset);
        var today = Today;
        var todos = AgendaQuery.Arranged(Book.TodosOf(_day, today), AgendaCenter.Habits.AgendaDoneTodos);
        var list = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        foreach (var todo in todos.Main) list.Children.Add(TodoRow(todo, today));
        if (todos.Main.Count == 0) list.Children.Add(Empty(Loc.S("plannerpage_day.no_to_dos")));
        if (todos.LongTerm.Count > 0)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(AgendaDraw.Words(Loc.S("common.anytime"), 11.5, 18, Look.Secondary, FontWeights.SemiBold));
            int open = todos.LongTerm.Count(todo => !todo.Done);
            if (open > 0) { var figure = AgendaDraw.Words(open.ToString(CultureInfo.InvariantCulture), 11.5, 18, Look.Tertiary); figure.Margin = new Thickness(6, 0, 0, 0); head.Children.Add(figure); }
            list.Children.Add(new Border { BorderBrush = UI.Brush(Look.Hairline), BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(RowInset, 6, 0, 0), Height = 30, Child = head });
            foreach (var todo in todos.LongTerm) list.Children.Add(TodoRow(todo, today));
        }
        Fill(scroll, list, _todoOffset);
        return scroll;
    }

    private FrameworkElement TodoRow(AgendaTodo todo, DateOnly today)
    {
        bool marked = _marked == todo.Id;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var check = AgendaFields.Check(Look, todo.Done, Loc.S("plannerpage_day.done") + todo.Text);
        string id = todo.Id;
        check.Checked += (_, _) => Book.SetDone(id, true, Now, _day);
        check.Unchecked += (_, _) => Book.SetDone(id, false, Now);
        var text = new StackPanel();
        TextBlock firstLine;
        if (_editingTodo == todo.Id && _todoEdit is { } edit)
        {
            Detach(edit);
            text.Children.Add(edit);
            firstLine = AgendaDraw.Words(InkCentredText.HasChinese(todo.Text) ? "中" : "H", 12.5, 18, Look.Primary);
        }
        else
        {
            var words = AgendaDraw.Words(todo.Text, 12.5, 18, todo.Done ? Look.Tertiary : Look.Primary, wrap: true);
            if (todo.Done) words.TextDecorations = TextDecorations.Strikethrough;
            words.Cursor = Cursors.IBeam; words.Background = Brushes.Transparent;
            words.MouseLeftButtonUp += (_, e) => { e.Handled = true; BeginTodoEdit(todo); };
            text.Children.Add(words);
            firstLine = words;
        }
        grid.Children.Add(new InkLineAligned(firstLine, check));
        if (Second(todo.Source, [], null, false, marked, 11, 15, Look.Tertiary) is { } second) { second.Margin = new Thickness(0, 1, 0, 0); text.Children.Add(second); }
        Grid.SetColumn(text, 2); grid.Children.Add(text);
        Border row = null!;
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(Act(Loc.S("plannerpage_day.expand"), Loc.S("plannerpage_day.open_to_edit"), () => { if (Book.FindTodo(id) is { } kept) OpenTodo(kept, row); }));
        Button move = null!;
        move = Act(Loc.S("plannerpage_day.change_date"), Loc.S("plannerpage_day.change_the_date"), () => PickDay(id, move));
        actions.Children.Add(move);
        actions.Children.Add(Act(Loc.S("plannerpage_day.make_event"), Loc.S("agendaeditor.make_it_an_event"), () => { if (Book.FindTodo(id) is { } kept) Convert(kept, kept.Text, kept.Day, row); }));
        var remove = AgendaDraw.IconButton(Look, "M3 6h18M19 6v14c0 1-1 2-2 2H7c-1 0-2-1-2-2V6M8 6V4c0-1 1-2 2-2h4c1 0 2 1 2 2v2M10 11v6M14 11v6", Loc.S("common.delete"), () => Book.RemoveTodo(id));
        remove.Margin = new Thickness(2, 0, 0, 0);
        actions.Children.Add(remove);
        bool clear = Look.Translucent;
        var cover = new Border { Background = clear ? null : UI.Brush(Look.Hex("hover")), Padding = new Thickness(8, 0, 0, 0), Child = actions };
        var shield = new Border { Background = clear ? Brushes.Transparent : UI.Brush(Look.Hex("surface")), Child = cover, Visibility = Visibility.Collapsed };
        if (clear) text.SizeChanged += (_, _) => CutUnder(text, shield);
        var over = new PlannerOverlay { Child = shield, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -1, 0, 0) };
        Grid.SetColumn(over, 2);
        grid.Children.Add(over);

        string rest = marked ? AgendaDraw.Tint(Look.Accent, .16) : "#00000000";
        row = new Border { Padding = new Thickness(RowInset, 4, RowInset, 4), CornerRadius = new CornerRadius(Look.Corner(8)), Background = UI.Brush(rest), Child = grid };
        Feedback.SetOwnHover(row, true);
        void Paint(bool over)
        {
            bool shown = over || _dayFor == id;
            row.Background = UI.Brush(shown ? Look.Hex("hover") : rest);
            shield.Visibility = shown && _editingTodo != id ? Visibility.Visible : Visibility.Collapsed;
            if (clear) CutUnder(text, shield);
        }
        row.MouseEnter += (_, _) => Paint(true);
        row.MouseLeave += (_, _) => Paint(false);
        if (_dayFor == id) Paint(false);
        AutomationProperties.SetName(row, todo.Text);
        _rows[todo.Id] = row;
        if (marked) RevealMarked(row);
        return row;
    }

    private static void CutUnder(FrameworkElement words, FrameworkElement shield)
    {
        if (shield.Visibility != Visibility.Visible) { words.ClearValue(UIElement.ClipProperty); return; }
        shield.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double width = shield.DesiredSize.Width, height = shield.DesiredSize.Height;
        if (width <= 0 || height <= 0) { words.ClearValue(UIElement.ClipProperty); return; }
        double all = words.ActualWidth, tall = words.ActualHeight;
        var whole = new RectangleGeometry(new Rect(-4, -4, all + 8, tall + 8));
        var under = new RectangleGeometry(new Rect(all - width, -1, width, height));
        var clip = new CombinedGeometry(GeometryCombineMode.Exclude, whole, under);
        clip.Freeze();
        words.Clip = clip;
    }

    private Button Act(string words, string name, Action click)
    {
        var label = AgendaDraw.Label(words, 11.5, Look.Secondary);
        var button = AgendaDraw.Face(Look, label, name, click, 20, 6, new Thickness(6, 0, 6, 0));
        AgendaDraw.Fit(button, label, 20);
        button.VerticalAlignment = VerticalAlignment.Center;
        return button;
    }

    private void PickDay(string id, FrameworkElement anchor)
    {
        if (Book.FindTodo(id) is not { } todo) return;
        _dayPopup ??= new AgendaDatePopup(Look);
        _dayPopup.Closed -= DayClosed; _dayPopup.Closed += DayClosed;
        _dayFor = id;
        _dayPopup.ShowTodoDay(anchor, todo.Day, Today, day => Book.SetTodoDay(id, day));
    }

    private void DayClosed() { _dayFor = null; Show(force: true); }

    private void BeginTodoEdit(AgendaTodo todo)
    {
        CommitTodo();
        if (_editor is not null) CloseEditor(null);
        var box = AgendaFields.Box(Look, _panel.AgendaKeyboard, 12.5, ring: false);
        box.TextWrapping = TextWrapping.Wrap; box.Text = todo.Text;
        TextBlock.SetLineHeight(box, 18); TextBlock.SetLineStackingStrategy(box, LineStackingStrategy.BlockLineHeight);
        box.Margin = new Thickness(-2, 0, -2, 0);
        AutomationProperties.SetName(box, Loc.S("agendaeditor.to_do_2"));
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; CommitTodo(endTyping: true); } };
        box.LostKeyboardFocus += (_, _) => { if (!_rebuilding && ReferenceEquals(_todoEdit, box)) Dispatcher.BeginInvoke(() => { if (ReferenceEquals(_todoEdit, box) && !box.IsKeyboardFocusWithin) CommitTodo(); }); };
        _editingTodo = todo.Id; _todoEdit = box;
        Show(force: true);
        _panel.AgendaBeginTyping(box);
    }

    private void CommitTodo(bool endTyping = false)
    {
        if (_editingTodo is not { } id || _todoEdit is not { } box) return;
        bool typing = box.IsKeyboardFocusWithin;
        _editingTodo = null; _todoEdit = null;
        if (!_pressing) Detach(box);
        if (box.Text.Trim().Length > 0) Book.SetTodoText(id, box.Text.Trim());
        if (typing && endTyping) _panel.AgendaEndTyping();
        Show();
    }

    private FrameworkElement TodoBar()
    {
        if (_todoBar is null)
        {
            var plus = AgendaDraw.CentredIcon(AgendaDraw.Plus, 13, Look.Tertiary);
            plus.HorizontalAlignment = HorizontalAlignment.Center;
            var plusBox = new Grid { Width = 14, Height = 25, VerticalAlignment = VerticalAlignment.Top, Children = { plus } };
            var input = AgendaFields.Box(Look, _panel.AgendaKeyboard, 12, ring: false);
            var letters = (LetterBox)input;
            letters.Sample = "中";
            input.Margin = new Thickness(8, 0, 0, 0);
            input.Height = 25;
            input.TextWrapping = TextWrapping.Wrap;
            TextBlock.SetLineHeight(input, 18); TextBlock.SetLineStackingStrategy(input, LineStackingStrategy.BlockLineHeight);
            AutomationProperties.SetName(input, Loc.S("plannerpage_day.add_to_do"));
            var hint = AgendaFields.Hint(input, Loc.S("plannerpage_day.add_to_do"), Look.Tertiary);
            hint.Height = 25; hint.TextWrapping = TextWrapping.NoWrap;
            bool multi = false;
            void Fit()
            {
                bool more = input.LineCount > 1;
                if (more == multi) return;
                multi = more;
                letters.Sample = more ? null : "中";
                input.Height = more ? double.NaN : 25;
                input.MaxHeight = more ? 4 * 18 + 8 : double.PositiveInfinity;
                input.VerticalContentAlignment = more ? VerticalAlignment.Top : VerticalAlignment.Center;
                input.Padding = new Thickness(0, more ? 3.5 : 0, 0, more ? 3.5 : 0);
                input.VerticalScrollBarVisibility = more ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
            }
            input.TextChanged += (_, _) =>
            {
                hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                Dispatcher.BeginInvoke(Fit, System.Windows.Threading.DispatcherPriority.Loaded);
            };
            input.SizeChanged += (_, e) => { if (e.WidthChanged) Dispatcher.BeginInvoke(Fit, System.Windows.Threading.DispatcherPriority.Loaded); };
            input.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (input.Text.Trim().Length == 0) return;
                string text = input.Text;
                input.Text = "";
                Book.AddTodo(text, AddDay, Now);
            };
            _addChip = new AgendaDayChip(Look, () => Today, 20, null, 11.5) { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, 2.5, -2, 0) };
            _addChip.Picked += day => { _addDay = day; _addDayPicked = true; Show(); };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(plusBox);
            var field = new Grid { Children = { input, hint } };
            Grid.SetColumn(field, 1); grid.Children.Add(field);
            Grid.SetColumn(_addChip, 2); grid.Children.Add(_addChip);
            var bar = new Border { MinHeight = 28, CornerRadius = new CornerRadius(Look.Corner(8)), Background = UI.Brush(Look.Fill), Padding = new Thickness(RowInset - 1.5, 0, 6.5, 0), Child = grid,
                BorderThickness = new Thickness(1.5), BorderBrush = Brushes.Transparent, Cursor = Cursors.IBeam };
            input.GotKeyboardFocus += (_, _) => bar.BorderBrush = UI.Brush(Look.Accent);
            input.LostKeyboardFocus += (_, _) => bar.BorderBrush = Brushes.Transparent;
            _todoBar = bar; _todoInput = input;
        }
        _addChip!.Day = AddDay;
        return _todoBar;
    }

    private FrameworkElement NoteView()
    {
        if (_noteHost is null)
        {
            var editor = new NoteEditor(Look, 13);
            _panel.AgendaKeyboard(editor.Box);
            var hint = AgendaDraw.Words(Loc.S("plannerpage_day.write_something_or_paste_a_picture"), 13, NoteEditor.LineHeight, Look.Tertiary);
            hint.IsHitTestVisible = false; hint.VerticalAlignment = VerticalAlignment.Top;
            editor.Changed += () =>
            {
                hint.Visibility = editor.Empty ? Visibility.Visible : Visibility.Collapsed;
                _noteDirty = true;
                _noteSave.Stop(); _noteSave.Start();
            };
            editor.Opened += OpenPicture;
            var box = editor.Box;
            box.LostKeyboardFocus += (_, _) => { if (!_rebuilding) SaveNote(); };
            box.GotKeyboardFocus += (_, _) => { if (_layout == AgendaLayout.Narrow && !_noteTyping) { _noteTyping = true; ShowHeads(); } };
            box.LostKeyboardFocus += (_, _) => { if (_noteTyping && !_rebuilding) { _noteTyping = false; ShowHeads(); } };
            var words = new Grid { Children = { editor, hint }, Background = Brushes.Transparent, Cursor = Cursors.IBeam };
            _noteHost = new Grid { Margin = new Thickness(0, 2, 0, 0), Children = { words } };
            _noteEditor = editor; _noteHint = hint;
        }
        var note = _noteEditor!;
        var kept = Book.DayNote(_day);
        if (_noteDay != _day) { SaveNote(); Load(); }
        else if (!_noteDirty && !note.IsKeyboardFocusWithin && !AgendaNote.Same(kept, _noteLoaded)) Load();
        return _noteHost;

        void Load()
        {
            ClosePicture();
            var bytes = kept is { Pictures.Count: > 0 } ? Center.NotePictures(_day) : new Dictionary<string, byte[]>();
            note.Load(kept?.Text ?? "", kept?.Pictures ?? [], bytes);
            _noteHint!.Visibility = note.Empty ? Visibility.Visible : Visibility.Collapsed;
            _noteDay = _day; _noteLoaded = kept; _noteDirty = false;
        }
    }

    private void EndNote()
    {
        SaveNote();
        _panel.AgendaEndTyping();
        Keyboard.ClearFocus();
        if (_noteTyping) { _noteTyping = false; ShowHeads(); }
    }

    private void SaveNote()
    {
        _noteSave.Stop();
        if (!_noteDirty || _noteEditor is null || _noteDay is not { } day) return;
        _noteDirty = false;
        var content = _noteEditor.Read();
        Book.SetNoteContent(day, content.Text, content.Pictures, content.Bytes);
        _noteLoaded = Book.DayNote(day);
    }
}

internal sealed class PlannerTimeline : Panel
{
    public enum Kind { Line, Label, Now, Block }
    public sealed record Slot(Kind Kind, double Top, double Bottom, int Column = 0, int Columns = 1);
    private readonly Dictionary<UIElement, Slot> _slots = [];
    private UIElement? _now;
    private const double AxisWidth = 40, LabelWidth = 34, BlockLeft = 44, Gap = 3, NowLeft = 36;
    public const double MinBlock = 14;
    private const double NamedEvery = 20;
    private double _hour = AgendaCalendar.MaxHourHeight;

    public double Hour
    {
        get => _hour;
        set { if (value == _hour) return; _hour = value; InvalidateMeasure(); }
    }

    public double OffsetOf(double minute) => minute * _hour / 60;
    public double MinuteAt(double offset) => offset * 60 / _hour;

    private double Y(double minute) => AgendaCalendar.TimelineTop + minute * _hour / 60;

    public void Add(UIElement child, Slot slot)
    {
        _slots[child] = slot;
        if (slot.Kind == Kind.Now) _now = child;
        if (slot.Kind == Kind.Block) Children.Add(child);
        else Children.Insert(Children.Cast<UIElement>().TakeWhile(c => _slots[c].Kind != Kind.Block).Count(), child);
    }

    public void MoveNow(double minute)
    {
        if (_now is null) return;
        _slots[_now] = new(Kind.Now, minute, minute);
        InvalidateArrange();
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsFinite(available.Width) ? available.Width : 300;
        foreach (UIElement child in Children) child.Measure(Place(_slots[child], width).Size);
        return new Size(width, AgendaCalendar.TimelineTop * 2 + 24 * _hour);
    }

    protected override Size ArrangeOverride(Size final)
    {
        foreach (UIElement child in Children)
        {
            var slot = _slots[child];
            if (slot.Kind == Kind.Label) child.Opacity = _hour < NamedEvery && (int)(slot.Top / 60) % 2 == 1 ? 0 : 1;
            child.Arrange(Place(slot, final.Width));
        }
        return final;
    }

    private Rect Place(Slot slot, double width) => slot.Kind switch
    {
        Kind.Line => new Rect(AxisWidth, Y(slot.Top), Math.Max(0, width - AxisWidth), 1),
        Kind.Label => new Rect(0, Y(slot.Top) - 5, LabelWidth, 12),
        Kind.Now => new Rect(NowLeft, Y(slot.Top) - 3, Math.Max(0, width - NowLeft), 6),
        _ => Block(slot, width)
    };

    private Rect Block(Slot slot, double width)
    {
        double room = Math.Max(0, width - BlockLeft), each = (room - Gap * (slot.Columns - 1)) / Math.Max(1, slot.Columns);
        double left = BlockLeft + slot.Column * (each + Gap);
        double top = Y(slot.Top);
        return new Rect(left, top, Math.Max(0, each), Math.Max(MinBlock, Y(slot.Bottom) - 1 - top));
    }
}

internal sealed class PlannerOverlay : Decorator
{
    protected override Size MeasureOverride(Size available)
    {
        if (Child is null) return new Size();
        Child.Measure(new Size(available.Width, double.PositiveInfinity));
        return new Size(Child.DesiredSize.Width, 0);
    }

    protected override Size ArrangeOverride(Size final)
    {
        Child?.Arrange(new Rect(0, 0, final.Width, Child.DesiredSize.Height));
        return final;
    }
}

internal sealed class PlannerLeadTail : Panel
{
    protected override Size MeasureOverride(Size available)
    {
        if (Children.Count != 2) return new Size();
        UIElement lead = Children[0], tail = Children[1];
        tail.Measure(new Size(double.PositiveInfinity, available.Height));
        lead.Measure(new Size(Math.Max(0, available.Width - tail.DesiredSize.Width), available.Height));
        double width = lead.DesiredSize.Width + tail.DesiredSize.Width;
        return new Size(double.IsInfinity(available.Width) ? width : Math.Min(width, available.Width), Math.Max(lead.DesiredSize.Height, tail.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (Children.Count != 2) return final;
        UIElement lead = Children[0], tail = Children[1];
        double leadWidth = Math.Min(lead.DesiredSize.Width, Math.Max(0, final.Width - tail.DesiredSize.Width));
        lead.Arrange(new Rect(0, 0, leadWidth, final.Height));
        tail.Arrange(new Rect(leadWidth, 0, tail.DesiredSize.Width, final.Height));
        return final;
    }
}

internal sealed class PlannerBlockWords(FrameworkElement two, FrameworkElement one) : FrameworkElement
{
    private const double TwoLines = 30;
    private FrameworkElement? _shown;

    protected override int VisualChildrenCount => _shown is null ? 0 : 1;
    protected override Visual GetVisualChild(int index) => _shown ?? throw new ArgumentOutOfRangeException(nameof(index));

    protected override Size MeasureOverride(Size available)
    {
        var form = available.Height >= TwoLines ? two : one;
        if (!ReferenceEquals(form, _shown))
        {
            if (_shown is not null) { RemoveVisualChild(_shown); RemoveLogicalChild(_shown); }
            _shown = form;
            AddLogicalChild(form); AddVisualChild(form);
        }
        form.Measure(available);
        return form.DesiredSize;
    }

    protected override Size ArrangeOverride(Size final)
    {
        _shown?.Arrange(new Rect(final));
        return final;
    }
}
