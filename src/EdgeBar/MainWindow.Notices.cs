using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EdgeBar.Core;
using EdgeBar.Core.Agenda;
using EdgeBar.Core.Agents;
using EdgeBar.Core.Notices;
using EdgeBar.Native;
using static EdgeBar.Tracks;
using Track = EdgeBar.Core.Notices.NoticeMotion.Track;

namespace EdgeBar;

public partial class MainWindow
{
    internal static readonly ControlTemplate NoticeButtonTemplate = BuildNoticeButtonTemplate();
    private static readonly FontFamily NoticeIconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private IslandNotice? _noticeWindow;
    private System.Windows.Threading.DispatcherTimer? _prepareNoticeTimer;

    private static ControlTemplate BuildNoticeButtonTemplate()
    {
        var template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        template.Seal();
        return template;
    }
    private bool _noticesSubscribed, _noticesRenderQueued, _keepPageOnOpen;
    private HashSet<string> _freshNotices = [];
    private readonly Dictionary<string, DateTimeOffset> _readOnPage = new(StringComparer.Ordinal);
    private bool ReadOnPage(Notice notice) => _readOnPage.TryGetValue(notice.Id, out var at) && at == notice.ReceivedAt;
    private bool Fresh(Notice notice) => _freshNotices.Contains(notice.Id) && !ReadOnPage(notice);
    private readonly List<(Notice Notice, int Revision, NoticeRowKey Key, string Time, FrameworkElement Row, Action<bool> Select, Action<DateTimeOffset> Retime)> _pageRows = [];
    private string _pageKey = "";
    private (AppSettings? Settings, int Theme, double Width, double Height) _noticeLayout;
    private NoticeEmptyPanel? _pageEmpty;
    private bool _noticeResizeSaved;

    internal string NoticeLane => _lead is null ? "main" : "display:" + (Display?.Id ?? "");
    internal bool CanShowNotices => IsVisible && !IsSuppressed && !IsIconHidden && !_preview && !_poweringOff;
    internal bool ShowsNewNotices => Settings.NoticesOn;
    private bool NoticeCovering => _noticeWindow?.Covering == true;

    private void SubscribeNotices()
    {
        if (_retiring || _noticesSubscribed || _app.Notices is null) return;
        _noticesSubscribed = true;
        ForgetNoticeFamilies();
        _app.Notices.Hub.Changed += ForgetNoticeFamilies;
        _app.Notices.Changed += NoticesChanged;
        AgentHookPresence.Changed += NoticesChanged;
        SubscribeAgenda();
        SubscribeAgents();
        SubscribeSessions();
        _app.Notices.Icons.Loaded += NoticeIconLoaded;
        PrepareNoticeWindow();
    }

