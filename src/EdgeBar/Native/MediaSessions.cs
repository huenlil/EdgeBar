using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EdgeBar.Core;
using Windows.Media;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace EdgeBar.Native;

internal sealed class MediaSessions : IDisposable
{
    private sealed class SystemSource(Session session, SystemSource? heir = null)
    {
        public Session Session { get; } = session;
        public string App { get; } = session.SourceAppUserModelId;
        public string Id { get; } = heir?.Id ?? "system:" + Guid.NewGuid().ToString("N");
        public string ProcessName { get; } = MediaAppTarget.ProcessName(session.SourceAppUserModelId);
        public bool Dirty = true, MetadataDirty = true;
        public Task? PendingRead;
        public int Revision;
        public MediaTrack? Track = heir?.Track;
        public BitmapSource? Cover = heir?.Cover;
        public byte[]? CoverHash = heir?.CoverHash;
        public readonly MediaSwapGuard Guard = new();
        public MediaTrack? Shown = heir?.Shown ?? heir?.Track;
        public BitmapSource? ShownCover = heir?.ShownCover ?? heir?.Cover;
        public DateTimeOffset? SeekAt;
        public MediaRouting.WholeSecondStart? WholeSeconds;
    }
    private sealed record Route(string Id, string ProcessName, SystemSource System, bool Departed = false);

    private readonly Dispatcher _dispatcher;
    private readonly PromptTimer _debounce, _recheck;
    private readonly DispatcherTimer _poll;
    private readonly MediaPlaybackStack _stack = new();
    private readonly AudioLevelMeter _meter = new();
    private readonly AppleMusicControls _appleMusic;
    private readonly Dictionary<Session, SystemSource> _sessions = new();
    private readonly Dictionary<string, Route> _routes = new();
    private readonly MediaSessionHandover _handover = new();
    private readonly Dictionary<string, SystemSource> _departed = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private bool _reading, _again, _disposed, _sessionListDirty = true, _visible, _systemVisible, _requestingManager;
    private DateTimeOffset _recoveryAt;
    private string? _selected, _pinned, _pinnedSource, _announcedPin;
    public IReadOnlyList<MediaTrack> Tracks { get; private set; } = [];
    public MediaTrack? Current { get; private set; }
    public BitmapSource? Cover { get; private set; }
    public string? Error { get; private set; }
    public string? Pinned => _pinned;
    public event Action? Changed;

