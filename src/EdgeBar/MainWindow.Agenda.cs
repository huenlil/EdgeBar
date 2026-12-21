using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Core.Agenda;
using EdgeBar.Core.Notices;

namespace EdgeBar;

public partial class MainWindow
{
    private PlannerPage? _agenda;
    private DispatcherTimer? _agendaRelease;
    private DateTime? _agendaHiddenSince;
    private bool _agendaQueued;
    private AgendaReveal? _agendaReveal;
    private Func<DateTime>? _agendaClock;
    private readonly HashSet<string> _agendaIcons = new(StringComparer.Ordinal);

    internal Func<DateTime>? AgendaClock
    {
        get => _agendaClock;
        set { _agendaClock = value; if (_agenda is not null) _agenda.Clock = value ?? (() => DateTime.Now); }
    }

    internal AgendaCenter AgendaData => _app.Agenda;

    private void InitializeAgenda()
    {
        TracePlanner();
        if (_app.Agenda is not { } agenda) return;
        agenda.Changed += AgendaChanged;
        agenda.RevealRequested += AgendaRevealRequested;
        if (_app.Notices?.Icons is { } icons) icons.Loaded += AgendaIconLoaded;
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            TracePress(e);
            if (PanelKeys.Holding) return;
            if (CurrentPage == PanelPage.Agenda) _agenda?.PressedAt(e.OriginalSource);
            else if (CurrentPage == PanelPage.Notices) NoticeFormPressedAt(e.OriginalSource);
        };
        PreviewMouseLeftButtonUp += (_, _) => _agenda?.Released();
        MouseLeave += (_, _) => { if (Mouse.Captured is null) _agenda?.Released(); };
        Deactivated += (_, _) => { PlannerTrace.Note("panel deactivated"); _agenda?.Flush(); };
        Activated += (_, _) => PlannerTrace.Note("panel activated");
        Closed += (_, _) =>
        {
            agenda.Changed -= AgendaChanged; agenda.RevealRequested -= AgendaRevealRequested;
            if (_app.Notices?.Icons is { } loaded) loaded.Loaded -= AgendaIconLoaded;
            ReleaseAgendaPage();
        };
    }

    partial void TracePlanner();
    partial void TracePress(MouseButtonEventArgs e);
    partial void TraceTyping(Control box, IntPtr foregroundBefore);
    partial void TraceSettings();

    private void RenderAgendaPage()
    {
        if (_app.Agenda is null) return;
        RefreshStatus();
        ShowPageContent(PanelPage.Agenda);
        ModelToolbar.Visibility = Visibility.Collapsed; ApplicationPages.Visibility = Visibility.Collapsed; ClockLabel.Visibility = Visibility.Visible;
        double width = ContentCanvas.Width, height = ContentCanvas.Height;
        if (!double.IsFinite(width) || !double.IsFinite(height)) return;
        ApplyPageHeader(PanelHeader.ForPanel(height));
        AgendaContent.Margin = new Thickness(_header.ContentSide, 0, _header.ContentSide, AgendaBottom);
        if (_agenda is null)
        {
            _agenda = new PlannerPage(this) { Clock = _agendaClock ?? (() => DateTime.Now) };
            _agenda.IsVisibleChanged += AgendaVisibilityChanged;
            AgendaContent.Children.Clear();
            AgendaContent.Children.Add(_agenda);
        }
        var reveal = _agendaReveal;
        _agendaReveal = null;
        if (reveal is null && _expanded && !_preview && _app.Agenda.PendingReveal is { } pending && (pending.From is null || ReferenceEquals(pending.From, this)))
            reveal = _app.Agenda.TakeReveal();
        _agenda.Render(width, width - 2 * _header.ContentSide, height - _header.Row - AgendaBottom);
        if (reveal is not null) _agenda.Reveal(reveal);
    }
    private const double AgendaBottom = 14;

    private void AgendaChanged()
    {
        if (!_expanded || CurrentPage != PanelPage.Agenda || _agenda is null || _agendaQueued) return;
        _agendaQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _agendaQueued = false;
            if (_expanded && CurrentPage == PanelPage.Agenda) RenderAgendaPage();
        });
    }

    private void AgendaRevealRequested(AgendaReveal reveal)
    {
        if (!_expanded || _preview || reveal.From is not null && !ReferenceEquals(reveal.From, this) || !PanelPages.Shown(Settings, PanelPage.Agenda)) return;
        if (!ReferenceEquals(_app.Agenda.PendingReveal, reveal)) return;
        _app.Agenda.TakeReveal();
        _agendaReveal = reveal;
        if (CurrentPage != PanelPage.Agenda) SelectPage(PanelPage.Agenda);
        else RenderAgendaPage();
    }

    internal bool AgendaReminderAction(Notice notice, string key, TimeSpan? delay = null, DateTime? at = null)
    {
        var center = _app.Notices;
        switch (key)
        {
            case AgendaReminders.OpenAction:
                center.Hub.MarkViewed(notice.Id);
                center.Withdraw(notice.Id);
                if (_app.Agenda.RevealFor(notice, this) is not { } reveal || !PanelPages.Shown(Settings, PanelPage.Agenda)) { OpenNoticesPage(byKey: false, focus: notice.Id); return true; }
                OpenPlanner(reveal);
                return true;
            case AgendaReminders.SnoozeAction:
                return _app.Agenda.Snooze(notice, delay ?? AgendaCenter.SnoozeDelay, at);
            default: return false;
        }
    }

    private void OpenPlanner(AgendaReveal reveal)
    {
        if (_expanded) { _app.Agenda.Reveal(reveal.Day, reveal.View, reveal.ItemId, this); return; }
        _app.Agenda.Reveal(reveal.Day, reveal.View, reveal.ItemId, this);
        SelectPage(PanelPage.Agenda, remember: false);
        _keepPageOnOpen = true;
        try { OpenFromHotkey(byKey: false); } finally { _keepPageOnOpen = false; }
    }

    private void AgendaIconLoaded(string iconRef)
    {
        if (!_agendaIcons.Remove(iconRef) || !_expanded || CurrentPage != PanelPage.Agenda) return;
        _agenda?.Show(force: true);
    }

    private bool AgendaHolds => _agenda is { } page && page.Holds(IsActive) || NoticeFormHolds || _stripChip?.Popup.IsOpen == true;

    private bool AgendaEscape() => _expanded && (CurrentPage == PanelPage.Agenda && _agenda?.Escape() == true || CurrentPage == PanelPage.Notices && NoticeFormEscape());

    private void LeaveAgenda() => _agenda?.Flush();
    private void AgendaPanelClosed() { _agenda?.Closed(); CloseNoticeForm(); }

    private void AgendaVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        _agendaHiddenSince = _agenda?.IsVisible == false ? DateTime.UtcNow : null;
        ScheduleAgendaRelease();
    }

    internal void ScheduleAgendaRelease()
    {
        _agendaRelease?.Stop();
        if (_agendaHiddenSince is not { } hidden || _app.Exiting || Settings.MemoryMode == MemoryMode.Smooth) return;
        _agendaRelease ??= new(DispatcherPriority.ApplicationIdle, Dispatcher);
        _agendaRelease.Tick -= ReleaseAgendaTick;
        _agendaRelease.Tick += ReleaseAgendaTick;
        var remaining = hidden + _app.MemoryPlan.ReleaseAfter - DateTime.UtcNow;
        _agendaRelease.Interval = remaining > TimeSpan.Zero ? remaining : TimeSpan.FromMilliseconds(1);
        _agendaRelease.Start();
    }

    private void ReleaseAgendaTick(object? sender, EventArgs args)
    {
        _agendaRelease?.Stop();
        if (_agenda?.IsVisible == false)
        {
            ReleaseAgendaPage();
            _app.WeatherReleased();
        }
    }

    internal void ReleaseAgendaPage()
    {
        _agendaRelease?.Stop();
        _agendaHiddenSince = null;
        if (_agenda is null) return;
        _agenda.IsVisibleChanged -= AgendaVisibilityChanged;
        _agenda.Closed();
        AgendaContent.Children.Clear();
        _agenda = null;
        _agendaIcons.Clear();
    }

    internal void AgendaKeyboard(Control box) => TakeKeyboardOnClick(box);
    internal void AgendaBeginTyping(Control box) => BeginTyping(box);
    internal void AgendaEndTyping() => EndTyping();
    internal void AgendaSettingsEdited() => _app.PanelSettingsEdited(this);

    internal bool AgendaNoticeKept(string noticeId)
        => PanelPages.Shown(Settings, PanelPage.Notices) && _app.Notices?.Hub.Notices.Any(notice => notice.Id == noticeId) == true;

    internal void AgendaOpenNotice(string noticeId)
    {
        if (!AgendaNoticeKept(noticeId)) return;
        OpenNoticesPage(byKey: false, focus: noticeId);
    }

    internal FrameworkElement AgendaSourceIcon(AgendaSource source, double size)
    {
        var plate = new Grid { Width = size, Height = size };
        Color? accent = null;
        if (_app.Notices?.Icons.Get(source.Icon, out accent) is { } image)
        {
            var picture = new System.Windows.Controls.Image { Source = image, Width = size, Height = size, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            plate.Children.Add(picture);
            return plate;
        }
        if (source.Icon is { Length: > 0 } waiting) _agendaIcons.Add(waiting);
        var letter = NoticeLetter.Plate(source.AppName, size, Look.Readable(accent ?? NoticeIcons.Fallback(source.AppKey)), iconRef: source.Icon, look: Look);
        if (size < 20 && letter is Panel parts && parts.Children.OfType<TextBlock>().FirstOrDefault() is { } initial) initial.FontSize = Math.Round(size * .6);
        plate.Children.Add(letter);
        return plate;
    }
}
