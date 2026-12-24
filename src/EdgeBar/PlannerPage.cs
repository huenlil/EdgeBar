using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Core.Agenda;

namespace EdgeBar;

internal sealed partial class PlannerPage : Grid
{
    private readonly MainWindow _panel;
    private PanelLook Look => _panel.Look;
    private AgendaCenter Center => _panel.AgendaData;
    private AgendaBook Book => Center.Book;
    public Func<DateTime> Clock { get; set; } = () => DateTime.Now;
    private DateTime Now => AgendaTime.Minute(Clock());
    private DateOnly Today => DateOnly.FromDateTime(Clock());

    private DateOnly _day, _month;
    private AgendaView _view;
    private bool _blocks;
    private bool _started;
    private AgendaLayout _layout;
    private string _frameKey = "", _shownKey = "", _lookKey = "";
    private double _width, _height, _cell = AgendaCalendar.CellHeight;
    private (int Revision, DateOnly Month, DateOnly Day, DateOnly Today, AgendaWeekStart First, double Cell)? _calendarDrawn;
    private sealed record CalendarCell(Action<bool> Select, Action<double> Resize);
    private readonly Dictionary<DateOnly, CalendarCell> _calendarCells = [];
    private readonly List<Action<double>> _workWeekCells = [];
    private (AgendaWeekStart First, string Language, int LookGen)? _weekdaysDrawn;
    private (string BaseKey, string BlockState)? _blocksFast;

    private Grid _monthHead = null!, _monthGrid = null!, _dayHead = null!, _week = null!;
    private Grid? _weekdays;
    private Border _status = null!, _body = null!, _footer = null!;

    private string? _marked;
    private DateOnly _markedDay;
    private readonly DispatcherTimer _markTimer;
    private static readonly TimeSpan MarkTime = TimeSpan.FromSeconds(8);

