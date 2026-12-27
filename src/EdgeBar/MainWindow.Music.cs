using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Native;
using MediaState = EdgeBar.Core.MediaState;

namespace EdgeBar;

public partial class MainWindow
{
    internal static readonly DependencyProperty SuppressToolTipsProperty = DependencyProperty.RegisterAttached(
        "SuppressToolTips", typeof(bool), typeof(MainWindow), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    static MainWindow()
    {
        static void Suppress(object sender, ToolTipEventArgs e)
        {
            if (sender is DependencyObject element && (bool)element.GetValue(SuppressToolTipsProperty)) e.Handled = true;
        }
        EventManager.RegisterClassHandler(typeof(FrameworkElement), ToolTipService.ToolTipOpeningEvent, new ToolTipEventHandler(Suppress), true);
        EventManager.RegisterClassHandler(typeof(FrameworkContentElement), ToolTipService.ToolTipOpeningEvent, new ToolTipEventHandler(Suppress), true);
    }
    private double _pageWidth = 760, _widestPage = 760;
    private MediaSessions? _media => _app.Media;
    private MediaTrack? _mediaTrack;
    private IReadOnlyList<MediaTrack> _mediaTracks = [];
    private string? _pinnedMedia;
    private BitmapSource? _mediaCover;
    private Brush _musicAccent = MusicVisuals.Accent(null);
    private Color? _coverAccent;
    private Color? _coverGlow;
    private Lyrics _lyrics = Lyrics.Empty;
    private MediaTrack? _lyricsTrack;
    private MusicLyricsState _lyricsState = MusicLyricsState.None;
    private CancellationTokenSource? _lyricsRequest;
    private TaskCompletionSource? _localLyricsWritten;
    private string _lyricsKey = "", _musicRenderKey = "", _compactLyric = "";
    private PromptTimer _musicTick = null!;
    private DateTimeOffset _lastMusicTick = DateTimeOffset.UtcNow, _positionTick;
    private readonly TrackNoticeGate _trackNotice = new();
    private bool _musicStarted, _musicStale, _seeking, _updatingSeek, _commandBusy;
    private MediaSessions? _audioEventMedia;
    private int _lastElapsedSec = -1, _lastDurationSec = -1;
    private double _compactTextSlot, _karaokeFrameAt;
    private (bool Ready, double Scale, bool Media, int SteadyRings, double FixedFace, double StripWidth, double Dpi, bool Equalizer, int Bars, bool ShowCover, double RingDiameter, double RingsWidth, double SteadyWanted, bool HasQuotaStrip) _compactFollowSpec;
    private MediaTrack? _seekTrack;
    private readonly MediaSeekPreview _seekPreview = new();
    private double? _seekPreviewAt;
    private int _seekPreviewIndex = -1;
    private bool _seekPreviewMuted;
    private double _seekPreviewMutedX;
    private readonly LyricHold _lyricHold = new();
    private bool _karaokeCompact;
    private bool _karaokePage;
    private IReadOnlyList<LyricWord>? _karaokeWords;
    private readonly MusicTimelineHold _timelineHold = new();
    private DispatcherTimer? _timelineHoldEnd, _albumWaitTimer, _lyricsWaitTimer;
    private Slider? _musicSeek;
    private readonly ScaleTransform _musicCoverScale = new(1, 1);
    private TextBlock? _musicElapsed, _musicDuration, _lyricNext, _musicMessage;
    private MusicMarquee? _musicTitle, _lyricCurrent;
    private Grid? _musicInfo;
    private Canvas? _musicControls;
    private Button? _musicFullControl;
    private IReadOnlyList<MusicPlayerTarget>? _musicLaunchers;
    private bool _musicLaunchersLoading;
    private readonly Dictionary<MediaCommand, (MusicControlButton Button, string Icon)> _musicControlButtons = new();
    private (MediaCommand Id, long At)? _musicPointerClick;
    private MusicControlButton? _musicVolume;
    private float? _volumeLevel;
    private string _volumeIconKey = "";
    private double _volumeSize;
    private PanelLook _volumeLook = PanelTheme.Main;
    private Popup? _volumePopup;
    private (PanelLook Look, Brush Accent, long Generation) _volumeLeverBuilt;
    private Canvas? _volumeLever;
    private Border? _volumeFill;
    private System.Windows.Shapes.Ellipse? _volumeKnob;
    private BrowserLabel? _volumeText;
    private IVolumeLevel? _volumeHandle;
    private PlayerVolume? _volumeWatch;
    private PlayerVolume? _volumeWait;
    private MediaAppOwner? _volumeOwner;
    private bool _volumeMuted;
    private long _volumeOpenAt;
    private bool _volumeLeverBelow;
    private System.Windows.Shapes.Path? _volumeArrow;
    private Border? _volumeBubble;
    private StackPanel? _volumeStack;
    private bool _volumeDragging;
    private long _volumeIgnoreUntil;
    private DispatcherTimer? _volumeReadBack;
    private const double VolumeTrackHeight = 96, VolumeKnobSize = 12;
    private MusicEqualizer? _musicEqualizer, _compactEqualizer;
    private readonly double[] _flowLevels = new double[CompactMusicLayout.MaximumBars];
    private MusicMarquee? _compactMarquee;
    private string? _compactTitleRested;
    private ClockFace? _compactClock;
    private GlideCarousel? _quotaCarousel;
    private TimeSpan _quotaElapsed;
    private ReadingsCarousel? _stripCarousel;
    private TimeSpan _stripElapsed;

    private void InitializeMusic()
    {
        _page = Settings.LastPage;
        _sourceMenuWatch = new(Dispatcher, TickSourceMenu) { Interval = TimeSpan.FromMilliseconds(40) };
        _musicTick = new(Dispatcher, TickMusic) { Interval = TimeSpan.FromMilliseconds(250) };
        HoverZone.IsVisibleChanged += (_, _) => { UpdateMusicTimer(); UpdateVisibleClocks(); };
        _app.MediaChanged += MediaChanged;
        _app.AudioAppsChanged += AudioAppsChanged;
        _app.Lyrics.AppleLyricsWritten += LocalLyricsWritten;
        DisplayPower.Changed += DisplayPowerChanged;
    }
    private void StartMusic()
    {
        _musicStarted = true;
        ApplyMusicSettings();
        if (_media is { } media) { _pinnedMedia = media.Pinned; ApplyMediaUpdate(media.Current, media.Tracks, media.Cover, notice: false); }
    }
    private void ApplyMusicSettings()
    {
        if (!Settings.MusicPage) CloseSourceMenu();
        _page = CurrentPage;
        if (!Settings.UsagePage || !IsUsagePage) _details = false;
        if (_musicStarted) _app.StartMedia();
        SyncAudioEventSubscription();
        if (!Settings.MediaWanted) { _mediaTrack = null; _mediaCover = null; _mediaTracks = []; _seekPreview.Observe(null, DateTimeOffset.UtcNow); _coverFadeUnder = null; }
        UpdateLyrics();
        SyncMusicWash();
    }
    private void SyncAudioEventSubscription()
    {
        var current = _media;
        if (ReferenceEquals(_audioEventMedia, current)) return;
        if (_audioEventMedia is not null) _audioEventMedia.AudioResumed -= OnAudioResumed;
        _audioEventMedia = current;
        if (current is not null) current.AudioResumed += OnAudioResumed;
    }
    private void OnAudioResumed() => UpdateMusicTimer();
    internal void ReleaseMusicPageState()
    {
        _albumWaitTimer?.Stop(); _albumWaitTimer = null;
        _lyricsWaitTimer?.Stop(); _lyricsWaitTimer = null;
        _timelineHoldEnd?.Stop(); _timelineHoldEnd = null;
        _coverFadeUnder = null; _coverFadeAt = 0; _musicCoverShown = null; _musicSong = null;
        _lastElapsedSec = _lastDurationSec = -1;
        _musicStale = true;
        ReleaseVolume();
    }
    private void MediaChanged()
    {
        if (_media is null) return;
        _pinnedMedia = _media.Pinned;
        if (_volumeOwner != _media.CurrentOwner) ReleaseVolume();
        ApplyMediaUpdate(_media.Current, _media.Tracks, _media.Cover);
    }
    private void ApplyMediaUpdate(MediaTrack? track, IReadOnlyList<MediaTrack> tracks, BitmapSource? cover, bool notice = true)
    {
        bool changedSong = _mediaTrack?.Id != track?.Id || _mediaTrack is not null && track is not null && !SameMediaSong(_mediaTrack, track);
        bool lyricsChanged = changedSong || _mediaTrack?.SongKey != track?.SongKey;
        var old = _mediaTrack;
        if (track is null && old is not null) _musicMixerOpen = false;
        _mediaTrack = track; _mediaTracks = tracks;
        var now = DateTimeOffset.UtcNow;
        _seekPreview.Observe(track, now);
        _timelineHold.Observe(track, now); ScheduleTimelineHoldEnd(now);
        bool coverChanged = _mediaCover != cover;
        if (coverChanged)
        {
            _mediaCover = cover;
            _musicAccent = MusicVisuals.Accent(_mediaCover, out _coverAccent, out _coverGlow, Look);
        }
        if (changedSong) _compactTitleRested = null;
        if (changedSong)
        {
            _seeking = false; _seekTrack = null;
            _albumExpected = track is not null && old?.Id == track.Id && (old.Album.Length > 0 || _albumExpected);
            _songChangedAt = now; ScheduleMusicWait(ref _albumWaitTimer, AlbumWait); ScheduleMusicWait(ref _lyricsWaitTimer, LyricsWait);
            if (_mediaTrack is not null && Settings.MusicTrackNotice && notice) _trackNotice.Arm(now); else _trackNotice.Disarm();
        }
        if (_mediaTrack is { Title.Length: > 0 } && _trackNotice.Observe(_mediaTrack, now)) _app.Notices.TryTrack(this);
        if (lyricsChanged) UpdateLyrics();
        if (changedSong || lyricsChanged || coverChanged || old?.State != _mediaTrack?.State || old?.HasTimeline != _mediaTrack?.HasTimeline) RenderCompact();
        if (IsMusicPage) RenderMusic();
        else if (changedSong || coverChanged) SyncMusicWash();
        UpdateMusicPosition();
        UpdateMusicTimer();
    }
    private DateTimeOffset _songChangedAt;
    private static readonly TimeSpan LyricsWait = MusicTimelineHold.PendingHold, AlbumWait = TimeSpan.FromSeconds(3);
    private bool _albumExpected;
    private bool AlbumPending(MediaTrack track) => _albumExpected && track.Album.Length == 0 && DateTimeOffset.UtcNow - _songChangedAt < AlbumWait;
    private void ScheduleMusicWait(ref DispatcherTimer? slot, TimeSpan delay)
    {
        slot?.Stop();
        if (slot is null)
        {
            var timer = slot = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
            timer.Tick += (_, _) => { timer.Stop(); if (IsMusicPage) RenderMusic(); };
        }
        slot.Interval = delay + TimeSpan.FromMilliseconds(50);
        slot.Start();
    }
    private void ScheduleTimelineHoldEnd(DateTimeOffset now)
    {
        _timelineHoldEnd?.Stop();
        if (_timelineHold.Until is not { } until || until <= now) return;
        if (_timelineHoldEnd is null)
        {
            var timer = _timelineHoldEnd = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
            timer.Tick += (_, _) => { timer.Stop(); if (IsMusicPage) RenderMusic(); };
        }
        _timelineHoldEnd.Interval = until - now + TimeSpan.FromMilliseconds(50); _timelineHoldEnd.Start();
    }
    private bool CompactLyrics => (Settings.ShowsMusic(Settings.Style) || Settings.IslandFromIndicator is { } island && Settings.ShowsMusic(island)) && Settings.MusicText == CompactMusicText.Lyrics;
    private bool NeedsLyrics => Settings.MusicPage && Settings.LyricsEnabled || CompactLyrics;
    private bool PausedHides(PausedMusicHide part) => _mediaTrack?.State == MediaState.Paused && (Settings.MusicPausedHide == part || Settings.MusicPausedHide == PausedMusicHide.Both);
    private string LyricsKey(MediaTrack? track) => NeedsLyrics && track is not null
        ? string.Join("\n", track.Id, track.SongKey) : "";
    private async void UpdateLyrics()
    {
        string key = LyricsKey(_mediaTrack);
        if (_lyricsKey == key) return;
        var requested = _mediaTrack;
        _lyricsKey = key; _lyricsRequest?.Cancel(); _lyricsRequest?.Dispose(); _lyricsRequest = null;
        bool songChanged = key.Length == 0 || requested is null || _lyricsTrack is not { } shown || shown.Id != requested.Id || !SameMediaSong(shown, requested);
        if (songChanged)
        { _lyrics = Lyrics.Empty; _lyricsTrack = null; _compactLyric = ""; _musicRenderKey = ""; }
        if (key.Length == 0 || requested is null) { SetLyricsState(MusicLyricsState.None); return; }
        SetLyricsState(MusicLyricsState.Loading);
        var request = CancellationTokenSource.CreateLinkedTokenSource(_app.Lifetime.Token); _lyricsRequest = request;
        bool waitLocal = requested.IsAppleMusic;
        for (int attempt = 0; ; attempt++)
        {
            Lyrics lyrics;
            try { lyrics = await _app.Lyrics.FindAsync(requested, true, request.Token); }
            catch (OperationCanceledException) { return; }
            catch (Exception)
            {
                if (_lyricsKey == key) SetLyricsState(MusicLyricsState.Unavailable);
                return;
            }
            if (request.IsCancellationRequested || _lyricsKey != key) return;
            bool hit = lyrics.Lines.Count > 0 || lyrics.Instrumental;
            bool own = !requested.IsAppleMusic || lyrics.Source == LyricsService.AppleSource;
            if (hit) ShowLyrics(lyrics, requested);
            else if (lyrics.Offline)
            {
                ShowLyrics(lyrics, requested);
                try { await (waitLocal ? Task.WhenAny(OfflineRetry(request.Token), (_localLyricsWritten = new(TaskCreationOptions.RunContinuationsAsynchronously)).Task) : OfflineRetry(request.Token)); }
                catch (OperationCanceledException) { return; }
                if (request.IsCancellationRequested || _lyricsKey != key) return;
                attempt--;
                continue;
            }
            else if (!waitLocal || own) { ShowLyrics(lyrics, requested); break; }
            else if (attempt >= 2) ShowLyrics(lyrics, requested);
            if (hit && own) break;
            try
            {
                var written = (_localLyricsWritten = new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
                await (attempt < 2 ? Task.WhenAny(written, Task.Delay(TimeSpan.FromSeconds(attempt == 0 ? 3 : 15), request.Token)) : written.WaitAsync(request.Token));
                request.Token.ThrowIfCancellationRequested();
                if (written.IsCompleted) await Task.Delay(TimeSpan.FromSeconds(1), request.Token);
            }
            catch (OperationCanceledException) { return; }
        }
    }
    private void ShowLyrics(Lyrics lyrics, MediaTrack track)
    {
        var state = lyrics.Lines.Count > 0 || lyrics.Instrumental ? MusicLyricsState.Ready : lyrics.Offline ? MusicLyricsState.Offline : MusicLyricsState.None;
        bool sameForm = ReferenceEquals(lyrics, _lyrics) || LyricsForm(lyrics).Equals(LyricsForm(_lyrics)) && lyrics.Synced && lyrics.Lines.Count > 0
            || Bare(lyrics) && Bare(_lyrics);
        static bool Bare(Lyrics l) => l.Lines.Count == 0 && !l.Instrumental;
        bool sameState = _lyricsState == state;
        _lyrics = lyrics; _lyricsTrack = track; _lyricsState = state;
        if (sameForm && sameState) { UpdateMusicPosition(); return; }
        _musicRenderKey = "";
        if (IsMusicPage) RenderMusic();
        if (CompactLyrics) RenderCompact();
    }
    private static Task OfflineRetry(CancellationToken token) => Task.Delay(TimeSpan.FromSeconds(10), token);
    private void SetLyricsState(MusicLyricsState state)
    {
        if (_lyricsState == state) return;
        _lyricsState = state;
        _musicRenderKey = "";
        if (IsMusicPage) RenderMusic();
        if (CompactLyrics) RenderCompact();
    }
    private string LyricsStatusLabel => _lyricsState switch
    {
        MusicLyricsState.Loading => Loc.S("mainwindow_music.loading_lyrics"),
        MusicLyricsState.None => Loc.S("mainwindow_music.no_lyrics"),
        MusicLyricsState.Unavailable => Loc.S("mainwindow_music.lyrics_unavailable"),
        MusicLyricsState.Offline => Loc.S("mainwindow_music.no_internet_connection_for_lyrics"),
        _ => ""
    };
    private static object LyricsForm(Lyrics lyrics) => lyrics.Synced && lyrics.Lines.Count > 0 ? "timed" : lyrics;
    private void LocalLyricsWritten() => Dispatcher.BeginInvoke(() => _localLyricsWritten?.TrySetResult());
    private void ToggleSourcePin(ContextMenu menu, MenuItem item, string id)
    {
        bool pin = !Equals(item.Tag, "pinned");
        _pinnedMedia = pin ? id : null;
        foreach (var other in menu.Items.OfType<MenuItem>().Where(other => !Equals(other.Tag, "action")))
        {
            other.Tag = pin && other == item ? "pinned" : null;
            if (pin) other.IsChecked = other == item;
        }
        _media?.Pin(_pinnedMedia);
        RenderPageSwitch();
    }
    private void MediaSource_Click(object sender, RoutedEventArgs e)
    {
        if (MediaSourceButton.ContextMenu?.IsOpen == true) { CloseSourceMenu(); return; }
        if (_mediaTrack is null) return;
        var menu = new ContextMenu { Style = (Style)FindResource("MediaSourceMenu") };
        menu.SetValue(SuppressToolTipsProperty, true);
        foreach (var track in _mediaTracks)
        {
            var state = track.State switch { MediaState.Playing => Loc.S("mainwindow_music.playing"), MediaState.Paused => Loc.S("mainwindow_music.paused"),
                MediaState.Stopped => Loc.S("common.stopped"), _ => Loc.S("mainwindow_music.unknown_state") };
            var label = $"{Loc.Label(track.Source)} · {track.Title} · {state}";
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var source = new BrowserLabel { Text = Loc.Label(track.Source), FontSize = 12.5, Foreground = UI.Brush(Look.Primary), MaxWidth = 100,
                TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 6, 0) };
            var title = new MusicMarquee { Text = track.Title, FontSize = 12, Foreground = UI.Brush(Look.Hex("menuDetail")),
                CenterWhenFits = false, IsHitTestVisible = false, Height = 28, Margin = new Thickness(0, 0, 12, 0) };
            var status = new BrowserLabel { Text = state, FontSize = 11, Foreground = UI.Brush(Look.Tertiary), TextWrapping = TextWrapping.NoWrap };
            foreach (var text in new FrameworkElement[] { source, title, status }) text.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(title, 1); Grid.SetColumn(status, 2); row.Children.Add(source); row.Children.Add(title); row.Children.Add(status);
            var item = new MenuItem { Style = (Style)FindResource("MediaSourceMenuItem"), Header = row, IsCheckable = true, IsChecked = track.Id == _mediaTrack?.Id };
            AutomationProperties.SetName(item, label);
            item.Tag = track.Id == _pinnedMedia ? "pinned" : _mediaTracks.Count < 2 ? "single" : null;
            item.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) => { e.Handled = true; ToggleSourcePin(menu, item, track.Id); }));
            item.Click += (_, _) => _media?.Select(track.Id); menu.Items.Add(item);
        }
        ShowToolbarMenu(MediaSourceButton, menu);
    }
    private MediaTrack? _musicSong;
    private string _musicForm = "";
    private bool _musicHadLyrics;
    private long _songArrived;
    private BitmapSource? _musicCoverShown;
    private long _coverFadeAt;
    private BitmapSource? _coverFadeUnder;
    private bool CoverFading => Animates && _coverFadeAt != 0 && Environment.TickCount64 - _coverFadeAt < Soft.Move;
    private BitmapSource? CoverUnder => CoverFading ? _coverFadeUnder : null;
    private void StartCoverFade(BitmapSource? from, BitmapSource? to)
    {
        if (CoverFading && to is not null) return;
        _coverFadeAt = Environment.TickCount64; _coverFadeUnder = to is null ? null : from;
    }
    private void FadeCover(Border art)
    {
        if (!CoverFading) return;
        double done = Math.Clamp((Environment.TickCount64 - _coverFadeAt) / (double)Soft.Move, 0, 1);
        var fade = Soft.Fade(Curves.Follow(done), 1, (int)Math.Max(1, Soft.Move * (1 - done)), Soft.Follow);
        fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
        fade.Completed += (_, _) => { MusicVisuals.DropUnder(art); if (!CoverFading) _coverFadeUnder = null; };
        (art.Tag as UIElement ?? art).BeginAnimation(OpacityProperty, fade);
    }
    private void RiseIn(FrameworkElement titles)
    {
        if (!Animates) return;
        double done = Math.Clamp((Environment.TickCount64 - _songArrived) / (double)Soft.Move, 0, 1), start = Curves.Follow(done);
        int left = (int)Math.Max(1, Soft.Move * (1 - done));
        var shift = new TranslateTransform();
        titles.RenderTransform = shift;
        var rise = Soft.Fade(8 * (1 - start), 0, left, Soft.Follow); rise.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
        var fade = Soft.Fade(start, 1, left, Soft.Follow); fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
        shift.BeginAnimation(TranslateTransform.YProperty, rise);
        titles.BeginAnimation(OpacityProperty, fade);
    }
    internal static StackPanel EmptyMusicPage(MusicLayout layout, PanelLook look, IReadOnlyList<MusicPlayerTarget> players, Style tileStyle, string? error)
    {
        const double tile = 54, caption = 22, gap = 10, line = 16;
        var empty = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Width = layout.BodyWidth, UseLayoutRounding = false
        };
        var idle = UI.Fixed(Loc.S("mainwindow_music.nothing_is_playing"), 14, caption, look.Secondary);
        idle.TextAlignment = TextAlignment.Center;
        var note = UI.Line("", 11.5, look.Tertiary);
        note.TextAlignment = TextAlignment.Center;
        note.TextWrapping = TextWrapping.Wrap;
        note.LineHeight = line;
        note.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        note.SetValue(SuppressToolTipsProperty, false);

        double room = layout.BodyHeight - caption;
        if (players.Count == 0)
        {
            var icon = MusicVisuals.Icon("music", 26, look: look);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(icon);
            room -= icon.Height;
        }
        else
        {
            int fit = Math.Max(1, (int)((room - gap - 2 * line) / tile));
            int columns = Math.Max(1, (int)(layout.BodyWidth / tile));
            if (players.Count > fit * columns) columns = Math.Max(1, (int)((layout.BodyWidth - 9) / tile));
            var rows = new StackPanel();
            foreach (var group in players.Chunk(columns))
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                foreach (var player in group) row.Children.Add(MusicLauncherTile(player, tileStyle, look, ShowNote));
                rows.Children.Add(row);
            }
            room -= Math.Min(fit, rows.Children.Count) * tile;
            empty.Children.Add(rows.Children.Count <= fit ? rows : PassWheel(new ScrollViewer
            {
                Content = rows, MaxHeight = fit * tile, Focusable = false,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            }));
        }
        empty.Children.Add(idle);
        empty.Children.Add(note);
        ShowNote(null);
        return empty;

        void ShowNote(string? launchError)
        {
            note.Text = launchError ?? error ?? "";
            note.Foreground = UI.Brush(launchError is null ? look.Tertiary : look.Hex("danger"));
            note.Visibility = note.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            note.MaxHeight = double.PositiveInfinity;
            note.Measure(new Size(layout.BodyWidth, double.PositiveInfinity));
            double limit = room >= 2 * line ? 2 * line : line;
            note.ToolTip = note.DesiredSize.Height > limit ? note.Text : null;
            idle.Margin = new Thickness(0, Math.Clamp(room - Math.Min(limit, note.DesiredSize.Height), 0, gap), 0, 0);
            note.MaxHeight = limit;
        }
    }

    private async Task RefreshMusicLaunchersAsync()
    {
        if (_musicLaunchersLoading) return;
        _musicLaunchersLoading = true;
        IReadOnlyList<MusicPlayerTarget> players;
        try { players = await MusicLauncher.DetectAsync(); }
        catch { players = []; }
        _musicLaunchersLoading = false;
        if (_app.Exiting) return;
        if (SameLaunchers(_musicLaunchers, players)) return;
        _musicLaunchers = players;
        _musicRenderKey = "";
        if (IsMusicPage) _ = Dispatcher.BeginInvoke(new Action(RenderMusic));
    }

    private static bool SameLaunchers(IReadOnlyList<MusicPlayerTarget>? a, IReadOnlyList<MusicPlayerTarget> b)
    {
        if (a is null || a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i].Kind != b[i].Kind || a[i].Executable != b[i].Executable || a[i].AppUserModelId != b[i].AppUserModelId) return false;
        return true;
    }

    private static Button MusicLauncherTile(MusicPlayerTarget player, Style style, PanelLook look, Action<string?> showNote)
    {
        FrameworkElement icon = MusicLauncher.Art(player.Kind) is { } art
            ? new Image { Source = art, Width = 34, Height = 34, Stretch = Stretch.Uniform }
            : MusicVisuals.Icon("music", 22, look: look);
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        string opens = Loc.S("mainwindow_music.open") + MusicLauncher.FullName(player.Kind);
        var tile = new Button { Style = style, Content = icon };
        AutomationProperties.SetName(tile, opens);
        tile.Click += async (_, _) =>
        {
            if (!tile.IsEnabled) return;
            tile.IsEnabled = false;
            showNote(null);
            var result = await MusicLauncher.LaunchAsync(player);
            tile.IsEnabled = true;
            if (!result.Ok) showNote(Loc.S("mainwindow_music.could_not_open_the_player") + (result.Error ?? Loc.S("mainwindow_music.unknown_error")));
        };
        return tile;
    }

    private void RenderMusic()
    {
        if (!_expanded && !_preview)
        {
            _musicStale = true;
            _seekPreviewAt = null; _seekPreviewIndex = -1; _seekPreviewMuted = false; _lyricShown = "";
            ReleaseVolume(); SyncMusicWash(); return;
        }
        _musicStale = false;
        bool shown = MusicContent.IsVisible && _expanded && !_preview;
        RefreshStatus();
        ShowPageContent(PanelPage.Music);
        SyncMusicWash();
        ModelToolbar.Visibility = Visibility.Collapsed; ApplicationPages.Visibility = Visibility.Collapsed; ClockLabel.Visibility = Visibility.Visible;
        double h = ContentCanvas.Height, w = ContentCanvas.Width;
        var track = _mediaTrack;
        if (_seeking && _seekTrack is { } seeking && track is not null && SameMediaSong(seeking, track))
        { UpdateMusicPosition(); return; }
        bool hasLyrics = (_lyrics.Lines.Count > 0 || _lyrics.Instrumental) && Settings.LyricsEnabled;
        string lyricsStatus = Settings.LyricsEnabled && track is not null && !hasLyrics ? LyricsStatusLabel : "";
        bool lyricsArea = hasLyrics || lyricsStatus.Length > 0;
        bool appleEntry = track is { IsAppleMusic: true } && _media?.AppleMusicFullControl == false;
        string message = _media?.Error ?? "";
        var modes = track is null ? [] : MusicPlaybackModes.Supported(track);
        bool timeline = track?.HasTimeline == true || track is not null && _timelineHold.Holds(DateTimeOffset.UtcNow);
        var layout = MusicLayout.Calculate(w, h, lyricsArea, timeline, message.Length > 0, appleEntry, transport: true,
            lyricsExpected: Settings.LyricsEnabled);
        var c = layout.Metrics;
        ApplyPageHeader(PanelHeader.Music(c));
        bool animate = Animates;
        bool bare = !Settings.MusicPageCover && !Settings.LyricsEnabled;
        bool splitLyrics = Settings.MusicLyricsLayout == MusicLyricsLayout.Columns && !bare;
        bool lyricColumn = splitLyrics && (lyricsArea || message.Length > 0);
        bool showMixer = ShouldShowAudioMixer;
        string mixerKey = showMixer ? BuildAudioMixerListKey() : "";
        bool albumPending = (splitLyrics || bare) && track is not null && AlbumPending(track);
        string key = $"{showMixer}|{mixerKey}|{track?.Id}|{albumPending}|{track?.SongCacheKey}|{appleEntry}|{track?.State}|{track?.CanToggle}|{track?.CanPrevious}|{track?.CanNext}|{track?.CanSeek}|{track?.CanRepeat}|{track?.CanShuffle}|{track?.Shuffle}|{track?.Repeat}|{track?.HasTimeline}|{timeline}|{_lyricsState}|{w}|{h}|{LyricsForm(_lyrics).GetHashCode()}|{(track is null ? false : LyricsAwaitTimeline(track))}|{_mediaCover?.GetHashCode()}|{_media?.Error}|{Settings.LyricsEnabled}|{Settings.MusicPageCover}|{Settings.MusicLyricsLayout}|{Settings.MusicLyricsAlign}|{Settings.MusicCaptionOrder}|{Settings.EqualizerColor}|{Settings.EqualizerCustomColor}|{Settings.MusicLyricColor}|{Settings.MusicLyricCustomColor}|{Settings.MusicEqualizerBars}|{Settings.UiFont}|{Loc.Language}|{animate}";
        if (_musicRenderKey == key)
        {
            StartVolumeWatch();
            if (_musicVolume is not null && _volumeSize > 0)
            {
                PaintVolumeIcon(_volumeMuted ? 0 : _volumeLevel ?? 0);
                _musicVolume.IsEnabled = _volumeLevel is not null;
                UpdateVolumeLever();
            }
            UpdateMusicPosition(); return;
        }
        _musicRenderKey = key;
        string form = $"{showMixer}|{track is null}|{(splitLyrics || bare ? -1 : layout.LyricRoom)}|{layout.MergeTitle}|{layout.ShowFullControl}|{layout.ShowMessage}|{Settings.LyricsEnabled}|{Settings.MusicPageCover}|{Settings.MusicLyricsLayout}|{lyricColumn}|{timeline}|{albumPending}";
        bool lyricsShown = hasLyrics;
        bool lyricsArrive = shown && lyricsShown && !_musicHadLyrics && Animates;
        _musicHadLyrics = lyricsShown;
        if (shown && animate && !ReferenceEquals(_mediaCover, _musicCoverShown)) StartCoverFade(_musicCoverShown, _mediaCover);
        _musicCoverShown = _mediaCover;
        bool newSong = track is not null && (_musicSong is not { } before || before.Id != track.Id || !SameMediaSong(before, track));
        if (shown && newSong && Environment.TickCount64 - _songArrived >= Soft.Move) _songArrived = Environment.TickCount64;
        long sinceSong = Environment.TickCount64 - _songArrived;
        bool songChanging = sinceSong < Soft.Move;
        var motion = shown && form != _musicForm && sinceSong >= 2 * Soft.Move ? Handover.Morph : Handover.None;
        _musicSong = track; _musicForm = form;
        bool glide = shown && animate && (!Resizing || motion != Handover.None);
        _handover.Hold(MusicContent, keep: _musicControls);
        _musicSeek = null; _musicElapsed = null; _musicDuration = null; _lastElapsedSec = _lastDurationSec = -1; _musicEqualizer = null; _musicTitle = null; _lyricCurrent = null; _lyricNext = null; _lyricBefore.Clear(); _lyricAfter.Clear(); _lyricView = null; _lyricStack = null; _lyricLeaving = null; _musicMessage = null; _musicInfo = null;
        MusicContent.Margin = new Thickness(c.Side, 0, c.Side, track is null || showMixer ? c.Bottom : 0);
        if (!showMixer) ResetAudioMixerState();
        else { RenderAudioMixer(w, h, c, motion); return; }
        if (track is null)
        {
            MusicContent.Children.Clear(); _musicControls = null; _musicFullControl = null; _musicControlButtons.Clear();
            _musicVolume = null; CloseVolumeLever(); _volumeLeverBuilt = default;
            _ = RefreshMusicLaunchersAsync();
            var empty = EmptyMusicPage(layout, Look, _musicLaunchers ?? [], (Style)FindResource("MusicLauncherTile"), _media?.Error);
            MusicContent.Children.Add(empty); _handover.Release(empty, motion); return;
        }
        var body = new Grid();
        bool synchronized = _lyrics.CanSynchronize(track) || LyricsAwaitTimeline(track);
        if (splitLyrics || bare) MusicColumns(body, layout, track, lyricColumn, hasLyrics, synchronized, message, lyricsStatus, shown && songChanging, lyricsArrive);
        else
        {
            bool centered = !Settings.MusicPageCover && Settings.MusicLyricsAlign == MusicLyricsAlign.Center;
            var upper = new Grid { Height = layout.Cover, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, layout.CoverY, 0, 0) };
            upper.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Settings.MusicPageCover ? layout.Cover : 0) });
            upper.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Settings.MusicPageCover ? c.Gap : 0) });
            upper.ColumnDefinitions.Add(new ColumnDefinition());
            body.Children.Add(upper);
            var art = MusicVisuals.Cover(_mediaCover, layout.Cover, layout.CoverRadius, outlined: true, look: Look, under: CoverUnder);
            art.Visibility = Settings.MusicPageCover ? Visibility.Visible : Visibility.Collapsed;
            art.RenderTransformOrigin = new Point(.5, .5); art.RenderTransform = _musicCoverScale;
            Soft.Glide(_musicCoverScale, ScaleTransform.ScaleXProperty, track.State == MediaState.Paused ? .94 : 1, animate, Soft.Move);
            Soft.Glide(_musicCoverScale, ScaleTransform.ScaleYProperty, track.State == MediaState.Paused ? .94 : 1, animate, Soft.Move);
            AutomationProperties.SetName(art, Loc.S("mainwindow_music.album_cover")); upper.Children.Add(art);
            AttachCoverFocus(art);
            FadeCover(art);
            var right = new Grid(); Grid.SetColumn(right, 2); upper.Children.Add(right);
            int lyricLines = layout.LyricLines;
            bool alone = !Settings.LyricsEnabled;
            right.RowDefinitions.Add(new RowDefinition { Height = alone ? new GridLength(1, GridUnitType.Star) : new GridLength(layout.HeaderHeight) });
            right.RowDefinitions.Add(new RowDefinition { Height = alone ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
            double equalizerWidth = MusicEqualizerWidth(c);
            var header = new Grid();
            bool sharesLine = !alone || (layout.Cover - layout.HeaderHeight - c.MiddleGap - c.LyricLine) / 2 < (c.TitleLine + c.Equalizer) / 2 + 2;
            if (!centered && sharesLine)
            {
                header.ColumnDefinitions.Add(new ColumnDefinition());
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(equalizerWidth + MusicTitleFit.EqualizerGap) });
            }
            var titles = new StackPanel { VerticalAlignment = alone ? VerticalAlignment.Center : VerticalAlignment.Top };
            var title = PageTitle(track, c, center: centered, merge: layout.MergeTitle); titles.Children.Add(title);
            if (centered) title.Margin = new Thickness(MusicTitleFit.CenteredInset(equalizerWidth), 0, MusicTitleFit.CenteredInset(equalizerWidth), 0);
            if (!layout.MergeTitle)
            {
                string artist = string.Join(" · ", new[] { track.Artist, track.Album }.Where(s => s.Length > 0));
                var line = UI.Fixed(artist, c.Artist, c.ArtistLine, Look.Secondary); line.TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left; titles.Children.Add(line);
                ShowCutText(line, artist);
            }
            header.Children.Add(titles);
            if (shown && songChanging) RiseIn(titles);
            _musicEqualizer = new MusicEqualizer { Bars = Settings.MusicEqualizerBars, Width = equalizerWidth, Height = c.Equalizer, Color = EqualizerColor, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, (c.TitleLine - c.Equalizer) / 2, 0, 0) };
            if (header.ColumnDefinitions.Count > 0) Grid.SetColumn(_musicEqualizer, 1); else Panel.SetZIndex(_musicEqualizer, 1);
            header.Children.Add(_musicEqualizer); right.Children.Add(header);

            var middle = new Grid(); Grid.SetRow(middle, 1); right.Children.Add(middle); _musicInfo = middle;
            if (hasLyrics && lyricLines > 0 && synchronized)
            {
                var align = centered ? TextAlignment.Center : TextAlignment.Left;
                double room = layout.MiddleHeight - c.MiddleGap;
                var (font, line, wrap) = MusicLayout.CurrentLyricMetrics(c, room, lyrics: true);
                middle.Children.Add(BuildTimedLyrics(c, font, line, wrap, room, align, layout.ShowMessage ? Visibility.Collapsed : Visibility.Visible));
            }
            else if (hasLyrics && lyricLines > 0)
            {
                var text = UI.Line(_lyrics.Instrumental && _lyrics.Lines.Count == 0 ? "♪" : string.Join("\n", _lyrics.Lines.Select(line => line.Text)), c.Lyric, Look.Secondary);
                text.TextWrapping = TextWrapping.Wrap; text.TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left;
                text.LineHeight = c.LyricLine; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                var lyrics = new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalAlignment = VerticalAlignment.Center, Height = lyricLines * c.LyricLine, CanContentScroll = false, Visibility = layout.ShowMessage ? Visibility.Collapsed : Visibility.Visible };
                AutomationProperties.SetName(lyrics, Loc.S("common.lyrics")); middle.Children.Add(lyrics);
            }
            else if (lyricsStatus.Length > 0 && lyricLines > 0)
            {
                var status = LyricsStatusBlock(lyricsStatus, c.Lyric, c.LyricLine, centered);
                status.Visibility = layout.ShowMessage ? Visibility.Collapsed : Visibility.Visible;
                middle.Children.Add(status);
            }
            if (lyricsArrive) { var fade = Soft.Fade(0, 1, Soft.Move, Soft.Follow); fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop; middle.BeginAnimation(OpacityProperty, fade); }
            if (layout.MiddleHeight >= c.MiddleGap + c.LyricLine)
            {
                _musicMessage = UI.Fixed(message, c.Lyric, c.LyricLine, Look.Tertiary); ShowCutText(_musicMessage, message);
                _musicMessage.TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left;
                if (alone) _musicMessage.Margin = new Thickness(0, c.MiddleGap, 0, 0);
                _musicMessage.Visibility = layout.ShowMessage ? Visibility.Visible : Visibility.Collapsed; middle.Children.Add(_musicMessage);
            }
        }
        if (timeline)
        {
            var times = new Grid { Height = c.TimeLine, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, layout.TimesY, 0, 0), IsHitTestVisible = false };
            _musicElapsed = UI.Fixed("", c.Time, c.TimeLine, Look.Secondary); times.Children.Add(_musicElapsed);
            _musicDuration = UI.Fixed("", c.Time, c.TimeLine, Look.Secondary); _musicDuration.HorizontalAlignment = HorizontalAlignment.Right; times.Children.Add(_musicDuration);
            foreach (var time in new[] { _musicElapsed, _musicDuration }) Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
            body.Children.Add(times);
            _musicSeek = new MusicSeekSlider { Style = (Style)FindResource("MusicSeek"), RestHeight = c.Bar, HoverHeight = c.BarHover, BarHeight = c.Bar,
                Accent = ((SolidColorBrush)_musicAccent).Color, DurationSeconds = track.Duration.TotalSeconds, Height = c.SeekRow, AnimationsEnabled = animate, IsEnabled = track.CanSeek && track.HasTimeline,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, layout.ProgressY, 0, 0) };
            AutomationProperties.SetName(_musicSeek, Loc.S("mainwindow_music.playback_position"));
            _musicSeek.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((sender, _) =>
            {
                var seek = (Slider)sender; BeginSeek(seek);
                var sliderTrack = seek.Template.FindName("PART_Track", seek) as System.Windows.Controls.Primitives.Track;
                if (_seeking && Mouse.LeftButton == MouseButtonState.Pressed && sliderTrack?.Thumb.IsMouseOver != true) seek.CaptureMouse();
            }), true);
            _musicSeek.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((sender, _) => BeginSeek((Slider)sender)), true);
            _musicSeek.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(async (_, e) =>
            {
                if (e.Canceled) { _seeking = false; _seekTrack = null; if (_musicSeek is MusicSeekSlider slider) slider.Seeking = false; UpdateMusicPosition(); }
                else await CommitSeek();
            }), true);
            _musicSeek.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(async (_, _) => await CommitSeek()), true);
            _musicSeek.LostMouseCapture += async (_, _) => { if (_seeking && _musicSeek?.IsMouseCaptureWithin == false) await CommitSeek(); };
            _musicSeek.ValueChanged += (_, _) => { if (!_updatingSeek && _seeking) { UpdateSeekLabels(_musicSeek.Value); PreviewSeekLyric(_musicSeek); } };
            _musicSeek.MouseMove += (_, _) => PreviewSeekLyric(_musicSeek);
            _musicSeek.MouseLeave += (_, _) => { _seekPreviewMuted = false; if (!_seeking) ClearSeekPreview(); };
            _musicSeek.MouseWheel += async (_, e) =>
            {
                e.Handled = true;
                var seek = _musicSeek;
                if (seek is null || _mediaTrack is not { CanSeek: true, HasTimeline: true } track) return;
                double step = (e.Delta > 0 ? 5 : -5) / Math.Max(1, track.Duration.TotalSeconds);
                _seekTrack = track; _seeking = true;
                if (seek is MusicSeekSlider slider) slider.Seeking = true;
                seek.Value = Math.Clamp(seek.Value + step, 0, 1);
                UpdateSeekLabels(seek.Value);
                await CommitSeek();
            };
            _musicSeek.PreviewKeyUp += async (_, e) => { if (e.Key is Key.Left or Key.Right or Key.Home or Key.End or Key.PageDown or Key.PageUp) { _seekTrack = _mediaTrack; _seeking = true; await CommitSeek(); } };
            body.Children.Add(_musicSeek);
        }
        if (_musicControls is null)
        {
            _musicControls = new Canvas { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            MusicContent.Children.Add(_musicControls);
        }
        var controls = _musicControls;
        controls.Width = layout.BodyWidth; controls.Height = c.Play;
        controls.Margin = new Thickness(0, layout.ControlsY, 0, 0);
        var visibleControls = new HashSet<MediaCommand>();
        void Add(MediaCommand id, string name, string glyph, double size, double x, bool enabled, Func<Task> command, bool mode = false, bool single = false, string? color = null)
        {
            visibleControls.Add(id);
            if (!_musicControlButtons.TryGetValue(id, out var slot))
            {
                var created = new MusicControlButton { Style = (Style)FindResource("MusicControl") };
                created.Click += async (_, _) =>
                {
                    if (InputManager.Current.MostRecentInputDevice is MouseDevice or StylusDevice or TouchDevice) _musicPointerClick = (id, Environment.TickCount64);
                    if (created.Tag is Func<Task> execute) await execute();
                };
                slot = (created, ""); controls.Children.Add(created);
            }
            var button = slot.Button;
            string iconKey = $"{glyph}|{size}|{mode}|{single}|{color}|{Look.Generation}";
            if (slot.Icon != iconKey)
            {
                UIElement icon = MusicVisuals.Icon(glyph, size, UI.Brush(color ?? (mode ? Look.Secondary : Look.Primary)), Look);
                if (single)
                {
                    var container = new Grid { Width = size, Height = size }; container.Children.Add(icon);
                    var singleLabel = UI.CenteredSymbol("1", c.Mode <= 14 ? 7 : c.Mode >= 22 ? 10 : 9, Look.Secondary);
                    singleLabel.HorizontalAlignment = HorizontalAlignment.Center;
                    container.Children.Add(singleLabel); icon = container;
                }
                bool clicked = _musicPointerClick is { } click && click.Id == id && GlyphGrowth.Grows(click.At, Environment.TickCount64);
                if (clicked) _musicPointerClick = null;
                if (glide && clicked && button.IsVisible && slot.Icon.Length > 0 && icon is FrameworkElement grown)
                {
                    var scale = new ScaleTransform(GlyphGrowth.From, GlyphGrowth.From);
                    grown.RenderTransformOrigin = new Point(.5, .5); grown.RenderTransform = scale;
                    var grow = Soft.Fade(GlyphGrowth.From, 1, GlyphGrowth.Milliseconds); grow.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
                    scale.ScaleX = scale.ScaleY = 1;
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow); scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
                    var fade = Soft.Fade(0, 1, GlyphGrowth.Milliseconds);
                    fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
                    grown.BeginAnimation(OpacityProperty, fade);
                }
                button.Content = icon;
            }
            _musicControlButtons[id] = (button, iconKey);
            button.Width = size + 16; button.Height = size + 16;
            button.IsEnabled = enabled; button.AnimationsEnabled = animate; button.Tag = command;
            bool moves = glide && button.IsVisible;
            PageHandover.Glide(button, Canvas.LeftProperty, x - 8, moves);
            PageHandover.Glide(button, Canvas.TopProperty, (c.Play - size) / 2 - 8, moves);
            AutomationProperties.SetName(button, name);
        }
        double likeX = layout.TripletX + layout.TripletWidth + (layout.TripletX - layout.ModeX - c.Mode);
        bool rightSlot = track is { SeparateModes: true };
        double volumeSize = rightSlot ? Math.Round(c.Mode * .88) : Math.Round(c.Mode * 1.25);
        double volumeX = rightSlot
            ? likeX + c.Mode + Math.Round((layout.BodyWidth - likeX - c.Mode - volumeSize) * .6)
            : likeX + Math.Round((c.Mode - volumeSize) / 2);
        volumeX = Math.Min(volumeX, layout.BodyWidth - volumeSize / 2 - 8);
        if (_musicVolume is null)
        {
            var created = new MusicControlButton { Style = (Style)FindResource("MusicControl") };
            created.MouseWheel += (_, e) => { e.Handled = true; TurnVolume(e.Delta > 0 ? .03 : -.03); };
            created.Click += (_, _) => ToggleVolumeMute();
            created.MouseEnter += (_, _) => ShowVolumeLever(true);
            created.MouseLeave += (_, _) => ShowVolumeLever(false);
            AutomationProperties.SetName(created, Loc.S("mainwindow_music.volume"));
            _musicVolume = created; controls.Children.Add(created);
        }
        bool showVolume = volumeX >= 0;
        if (showVolume) StartVolumeWatch(); else StopVolumeWatch();
        _volumeSize = volumeSize; _volumeLook = Look;
        PaintVolumeIcon(_volumeMuted ? 0 : _volumeLevel ?? 0, force: _musicVolume.Content is null);
        _musicVolume.Width = _musicVolume.Height = volumeSize + 16;
        _musicVolume.Visibility = showVolume ? Visibility.Visible : Visibility.Collapsed;
        _musicVolume.IsEnabled = _volumeLevel is not null;
        PageHandover.Glide(_musicVolume, Canvas.LeftProperty, volumeX - 8, glide);
        PageHandover.Glide(_musicVolume, Canvas.TopProperty, (c.Play - volumeSize) / 2 - 8, glide);
        if (track is { SeparateModes: true })
        {
            string On(bool on) => on ? Look.Primary : Look.Tertiary;
            if (track.CanShuffle)
                Add(MediaCommand.Shuffle, Loc.S("mainwindow_music.shuffle") + (track.Shuffle ? Loc.S("mainwindow_music.on") : Loc.S("mainwindow_music.off")), "shuffle",
                    c.Mode, layout.ModeX, true, () => RunMediaCommand(track, MediaCommand.Shuffle), true, color: On(track.Shuffle));
            if (track.CanRepeat)
                Add(MediaCommand.Repeat, Loc.S("mainwindow_music.repeat") + (track.Repeat switch
                    { MediaRepeat.List => Loc.S("mainwindow_music.all"), MediaRepeat.Track => Loc.S("mainwindow_music.one"), _ => Loc.S("mainwindow_music.off") }), "repeat",
                    c.Mode, layout.TripletX + layout.TripletWidth + (layout.TripletX - layout.ModeX - c.Mode), true,
                    () => RunMediaCommand(track, MediaCommand.Repeat), true, track.Repeat == MediaRepeat.Track, On(track.Repeat != MediaRepeat.None));
        }
        else if (modes.Count > 0)
        {
            var mode = MusicPlaybackModes.Current(track);
            Add(MediaCommand.Repeat, Loc.S("mainwindow_music.playback_mode") + MusicPlaybackModes.Label(mode), mode == MusicPlaybackMode.Shuffle ? "shuffle" : mode == MusicPlaybackMode.Order ? "sequential" : "repeat",
                c.Mode, layout.ModeX, true, () => CyclePlaybackMode(track), true, mode == MusicPlaybackMode.Track);
        }
        double EntryWidth(string label)
        {
            var probe = new BrowserLabel { Text = label, FontFamily = UI.TextFont, FontSize = c.Time };
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Ceiling(probe.DesiredSize.Width) + MusicLayout.FullControlChrome;
        }
        string? entryLabel = null; double entryWidth = 0;
        {
            double gx = layout.TripletX;
            Add(MediaCommand.Previous, Loc.S("mainwindow_music.previous"), "previous", c.Skip, gx, track.CanPrevious, () => RunMediaCommand(track, MediaCommand.Previous)); gx += c.Skip + layout.ControlGap;
            Add(MediaCommand.PlayPause, track.State == MediaState.Playing ? Loc.S("mainwindow_music.pause") : Loc.S("mainwindow_music.play"), track.State == MediaState.Playing ? "pause" : "play", c.Play, gx, track.CanToggle, () => RunMediaCommand(track, MediaCommand.PlayPause)); gx += c.Play + layout.ControlGap;
            Add(MediaCommand.Next, Loc.S("mainwindow_music.next"), "next", c.Skip, gx, track.CanNext, () => RunMediaCommand(track, MediaCommand.Next));
            if (layout.ShowFullControl)
            {
                double entryRoom = Math.Max(0, layout.BodyWidth - (showVolume ? volumeX + volumeSize + 8 : 0) - MusicLayout.FullControlGap);
                foreach (var label in MusicLayout.FullControlLabels)
                    if ((entryWidth = EntryWidth(label)) <= entryRoom) { entryLabel = label; break; }
            }
        }
        foreach (var (id, slot) in _musicControlButtons)
            slot.Button.Visibility = visibleControls.Contains(id) ? Visibility.Visible : Visibility.Collapsed;
        if (entryLabel is not null)
        {
            if (_musicFullControl is null)
            {
                _musicFullControl = new Button { Style = (Style)FindResource("PanelTextButton"), FontFamily = UI.TextFont, Padding = new Thickness(6, 2, 6, 2),
                    Height = 26, HorizontalContentAlignment = HorizontalAlignment.Right };
                AutomationProperties.SetName(_musicFullControl, MusicLayout.FullControlLabels[0]);
                _musicFullControl.Click += (_, _) =>
                {
                    if (_mediaTrack?.IsAppleMusic == true) EnableAppleMusicControl();
                };
                controls.Children.Add(_musicFullControl);
            }
            var enable = _musicFullControl; enable.IsEnabled = true;
            enable.Width = entryWidth;
            enable.Content = new BrowserLabel { Text = entryLabel, FontFamily = UI.TextFont, FontSize = c.Time, TextWrapping = TextWrapping.NoWrap };
            Canvas.SetLeft(enable, layout.BodyWidth - entryWidth); Canvas.SetTop(enable, (c.Play - 26) / 2);
        }
        if (_musicFullControl is not null) _musicFullControl.Visibility = entryLabel is not null ? Visibility.Visible : Visibility.Collapsed;
        MusicContent.Children.Insert(0, body); _handover.Release(body, motion); UpdateMusicPosition();
    }

    private void StartVolumeWatch()
    {
        if (_volumeWatch is not null)
        {
            if (_volumeWatch.Alive) return;
            StopVolumeWatch();
        }
        if (_media?.CurrentOwner is not { } owner) { StopVolumeWatch(); _volumeLevel = null; _volumeMuted = false; return; }
        if (_volumeWait is not null)
        {
            if (_volumeOwner == owner) return;
            StopVolumeWatch();
        }
        long now = Environment.TickCount64;
        if (now - _volumeOpenAt < 1000) { _volumeLevel = null; _volumeMuted = false; return; }
        _volumeOpenAt = now;
        _volumeLevel = null; _volumeMuted = false;
        if (PlayerVolume.Open(owner, watch: true) is not { } opened) return;
        _volumeOwner = owner;
        opened.Stale += VolumeSessionsChanged;
        if (opened.HasSessions)
        {
            _volumeWatch = opened;
            opened.Changed += VolumeChanged;
            ReadVolume();
        }
        else _volumeWait = opened;
        if (opened.IsStale) VolumeSessionsChanged();
    }

    private void StopVolumeWatch()
    {
        _volumeReadBack?.Stop();
        if (_volumeWait is { } wait)
        {
            wait.Stale -= VolumeSessionsChanged;
            wait.Dispose(); _volumeWait = null;
        }
        if (_volumeWatch is { } watch)
        {
            watch.Changed -= VolumeChanged;
            watch.Stale -= VolumeSessionsChanged;
            watch.Dispose(); _volumeWatch = null;
        }
        _volumeOwner = null;
        _volumeOpenAt = 0;
    }

    private IVolumeLevel? PlayerVolumeNow() =>
        _volumeWatch is { } watch && _volumeOwner is { } owner && owner == _media?.CurrentOwner ? new BorrowedVolume(watch) : OpenVolume();

    private void ScheduleVolumeReadBack()
    {
        if (_volumeReadBack is null)
        {
            _volumeReadBack = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromMilliseconds(260) };
            _volumeReadBack.Tick += (_, _) =>
            {
                _volumeReadBack.Stop();
                if (_volumeWatch is null) return;
                if (Environment.TickCount64 < _volumeIgnoreUntil) return;
                ReadVolume();
                if (MusicContent.IsVisible) { PaintVolumeIcon(_volumeMuted ? 0 : _volumeLevel ?? 0); UpdateVolumeLever(); }
            };
        }
        _volumeReadBack.Stop();
        _volumeReadBack.Start();
    }

    private void ReleaseVolume()
    {
        if (_volumeLever is { IsMouseCaptured: true }) _volumeLever.ReleaseMouseCapture();
        else { _volumeHandle?.Dispose(); _volumeHandle = null; _volumeDragging = false; }
        CloseVolumeLever();
        StopVolumeWatch();
    }

    private int _volumeChangePosted;
    private void VolumeChanged()
    {
        if (Interlocked.Exchange(ref _volumeChangePosted, 1) != 0) return;
        Dispatcher.BeginInvoke(() =>
        {
            Volatile.Write(ref _volumeChangePosted, 0);
            if (_volumeWatch is null) return;
            if (_volumeDragging || _volumeHandle is not null || Environment.TickCount64 < _volumeIgnoreUntil) return;
            ReadVolume();
            if (!MusicContent.IsVisible) return;
            PaintVolumeIcon(_volumeMuted ? 0 : _volumeLevel ?? 0); UpdateVolumeLever();
        });
    }

    private void VolumeSessionsChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (_volumeWatch is null && _volumeWait is null) return;
        StopVolumeWatch();
        StartVolumeWatch();
        if (_musicVolume is null || !MusicContent.IsVisible) return;
        PaintVolumeIcon(_volumeMuted ? 0 : _volumeLevel ?? 0);
        _musicVolume.IsEnabled = _volumeLevel is not null;
        UpdateVolumeLever();
    });

    private void ToggleVolumeMute()
    {
        if (_volumeLevel is null) return;
        if (SetMuted(!_volumeMuted) is not { } muted) return;
        _volumeMuted = muted;
        PaintVolumeIcon(muted ? 0 : (_volumeLevel ?? 0)); UpdateVolumeLever();
    }

    private bool? SetMuted(bool muted)
    {
        var held = _volumeHandle ?? _volumeWatch;
        if (held?.TrySetMuted(muted) is { } written) return written;
        if (ReferenceEquals(held, _volumeWatch)) StopVolumeWatch();
        using var fresh = OpenVolume();
        return fresh?.TrySetMuted(muted);
    }

    private void ReadVolume()
    {
        if (_volumeWatch is not null)
        {
            try { _volumeLevel = _volumeWatch.Level; _volumeMuted = _volumeWatch.Muted; return; }
            catch { StopVolumeWatch(); }
        }
        if (_volumeWait is not null || _media?.CurrentOwner is not { } owner) { _volumeLevel = null; _volumeMuted = false; return; }
        using var volume = PlayerVolume.Open(owner);
        _volumeLevel = volume?.Level; _volumeMuted = volume?.Muted ?? false;
    }

    private void TurnVolume(double delta)
    {
        if (_volumeLevel is not { } current) return;
        WriteVolume(Math.Clamp((float)(current + delta), 0f, 1f));
    }

    private void PaintVolumeIcon(float level, bool force = false)
    {
        int bars = level <= .001 ? 0 : level < .30 ? 1 : level < .70 ? 2 : 3;
        string key = $"{bars}|{_volumeSize}|{_volumeLook.Generation}";
        if (!force && key == _volumeIconKey && _musicVolume?.Content is not null) return;
        _volumeIconKey = key;
        if (_musicVolume is not null && _volumeSize > 0)
            _musicVolume.Content = MusicVisuals.VolumeIcon(level, _volumeSize, UI.Brush(_volumeLook.Secondary), _volumeLook);
    }

    private void ShowVolumeLever(bool open)
    {
        if (_musicVolume is null) return;
        if (open)
        {
            bool stale = _volumePopup is not null && (_volumeLeverBuilt.Generation != Look.Generation || !ReferenceEquals(_volumeLeverBuilt.Accent, _musicAccent));
            if (stale) CloseVolumeLever();
            BuildVolumeLever();
            if (_volumePopup is null) return;
            PlaceVolumeLever();
            _volumePopup.PlacementTarget = _musicVolume;
            _volumePopup.IsOpen = true;
            UpdateVolumeLever();
            return;
        }
        var popup = _volumePopup; var target = _musicVolume;
        if (popup is null || !popup.IsOpen) return;
        _ = Task.Delay(180).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            if (popup.IsOpen && !target.IsMouseOver && !popup.IsMouseOver) popup.IsOpen = false;
        }));
    }

    private void CloseVolumeLever()
    {
        if (_volumePopup is { IsOpen: true } popup) popup.IsOpen = false;
        _volumePopup = null; _volumeLever = null; _volumeFill = null; _volumeKnob = null; _volumeText = null;
        _volumeArrow = null; _volumeBubble = null; _volumeStack = null;
    }

    private void PlaceVolumeLever()
    {
        if (_musicVolume is null || _volumeStack is null || _volumeArrow is null || _volumeBubble is null) return;
        _volumeStack.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double workTop = _monitorOriginPx.Y + _screenWork.Y * _pixelsPerDip;
        bool below = _musicVolume.PointToScreen(new Point(0, 0)).Y - _volumeStack.DesiredSize.Height - 28 < workTop;
        if (below == _volumeLeverBelow) return;
        _volumeLeverBelow = below;
        _volumeStack.Children.Clear();
        if (below)
        {
            _volumeArrow.Data = Geometry.Parse("M 0,7 L 10,0 L 20,7 Z");
            _volumeArrow.Margin = new Thickness(0, 0, 0, -1);
            _volumeStack.Children.Add(_volumeArrow); _volumeStack.Children.Add(_volumeBubble);
        }
        else
        {
            _volumeArrow.Data = Geometry.Parse("M 0,0 L 10,7 L 20,0 Z");
            _volumeArrow.Margin = new Thickness(0, -1, 0, 0);
            _volumeStack.Children.Add(_volumeBubble); _volumeStack.Children.Add(_volumeArrow);
        }
    }

    private void BuildVolumeLever()
    {
        if (_volumePopup is not null) return;
        var look = Look;
        _volumeLeverBuilt = (look, _musicAccent, look.Generation);
        double top = VolumeKnobSize / 2;
        var lever = new Canvas
        {
            Width = 24, Height = VolumeTrackHeight + VolumeKnobSize, HorizontalAlignment = HorizontalAlignment.Center,
            Cursor = Cursors.Hand, Background = Brushes.Transparent
        };
        var rail = new Border { Width = 5, Height = VolumeTrackHeight, CornerRadius = new CornerRadius(2.5), Background = (Brush)FindResource("PanelSeekRail") };
        Canvas.SetLeft(rail, 9.5); Canvas.SetTop(rail, top); lever.Children.Add(rail);
        _volumeFill = new Border { Width = 5, CornerRadius = new CornerRadius(2.5), Background = _musicAccent };
        Canvas.SetLeft(_volumeFill, 9.5); lever.Children.Add(_volumeFill);
        _volumeKnob = new System.Windows.Shapes.Ellipse { Width = VolumeKnobSize, Height = VolumeKnobSize, Fill = (Brush)FindResource("PanelPrimary") };
        Canvas.SetLeft(_volumeKnob, (24 - VolumeKnobSize) / 2); Canvas.SetTop(_volumeKnob, 0); lever.Children.Add(_volumeKnob);
        lever.MouseLeftButtonDown += (_, e) =>
        {
            _volumeHandle = PlayerVolumeNow();
            _volumeDragging = true;
            lever.CaptureMouse(); DragVolume(e);
        };
        lever.MouseMove += (_, e) => { if (lever.IsMouseCaptured) DragVolume(e); };
        void Drop()
        {
            lever.ReleaseMouseCapture();
            _volumeHandle?.Dispose(); _volumeHandle = null;
            if (!_volumeDragging) return;
            _volumeDragging = false; _volumeIgnoreUntil = Environment.TickCount64 + 250;
            ReadVolume();
            if (_volumeLevel is { } level) { PaintVolumeIcon(_volumeMuted ? 0 : level); UpdateVolumeLever(); }
            ScheduleVolumeReadBack();
        }
        lever.MouseLeftButtonUp += (_, _) => Drop();
        lever.LostMouseCapture += (_, _) => Drop();
        _volumeLever = lever;
        _volumeText = new BrowserLabel { FontFamily = UI.TextFont, FontSize = 11, Foreground = UI.Brush(look.Primary), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };
        var stack = new StackPanel { Width = 44, VerticalAlignment = VerticalAlignment.Bottom };
        stack.Children.Add(lever); stack.Children.Add(_volumeText);
        var bubble = new Border { Background = (Brush)FindResource("PanelBubble"), CornerRadius = new CornerRadius(10), Padding = new Thickness(0, 10, 0, 8), Child = stack };
        var arrow = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 0,0 L 10,7 L 20,0 Z"), Fill = (Brush)FindResource("PanelBubble"), Width = 20, Height = 7,
            Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -1, 0, 0)
        };
        var content = new StackPanel { Width = 44, Background = Brushes.Transparent };
        content.Children.Add(bubble); content.Children.Add(arrow);
        content.MouseLeave += (_, _) => ShowVolumeLever(false);
        _volumeBubble = bubble; _volumeStack = content; _volumeArrow = arrow;
        _volumePopup = new Popup
        {
            Placement = PlacementMode.Custom, PlacementTarget = _musicVolume, StaysOpen = true, AllowsTransparency = true, Child = content
        };
        _volumePopup.CustomPopupPlacementCallback = (popupSize, targetSize, _) =>
        {
            double x = (targetSize.Width - popupSize.Width) / 2;
            return _volumeLeverBelow
                ? [new CustomPopupPlacement(new Point(x, targetSize.Height + 4), PopupPrimaryAxis.None)]
                : [new CustomPopupPlacement(new Point(x, -popupSize.Height - 4), PopupPrimaryAxis.None)];
        };
        _volumePopup.Opened += (_, _) => UpdateVolumeLever();
    }

    private void DragVolume(MouseEventArgs e)
    {
        if (_volumeLever is null) return;
        double y = Math.Clamp(e.GetPosition(_volumeLever).Y - VolumeKnobSize / 2, 0, VolumeTrackHeight);
        WriteVolume((float)(1 - y / VolumeTrackHeight));
    }

    private void WriteVolume(float level)
    {
        PlayerVolume? opened = null;
        IVolumeLevel? device = _volumeHandle ?? _volumeWatch;
        if (device is null) { opened = OpenVolume(); device = opened; }
        if (device is null) return;
        try
        {
            bool muted = _volumeMuted;
            if (muted && device.TrySetMuted(false) is { } stillMuted) muted = stillMuted;
            float? written = device.TrySetLevel(level);
            if (written is null)
            {
                StopVolumeWatch();
                opened?.Dispose(); opened = null;
                var fresh = OpenVolume();
                if (fresh is null) return;
                if (fresh.TrySetMuted(false) is { } freshMuted) muted = freshMuted;
                written = fresh.TrySetLevel(level);
                if (_volumeDragging) { _volumeHandle?.Dispose(); _volumeHandle = fresh; }
                else fresh.Dispose();
                if (written is null) return;
            }
            if (written is not { } held) return;
            _volumeMuted = muted; _volumeLevel = held;
            PaintVolumeIcon(muted ? 0 : held); UpdateVolumeLever();
        }
        finally { opened?.Dispose(); }
    }

    private PlayerVolume? OpenVolume() => _media?.CurrentOwner is { } owner ? PlayerVolume.Open(owner) : null;

    private void UpdateVolumeLever()
    {
        if (_volumeFill is null || _volumeKnob is null || _volumeText is null) return;
        float level = Math.Clamp(_volumeLevel ?? 0, 0f, 1f);
        double top = VolumeKnobSize / 2, filled = Math.Round(level * VolumeTrackHeight), height = Math.Max(1, filled);
        _volumeFill.Height = height;
        Canvas.SetTop(_volumeFill, top + VolumeTrackHeight - height);
        Canvas.SetTop(_volumeKnob, Math.Clamp(top + VolumeTrackHeight - filled - VolumeKnobSize / 2, 0, VolumeTrackHeight));
        _volumeText.Text = $"{Math.Round(level * 100)}%";
    }

    private double MusicEqualizerWidth(MusicMetrics c) => MusicTitleFit.EqualizerWidth(c.Equalizer, Settings.MusicEqualizerBars);
    private MusicMarquee PageTitle(MediaTrack track, MusicMetrics c, bool center, bool merge)
    {
        string head = track.Title, tail = "";
        if (merge && track.Artist.Length > 0)
        {
            if (Settings.MusicCaptionOrder == MusicCaptionOrder.ArtistTitle) { head = track.Artist; tail = " · " + track.Title; }
            else tail = " · " + track.Artist;
        }
        var title = new MusicMarquee { Text = head, Tail = tail, AccessibleName = MusicTitleFit.ReadAs(head, tail), TailFontSize = c.Artist, TailForeground = UI.Brush(Look.Secondary), FontSize = c.Title,
            FontWeight = FontWeights.SemiBold, Height = c.TitleLine, CenterWhenFits = center, EdgeWidth = Math.Max(MusicMarquee.Edge, Math.Round(c.Title * .6)), Backdrop = MarqueeBackdrop(compact: false), InkFade = MarqueeInkFade(compact: false) };
        AutomationProperties.SetName(title, MusicTitleFit.ReadAs(head, tail));
        ShowCutText(title, head + tail);
        _musicTitle = title; UpdateLyricScrolling();
        return title;
    }
    private void MusicColumns(Grid body, MusicLayout layout, MediaTrack track, bool lyricColumn, bool hasLyrics, bool synchronized,
        string message, string lyricsStatus, bool rise, bool lyricsArrive)
    {
        var c = layout.Metrics;
        var columns = layout.Columns(lyricColumn, Settings.MusicPageCover, lyricColumn ? _musicInfoShare : null);
        double barsWidth = MusicEqualizerWidth(c), barsTop = (c.TitleLine - c.Equalizer) / 2, barsRoom = MusicTitleFit.CenteredInset(barsWidth);
        bool MeetsBars(double top, double height) => !columns.EqualizerBelow && top < barsTop + c.Equalizer + 2 && top + height > barsTop - 2;
        var upper = new Grid { Height = columns.Height, VerticalAlignment = VerticalAlignment.Top };
        body.Children.Add(upper);
        _musicSplitInfo = null; _musicSplitLyrics = null; _musicSplitGrip = null; _musicSplitBarsClear = 0; _musicSplitTitles = null;
        _musicSplitCover = (columns.Cover, columns.SideCover);
        double artSize = columns.Cover, sideArt = columns.SideCover;
        bool beside = sideArt > 0, coverAbove = artSize > 0;
        var info = new StackPanel { Width = columns.InfoWidth, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        FrameworkElement Art(double size, bool over)
        {
            var art = MusicVisuals.Cover(_mediaCover, size, layout.CoverRadius, outlined: true, look: Look, under: CoverUnder);
            art.HorizontalAlignment = over ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            art.VerticalAlignment = over ? VerticalAlignment.Top : VerticalAlignment.Center;
            if (over) art.Margin = new Thickness(0, 0, 0, c.MiddleGap);
            AutomationProperties.SetName(art, Loc.S("mainwindow_music.album_cover"));
            AttachCoverFocus(art);
            FadeCover(art);
            return art;
        }
        if (coverAbove) info.Children.Add(Art(artSize, over: true));
        var titles = new StackPanel();
        var title = PageTitle(track, c, center: !beside, merge: false); titles.Children.Add(title);
        bool keepAlbum = columns.ShowAlbum && AlbumPending(track);
        var details = (columns.ShowAlbum ? new[] { (Text: track.Artist, Color: Look.Secondary, Keep: false), (Text: track.Album, Color: Look.Tertiary, Keep: keepAlbum) }
            : [(Text: string.Join(" · ", new[] { track.Artist, track.Album }.Where(text => text.Length > 0)), Color: Look.Secondary, Keep: false)])
            .Where(detail => detail.Text.Length > 0 || detail.Keep).ToList();
        foreach (var (text, color, _) in details)
        {
            var line = UI.Fixed(text, c.Artist, c.ArtistLine, color); line.TextAlignment = beside ? TextAlignment.Left : TextAlignment.Center;
            ShowCutText(line, text); titles.Children.Add(line);
        }
        _musicEqualizer = new MusicEqualizer { Bars = Settings.MusicEqualizerBars, Width = barsWidth, Height = c.Equalizer, Color = EqualizerColor };
        if (columns.EqualizerBelow)
        {
            _musicEqualizer.HorizontalAlignment = HorizontalAlignment.Center; _musicEqualizer.Margin = new Thickness(0, columns.EqualizerGap, 0, 0);
            titles.Children.Add(_musicEqualizer);
        }
        else
        {
            _musicEqualizer.HorizontalAlignment = HorizontalAlignment.Right; _musicEqualizer.VerticalAlignment = VerticalAlignment.Top;
            _musicEqualizer.Margin = new Thickness(0, barsTop, 0, 0);
        }
        double over = coverAbove ? artSize + c.MiddleGap : 0;
        double titleTop = (columns.Height - over - c.TitleLine - details.Count * c.ArtistLine) / 2 + over;
        bool titleMeetsBars = !lyricColumn && MeetsBars(titleTop, c.TitleLine);
        if (titleMeetsBars && !beside) title.Margin = new Thickness(barsRoom, 0, barsRoom, 0);
        if (beside)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Art(sideArt, over: false));
            _musicSplitTitlesTrim = sideArt + c.MiddleGap + (titleMeetsBars ? barsRoom : 0);
            titles.Width = Math.Max(0, columns.InfoWidth - _musicSplitTitlesTrim); _musicSplitTitles = titles;
            titles.Margin = new Thickness(c.MiddleGap, 0, 0, 0);
            titles.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(titles); info.Children.Add(row);
        }
        else info.Children.Add(titles);
        upper.Children.Add(info); _musicSplitInfo = info;
        if (!columns.EqualizerBelow) upper.Children.Add(_musicEqualizer);
        if (rise) RiseIn(info);
        var middle = new Grid { VerticalAlignment = VerticalAlignment.Center }; _musicInfo = middle;
        _musicMessage = UI.Fixed(message, c.Lyric, c.LyricLine, Look.Tertiary); ShowCutText(_musicMessage, message);
        _musicMessage.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!lyricColumn)
        {
            _musicMessage.TextAlignment = beside ? TextAlignment.Left : TextAlignment.Center; _musicMessage.Margin = new Thickness(0, c.MiddleGap, 0, 0);
            middle.Children.Add(_musicMessage); info.Children.Add(middle); return;
        }
        double inset = Math.Min(c.MiddleGap, columns.Height / 4);
        upper.Children.Add(MusicLyricsSplitGrip(layout, columns, inset, Settings.MusicPageCover));
        bool timed = hasLyrics && synchronized;
        _musicSplitBarsClear = columns.EqualizerBelow || timed ? 0 : barsRoom;
        if (timed && MeetsBars((columns.Height - c.LyricLine) / 2, c.LyricLine)) _musicMessage.Margin = new Thickness(0, 0, barsRoom, 0);
        middle.HorizontalAlignment = HorizontalAlignment.Left;
        middle.Width = Math.Max(0, columns.LyricsWidth - _musicSplitBarsClear);
        middle.Margin = new Thickness(columns.LyricsX, 0, 0, 0);
        upper.Children.Add(middle); _musicSplitLyrics = middle;
        var lyricsVisibility = message.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        if (timed)
        {
            middle.Children.Add(BuildTimedLyrics(c, columns.CurrentLyric, columns.CurrentLine, columns.WrapLines, columns.Height, TextAlignment.Left, lyricsVisibility,
                columns.Height, (top, height) => !columns.EqualizerBelow && top < barsTop + c.Equalizer && top + height > barsTop, barsRoom));
        }
        else if (hasLyrics)
        {
            var text = UI.Line(_lyrics.Instrumental && _lyrics.Lines.Count == 0 ? "♪" : string.Join("\n", _lyrics.Lines.Select(line => line.Text)), c.Lyric, Look.Secondary);
            text.TextWrapping = TextWrapping.Wrap; text.LineHeight = c.LyricLine; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            var lyrics = new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalAlignment = VerticalAlignment.Center, Height = Math.Max(1, Math.Floor(columns.Height / c.LyricLine)) * c.LyricLine, CanContentScroll = false, Visibility = lyricsVisibility };
            AutomationProperties.SetName(lyrics, Loc.S("common.lyrics")); middle.Children.Add(lyrics);
        }
        else if (lyricsStatus.Length > 0)
        {
            var status = LyricsStatusBlock(lyricsStatus, c.Lyric, c.LyricLine, center: false);
            status.Visibility = lyricsVisibility;
            middle.Children.Add(status);
        }
        middle.Children.Add(_musicMessage);
        if (lyricsArrive) { var fade = Soft.Fade(0, 1, Soft.Move, Soft.Follow); fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop; middle.BeginAnimation(OpacityProperty, fade); }
    }
    private static void ShowCutText(MusicMarquee title, string text)
    {
        title.SetValue(SuppressToolTipsProperty, false);
        title.ToolTip = text.Length > 0 ? text : null;
        title.ToolTipOpening += (_, e) => { if (!title.Overflows) e.Handled = true; };
    }
    private static void ShowCutText(TextBlock block, string text)
    {
        block.SetValue(SuppressToolTipsProperty, false);
        block.ToolTip = text.Length > 0 ? text : null;
        block.ToolTipOpening += (_, e) => { if (!UI.IsCut(block)) e.Handled = true; };
    }
    private async Task CyclePlaybackMode(MediaTrack track)
    {
        if (_commandBusy || _mediaTrack?.Id != track.Id || _media is null) return;
        _commandBusy = true;
        try
        {
            var next = MusicPlaybackModes.Next(_mediaTrack);
            if (!await _media.SetPlaybackModeAsync(track.Id, next)) ShowMusicError(Loc.S("mainwindow_music.the_player_did_not_accept_this"));
            await _media.RefreshAsync();
        }
        finally { _commandBusy = false; }
    }
    private void EnableAppleMusicControl()
    {
        if (_media is not { AppleMusicFullControl: false } media) return;
        var dialog = new AppleMusicControlWindow(Settings.Theme) { Owner = this };
        if (dialog.ShowModal() != true || _media != media) return;
        media.EnableAppleMusicFullControl();
        _musicRenderKey = ""; if (IsMusicPage) RenderMusic();
    }

    private async Task RunMediaCommand(MediaTrack track, MediaCommand command)
    {
        if (_commandBusy || _mediaTrack?.Id != track.Id) return;
        _commandBusy = true;
        try { if (_media is not null && !await _media.CommandAsync(track, command)) ShowMusicError(Loc.S("mainwindow_music.the_player_did_not_accept_this")); }
        finally { _commandBusy = false; }
    }
    private void BeginSeek(Slider seek)
    {
        if (seek != _musicSeek || _mediaTrack is not { CanSeek: true, HasTimeline: true }) return;
        if (!_seeking) { _seeking = true; _seekTrack = _mediaTrack; }
        _seekPreviewMuted = false;
        if (seek is MusicSeekSlider musicSeek) musicSeek.Seeking = true;
        UpdateSeekLabels(seek.Value);
    }
    private async Task CommitSeek()
    {
        if (!_seeking || _musicSeek is null) return;
        var track = _seekTrack; double value = _musicSeek.Value; _seeking = false; _seekTrack = null;
        if (_musicSeek is MusicSeekSlider musicSeek) musicSeek.Seeking = false;
        var media = _media;
        bool same = track is not null && track.Id == _mediaTrack?.Id && SameMediaSong(track, _mediaTrack);
        var request = same && media is not null ? _seekPreview.Begin(track!, value, DateTimeOffset.UtcNow) : null;
        ClearSeekPreview(instant: false);
        _seekPreviewMuted = true; _seekPreviewMutedX = Mouse.GetPosition(_musicSeek).X;
        if (_musicSeek.IsMouseCaptured) _musicSeek.ReleaseMouseCapture();
        if (request is not null && track is not null && media is not null)
        {
            UpdateMusicPosition();
            if (!await media.SeekAsync(track, value) && _seekPreview.Cancel(request))
            {
                UpdateMusicPosition();
                ShowMusicError(Loc.S("mainwindow_music.the_player_did_not_accept_the"));
            }
        }
        if (IsMusicPage) RenderMusic();
    }
    private static bool SameMediaSong(MediaTrack first, MediaTrack second) => MediaRouting.SameSong(first, second);
    private void ShowMusicError(string error)
    {
        if (_musicMessage is null) return;
        _musicMessage.Text = error; _musicMessage.ToolTip = error; _musicMessage.Visibility = Visibility.Visible;
        if (_musicInfo is not null) foreach (UIElement child in _musicInfo.Children) child.Visibility = ReferenceEquals(child, _musicMessage) ? Visibility.Visible : Visibility.Collapsed;
    }
    private static string MusicTime(TimeSpan time) => MusicSeekSlider.FormatTime(time);
    private void PreviewSeekLyric(Slider seek)
    {
        if (_seekPreviewMuted && Math.Abs(Mouse.GetPosition(seek).X - _seekPreviewMutedX) < 4) return;
        _seekPreviewMuted = false;
        if (seek is not MusicSeekSlider slider || _mediaTrack is not { HasTimeline: true } track || !_lyrics.Synced || _lyrics.Lines.Count == 0)
        { ClearSeekPreview(); return; }
        double fraction = slider.Seeking ? slider.Value : Math.Clamp(Mouse.GetPosition(slider).X / Math.Max(1, slider.ActualWidth), 0, 1);
        double seconds = track.Duration.TotalSeconds * fraction;
        int index = _lyrics.IndexAt(track, seconds);
        if (index < 0) { ClearSeekPreview(); return; }
        if (index != _seekPreviewIndex)
        {
            _seekPreviewIndex = index; _seekPreviewAt = seconds;
            UpdateMusicPosition();
            return;
        }
        if (_seekPreviewAt is { } last && Math.Abs(seconds - last) < .05) return;
        _seekPreviewAt = seconds;
        UpdateMusicPosition();
    }

    private void ClearSeekPreview(bool instant = true)
    {
        if (_seekPreviewAt is null) return;
        _seekPreviewAt = null; _seekPreviewIndex = -1;
        if (instant) _lyricShown = "";
        UpdateMusicPosition();
    }
    private void UpdateSeekLabels(double fraction)
    {
        if (_mediaTrack is not { HasTimeline: true } track || _musicElapsed is null || _musicDuration is null) return;
        var position = TimeSpan.FromSeconds(track.Duration.TotalSeconds * fraction);
        int elapsedSec = (int)Math.Max(0, position.TotalSeconds);
        int durationSec = (int)Math.Max(0, track.Duration.TotalSeconds);
        if (elapsedSec != _lastElapsedSec)
        {
            _lastElapsedSec = elapsedSec;
            _musicElapsed.Text = MusicTime(position);
            AutomationProperties.SetName(_musicElapsed, Loc.S("mainwindow_music.elapsed") + _musicElapsed.Text);
        }
        if (durationSec != _lastDurationSec)
        {
            _lastDurationSec = durationSec;
            _musicDuration.Text = MusicTime(track.Duration);
            AutomationProperties.SetName(_musicDuration, Loc.S("mainwindow_music.duration") + _musicDuration.Text);
        }
    }
    private bool _seekMovePending;
    private long _pageFrameTick, _seekSetTick;
    private double _seekMoveTo;
    private void MoveSeek(double value)
    {
        long tick = Environment.TickCount64;
        if (tick - _pageFrameTick > 100 || tick - _seekSetTick > 1000) { SetSeek(value); return; }
        _seekMoveTo = value;
        if (_seekMovePending) return;
        _seekMovePending = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            _seekMovePending = false;
            if (_expanded && IsMusicPage && !_seeking && _musicSeek is not null) SetSeek(_seekMoveTo);
        });
    }
    private void SetSeek(double value)
    {
        if (_musicSeek is null) return;
        _seekSetTick = Environment.TickCount64;
        _updatingSeek = true; _musicSeek.Value = value; _updatingSeek = false;
        UpdateSeekLabels(_musicSeek.Value);
    }
    private void UpdateMusicPosition()
    {
        if (_mediaTrack is not { } track || track.State == MediaState.Stopped) { MusicIndicator.Visibility = Visibility.Collapsed; return; }
        var now = DateTimeOffset.UtcNow;
        var position = _seekPreview.Position(track, now);
        bool page = _expanded && IsMusicPage;
#if MEM_BENCH
        if ((MemBench.Hold & 8) == 0)
#endif
        if (page && !_seeking && _musicSeek is not null) MoveSeek(track.Duration > TimeSpan.Zero ? position.TotalSeconds / track.Duration.TotalSeconds : 0);
        var preview = _seekPreviewAt;
        var (words, sweep) = preview is { } at
            ? _lyrics.Karaoke(track, TimeSpan.FromSeconds(at), null, Settings.MusicSimulatedKaraoke)
            : _lyrics.Karaoke(track, position, _lyricHold, Settings.MusicSimulatedKaraoke);
        _karaokeWords = words;
        string currentLine;
        if (page && _lyricCurrent is not null)
        {
            var window = preview is { } seen
                ? _lyrics.Around(track, TimeSpan.FromSeconds(seen), _lyricBefore.Count, _lyricAfter.Count)
                : CurrentLyricWindow(track, position, _lyricBefore.Count, _lyricAfter.Count);
            currentLine = window.Current;
#if MEM_BENCH
            if ((MemBench.Hold & 16) == 0)
#endif
            UpdateTimedLyrics(window.Current, window.Before, window.After, words, preview is null ? Animated(sweep) : sweep with { Rate = 0 });
        }
        else currentLine = CurrentLyrics(track).Current;
#if MEM_BENCH
        if ((MemBench.Hold & 32) != 0 && _expanded) return;
#endif
        if (CompactLyrics && !_trackInPart && !PausedHides(PausedMusicHide.Text) && _compactLyric != currentLine)
        {
            _compactLyric = currentLine;
            _compactTitleRested = null;
            string compactText = CompactLyricText(track, currentLine);
            if (_compactMarquee is not null && !CompactColumnMode)
            {
                if (!TextFollowsLength)
                {
                    _compactMarquee.Text = compactText;
                }
                else if (_compactFollowSpec.Ready)
                {
                    var f = _compactFollowSpec;
                    double textWidth = LyricRoomWidth(compactText, _compactMarquee.FontSize);
                    double newSlot = f.HasQuotaStrip && textWidth > 0
                        ? CompactMusicLayout.MeasuredTextSlot(textWidth)
                        : CompactMusicLayout.FollowSlot(textWidth, f.Scale);
                    double natural = CompactMusicLayout.NaturalWidth(f.Scale, f.Media, f.SteadyRings, true, f.FixedFace, f.StripWidth, f.Dpi, f.Equalizer, f.Bars, f.ShowCover, f.RingDiameter, newSlot, f.RingsWidth);
                    double newWanted = CompactMusicLayout.FollowWidth(natural, f.SteadyWanted, FollowContentLimit(Collapsed));
                    if (Math.Abs(newWanted - _compactWanted) <= .5 && (!f.HasQuotaStrip || Math.Abs(newSlot - _compactTextSlot) <= .5))
                    {
                        _compactTextSlot = newSlot;
                        _compactMarquee.Text = compactText;
                    }
                    else
                    {
                        _compactWanted = newWanted;
                        var before = Collapsed.Surface;
                        FitCompactToContent();
                        if (Equals(Collapsed.Surface, before) && _compactMarquee is not null)
                        {
                            _compactTextSlot = newSlot;
                            _compactMarquee.Text = compactText;
                        }
                    }
                }
                else { RenderCompact(); FitCompactToContent(); }
            }
            else { RenderCompact(); if (TextFollowsLength) FitCompactToContent(); }
        }
        bool compactKaraoke = CompactLyrics && !PausedHides(PausedMusicHide.Text)
            && CompactLyricText(track, currentLine) == currentLine
            && _compactMarquee is not null && _compactMarquee.Text == currentLine;
        _karaokeCompact = compactKaraoke && words is not null;
        if (_compactMarquee is not null) _compactMarquee.Karaoke(compactKaraoke ? words : null, compactKaraoke ? Animated(sweep) : default);
        var targetMarquee = page ? _lyricCurrent : (_karaokeCompact ? _compactMarquee : null);
        if (Animates && track.Advancing && targetMarquee is not null && words is not null && MusicPresentationVisible
            && (sweep.Rate > 0 || !targetMarquee.SweepSettled))
        { _karaokePage = page; RowFrames.Start(this, KaraokeFrame, page ? PageKaraokeRate : RowKaraokeRate); }
        MusicIndicator.Visibility = !_expanded && !IsIconHidden && EffectiveStyle == CompactStyle.Line && Settings.MusicIndicatorProgress && track.State != MediaState.Stopped && track.HasTimeline ? Visibility.Visible : Visibility.Collapsed;
        if (MusicIndicator.Visibility != Visibility.Visible) return;
        double length = double.IsFinite(Collapsed.Surface.Width) ? Math.Max(0, Collapsed.Surface.Width) : 0;
        double progress = track.HasTimeline && track.Duration > TimeSpan.Zero ? Math.Clamp(position.TotalSeconds / track.Duration.TotalSeconds, 0, 1) : 0;
        if (_frame.Across) MusicIndicator.Height = length * progress; else MusicIndicator.Width = length * progress;
    }
    private LyricSweep Animated(LyricSweep sweep) => Animates ? sweep : sweep with { Rate = 0 };
    private static readonly Func<MemoryPlan, int> PageKaraokeRate = static plan => plan.PageKaraokeFrames, RowKaraokeRate = static plan => plan.RowKaraokeFrames;
    private bool KaraokeFrame(double now)
    {
        if (_mediaTrack is not { } track || !track.Advancing || !Animates || !MusicPresentationVisible) return false;
        if (_seekPreviewAt is not null) return false;
        bool page = _expanded && IsMusicPage;
        var target = page ? _lyricCurrent : (_karaokeCompact ? _compactMarquee : null);
        if (target is null) return false;
        if (page != _karaokePage) { _karaokePage = page; RowFrames.Start(this, KaraokeFrame, page ? PageKaraokeRate : RowKaraokeRate); }
        if (now - _karaokeFrameAt < .008) return true;
        _karaokeFrameAt = now;
        var (words, sweep) = _lyrics.Karaoke(track, _seekPreview.Position(track, DateTimeOffset.UtcNow), _lyricHold, Settings.MusicSimulatedKaraoke);
        if (!ReferenceEquals(words, _karaokeWords)) { UpdateMusicPosition(); return words is not null; }
        if (words is null) return false;
#if MEM_BENCH
        if (page && (MemBench.Hold & 2) != 0) return true;
#endif
        if (page) _pageFrameTick = Environment.TickCount64;
        target.Karaoke(words, sweep);
        return sweep.Rate > 0 || !target.SweepSettled;
    }
    private (string Previous, string Current, string Next) CurrentLyrics(MediaTrack track)
    {
        if (!NeedsLyrics || track.State == MediaState.Stopped) return ("", "", "");
        return _lyrics.At(track, DateTimeOffset.UtcNow, _lyricHold);
    }
    private bool TextFollowsLength => Settings.MusicText switch
    {
        CompactMusicText.Lyrics => Settings.MusicLyricAutoWidth,
        CompactMusicText.Title => Settings.MusicTitleAutoWidth,
        _ => false
    } && Settings.CompactAutoWidth(EffectiveStyle) && !CompactColumnMode;
    private double CompactTextWidth(string text, double size) => text.Length == 0 ? 0
        : CompactText.Width(text, Fonts.Face(UiFontRole.Panel, FontWeights.Normal), size, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    private const double BriefLine = 3;
    private (string Text, double Size) _lyricRoomFor;
    private double _lyricRoom;
    private double LyricRoomWidth(string text, double size)
    {
        double own = CompactTextWidth(text, size);
        if (_lyricRoomFor == (text, size)) return Math.Max(own, _lyricRoom);
        double room = own;
        if (own < _lyricRoom && _lyricRoomFor.Size == size && CompactLyrics && !_trackInPart && text.Length > 0 && text == _compactLyric
            && _mediaTrack is { State: MediaState.Playing } track && _lyrics.Following(track, DateTimeOffset.UtcNow, _lyricHold) is { } next && next.In <= BriefLine)
        {
            double coming = CompactTextWidth(next.Text, size);
            if (coming > own) room = Math.Min(_lyricRoom, coming);
        }
        _lyricRoomFor = (text, size); _lyricRoom = room;
        return room;
    }
    private double FollowContentLimit(CollapsedShape shape)
    {
        var style = shape.Style;
        var (monitor, work) = style == CompactStyle.Capsule ? (_screenMonitor, _screenWork) : (MonitorBoundsDip, WorkDip);
        double span = CollapsedGeometry.WidthRange(style, monitor, work, _scale).Max;
        double insets = CollapsedGeometry.SurfaceWidth(style, shape.Surface.Height, 1, _scale) - 1;
        return double.IsFinite(span) && span > 0 ? Math.Max(0, span - Math.Max(0, insets)) : double.PositiveInfinity;
    }
    private string TrackCaption(MediaTrack track) => track.CaptionFor(Settings.MusicCaptionOrder);
    private TextBlock LyricsStatusBlock(string text, double font, double line, bool center)
    {
        var block = UI.Fixed(text, font, line, Look.Tertiary);
        block.TextAlignment = center ? TextAlignment.Center : TextAlignment.Left;
        block.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(block, text);
        return block;
    }
    private CompactMusicText CompactTextMode => _trackInPart ? CompactMusicText.Title : Settings.MusicText;
    private string CompactMusicLine(MediaTrack track)
    {
        var mode = CompactTextMode;
        if (mode == CompactMusicText.None) return "";
        if (mode == CompactMusicText.Title) return TrackCaption(track);
        _compactLyric = CurrentLyrics(track).Current;
        return CompactLyricText(track, _compactLyric);
    }
    private string CompactLyricText(MediaTrack track, string line)
    {
        if (Settings.MusicInstrumentalTitle && _lyrics.Instrumental) return TrackCaption(track);
        if (line.Length > 0) return line;
        if (_lyricsState != MusicLyricsState.None && LyricsStatusLabel is { Length: > 0 } status) return status;
        return TrackCaption(track);
    }
    private bool LyricsAwaitTimeline(MediaTrack track)
    {
        var now = DateTimeOffset.UtcNow;
        return !track.HasTimeline && (track.TimelinePending || _timelineHold.Holds(now)) && now - _songChangedAt < LyricsWait
            && _lyrics.Synced && _lyrics.Lines.Count > 0;
    }
    private LyricWindow CurrentLyricWindow(MediaTrack track, TimeSpan position, int before, int after)
    {
        if (!NeedsLyrics || track.State == MediaState.Stopped) return LyricWindow.Empty;
        if (LyricsAwaitTimeline(track)) return _lyrics.Around(0, before, after);
        return _lyrics.Around(track, position, before, after, _lyricHold);
    }
    internal Color? CoverColor => _mediaCover is not null && _mediaTrack is { State: not MediaState.Stopped } ? _coverAccent : null;
    private MusicMarquee CompactTitle(string text, double width, CompactMusicLayout layout)
    {
        var title = new MusicMarquee { Text = text, Width = width, Height = layout.TextHeight, FontSize = layout.TextFont, EdgeWidth = layout.TextEdge,
            ScrollAllowed = layout.TextScrolls, Backdrop = MarqueeBackdrop(compact: true), InkFade = MarqueeInkFade(compact: true),
            Middle = CompactLine.Middle(layout.TextHeight, VisualTreeHelper.GetDpi(this).DpiScaleX),
            Laps = true, Rested = text.Length > 0 && text == _compactTitleRested };
        title.Finished += () => { if (ReferenceEquals(_compactMarquee, title)) _compactTitleRested = title.Text; };
        return title;
    }
    private void ReplayCompactTitle() { _compactTitleRested = null; _compactMarquee?.Replay(); }

    private void RenderCompactMusic()
    {
        var shape = Collapsed; _compactRendered = shape;
        double scale = CompactMusicLayout.SafeScale(shape.Scale);
        double contentWidth = CompactContentWidth(shape);
        var soundingApp = CompactSoundingApp;
        bool showingSounding = soundingApp is not null;
        bool media = Settings.ShowsMusic(EffectiveStyle) && _mediaTrack is { State: not MediaState.Stopped };
        bool hasMusic = media || showingSounding;
        bool showCover = showingSounding ? Settings.MusicCompactCover : (Settings.MusicCompactCover && !PausedHides(PausedMusicHide.Cover));
        bool hideText = !showingSounding && PausedHides(PausedMusicHide.Text);
        bool equalizer = CompactEqualizerShown;
        string text = showingSounding
            ? (Settings.MusicText == CompactMusicText.None ? "" : CompactSoundingLabel(soundingApp!))
            : (media && !hideText ? CompactMusicLine(_mediaTrack!) : "");
        bool steadyText = showingSounding ? Settings.MusicText != CompactMusicText.None : (media && !hideText && CompactTextMode != CompactMusicText.None);
        _compactSoundingKey = showingSounding ? $"{soundingApp!.Key}|{CompactSoundingLabel(soundingApp)}" : "";
        var apps = Settings.ShowsSummary(EffectiveStyle) ? Settings.EnabledApps : [];
        var steadyItems = Settings.ShowsSummary(EffectiveStyle) ? QuotaRings(Settings.EnabledApps) : [];
        var clock = Settings.ShowsClock(EffectiveStyle) ? new ClockFace(Settings.ClockStyle, Settings.Clock24Hour, Settings.ClockSeconds, ClockFace.Palette(Settings, CoverColor, Look), DateTime.Now, scale, Look, ClockDate.Of(Settings)) { Dpi = VisualTreeHelper.GetDpi(this).DpiScaleX } : null;
        var transfer = TransferBadge(scale);
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var devices = CompactDevices(scale);
        double devicesWidth = devices is null ? 0 : DevicePixels.Up(devices.PreferredWidth, dpi);
        var weather = CompactWeather(scale);
        double weatherWidth = weather?.Width ?? 0;
        var notices = CompactAttention(scale, 0);
        double noticesWidth = notices?.Width ?? 0;
        var agenda = CompactAgenda(scale);
        double agendaWidth = agenda?.Width ?? 0;
        var dock = CompactDockBadge(scale);
        double dockWidth = dock?.Width ?? 0;
        double transferWidth = transfer?.Width ?? 0, fixedFace = FixedFace(scale, clock?.ReservedWidth ?? 0, transferWidth, devicesWidth, weatherWidth, noticesWidth, agendaWidth, dockWidth);
        var strip = Settings.ShowsMonitor(EffectiveStyle) ? new MonitorStrip(Settings.CompactReadings, MonitorThemeColors.Strip(Settings, Look), scale,
            !(hasMusic && showCover) && !equalizer && apps.Count == 0 && text.Length == 0 && clock is null && transfer is null && devices is null && weather is null && notices is null && agenda is null && dock is null, _stripPresence, dpi, _stripUnavailable = _stripAdmission.Hidden, _stripAdmission, coreDisplay: Settings.CoreDisplay, free: Settings.MonitorShowFree, matrixColumns: Settings.CoreMatrixColumns,
                coreCount: _app.Monitor?.Latest?.Cpu.OrDefault?.Cores.Count ?? 0, combineRates: Settings.CompactCombineRates, combineTotals: Settings.CompactCombineTotals) : null;
        _stripLayout = _stripAdmission.Layout;
        double ringDiameter = QuotaRing.Diameter(Settings.QuotaRingStyle);
        double noticesWhole = noticesWidth, devicesWhole = devicesWidth;
        double leastFace = fixedFace;
        if (!Settings.CompactAutoWidth(EffectiveStyle) && (notices is not null || agenda is not null || devices is not null))
        {
            double given = GivenContentWidth();
            double noticesLeast = notices is null ? 0 : Math.Min(noticesWhole, CompactAttention(scale, AttentionLevels - 1)?.Width ?? noticesWhole);
            if (notices is not null) notices = CompactAttention(scale, 0);
            double devicesLeast = devices is null ? 0 : Math.Min(devicesWhole, DevicePixels.Up(devices.LeastWidth, dpi));
            double agendaLeast = agenda is null ? 0 : Math.Min(agendaWidth, CompactAgendaLeast(scale));
            leastFace = FixedFace(scale, clock?.ReservedWidth ?? 0, transferWidth, devicesLeast, weatherWidth, noticesLeast, agendaLeast, dockWidth);
            double ringNeed = apps.Count > 0 ? CompactMusicLayout.RingSizeFor(ringDiameter, scale) : 0, readingNeed = CompactSpacing.Minimum(strip?.ItemWidths() ?? [], strip?.Gap ?? 0);
            double ringsWhole = apps.Count == 0 ? 0 : apps.Count * ringNeed + (apps.Count - 1) * CompactMusicLayout.Whole(8 * CompactMusicLayout.SafeScale(scale));
            double readingsWhole = strip is null ? 0 : Math.Max(readingNeed, strip.PreferredWidth);
            double lack = CompactMusicLayout.RequiredWidth(scale, hasMusic, steadyText, fixedFace, ringsWhole, readingsWhole, equalizer, Settings.EqualizerBars, showCover) - given;
            if (lack > .5)
            {
                var gives = ShrinkShares(lack, [(ringsWhole + readingsWhole, ringNeed + readingNeed), (noticesWhole, noticesLeast), (devicesWhole, devicesLeast), (agendaWidth, agendaLeast)]);
                double Window(double whole, double give, double least) => give <= 0 ? whole : Math.Max(least, DevicePixels.Down(whole - give, dpi));
                noticesWidth = Window(noticesWhole, gives[1], noticesLeast);
                devicesWidth = Window(devicesWhole, gives[2], devicesLeast);
                if (agenda is not null && gives[3] > 0)
                {
                    agenda = CompactAgendaFitted(scale, agenda, agendaWidth - gives[3]);
                    agendaWidth = agenda?.Width ?? 0;
                }
                fixedFace = FixedFace(scale, clock?.ReservedWidth ?? 0, transferWidth, devicesWidth, weatherWidth, noticesWidth, agendaWidth, dockWidth);
            }
        }
        var layout = CompactMusicLayout.Calculate(contentWidth, scale, hasMusic, apps.Count, text.Length > 0, fixedFace, strip?.PreferredWidth ?? 0, equalizer, Settings.EqualizerBars, showCover, ringDiameter);
        double detailGap = Settings.ShowsQuotaDetails ? Math.Round(12 * layout.Scale) : layout.RingGap;
        var quotaStrip = Settings.ShowsQuotaDetails && apps.Count > 0
            ? new QuotaStrip(QuotaDetailItems(apps), layout, detailGap, dpi, Look) : null;
        var steadyQuotaStrip = quotaStrip;
        int steadyRings = apps.Count;
        double wanted = CompactMusicLayout.NaturalWidth(scale, hasMusic, steadyRings, steadyText, fixedFace, strip?.PreferredWidth ?? 0, dpi, equalizer, Settings.EqualizerBars, showCover, ringDiameter, ringsWidth: steadyQuotaStrip?.PreferredWidth ?? 0);
        double textSlot = 0;
        double steadyWanted = wanted;
        _compactFollowSpec = default;
        if (steadyText && TextFollowsLength)
        {
            double textWidth = LyricRoomWidth(text, layout.TextFont);
            textSlot = steadyQuotaStrip is not null && textWidth > 0
                ? CompactMusicLayout.MeasuredTextSlot(textWidth)
                : CompactMusicLayout.FollowSlot(textWidth, scale);
            double natural = CompactMusicLayout.NaturalWidth(scale, hasMusic, steadyRings, steadyText, fixedFace, strip?.PreferredWidth ?? 0, dpi, equalizer, Settings.EqualizerBars, showCover, ringDiameter, textSlot, steadyQuotaStrip?.PreferredWidth ?? 0);
            wanted = CompactMusicLayout.FollowWidth(natural, steadyWanted, FollowContentLimit(shape));
            _compactFollowSpec = (true, scale, hasMusic, steadyRings, fixedFace, strip?.PreferredWidth ?? 0, dpi, equalizer, Settings.EqualizerBars, showCover, ringDiameter, steadyQuotaStrip?.PreferredWidth ?? 0, steadyWanted, steadyQuotaStrip is not null);
        }
        _compactTextSlot = textSlot;
        var readingWidths = strip?.ItemWidths() ?? [];
        double requiredRing = steadyQuotaStrip is not null ? layout.RingSize
            : steadyRings > 0 ? CompactMusicLayout.RingSizeFor(ringDiameter, scale) : 0;
        double required = CompactMusicLayout.RequiredWidth(scale, hasMusic, steadyText, leastFace,
            requiredRing, CompactSpacing.Minimum(readingWidths, strip?.Gap ?? 0), equalizer, Settings.EqualizerBars, showCover);
        if (double.IsNaN(_compactWanted) || Math.Abs(wanted - _compactWanted) > .5 || Math.Abs(required - _compactRequired) > .5)
        { _compactWanted = wanted; _compactRequired = required; Dispatcher.BeginInvoke(DispatcherPriority.Background, FitCompactToContent); }
        double row = layout.RowHeight, unit = CompactMusicLayout.Gap(scale);
        var grid = new Grid { Width = SnapDown(contentWidth, dpi), Height = row };
        bool hasCover = hasMusic && showCover && layout.CoverWidth >= layout.CoverSize - .001, hasEqualizer = equalizer && layout.EqualizerWidth >= layout.EqualizerSize - .001;
        bool hasFixed = fixedFace > 0 && layout.ClockWidth >= fixedFace - .001;
        bool hasClock = clock is not null && hasFixed, hasTransfer = transfer is not null && hasFixed, hasDevices = devices is not null && hasFixed, hasNotices = notices is not null && hasFixed, hasAgenda = agenda is not null && hasFixed, hasDock = dock is not null && hasFixed, hasText = layout.TextWidth > 0 && text.Length > 0;
        double titleWanted = hasText ? layout.TextWidth : 0;
        if (hasText && quotaStrip is not null && textSlot > 0) titleWanted = textSlot;
        double shortest = CompactMusicLayout.Whole(CompactMusicLayout.MinimumText * scale);
        double titleFirst = textSlot > 0 ? textSlot : CompactMusicLayout.Whole(CompactSpacing.TitleMax * scale);
        double titleShare = hasText ? Math.Min(titleWanted, Math.Max(shortest, titleFirst)) : 0;
        double titleFloor = hasText ? Math.Min(shortest, titleWanted) : 0;
        IReadOnlyList<double> ringWidths = quotaStrip is not null ? quotaStrip.ItemWidths : apps.Select(_ => layout.RingSize).ToList();
        bool hasRings = ringWidths.Count > 0, hasReadings = readingWidths.Count > 0;
        bool hasWeather = hasFixed && weather is not null;
        int parts = (hasWeather ? 1 : 0) + (hasCover ? 1 : 0) + (hasEqualizer ? 1 : 0) + (hasClock ? 1 : 0) + (hasTransfer ? 1 : 0) + (hasDevices ? 1 : 0) + (hasNotices ? 1 : 0) + (hasAgenda ? 1 : 0) + (hasDock ? 1 : 0) + (hasText ? 1 : 0) + (hasRings ? 1 : 0) + (hasReadings ? 1 : 0);
        double others = (hasWeather ? weatherWidth : 0) + (hasCover ? layout.CoverSize : 0) + (hasEqualizer ? layout.EqualizerSize : 0) + (hasClock ? clock!.ReservedWidth : 0) + (hasTransfer ? transferWidth : 0) + (hasDevices ? devicesWidth : 0) + (hasNotices ? noticesWidth : 0) + (hasAgenda ? agendaWidth : 0) + (hasDock ? dockWidth : 0) + Math.Max(0, parts - 1) * unit;
        double pool = SnapDown(contentWidth, dpi) - others - titleShare;
        double ringGap = quotaStrip is not null ? detailGap : layout.RingGap;
        double needed = CompactSpacing.Minimum(ringWidths, ringGap) + CompactSpacing.Minimum(readingWidths, strip?.Gap ?? 0);
        if (pool < needed) pool += Math.Min(needed - pool, Math.Max(0, titleShare - titleFloor));
        double readingMinimum = CompactSpacing.Minimum(readingWidths, strip?.Gap ?? 0);
        IReadOnlyList<double> ringSlots = quotaStrip is null ? ringWidths
            : CompactSpacing.DetailSlots(ringWidths, ringGap, layout.RingSize, pool, readingMinimum);
        var (rings, readings) = CompactSpacing.Share(ringSlots, ringGap, readingWidths, strip?.Gap ?? 0, pool);
        if (quotaStrip is not null && ringSlots != ringWidths && rings.Window > 0)
            rings.Travel = Math.Max(0, quotaStrip.PreferredWidth - rings.Window);
        double flow = CompactFlow();
        double ringCut = 0, readingCut = 0;
        if (flow <= 0) { _restRings = rings.Window; _restReadings = readings.Window; _restHeld = true; }
        else
        {
            var live = CompactSpacing.ShareFlowing(ringSlots, ringGap, readingWidths, strip?.Gap ?? 0, pool);
            bool rising = FlowRising;
            if (!rising) _restHeld = false;
            else if (!_restHeld) { _restRings = rings.Window; _restReadings = readings.Window; _restHeld = true; }
            (int Count, double Window, int Gaps, double Travel) Blend((int Count, double Window, int Gaps, double Travel) whole, (int Count, double Window, int Gaps, double Travel) now, double rest)
                => (now.Count, RowFlow.Window(rising && rest >= 0 ? rest : whole.Window, now.Window, flow), 0, 0);
            rings = Blend(rings, live.First, _restRings); readings = Blend(readings, live.Second, _restReadings);
            ringCut = CompactSpacing.CutFade(ringWidths, ringGap, rings.Window, Math.Min(layout.RingEdge, unit));
            readingCut = CompactSpacing.CutFade(readingWidths, strip?.Gap ?? 0, readings.Window, Math.Min(Snap(layout.TextEdge, dpi), unit));
        }
        var shown = new List<(object Part, CompactSpacing.Part Size)>();
        if (hasCover) shown.Add(("cover", new(layout.CoverSize)));
        foreach (var part in Settings.CompactOrder(EffectiveStyle))
        {
            if (part == CompactPart.Weather && hasWeather) shown.Add((part, new(weatherWidth)));
            if (part == CompactPart.Rings && rings.Window > 0) shown.Add((part, new(rings.Window)));
            else if (part == CompactPart.Music && hasText) shown.Add((part, new(0)));
            else if (part == CompactPart.Monitor && readings.Window > 0) shown.Add((part, new(readings.Window)));
            else if (part == CompactPart.Equalizer && hasEqualizer) shown.Add((part, new(layout.EqualizerSize)));
            else if (part == CompactPart.Clock && hasClock) shown.Add((part, new(clock!.ReservedWidth)));
            else if (part == CompactPart.Transfer && hasTransfer) shown.Add((part, new(transferWidth)));
            else if (part == CompactPart.Devices && hasDevices) shown.Add((part, new(devicesWidth)));
            else if (part == CompactPart.Notices && hasNotices) shown.Add((part, new(noticesWidth)));
            else if (part == CompactPart.Agenda && hasAgenda) shown.Add((part, new(agendaWidth)));
            else if (part == CompactPart.Dock && hasDock) shown.Add((part, new(dockWidth)));
        }
        int title = shown.FindIndex(entry => entry.Part is CompactPart.Music);
        var place = CompactSpacing.Arrange([.. shown.Select(entry => entry.Size)], title, titleWanted, shortest, grid.Width, unit, scale, dpi, titleFirst);
        bool animate = Animates;
        for (int i = 0; i < shown.Count; i++)
        {
            double left = place.Left[i], room = place.Room[i];
            FrameworkElement element;
            switch (shown[i].Part)
            {
                case CompactPart.Weather:
                    element = CompactRegion(weather!, room, weatherWidth, weather!.Height, row, RegionAnchor.Left, dpi); break;
                case "cover":
                    var cover = showingSounding
                        ? AudioAppCoverElement(soundingApp!, layout.CoverSize, layout.CoverRadius)
                        : MusicVisuals.Cover(_mediaCover, layout.CoverSize, layout.CoverRadius, look: Look);
                    AutomationProperties.SetName(cover, showingSounding ? text : TrackCaption(_mediaTrack!));
                    element = CompactRegion(cover, room, layout.CoverSize, layout.CoverSize, row, RegionAnchor.Left, dpi); break;
                case CompactPart.Equalizer:
                    _compactEqualizer = new MusicEqualizer { Bars = Settings.EqualizerBars, Width = layout.EqualizerSize, Height = layout.EqualizerHeight, BarWidth = layout.EqualizerBar, Color = EqualizerColor, OnRowLine = true };
                    element = CompactRegion(_compactEqualizer, room, layout.EqualizerSize, layout.EqualizerHeight, row, RegionAnchor.Left, dpi); break;
                case CompactPart.Clock:
                    element = CompactRegion(clock!, room, clock!.ReservedWidth, clock.Height, row, RegionAnchor.Left, dpi); _compactClock = clock; break;
                case CompactPart.Transfer:
                    element = CompactRegion(transfer!, room, transferWidth, transfer!.Height, row, RegionAnchor.Left, dpi); break;
                case CompactPart.Devices:
                    if (devicesWidth < devicesWhole - .5)
                    {
                        string key = "devices|" + devices!.PreferredWidth.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
                        element = CompactRegion(Scrolled(devices, devicesWhole, devices.Height, devicesWidth, scale, key), room, devicesWidth, devices.Height, row, RegionAnchor.Left, dpi);
                        break;
                    }
                    devices!.Width = devicesWidth;
                    element = CompactRegion(devices, room, devicesWidth, devices.Height, row, RegionAnchor.Left, dpi); break;
                case CompactPart.Notices:
                    if (noticesWidth < noticesWhole - .5)
                    {
                        var scroll = Scrolled(notices!, noticesWhole, notices!.Height, noticesWidth, scale, "notices|" + _noticeStripShown + "|" + _agentStripShown);
                        if (_compactNotices is not null) _compactNotices = scroll;
                        element = CompactRegion(scroll, room, noticesWidth, notices.Height, row, RegionAnchor.Left, dpi);
                        break;
                    }
                    element = CompactRegion(notices!, room, noticesWidth, notices!.Height, row, RegionAnchor.Left, dpi); break;
                case CompactPart.Agenda:
                    element = CompactRegion(agenda!, room, agendaWidth, agenda!.Height, row, RegionAnchor.Left, dpi); break;
                case CompactPart.Dock:
                    element = CompactRegion(dock!, room, dockWidth, dock!.Height, row, RegionAnchor.Left, dpi); break;
                case CompactPart.Rings when quotaStrip is not null:
                    if (rings.Travel > 0 || ringCut > 0 || flow > 0 && quotaStrip.PreferredWidth > rings.Window + .5)
                    {
                        if (quotaStrip.Items.Count == 1)
                        {
                            element = QuotaStrip.CreatePinnedRow(quotaStrip.Items[0], layout, dpi, rings.Window, Math.Min(layout.RingEdge, place.Gap), _quotaElapsed, animate, ringCut, Look, out var pinned);
                            _quotaCarousel = pinned;
                        }
                        else
                        {
                            var carousel = new ReadingsCarousel(quotaStrip, rings.Window, rings.Travel, Math.Min(layout.RingEdge, place.Gap), _quotaElapsed, animate, ringCut);
                            _quotaCarousel = carousel;
                            element = carousel;
                        }
                    }
                    else
                        element = CompactRegion(quotaStrip, room, quotaStrip.PreferredWidth, quotaStrip.RowHeight, row, RegionAnchor.Left, dpi);
                    break;
                case CompactPart.Rings:
                    element = _quotaCarousel = new QuotaCarousel(steadyItems, layout.RingSize, layout.RingThickness, layout.RingScale, layout.RingGap, rings.Count, Math.Min(layout.RingEdge, place.Gap), _quotaElapsed, animate,
                        flow > 0 ? rings.Window : null, ringCut, rowHeight: row); break;
                case CompactPart.Music:
                    element = _compactMarquee = CompactTitle(text, room, layout); break;
                default:
                    strip!.Margin = new Thickness(0); _compactStrip = strip;
                    if (readings.Travel > 0 || readingCut > 0 || flow > 0 && strip.PreferredWidth > readings.Window + .5) element = _stripCarousel = new ReadingsCarousel(strip, readings.Window, readings.Travel, Math.Min(Snap(layout.TextEdge, dpi), place.Gap), _stripElapsed, animate, readingCut);
                    else { strip.Width = room; element = strip; }
                    break;
            }
            element.Tag = HoverPartOf(shown[i].Part);
            element.SetValue(CompactPartOfProperty, shown[i].Part);
            bool sized = double.IsFinite(element.Height);
            element.Margin = new Thickness(element.Margin.Left + left, sized ? CompactLine.Top(row, element.Height, dpi) : 0, element.Margin.Right, 0);
            element.HorizontalAlignment = HorizontalAlignment.Left; element.VerticalAlignment = sized ? VerticalAlignment.Top : VerticalAlignment.Center;
            grid.Children.Add(element);
        }
        CompactRings.Children.Add(grid); UpdateMusicTimer();
        _stripShowing = false; UpdateMonitorDemand();
    }
    private void SlideCompactRow(double delta, int duration, Track track, IEasingFunction easing, CompactResize resize)
    {
        if (duration <= 0 || !double.IsFinite(delta) || Math.Abs(delta) < .5 || _compactMarquee is not { } title
            || CompactRings.Children.Count == 0 || CompactRings.Children[0] is not Grid grid) return;
        int at = grid.Children.IndexOf(title);
        if (at < 0) return;
        double half = delta / 2;
        for (int i = 0; i < grid.Children.Count; i++)
        {
            if (i == at) continue;
            var part = grid.Children[i];
            var shift = new TranslateTransform(i < at ? half : -half, 0);
            var own = part.RenderTransform;
            part.RenderTransform = own is null || own.Value.IsIdentity ? shift : new TransformGroup { Children = { own, shift } };
            var slideAnim = Timed(new DoubleAnimation { To = 0, EasingFunction = easing }, duration, track);
            resize.Add(shift, TranslateTransform.XProperty, slideAnim);
        }
        if (delta <= 0 || !double.IsFinite(title.Width) || !double.IsFinite(title.Height)) return;
        double held = Math.Max(0, title.Width - delta);
        var room = new RectangleGeometry(new Rect((title.Width - held) / 2, 0, held, title.Height));
        title.Clip = room;
        var open = Timed(new RectAnimation { To = new Rect(0, 0, title.Width, title.Height), EasingFunction = easing }, duration, track);
        open.Completed += (_, _) => { if (ReferenceEquals(title.Clip, room)) title.Clip = null; };
        resize.Add(room, RectangleGeometry.RectProperty, open);
    }
    private (IReadOnlyList<double?> Shares, string Color, string Tip, string Letter, bool Stale)[] QuotaRings(IReadOnlyList<AppEntry> apps) => apps.Select(entry =>
    {
        var snapshot = DashboardUsage.Quota(entry, Snapshots);
        var ring = QuotaRing.For(snapshot, entry, Settings.QuotaRingStyle, Settings.QuotaRingRemaining);
        bool stale = snapshot.LastSeenAt is not null;
        return (ring.Shares, Look.QuotaTheme(entry), entry.Name + " · " + ring.Detail + (snapshot.LastSeenAt is { } seen ? " · " + UsageLastSeen.Label(seen, DateTimeOffset.Now) : ""), CompactMusicLayout.RingLetterFor(Settings.QuotaRingLetters, entry.Name), stale);
    }).ToArray();

    private string _compactResetState = "";
    private string CompactResetSignature(IReadOnlyList<AppEntry> apps, DateTimeOffset now)
        => string.Join('\n', apps.SelectMany(entry => QuotaRing.DetailMetrics(DashboardUsage.Quota(entry, Snapshots), entry, Settings.QuotaRingStyle))
            .Select(metric => QuotaRing.CompactReset(metric.ResetAt, now)));

    private bool CompactResetsChanged()
    {
        if (!Settings.ShowsSummary(EffectiveStyle) || !Settings.ShowsQuotaDetails || !Settings.QuotaRingResets || EffectiveStyle == CompactStyle.Line)
            return false;
        string state = CompactResetSignature(Settings.EnabledApps, DateTimeOffset.Now);
        if (state == _compactResetState) return false;
        _compactResetState = state;
        return true;
    }

    private IReadOnlyList<QuotaStripItem> QuotaDetailItems(IReadOnlyList<AppEntry> apps)
    {
        var now = DateTimeOffset.Now;
        bool showLabel = Settings.QuotaRingLabels, showFigure = Settings.WritesQuotaFigure, showReset = Settings.QuotaRingResets, ringless = !Settings.ShowsQuotaRings;
        if (showReset) _compactResetState = CompactResetSignature(apps, now);
        return apps.Select(entry =>
        {
            var snapshot = DashboardUsage.Quota(entry, Snapshots);
            var ring = QuotaRing.For(snapshot, entry, Settings.QuotaRingStyle, Settings.QuotaRingRemaining);
            bool stale = snapshot.LastSeenAt is not null;
            string tip = entry.Name + " · " + ring.Detail + (snapshot.LastSeenAt is { } seen ? " · " + UsageLastSeen.Label(seen, now) : "");
            string name = Settings.WritesQuotaName ? entry.Name : "";
            string? lastGroup = null;
            var details = new List<QuotaDetailEntry>();
            foreach (var metric in QuotaRing.DetailMetrics(snapshot, entry, Settings.QuotaRingStyle))
            {
                string group = QuotaRing.GroupName(metric.Label);
                bool sameGroup = group.Length > 0 && string.Equals(group, lastGroup, StringComparison.Ordinal);
                lastGroup = group;
                var detail = new QuotaDetailEntry(
                    showLabel ? QuotaRing.CompactMetricLabel(metric, omitGroup: sameGroup) : "",
                    showFigure ? QuotaRing.MetricFigure(metric, entry, Settings.QuotaRingRemaining) : "",
                    showReset ? QuotaRing.CompactReset(metric.ResetAt, now) : "");
                if (detail.Any) details.Add(detail);
            }
            if (ringless && name.Length == 0 && details.Count == 0) name = entry.Name;
            return new QuotaStripItem(ring.Shares, Look.QuotaTheme(entry), tip, CompactMusicLayout.RingLetterFor(Settings.QuotaRingLetters, entry.Name), stale, name, details, ringless);
        }).ToArray();
    }
    private Brush EqualizerColor => MusicColor(Settings.EqualizerColor, Settings.EqualizerCustomColor, "equalizer");
    private Brush LyricInk => MusicColor(Settings.MusicLyricColor, Settings.MusicLyricCustomColor, "textPrimary", text: true);
    private Brush MusicColor(ClockColor chosen, string custom, string theme, bool text = false)
    {
        Brush Readable(Color color)
        {
            var brush = new SolidColorBrush(Look.Readable(color, text ? PanelThemes.LevelContrast : PanelThemes.GraphicContrast)); brush.Freeze();
            return brush;
        }
        return ClockColors.Shown(chosen, Look.HighContrast) switch
        {
            ClockColor.Cover => text ? Readable(((SolidColorBrush)_musicAccent).Color) : _musicAccent,
            ClockColor.Custom => Readable(ClockFace.Parse(custom)),
            var preset when ClockColors.Swatches.Contains(preset) => Readable(ClockFace.Preset(preset, Look)),
            _ => UI.Brush(Look.Hex(theme))
        };
    }
    private bool CompactEqualizerShown => Settings.ShowsEqualizer(EffectiveStyle) && (Settings.EqualizerAlways || MusicAudioActive || CompactSoundingApp is not null);
    private bool _musicFrames;
    private bool _musicFramesPage;
    private static readonly Func<MemoryPlan, int> PageBarsRate = static plan => plan.PageBarsFrames, RowBarsRate = static plan => plan.RowBarsFrames;
    private bool MusicFrame(double now)
    {
        if (_musicFrames) TickMusic();
        return _musicFrames;
    }
    private void StopMusicTicks()
    {
        _musicTick.Stop();
        if (_musicFrames) { _musicFrames = false; RowFrames.Stop(_musicTick); }
    }
    private void UpdateMusicTimer()
    {
        SyncAudioEventSubscription();
        bool musicVisible = MusicPresentationVisible, systemVisible = SystemLevelsVisible;
        _app.PresentMedia(this, PlayerLevelsVisible, systemVisible);
        bool audioWatch = SurfaceOnScreen && (_expanded ? IsMusicPage : !IsIconHidden && Settings.ShowsMusic(EffectiveStyle));
        bool audioDetailed = SurfaceOnScreen && _expanded && IsMusicPage && (_mediaTrack is null || _musicMixerOpen);
        _app.PresentAudioApps(this, audioWatch, audioDetailed);
        bool progressVisible = !_expanded && !IsIconHidden && EffectiveStyle == CompactStyle.Line && Settings.MusicIndicatorProgress && _mediaTrack is { HasTimeline: true, State: not MediaState.Stopped };
        bool animations = Animates;
        bool soundingCompact = CompactSoundingApp is not null;
        _compactMarquee?.SetScrolling(TextScrolls && (MusicAudioActive || soundingCompact) && SurfaceOnScreen && !_expanded && !IsIconHidden && EffectiveStyle != CompactStyle.Line);
        UpdateLyricScrolling();
        UpdateQuotaCarousel();
        bool systemActive = systemVisible && (_media?.AudioIdle != true || _compactEqualizer?.IsAtRest != true);
        bool soundingBars = !_expanded && animations && soundingCompact && _compactEqualizer is not null && !MusicAudioActive;
        bool needed = SurfaceOnScreen && (MusicAudioActive && (musicVisible || progressVisible) || animations && systemActive || soundingBars);
        bool bars = animations && (MusicAudioActive && PlayerLevelsVisible || systemActive || soundingBars);
        if (needed && bars)
        {
            _musicTick.Stop();
            bool page = _expanded;
            if (!_musicFrames || _musicFramesPage != page) { _musicFrames = true; _musicFramesPage = page; _lastMusicTick = DateTimeOffset.UtcNow; RowFrames.Start(_musicTick, MusicFrame, page ? PageBarsRate : RowBarsRate); }
        }
        else if (needed)
        {
            if (_musicFrames) { _musicFrames = false; RowFrames.Stop(_musicTick); }
            if (!_musicTick.IsEnabled) { _lastMusicTick = DateTimeOffset.UtcNow; _musicTick.Start(); }
        }
        else StopMusicTicks();
        if (_expanded || IsIconHidden || EffectiveStyle != CompactStyle.Line || !Settings.MusicIndicatorProgress || _mediaTrack is not { HasTimeline: true, State: not MediaState.Stopped }) MusicIndicator.Visibility = Visibility.Collapsed;
    }
    private void UpdateLyricScrolling()
    {
        bool open = TextScrolls
            && IsVisible && !IsSuppressed && !DisplayPower.Unseen && _expanded && IsMusicPage;
        _lyricCurrent?.SetScrolling(false); _musicTitle?.SetScrolling(open);
    }
    private void UpdateQuotaCarousel()
    {
        bool running = !_expanded && SurfaceOnScreen;
        _quotaCarousel?.SetRunning(running, _pointerInside);
        _stripCarousel?.SetRunning(running, _pointerInside);
        _columnCarousel?.SetRunning(running, _pointerInside);
        foreach (var reading in _columnReadings) reading.SetRunning(running, _pointerInside);
        foreach (var carousel in _columnQuotaCarousels.Values) carousel.SetRunning(running, _pointerInside);
    }
    private bool MusicPresentationVisible => SurfaceOnScreen && _mediaTrack is { State: not MediaState.Stopped }
        && (_expanded ? IsMusicPage : !IsIconHidden && (Settings.ShowsMusic(EffectiveStyle) || _compactEqualizer is not null));
    private bool PlayerLevelsVisible => MusicPresentationVisible && (_expanded || _compactEqualizer is not null);
    private bool SystemLevelsVisible => !_expanded && SurfaceOnScreen
        && Settings.EqualizerAlways && _compactEqualizer is not null && !MusicAudioActive;
    private void UpdateVisibleClocks() { ApplySecondClock(); ResumeAgentClock(); }
    private void DisplayPowerChanged() { UpdateMusicTimer(); UpdateMonitorDemand(); UpdateVisibleClocks(); }
    private bool MusicAudioActive => _mediaTrack is { State: MediaState.Playing };
    private void TickMusic()
    {
        var now = DateTimeOffset.UtcNow; double seconds = Math.Min(.5, (now - _lastMusicTick).TotalSeconds); _lastMusicTick = now;
        bool animations = Animates;
        bool playerVisible = PlayerLevelsVisible, systemVisible = SystemLevelsVisible;
        bool playing = animations && MusicAudioActive, compactPlaying = playing || animations && systemVisible;
        bool levels = playerVisible || systemVisible;
        float peak = levels ? _media?.Peak() ?? 0 : 0;
        var shown = _expanded ? IsMusicPage ? _musicEqualizer : null : _compactEqualizer;
        var bandLevels = shown is null ? default : _flowLevels.AsSpan(0, Math.Clamp(shown.Bars, 1, _flowLevels.Length));
        bool flowing = levels && shown is not null && _media?.FlowLevels(bandLevels, Settings.EqualizerMode) == true;
#if MEM_BENCH
        if ((MemBench.Hold & 1) == 0)
#endif
        if (_expanded && IsMusicPage) { if (_musicFrames && playing) _pageFrameTick = Environment.TickCount64; if (flowing) _musicEqualizer?.Show(bandLevels, playing); else _musicEqualizer?.Tick(peak, playing, seconds); }
        if (!_expanded)
        {
            if (flowing) _compactEqualizer?.Show(bandLevels, compactPlaying);
            else if (!MusicAudioActive && !systemVisible && CompactSoundingApp is { } soundingApp) _compactEqualizer?.Tick(soundingApp.Peak, animations, seconds);
            else _compactEqualizer?.Tick(peak, compactPlaying, seconds);
        }
        if (systemVisible && !MusicAudioActive && _media?.AudioIdle == true && _compactEqualizer is { IsAtRest: true }) { StopMusicTicks(); return; }
#if MEM_BENCH
        if (_expanded && (MemBench.Hold & 4) != 0) return;
#endif
        if ((now - _positionTick).TotalMilliseconds >= 250) { _positionTick = now; UpdateMusicPosition(); }
    }
    private void DisposeMusic()
    {
        CloseSourceMenu(); StopMusicTicks(); RowFrames.Stop(this); _albumWaitTimer?.Stop(); _lyricsWaitTimer?.Stop(); _timelineHoldEnd?.Stop();
        _lyricsRequest?.Cancel(); _app.MediaChanged -= MediaChanged; _app.AudioAppsChanged -= AudioAppsChanged;
        if (_audioEventMedia is not null) { _audioEventMedia.AudioResumed -= OnAudioResumed; _audioEventMedia = null; }
        _app.Lyrics.AppleLyricsWritten -= LocalLyricsWritten;
        DisplayPower.Changed -= DisplayPowerChanged; ReleaseVolume(); _app.PresentMedia(this, false, false); _app.PresentAudioApps(this, false, false);
    }
}
