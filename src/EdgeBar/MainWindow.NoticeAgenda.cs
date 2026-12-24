using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;
using EdgeBar.Core.Agenda;
using EdgeBar.Core.Notices;
using ShapePath = System.Windows.Shapes.Path;

namespace EdgeBar;

public partial class MainWindow
{
    private bool AgendaOffered => _app.Agenda is not null && PanelPages.Shown(Settings, PanelPage.Agenda);

    private const double CompactStripWidth = 300;

    private readonly Dictionary<string, (int Revision, bool Times, NoticeAgendaRead Read)> _agendaReads = new(StringComparer.Ordinal);
    private const int AgendaReadsKept = 512;
    private Dictionary<string, AgendaFromNotice>? _agendaAdded;
    private int _agendaAddedRevision = -1;
    private bool _agendaSubscribed, _agendaRenderQueued;
    private AgendaDayChip? _stripChip;

    private sealed record NoticeOffer(NoticeAgendaRead Open, IReadOnlyList<NoticeAgendaTime> NotAdded, AgendaFromNotice? Added, VerificationCodeHit? Code)
    {
        public bool Todo => Open.Kind == NoticeAgendaKind.Text && Added is not { Any: true };
    }

    private void SubscribeAgenda()
    {
        if (_agendaSubscribed || _app.Agenda is null) return;
        _agendaSubscribed = true;
        _app.Agenda.Changed += NoticeAgendaChanged;
    }

    private void UnsubscribeAgenda()
    {
        if (_agendaSubscribed) _app.Agenda.Changed -= NoticeAgendaChanged;
        _agendaSubscribed = false;
        _agendaReads.Clear(); _agendaAdded = null;
    }