    private void PrepareNoticeWindow()
    {
        if (!Settings.NoticesOn || !_app.MemoryPlan.WarmAtStart) return;
        _prepareNoticeTimer?.Stop();
        var timer = _prepareNoticeTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.ApplicationIdle, Dispatcher) { Interval = TimeSpan.FromSeconds(6) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (ReferenceEquals(_prepareNoticeTimer, timer)) _prepareNoticeTimer = null;
            if (!_noticesSubscribed || _expanded || _booting || _bootWaiting || !CanShowNotices || !Settings.NoticesOn || !_app.MemoryPlan.WarmAtStart) return;
            if (_noticeWindow is null) (_noticeWindow = new IslandNotice(this, _app)).Prepare();
            if (_lead is null && _noticeFilter is null && !NoticeCovering)
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, PrepareNoticeControls);
        };
        timer.Start();
    }

    internal void ReleaseNoticePageState()
    {
        _questionForms.Clear();
        _noticeForm = null;
        _freshNotices.Clear();
        _readOnPage.Clear();
        _noticesStale = false;
        _noticesPrebuilt = false;
        _noticeSyncTimer?.Stop();
        _noticeBadgeState = null;
        _noticeStripIcons.Clear();
        _agentStripIcons.Clear();
    }

    internal void ReleaseNoticeWindowIfDisabled()
    {
        bool needed = Settings.NoticesOn || Settings.MusicTrackNotice && !TrackInPartPossible;
        if (needed) return;
        _prepareNoticeTimer?.Stop(); _prepareNoticeTimer = null;
        if (_noticeWindow is { Item: null } window) { window.Close(); _noticeWindow = null; }
    }

    internal void TrimNoticeWindowGpuCaches()
    {
        if (!_compactSnapshotFading) { _compactSnapshotRtb = null; _compactSnapshotKey = default; }
        _noticeWindow?.ReleaseGpuCaches();
    }

    private void CloseNotices()
    {
        if (_noticesSubscribed)
        {
            _app.Notices.Hub.Changed -= ForgetNoticeFamilies;
            _app.Notices.Changed -= NoticesChanged;
            _app.Notices.Icons.Loaded -= NoticeIconLoaded;
            AgentHookPresence.Changed -= NoticesChanged;
        }
        _noticesSubscribed = false;
        _prepareNoticeTimer?.Stop(); _prepareNoticeTimer = null;
        ReleaseNoticeFilterMeasurements();
        UnsubscribeAgenda();
        UnsubscribeAgents();
        UnsubscribeSessions();
        _noticesStale = false; _noticesPrebuilt = false;
        if (_app.Notices is not null) { _liveRows.Clear(); WatchPageLive(); }
        CancelCompactFade(restoreContent: false);
        _noticeWindow?.Close(); _noticeWindow = null;
        _compactSnapshotRtb = null; _compactSnapshotKey = default;
        _bootNotice?.Stop(); _noticeAfterBoot = null;
        _app.Notices?.PanelRetired(this);
    }

    internal void AttentionStarted(AttentionItem item)
    {
        switch (item.Kind)
        {
            case AttentionKind.Notice or AttentionKind.Summary:
                if (!CanShowNotices) { _app.Notices.Skip(this); return; }
                if (HoldsNotices) { ShowAfterBoot(item); return; }
                (_noticeWindow ??= new IslandNotice(this, _app)).Present(item);
                break;
            case AttentionKind.Track:
                if (Collapsed.Style == CompactStyle.Line || !CanShowNotices || TrackContent() is not { } content) { _trackShown = false; _app.Notices.Skip(this); return; }
                _trackShown = true;
                if (TrackInPartPossible) { _trackInPart = true; RenderCompact(); FitCompactToContent(); break; }
                item.Payload = content;
                if (HoldsNotices) { ShowAfterBoot(item); return; }
                (_noticeWindow ??= new IslandNotice(this, _app)).Present(item);
                break;
        }
    }

    private bool _trackShown;
    private bool _trackInPart;
    private bool TrackInPartPossible => Settings.MusicTrackNoticeInPart && Settings.ShowsMusic(EffectiveStyle)
        && !PausedHides(PausedMusicHide.Text);

    private TrackNoticeContent? TrackContent()
        => _mediaTrack is { Title.Length: > 0 } track ? new TrackNoticeContent(track.Title, track.Artist, _mediaCover) : null;

    internal void AttentionEnded(AttentionItem item)
    {
        switch (item.Kind)
        {
            case AttentionKind.Notice or AttentionKind.Summary:
                if (_noticeAfterBoot?.Key == item.Key) _noticeAfterBoot = null;
                _noticeWindow?.End(item);
                if (_expanded) _noticeWindow?.Abort();
                break;
            case AttentionKind.Track:
                if (!_trackShown) break;
                _trackShown = false;
                if (_trackInPart) { _trackInPart = false; RenderCompact(); FitCompactToContent(); break; }
                if (_noticeAfterBoot?.Key == item.Key) _noticeAfterBoot = null;
                _noticeWindow?.End(item);
                if (_expanded) _noticeWindow?.Abort();
                break;
        }
    }

    internal void AttentionUpdated(AttentionItem item)
    {
        if (item.IsNotice && _noticeAfterBoot?.Key == item.Key) _noticeAfterBoot = item;
        else if (item.IsNotice) _noticeWindow?.Update(item);
        else if (item.Kind == AttentionKind.Track && _trackInPart) { RenderCompact(); FitCompactToContent(); }
        else if (item.Kind == AttentionKind.Track && _trackShown && TrackContent() is { } content)
        {
            item.Payload = content;
            if (_noticeAfterBoot?.Key == item.Key) _noticeAfterBoot = item; else _noticeWindow?.Update(item);
        }
    }

    private AttentionItem? _noticeAfterBoot;
    private System.Windows.Threading.DispatcherTimer? _bootNotice;
    // session) holds it no longer than BootNoticeLimit; the notice then shows over whatever the island is.
    private long _bootNoticeSince;
    private const int BootNoticeLimit = 10_000;
    private long _collapseEnds;
    private bool HoldsNotices => BootHoldsPointer || MovingIsland || Environment.TickCount64 < Math.Max(_collapseEnds, _contentResizeEnds);
    // (MainWindow.Move.cs, MainWindow.Edge.cs). No limit applies: the notice shows once the move is over.
    private bool MovingIsland => _moveArmed || _moveOverlay is not null || _edgeClearing || _edgeArriving || Resizing && _resizeCompact;

    private void ShowAfterBoot(AttentionItem item)
    {
        _noticeAfterBoot = item;
        if (_bootNotice is null)
        {
            _bootNotice = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal, Dispatcher);
            _bootNotice.Tick += (_, _) =>
            {
                long now = Environment.TickCount64;
                // A move has no known end: the next look is in 100 ms, however long it has lasted, and the limit counts from its end
                if (MovingIsland && _noticeAfterBoot is not null) { _bootNoticeSince = now; _bootNotice.Interval = TimeSpan.FromMilliseconds(100); return; }
                if (HoldsNotices && _noticeAfterBoot is not null && now - _bootNoticeSince < BootNoticeLimit)
                {
                    _bootNotice.Interval = BootNoticeWait(now);
                    return;
                }
                _bootNotice.Stop();
                if (_noticeAfterBoot is not { } waiting) return;
                _noticeAfterBoot = null;
                if (!CanShowNotices || _expanded) { _app.Notices.Skip(this); return; }
                (_noticeWindow ??= new IslandNotice(this, _app)).Present(waiting);
            };
        }
        if (!_bootNotice.IsEnabled) _bootNoticeSince = Environment.TickCount64;
        _bootNotice.Interval = BootNoticeWait(Environment.TickCount64);
        _bootNotice.Start();
    }

    // past the limit.
    private TimeSpan BootNoticeWait(long now)
    {
        long ends = Math.Max(_bootEnds, Math.Max(_collapseEnds, _contentResizeEnds));
        long wait = _bootWaiting || ends <= now ? 100 : ends - now + 1;
        return TimeSpan.FromMilliseconds(Math.Clamp(wait, 1, Math.Max(1, _bootNoticeSince + BootNoticeLimit - now)));
    }

    private bool _islandCovered, _compactFaded;
    internal bool IslandCovered => _islandCovered;
    internal void SetIslandCovered(bool covered, bool reveal = false, bool instantReveal = false)
    {
        bool wasCovered = _islandCovered;
        _islandCovered = covered;
        if (covered) { CancelCompactFade(restoreContent: false); RowLayer.Check(this); }
        HoverZone.Visibility = covered ? Visibility.Hidden : Visibility.Visible;
        if (wasCovered != covered) UpdateGrips();
        if (covered) return;
        if (wasCovered && !_expanded && SurfaceOnScreen) RefreshCompactCounts();
        if (_fitAfterNotice) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, FitCompactToContent);
        bool faded = _compactFaded;
        _compactFaded = false;
        bool fade = faded && reveal && !instantReveal && Soft.Enabled && !_expanded && !_poweringOff && !BootHoldsPointer;
        if (fade)
        {
            if (CanSnapshotCompactFade())
            {
                if (wasCovered || faded) SyncMusicWash(instant: true);
                if (TryStartCompactSnapshotFade(0, 1, IslandNotice.FadeIn, Soft.Out, null, captureFresh: true)) return;
                if (_musicWash is { } wash) Soft.Glide(wash, OpacityProperty, 0, false);
            }
            if (wasCovered || faded) SyncMusicWash(instant: false);
            Animate(Compact, OpacityProperty, 1, IslandNotice.FadeIn, new Track(0, 1), Soft.Out);
            return;
        }
        CancelCompactFade(restoreContent: false);
        if ((wasCovered || faded) && !_expanded) SyncMusicWash(instant: instantReveal);
        if (!faded) return;
        SetImmediate(Compact, OpacityProperty, 1d);
    }

    private void TakeNoticeWidth(double width)
    {
        double from = Island.ActualWidth;
        if (!(width > 0) || !double.IsFinite(width) || !(from > 0) || Math.Abs(width - from) < .5) return;
        CancelCompactFade(restoreContent: false);
        double left = Math.Clamp(HoverZone.Margin.Left + (from - width) / 2, 0, Math.Max(0, FrameWidth - width));
        SetImmediate(Island, WidthProperty, width);
        SetImmediate(HoverZone, MarginProperty, new Thickness(left, 0, 0, 0));
        SetImmediate(Compact, OpacityProperty, 0d);
    }

    private System.Windows.Media.Imaging.RenderTargetBitmap? _compactSnapshotRtb;
    private (int W, int H, int DpiQ) _compactSnapshotKey;
    private Image? _compactFadeImage;
    private int _compactFadeGen;
    private bool _compactSnapshotFading;
    private double _compactFadeTarget;
    private long _compactFadeEnds;

    private bool CanSnapshotCompactFade() =>
        !_frame.Across && CompactScale.ScaleX == 1 && CompactScale.ScaleY == 1
        && Island.ActualWidth > 0 && Island.ActualHeight > 0;

    private bool TryStartCompactSnapshotFade(double from, double to, int durationMs, System.Windows.Media.Animation.IEasingFunction easing, Action? done, bool captureFresh)
    {
        if (!CanSnapshotCompactFade()) return false;
        double dpi = VisualTreeHelper.GetDpi(Island).DpiScaleX;
        if (!(dpi > 0)) return false;

        Image? image = _compactFadeImage;
        System.Windows.Media.Imaging.BitmapSource? snap = !captureFresh && image?.Source is System.Windows.Media.Imaging.BitmapSource existing
            ? existing
            : CaptureCompactSnapshot(dpi);
        if (snap is null) return false;

        if (image is null)
        {
            image = new Image
            {
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Stretch = Stretch.None,
                SnapsToDevicePixels = true,
                Visibility = Visibility.Collapsed,
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            IslandContent.Children.Add(image);
            _compactFadeImage = image;
        }

        int gen = ++_compactFadeGen;
        _compactSnapshotFading = true;
        _compactFadeTarget = to;
        _compactFadeEnds = Environment.TickCount64 + Math.Max(1, durationMs);

        SetImmediate(Compact, OpacityProperty, 0d);
        if (_musicWash is { } wash) Soft.Glide(wash, OpacityProperty, 0, false);

        image.Source = snap;
        image.RenderTransform = _frame.Edge == ScreenEdge.Bottom ? new ScaleTransform(1, -1, 0, IslandContent.ActualHeight / 2) : Transform.Identity;
        image.Visibility = Visibility.Visible;
        SetImmediate(image, OpacityProperty, from);

        var anim = new System.Windows.Media.Animation.DoubleAnimation
        {
            From = from,
            To = to,
            Duration = TimeSpan.FromMilliseconds(Math.Max(1, durationMs)),
            EasingFunction = easing,
        };
        IslandNotice.LimitFrames(anim);
        anim.Completed += (_, _) =>
        {
            if (gen != _compactFadeGen) return;
            _compactSnapshotFading = false;
            image.BeginAnimation(OpacityProperty, null);
            image.Visibility = Visibility.Collapsed;
            image.Source = null;
            if (to >= 0.999)
            {
                SetImmediate(Compact, OpacityProperty, 1d);
                if (!_expanded) SyncMusicWash(instant: true);
            }
            done?.Invoke();
        };
        image.BeginAnimation(OpacityProperty, anim, System.Windows.Media.Animation.HandoffBehavior.SnapshotAndReplace);
        return true;
    }

    private void CancelCompactFade(bool restoreContent, bool handOffFade = false)
    {
        if (!_compactSnapshotFading) return;
        double current = _compactFadeImage?.Opacity ?? _compactFadeTarget;
        double target = _compactFadeTarget;
        int remaining = (int)Math.Max(0, _compactFadeEnds - Environment.TickCount64);
        ++_compactFadeGen;
        _compactSnapshotFading = false;
        if (_compactFadeImage is { } image)
        {
            image.BeginAnimation(OpacityProperty, null);
            image.Visibility = Visibility.Collapsed;
            image.Source = null;
        }
        if (!restoreContent) return;
        if (handOffFade && target >= 0.999 && remaining > 16 && !_expanded && Soft.Enabled)
        {
            SetImmediate(Compact, OpacityProperty, current);
            Animate(Compact, OpacityProperty, 1, remaining, new Track(0, 1), Soft.Out);
            SyncMusicWash(instant: false);
        }
        else
        {
            SetImmediate(Compact, OpacityProperty, current);
            if (current > 0.01 && !_expanded) SyncMusicWash(instant: true);
        }
    }

    internal System.Windows.Media.Imaging.BitmapSource? CaptureCompactSnapshot(double dpi)
    {
        if (_expanded || _poweringOff || BootHoldsPointer || Collapsed.Style == CompactStyle.Line
            || Compact.Visibility != Visibility.Visible || Island.ActualWidth <= 0 || Island.ActualHeight <= 0 || !(dpi > 0))
            return null;
        if (_islandCovered || SurfaceOnScreen) RefreshCompactCounts();
        if (_islandCovered && _compactClock is not null) _compactClock.Time = DateTime.Now;
        var fadeImg = _compactFadeImage;
        bool hideFade = fadeImg is { Visibility: Visibility.Visible };
        double prevCompact = Compact.Opacity;
        var wash = _musicWash is { Visibility: Visibility.Visible } ? _musicWash : null;
        double prevWash = wash?.Opacity ?? 0;
        double washTarget = wash is not null && MusicWashWanted ? MusicWashTargetOpacity(MusicWashMode) : 0;
        bool needCompactRestore = prevCompact < 0.999;
        bool needWashAdjust = wash is not null && washTarget > 0 && Math.Abs(prevWash - washTarget) > 0.005;
        try
        {
            RowLayerBack(400);
            if (hideFade) fadeImg!.Visibility = Visibility.Collapsed;
            if (needCompactRestore) SetImmediate(Compact, OpacityProperty, 1d);
            if (needWashAdjust) Soft.Glide(wash!, OpacityProperty, washTarget, false);
            if (!IslandContent.IsMeasureValid || !IslandContent.IsArrangeValid || !Compact.IsMeasureValid || !Compact.IsArrangeValid)
                IslandContent.UpdateLayout();
            int pxW = Math.Max(1, (int)Math.Ceiling(Island.ActualWidth * dpi));
            int pxH = Math.Max(1, (int)Math.Ceiling(Island.ActualHeight * dpi));
            int dpiQ = (int)Math.Round(dpi * 100);
            if (_compactSnapshotRtb is null || _compactSnapshotKey != (pxW, pxH, dpiQ))
            {
                _compactSnapshotRtb = new System.Windows.Media.Imaging.RenderTargetBitmap(pxW, pxH, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
                _compactSnapshotKey = (pxW, pxH, dpiQ);
            }
            else
            {
                _compactSnapshotRtb.Clear();
            }
            _compactSnapshotRtb.Render(IslandContent);
            return _compactSnapshotRtb;
        }
        finally
        {
            if (hideFade && _compactSnapshotFading) fadeImg!.Visibility = Visibility.Visible;
            bool keepHidden = _compactFaded || _compactSnapshotFading;
            if (needCompactRestore || keepHidden)
                SetImmediate(Compact, OpacityProperty, keepHidden ? prevCompact : 1d);
            if (needWashAdjust || (wash is not null && keepHidden))
                Soft.Glide(wash!, OpacityProperty, !keepHidden && washTarget > 0 ? washTarget : prevWash, false);
        }
    }

    internal void HoldIslandContent()
    {
        if (_expanded || _poweringOff || BootHoldsPointer || !Soft.Enabled || Compact.Visibility != Visibility.Visible || Collapsed.Style == CompactStyle.Line) return;
        CancelCompactFade(restoreContent: false);
        _compactFaded = true;
        SetImmediate(Compact, OpacityProperty, 0d);
        RowLayer.Check(this);
        if (_musicWash is { } wash) Soft.Glide(wash, OpacityProperty, 0, false);
    }

    internal void FadeIslandContent(Action done, int durationMs = IslandNotice.FadeOut)
    {
        if (_expanded || _poweringOff || BootHoldsPointer || !Soft.Enabled || Compact.Visibility != Visibility.Visible || Collapsed.Style == CompactStyle.Line) { done(); return; }
        _compactFaded = true;
        RowLayer.Check(this);
        int ms = Math.Max(1, durationMs);
        if (_compactSnapshotFading && _compactFadeImage is { Visibility: Visibility.Visible, Source: not null } existing)
        {
            if (TryStartCompactSnapshotFade(existing.Opacity, 0, ms, Soft.InOut, done, captureFresh: false)) return;
            CancelCompactFade(restoreContent: true);
        }
        else if (TryStartCompactSnapshotFade(Compact.Opacity, 0, ms, Soft.InOut, done, captureFresh: true))
        {
            return;
        }
        if (_musicWash is { Visibility: Visibility.Visible } wash && wash.Opacity > 0)
            Soft.Glide(wash, OpacityProperty, 0, true, Math.Max(50, durationMs), .02);
        Animate(Compact, OpacityProperty, 0, ms, new Track(0, 1), Soft.InOut, done);
    }

    private void NoticesLayoutChanged() => _noticeWindow?.Refresh();

    internal bool NoticeKeyboard()
    {
        if (_noticeWindow?.Item is null) return false;
        _noticeWindow.EnterKeyboard();
        return true;
    }

    internal void OpenClipboardPage(bool byKey = true)
    {
#if ENABLE_CLIPBOARD
        if (!PanelPages.Shown(Settings, PanelPage.Clipboard)) { OpenFromHotkey(byKey: byKey); return; }
        _shelfFront = ShelfSide.Clipboard;
        if (_expanded) { SelectPage(PanelPage.Clipboard); RenderShelf(); return; }
        SelectPage(PanelPage.Clipboard, remember: false);
        if (_shelfStale || ShelfContent.Children.Count == 0 || _shelfBuiltFront != ShelfSide.Clipboard) RenderShelf();
        _keepPageOnOpen = true;
        try { OpenFromHotkey(byKey: byKey); } finally { _keepPageOnOpen = false; }
#else
        OpenFromHotkey(byKey: byKey);
#endif
    }

    internal void OpenNoticesPage(bool byKey = true, string? focus = null)
    {
        if (!PanelPages.Shown(Settings, PanelPage.Notices)) return;
        if (focus is not null) _noticeFocus = focus;
        _openingFocus = focus;
        try
        {
            if (_expanded) { SelectPage(PanelPage.Notices); if (focus is not null) RenderNotices(fresh: true); return; }
            if (_page != PanelPage.Notices) SelectPage(PanelPage.Notices, remember: false);
            _keepPageOnOpen = true;
            try { OpenPanel(byKey); } finally { _keepPageOnOpen = false; }
        }
        finally { _openingFocus = null; }
    }

    private string? _openingFocus;

    private void SettleNoticeFocus()
    {
        var center = _app.Notices;
        SettleFamily(center);
        List<Notice>? listed = null;
        int Row(Notice notice)
        {
            listed ??= Listed(center);
            var shown = SessionOfHook(notice, PageSessions()) is { } session ? SessionNotice(session) : notice;
            string conversation = Conversation(shown);
            return listed.FindIndex(n => Conversation(n) == conversation);
        }
        if (_noticeFocus is { } key && _openingFocus != key && PageSessions().TryGetValue(key, out var pickedSession))
        {
            if (Row(SessionNotice(pickedSession)) is < 0 or >= NoticePageFocus.PageRows) _noticeFocus = null;
            return;
        }
        var (picked, filter) = NoticePageFocus.Settle(center.Hub.Notices, _noticeFocus, _openingFocus, NoticeFilter, _freshNotices, Row);
        _noticeFocus = picked;
        if (filter.Family != _noticeFamily) { _noticeFamily = filter.Family; if (picked is not null && !_freshNotices.Contains(picked)) NoticeUnread = false; }
        else NoticeUnread = filter.UnreadOnly;
        if (filter.Query != NoticeQuery) ResetNoticeSearch();
    }

    private bool _listAtFocus;
    private void ScrollListToFocus(bool now = false)
    {
        _listAtFocus = false;
        if (_pageScroll is not { } scroll || _rowsFocus is not { } focus) return;
        string conversation = Conversation(focus);
        if (_pageRows.FirstOrDefault(r => Conversation(r.Notice) == conversation).Row is not { } row) return;
        void Move()
        {
            if (!ReferenceEquals(_pageScroll, scroll) || scroll.Content is not Visual list || !row.IsDescendantOf(list)) return;
            scroll.UpdateLayout();
            if (scroll.ViewportHeight <= 0) return;
            double top = row.TransformToAncestor(list).Transform(new Point()).Y;
            double offset = NoticePageFocus.Offset(top, row.ActualHeight, scroll.ViewportHeight, FadeHeight);
            if (offset > 0) { scroll.ScrollToVerticalOffset(offset); if (now) scroll.UpdateLayout(); }
            _listAtFocus = true;
        }
        if (now) Move(); else Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, Move);
    }

    private void NoticesPage_Click(object sender, RoutedEventArgs e) => SelectPage(PanelPage.Notices);

    private void NoticesPageShown()
    {
        AgentHookPresence.Refresh(Settings.AgentHarnessesFound, Dispatcher);
        TakeFreshNotices();
        ResetNoticePages();
        SettleNoticeFocus();
        if (_preview) return;
        var center = _app.Notices;
        MarkReadOnPage(center, FocusedNotice(center), onScreen: true);
        foreach (var id in _readOnPage.Where(r => center.Hub.Find(r.Key) is { Viewed: false } n && n.ReceivedAt == r.Value).Select(r => r.Key).ToList())
            _readOnPage.Remove(id);
    }

    private void TakeArrivals(NoticeCenter center)
    {
        if (center.Hub.UnviewedCount == 0) return;
        foreach (var notice in center.Hub.Notices)
            if (!notice.Viewed) _freshNotices.Add(notice.Id);
    }

    private int UnreadCount(NoticeHub hub)
    {
        if (hub.UnviewedCount == 0) return 0;
        var sessions = PageSessions();
        if (sessions.Count == 0) return hub.UnviewedCount;
        int count = 0;
        HashSet<string>? counted = null;
        foreach (var notice in hub.Notices)
        {
            if (notice.Viewed) continue;
            if (SessionOfHook(notice, sessions) is not { } session || (counted ??= new(StringComparer.Ordinal)).Add(SessionNoticeKey(session))) count++;
        }
        return count;
    }

    private void TakeFreshNotices()
    {
        var fresh = _app.Notices.Hub.Notices.Where(n => !n.Viewed).Select(n => n.Id).ToHashSet();
        if (_freshNotices.SetEquals(fresh)) return;
        _freshNotices = fresh;
        _readOnPage.Clear();
    }

    private bool _noticesPrebuilt, _noticesStale;
    private bool NeedsNoticesApproachPrebuild =>
        _noticesStale && !_expanded && !_preview && CurrentPage == PanelPage.Notices && _app.Notices is not null && PanelPages.Shown(Settings, PanelPage.Notices);

    private void PrebuildNotices()
    {
        if (_expanded || _preview || CurrentPage != PanelPage.Notices || _app.Notices is null || !PanelPages.Shown(Settings, PanelPage.Notices)) return;
        _noticesStale = false;
        TakeFreshNotices();
        ResetNoticePages();
        SettleNoticeFocus();
        if (_noticesPrebuilt && NoticesContent.Visibility == Visibility.Visible && FitNoticeLayout() && UpdateNoticeRows()) return;
        if (!ShowKeptNotices(now: true))
        {
            RenderNotices(fresh: true);
            ScrollListToFocus(now: true);
        }
        _noticesPrebuilt = true;
    }

    private void ShowNoticesOnOpening()
    {
        NoticesPageShown();
        bool ready = _noticesPrebuilt && NoticesContent.Visibility == Visibility.Visible && FitNoticeLayout() && UpdateNoticeRows();
        _noticesPrebuilt = false;
        _noticesStale = false;
        if (!ready && ShowKeptNotices()) { WatchPageLive(); return; }
        if (!ready) { RenderNotices(fresh: true); return; }
        WatchPageLive();
        if (!_listAtFocus) ScrollListToFocus();
    }

    private void NoticesPanelClosed()
    {
        ResetNoticeSearch();
        ResetSessionPlaces();
        _noticesStale = true;
        _noticesPrebuilt = false;
    }

    private void NoticesChanged()
    {
        ForgetNoticeFamilies();
        int? unread = _app.Notices is { } center ? UnreadCount(center.Hub) : null;
        UpdateNoticeBadge(unread);
        NoticeStripChanged(unread);
        if (!_expanded) { _noticesStale = true; return; }
        if (CurrentPage != PanelPage.Notices || _noticesRenderQueued) return;
        _noticesRenderQueued = true;
        _noticesDrawBy = Environment.TickCount64 + NoticesWaitMost;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, DrawNoticesChange);
    }

    private const int NoticesWaitMost = 3000;
    private long _noticesDrawBy;
    private System.Windows.Threading.DispatcherTimer? _noticesDrawLater;
    private void DrawNoticesChange()
    {
        _noticesDrawLater?.Stop();
        bool showing = _expanded && CurrentPage == PanelPage.Notices;
        if (showing && WheelGlide.Busy && Environment.TickCount64 < _noticesDrawBy)
        {
            if (_noticesDrawLater is null)
            {
                _noticesDrawLater = new(System.Windows.Threading.DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
                _noticesDrawLater.Tick += (_, _) => DrawNoticesChange();
            }
            _noticesDrawLater.Start();
            return;
        }
        if (showing && !_preview) TakeArrivals(_app.Notices);
        _noticesRenderQueued = false;
        if (showing && !UpdateNoticeRows()) RenderNotices();
    }

    private string NoticePageKey(NoticeCenter center) => NoticePageKey(center, FocusedNotice(center));
    private string NoticePageKey(NoticeCenter center, Notice? focus) => string.Join('|', center.Paused, center.Quiet, center.Epoch, NoticeUnread, _sessionRank, focus?.Id,
        Loc.Language, center.WindowsState, DateTime.Today, _noticeSyncSaid,
        _noticeFamily, string.Join(',', ShownFamilies(center)), _turnsOf, _turnShown);

    private string? _noticeSyncSaid;
    private bool _noticeSyncing;
    private System.Windows.Threading.DispatcherTimer? _noticeSyncTimer;
    private static readonly TimeSpan NoticeSyncSaidFor = TimeSpan.FromSeconds(4);

    private async Task SyncWindowsNotices()
    {
        if (_noticeSyncing || _app.Notices is not { } center) return;
        _noticeSyncing = true;
        _noticeSyncTimer?.Stop();
        ShowNoticeSync(Loc.S("mainwindow_notices.syncing_windows_notifications"));
        try
        {
            var (status, removed, added) = await center.SyncWindowsAsync();
            ShowNoticeSync(status switch
            {
                NoticeCenter.WindowsSyncStatus.Done when removed == 0 && added == 0 => Loc.S("mainwindow_notices.already_matches_windows_notifications"),
                NoticeCenter.WindowsSyncStatus.Done => Loc.S("mainwindow_notices.synced_removed_added", removed, added),
                NoticeCenter.WindowsSyncStatus.NoAccess => Loc.S("mainwindow_notices.no_access_to_windows_notifications"),
                NoticeCenter.WindowsSyncStatus.Off => Loc.S("mainwindow_notices.not_receiving_windows_notifications"),
                _ => Loc.S("mainwindow_notices.sync_failed_try_again_later")
            });
        }
        finally { _noticeSyncing = false; }
        HoldNoticeSaid();
    }

    private void HoldNoticeSaid()
    {
        _noticeSyncTimer ??= new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal, Dispatcher) { Interval = NoticeSyncSaidFor };
        _noticeSyncTimer.Tick -= NoticeSyncSaidEnded; _noticeSyncTimer.Tick += NoticeSyncSaidEnded;
        _noticeSyncTimer.Stop();
        _noticeSyncTimer.Start();
    }

    private void NoticeSyncSaidEnded(object? sender, EventArgs e)
    {
        _noticeSyncTimer?.Stop();
        ShowNoticeSync(null);
    }

    private void ShowNoticeSync(string? said)
    {
        _noticeSyncSaid = said;
        if (_expanded && CurrentPage == PanelPage.Notices) RenderNotices();
    }

    private (AppSettings? Settings, int Theme, double Width, double Height) NoticeLayout()
        => (Settings, PanelTheme.Generation, ContentCanvas.Width, ContentCanvas.Height);

    private void RenderNoticesPage()
    {
        if (!_expanded && !_preview) { _noticesStale = true; _noticesPrebuilt = false; return; }
        if (NoticesContent.Visibility == Visibility.Visible && FitNoticeLayout() && UpdateNoticeRows()) { RefreshStatus(); RenderNoticeToolbar(); return; }
        bool arriving = NoticesContent.Visibility != Visibility.Visible;
        if (arriving && ShowKeptNotices()) return;
        RenderNotices(fresh: arriving);
    }

    private bool ShowKeptNotices(bool now = false)
    {
        if (!KeepNoticesPage()) return false;
        ScrollListToFocus(now);
        return true;
    }

    private bool KeepNoticesPage()
    {
        var center = _app.Notices;
        if (center is null || _pageScroll is null || NoticesContent.Children.Count != 2 || _turnsOf is not null) return false;
        _noticesPrebuilt = false; _listAtFocus = false; _scrollToFocusPending = false;
        ResetSessionPlaces();
        SubscribeNotices();
        RefreshStatus();
        ShowPageContent(PanelPage.Notices);
        ModelToolbar.Visibility = Visibility.Collapsed; ApplicationPages.Visibility = Visibility.Collapsed; ClockLabel.Visibility = Visibility.Visible;
        ApplyPageHeader(PanelHeader.ForPanel(ContentCanvas.Height));
        NoticesContent.Margin = PageMargin;
        if (!FitNoticeLayout()) return false;
        if (!UpdateNoticeRows(InitialNoticeRows)) return false;
        RenderNoticeToolbar();
        _focusScroll?.ScrollToTop();
        _pageScroll?.ScrollToTop();
        return true;
    }

    private bool FitNoticeLayout()
    {
        var layout = NoticeLayout();
        if (_noticeLayout == layout) return true;
        bool sameSettings = ReferenceEquals(_noticeLayout.Settings, layout.Settings) || _noticeResizeSaved;
        if (!sameSettings || _noticeLayout.Theme != layout.Theme) return false;
        ApplyPageHeader(PanelHeader.ForPanel(ContentCanvas.Height));
        NoticesContent.Margin = PageMargin;
        _noticeLayout = layout;
        RenderNoticeToolbar();
        return true;
    }

    private bool UpdateNoticeRows(int most = int.MaxValue)
    {
        var center = _app.Notices;
        if (NoticeFormKeepsPage(center) || QuestionFormKeepsPage(center)) return true;
        SettleFamily(center);
        var focus = FocusedNotice(center);
        if (_pageKey != NoticePageKey(center, focus)) return false;
        MarkReadOnPage(center, focus);
        var listed = Listed(center);
        if (!ShownRows(listed, focus, null).SequenceEqual(_pageListed, ReferenceEqualityComparer.Instance)) return false;
        _moreNoticeRows = listed.Count > _pageListed.Count;
        var now = DateTimeOffset.UtcNow;
        bool focusChanged = _focusKey != FocusKey(focus, now);
        if (focusChanged && (focus is null || NoticesContent.Children.Count != 2)) return false;
        var changed = new List<int>();
        for (int i = 0; i < _pageRows.Count; i++)
        {
            var (notice, revision, key, _, _, _, _) = _pageRows[i];
            if (notice.Revision != revision || RowKey(notice, now) != key) changed.Add(i);
        }
        if (changed.Count > most) return false;
        foreach (int i in changed) RebuildRow(i, now);
        for (int i = 0; i < _pageRows.Count; i++) RetimeRow(i, now);
        if (focusChanged) SwapFocusColumn(focus!, center, now, keepPlace: true);
        else RetimeFocus(now);
        UpdateLiveLines(now);
        WatchPageLive();
        _refreshAllRead?.Invoke();
        return true;
    }

    private void RebuildRow(int index, DateTimeOffset now)
    {
        var (notice, _, _, _, row, _, _) = _pageRows[index];
        if (row.Parent is not Panel list) return;
        bool focused = row.IsKeyboardFocused;
        ForgetPageParts(row);
        var (rebuilt, select, retime) = Row(notice, now, RowSelected(notice));
        rebuilt.OpacityMask = row.OpacityMask;
        int at = list.Children.IndexOf(row);
        list.Children.RemoveAt(at);
        list.Children.Insert(at, rebuilt);
        _pageRows[index] = (notice, notice.Revision, RowKey(notice, now), RowTime(notice, now), rebuilt, select, retime);
        if (focused) rebuilt.Focus();
    }

    private void RetimeRow(int index, DateTimeOffset now)
    {
        var entry = _pageRows[index];
        string time = RowTime(entry.Notice, now);
        if (time == entry.Time) return;
        entry.Retime(now);
        _pageRows[index] = entry with { Time = time };
    }

    private readonly List<Action<DateTimeOffset>> _focusTimes = [];
    private void RetimeFocus(DateTimeOffset now) { foreach (var retime in _focusTimes) retime(now); }

    private void SwapFocusColumn(Notice focus, NoticeCenter center, DateTimeOffset now, bool keepPlace)
    {
        var old = NoticesContent.Children[0];
        double offset = keepPlace && _focusScroll is { } kept && kept.IsDescendantOf(old) ? kept.VerticalOffset : 0;
        _focusKey = FocusKey(focus, now);
        _wordBatches?.Cancel(); _wordBatches = null;
        ForgetPageParts(old);
        NoticesContent.Children.RemoveAt(0);
        NoticesContent.Children.Insert(0, FocusColumn(focus, center, now, allWords: keepPlace));
        if (offset > 0 && _focusScroll is { } scroll) { scroll.UpdateLayout(); scroll.ScrollToVerticalOffset(offset); }
    }

    private void ForgetPageParts(UIElement old)
    {
        foreach (var reference in _waitingPlates.Keys.ToList())
        {
            var plates = _waitingPlates[reference];
            plates.RemoveAll(p => p.Plate.IsDescendantOf(old));
            if (plates.Count == 0) _waitingPlates.Remove(reference);
        }
        _liveRows.RemoveAll(row => row.Line.IsDescendantOf(old));
    }

    private static readonly Geometry NoticeBellCut = FrozenGeometry("M 0,0 H 16 V 16 H 0 Z M 11,2 A 3,3 0 1 0 17,2 A 3,3 0 1 0 11,2 Z");

    private (int Count, bool Enabled, string Language)? _noticeBadgeState;
    private void UpdateNoticeBadge(int? knownCount = null)
    {
        if (_app.Notices is null) return;
        int count = knownCount ?? UnreadCount(_app.Notices.Hub);
        var state = (count, Settings.NoticesEnabled, Loc.Language);
        if (_noticeBadgeState == state) return;
        _noticeBadgeState = state;
        bool unseen = count > 0 && Settings.NoticesEnabled;
        NoticesBadge.Visibility = unseen ? Visibility.Visible : Visibility.Collapsed;
        NoticesBell.Clip = unseen ? NoticeBellCut : null;
        AutomationProperties.SetName(NoticesPageButton, Loc.S("common.notices") + (count > 0 ? " · " + NoticeText.Count(count) : ""));
        FitPageSwitch();
    }

    private static string CallColor => PanelTheme.Hex("success");
    private static string WaitColor => PanelTheme.Hex("caution");
    private static string WorkColor => PanelTheme.Hex("working");
    private static string UnreadColor => UI.Accent;
    private static readonly TimeSpan CallFocus = TimeSpan.FromMinutes(2);
    private string? _noticeFocus;
    private bool _noticeUnread = true, _agentsUnread;
    private bool NoticeUnread
    {
        get => _noticeFamily == NoticeFamily.Agents ? _agentsUnread : _noticeUnread;
        set { if (_noticeFamily == NoticeFamily.Agents) _agentsUnread = value; else _noticeUnread = value; }
    }

    private int _noticeShown = NoticePageFocus.PageRows;
    private List<Notice> _pageListed = [];
    private bool _moreNoticeRows;
    private NoticeListFilter? _shownFilter;

    private void ResetNoticePages()
    {
        _noticeShown = NoticePageFocus.PageRows;
        if (_pageListed.Count > NoticePageFocus.PageRows) _pageListed = [];
    }

    private List<Notice> ShownRows(List<Notice> listed, Notice? focus, string? refocus)
    {
        int count = _noticeShown;
        if (focus is not null) { string conversation = Conversation(focus); count = Math.Max(count, listed.FindIndex(n => Conversation(n) == conversation) + 1); }
        if (refocus is not null) count = Math.Max(count, listed.FindIndex(n => n.Id == refocus) + 1);
        if (_pageListed.Count > 0) { string last = Conversation(_pageListed[^1]); count = Math.Max(count, listed.FindIndex(n => Conversation(n) == last) + 1); }
        return count >= listed.Count ? listed : listed.GetRange(0, count);
    }

    private void ShowMoreNotices()
    {
        if (!_moreNoticeRows || _pageScroll?.Content is not ViewportStack list || _noticeBatches is { Pending: true } || _turnsOf is not null || _app.Notices is not { } center) return;
        var listed = Listed(center);
        int start = _pageListed.Count;
        if (listed.Count <= start || !listed.Take(start).SequenceEqual(_pageListed, ReferenceEqualityComparer.Instance)) return;
        var more = listed.GetRange(start, Math.Min(NoticePageFocus.PageRows, listed.Count - start));
        _pageListed = [.. _pageListed, .. more];
        _moreNoticeRows = listed.Count > _pageListed.Count;
        _noticeShown = _pageListed.Count;
        var batches = new RowBatches<Notice>(more, (i, notice) => AddNoticeRow(list, start + i, notice, DateTimeOffset.UtcNow), PostNoticeRows, NoticeBatchSize, WatchPageLive);
        _noticeBatches = batches;
        batches.Start(0);
    }
    private string _focusKey = "";

    private Thickness PageMargin => new(_header.ContentSide, 0, Math.Max(0, _header.ContentSide - 6), 14);

    private static bool Today(Notice notice) => notice.ReceivedAt.ToLocalTime().Date == DateTime.Today;

    private static string Conversation(Notice notice) => NoticeConversations.Key(notice);

    private readonly Dictionary<string, (int Count, bool Fresh)> _conversations = new(StringComparer.Ordinal);

    private List<Notice> Listed(NoticeCenter center) => Listed(center, out _);
    private List<Notice> Listed(NoticeCenter center, out Dictionary<string, AgentSession> sessions)
    {
        var filter = NoticeFilter;
        var terms = filter.Terms;
        _searchTerms = terms;
        sessions = PageSessions();
        _conversations.Clear(); _sessionsUnread.Clear();
        var heads = new List<Notice>();
        foreach (var notice in center.Hub.Notices)
        {
            if (SessionOfHook(notice, sessions) is { } session)
            {
                string sessionKey = SessionNoticeKey(session);
                var was = _sessionsUnread.GetValueOrDefault(sessionKey);
                _sessionsUnread[sessionKey] = (was.Listed || _freshNotices.Contains(notice.Id), was.Fresh || Fresh(notice));
                continue;
            }
            if (!NoticePageFocus.Listed(notice, filter, _freshNotices, terms)) continue;
            string key = Conversation(notice);
            bool fresh = Fresh(notice);
            if (_conversations.TryGetValue(key, out var seen)) { _conversations[key] = (seen.Count + 1, seen.Fresh || fresh); continue; }
            _conversations[key] = (1, fresh);
            heads.Add(notice);
        }
        return WithSessions(heads, filter, terms, sessions);
    }

    private (int Count, bool Fresh) ConversationOf(Notice notice)
        => IsSession(notice) ? (1, _sessionsUnread.GetValueOrDefault(notice.Id).Fresh)
            : _conversations.TryGetValue(Conversation(notice), out var found) ? found : (1, Fresh(notice));

    private readonly Dictionary<string, (bool Listed, bool Fresh)> _sessionsUnread = new(StringComparer.Ordinal);

    private Notice? FocusedNotice(NoticeCenter center)
    {
        var notices = center.Hub.Notices;
        var sessions = PageSessions();
        if (notices.Count == 0 && sessions.Count == 0) return null;
        var now = DateTimeOffset.UtcNow;
        Notice Shown(Notice notice) => SessionOfHook(notice, sessions) is { } session ? SessionNotice(session) : notice;
        if (notices.FirstOrDefault(n => n.Call && n.SourcePresent && now - n.ReceivedAt < CallFocus) is { } call) return call;
        if (_noticeFocus is not null)
        {
            if (sessions.TryGetValue(_noticeFocus, out var pickedSession)) return SessionNotice(pickedSession);
            if (notices.FirstOrDefault(n => n.Id == _noticeFocus) is { } picked) return Shown(picked);
        }
        if (notices.FirstOrDefault(n => n.Awaited && center.Awaits(n)) is { } waiting) return Shown(waiting);
        var newestSession = sessions.Values.Where(s => _noticeFamily != NoticeFamily.Agents || ShownRank(s)).OrderBy(s => _noticeFamily == NoticeFamily.Agents ? SessionRank(s) : 0).ThenByDescending(s => s.UpdatedAt).FirstOrDefault();
        var newest = notices.FirstOrDefault(n => SessionOfHook(n, sessions) is null);
        if (newestSession is not null && (newest is null || _noticeFamily == NoticeFamily.Agents || newestSession.UpdatedAt > newest.ReceivedAt)) return SessionNotice(newestSession);
        return newest ?? (notices.Count > 0 ? notices[0] : null);
    }

    private void RenderNotices(bool fresh = false)
    {
        if (CurrentPage != PanelPage.Notices) return;
        _noticesPrebuilt = false; _noticesStale = false; _listAtFocus = false; _scrollToFocusPending = false;
        fresh |= NoticesContent.Visibility != Visibility.Visible;
        if (fresh) ResetSessionPlaces();
        if (fresh && _expanded && !_preview && Animates)
            _noticeRowsAt = Environment.TickCount64 + Math.Max(PanelMotion.Reshape, PanelMotion.Length(Settings.AnimationDuration, closing: false, keyboard: false));
        SubscribeNotices();
        RefreshStatus();
        ShowPageContent(PanelPage.Notices);
        ModelToolbar.Visibility = Visibility.Collapsed; ApplicationPages.Visibility = Visibility.Collapsed; ClockLabel.Visibility = Visibility.Visible;
        ApplyPageHeader(PanelHeader.ForPanel(ContentCanvas.Height));
        double offset = fresh ? 0 : _pageScroll?.VerticalOffset ?? 0;
        double holdHeight = fresh ? 0 : (_pageScroll?.Content as FrameworkElement)?.ActualHeight ?? 0;
        string? refocus = NoticesContent.IsKeyboardFocusWithin ? _focusedNotice : null;
        NoticesContent.Children.Clear(); NoticesContent.ColumnDefinitions.Clear();
        ClearNoticeColumns();
        if (fresh) _pageListed = [];
        NoticesContent.Margin = PageMargin;
        var center = _app.Notices;
        var now = DateTimeOffset.UtcNow;
        SettleFamily(center);
        var focus = FocusedNotice(center);
        _pageKey = NoticePageKey(center, focus); _noticeLayout = NoticeLayout();
        _rowsFocus = focus;
        MarkReadOnPage(center, focus);
        KeepNoticeForm(focus);
        _focusKey = FocusKey(focus, now);
        RenderNoticeToolbar();
        if (focus is null) { NoticesContent.Children.Add(_pageEmpty = Empty(center)); WatchPageLive(); return; }
        AddNoticeColumns();
        var left = FocusColumn(focus, center, now);
        bool covered = NoticeFormOpen(focus) && FocusColumnWidth() < EditorColumn;
        if (covered) { Grid.SetColumnSpan(left, 2); Panel.SetZIndex(left, 5); }
        NoticesContent.Children.Add(left);
        var right = ListColumn(center, focus, now, refocus, offset > 0, holdHeight);
        Grid.SetColumn(right, 1);
        if (covered) right.Visibility = Visibility.Hidden;
        NoticesContent.Children.Add(right);
        if (offset > 0 && _pageScroll is { } scroll) { scroll.UpdateLayout(); scroll.ScrollToVerticalOffset(offset); }
        if (refocus is not null && _pageRows.FirstOrDefault(r => r.Notice.Id == refocus).Row is { } focused)
            Dispatcher.BeginInvoke(() => focused.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        WatchPageLive();
        if (fresh && (_expanded || _preview))
        {
            string? conversation = _rowsFocus is { } shown ? Conversation(shown) : null;
            if (_pageRows.Any(r => Conversation(r.Notice) == conversation)) ScrollListToFocus();
            else _scrollToFocusPending = conversation is not null;
        }
    }

    private void MarkReadOnPage(NoticeCenter center, Notice? focus, bool onScreen = false)
    {
        if (focus is null || _freshNotices.Count == 0 && center.Hub.UnviewedCount == 0) return;
        if (_keptUnread is { } kept) { if (Conversation(focus) == kept) return; _keptUnread = null; }
        onScreen |= _expanded && !_preview && CurrentPage == PanelPage.Notices;
        string conversation = Conversation(focus);
        var sessions = IsSession(focus) ? PageSessions() : null;
        bool Member(Notice notice) => sessions is null ? Conversation(notice) == conversation
            : SessionOfHook(notice, sessions) is { } session && SessionNoticeKey(session) == focus.Id;
        List<string>? read = null;
        foreach (var notice in center.Hub.Notices)
        {
            if (!Member(notice)) continue;
            if (_freshNotices.Contains(notice.Id)) _readOnPage[notice.Id] = notice.ReceivedAt;
            if (onScreen && !notice.Viewed) (read ??= []).Add(notice.Id);
        }
        if (read is not null) center.Hub.MarkViewed(read);
    }

    private void ShowUnreadOnly()
    {
        if (_readOnPage.Count > 0)
        {
            var read = _app.Notices.Hub.Notices.Where(ReadOnPage).Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
            _freshNotices = _freshNotices.Where(id => !read.Contains(id)).ToHashSet();
            _readOnPage.Clear();
        }
        NoticeUnread = true;
        RenderNotices();
    }

    private ScrollViewer? _pageScroll;
    private const double FadeHeight = 36, WordsFadeHeight = 18, NoticeListGap = 10;
    private const double FocusMinimum = 170, ListMinimum = 228;

    private string FocusKey(Notice? notice, DateTimeOffset now) => notice is null ? "" : string.Join('\u0001', notice.Id, notice.Revision,
        notice.Progress, NoticeClock.IsLive(notice.Timing, now), _app.Notices.CanOpen(notice), AgendaKey(notice),
        IsSession(notice) && SessionOf(notice) is { } session ? SessionMeta(session, now) : "");

    private FrameworkElement FocusColumn(Notice notice, NoticeCenter center, DateTimeOffset now, bool allWords = false, EdgeBar.Core.Agents.AgentSession? asSession = null)
    {
        if (asSession is null) _focusTimes.Clear();
        if (asSession is null && IsSession(notice) && SessionOf(notice) is { } session) return SessionColumn(notice, session, center, now, allWords);
        _focusScroll = null;
        if (asSession is null && NoticeFormColumn(notice, out _) is { } editor) return editor;
        var accent = PanelTheme.Readable(center.Icons.AccentFor(notice, Settings.NoticeRule(notice.AppKey)));
        _focusWords.Clear();
        var column = new Grid { Margin = new Thickness(0, 4, 20, 0), ClipToBounds = false };
        var glow = new Border
        {
            Height = 300, Margin = new Thickness(-60, -64, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false
        };
        PaintGlow(glow, notice);
        _focusGlow = (glow, notice);
        column.Children.Add(glow);
        var stack = new DockPanel { LastChildFill = true };
        column.Children.Add(stack);

        string conversation = Conversation(notice);
        var group = center.Hub.Notices.Where(n => Conversation(n) == conversation).ToList();
        var meta = new DockPanel { Height = 20 };
        DockPanel.SetDock(meta, System.Windows.Controls.Dock.Top); stack.Children.Add(meta);
        var (status, color) = asSession is not null ? SessionWord(asSession) : StatusOf(notice, center);
        if (color is not null) meta.Children.Add(DotWords(status, 12, 20, color, color, 6, FontWeights.SemiBold));
        else meta.Children.Add(UI.Fixed(status, 12, 20, UI.Secondary, FontWeights.SemiBold));
        string merged = group.Count > 1 ? Loc.S("mainwindow_notices.merged", group.Count) : "";
        string aside = asSession is not null ? SessionMeta(asSession, now)
            : !ShownPresent(notice) ? Loc.S("mainwindow_notices.closed_at_the_source") + (merged.Length > 0 ? " · " + merged : "")
            : merged.Length > 0 ? merged : NoticeText.OriginName(notice.Origin, notice.Distro);
        var asideText = UI.Fixed(aside, 11.5, 20, UI.Tertiary); asideText.HorizontalAlignment = HorizontalAlignment.Right;
        meta.Children.Add(asideText);

        var hero = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition());
        DockPanel.SetDock(hero, System.Windows.Controls.Dock.Top); stack.Children.Add(hero);
        var plate = NoticePlate(notice, 56);
        var cover = new Viewbox { Width = 56, Height = 56, Stretch = Stretch.Uniform, Child = plate };
        var coverBox = new Border { Child = cover, VerticalAlignment = VerticalAlignment.Center };
        hero.Children.Add(coverBox);
        hero.Background = Brushes.Transparent;
        Func<Task>? openFromIcon = center.CanOpen(notice) ? () => OpenFromPage(notice)
            : !AgendaReminders.Owns(notice) && PageMainAction(notice, center) is { Kind: NoticeActionKind.Open } mailbox ? async () => { await center.RunAsync(notice, mailbox); RenderNotices(); } : null;
        if (openFromIcon is not null)
        {
            coverBox.Background = Brushes.Transparent; coverBox.Cursor = Cursors.Hand;
            coverBox.MouseLeftButtonUp += (_, e) => { e.Handled = true; _ = openFromIcon(); };
        }
        var who = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(who, 1); hero.Children.Add(who);
        string SourceWords(DateTimeOffset at) => notice.AppName + (notice.Context.Length > 0 ? " · " + notice.Context : "") + " · " + NoticeText.Relative(notice.ReceivedAt, at);
        var source = SelectableWords(asSession is not null ? asSession.Name + (asSession.Project.Length > 0 ? " · " + asSession.Project : "") : SourceWords(now), 12, 17, UI.Secondary, line: true);
        who.Children.Add(TrimmedLine(source));
        if (asSession is null) _focusTimes.Add(at => { if (SourceWords(at) is var words && source.Text != words) source.Text = words; });
        var shown = NoticeCodes.Words(notice, Settings.CodesHidden);
        var title = SelectableWords(asSession?.Shown ?? (shown.Title.Length > 0 ? shown.Title : notice.AppName), 19, 25, UI.Primary, line: true, FontWeights.SemiBold);
        title.Margin = new Thickness(0, 2, 0, 0);
        if (asSession is null && shown.HasCode && notice.Title.Length > 0) AutomationProperties.SetName(title, shown.SpokenTitle);
        who.Children.Add(TrimmedLine(title));
        string context = asSession is not null ? shown.Title : "";
        Grid? contextLine = null;
        if (context.Length > 0) { var ctx = SelectableWords(context, 12, 17, UI.Tertiary, line: true); ctx.Margin = new Thickness(0, 2, 0, 0); contextLine = TrimmedLine(ctx); who.Children.Add(contextLine); }
        hero.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            bool narrow = e.NewSize.Width < HeroNarrow;
            cover.Width = cover.Height = narrow ? 40 : 56;
            who.Margin = new Thickness(narrow ? 10 : 14, 0, 0, 0);
        };
        if (contextLine is not null && contextLine.Children[1] is FitLineBox whole)
            who.SizeChanged += (_, e) =>
            {
                if (e.WidthChanged) contextLine.Visibility = whole.Natural <= e.NewSize.Width ? Visibility.Visible : Visibility.Collapsed;
            };

        TextBox? mailBody = null;
        string? MailText() => mailBody?.Text;
        var buttons = FocusButtons(notice, center, asSession, MailText);
        DockPanel.SetDock(buttons, System.Windows.Controls.Dock.Bottom); stack.Children.Add(buttons);
        if (QuestionFormFor(notice, center) is { } questions) { stack.Children.Add(questions); return column; }
        if (asSession is null && NoticeAgendaStrip(notice) is { } strip) { DockPanel.SetDock(strip, System.Windows.Controls.Dock.Bottom); stack.Children.Add(strip); }

        var words = new ViewportStack { Margin = new Thickness(0, 0, 0, WordsFadeHeight) };
        if (NoticeTimeLine(notice, now) is { } timeLine) { timeLine.FontSize = 13; timeLine.FontWeight = FontWeights.SemiBold; timeLine.Margin = new Thickness(0, 0, 0, 4); words.Children.Add(timeLine); }
        if (notice.Body.Length > 0)
        {
            var body = SelectableWords(shown.Body, group.Count > 1 ? 14 : 13, group.Count > 1 ? 22 : 21, UI.Primary, line: false);
            if (shown.HasCode) AutomationProperties.SetName(body, shown.SpokenBody);
            if (group.Count > 1)
            {
                var newest = new DockPanel();
                var when = UI.Fixed(NoticeText.Relative(notice.ReceivedAt, now), 11, 22, UI.Tertiary);
                DockPanel.SetDock(when, System.Windows.Controls.Dock.Right); when.Margin = new Thickness(8, 0, 0, 0); when.VerticalAlignment = VerticalAlignment.Top;
                newest.Children.Add(when);
                _focusTimes.Add(at => SetTime(when, notice, at));
                newest.Children.Add(body);
                words.Children.Add(newest);
            }
            else
            {
                words.Children.Add(body);
                if (!_preview && _app.Mail?.BodyReader(notice) is { } read)
                {
                    mailBody = body;
                    BindMailBody(column, words, body, notice, read, Settings.CodesHidden);
                }
            }
        }
        if (notice.Code.Length > 0) words.Children.Add(NoticeCodeBlock(notice.Code));
        if (notice.Progress is { } progress) words.Children.Add(ProgressTrack(progress, accent));
        if (group.Count > 1)
        {
            words.Children.Add(new Border { Height = 1, Background = UI.Brush(UI.Hairline), Margin = new Thickness(0, 8, 0, 2) });
            var others = group.Where(n => !ReferenceEquals(n, notice)).Take(20).ToList();
            _wordBatches = new RowBatches<Notice>(others, (_, other) => AddOtherWords(words, other, now),
                PostNoticeRows, OtherWordsBatch);
            _wordBatches.Start(allWords ? others.Count : InitialOtherWords);
        }
        var scroll = new ScrollViewer { Content = words, Margin = new Thickness(0, 14, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, PanningMode = PanningMode.VerticalOnly,
            Background = Brushes.Transparent };
        _focusScroll = PassWheel(scroll);
        void OfferCopy(object sender, MouseButtonEventArgs e)
        {
            string selected = WordsBox(e.OriginalSource) is { SelectionLength: > 0 } picked ? picked.SelectedText : "";
            var text = MailText() ?? CopyText(notice, group.Count > 0 ? group : [notice]);
            if (selected.Length == 0 && text is not { Length: > 0 }) return;
            e.Handled = true;
            var menu = NewMenu();
            if (selected.Length > 0) menu.Items.Add(Item(Loc.S("mainwindow_notices.copy_selection"), () => CopyWords(selected)));
            if (text is { Length: > 0 }) menu.Items.Add(Item(Loc.S("mainwindow_noticerowmenu.copy_text"), () => CopyWords(text)));
            if (shown.Title.Length > 0) menu.Items.Add(Item(Loc.S("mainwindow_notices.copy_title"), () => CopyWords(shown.Title)));
            OpenMenu(menu, (FrameworkElement)sender, atPointer: true);
        }
        scroll.AddHandler(MouseRightButtonUpEvent, new MouseButtonEventHandler(OfferCopy), true);
        hero.AddHandler(MouseRightButtonUpEvent, new MouseButtonEventHandler(OfferCopy), true);
        NoticeFade.Foot(scroll, WordsFadeHeight);
        stack.Children.Add(scroll);
        return column;
    }

    private const int InitialOtherWords = 4, OtherWordsBatch = 3;
    private ScrollViewer? _focusScroll;
    private RowBatches<Notice>? _wordBatches;

    private static void BindMailBody(FrameworkElement column, Panel words, TextBox body, Notice notice, Func<CancellationToken, Task<string?>> read, bool hideCodes)
    {
        var status = UI.Text("", 12, UI.Secondary);
        words.Children.Add(status);
        CancellationTokenSource? pending = null;
        bool complete = false;
        async void ReadWhenVisible(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (!column.IsVisible)
            {
                pending?.Cancel();
                pending = null;
                return;
            }
            if (complete || pending is not null) return;
            using var request = new CancellationTokenSource();
            pending = request;
            status.Text = Loc.S("mainwindow_notices.loading_full_message");
            try
            {
                string? text = await read(request.Token);
                if (request.IsCancellationRequested) return;
                if (text is null)
                {
                    status.Text = Loc.S("mainwindow_notices.message_no_longer_in_the_inbox");
                    return;
                }
                if (string.IsNullOrWhiteSpace(text))
                {
                    status.Text = Loc.S("mainwindow_notices.this_message_has_no_text_body");
                    complete = true;
                    return;
                }
                string subject = notice.Body.Split('\n', 2)[0];
                string full = subject + "\n" + text;
                var masked = hideCodes ? NoticeCodes.Words(notice.Title, full) : null;
                body.Text = masked?.Body ?? full;
                body.FlowDirection = NoticeText.RightToLeft(body.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                AutomationProperties.SetName(body, masked?.HasCode == true ? masked.SpokenBody : "");
                status.Visibility = Visibility.Collapsed;
                complete = true;
            }
            catch (Exception) when (request.IsCancellationRequested) { }
            catch (Exception)
            {
                status.Text = Loc.S("mainwindow_notices.could_not_load_the_full_message");
            }
            finally { if (ReferenceEquals(pending, request)) pending = null; }
        }
        column.IsVisibleChanged += ReadWhenVisible;
    }

    private void AddOtherWords(Panel words, Notice other, DateTimeOffset now)
    {
        var otherWords = NoticeCodes.Words(other, Settings.CodesHidden);
        if (otherWords.Body.Length == 0) return;
        var line = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var when = UI.Fixed(NoticeText.Relative(other.ReceivedAt, now), 11, 20, UI.Tertiary);
        DockPanel.SetDock(when, System.Windows.Controls.Dock.Right); when.Margin = new Thickness(8, 0, 0, 0); when.VerticalAlignment = VerticalAlignment.Top;
        line.Children.Add(when);
        _focusTimes.Add(at => SetTime(when, other, at));
        var text = SelectableWords(otherWords.Body, 13, 20, UI.Secondary, line: false);
        if (otherWords.HasCode) AutomationProperties.SetName(text, otherWords.SpokenBody);
        line.Children.Add(text);
        words.Children.Add(line);
    }

    private TextBox SelectableWords(string text, double size, double lineHeight, string color, bool line, FontWeight? weight = null)
    {
        var box = new TextBox
        {
            Style = (Style)FindResource("PanelSelectableText"), Text = text, FontFamily = UI.PanelFont, FontSize = size, FontWeight = weight ?? FontWeights.Normal,
            Foreground = UI.Brush(color), TextWrapping = line ? TextWrapping.NoWrap : TextWrapping.Wrap,
            FlowDirection = NoticeText.RightToLeft(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
        };
        TextBlock.SetLineHeight(box, lineHeight); TextBlock.SetLineStackingStrategy(box, LineStackingStrategy.BlockLineHeight);
        if (line) { box.Height = lineHeight; box.VerticalContentAlignment = VerticalAlignment.Center; }
        box.PreviewMouseLeftButtonDown += (_, _) => TakeKeyboardForWords();
        WatchWords(box);
        return box;
    }

    private void WatchWords(TextBox box)
    {
        _focusWords.Add(box);
        if (_wordsPressWatched) return;
        _wordsPressWatched = true;
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            var pressed = WordsBox(e.OriginalSource);
            foreach (var other in _focusWords) if (!ReferenceEquals(other, pressed) && other.SelectionLength > 0) other.Select(0, 0);
        };
    }
    private bool _wordsPressWatched;

    private const double HeroNarrow = 260;

    private static Grid TrimmedLine(TextBox box)
    {
        var shown = new BrowserLabel
        {
            Text = box.Text, FontFamily = box.FontFamily, FontSize = box.FontSize, FontWeight = box.FontWeight, Foreground = box.Foreground, FlowDirection = box.FlowDirection,
            TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top,
            LineHeight = TextBlock.GetLineHeight(box), LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Opacity = 0
        };
        var fit = new FitLineBox { Child = shown, IsHitTestVisible = false };
        var host = new Grid { Margin = box.Margin, Children = { box, fit } };
        box.Margin = new Thickness(0);
        bool pressed = false, placed = false;
        void Update()
        {
            if ((!placed || box.FlowDirection == FlowDirection.RightToLeft) && box.IsLoaded && box.Text.Length > 0
                && box.GetRectFromCharacterIndex(0) is { IsEmpty: false } first && double.IsFinite(first.Left) && double.IsFinite(first.Top))
            {
                var margin = new Thickness(first.Left, first.Top, first.Left, -first.Top);
                if (shown.Margin != margin) shown.Margin = margin;
                placed = true;
            }
            bool trimmed = !pressed && box.SelectionLength == 0 && !box.IsKeyboardFocusWithin && fit.Cut;
            if (trimmed && shown.Opacity == 0) box.ScrollToHome();
            shown.Opacity = trimmed ? 1 : 0;
            box.Opacity = trimmed ? 0 : 1;
        }
        host.SizeChanged += (_, _) => host.Dispatcher.BeginInvoke(Update, System.Windows.Threading.DispatcherPriority.Loaded);
        box.PreviewMouseLeftButtonDown += (_, _) => { pressed = true; Update(); };
        box.PreviewMouseLeftButtonUp += (_, _) => { pressed = false; Update(); };
        box.LostMouseCapture += (_, _) => { pressed = false; Update(); };
        box.SelectionChanged += (_, _) => { if (!pressed) Update(); };
        box.LostKeyboardFocus += (_, _) => Update();
        box.TextChanged += (_, _) =>
        {
            shown.Text = box.Text; fit.Reset(); placed = false;
            host.Dispatcher.BeginInvoke(Update, System.Windows.Threading.DispatcherPriority.Loaded);
        };
        return host;
    }

    private readonly List<TextBox> _focusWords = [];

    private void TakeKeyboardForWords()
    {
        if (IsActive || !PanelTakesKeyboard) return;
#if ENABLE_CLIPBOARD
        if (PanelKeys.Take()) _app.Shelf.TypingTarget = PanelKeys.Previous;
#else
        PanelKeys.Take();
#endif
    }

    private static TextBox? WordsBox(object? source)
    {
        for (var element = source as DependencyObject; element is not null; element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
            if (element is TextBox box) return box;
        return null;
    }

    private static bool ShownPresent(Notice notice) => notice.SourcePresent || notice.Origin == NoticeOrigin.Test;

    private static (string Text, string? Color) StatusOf(Notice notice, NoticeCenter center)
    {
        if (notice.Call) return (Loc.S("mainwindow_notices.incoming_call"), CallColor);
        if (WaitingStatus(notice) is { } waiting) return waiting;
        if (notice.Category == NoticeCategory.Error) return (NoticeText.CategoryName(notice.Category), PanelTheme.Hex("danger"));
        if (notice.Category == NoticeCategory.Warning) return (NoticeText.CategoryName(notice.Category), WaitColor);
        bool latest = center.Hub.Notices.Count > 0 && ReferenceEquals(center.Hub.Notices[0], notice);
        return (latest ? Loc.S("mainwindow_notices.latest") : Loc.S("common.notice"), null);
    }

    private static FrameworkElement ProgressTrack(double progress, Color accent)
    {
        double done = Math.Clamp(progress, 0, 1);
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var label = UI.Fixed(Loc.T($"{done:P0}", $"{done:P0}"), 11, 16, UI.Tertiary); DockPanel.SetDock(label, System.Windows.Controls.Dock.Right); label.Margin = new Thickness(10, 0, 0, 0);
        row.Children.Add(label);
        var track = new Grid { Height = 3, VerticalAlignment = VerticalAlignment.Center };
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(done, GridUnitType.Star), MinWidth = 3 });
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - done, GridUnitType.Star) });
        var rail = new Border { Background = UI.Brush(UI.Track), CornerRadius = new CornerRadius(1.5) }; Grid.SetColumnSpan(rail, 2);
        track.Children.Add(rail);
        track.Children.Add(new Border { Background = new SolidColorBrush(accent), CornerRadius = new CornerRadius(1.5) });
        row.Children.Add(track);
        AutomationProperties.SetName(row, Loc.S("mainwindow_notices.progress", done));
        return row;
    }

    private FrameworkElement FocusButtons(Notice notice, NoticeCenter center, EdgeBar.Core.Agents.AgentSession? asSession, Func<string?> mailText)
    {
        var row = new NoticeButtons { Margin = new Thickness(0, 12, 0, 0) };
        var flow = row.Children;
        if (asSession is not null)
        {
            flow.Add(SessionDeleteButton(asSession, center));
            flow.Add(TurnsButton(asSession));
        }
        else
        {
            string conversation = Conversation(notice);
            var members = center.Hub.Notices.Where(n => Conversation(n) == conversation).ToList();
            string deleteName = members.Count > 1 ? Loc.S("mainwindow_noticerowmenu.delete_this_conversation_s_notices", members.Count) : Loc.S("mainwindow_noticerowmenu.delete_this_notice");
            var delete = PillButton("", deleteName, () => { foreach (var member in members) center.Delete(member); _noticeFocus = null; RenderNotices(); });
            ((Border)delete.Content).Child = new BrowserLabel { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13, Foreground = UI.Brush(UI.Primary), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            ((Border)delete.Content).Padding = new Thickness(0); delete.Width = 32; delete.ToolTip = deleteName;
            flow.Add(delete);
            if (CopyText(notice, members) is { Length: > 0 } text)
            {
                string copyName = Loc.S("mainwindow_noticerowmenu.copy_text");
                Button? copyAll = null;
                copyAll = GlyphPill("", copyName, () => SayCopied(copyAll!, CopyWords(mailText() ?? text), copyName));
                flow.Add(copyAll);
                row.Optional = copyAll;
            }
            foreach (var add in NoticeAddButtons(notice)) flow.Add(add);
        }
        var own = center.Buttons(notice).Take(NoticeIntake.ButtonLimit(notice.ReplaceKey)).ToList();
        var mainAction = PageMainAction(notice, center);
        var choices = EdgeBar.Core.Agents.AgentKeys.Ask(notice.ReplaceKey) is not null && !AgendaReminders.Owns(notice)
            ? own.Where(action => !ReferenceEquals(action, mainAction)).Skip(1).ToList() : [];
        foreach (var action in own.Where(action => !choices.Contains(action)).OrderBy(action => ReferenceEquals(action, mainAction)))
        {
            bool main = ReferenceEquals(action, mainAction);
            if (main && choices.Count > 0) flow.Add(MoreChoices(notice, center, choices));
            if (AgendaReminders.Owns(notice)) { flow.Add(ReminderButton(notice, action, main)); if (main) row.MainLast = true; continue; }
            var button = PillButton(action.Label, action.Label, async () => { await center.RunAsync(notice, action); RenderNotices(); }, primary: main);
            flow.Add(button);
            if (!main) continue;
            row.MainLast = true;
            if (action.Kind == NoticeActionKind.Open) CompactToOpenIcon(row, button, action.Label);
        }
        foreach (var action in center.TimeActions(notice).Take(2))
            flow.Add(PillButton(action.Label, action.Label, () => { center.TimeAction(notice, action.Key); RenderNotices(); }));
        if (center.CanOpen(notice))
        {
            string open = Loc.S("mainwindow_noticerowmenu.open_app");
            var main = PillButton(open, open, () => _ = OpenFromPage(notice), primary: true);
            row.MainLast = true;
            CompactToOpenIcon(row, main, open);
            flow.Add(main);
        }
        foreach (var button in flow.OfType<FrameworkElement>()) button.Margin = new Thickness(0);
        return row;
    }

    private Button MoreChoices(Notice notice, NoticeCenter center, List<NoticeAction> choices)
    {
        string name = Loc.S("mainwindow_notices.more");
        Button? more = null;
        more = PillButton(name, Loc.S("mainwindow_notices.more_ways_to_answer"), () =>
        {
            var menu = NewMenu();
            foreach (var action in choices) menu.Items.Add(Item(action.Label, async () => { await center.RunAsync(notice, action); RenderNotices(); }));
            OpenMenu(menu, more!);
        });
        return more;
    }

    private static NoticeAction? PageMainAction(Notice notice, NoticeCenter center)
    {
        if (center.CanOpen(notice)) return null;
        var own = center.Buttons(notice).Take(NoticeIntake.ButtonLimit(notice.ReplaceKey)).ToList();
        return own.FirstOrDefault(action => action.Primary) ?? own.FirstOrDefault(action => action.Kind == NoticeActionKind.Open);
    }

    private static void CompactToOpenIcon(NoticeButtons row, Button main, string name)
    {
        var face = (Border)main.Content;
        var words = face.Child;
        var icon = AgendaDraw.Icon(OpenIcon, 14, PanelTheme.Hex("surface"));
        icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center;
        row.CompactMain = compact =>
        {
            face.Child = compact ? icon : words;
            face.Padding = compact ? new Thickness(0) : new Thickness(16, 0, 16, 0);
            main.Width = compact ? 32 : double.NaN;
            main.ToolTip = compact ? name : null;
        };
    }

    private const string OpenIcon = "M14 4h6v6M20 4l-8.5 8.5M18 14v4.5a1.5 1.5 0 0 1-1.5 1.5h-11A1.5 1.5 0 0 1 4 18.5v-11A1.5 1.5 0 0 1 5.5 6H10";

    private Button ReminderButton(Notice notice, NoticeAction action, bool main)
    {
        if (action.Key != AgendaReminders.SnoozeAction)
            return PillButton(action.Label, action.Label, () => { AgendaReminderAction(notice, action.Key); RenderNotices(); }, primary: main);
        Button? button = null;
        button = PillButton(Loc.S("mainwindow_notices.remind_later"), Loc.S("mainwindow_notices.remind_later"), () =>
        {
            var menu = NewMenu();
            void Later(TimeSpan delay, DateTime? at = null) { AgendaReminderAction(notice, action.Key, delay, at); RenderNotices(); }
            menu.Items.Add(Item(Loc.S("mainwindow_notices.in_5_minutes"), () => Later(TimeSpan.FromMinutes(5))));
            menu.Items.Add(Item(Loc.S("mainwindow_notices.in_10_minutes"), () => Later(TimeSpan.FromMinutes(10))));
            if (notice.Timing?.StartsAt is { } start && start - DateTimeOffset.Now > TimeSpan.FromMinutes(1))
                menu.Items.Add(Item(Loc.S("mainwindow_notices.at_the_start"), () => Later(TimeSpan.Zero, start.LocalDateTime)));
            OpenMenu(menu, button!);
        }, primary: main);
        return button;
    }

    private static Button GlyphPill(string glyph, string name, Action click)
    {
        var button = PillButton("", name, click);
        var face = (Border)button.Content;
        face.Child = new BrowserLabel { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13, Foreground = UI.Brush(UI.Primary), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        face.Padding = new Thickness(0); button.Width = 32; button.ToolTip = name;
        return button;
    }

    private string CopyText(Notice notice, IReadOnlyList<Notice> group)
    {
        var lines = group.Where(n => n.Body.Length > 0).OrderBy(n => n.ReceivedAt).Select(n => NoticeCodes.Words(n, Settings.CodesHidden).Body).ToList();
        if (lines.Count == 0) lines.Add(NoticeCodes.Words(notice, Settings.CodesHidden).Title);
        return string.Join(Environment.NewLine, lines);
    }

    private static bool CopyWords(string text)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try { Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, text), true); return true; }
            catch (System.Runtime.InteropServices.ExternalException) { Thread.Sleep(30); }
        }
        return false;
    }

    private static void SayCopied(Button button, bool done, string name)
    {
        string said = done ? Loc.S("common.copied") : Loc.S("mainwindow_notices.copy_failed_click_again");
        button.ToolTip = said; AutomationProperties.SetName(button, said);
        if (((Border)button.Content).Child is TextBlock glyph) glyph.Text = done ? "" : "";
        var back = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        back.Tick += (_, _) => { back.Stop(); button.ToolTip = name; AutomationProperties.SetName(button, name); if (((Border)button.Content).Child is TextBlock block) block.Text = ""; };
        back.Start();
    }

    private static void CopyCode(Button button, string text, string label)
    {
        bool done = NoticeCodeClipboard.Copy(text);
        string said = done ? Loc.S("common.copied") : Loc.S("mainwindow_notices.copy_failed_click_again");
        void Say(string words) { if (((Border)button.Content).Child is TextBlock block) block.Text = words; AutomationProperties.SetName(button, words); }
        Say(said);
        var back = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        back.Tick += (_, _) => { back.Stop(); Say(label); };
        back.Start();
    }

    private static void Feel(Button button, Action<bool, bool> paint)
    {
        bool over = false, down = false;
        button.MouseEnter += (_, _) => paint(over = true, down);
        button.MouseLeave += (_, _) => paint(over = false, down = false);
        button.PreviewMouseLeftButtonDown += (_, _) => paint(over, down = true);
        button.PreviewMouseLeftButtonUp += (_, _) => paint(over, down = false);
    }

    private static Button PillButton(string text, string name, Action click, bool primary = false, string? fill = null)
    {
        string rest = fill ?? (primary ? UI.Primary : UI.Fill);
        bool solid = primary || fill is not null;
        var face = new Border { CornerRadius = new CornerRadius(PanelTheme.Corner(16)), Background = UI.Brush(rest), Padding = new Thickness(16, 0, 16, 0), Height = 32 };
        var label = AgendaDraw.Label(text, 12.5, solid ? PanelTheme.Hex("surface") : UI.Primary, FontWeights.SemiBold);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        face.Child = label;
        label.FitHeight(face, 32);
        var button = new Button { Content = face, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 8, 0), FocusVisualStyle = (Style)Application.Current.FindResource("PanelPillKeyboardFocus"), Template = NoticeButtonTemplate };
        if (primary) button.Margin = new Thickness(0);
        Feel(button, (over, down) =>
        {
            if (solid) face.Opacity = down ? .76 : over ? .88 : 1;
            else face.Background = UI.Brush(down ? PanelTheme.Hex("pressed") : over ? UI.FillSelected : rest);
        });
        button.Click += (_, _) => click();
        AutomationProperties.SetName(button, name);
        return button;
    }

    private void ClearNoticeColumns()
    {
        _waitingPlates.Clear(); _focusGlow = null; _focusTimes.Clear(); _focusWords.Clear(); _focusScroll = null;
        _refreshAllRead = null; _liveRows.Clear(); _pageRows.Clear(); _pageEmpty = null; _pageScroll = null;
        _noticeBatches?.Cancel(); _noticeBatches = null;
        _wordBatches?.Cancel(); _wordBatches = null;
    }

    private const int InitialNoticeRows = 8, NoticeBatchSize = 3;
    private RowBatches<Notice>? _noticeBatches;

    private long _noticeRowsAt;

    private void PostNoticeRows(Action pass)
    {
        long wait = _noticeRowsAt - Environment.TickCount64;
        if (wait <= 0) { Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, pass); return; }
        var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(wait) };
        timer.Tick += (_, _) => { timer.Stop(); pass(); };
        timer.Start();
    }

    private FrameworkElement ListColumn(NoticeCenter center, Notice focus, DateTimeOffset now, string? refocus, bool restoreScroll, double holdHeight = 0)
    {
        if (_turnsOf is { } turnsOf)
        {
            if (IsSession(focus) && focus.ReplaceKey == turnsOf && SessionOf(focus) is { } shownSession) { _pageListed = []; return TurnsColumn(shownSession, now); }
            _turnsOf = null; _turnShown = 0;
        }
        var column = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var border = new Border { BorderBrush = UI.Brush(UI.Hairline), BorderThickness = new Thickness(1, 0, 0, 0), Padding = new Thickness(ListPadding, 0, 0, 0), Child = new Grid { Children = { column, NoticeListDivider() } } };
        var head = new NoticeHead();
        DockPanel.SetDock(head, System.Windows.Controls.Dock.Top); column.Children.Add(head);
        var family = _noticeFamily;
        bool sessionsHead = family == NoticeFamily.Agents;
        head.Children.Add(UI.Fixed(sessionsHead ? Loc.S("mainwindow_notices.sessions") : Loc.S("common.notices"), 15, 20, UI.Primary, FontWeights.SemiBold));
        var listed = Listed(center, out var sessions);
        bool searching = _searchTerms.Count > 0;
        string label = NoticeFamilies.Label(family);
        string count;
        if (sessionsHead && !searching)
            count = Loc.T($"{sessions.Count} 个", Loc.Count(sessions.Count, "session", "sessions"));
        else if (searching)
        {
            int found = _conversations.Values.Sum(conversation => conversation.Count);
            count = family == NoticeFamily.All ? Loc.S("mainwindow_notices.found", found)
                : Loc.T(Inline(label).TrimStart() + $"中找到 {found} 条", $"{found} found in {label}");
        }
        else
        {
            int today = center.Hub.Notices.Count(n => Today(n) && NoticeFamilies.In(n, family) && SessionOfHook(n, sessions) is null)
                + (family is NoticeFamily.All or NoticeFamily.Agents ? sessions.Count : 0);
            count = Loc.S("mainwindow_notices.today", today);
        }
        if (center.Paused && center.Settings.NoticesPausedUntil is { } until) count += Loc.S("mainwindow_notices.paused_until", until.ToLocalTime());
        else if (center.Quiet) count += Loc.S("mainwindow_notices.quiet");
        if (_noticeSyncSaid is { } said) count = said;
        var countText = UI.Centered(count, 11.5, UI.Tertiary);
        countText.TextWrapping = TextWrapping.Wrap; countText.LineHeight = NoticeLines.CountLine; countText.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        head.Children.Add(countText);
        head.Children.Add(HeadTools(center, sessionsHead));
        if (sessionsHead && sessions.Count > 0) column.Children.Add(SessionSummary(sessions.Values));

        var list = new ViewportStack { Margin = new Thickness(0, 0, 0, FadeHeight) };
        KeyboardNavigation.SetDirectionalNavigation(list, KeyboardNavigationMode.Contained);
        var filter = NoticeFilter;
        if (_shownFilter != filter) { _shownFilter = filter; _noticeShown = NoticePageFocus.PageRows; _pageListed = []; }
        var rows = ShownRows(listed, focus, refocus);
        _moreNoticeRows = listed.Count > rows.Count;
        _pageListed = rows; _noticeShown = Math.Max(_noticeShown, rows.Count);
        int keyboardIndex = refocus is null ? -1 : rows.FindIndex(notice => notice.Id == refocus);
        string focusConversation = Conversation(focus);
        int focusIndex = !_expanded && !_preview ? rows.FindIndex(notice => Conversation(notice) == focusConversation) : -1;
        int first = restoreScroll ? rows.Count : Math.Min(rows.Count, Math.Max(InitialNoticeRows, Math.Max(keyboardIndex, focusIndex) + 1));
        RowBatches<Notice>? batches = null;
        batches = new RowBatches<Notice>(rows, (i, notice) => AddNoticeRow(list, i, notice, i < first ? now : DateTimeOffset.UtcNow),
            PostNoticeRows, NoticeBatchSize,
            () => { WatchPageLive(); if (batches is { Pending: false }) list.ClearValue(MinHeightProperty); });
        _noticeBatches = batches;
        batches.Start(first);
        if (holdHeight > 0 && batches.Pending) list.MinHeight = holdHeight;
        if (listed.Count == 0)
        {
            string nothing = searching ? NothingFound(family, label) : family == NoticeFamily.Agents && _sessionRank is { } rank ? NoSessionsIn(rank, NoticeUnread)
                : NoticeUnread ? (family == NoticeFamily.Agents ? Loc.S("mainwindow_noticeheadtools.no_unread_sessions") : Loc.S("mainwindow_noticeheadtools.no_unread_notices")) : NothingListed(family);
            var none = UI.Fixed(nothing, 12, 18, UI.Tertiary);
            none.TextTrimming = TextTrimming.CharacterEllipsis;
            none.Margin = new Thickness(8, 6, 0, 0); list.Children.Add(none);
            if (searching && family != NoticeFamily.All)
            {
                var everywhere = PageButton(Loc.S("mainwindow_notices.search_all_notices"), () => ChooseFamily(NoticeFamily.All));
                everywhere.HorizontalAlignment = HorizontalAlignment.Center; everywhere.Margin = new Thickness(0, 10, 0, 12);
                list.Children.Add(everywhere);
            }
        }
        list.GotKeyboardFocus += (_, e) =>
        {
            if (_pageRows.Count > 0 && _pageRows.Count == _pageListed.Count && e.NewFocus is DependencyObject on
                && (ReferenceEquals(on, _pageRows[^1].Row) || _pageRows[^1].Row.IsAncestorOf(on))) ShowMoreNotices();
        };
        var scroll = new ScrollViewer { Content = list, Margin = new Thickness(-8, sessionsHead ? 5 : NoticeListGap, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, PanningMode = PanningMode.VerticalOnly };
        _pageScroll = PassWheel(scroll);
        scroll.ScrollChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, scroll) && scroll.ViewportHeight > 0 && scroll.ScrollableHeight - scroll.VerticalOffset <= scroll.ViewportHeight) ShowMoreNotices();
        };
        NoticeFade.Rows(scroll, list, FadeHeight);
        column.Children.Add(scroll);
        return border;
    }

    private void AddNoticeRow(Panel list, int index, Notice notice, DateTimeOffset now)
    {
        bool selected = RowSelected(notice);
        var (row, select, retime) = Row(notice, now, selected);
        list.Children.Insert(index, row);
        _pageRows.Add((notice, notice.Revision, RowKey(notice, now), RowTime(notice, now), row, select, retime));
        if (selected && _scrollToFocusPending) { _scrollToFocusPending = false; ScrollListToFocus(); }
    }

    private bool _scrollToFocusPending;

    private Notice? _rowsFocus;
    private bool RowSelected(Notice notice) => _rowsFocus is { } focus && Conversation(notice) == Conversation(focus);

    private void PickNotice(Notice notice)
    {
        var center = _app.Notices;
        var before = FocusedNotice(center);
        if (_keptUnread is { } kept && Conversation(notice) == kept)
        {
            _keptUnread = null;
            _noticeFocus = notice.Id;
            RenderNotices();
            return;
        }
        bool inPlace = NoticesContent.Visibility == Visibility.Visible && _pageScroll is not null && NoticesContent.Children.Count == 2
            && _pageKey == NoticePageKey(center) && FitNoticeLayout();
        _noticeFocus = notice.Id;
        if (!inPlace) { RenderNotices(); return; }
        var focus = FocusedNotice(center);
        if (focus is null) { RenderNotices(); return; }
        if (ReferenceEquals(focus, before)) return;
        _noticesPrebuilt = false;
        var now = DateTimeOffset.UtcNow;
        MarkReadOnPage(center, focus);
        KeepNoticeForm(focus);
        SwapFocusColumn(focus, center, now, keepPlace: false);
        _rowsFocus = focus;
        Listed(center);
        for (int i = 0; i < _pageRows.Count; i++)
        {
            var (shown, revision, key, _, _, select, _) = _pageRows[i];
            if (shown.Revision == revision && RowKey(shown, now) == key) { select(RowSelected(shown)); RetimeRow(i, now); }
            else RebuildRow(i, now);
        }
        _pageKey = NoticePageKey(center);
        WatchPageLive();
        _refreshAllRead?.Invoke();
    }

    private static string NothingListed(NoticeFamily family) => family switch
    {
        NoticeFamily.Apps => Loc.S("mainwindow_notices.no_app_notices"),
        NoticeFamily.Agents => Loc.S("mainwindow_notices.no_agent_sessions"),
        NoticeFamily.Mail => Loc.S("mainwindow_notices.no_mail"),
        _ => Loc.S("mainwindow_notices.no_notices")
    };

    private string NothingFound(NoticeFamily family, string label)
    {
        string query = NoticeQuery.Trim();
        if (query.Length > 16) query = query[..(char.IsHighSurrogate(query[14]) ? 14 : 15)] + NoticeSearch.Ellipsis;
        return family == NoticeFamily.All ? Loc.S("mainwindow_notices.nothing_found_for", query)
            : Loc.T(Inline(label).TrimStart() + $"中没有找到“{query}”", $"Nothing found for “{query}” in {label}");
    }

    private static Button IconToggle(string glyph, string name, Action click)
    {
        var face = new Border { CornerRadius = new CornerRadius(6), Width = 24, Height = 20, Background = UI.Brush("Transparent") };
        face.Child = new BrowserLabel { Text = glyph, FontFamily = NoticeIconFont, FontSize = 12, Foreground = UI.Brush(UI.Secondary), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var button = new Button { Content = face, Cursor = Cursors.Hand, ToolTip = name, FocusVisualStyle = (Style)Application.Current.FindResource("PanelKeyboardFocus"), Template = NoticeButtonTemplate };
        Feel(button, (over, down) => face.Background = UI.Brush(down ? PanelTheme.Hex("pressed") : over ? PanelTheme.Hex("hover") : "Transparent"));
        button.Click += (_, _) => click();
        AutomationProperties.SetName(button, name);
        return button;
    }

    private NoticeEmptyPanel Empty(NoticeCenter center)
    {
        var bell = new Grid { Width = 36, Height = 36 };
        bell.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = UI.Brush(UI.Fill) });
        var glyph = new Viewbox
        {
            Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            Child = new Grid { Width = 16, Height = 16, Children = { new Path { Data = NoticesBell.Data, Stretch = Stretch.None, Stroke = UI.Brush(UI.Secondary), StrokeThickness = 1 } } }
        };
        bell.Children.Add(glyph);
        var title = UI.Fixed(Loc.S("mainwindow_notices.no_notices_today"), 19, 26, UI.Primary, FontWeights.SemiBold);
        var smallTitle = UI.Fixed(Loc.S("mainwindow_notices.no_notices_today"), 16, 22, UI.Primary, FontWeights.SemiBold);
        string where = Collapsed.Style switch { CompactStyle.Notch => Loc.S("mainwindow_notices.the_notch"), CompactStyle.Capsule => Loc.S("mainwindow_notices.the_capsule"), _ => Loc.S("mainwindow_notices.the_indicator") };
        var hint = UI.Line(Loc.S("mainwindow_notices.when_a_notice_arrives_flashes_rest", where), 12.5, UI.Tertiary);
        hint.TextWrapping = TextWrapping.Wrap; hint.TextAlignment = TextAlignment.Center;
        var (state, color) = center.WindowsState switch
        {
            NoticeSourceState.NeedsAccess => (Loc.S("mainwindow_notices.access_to_windows_notifications_is_not"), PanelTheme.Hex("danger")),
            NoticeSourceState.Denied => (Loc.S("mainwindow_notices.windows_denies_access_to_notifications_i"), PanelTheme.Hex("danger")),
            NoticeSourceState.Off => (Loc.S("mainwindow_notices.not_receiving_windows_notifications"), UI.Tertiary),
            _ => (Loc.S("mainwindow_notices.receiving_windows_notifications"), CallColor)
        };
        if (_noticeSyncSaid is { } said) state = said;
        var status = new StackPanel { Orientation = Orientation.Horizontal };
        status.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = UI.Brush(color), Margin = new Thickness(0, 2, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        status.Children.Add(UI.Fixed(state, 11.5, 16, UI.Tertiary));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        if (center.WindowsState != NoticeSourceState.Off)
            buttons.Children.Add(PillButton(Loc.S("mainwindow_noticeheadtools.sync_windows_notifications"), Loc.S("mainwindow_noticeheadtools.sync_windows_notifications"), () => _ = SyncWindowsNotices()));
        buttons.Children.Add(PillButton(Loc.S("mainwindow_notices.notice_settings"), Loc.S("mainwindow_notices.notice_settings"), () => _app.OpenSettingsPage(SettingsWindow.NoticesSettingsPage)));
        ((FrameworkElement)buttons.Children[^1]).Margin = new Thickness(0);
        static Viewbox Fitted(FrameworkElement row) => new() { Child = row, StretchDirection = StretchDirection.DownOnly };
        return new NoticeEmptyPanel(bell, title, smallTitle, hint, Fitted(status), Fitted(buttons));
    }

    private const double BinRoom = 19;

    private const int PreviewLength = 160;

    private (FrameworkElement Row, Action<bool> Select, Action<DateTimeOffset> Retime) Row(Notice notice, DateTimeOffset now, bool selected)
    {
        var row = new Border { CornerRadius = new CornerRadius(PanelTheme.Corner(10)), Padding = new Thickness(8, 7, 8, 7), Background = UI.Brush(selected ? UI.FillSelected : "Transparent"), Cursor = Cursors.Hand };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        row.Child = grid;
        var icon = new Grid { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        icon.Children.Add(NoticePlate(notice, 24));
        Ellipse? dot = null;
        var (count, fresh) = ConversationOf(notice);
        if (fresh)
            icon.Children.Add(dot = new Ellipse { Width = 9, Height = 9, Fill = UI.Brush(notice.Call ? CallColor : UnreadColor), StrokeThickness = 2,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -3, -3, 0), IsHitTestVisible = false });
        grid.Children.Add(icon);
        var texts = new NoticeRowTexts { Opacity = ShownPresent(notice) ? 1 : .78 };
        Grid.SetColumn(texts, 1); grid.Children.Add(texts);
        var codeWords = NoticeCodes.Words(notice, Settings.CodesHidden);
        NoticeHit? hit = null;
        if (_searchTerms.Count > 0)
        {
            double room = PreviewRoom();
            hit = NoticeSearch.Hit(codeWords.Title, codeWords.Body, notice.AppName, notice.Context, _searchTerms, text => TextWidth(text, 12, FontWeights.Normal) <= room, PreviewLength);
        }
        var title = IslandNotice.Directed(UI.Fixed(codeWords.Title.Length > 0 ? codeWords.Title : notice.AppName, 12.5, NoticeLines.RowTitleLine, UI.Primary, FontWeights.SemiBold));
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        if (hit is { TitleMarks.Count: > 0 }) { title.Text = ""; AddMarked(title.Inlines, hit.Title, hit.TitleMarks); }
        if (codeWords.HasCode && notice.Title.Length > 0) AutomationProperties.SetName(title, codeWords.SpokenTitle);
        texts.Children.Add(title);
        string When(DateTimeOffset at) => (count > 1 ? Loc.S("mainwindow_notices.text", count) : "") + NoticeText.Relative(notice.ReceivedAt, at);
        var when = UI.Fixed(When(now), 11, NoticeLines.RowTitleLine, UI.Tertiary);
        texts.Children.Add(when);
        var session = IsSession(notice) ? SessionOf(notice) : null;
        string preview = session is not null ? (session.Project.Length > 0 ? session.Project : session.Name)
            : notice.Body.Length > 0 ? NoticeText.Summary(codeWords.Body) : notice.AppName;
        if (preview.Length > PreviewLength) preview = preview[..(char.IsHighSurrogate(preview[PreviewLength - 1]) ? PreviewLength - 1 : PreviewLength)];
        var second = new BrowserLabel { FontFamily = UI.PanelFont, FontSize = 12, LineHeight = NoticeLines.RowPreviewLine, Foreground = UI.Brush(UI.Secondary), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        var (status, color) = session is not null ? SessionWord(session) : notice.Call ? (Loc.S("mainwindow_notices.call"), CallColor) : notice.Category == NoticeCategory.Error ? (NoticeText.CategoryName(notice.Category), PanelTheme.Hex("danger"))
            : notice.Category == NoticeCategory.Warning ? (NoticeText.CategoryName(notice.Category), WaitColor) : ("", "");
        if (status.Length > 0) second.Inlines.Add(new System.Windows.Documents.Run(status + " · ") { Foreground = UI.Brush(color) });
        if (NoticeClock.Live(notice.Timing, now, TimeZoneInfo.Local) is { } live) second.Inlines.Add(new System.Windows.Documents.Run(live + " · ") { Foreground = UI.Brush(UI.Reminder) });
        AddNoticeAgendaMark(second, notice, now);
        if (hit is not null) AddMarked(second.Inlines, hit.Preview, hit.PreviewMarks);
        else if (second.Inlines.Count == 0) second.Text = preview;
        else second.Inlines.Add(new System.Windows.Documents.Run(preview));
        IslandNotice.Directed(second);
        if (codeWords.HasCode && notice.Body.Length > 0) AutomationProperties.SetName(second, (status.Length > 0 ? status + ", " : "") + NoticeText.Summary(codeWords.SpokenBody));
        texts.Children.Add(second);
        var binGlyph = MenuGlyph(BinIcon, UI.Secondary); binGlyph.Margin = new Thickness(0); binGlyph.HorizontalAlignment = HorizontalAlignment.Center;
        binGlyph.LayoutTransform = new ScaleTransform(13 / 16.0, 13 / 16.0);
        var bin = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(PanelTheme.Corner(6)), Child = binGlyph, Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, (NoticeLines.RowTitleLine - 22) / 2, -3, 0),
            Visibility = Visibility.Collapsed };
        Grid.SetColumnSpan(bin, 2); grid.Children.Add(bin);
        AutomationProperties.SetName(bin, Loc.S("common.delete"));
        bool over = false, down = false;
        ContextMenu? heldBy = null;
        void Paint()
        {
            string? fill = down ? "pressed" : selected ? "fillSelected" : over ? "hover" : null;
            row.Background = UI.Brush(fill is null ? "Transparent" : PanelTheme.Hex(fill));
            when.Foreground = UI.Brush(fill is null ? UI.Tertiary : UI.Secondary);
            dot?.Stroke = UI.Brush(RowGround(fill));
            bool shown = over && heldBy is null;
            bin.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            bin.Background = bin.IsMouseOver ? UI.Brush(PanelTheme.Hex("pressed")) : Brushes.Transparent;
            binGlyph.Stroke = UI.Brush(bin.IsMouseOver ? UI.Primary : UI.Secondary);
            texts.EndRoom = shown ? BinRoom : 0;
            BrowserLabel.RefreshBackground(texts);
        }
        Paint();
        bin.MouseEnter += (_, _) =>
        {
            AutomationProperties.SetName(bin, RowDeleteName(notice));
            Paint();
        };
        bin.MouseLeave += (_, _) => Paint();
        bin.MouseLeftButtonDown += (_, e) => e.Handled = true;
        bin.MouseLeftButtonUp += (_, e) => { e.Handled = true; DeleteFromRow(notice); };
        row.MouseEnter += (_, _) => { over = true; Paint(); };
        row.MouseLeave += (_, _) => { over = heldBy is not null; down = false; Paint(); };
        row.PreviewMouseLeftButtonDown += (_, _) => { if (bin.IsMouseOver) return; down = true; Paint(); };
        row.MouseLeftButtonUp += (_, e) => { down = false; Paint(); PickNotice(notice); e.Handled = true; };
        row.Focusable = true;
        row.FocusVisualStyle = (Style)Application.Current.FindResource("PanelRowKeyboardFocus");
        row.GotKeyboardFocus += (_, e) => { if (e.NewFocus == row) _focusedNotice = notice.Id; };
        void OpenRowMenu(bool atPointer)
        {
            if (RowMenu(notice) is not { } menu) return;
            heldBy = menu; over = true; Paint();
            menu.Closed += (_, _) =>
            {
                if (!ReferenceEquals(heldBy, menu)) return;
                heldBy = null; over = row.IsMouseOver; Paint();
            };
            OpenMenu(menu, row, atPointer);
        }
        row.MouseRightButtonUp += (_, e) => { e.Handled = true; OpenRowMenu(atPointer: true); };
        row.KeyDown += (_, e) =>
        {
            if (e.OriginalSource != row) return;
            if (e.Key == Key.Apps || e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift || e.Key == Key.System && e.SystemKey == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)
            { OpenRowMenu(atPointer: false); e.Handled = true; return; }
            if (e.Key is not (Key.Enter or Key.Space)) return;
            PickNotice(notice); e.Handled = true;
        };
        void Name(DateTimeOffset at) => AutomationProperties.SetName(row, notice.AppName + ", " + codeWords.SpokenTitle + ", " + NoticeText.Relative(notice.ReceivedAt, at));
        Name(now);
        return (row, on => { if (selected == on) return; selected = on; Paint(); }, at => { when.Text = When(at); Name(at); });
    }

    private static string RowTime(Notice notice, DateTimeOffset now) => NoticeText.Relative(notice.ReceivedAt, now);

    private static void SetTime(TextBlock when, Notice notice, DateTimeOffset now)
    {
        string text = NoticeText.Relative(notice.ReceivedAt, now);
        if (when.Text != text) when.Text = text;
    }

    private static string RowGround(string? fill)
    {
        var surface = PanelTheme.Current.Surface;
        return (fill is null ? surface : PanelTheme.Current[fill].Over(surface)).ToString();
    }

    private readonly record struct NoticeRowKey(bool CodesHidden, string Title, string Body, string App, string? Icon,
        string? Picture, bool SourcePresent, NoticeCategory Category, bool Call, string? Live, (int Count, bool Fresh) Conversation,
        string Agenda, string Query);
    private NoticeRowKey RowKey(Notice notice, DateTimeOffset now)
        => new(Settings.CodesHidden, notice.Title, notice.Body, notice.AppName, notice.IconRef, notice.Picture, notice.SourcePresent, notice.Category, notice.Call,
            NoticeClock.Live(notice.Timing, now, TimeZoneInfo.Local), ConversationOf(notice), NoticeAgendaRowKey(notice, now), NoticeQuery);

    private string? _focusedNotice;

    private async Task OpenFromPage(Notice notice)
    {
        if (await _app.Notices.OpenAsync(notice)) { SetExpanded(false); return; }
        MessageHint(Loc.S("mainwindow_notices.the_application_could_not_be_opened"));
    }

    private void MessageHint(string text)
    {
        if (NoticesContent.Children.OfType<Grid>().FirstOrDefault()?.Children.OfType<DockPanel>().FirstOrDefault() is not { } column) return;
        var hint = UI.Line(text, 11, PanelTheme.Hex("danger")); hint.TextWrapping = TextWrapping.Wrap; hint.Margin = new Thickness(0, 6, 0, 0);
        DockPanel.SetDock(hint, System.Windows.Controls.Dock.Bottom);
        column.Children.Insert(0, hint);
    }

    private readonly Dictionary<string, List<(Grid Plate, Notice Notice)>> _waitingPlates = new(StringComparer.Ordinal);

    private (Border Glow, Notice Notice)? _focusGlow;

    private void PaintGlow(Border glow, Notice notice)
    {
        var color = PanelTheme.Readable(_app.Notices.Icons.GlowFor(notice, Settings.NoticeRule(notice.AppKey), NoticeLetter.ShowsPicture(notice, Settings)) ?? PanelTheme.ColorOf("textSecondary"));
        byte center = NoticeGlow.Center(new ThemeColor(255, color.R, color.G, color.B), PanelTheme.Current);
        var stops = new GradientStopCollection();
        foreach (var (offset, share) in NoticeGlow.Stops) stops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(center * share), color.R, color.G, color.B), offset));
        var brush = new RadialGradientBrush(stops); brush.Freeze();
        glow.Background = brush;
    }

    private void NoticeIconLoaded(string iconRef)
    {
        NoticeStripIconLoaded(iconRef);
        if (_focusGlow is var (glow, focused) && (iconRef == focused.Picture || iconRef == focused.IconRef)) PaintGlow(glow, focused);
        if (!_waitingPlates.Remove(iconRef, out var plates)) return;
        foreach (var (plate, notice) in plates) FillPlate(plate, notice);
    }

    private FrameworkElement NoticePlate(Notice notice, double size)
    {
        var plate = new Grid { Width = size, Height = size };
        if (!FillPlate(plate, notice))
            foreach (var reference in new[] { notice.IconRef, NoticeLetter.ShowsPicture(notice, Settings) ? notice.Picture : null })
            {
                if (reference is null || NoticeGlyphs.IsGlyphRef(reference)) continue;
                if (!_waitingPlates.TryGetValue(reference, out var plates)) _waitingPlates[reference] = plates = [];
                plates.Add((plate, notice));
            }
        return plate;
    }

    private bool FillPlate(Grid plate, Notice notice)
    {
        double size = plate.Width;
        bool cover = size >= 48;
        plate.Children.Clear();
        if (QuotaNotices.PagePlate(notice, Settings, Look, size) is { } quota) { plate.Children.Add(quota); return true; }
        if (NoticeLetter.ShowsPicture(notice, Settings) && _app.Notices.Icons.Get(notice.Picture, out _) is { } avatar)
        {
            var face = NoticeLetter.Round(avatar, size);
            plate.Children.Add(face);
            if (cover && _app.Notices.Icons.Get(notice.IconRef, out _) is { } logo)
            {
                var small = new Image { Source = logo, Stretch = Stretch.Uniform, Width = 20, Height = 20 };
                RenderOptions.SetBitmapScalingMode(small, BitmapScalingMode.HighQuality);
                bool clear = Look.Translucent;
                if (clear)
                {
                    face.Clip = StreamedGeometry.From(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(-4, -4, size + 8, size + 8)),
                        new RectangleGeometry(new Rect(size - 20, size - 20, 24, 24), 8, 8)));
                }
                var badge = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(8), Background = clear ? null : UI.Brush(PanelTheme.Hex("surface")), Padding = new Thickness(2),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -4, -4), Child = small };
                plate.Children.Add(badge);
            }
            return true;
        }
        var image = _app.Notices.Icons.Get(notice.IconRef, out _);
        if (image is null)
        {
            plate.Children.Add(NoticeLetter.Plate(notice.AppName, size, PanelTheme.Readable(_app.Notices.Icons.AccentFor(notice, Settings.NoticeRule(notice.AppKey))), iconRef: notice.IconRef, look: Look));
            return false;
        }
        var picture = new Image { Source = image, Width = size, Height = size, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        plate.Children.Add(picture);
        return true;
    }

    private static Button PageButton(string text, Action click)
    {
        var face = new Border { CornerRadius = new CornerRadius(6), Background = UI.Brush(UI.Fill), Padding = new Thickness(9, 0, 9, 0), Height = 22, Margin = new Thickness(4, 0, 0, 0) };
        face.Child = UI.InkCentered(text, 11.5, 22, UI.Secondary);
        var button = new Button { Content = face, Cursor = Cursors.Hand, FocusVisualStyle = (Style)Application.Current.FindResource("PanelKeyboardFocus"), Template = NoticeButtonTemplate };
        Feel(button, (over, down) => face.Background = UI.Brush(down ? PanelTheme.Hex("pressed") : over ? UI.FillSelected : UI.Fill));
        button.Click += (_, _) => click();
        AutomationProperties.SetName(button, text);
        return button;
    }
}
