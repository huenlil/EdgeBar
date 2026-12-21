using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using EdgeBar.Core;
using EdgeBar.Core.Agenda;

namespace EdgeBar;

internal sealed class AgendaEditor : Grid
{
    public enum Kind { Event, Todo }

    private readonly PanelLook _look;
    private readonly string? _heading;
    private readonly string _submitEvent, _submitTodo;
    private readonly Border _switchHolder;
    private readonly Button _submit, _delete;
    private readonly AgendaChoicePopup _deleteChoices;
    private readonly ScrollViewer _scroll;
    private readonly Grid _eventPart, _todoPart;
    private readonly TextBox _title, _body, _todoText;
    private readonly AgendaDayChip _todoDay;
    private bool? _switchDrawn;
    public AgendaDateField StartDay { get; }
    public AgendaTimeField StartTime { get; }
    public AgendaDateField EndDay { get; }
    public AgendaTimeField EndTime { get; }
    public ToggleButton AllDay { get; }
    public AgendaRepeatField Repeat { get; }
    public AgendaRemindField Remind { get; }
    public Kind Showing { get; private set; }
    public event Action? Submitted, Cancelled, Converting;
    public event Action<AgendaDeleteScope>? Deleted;
    public bool Series { get; set; }
    public bool SeriesHasEarlier { get; set; }

    public AgendaEditor(PanelLook look, Action<TextBox> keyboard, Func<DateOnly> today, Kind kind, string? heading, string submitEvent, string submitTodo,
        bool delete = false, bool convert = false, Func<FrameworkElement>? source = null)
    {
        _look = look; _heading = heading; _submitEvent = submitEvent; _submitTodo = submitTodo;
        Background = look.Translucent ? Brushes.Transparent : UI.Brush(look.Hex("surface"));
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());