    private void NoticeAgendaChanged()
    {
        if (!_expanded || CurrentPage != PanelPage.Notices || _agendaRenderQueued) return;
        _agendaRenderQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            _agendaRenderQueued = false;
            if (_expanded && CurrentPage == PanelPage.Notices && !UpdateNoticeRows()) RenderNotices();
        });
    }

    private NoticeAgendaRead AgendaRead(Notice notice)
    {
        bool times = AgendaCenter.Habits.AgendaFromNotices;
        if (_agendaReads.TryGetValue(notice.Id, out var kept) && kept.Revision == notice.Revision && kept.Times == times) return kept.Read;
        if (_agendaReads.Count >= AgendaReadsKept) _agendaReads.Clear();
        var read = NoticeAgenda.Read(notice, TimeZoneInfo.Local, times);
        _agendaReads[notice.Id] = (notice.Revision, times, read);
        return read;
    }

    private AgendaFromNotice AddedFrom(string noticeId)
    {
        var book = _app.Agenda.Book;
        if (_agendaAdded is null || _agendaAddedRevision != book.Revision)
        {
            var events = book.Events.Where(item => item.Source is not null).ToLookup(item => item.Source!.NoticeId);
            var todos = book.Todos.Where(item => item.Source is not null).ToLookup(item => item.Source!.NoticeId);
            _agendaAdded = events.Select(group => group.Key).Union(todos.Select(group => group.Key))
                .ToDictionary(id => id, id => new AgendaFromNotice(events[id].ToList(), todos[id].ToList()), StringComparer.Ordinal);
            _agendaAddedRevision = book.Revision;
        }
        return _agendaAdded.TryGetValue(noticeId, out var added) ? added : new AgendaFromNotice([], []);
    }

    private NoticeOffer OfferOf(Notice notice, DateTime now)
    {
        if (IsSession(notice)) return new(NoticeAgendaRead.None, [], null, null);
        var code = NoticeCodes.Code(notice, Settings.NoticeCodeCopy);
        if (!AgendaOffered || notice.AgendaDismissed || AgendaReminders.Owns(notice)) return new(NoticeAgendaRead.None, [], null, code);
        var read = AgendaRead(notice);
        if (read.Kind is NoticeAgendaKind.None or NoticeAgendaKind.Code) return new(NoticeAgendaRead.None, [], null, code);
        var open = NoticeAgenda.Open(read, now);
        var added = AddedFrom(notice.Id);
        return new(open, open.Kind == NoticeAgendaKind.Times ? NoticeAgenda.NotAdded(open.Times, added) : [], added, code);
    }

    private string AgendaKey(Notice notice)
    {
        var offer = OfferOf(notice, DateTime.Now);
        var (item, todo) = offer.Added is { } added ? NoticeAgenda.Latest(added) : (null, null);
        return string.Join('\u0002', offer.Code is not null, Settings.CodesHidden, offer.Open.Kind, offer.Todo,
            string.Join(',', offer.Open.Times.Select(time => time.Moment.Start.Ticks + (offer.Added is { } from && NoticeAgenda.Added(time.Moment, from) is not null ? "+" : ""))),
            offer.NotAdded.FirstOrDefault()?.Moment.Start.Ticks, item?.Id, item?.Title, item?.Start, item?.End, item?.AllDay, todo?.Id, todo?.Day);
    }

    private FrameworkElement? NoticeAgendaStrip(Notice notice)
    {
        var now = DateTime.Now;
        var offer = OfferOf(notice, now);
        if (offer.Code is { } code) return CodeStrip(code);
        if (offer.NotAdded is [var first, ..]) return TimesStrip(notice, offer, first, now);
        if (offer.Added is { Any: true } added) return AddedStrip(notice, offer, added, now);
        return null;
    }

    private FrameworkElement TimesStrip(Notice notice, NoticeOffer offer, NoticeAgendaTime time, DateTime now)
    {
        var (frame, texts, actions) = StripFrame(StripGlyph(CalendarIcon, 16, UI.Accent));
        string label = NoticeMoments.Label(time.Moment, now.Date);
        var (line, words) = StripTitle(label, offer.Open.Times.Count > 1 ? TimesMenuButton(notice, offer) : null);
        texts.Children.Add(line);
        var detail = StripDetail(time.DetailFor(AgendaCenter.Habits.AgendaEventMinutes));
        texts.Children.Add(detail);
        var add = StripButton(Loc.S("common.add_event"), Loc.S("mainwindow_noticeagenda.add_event", label), () => AddTime(notice, time));
        var edit = AgendaDraw.IconButton(Look, PencilIcon, Loc.S("mainwindow_noticeagenda.change_the_date_and_time"), () => OpenNoticeForm(notice, time));
        edit.Margin = new Thickness(0, 0, 6, 0); edit.VerticalAlignment = VerticalAlignment.Center;
        actions.Children.Add(edit);
        actions.Children.Add(add);
        actions.Children.Add(StripClose(notice));
        FitStrip(frame, compact => StackStrip(actions, compact));
        return frame;
    }

    private FrameworkElement AddedStrip(Notice notice, NoticeOffer offer, AgendaFromNotice added, DateTime now)
    {
        var check = StripGlyph(CheckIcon, 16, CallColor);
        var (frame, texts, actions) = StripFrame(check);
        var today = DateOnly.FromDateTime(now);
        var (item, todo) = NoticeAgenda.Latest(added);
        string title;
        string? second = null;
        AgendaDayChip? chip = null;
        DateOnly day;
        Action undo;
        if (item is not null)
        {
            title = Loc.S("mainwindow_noticeagenda.added_as_an_event");
            var moment = new NoticeMoment(item.Start, item.AllDay ? (item.End.Date > item.Start.Date ? item.End : null) : item.End, item.AllDay, false, 0, 0, "");
            second = NoticeMoments.Label(moment, now.Date);
            if (item.RemindAt > now) second += " · " + Loc.S("mainwindow_noticeagenda.reminder", AgendaReminders.Text(item.Remind, item.AllDay));
            second += " · " + item.Title;
            day = item.FirstDay;
            undo = () => _app.Agenda.Book.RemoveEvent(item.Id);
        }
        else
        {
            title = Loc.S("mainwindow_noticeagenda.added_as_a_to_do");
            string todoId = todo!.Id;
            chip = _stripChip = new AgendaDayChip(Look, () => DateOnly.FromDateTime(DateTime.Now), 20, Look.FillSelected, 11.5) { Day = todo.Day, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            chip.Picked += picked => _app.Agenda.Book.SetTodoDay(todoId, picked);
            day = todo.Day ?? today;
            undo = () => _app.Agenda.Book.RemoveTodo(todo.Id);
        }
        var (line, _) = StripTitle(title, offer.Open.Times.Count > 1 ? TimesMenuButton(notice, offer) : null);
        var withDay = chip is null ? null : new StackPanel { Orientation = Orientation.Horizontal, Children = { line, chip } };
        texts.Children.Add(withDay ?? line);
        TextBlock? detail = null;
        if (second is not null) texts.Children.Add(detail = StripDetail(second));
        string id = item?.Id ?? todo!.Id;
        var view = item is not null ? AgendaView.Events : AgendaView.Todos;
        Button[] links =
        [
            StripLink(Loc.S("mainwindow_noticeagenda.view"), Loc.S("mainwindow_noticeagenda.view_in_the_planner"), () => _app.Agenda.Reveal(day, view, id, this)),
            StripLink(Loc.S("mainwindow_noticeagenda.edit"), item is not null ? Loc.S("mainwindow_noticeagenda.change_the_event") : Loc.S("mainwindow_noticeagenda.change_the_to_do"), () => OpenNoticeForm(notice, item, todo)),
            StripLink(Loc.S("mainwindow_noticeagenda.undo"), item is not null ? Loc.S("mainwindow_noticeagenda.remove_the_added_event") : Loc.S("mainwindow_noticeagenda.remove_the_added_to_do"), undo)
        ];
        foreach (var link in links) actions.Children.Add(link);
        actions.Children.Add(StripClose(notice));
        FitStrip(frame, compact => StackStrip(actions, compact), withDay);
        return frame;
    }

    private FrameworkElement CodeStrip(VerificationCodeHit code)
    {
        var (frame, texts, actions) = StripFrame(StripGlyph(KeyIcon, 16, UI.Accent, keyHole: true));
        var line = StripLine(12.5, 18, UI.Primary, FontWeights.SemiBold);
        string named = Loc.S("mainwindow_noticeagenda.code");
        var label = new Run(named);
        line.Inlines.Add(label);
        bool masked = Settings.CodesHidden;
        string shown = " " + (masked ? new string('•', Math.Clamp(code.Code.Count(char.IsLetterOrDigit), 4, 8)) : code.CopyText);
        var hidden = new Run(shown) { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontWeight = masked ? FontWeights.Normal : FontWeights.SemiBold };
        line.Inlines.Add(hidden);
        if (masked) AutomationProperties.SetName(line, Loc.S("mainwindow_noticeagenda.verification_code_hidden"));
        texts.Children.Add(line);
        string full = Loc.S("mainwindow_noticeagenda.copy_code"), shortName = Loc.S("common.copy");
        bool compact = false;
        Button? copy = null;
        copy = StripButton(full, full, () => CopyCode(copy!, code.CopyText, compact ? shortName : full));
        actions.Children.Add(copy);
        FitStrip(frame, narrow =>
        {
            compact = narrow;
            hidden.Text = narrow ? (masked ? "" : code.CopyText) : shown;
            label.Text = narrow && !masked ? "" : named;
            SetStripButtonText(copy, narrow ? shortName : full, narrow);
        });
        return frame;
    }

    private Button TimesMenuButton(Notice notice, NoticeOffer offer)
    {
        int others = offer.Open.Times.Count - 1;
        string name = Loc.T($"另外 {others} 个时间", Loc.Count(others, "more time", "more times"));
        var face = new Border { CornerRadius = new CornerRadius(PanelTheme.Corner(4)), Padding = new Thickness(3, 0, 3, 0), Margin = new Thickness(1, 0, 0, 0), Height = 18, Background = Brushes.Transparent };
        face.Child = UI.Fixed($"+{others}", 12.5, 18, UI.Tertiary);
        var button = new Button { Content = face, Cursor = Cursors.Hand, ToolTip = name, FocusVisualStyle = (Style)Application.Current.FindResource("PanelKeyboardFocus"), Template = NoticeButtonTemplate };
        Feel(button, (over, down) => face.Background = down ? UI.Brush(PanelTheme.Hex("pressed")) : over ? UI.Brush(PanelTheme.Hex("hover")) : Brushes.Transparent);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) =>
        {
            var menu = NewMenu();
            var today = DateTime.Today;
            var added = AddedFrom(notice.Id);
            foreach (var time in offer.Open.Times)
            {
                var item = NoticeAgenda.Added(time.Moment, added);
                menu.Items.Add(Item(NoticeMoments.Label(time.Moment, today), () => { if (item is null) AddTime(notice, time); else _app.Agenda.Book.RemoveEvent(item.Id); }, check: item is not null));
            }
            OpenMenu(menu, button);
        };
        return button;
    }

    private void AddTime(Notice notice, NoticeAgendaTime time)
    {
        var moment = time.Moment;
        var habits = AgendaCenter.Habits;
        var end = moment.End ?? (moment.AllDay ? (DateTime?)null : AgendaCalendar.NewEventEnd(moment.Start, habits.AgendaEventMinutes));
        var text = NoticeAgenda.EventText(notice, time);
        if (text.Confirm) { OpenNoticeForm(notice, time, select: true); return; }
        _app.Agenda.Book.AddEvent(text.Title, moment.Start, end, moment.AllDay, DateTime.Now, text.Body, AgendaSource.From(notice), remind: habits.AgendaRemind(moment.AllDay));
    }

    private Button[] NoticeAddButtons(Notice notice)
    {
        if (NoticeTodoOffer(notice) is not { } text) return [];
        return
        [
            RoundGlyphButton(CalendarAddIcon, Loc.S("common.add_event"), () => OpenNoticeForm(notice)),
            RoundGlyphButton(ListAddIcon, Loc.S("mainwindow_noticeagenda.add_to_to_dos"), () => AddNoticeTodo(notice, text))
        ];
    }

    private string? NoticeTodoOffer(Notice notice)
        => !NoticeFormOpen(notice) && OfferOf(notice, DateTime.Now).Todo && NoticeAgenda.TodoText(notice) is { Length: > 0 } text ? text : null;

    private void AddNoticeTodo(Notice notice, string text)
        => _app.Agenda.Book.AddTodo(text, DateOnly.FromDateTime(DateTime.Today), DateTime.Now, source: AgendaSource.From(notice));

    private Button RoundGlyphButton(string icon, string name, Action click)
    {
        var button = PillButton("", name, click);
        var face = (Border)button.Content;
        var glyph = StripGlyph(icon, 15, UI.Primary);
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        face.Child = glyph; face.Padding = new Thickness(0); button.Width = 32; button.ToolTip = name;
        return button;
    }

    private (string Mark, string Color, string? Then)? NoticeAgendaMark(Notice notice, DateTime now)
    {
        var offer = OfferOf(notice, now);
        if (offer.Code is not null) return (Loc.S("mainwindow_noticeagenda.code"), UI.Accent, null);
        if (offer.NotAdded is [var first, ..]) return (NoticeMoments.Brief(first.Moment, now.Date), UI.Accent, null);
        if (offer.Added is not { Any: true } added) return null;
        var (item, _) = NoticeAgenda.Latest(added);
        if (item is null) return (Loc.S("mainwindow_noticeagenda.to_do_added"), CallColor, null);
        var moment = new NoticeMoment(item.Start, null, item.AllDay, false, 0, 0, "");
        return (Loc.S("mainwindow_noticeagenda.event_added"), CallColor, NoticeMoments.Brief(moment, now.Date));
    }

    private void AddNoticeAgendaMark(TextBlock line, Notice notice, DateTimeOffset now)
    {
        if (NoticeAgendaMark(notice, now.ToLocalTime().DateTime) is not var (mark, color, then)) return;
        line.Inlines.Add(new Run(mark + " · ") { Foreground = UI.Brush(color) });
        if (then is not null) line.Inlines.Add(new Run(then + " · "));
    }

    private string NoticeAgendaRowKey(Notice notice, DateTimeOffset now)
        => NoticeAgendaMark(notice, now.ToLocalTime().DateTime) is var (mark, _, then) ? mark + "\u0002" + then : "";

    private static (Border Frame, StackPanel Texts, StackPanel Actions) StripFrame(FrameworkElement icon)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        icon.VerticalAlignment = VerticalAlignment.Center; icon.Margin = new Thickness(0, 0, 10, 0);
        grid.Children.Add(icon);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(texts, 1); grid.Children.Add(texts);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        Grid.SetColumn(actions, 2); grid.Children.Add(actions);
        var frame = new Border { Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(10, 7, 6, 7), CornerRadius = new CornerRadius(PanelTheme.Corner(8)), Background = UI.Brush(UI.Fill), Child = grid };
        return (frame, texts, actions);
    }

    private static (FrameworkElement Line, TextBlock Words) StripTitle(string text, Button? more)
    {
        var label = AgendaDraw.Label(text, 12.5, UI.Primary, FontWeights.SemiBold);
        IslandNotice.Directed(label.Text);
        label.Height = 20; label.VerticalAlignment = VerticalAlignment.Center;
        label.FitHeight(label, 20);
        var words = label.Text;
        if (more is null) return (label, words);
        var line = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.Children.Add(label);
        Grid.SetColumn(more, 1); line.Children.Add(more);
        return (line, words);
    }

    private static TextBlock StripDetail(string text)
    {
        var detail = StripLine(11.5, 16, UI.Secondary, FontWeights.Normal);
        detail.Text = text;
        return detail;
    }

    private static TextBlock StripLine(double size, double height, string color, FontWeight weight) => IslandNotice.Directed(new BrowserLabel
    {
        FontFamily = UI.PanelFont, FontSize = size, LineHeight = height, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Height = height, FontWeight = weight,
        Foreground = UI.Brush(color), TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    });

    private static void StackStrip(StackPanel actions, bool narrow)
    {
        Grid.SetRow(actions, narrow ? 1 : 0);
        Grid.SetColumn(actions, narrow ? 0 : 2);
        Grid.SetColumnSpan(actions, narrow ? 3 : 1);
        actions.HorizontalAlignment = narrow ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        actions.Margin = new Thickness(narrow ? 0 : 10, narrow ? 6 : 0, 0, 0);
    }

    private static void FitStrip(Border frame, Action<bool> fit, Panel? words = null)
    {
        bool? shown = null;
        frame.SizeChanged += (_, e) =>
        {
            bool compact = e.NewSize.Width < CompactStripWidth || words is not null && !WordsFit(frame, words, e.NewSize.Width);
            if (shown == compact) return;
            shown = compact; fit(compact);
        };
    }

    private static bool WordsFit(Border frame, Panel words, double width)
    {
        if (frame.Child is not Grid { Children: [FrameworkElement icon, _, FrameworkElement actions] }) return true;
        double need = 0;
        foreach (UIElement part in words.Children) need += part.DesiredSize.Width;
        double buttons = actions.DesiredSize.Width - actions.Margin.Left - actions.Margin.Right + 10;
        double room = width - frame.Padding.Left - frame.Padding.Right - frame.BorderThickness.Left - frame.BorderThickness.Right - icon.DesiredSize.Width - buttons;
        return need <= room + .5;
    }

    private static Button StripButton(string text, string name, Action click)
    {
        var face = new Border { CornerRadius = new CornerRadius(PanelTheme.Corner(12)), Background = UI.Brush(UI.FillSelected), Padding = new Thickness(12, 0, 12, 0), Height = 24 };
        face.Child = UI.InkCentered(text, 12, 24, UI.Primary, FontWeights.SemiBold);
        var button = new Button { Content = face, Cursor = Cursors.Hand, FocusVisualStyle = (Style)Application.Current.FindResource("PanelPillKeyboardFocus"), Template = NoticeButtonTemplate };
        Feel(button, (over, down) => face.Background = UI.Brush(down ? Stacked("pressed", "fillSelected") : over ? Stacked("hover", "fillSelected") : UI.FillSelected));
        button.Click += (_, _) => click();
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static void SetStripButtonText(Button button, string text, bool compact)
    {
        var face = (Border)button.Content;
        face.Padding = new Thickness(compact ? 10 : 12, 0, compact ? 10 : 12, 0);
        if (face.Child is TextBlock block) block.Text = text;
    }

    private Button StripClose(Notice notice)
    {
        var close = AgendaDraw.IconButton(Look, CloseIcon, Loc.S("common.close"), () => _app.Notices.Hub.DismissAgenda(notice.Id));
        close.Margin = new Thickness(4, 0, 0, 0); close.VerticalAlignment = VerticalAlignment.Center;
        return close;
    }

    private static Button StripLink(string text, string name, Action click)
    {
        var label = AgendaDraw.Label(text, 11.5, UI.Secondary);
        var face = new Border { CornerRadius = new CornerRadius(PanelTheme.Corner(6)), Padding = new Thickness(6, 0, 6, 0), Height = 20, Background = Brushes.Transparent, Child = label };
        label.FitHeight(face, 20);
        var button = new Button { Content = face, Cursor = Cursors.Hand, Margin = new Thickness(4, 0, 0, 0), FocusVisualStyle = (Style)Application.Current.FindResource("PanelKeyboardFocus"), Template = NoticeButtonTemplate };
        Feel(button, (over, down) => face.Background = down ? UI.Brush(PanelTheme.Hex("pressed")) : over ? UI.Brush(PanelTheme.Hex("hover")) : Brushes.Transparent);
        button.Click += (_, _) => click();
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static string Stacked(string top, string bottom)
    {
        var (a, b) = (PanelTheme.Current[top], PanelTheme.Current[bottom]);
        double ta = a.A / 255d, ba = b.A / 255d, alpha = ta + ba * (1 - ta);
        if (alpha <= 0) return "#00000000";
        byte Mix(byte t, byte u) => (byte)Math.Round((t * ta + u * ba * (1 - ta)) / alpha);
        return $"#{(byte)Math.Round(alpha * 255):X2}{Mix(a.R, b.R):X2}{Mix(a.G, b.G):X2}{Mix(a.B, b.B):X2}";
    }

    private const string CalendarIcon = "M 8,2 V 6 M 16,2 V 6 M 5,4 H 19 A 2,2 0 0 1 21,6 V 20 A 2,2 0 0 1 19,22 H 5 A 2,2 0 0 1 3,20 V 6 A 2,2 0 0 1 5,4 Z M 3,10 H 21";
    private const string CalendarAddIcon = "M 8,2 V 6 M 16,2 V 6 M 21,13 V 6 A 2,2 0 0 0 19,4 H 5 A 2,2 0 0 0 3,6 V 20 A 2,2 0 0 0 5,22 H 13 M 3,10 H 21 M 16,19 H 22 M 19,16 V 22";
    private const string ListAddIcon = "M 11,12 H 3 M 16,6 H 3 M 16,18 H 3 M 18,9 V 15 M 21,12 H 15";
    private const string CheckIcon = "M 20,6 L 9,17 L 4,12";
    private const string CloseIcon = "M 18,6 L 6,18 M 6,6 L 18,18";
    private const string PencilIcon = "M17 3a2.85 2.83 0 1 1 4 4L7.5 20.5 2 22l1.5-5.5zM15 5l4 4";
    private const string KeyIcon = "M 2.586,17.414 A 2,2 0 0 0 2,18.828 V 21 A 1,1 0 0 0 3,22 H 6 A 1,1 0 0 0 7,21 V 20 A 1,1 0 0 1 8,19 H 9 A 1,1 0 0 0 10,18 V 17 A 1,1 0 0 1 11,16 H 11.172 A 2,2 0 0 0 12.586,15.414 L 13.4,14.6 A 6.5,6.5 0 1 0 9.4,10.6 Z";

    private static readonly Dictionary<string, Geometry> s_stripGeometries = new(StringComparer.Ordinal);
    private static readonly Geometry s_keyHoleGeometry = FreezeKeyHole();
    private static Geometry FreezeKeyHole() { var g = new EllipseGeometry(new Point(16.5, 7.5), .6, .6); g.Freeze(); return g; }

    private static Geometry CachedStripGeometry(string data)
    {
        if (s_stripGeometries.TryGetValue(data, out var cached)) return cached;
        var g = Geometry.Parse(data);
        g.Freeze();
        s_stripGeometries[data] = g;
        return g;
    }

    private static FrameworkElement StripGlyph(string data, double size, string color, bool keyHole = false)
    {
        var brush = UI.Brush(color);
        var box = new Grid { Width = 24, Height = 24, LayoutTransform = new ScaleTransform(size / 24, size / 24) };
        box.Children.Add(new ShapePath
        {
            Data = CachedStripGeometry(data), Stroke = brush, StrokeThickness = 1.65, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.None
        });
        if (keyHole) box.Children.Add(new ShapePath { Data = s_keyHoleGeometry, Fill = brush, Stroke = brush, StrokeThickness = 1.65, Stretch = Stretch.None });
        return box;
    }
}
