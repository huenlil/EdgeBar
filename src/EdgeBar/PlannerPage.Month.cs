using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Core.Agenda;

namespace EdgeBar;

internal sealed partial class PlannerPage
{
    private sealed class MonthSheet : Grid
    {
        public DateOnly Month, Chosen, FirstShown;
        public MonthKey Key;
        public int BuiltWeeks;
        public IReadOnlyList<AgendaDayMark> Marks = [];
        public readonly Dictionary<DateOnly, CalendarCell> Cells = [];
        public readonly List<Action<double>> WorkWeekCells = [];
        public MonthSheet() => TextSurface.SetFadesOnGround(this, true);
        public void Place(double x)
        {
            BeginAnimation(OpacityProperty, null); Opacity = 1;
            if (RenderTransform is TranslateTransform { IsFrozen: false } || x != RenderTransform.Value.OffsetX)
                RenderTransform = x == 0 ? Transform.Identity : new TranslateTransform(x, 0);
        }
        public void Move(double x, double toX, double opacity, double toOpacity, int milliseconds, int wait, Action done)
        {
            var shift = new TranslateTransform(x, 0);
            Opacity = opacity; RenderTransform = shift;
            var begin = TimeSpan.FromMilliseconds(wait);
            var fade = Soft.Fade(opacity, toOpacity, milliseconds, Soft.Follow); fade.BeginTime = begin;
            fade.Completed += (_, _) => done();
            BeginAnimation(OpacityProperty, fade);
            var move = new DoubleAnimation(x, toX, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Soft.Follow, BeginTime = begin };
            shift.BeginAnimation(TranslateTransform.XProperty, move);
        }
        public bool Shown
        {
            get => IsHitTestVisible;
            set { if (value == IsHitTestVisible) return; IsHitTestVisible = value; UIElementAutomationPeer.FromElement(this)?.InvalidatePeer(); }
        }
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        private sealed class Peer(MonthSheet sheet) : FrameworkElementAutomationPeer(sheet)
        {
            protected override List<AutomationPeer>? GetChildrenCore() => sheet.Shown ? base.GetChildrenCore() : null;
            protected override bool IsControlElementCore() => false;
            protected override bool IsContentElementCore() => false;
        }
    }
    private readonly record struct MonthKey(int Revision, DateOnly Today, AgendaWeekStart First, double Cell, int LookGen);

    private readonly WheelSteps _monthWheel = new();
    private bool _monthTurning, _monthHovered, _buildingAhead;
    private int _monthWay = 1;
    private const int Weeks = 6;
    private const int MonthLeave = 110, MonthWait = 90, MonthArrive = 200;
    private const double QuickOpacity = .45, MonthTravel = 16;

    private MonthKey CurrentMonthKey => new(Book.Revision, Today, AgendaCenter.Habits.AgendaWeekStart, _cell, Look.Generation);
    private double MonthStep
    {
        get
        {
            double scale = PresentationSource.FromVisual(this) is not null ? VisualTreeHelper.GetDpi(this).DpiScaleX : 1;
            return scale > 0 ? Math.Round(_monthPlace.ActualWidth * scale) / scale : _monthPlace.ActualWidth;
        }
    }

    private static DateOnly? ShiftMonth(DateOnly month, int delta)
    {
        int total = (month.Year - 1) * 12 + (month.Month - 1) + delta;
        if (total < 0 || total >= 9999 * 12) return null;
        return new DateOnly(total / 12 + 1, total % 12 + 1, 1);
    }