        var head = new Grid { Height = 28 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 40 });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _switchHolder = new Border { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        if (heading is not null)
        {
            var words = AgendaDraw.Label(heading, 13, look.Primary, FontWeights.SemiBold);
            words.HorizontalAlignment = HorizontalAlignment.Left;
            head.Children.Add(words);
        }
        else head.Children.Add(_switchHolder);
        _deleteChoices = new AgendaChoicePopup(look);
        _delete = AgendaDraw.Pill(look, Loc.S("common.delete"), Delete, danger: true);
        var cancel = AgendaDraw.Pill(look, Loc.S("common.cancel"), () => Cancelled?.Invoke());
        _submit = AgendaDraw.Pill(look, submitEvent, Submit, main: true);
        _delete.Margin = new Thickness(0, 0, 6, 0); cancel.Margin = new Thickness(0, 0, 6, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        if (delete) buttons.Children.Add(_delete);
        buttons.Children.Add(cancel); buttons.Children.Add(_submit);
        Grid.SetColumn(buttons, 1); head.Children.Add(buttons);
        Children.Add(head);

        _title = Field(look, keyboard, 14, 20, FontWeights.SemiBold, Loc.S("agendaeditor.title"), out var titleField, sample: "中");
        _title.MaxLines = 2;
        _title.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };
        StartDay = AgendaFields.Date(look, Loc.S("agendaeditor.start_date"));
        StartTime = AgendaFields.Time(look, keyboard, Loc.S("agendaeditor.start_time"));
        EndDay = AgendaFields.Date(look, Loc.S("agendaeditor.end_date"));
        EndTime = AgendaFields.Time(look, keyboard, Loc.S("agendaeditor.end_time"), endOfDay: true);
        StartDay.Today = today; EndDay.Today = today;
        var dash = new Rectangle { Width = 6, Height = 1.25, Fill = UI.Brush(look.Tertiary), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        StartDay.Margin = new Thickness(0, 0, 6, 6); StartTime.Margin = new Thickness(0, 0, 6, 6);
        EndDay.Margin = new Thickness(0, 0, 6, 6); EndTime.Margin = new Thickness(0, 0, 0, 6);
        var times = new WrapPanel { Margin = new Thickness(0, 8, 0, 0), Children =
        {
            new StackPanel { Orientation = Orientation.Horizontal, Children = { StartDay, StartTime, new Border { Height = 28, Margin = new Thickness(0, 0, 0, 6), Child = dash } } },
            new StackPanel { Orientation = Orientation.Horizontal, Children = { EndDay, EndTime } }
        } };
        AllDay = AgendaFields.Check(look, false, Loc.S("common.all_day"));
        AllDay.VerticalAlignment = VerticalAlignment.Center;
        var allDayLabel = AgendaDraw.Label(Loc.S("common.all_day"), 11.5, look.Secondary);
        allDayLabel.Margin = new Thickness(6, 0, 0, 0);
        var allDayRow = new StackPanel { Orientation = Orientation.Horizontal, Height = 24, Background = Brushes.Transparent, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left, Children = { AllDay, allDayLabel } };
        allDayRow.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is DependencyObject node && AgendaDraw.Within(node, AllDay)) return; AllDay.IsChecked = AllDay.IsChecked != true; e.Handled = true; };
        Repeat = new AgendaRepeatField(look) { VerticalAlignment = VerticalAlignment.Center };
        Remind = new AgendaRemindField(look, keyboard) { VerticalAlignment = VerticalAlignment.Center };
        var habits = new AgendaWrapRow { Margin = new Thickness(0, 6, 0, 0), Children = { Repeat, Remind } };
        _body = Field(look, keyboard, 12.5, 19, FontWeights.Normal, Loc.S("agendaeditor.body"), out var bodyField);
        _body.AcceptsReturn = true;
        _body.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        bodyField.Margin = new Thickness(0, 8, 0, 0); bodyField.MinHeight = 60;
        _eventPart = Part([titleField, times, allDayRow, habits, Source(source), bodyField]);

        _todoDay = new AgendaDayChip(look, today, 28, look.Fill, 12.5, full: true) { HorizontalAlignment = HorizontalAlignment.Left };
        var todoTools = new StackPanel { Orientation = Orientation.Horizontal, Children = { _todoDay } };
        if (convert)
        {
            var icon = AgendaDraw.CentredIcon(AgendaDraw.CalendarClock, 13, look.Secondary);
            var words = AgendaDraw.Label(Loc.S("agendaeditor.make_it_an_event"), 12.5, look.Primary);
            words.Margin = new Thickness(6, 0, 0, 0);
            var toEvent = AgendaDraw.Face(look, new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, words } }, Loc.S("agendaeditor.make_it_an_event"),
                () => Converting?.Invoke(), 28, 8, new Thickness(10, 0, 10, 0), look.Fill);
            AgendaDraw.Fit(toEvent, words, 28);
            toEvent.Margin = new Thickness(6, 0, 0, 0);
            todoTools.Children.Add(toEvent);
        }
        _todoText = Field(look, keyboard, 13, 20, FontWeights.Normal, Loc.S("agendaeditor.to_do_2"), out var todoField);
        _todoText.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _todoText.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };
        todoField.Margin = new Thickness(0, 8, 0, 0); todoField.MinHeight = 60;
        _todoPart = Part([todoTools, Source(source), todoField]);

        var parts = new Grid { Children = { _eventPart, _todoPart } };
        _scroll = new ScrollViewer
        {
            Content = parts, Margin = new Thickness(0, 8, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, PanningMode = PanningMode.VerticalOnly, Background = Brushes.Transparent
        };
        _scroll.SizeChanged += (_, _) => parts.MinHeight = _scroll.ViewportHeight > 0 ? _scroll.ViewportHeight : _scroll.ActualHeight;
        MainWindow.PassWheel(_scroll);
        Grid.SetRow(_scroll, 1); Children.Add(_scroll);

        _title.TextChanged += (_, _) => Check(); _todoText.TextChanged += (_, _) => Check();
        StartTime.Changed += Check; EndTime.Changed += Check; EndDay.Changed += Check; Remind.Changed += Check;
        Remind.Entered += Submit;
        StartDay.Changed += () => { Repeat.First = StartDay.Date; Check(); };
        AllDay.Checked += (_, _) => AllDayChanged(); AllDay.Unchecked += (_, _) => AllDayChanged();
        StartTime.Box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };
        EndTime.Box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };

        Loaded += (_, _) => _shownAt = Environment.TickCount64;
        PreviewMouseDown += (_, e) => { if (Environment.TickCount64 - _shownAt < GetDoubleClickTime()) e.Handled = true; };
        Show(kind);
    }
    private long _shownAt;
    [System.Runtime.InteropServices.DllImport("user32")] private static extern uint GetDoubleClickTime();

    private static TextBox Field(PanelLook look, Action<TextBox> keyboard, double size, double line, FontWeight weight, string hint, out Grid field, string? sample = null)
    {
        var box = AgendaFields.Box(look, keyboard, size);
        ((LetterBox)box).Sample = sample;
        box.Background = UI.Brush(look.Fill);
        box.FontWeight = weight;
        box.TextWrapping = TextWrapping.Wrap;
        box.VerticalContentAlignment = VerticalAlignment.Top;
        box.Padding = new Thickness(7.5, 4.5, 7.5, 4.5);
        TextBlock.SetLineHeight(box, line); TextBlock.SetLineStackingStrategy(box, LineStackingStrategy.BlockLineHeight);
        AutomationProperties.SetName(box, hint);
        var shown = AgendaFields.Hint(box, hint, look.Tertiary);
        shown.TextWrapping = TextWrapping.NoWrap;
        box.TextChanged += (_, _) => shown.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        field = new Grid { Children = { box, shown } };
        return box;
    }

    private static Grid Part(FrameworkElement?[] rows)
    {
        var part = new Grid();
        var shown = rows.Where(row => row is not null).ToList();
        for (int i = 0; i < shown.Count; i++)
        {
            part.RowDefinitions.Add(new RowDefinition { Height = i == shown.Count - 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Grid.SetRow(shown[i]!, i);
            part.Children.Add(shown[i]!);
        }
        return part;
    }

    private static FrameworkElement? Source(Func<FrameworkElement>? source)
    {
        if (source is null) return null;
        var line = source();
        line.Margin = new Thickness(0, 8, 0, 0);
        line.HorizontalAlignment = HorizontalAlignment.Left;
        return line;
    }

    public void FillEvent(string title, string? body, DateTime start, DateTime end, bool allDay, AgendaRepeat repeat, int? remind)
    {
        _title.Text = title;
        _body.Text = body ?? "";
        StartDay.Date = DateOnly.FromDateTime(start);
        Repeat.First = StartDay.Date;
        Repeat.Repeat = repeat;
        StartTime.Set(start.TimeOfDay);
        if (allDay)
        {
            EndDay.Date = DateOnly.FromDateTime(end);
            var timedEnd = AgendaCalendar.NewEventEnd(start, AgendaCenter.Habits.AgendaEventMinutes);
            EndTime.Set(timedEnd.Date > start.Date ? TimeSpan.FromHours(24) : timedEnd.TimeOfDay);
        }
        else if (end.TimeOfDay == TimeSpan.Zero && end > start)
        {
            EndDay.Date = DateOnly.FromDateTime(end.AddDays(-1));
            EndTime.Set(TimeSpan.FromHours(24));
        }
        else
        {
            EndDay.Date = DateOnly.FromDateTime(end);
            EndTime.Set(end.TimeOfDay);
        }
        AllDay.IsChecked = allDay;
        AllDayChanged();
        Remind.Remind = remind;
        Check();
    }

    public void FillTodo(string text, DateOnly? day)
    {
        _todoText.Text = text;
        _todoDay.Day = day;
        Check();
    }

    public (string Title, string? Body, DateTime Start, DateTime End, bool AllDay, AgendaRepeat Repeat, int? Remind)? Event
    {
        get
        {
            string title = _title.Text.Trim();
            if (title.Length == 0 || !Remind.Valid) return null;
            string? body = _body.Text.Trim() is { Length: > 0 } text ? text : null;
            bool allDay = AllDay.IsChecked == true;
            if (allDay)
            {
                if (EndDay.Date < StartDay.Date) return null;
                return (title, body, AgendaTime.Midnight(StartDay.Date), AgendaTime.Midnight(EndDay.Date), true, Repeat.Repeat, Remind.Remind);
            }
            if (StartTime.Value is not { } from || EndTime.Value is not { } to || from >= TimeSpan.FromHours(24)) return null;
            var start = AgendaTime.Midnight(StartDay.Date) + from;
            var end = AgendaTime.Midnight(EndDay.Date) + to;
            return end > start ? (title, body, start, end, false, Repeat.Repeat, Remind.Remind) : null;
        }
    }

    public (string Text, DateOnly? Day)? Todo => _todoText.Text.Trim() is { Length: > 0 } text ? (text, _todoDay.Day) : null;

    public string TodoText => _todoText.Text;

    public void FocusText(Action<Control> begin, bool select)
    {
        var box = Showing == Kind.Event ? _title : _todoText;
        begin(box);
        box.Dispatcher.BeginInvoke(() => { if (select) box.SelectAll(); else box.CaretIndex = box.Text.Length; }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void Show(Kind kind)
    {
        Showing = kind;
        _eventPart.Visibility = kind == Kind.Event ? Visibility.Visible : Visibility.Collapsed;
        _todoPart.Visibility = kind == Kind.Todo ? Visibility.Visible : Visibility.Collapsed;
        if (_submit.Content is Border { Child: InkCentredText label }) { label.Text.Text = kind == Kind.Event ? _submitEvent : _submitTodo; label.InvalidateMeasure(); }
        AutomationProperties.SetName(_submit, kind == Kind.Event ? _submitEvent : _submitTodo);
        if (_heading is null) _switchHolder.Child = Switch(kind);
        Check();
    }

    private Border Switch(Kind kind)
    {
        string[] names = [Loc.S("common.event"), Loc.S("agendaeditor.to_do")];
        var segments = new List<Button>();
        for (int i = 0; i < names.Length; i++)
        {
            var each = i == 0 ? Kind.Event : Kind.Todo;
            bool on = each == kind;
            var words = AgendaDraw.Label(names[i], 12, on ? _look.Primary : _look.Secondary);
            var button = AgendaDraw.Segment(_look, words, names[i], on, () => Show(each), bright => words.Text.Foreground = UI.Brush(bright ? _look.Primary : _look.Secondary),
                SwitchHeight, new Thickness(10, 0, 10, 0));
            AgendaDraw.Fit(button, words, SwitchHeight, names);
            if (on) AutomationProperties.SetItemStatus(button, Loc.S("common.selected"));
            segments.Add(button);
        }
        bool todo = kind == Kind.Todo;
        int? from = _switchDrawn is { } drawn && drawn != todo ? (drawn ? 1 : 0) : null;
        _switchDrawn = todo;
        return AgendaDraw.Segments(_look, segments, todo ? 1 : 0, from, Soft.At(this));
    }
    private const double SwitchHeight = 20;

    public bool PopupOpen => StartDay.Popup.IsOpen || EndDay.Popup.IsOpen || Repeat.Popup.IsOpen || Remind.PopupOpen || _deleteChoices.IsOpen || _todoDay.Popup.IsOpen;
    public void ClosePopups() { StartDay.Popup.Close(); EndDay.Popup.Close(); Repeat.Popup.Close(); Remind.ClosePopups(); _deleteChoices.Close(); _todoDay.Popup.Close(); }

    private void Delete()
    {
        if (!Series || Showing == Kind.Todo) { Deleted?.Invoke(AgendaDeleteScope.All); return; }
        var choices = new List<AgendaChoicePopup.Choice> { new(Loc.S("agendaeditor.this_one_only"), () => Deleted?.Invoke(AgendaDeleteScope.This)) };
        if (SeriesHasEarlier) choices.Add(new(Loc.S("agendaeditor.this_one_and_later_ones"), () => Deleted?.Invoke(AgendaDeleteScope.Later)));
        choices.Add(new(Loc.S("agendaeditor.all_of_them"), () => Deleted?.Invoke(AgendaDeleteScope.All)));
        _deleteChoices.Show(_delete, choices);
    }

    private void AllDayChanged()
    {
        bool allDay = AllDay.IsChecked == true;
        StartTime.IsEnabledField = !allDay; EndTime.IsEnabledField = !allDay;
        Remind.AllDay = allDay;
        Check();
    }

    private bool Ready => Showing == Kind.Event ? Event is not null : Todo is not null;
    private void Check() => _submit.IsEnabled = Ready;
    private void Submit() { if (Ready) Submitted?.Invoke(); }

    public void Grow(Func<Rect> from, bool animate) => Sweep(from, true, animate, null);

    public void Shrink(Func<Rect> to, bool animate, Action done) => Sweep(to, false, animate, done);

    public event Action? Swept;

    private void Sweep(Func<Rect> place, bool open, bool animate, Action? done)
    {
        if (!animate) { Clip = null; Swept?.Invoke(); done?.Invoke(); return; }
        if (ActualWidth > 0 && ActualHeight > 0) { Start(); return; }
        void Sized(object sender, SizeChangedEventArgs e) { SizeChanged -= Sized; Start(); }
        SizeChanged += Sized;

        void Start()
        {
            var rect = place();
            if (rect.IsEmpty || rect.Width <= 0) { Clip = null; Swept?.Invoke(); done?.Invoke(); return; }
            var whole = new Rect(0, 0, ActualWidth, ActualHeight);
            double radius = _look.Corner(8);
            var clip = new RectangleGeometry(open ? rect : whole, radius, radius);
            Clip = clip;
            IsHitTestVisible = open;
            Swept?.Invoke();
            var motion = new RectAnimation(open ? rect : whole, open ? whole : rect, TimeSpan.FromMilliseconds(Motion))
            {
                EasingFunction = new CubicEase { EasingMode = open ? EasingMode.EaseOut : EasingMode.EaseInOut }
            };
            motion.Completed += (_, _) =>
            {
                if (open) { Clip = null; IsHitTestVisible = true; Swept?.Invoke(); }
                done?.Invoke();
            };
            clip.BeginAnimation(RectangleGeometry.RectProperty, motion);
        }
    }
    private const int Motion = 260;
}

internal sealed class AgendaDayChip : ContentControl
{
    private readonly PanelLook _look;
    private readonly Func<DateOnly> _today;
    private readonly InkCentredText _label;
    private readonly bool _full;
    private DateOnly? _day;
    public AgendaDatePopup Popup { get; }
    public event Action<DateOnly?>? Picked;

    public AgendaDayChip(PanelLook look, Func<DateOnly> today, double height, string? rest, double size = 12, bool full = false)
    {
        _look = look; _today = today; _full = full;
        var icon = AgendaDraw.CentredIcon(AgendaDraw.Calendar, size, look.Secondary);
        _label = AgendaDraw.Label("", size, full ? look.Primary : look.Secondary);
        _label.Margin = new Thickness(5, 0, 0, 0);
        var chevron = AgendaDraw.CentredIcon(AgendaDraw.Chevron, size - 1, look.Tertiary);
        chevron.Margin = new Thickness(3, 0, 0, 0);
        Popup = new AgendaDatePopup(look);
        var button = AgendaDraw.Face(look, new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, _label, chevron } }, Loc.S("agendaeditor.date"),
            () => Popup.ShowTodoDay(this, _day, _today(), day => { Day = day; Picked?.Invoke(day); }), height, 6, new Thickness(height >= 26 ? 10 : 6, 0, height >= 26 ? 8 : 5, 0), rest);
        AgendaDraw.Fit(button, _label, height);
        Content = button;
        Show();
    }

    public DateOnly? Day { get => _day; set { _day = value; Show(); } }

    private void Show()
    {
        _label.Text.Text = _full ? AgendaText.TodoDayFull(_day, _today()) : AgendaText.TodoDay(_day, _today());
        _label.InvalidateMeasure(); _label.InvalidateArrange();
        AutomationProperties.SetName((Button)Content, Loc.S("agendaeditor.date_2") + _label.Text.Text);
    }
}