    public MediaSessions(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _debounce = new PromptTimer(dispatcher, async () => { _debounce!.Stop(); await RefreshAsync(); }) { Interval = TimeSpan.FromMilliseconds(100) };
        _poll = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background,
            async (_, _) => await RefreshAsync(), dispatcher);
        _recheck = new PromptTimer(dispatcher, () => { _recheck!.Stop(); Schedule(); }) { Interval = TimeSpan.FromSeconds(1) };
        _poll.Stop();
        _appleMusic = new AppleMusicControls(); _appleMusic.Changed += AppleMusicChanged;
        _meter.SoundResumed += () =>
        {
            if (_disposed || _dispatcher.HasShutdownStarted) return;
            _dispatcher.BeginInvoke(() => { if (!_disposed) AudioResumed?.Invoke(); });
        };
    }
    public bool AppleMusicFullControl { get; private set; }
    public void EnableAppleMusicFullControl()
    {
        if (_appleMusic is null) return;
        AppleMusicFullControl = true;
        _appleMusic.Refresh(now: true); AppleMusicChanged();
    }
    private void AppleMusicChanged() => _dispatcher.BeginInvoke(() =>
    {
        foreach (var source in _sessions.Values.Where(s => MediaRouting.IsAppleMusic(s.App))) source.Dirty = true;
        Schedule();
    });
    public async Task StartAsync()
    {
        _ = RequestManagerAsync();
        if (_disposed) return;
        await RefreshAsync(); _poll.Start();
    }
    private async Task RequestManagerAsync()
    {
        if (_disposed || _manager is not null || _requestingManager) return;
        _requestingManager = true;
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_disposed) return;
            _manager = manager;
            manager.SessionsChanged += SessionsChanged;
            manager.CurrentSessionChanged += CurrentChanged;
            _sessionListDirty = true; Error = null; Schedule();
        }
        catch (Exception ex) { Error = SessionReadError(ex.Message); }
        finally { _requestingManager = false; }
    }
    internal static string SessionReadError(string message)
        => Loc.S("mediasessions.media_sessions_could_not_be_read") +
            string.Join(" ", message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct());
    private void SessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
        => _dispatcher.BeginInvoke(() => { _sessionListDirty = true; Schedule(); });
    private void CurrentChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) => Schedule();
    private void MetadataChanged(Session sender, MediaPropertiesChangedEventArgs args) => Dirty(sender, true);
    private void PlaybackChanged(Session sender, PlaybackInfoChangedEventArgs args) => Dirty(sender, false);
    private void TimelineChanged(Session sender, TimelinePropertiesChangedEventArgs args) => Dirty(sender, false);
    private void Dirty(Session session, bool metadata) => _dispatcher.BeginInvoke(() =>
    {
        if (_sessions.TryGetValue(session, out var source))
        {
            source.Dirty = true; source.MetadataDirty |= metadata;
            if (metadata)
            {
                source.Revision++;
                _ = RetryMetadataAsync(source, source.Revision);
            }
        }
        Schedule();
    });
    private void Schedule()
    {
        if (_disposed || _dispatcher.HasShutdownStarted) return;
        _dispatcher.BeginInvoke(() => { if (!_disposed && !_debounce.IsEnabled) _debounce.Start(); });
    }
    public void Select(string? id)
    {
        if (_pinned is not null && id is not null) { Pin(id); return; }
        _selected = id; Schedule();
    }
    public void Pin(string? id)
    {
        if (id is not null && Tracks.FirstOrDefault(t => t.Id == id) is { } track)
        { _pinned = id; _pinnedSource = track.Source; _selected = null; }
        else
        {
            if (_pinned is not null) _selected = _pinned;
            _pinned = _pinnedSource = null;
        }
        Schedule();
    }
    private static DateTimeOffset? Earliest(DateTimeOffset? a, DateTimeOffset? b) => a is { } x && b is { } y ? (x < y ? x : y) : a ?? b;
    private void ScheduleRecheck(DateTimeOffset? at)
    {
        _recheck.Stop();
        if (at is not { } due) return;
        _recheck.Interval = TimeSpan.FromMilliseconds(Math.Max(50, (due - DateTimeOffset.UtcNow).TotalMilliseconds + 50));
        _recheck.Start();
    }
    public void SetPresentationActive(bool active, bool system = false)
    {
        if (_visible == active && _systemVisible == system) return;
        bool appeared = active && !_visible;
        _visible = active; _systemVisible = system; UpdateMeter();
        if (appeared) Schedule();
    }
    private void Subscribe(Session session)
    { session.MediaPropertiesChanged += MetadataChanged; session.PlaybackInfoChanged += PlaybackChanged; session.TimelinePropertiesChanged += TimelineChanged; }
    private void Unsubscribe(Session session)
    { session.MediaPropertiesChanged -= MetadataChanged; session.PlaybackInfoChanged -= PlaybackChanged; session.TimelinePropertiesChanged -= TimelineChanged; }

    public async Task RefreshAsync()
    {
        if (_disposed) return;
        if (_reading) { _again = true; return; }
        _reading = true;
        try
        {
            do
            {
                _again = false;
                if (DateTimeOffset.UtcNow - _recoveryAt > TimeSpan.FromSeconds(30))
                {
                    _recoveryAt = DateTimeOffset.UtcNow; _sessionListDirty = true;
                    if (_manager is null) _ = RequestManagerAsync();
                    foreach (var source in _sessions.Values) source.Dirty = source.MetadataDirty = true;
                }
                if (_sessionListDirty)
                {
                    _sessionListDirty = false;
                    var live = _manager?.GetSessions().ToArray() ?? [];
                    var synced = DateTimeOffset.UtcNow;
                    foreach (var removed in _sessions.Keys.Where(s => !live.Contains(s)).ToArray())
                    {
                        var departed = _sessions[removed];
                        Unsubscribe(removed); _sessions.Remove(removed);
                        if (departed.Track is not null && Current?.Id == departed.Id)
                        { _handover.Depart(departed.Id, departed.App, synced); _departed[departed.Id] = departed; }
                    }
                    foreach (var session in live.Where(s => !_sessions.ContainsKey(s)))
                    {
                        var heir = _handover.Claim(session.SourceAppUserModelId, synced) is { } continued && _departed.Remove(continued, out var previous) ? previous : null;
                        var source = new SystemSource(session, heir);
                        _sessions.Add(session, source); Subscribe(session); _ = RetryMetadataAsync(source, source.Revision);
                    }
                }
                var heldAt = DateTimeOffset.UtcNow;
                foreach (var id in _departed.Keys.Where(id => !_handover.Holds(id, heldAt)).ToArray()) _departed.Remove(id);
                foreach (var source in _sessions.Values.Where(s => s.Dirty).ToArray()) _ = ReadSystemAsync(source);
                if (_disposed) return;
                var routes = BuildRoutes();
                routes.RemoveAll(route => MediaAppTarget.Ignores(_ignored, route.System.App, route.ProcessName));
                var tracks = new List<MediaTrack>();
                var covers = new Dictionary<string, BitmapSource?>();
                DateTimeOffset? swapDue = null;
                foreach (var route in routes)
                {
                    var source = route.System;
                    var track = source.Track is { } system ? system with { Id = route.Id } : null;
                    var artwork = source.Cover;
                    if (route.Departed)
                    {
                        if (source.Shown is { } shown) { track = shown with { Id = route.Id }; artwork = source.ShownCover; }
                        if (track is { State: MediaState.Playing }) track = track with { State = MediaState.Paused };
                    }
                    else if (track is not null)
                    {
                        if (source.Guard.Holds(source.Shown, track, heldAt)) { track = source.Shown! with { Id = route.Id }; artwork = source.ShownCover; }
                        else { source.Shown = track; source.ShownCover = artwork; }
                        swapDue = Earliest(swapDue, source.Guard.RecheckAt);
                    }
                    if (track is null) continue;
                    tracks.Add(track); covers[track.Id] = artwork;
                }
                if (_disposed) return;
                _routes.Clear(); foreach (var route in routes) _routes[route.Id] = route;
                if (_selected is not null && tracks.All(t => t.Id != _selected)) _selected = null;
                _pinned = MediaPlaybackStack.FollowPin(_pinned, _pinnedSource, tracks, Tracks);
                if (_pinned is null) _pinnedSource = null;
                var systemCurrent = _manager?.GetCurrentSession();
                var preferred = routes.FirstOrDefault(r => r.System.Session == systemCurrent)?.Id;
                var now = DateTimeOffset.UtcNow;
                var decision = _stack.Update(tracks, now, preferred, Current?.Id);
                if (decision.Started is { } started && started != _selected) _selected = null;
                ScheduleRecheck(Earliest(Earliest(decision.RecheckAt, _handover.NextExpiry), swapDue));
                var current = tracks.FirstOrDefault(t => t.Id == _pinned) ?? tracks.FirstOrDefault(t => t.Id == _selected)
                    ?? tracks.FirstOrDefault(t => t.Id == decision.Current);
                if (current is { State: MediaState.Stopped } && _stack.BrieflyStopped(current.Id, now)) current = current with { State = MediaState.Paused };
                var cover = current is null ? null : covers.GetValueOrDefault(current.Id);
                bool changed = !Tracks.SequenceEqual(tracks) || Current != current || Cover != cover || _announcedPin != _pinned;
                _announcedPin = _pinned;
                Tracks = tracks; Current = current; Cover = cover;
                UpdateMeter();
                if (changed) Changed?.Invoke();
            } while (_again && !_disposed);
        }
        catch (Exception ex) { Error = Loc.S("mediasessions.media_information_is_temporarily_unavail") + ex.Message; Changed?.Invoke(); }
        finally { _reading = false; }
    }

    private async Task RetryMetadataAsync(SystemSource source, int revision)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            await Task.Delay(attempt == 0 ? 500 : 1000);
            if (_disposed || source.Revision != revision || !_sessions.ContainsValue(source)) return;
            source.Dirty = source.MetadataDirty = true; Schedule();
        }
    }
    private IReadOnlyList<IgnoredMediaApp> _ignored = [];
    public IReadOnlyList<IgnoredMediaApp> Ignored
    {
        set { if (_ignored.SequenceEqual(value)) return; _ignored = [.. value]; Schedule(); }
    }
    public IReadOnlyList<IgnoredMediaApp> DetectedApps() => BuildRoutes()
        .Where(route => !route.Departed && !MediaAppTarget.Ignores(_ignored, route.System.App, route.ProcessName))
        .Select(route =>
        {
            string appId = route.System.App;
            var owner = new MediaAppOwner(null, MediaAppTarget.ProcessName(appId), appId);
            return new IgnoredMediaApp(appId, SourceName(appId), AppIdentity.FindImage(owner));
        })
        .DistinctBy(app => app.AppId, StringComparer.OrdinalIgnoreCase).ToList();
    private List<Route> BuildRoutes()
    {
        var routes = new List<Route>(_sessions.Count + _departed.Count);
        foreach (var source in _sessions.Values)
            routes.Add(new(source.Id, source.ProcessName, source));
        foreach (var source in _departed.Values)
            routes.Add(new(source.Id, source.ProcessName, source, Departed: true));
        return routes;
    }

    private async Task ReadSystemAsync(SystemSource source)
    {
        if (source.PendingRead is { IsCompleted: false }) return;
        source.Dirty = false;
        bool metadata = source.MetadataDirty || source.Track is null;
        source.MetadataDirty = false;
        var pending = ReadSystemCoreAsync(source, metadata, source.Revision);
        source.PendingRead = pending;
        try { await pending.WaitAsync(TimeSpan.FromSeconds(1)); }
        catch (TimeoutException) { Error = Loc.S("mediasessions.reading_windows_media_timed_out"); }
    }

    private async Task ReadSystemCoreAsync(SystemSource source, bool metadata, int revision)
    {
        try
        {
            var track = source.Track ?? new MediaTrack { PositionKnown = false };
            var cover = source.Cover;
            var coverHash = source.CoverHash;
            if (metadata)
            {
                var properties = await source.Session.TryGetMediaPropertiesAsync();
                var (artist, album) = MediaRouting.SessionArtistAlbum(source.App, properties.Artist ?? "", properties.AlbumTitle ?? "");
                var updated = track with { Title = properties.Title ?? "", Artist = artist, Album = album };
                if (!MediaRouting.SameSong(track, updated)) { cover = null; coverHash = null; }
                track = updated;
                if (properties.Thumbnail is { } thumbnail)
                {
                    try
                    {
                        using var stream = await thumbnail.OpenReadAsync();
                        if (stream.Size is > 0 and < 16_777_216)
                        {
                            using var reader = new Windows.Storage.Streams.DataReader(stream);
                            await reader.LoadAsync((uint)stream.Size);
                            var bytes = new byte[(int)stream.Size]; reader.ReadBytes(bytes);
                            var hash = SHA256.HashData(bytes);
                            if (coverHash is null || !hash.AsSpan().SequenceEqual(coverHash)) { cover = await Task.Run(() => DecodeCover(bytes)); coverHash = hash; }
                        }
                    }
                    catch {  }
                }
            }
            var playback = source.Session.GetPlaybackInfo(); var controls = playback.Controls;
            var timeline = source.Session.GetTimelineProperties();
            var state = playback.PlaybackStatus switch
            {
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => MediaState.Playing,
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Opened => MediaState.Paused,
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed => MediaState.Stopped,
                _ => MediaState.Unknown
            };
            bool known = timeline.EndTime > timeline.StartTime && timeline.LastUpdatedTime.Year > 1601 &&
                timeline.Position >= timeline.StartTime && timeline.Position <= timeline.EndTime;
            if (_disposed || revision != source.Revision) return;
            source.Cover = cover; source.CoverHash = coverHash;
            var read = track with
            {
                Id = source.Id, State = state, Source = SourceName(source.Session.SourceAppUserModelId),
                PositionKnown = known, Start = timeline.StartTime, End = timeline.EndTime,
                ReportedPosition = timeline.Position, PositionAt = timeline.LastUpdatedTime,
                MinSeek = timeline.MinSeekTime, MaxSeek = timeline.MaxSeekTime, Rate = playback.PlaybackRate ?? 1,
                CanToggle = controls.IsPlayPauseToggleEnabled || (state == MediaState.Playing ? controls.IsPauseEnabled : controls.IsPlayEnabled),
                CanPrevious = controls.IsPreviousEnabled, CanNext = controls.IsNextEnabled,
                CanSeek = known && controls.IsPlaybackPositionEnabled,
                CanShuffle = controls.IsShuffleEnabled, CanRepeat = controls.IsRepeatEnabled, Shuffle = playback.IsShuffleActive == true,
                Repeat = playback.AutoRepeatMode switch { MediaPlaybackAutoRepeatMode.Track => MediaRepeat.Track, MediaPlaybackAutoRepeatMode.List => MediaRepeat.List, _ => MediaRepeat.None }
            };
            if (MediaRouting.IsAppleMusic(source.App))
            {
                var now = DateTimeOffset.UtcNow;
                if (source.Track is { } settling && MediaRouting.SettlingAfterSeek(settling, read, source.SeekAt, now))
                    read = read with { State = MediaState.Playing, Start = settling.Start, ReportedPosition = settling.ReportedPosition, PositionAt = settling.PositionAt };
                else (read, source.WholeSeconds) = MediaRouting.FromWholeSeconds(source.WholeSeconds, read);
                if (AppleMusicFullControl) _appleMusic?.Refresh();
                if (AppleMusicFullControl && _appleMusic?.Latest is { } window)
                    read = read with { CanShuffle = true, Shuffle = window.Shuffle, CanRepeat = true, Repeat = window.Repeat,
                        CanSeek = read.HasTimeline && window.CanSeek, SeparateModes = true };
            }
            source.Track = read;
        }
        catch (Exception ex)
        {
            Error = Loc.S("mediasessions.reading_windows_media_failed") + ex.Message;
            if (source.Track is { } previous) source.Track = previous with { State = MediaState.Unknown, PositionKnown = false,
                CanToggle = false, CanPrevious = false, CanNext = false, CanSeek = false, CanRepeat = false, CanShuffle = false };
        }
        finally { Schedule(); }
    }
    private const int CoverPixels = 512;
    internal static BitmapSource? DecodeCover(byte[]? bytes)
    {
        if (bytes is null) return null;
        try
        {
            try { return Decode(BitmapCreateOptions.None); }
            catch (IOException) { return Decode(BitmapCreateOptions.IgnoreColorProfile); }
        }
        catch { return null; }

        BitmapSource Decode(BitmapCreateOptions options)
        {
            using var memory = new MemoryStream(bytes);
            int width = BitmapDecoder.Create(memory, options | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelWidth;
            memory.Position = 0;
            var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = options;
            image.DecodePixelWidth = Math.Clamp(width, 1, CoverPixels); image.StreamSource = memory; image.EndInit(); image.Freeze(); return image;
        }
    }

    public async Task<bool> CommandAsync(MediaTrack displayed, MediaCommand command)
    {
        string id = displayed.Id;
        if (!_routes.TryGetValue(id, out var route)) return false;
        var current = Tracks.FirstOrDefault(t => t.Id == id);
        if (current is null || command == MediaCommand.Previous && !current.CanPrevious || command == MediaCommand.Next && !current.CanNext ||
            command == MediaCommand.PlayPause && !current.CanToggle || command == MediaCommand.Shuffle && !current.CanShuffle || command == MediaCommand.Repeat && !current.CanRepeat) return false;
        try
        {
            if (command is MediaCommand.Shuffle or MediaCommand.Repeat && current.SeparateModes && _appleMusic is { } apple)
                return await (command == MediaCommand.Shuffle ? apple.ToggleShuffleAsync() : apple.CycleRepeatAsync()).WaitAsync(TimeSpan.FromSeconds(3));
            return await SystemCommandAsync(route.System.Session, command).WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch { return false; }
        finally { Invalidate(route); }
    }
    public async Task<bool> SetPlaybackModeAsync(string id, MusicPlaybackMode mode)
    {
        if (!_routes.TryGetValue(id, out var route) || Tracks.FirstOrDefault(t => t.Id == id) is not { } current ||
            !MusicPlaybackModes.Supported(current).Contains(mode)) return false;
        try
        {
            var session = route.System.Session;
            var info = session.GetPlaybackInfo();
            bool shuffle = mode == MusicPlaybackMode.Shuffle;
            if ((info.IsShuffleActive == true) != shuffle &&
                !await session.TryChangeShuffleActiveAsync(shuffle).AsTask().WaitAsync(TimeSpan.FromSeconds(2))) return false;
            if (shuffle || !current.CanRepeat) return true;
            var repeat = mode switch { MusicPlaybackMode.List => MediaPlaybackAutoRepeatMode.List, MusicPlaybackMode.Track => MediaPlaybackAutoRepeatMode.Track, _ => MediaPlaybackAutoRepeatMode.None };
            return info.AutoRepeatMode == repeat || await session.TryChangeAutoRepeatModeAsync(repeat).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch { return false; }
        finally { Invalidate(route); }
    }
    private static async Task<bool> SystemCommandAsync(Session? session, MediaCommand command)
    {
        if (session is null) return false;
        var info = session.GetPlaybackInfo(); var controls = info.Controls;
        return command switch
        {
            MediaCommand.Previous => controls.IsPreviousEnabled && await session.TrySkipPreviousAsync(),
            MediaCommand.Next => controls.IsNextEnabled && await session.TrySkipNextAsync(),
            MediaCommand.Shuffle => controls.IsShuffleEnabled && await session.TryChangeShuffleActiveAsync(info.IsShuffleActive != true),
            MediaCommand.Repeat => controls.IsRepeatEnabled && await session.TryChangeAutoRepeatModeAsync(info.AutoRepeatMode switch
            { MediaPlaybackAutoRepeatMode.None => MediaPlaybackAutoRepeatMode.List, MediaPlaybackAutoRepeatMode.List => MediaPlaybackAutoRepeatMode.Track, _ => MediaPlaybackAutoRepeatMode.None }),
            _ => controls.IsPlayPauseToggleEnabled ? await session.TryTogglePlayPauseAsync()
                : info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                    ? controls.IsPauseEnabled && await session.TryPauseAsync() : controls.IsPlayEnabled && await session.TryPlayAsync()
        };
    }
    public async Task<bool> SeekAsync(MediaTrack track, double fraction)
    {
        if (!track.HasTimeline || !track.CanSeek || !_routes.TryGetValue(track.Id, out var route)) return false;
        var current = Tracks.FirstOrDefault(t => t.Id == track.Id);
        if (current is null || !MediaRouting.SameSong(current, track)) return false;
        if (MediaRouting.IsAppleMusic(route.System.App))
        {
            route.System.SeekAt = DateTimeOffset.UtcNow;
            _ = Task.Delay(MediaRouting.SeekSettle + TimeSpan.FromMilliseconds(50)).ContinueWith(_ => _dispatcher.BeginInvoke(() =>
            { if (!_disposed) { route.System.Dirty = true; Schedule(); } }), TaskScheduler.Default);
        }
        try
        {
            if (route.System.Track is not { CanSeek: true } system || !MediaRouting.SameSong(track, system)) return false;
            var ticks = system.SeekTicks(fraction);
            return MediaRouting.IsAppleMusic(route.System.App) && _appleMusic is { } appleControls
                ? await appleControls.SeekAsync(TimeSpan.FromTicks(ticks) - system.Start).WaitAsync(TimeSpan.FromSeconds(3))
                : await route.System.Session.TryChangePlaybackPositionAsync(ticks).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch { return false; }
        finally { Invalidate(route); }
    }
    private void Invalidate(Route route)
    {
        route.System.Dirty = true;
        Schedule();
    }
    public float Peak() => _meter.Peak;
    public bool AudioIdle => _meter.IsIdle;
    public event Action? AudioResumed;
    public TimeSpan MeterLinger { set => _meter.Linger = value; }
    public bool FlowLevels(Span<double> levels, EqualizerMode mode) => _meter.TryFill(levels, mode);
    public bool SystemStandIn { set { if (_standIn == value) return; _standIn = value; UpdateMeter(); } }
    private bool _standIn;
    private void UpdateMeter()
    {
        bool player = _visible && Current?.State == MediaState.Playing;
        _meter.SetSource(CurrentOwner, player, !player && _systemVisible, _standIn);
    }

    public MediaAppOwner? CurrentOwner => Current is not null && _routes.TryGetValue(Current.Id, out var route)
        ? new(null, route.ProcessName, route.System.App) : null;
    internal static string SourceName(string id) => MediaAppTarget.DisplayName(id, AppIdentity.RegisteredName);
    public void Dispose()
    {
        _disposed = true; _debounce.Stop(); _poll.Stop(); _recheck.Stop();
        if (_manager is not null) { _manager.SessionsChanged -= SessionsChanged; _manager.CurrentSessionChanged -= CurrentChanged; }
        foreach (var session in _sessions.Keys) Unsubscribe(session);
        _sessions.Clear(); _routes.Clear(); _departed.Clear();
        _meter.Dispose();
    }
}