    private void MonthWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (_monthWheel.Feed(e.Delta, DateTimeOffset.UtcNow) is var steps and not 0) Step(-steps, weeks: false, days: false);
    }

    private void ToMonth(DateOnly month)
    {
        bool alone = _layout == AgendaLayout.Wide && !_pressing && _shownKey == ShownKey(ShownBaseKey(), Now);
        _month = month;
        if (!alone) { Show(); return; }
        _shownKey = ShownKey(ShownBaseKey(), Now);
        ShowMonthHead();
        ShowCalendar();
    }

    private void ShowMonth(AgendaWeekStart weekStart, int direction)
    {
        if (_weekdays is not null)
        {
            var weekKey = (weekStart, Loc.Language, Look.Generation);
            if (_weekdaysDrawn != weekKey) { FillWeekdays(_weekdays, weekStart); _weekdaysDrawn = weekKey; }
        }
        var key = CurrentMonthKey;
        double width = MonthStep;
        PageToolTips.CloseWithin(_monthGrid);
        if (direction == 0 || !IsVisible || width < 1 || !Soft.For(_panel.PanelSettings))
        {
            RestMonths(ahead: false);
            Begin(_monthGrid, _month, key); Finish(_monthGrid);
            _calendarCells = _monthGrid.Cells;
            _workWeekCells = _monthGrid.WorkWeekCells;
            BuildAhead();
            return;
        }
        var old = _monthGrid;
        bool quick = _monthTurning;
        var month = _monthPlace.Children.Cast<MonthSheet>().FirstOrDefault(sheet => sheet != old && sheet.Month == _month && sheet.Key == key) ?? Begin(new MonthSheet(), _month, key);
        if (month.Parent is null) _monthPlace.Children.Add(month);
        Finish(month);
        if (month.Chosen != _day)
        {
            if (month.Cells.TryGetValue(month.Chosen, out var before)) before.Select(false);
            if (month.Cells.TryGetValue(_day, out var now)) now.Select(true);
            month.Chosen = _day;
        }
        old.Shown = false; month.Shown = true;
        _monthGrid = month; _calendarCells = month.Cells; _workWeekCells = month.WorkWeekCells; _monthWay = direction; _monthTurning = true;
        if (quick) PlaceBeside();
        double from = direction * (quick ? MonthTravel / 2 : MonthTravel), faint = quick ? QuickOpacity : 0;
        month.Place(from); month.Opacity = faint;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!ReferenceEquals(_monthGrid, month) || !_monthTurning) return;
            if (!quick) old.Move(0, -direction * MonthTravel, 1, 0, MonthLeave, 0, () => { if (ReferenceEquals(_monthGrid, month) && _monthTurning) PlaceBeside(); });
            month.Move(from, 0, faint, 1, MonthArrive, quick ? 0 : MonthWait, () => { if (ReferenceEquals(_monthGrid, month) && _monthTurning) { RestMonths(ahead: true); BuildAhead(); } });
            BuildAhead();
        });
    }

    private MonthSheet Begin(MonthSheet sheet, DateOnly month, MonthKey key)
    {
        sheet.Children.Clear(); sheet.RowDefinitions.Clear(); sheet.ColumnDefinitions.Clear();
        sheet.Cells.Clear(); sheet.WorkWeekCells.Clear(); sheet.BuiltWeeks = 0;
        sheet.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AgendaCalendar.WorkWeekWidth) });
        for (int i = 0; i < 7; i++) sheet.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < Weeks; i++) sheet.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_cell) });
        sheet.Month = month; sheet.Key = key; sheet.Chosen = _day;
        sheet.FirstShown = AgendaCalendar.FirstShown(month.Year, month.Month, key.First);
        sheet.Marks = Book.Marks(sheet.FirstShown, Weeks * 7);
        return sheet;
    }

    private static bool Whole(MonthSheet sheet) => sheet.BuiltWeeks == Weeks;

    private void AddWeek(MonthSheet sheet)
    {
        int r = sheet.BuiltWeeks++;
        var rowStart = sheet.FirstShown.AddDays(r * 7);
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
        sheet.WorkWeekCells.Add(Resize);
        Grid.SetRow(slot, r); Grid.SetColumn(slot, 0);
        sheet.Children.Add(slot);
        for (int c = 0; c < 7; c++)
        {
            var mark = sheet.Marks[r * 7 + c];
            var cell = DayCell(sheet.Cells, mark, mark.Day.Month == sheet.Month.Month, _cell, week: false);
            Grid.SetRow(cell, r); Grid.SetColumn(cell, c + 1);
            sheet.Children.Add(cell);
        }
    }

    private void Finish(MonthSheet sheet) { while (!Whole(sheet)) AddWeek(sheet); }

    private void BuildAhead()
    {
        if (_buildingAhead || NextAhead() is null) return;
        _buildingAhead = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            _buildingAhead = false;
            if (NextAhead() is not { } sheet) return;
            if (sheet.Parent is null) _monthPlace.Children.Add(sheet);
            AddWeek(sheet);
            BuildAhead();
        });
    }

    private MonthSheet? NextAhead()
    {
        if (_layout != AgendaLayout.Wide || !IsVisible || !_monthHovered || !Soft.For(_panel.PanelSettings)) return null;
        double width = MonthStep;
        var key = CurrentMonthKey;
        if (width < 1 || !Whole(_monthGrid) || _monthGrid.Key with { Cell = _cell } != key) return null;
        _monthGrid.Key = key;
        foreach (int way in new[] { _monthWay, -_monthWay })
        {
            if (ShiftMonth(_monthGrid.Month, way) is not { } month) continue;
            if (_monthPlace.Children.Cast<MonthSheet>().FirstOrDefault(sheet => sheet.Month == month && sheet.Key == key) is { } there) { if (Whole(there)) continue; return there; }
            var next = Begin(new MonthSheet(), month, key);
            next.Place(way * width); next.Shown = false;
            return next;
        }
        return null;
    }

    private void PlaceBeside()
    {
        double width = MonthStep;
        for (int i = _monthPlace.Children.Count - 1; i >= 0; i--)
        {
            if (_monthPlace.Children[i] is not MonthSheet sheet || sheet == _monthGrid) continue;
            int way = sheet.Month.CompareTo(_monthGrid.Month);
            if (way != 0 && sheet.Key == _monthGrid.Key && ShiftMonth(_monthGrid.Month, way) == sheet.Month) sheet.Place(way * width);
            else _monthPlace.Children.RemoveAt(i);
        }
    }

    private void RestMonths(bool ahead)
    {
        if (ahead) PlaceBeside();
        else for (int i = _monthPlace.Children.Count - 1; i >= 0; i--) if (_monthPlace.Children[i] != _monthGrid) _monthPlace.Children.RemoveAt(i);
        _monthTurning = false;
        _monthGrid.Place(0);
    }
}