    public PlannerPage(MainWindow panel)
    {
        _panel = panel;
        ClipToBounds = false;
        _markTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = MarkTime };
        _markTimer.Tick += (_, _) => { _markTimer.Stop(); _marked = null; Show(); };
        _noteSave = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = NoteDelay };
        _noteSave.Tick += (_, _) => { _noteSave.Stop(); SaveNote(); };
    }

    public void Render(double panelWidth, double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0) return;
        var settings = _panel.PanelSettings;
        if (!_started)
        {
            _started = true;
            _day = Today; _month = new DateOnly(_day.Year, _day.Month, 1);
            _view = settings.AgendaView; _blocks = settings.AgendaBlocks;
        }
        _width = width; _height = height;
        _layout = AgendaCalendar.LayoutFor(panelWidth, height);
        double cell = _layout == AgendaLayout.Wide ? AgendaCalendar.CellHeightFor(height) : AgendaCalendar.CellHeight;
        bool cellChanged = cell != _cell;
        _cell = cell;
        string look = string.Join('|', Look.Generation, Loc.Language, SystemParameters.HighContrast);
        if (look != _lookKey) { _lookKey = look; Restyle(); }
        string frame = string.Join('|', _layout, look);
        bool rebuilt = frame != _frameKey;
        if (rebuilt) { _frameKey = frame; BuildFrame(); _shownKey = ""; }
        else if (cellChanged && _layout == AgendaLayout.Wide && _shownKey.Length > 0) ShowCalendar();
        if (_layout == AgendaLayout.Wide && ColumnDefinitions.Count == 3)
        {
            var (month, divider) = AgendaCalendar.WideColumns(panelWidth);
            if (ColumnDefinitions[0].Width.Value != month) ColumnDefinitions[0].Width = new GridLength(month);
            if (ColumnDefinitions[1].Width.Value != divider) ColumnDefinitions[1].Width = new GridLength(divider);
        }
        Show(force: rebuilt);
    }

    private string ShownBaseKey()
    {
        var habits = AgendaCenter.Habits;
        return string.Join('|', Book.Revision, _day, _month, _view, _blocks, Today, Center.ReadState, Center.SaveFailed, _marked,
            _editorFor, _editingTodo, _addDayPicked, _addDay, _noteTyping, habits.AgendaWeekStart, habits.AgendaDoneTodos);
    }

    private string ShownKey(string baseKey, DateTime now)
    {
        bool timed = _view == AgendaView.Events && _day == Today;
        return baseKey + "|" + (timed ? now.Ticks / TimeSpan.TicksPerMinute : 0);
    }

    public void Show(bool force = false)
    {
        if (!_started || _body is null) return;
        if (_marked is not null && _markedDay != _day) { _marked = null; _markTimer.Stop(); }
        var now = Now;
        string baseKey = ShownBaseKey();
        string key = ShownKey(baseKey, now);
        if (!force && key == _shownKey) return;
        if (!force && _pressing && (Mouse.LeftButton == MouseButtonState.Pressed || Mouse.Captured is not null)) { _showAfterPress = true; return; }
        if (!force && _view == AgendaView.Events && _blocks && _day == Today && _blocksFast is { } fast && fast.BaseKey == baseKey
            && _blockScroll?.Content is PlannerTimeline timeline && BlocksState(Book.Segments(_day), now) == fast.BlockState)
        {
            timeline.MoveNow(now.TimeOfDay.TotalMinutes);
            _shownKey = key;
            return;
        }
        _shownKey = key;
        if (_view != AgendaView.Note) SaveNote();
        ShowHeads();
        ShowStatus();
        ShowBody(baseKey, now);
        ShowFooter();
    }

    private void BuildFrame()
    {
        _calendarDrawn = null;
        _calendarCells.Clear();
        _workWeekCells.Clear();
        _weekdaysDrawn = null;
        _blocksFast = null;
        Children.Clear(); RowDefinitions.Clear(); ColumnDefinitions.Clear();
        _monthHead = new Grid { Height = 24 };
        _dayHead = new Grid { Height = 24 };
        _monthGrid = new Grid();
        _weekdays = null;
        _week = new Grid { Height = AgendaCalendar.WeekHeight, Margin = new Thickness(0, 6, 0, 0) };
        _status = new Border { Visibility = Visibility.Collapsed };
        _body = new Border { ClipToBounds = true };
        _footer = new Border { Margin = new Thickness(0, 6, 0, 0) };
        _eventScroll = null; _todoScroll = null; _blockScroll = null;
        DetachTyping();
        switch (_layout)
        {
            case AgendaLayout.Wide:
            {
                ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AgendaCalendar.MonthWidth) });
                ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AgendaCalendar.Divider) });
                ColumnDefinitions.Add(new ColumnDefinition());
                var month = new Grid();
                month.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
                month.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });
                month.RowDefinitions.Add(new RowDefinition());
                month.Children.Add(_monthHead);
                var weekdays = _weekdays = new Grid { Height = 18, Margin = new Thickness(0, 4, 0, 0) }; Grid.SetRow(weekdays, 1); month.Children.Add(weekdays);
                _monthGrid.Margin = new Thickness(0, AgendaCalendar.MonthGap, 0, 0);
                Grid.SetRow(_monthGrid, 2); month.Children.Add(_monthGrid);
                Children.Add(month);
                var line = new Border { Width = 1, Background = UI.Brush(Look.Hairline), HorizontalAlignment = HorizontalAlignment.Center };
                Grid.SetColumn(line, 1); Children.Add(line);
                var day = DayStack(_dayHead, null, 8);
                Grid.SetColumn(day, 2); Children.Add(day);
                break;
            }
            case AgendaLayout.Narrow:
                Children.Add(DayStack(_monthHead, _week, 6));
                break;
            default:
                Children.Add(DayStack(_dayHead, null, 8));
                break;
        }
    }

    private Grid DayStack(FrameworkElement head, FrameworkElement? week, double gap)
    {
        var grid = new Grid();
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            grid.RowDefinitions.Add(new RowDefinition { Height = height });
        grid.Children.Add(head);
        if (week is not null) { Grid.SetRow(week, 1); grid.Children.Add(week); }
        _status.Margin = new Thickness(0, gap, 0, 0);
        Grid.SetRow(_status, 2); grid.Children.Add(_status);
        _body.Margin = new Thickness(0, gap, 0, 0);
        Grid.SetRow(_body, 3); grid.Children.Add(_body);
        Grid.SetRow(_footer, 4); grid.Children.Add(_footer);
        return grid;
    }

    private static bool IsWeekend(DayOfWeek day) => day is DayOfWeek.Saturday or DayOfWeek.Sunday;
    private string WeekendColor(double opacity = 1)
    {
        string color = Look.Hex("danger");
        return opacity >= 1 || Look.HighContrast ? color : AgendaDraw.Tint(color, opacity);
    }

    private void FillWeekdays(Grid row, AgendaWeekStart first)
    {
        row.Children.Clear(); row.ColumnDefinitions.Clear();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AgendaCalendar.WorkWeekWidth) });
        var days = AgendaCalendar.Weekdays(first);
        for (int i = 0; i < 7; i++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var name = AgendaDraw.Words(Weekday(days[i]), 11, 18, IsWeekend(days[i]) ? WeekendColor(.8) : Look.Tertiary);
            name.TextAlignment = TextAlignment.Center;
            Grid.SetColumn(name, i + 1); row.Children.Add(name);
        }
    }

    private static string Weekday(DayOfWeek day) => Loc.IsEnglish ? AgendaText.Weekday(day) : "日一二三四五六"[(int)day].ToString();

    private void ShowHeads()
    {
        var today = Today;
        switch (_layout)
        {
            case AgendaLayout.Wide:
                Head(_monthHead, Title(AgendaText.Month(_month.Year, _month.Month)), null, _month != new DateOnly(today.Year, today.Month, 1), Loc.S("common.previous_month"), Loc.S("common.next_month"), -1, false);
                Head(_dayHead, DayTitle(), Switches(), false, null, null, 0, false);
                ShowCalendar();
                break;
            case AgendaLayout.Narrow when _noteTyping:
                var label = AgendaDraw.Label(Loc.S("common.done"), 11.5, Look.Primary, FontWeights.SemiBold);
                var done = AgendaDraw.Face(Look, label, Loc.S("common.done"), EndNote, 20, 6, new Thickness(8, 0, 8, 0), Look.Fill);
                AgendaDraw.Fit(done, label, 20);
                Head(_monthHead, DayTitle(), done, false, null, null, 0, false);
                _week.Visibility = Visibility.Collapsed;
                break;
            case AgendaLayout.Narrow:
                _week.Visibility = Visibility.Visible;
                var first = AgendaCenter.Habits.AgendaWeekStart;
                Head(_monthHead, MonthWeekTitle(first), null, AgendaCalendar.WeekStart(_day, first) != AgendaCalendar.WeekStart(today, first), Loc.S("plannerpage.previous_week"), Loc.S("plannerpage.next_week"), -7, true);
                ShowCalendar();
                break;
            default:
                Head(_dayHead, DayTitle(), null, _day != today, Loc.S("plannerpage.previous_day"), Loc.S("plannerpage.next_day"), -1, true, days: true);
                break;
        }
    }

    private InkCentredText Title(string text) => AgendaDraw.Label(text, 15, Look.Primary, FontWeights.SemiBold);

    private FrameworkElement MonthWeekTitle(AgendaWeekStart first)
    {
        var title = Title(AgendaText.Month(_day.Year, _day.Month));
        var rowStart = AgendaCalendar.WeekStart(_day, first);
        bool currentWeek = Today >= rowStart && Today <= rowStart.AddDays(6);
        title.Text.Inlines.Add(new System.Windows.Documents.Run(" "));
        title.Text.Inlines.Add(new System.Windows.Documents.Run(AgendaText.RowWorkWeek(rowStart))
        {
            FontSize = 11.5,
            FontWeight = currentWeek ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = UI.Brush(currentWeek ? Look.Accent : Look.Tertiary)
        });
        return title;
    }

    private FrameworkElement DayTitle()
    {
        var title = Title(AgendaText.DayTitle(_day, Today));
        title.Text.Inlines.Add(new System.Windows.Documents.Run(" "));
        title.Text.Inlines.Add(new System.Windows.Documents.Run(AgendaText.WorkWeekDay(_day)) { FontSize = 11.5, FontWeight = FontWeights.Normal, Foreground = UI.Brush(Look.Tertiary) });
        if (AgendaText.Relative(_day, Today) is { } relative)
        {
            title.Text.Inlines.Add(new System.Windows.Documents.Run(" "));
            title.Text.Inlines.Add(new System.Windows.Documents.Run(relative) { FontSize = 11.5, FontWeight = FontWeights.Normal, Foreground = UI.Brush(Look.Tertiary) });
        }
        return title;
    }

    private void Head(Grid head, FrameworkElement title, FrameworkElement? right, bool away, string? back, string? forward, int step, bool switches, bool days = false)
    {
        head.Children.Clear(); head.ColumnDefinitions.Clear();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 40 });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (title is TextBlock text) text.TextTrimming = TextTrimming.CharacterEllipsis;
        else if (title is InkCentredText inked) inked.Text.TextTrimming = TextTrimming.CharacterEllipsis;
        head.Children.Add(title);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (away)
        {
            var label = AgendaDraw.Label(Loc.S("common.today"), 11.5, Look.Secondary);
            var today = AgendaDraw.Face(Look, label, Loc.S("plannerpage.go_to_today"), GoToday, 20, 6, new Thickness(8, 0, 8, 0), Look.Fill);
            AgendaDraw.Fit(today, label, 20);
            today.Margin = new Thickness(0, 0, 4, 0);
            tools.Children.Add(today);
        }
        if (step != 0)
        {
            bool weeks = step == -7;
            var previous = AgendaDraw.IconButton(Look, AgendaDraw.Left, back!, () => Step(-1, weeks, days));
            previous.ToolTip = null;
            tools.Children.Add(previous);
            var next = AgendaDraw.IconButton(Look, AgendaDraw.Right, forward!, () => Step(1, weeks, days));
            next.ToolTip = null;
            next.Margin = new Thickness(2, 0, 0, 0);
            tools.Children.Add(next);
        }
        if (switches) { var group = Switches(); group.Margin = new Thickness(8, 0, 0, 0); tools.Children.Add(group); }
        if (right is not null) tools.Children.Add(right);
        Grid.SetColumn(tools, 1);
        head.Children.Add(tools);
    }

    private FrameworkElement Switches()
    {
        var counts = Book.Counts(_day, Today);
        var views = new[] { (AgendaView.Events, Loc.S("common.events")), (AgendaView.Todos, Loc.S("common.to_dos")), (AgendaView.Note, Loc.S("common.note")) };
        var names = views.Select(view => view.Item2).ToArray();
        var segments = new List<Button>();
        foreach (var (view, name) in views)
        {
            bool on = view == _view;
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            var words = AgendaDraw.Label(name, 12, on ? Look.Primary : Look.Secondary);
            label.Children.Add(words);
            int count = view switch { AgendaView.Events => counts.Events, AgendaView.Todos => counts.OpenTodos, _ => 0 };
            string spoken = name;
            CompactWords? figure = null;
            Ellipse? dot = null;
            if (count > 0)
            {
                figure = new CompactWords(count.ToString(CultureInfo.InvariantCulture), 12, on ? Look.Secondary : Look.Tertiary) { ExactMiddle = true, Margin = new Thickness(5, 0, 0, 0) };
                label.Children.Add(figure);
                spoken += " " + count.ToString(CultureInfo.InvariantCulture);
            }
            else if (view == AgendaView.Note && counts.Note)
            {
                dot = new Ellipse { Width = 4, Height = 4, Fill = UI.Brush(on ? Look.Secondary : Look.Tertiary), Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = false };
                label.Children.Add(dot);
                spoken += Loc.S("plannerpage.written");
            }
            var chosen = view;
            var button = AgendaDraw.Segment(Look, label, spoken, on, () => SetView(chosen), bright =>
            {
                words.Text.Foreground = UI.Brush(bright ? Look.Primary : Look.Secondary);
                figure?.Recolor(bright ? Look.Secondary : Look.Tertiary);
                if (dot is not null) dot.Fill = UI.Brush(bright ? Look.Secondary : Look.Tertiary);
            }, SwitchHeight, new Thickness(10, 0, 10, 0));
            AgendaDraw.Fit(button, words, SwitchHeight, names);
            segments.Add(button);
        }
        int chosenAt = Array.FindIndex(views, view => view.Item1 == _view);
        int? from = _switchDrawn is { } drawn && drawn != _view ? Array.FindIndex(views, view => view.Item1 == drawn) : null;
        _switchDrawn = _view;
        return AgendaDraw.Segments(Look, segments, chosenAt, from, Soft.For(_panel.PanelSettings));
    }
    private const double SwitchHeight = 20;
    private AgendaView? _switchDrawn;

    private void Step(int direction, bool weeks, bool days)
    {
        if (days) { Choose(_day.AddDays(direction)); return; }
        if (weeks) { Choose(_day.AddDays(7 * direction)); return; }
        _month = _month.AddMonths(direction);
        Show();
    }

    private void GoToday() => Choose(Today);

    private void Choose(DateOnly day)
    {
        if (day == _day && _month.Month == day.Month && _month.Year == day.Year) return;
        SaveNote();
        CommitTodo();
        DropEditor();
        _day = day;
        _month = new DateOnly(day.Year, day.Month, 1);
        _addDayPicked = false;
        _eventOffset = _todoOffset = 0; _blockMinute = null;
        Show();
    }

    private void SetView(AgendaView view)
    {
        if (view == _view) return;
        SaveNote();
        CommitTodo();
        DropEditor();
        _view = view;
        _eventOffset = _todoOffset = 0; _blockMinute = null;
        var settings = _panel.PanelSettings;
        if (settings.AgendaView != view) { settings.AgendaView = view; _panel.AgendaSettingsEdited(); }
        Show();
    }

    private void SetBlocks(bool blocks)
    {
        if (blocks == _blocks) return;
        _blocks = blocks;
        _blockMinute = null;
        var settings = _panel.PanelSettings;
        if (settings.AgendaBlocks != blocks) { settings.AgendaBlocks = blocks; _panel.AgendaSettingsEdited(); }
        Show();
    }

    public void Reveal(AgendaReveal reveal)
    {
        if (!_started) { _started = true; _blocks = _panel.PanelSettings.AgendaBlocks; }
        SaveNote(); CommitTodo(); DropEditor();
        _day = reveal.Day; _month = new DateOnly(reveal.Day.Year, reveal.Day.Month, 1);
        _addDayPicked = false;
        _view = reveal.View;
        var settings = _panel.PanelSettings;
        if (settings.AgendaView != reveal.View) { settings.AgendaView = reveal.View; _panel.AgendaSettingsEdited(); }
        _eventOffset = _todoOffset = 0; _blockMinute = null;
        _marked = reveal.ItemId; _markedDay = reveal.Day;
        _markTimer.Stop();
        if (_marked is not null) _markTimer.Start();
        _revealPending = _marked is not null;
        Show(force: true);
    }
    private bool _revealPending;

    private void RevealMarked(FrameworkElement row)
    {
        if (!_revealPending) return;
        _revealPending = false;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (row.IsLoaded) row.BringIntoView(); });
    }

    private void ShowCalendar()
    {
        var first = AgendaCenter.Habits.AgendaWeekStart;
        var today = Today;
        var key = (Book.Revision, Month: _month, Day: _day, Today: today, First: first, Cell: _cell);
        if (_calendarDrawn == key) return;
        if (_calendarDrawn is { } prev && prev.Revision == key.Revision && prev.Month == key.Month && prev.Today == key.Today && prev.First == key.First
            && _calendarCells.Count > 0
            && (_layout == AgendaLayout.Wide || AgendaCalendar.WeekStart(prev.Day, first) == AgendaCalendar.WeekStart(_day, first)))
        {
            if (_layout == AgendaLayout.Wide && prev.Cell != key.Cell)
            {
                foreach (var row in _monthGrid.RowDefinitions) row.Height = new GridLength(_cell);
                foreach (var cell in _calendarCells.Values) cell.Resize(_cell);
                foreach (var ww in _workWeekCells) ww(_cell);
            }
            if (prev.Day != _day)
            {
                if (_calendarCells.TryGetValue(prev.Day, out var oldCell)) oldCell.Select(false);
                if (_calendarCells.TryGetValue(_day, out var newCell)) newCell.Select(true);
            }
            _calendarDrawn = key;
            return;
        }
        if (_layout == AgendaLayout.Wide) ShowMonth(first);
        else ShowWeek(first);
        _calendarDrawn = key;
    }

    private void ShowMonth(AgendaWeekStart weekStart)
    {
        _calendarCells.Clear();
        _workWeekCells.Clear();
        _monthGrid.Children.Clear(); _monthGrid.RowDefinitions.Clear(); _monthGrid.ColumnDefinitions.Clear();
        _monthGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AgendaCalendar.WorkWeekWidth) });
        for (int i = 0; i < 7; i++) _monthGrid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 6; i++) _monthGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_cell) });
        if (_weekdays is not null)
        {
            var weekKey = (weekStart, Loc.Language, Look.Generation);
            if (_weekdaysDrawn != weekKey) { FillWeekdays(_weekdays, weekStart); _weekdaysDrawn = weekKey; }
        }
        var first = AgendaCalendar.FirstShown(_month.Year, _month.Month, weekStart);
        for (int r = 0; r < 6; r++)
        {
            var rowStart = first.AddDays(r * 7);
            bool currentWeek = Today >= rowStart && Today <= rowStart.AddDays(6);
            var label = AgendaDraw.Words(AgendaText.RowWorkWeek(rowStart), 10, 17, currentWeek ? Look.Accent : Look.Tertiary, currentWeek ? FontWeights.SemiBold : null);
            label.TextAlignment = TextAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Top;
            label.IsHitTestVisible = false;
            var slot = new Grid { Children = { label }, IsHitTestVisible = false };
            void Resize(double rowHeight)
            {
                slot.Height = rowHeight;
                label.Margin = new Thickness(0, 6 + Math.Floor((rowHeight - AgendaCalendar.CellHeight) / 2), 2, 0);
            }
            Resize(_cell);
            _workWeekCells.Add(Resize);
            Grid.SetRow(slot, r); Grid.SetColumn(slot, 0);
            _monthGrid.Children.Add(slot);
        }
        var marks = Book.Marks(first, 42);
        for (int i = 0; i < 42; i++)
        {
            var cell = DayCell(marks[i], marks[i].Day.Month == _month.Month, _cell, week: false);
            Grid.SetRow(cell, i / 7); Grid.SetColumn(cell, (i % 7) + 1);
            _monthGrid.Children.Add(cell);
        }
    }

    private void ShowWeek(AgendaWeekStart weekStart)
    {
        _calendarCells.Clear();
        _workWeekCells.Clear();
        _week.Children.Clear(); _week.ColumnDefinitions.Clear();
        var start = AgendaCalendar.WeekStart(_day, weekStart);
        var marks = Book.Marks(start, 7);
        for (int i = 0; i < 7; i++)
        {
            _week.ColumnDefinitions.Add(new ColumnDefinition());
            var cell = DayCell(marks[i], true, AgendaCalendar.WeekHeight, week: true);
            Grid.SetColumn(cell, i);
            _week.Children.Add(cell);
        }
    }

    private FrameworkElement DayCell(AgendaDayMark mark, bool inMonth, double height, bool week)
    {
        var day = mark.Day;
        bool chosen = day == _day, today = day == Today, weekend = IsWeekend(day.DayOfWeek);
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        if (week)
        {
            var name = AgendaDraw.Words(Weekday(day.DayOfWeek), 10.5, 14, weekend ? WeekendColor(.8) : Look.Tertiary);
            name.TextAlignment = TextAlignment.Center;
            stack.Children.Add(name);
            stack.Margin = new Thickness(0, 3 - DayInset.Top, 0, 0);
        }
        string color = today ? Look.Accent : weekend ? (inMonth ? WeekendColor() : Look.HighContrast ? Look.Tertiary : WeekendColor(.45)) : inMonth ? Look.Primary : Look.Tertiary;
        var figure = AgendaDraw.Words(day.Day.ToString(CultureInfo.InvariantCulture), 12.5, 17, color, today ? FontWeights.Bold : null);
        figure.TextAlignment = TextAlignment.Center;
        stack.Children.Add(figure);
        var marks = new StackPanel { Orientation = Orientation.Horizontal, Height = 5, Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        void Add(FrameworkElement shape) { if (marks.Children.Count > 0) shape.Margin = new Thickness(3, 0, 0, 0); marks.Children.Add(shape); }
        if (mark.DayEvents) Add(new Ellipse { Width = 5, Height = 5, Fill = UI.Brush(Look.Accent) });
        if (mark.OpenTodos) Add(new Ellipse { Width = 5, Height = 5, Stroke = UI.Brush(AgendaDraw.Tint(Look.Primary, .8)), StrokeThickness = 1.2 });
        if (mark.Note) Add(new Border { Width = 6, Height = 1.5, CornerRadius = new CornerRadius(1), Background = UI.Brush(AgendaDraw.Tint(Look.Primary, .7)), VerticalAlignment = VerticalAlignment.Center });
        stack.Children.Add(marks);
        var cell = new Grid();
        cell.Children.Add(stack);
        string name2 = AgendaText.DayTitle(day, Today) + (today ? Loc.S("plannerpage.today") : "");
        bool selected = chosen, isOver = false, isDown = false;
        var face = new Border { CornerRadius = new CornerRadius(Look.Corner(8)), Padding = new Thickness(0), Child = cell, Background = selected ? UI.Brush(Look.FillSelected) : Brushes.Transparent };
        void Paint() => face.Background = isDown ? UI.Brush(Look.Hex("pressed")) : selected ? UI.Brush(Look.FillSelected) : isOver ? UI.Brush(Look.Hex("hover")) : Brushes.Transparent;
        var button = AgendaDraw.Bare(face, name2, () => Choose(day), (over, down) => { isOver = over; isDown = down; Paint(); });
        button.IsEnabledChanged += (_, _) => button.Opacity = button.IsEnabled ? 1 : .4;
        button.Margin = DayInset;
        if (week) button.MaxWidth = MaxDayFill;
        var slot = new Grid { Children = { button } };
        void Resize(double rowHeight)
        {
            slot.Height = rowHeight;
            face.Height = cell.Height = rowHeight - DayInset.Top - DayInset.Bottom;
            if (!week) stack.Margin = new Thickness(0, 6 - DayInset.Top + Math.Floor((rowHeight - AgendaCalendar.CellHeight) / 2), 0, 0);
        }
        Resize(height);
        _calendarCells[day] = new CalendarCell(on => { selected = on; Paint(); }, Resize);
        if (mark.InSpan)
            slot.Children.Add(new Border
            {
                Height = 2, VerticalAlignment = VerticalAlignment.Bottom, Background = UI.Brush(Look.Accent), IsHitTestVisible = false,
                Margin = new Thickness(mark.SpanStart ? 9 : 0, 0, mark.SpanEnd ? 9 : 0, 0), CornerRadius = new CornerRadius(mark.SpanStart ? 1 : 0, mark.SpanEnd ? 1 : 0, mark.SpanEnd ? 1 : 0, mark.SpanStart ? 1 : 0)
            });
        return slot;
    }
    private static readonly Thickness DayInset = new(3, 1, 3, 1);
    private const double MaxDayFill = 64;

    private void ShowStatus()
    {
        string? said = Center.ReadState switch
        {
            AgendaReadState.Unavailable => Loc.S("plannerpage.the_planner_file_cannot_be_read"),
            AgendaReadState.Denied => Loc.S("plannerpage.no_permission_to_read_the_planner"),
            _ => Center.SaveFailed ? Loc.S("plannerpage.the_planner_could_not_be_saved") : null
        };
        if (said is null) { _status.Visibility = Visibility.Collapsed; _status.Child = null; return; }
        var line = AgendaDraw.Words(said, 11.5, 16, Look.Hex("danger"));
        line.ToolTip = Center.FolderPath;
        _status.Child = line;
        _status.Visibility = Visibility.Visible;
    }
}
