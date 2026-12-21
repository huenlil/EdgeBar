using EdgeBar.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace EdgeBar.Native;

internal interface IVolumeLevel : IDisposable
{
    float Level { get; }
    bool Muted { get; }
    float? TrySetLevel(float level);
    bool? TrySetMuted(bool muted);
}

internal sealed class BorrowedVolume(IVolumeLevel held) : IVolumeLevel
{
    public float Level => held.Level;
    public bool Muted => held.Muted;
    public float? TrySetLevel(float level) => held.TrySetLevel(level);
    public bool? TrySetMuted(bool muted) => held.TrySetMuted(muted);
    public void Dispose() { }
}

internal sealed class PlayerVolume : IVolumeLevel
{
    private sealed record Held(AudioSessionControl Session, string Device);

    private readonly MediaAppOwner _owner;
    private readonly bool _watch;
    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly List<MMDevice> _devices = [];
    private readonly List<Held> _sessions = [];
    private string? _default;
    private SessionEvents? _events;
    private DeviceEvents? _deviceEvents;
    private int _stale;

    private PlayerVolume(MediaAppOwner owner, bool watch) { _owner = owner; _watch = watch; }

    public event Action? Changed;
    public event Action? Stale;
    public bool IsStale => Volatile.Read(ref _stale) != 0;
    public bool HasSessions => _sessions.Count > 0;

    public static PlayerVolume? Open(MediaAppOwner owner, bool watch = false)
    {
        var volume = new PlayerVolume(owner, watch);
        try
        {
            if (watch)
            {
                volume._deviceEvents = new DeviceEvents(volume.MarkStale);
                try { volume._enumerator.RegisterEndpointNotificationCallback(volume._deviceEvents); } catch { volume._deviceEvents = null; }
            }
            Dictionary<uint, bool> mine = [];
            var endpoints = volume._enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            for (int d = 0; d < endpoints.Count; d++)
            {
                var device = endpoints[d]; volume._devices.Add(device);
                string id = device.ID;
                var manager = device.AudioSessionManager;
                if (watch) manager.OnSessionCreated += volume.SessionCreated;
                var listed = manager.Sessions;
                for (int i = 0; i < listed.Count; i++)
                {
                    var session = listed[i]; bool keep = false;
                    try
                    {
                        if (!session.IsSystemSoundsSession)
                        {
                            uint pid = session.GetProcessID;
                            if (!mine.TryGetValue(pid, out keep)) mine[pid] = keep = AppIdentity.Plays(owner, (int)pid);
                        }
                    }
                    catch { }
                    if (keep) volume._sessions.Add(new Held(session, id)); else session.Dispose();
                }
            }
            if (volume._sessions.Count > 0)
            {
                try { using var current = volume._enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); volume._default = current.ID; } catch { }
                if (watch)
                {
                    volume._events = new SessionEvents(volume);
                    foreach (var held in volume._sessions) { try { held.Session.RegisterEventClient(volume._events); } catch { } }
                }
                _ = volume.Level;
                return volume;
            }
            if (watch) return volume;
        }
        catch { }
        volume.Dispose();
        return null;
    }

    private static bool Active(Held held) => held.Session.State == AudioSessionState.AudioSessionStateActive;

    private string Target()
    {
        foreach (var held in _sessions) if (Active(held)) return held.Device;
        if (_default is not null) foreach (var held in _sessions) if (held.Device == _default) return _default;
        return _sessions[0].Device;
    }

    private AudioSessionControl Shown()
    {
        string device = Target();
        Held? first = null;
        foreach (var held in _sessions)
        {
            if (held.Device != device) continue;
            if (Active(held)) return held.Session;
            first ??= held;
        }
        return first!.Session;
    }

    public float Level => Shown().SimpleAudioVolume.Volume;

    public bool Muted => Shown().SimpleAudioVolume.Mute;

    public float? TrySetLevel(float level)
    {
        float taken = 0;
        bool written = false;
        try
        {
            var clamp = Math.Clamp(level, 0f, 1f);
            var shown = Shown();
            string device = Target();
            taken = Write(shown, clamp); written = true;
            foreach (var held in _sessions)
                if (held.Device == device && !ReferenceEquals(held.Session, shown)) Write(held.Session, clamp);
        }
        catch { }
        return written ? taken : null;

        static float Write(AudioSessionControl session, float level)
        {
            var volume = session.SimpleAudioVolume;
            volume.Volume = level;
            return volume.Volume;
        }
    }

    public bool? TrySetMuted(bool muted)
    {
        bool? taken = null;
        try
        {
            var shown = Shown();
            string device = Target();
            taken = Write(shown, muted);
            foreach (var held in _sessions)
                if (held.Device == device && !ReferenceEquals(held.Session, shown)) Write(held.Session, muted);
        }
        catch { }
        return taken;

        static bool Write(AudioSessionControl session, bool muted)
        {
            var volume = session.SimpleAudioVolume;
            volume.Mute = muted;
            return volume.Mute;
        }
    }

    public bool Alive
    {
        get
        {
            foreach (var held in _sessions) { try { if (held.Session.State != AudioSessionState.AudioSessionStateExpired) return true; } catch { } }
            return false;
        }
    }

    private void SessionCreated(object sender, IAudioSessionControl created)
    {
        if (IsStale) return;
        bool mine = false;
        try
        {
            var session = new AudioSessionControl(created);
            mine = !session.IsSystemSoundsSession && AppIdentity.Plays(_owner, (int)session.GetProcessID);
        }
        catch { }
        if (mine) MarkStale();
    }

    private void MarkStale()
    {
        if (Interlocked.Exchange(ref _stale, 1) == 0) Stale?.Invoke();
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _stale, 1);
        if (_deviceEvents is not null) { try { _enumerator.UnregisterEndpointNotificationCallback(_deviceEvents); } catch { } }
        if (_events is not null) foreach (var held in _sessions) { try { held.Session.UnRegisterEventClient(_events); } catch { } }
        foreach (var held in _sessions) { try { held.Session.Dispose(); } catch { } }
        _sessions.Clear();
        foreach (var device in _devices)
        {
            try
            {
                if (_watch) device.AudioSessionManager.OnSessionCreated -= SessionCreated;
                device.AudioSessionManager.Dispose(); device.Dispose();
            }
            catch { }
        }
        _devices.Clear();
        _enumerator.Dispose();
    }

    private sealed class SessionEvents(PlayerVolume owner) : IAudioSessionEventsHandler
    {
        public void OnVolumeChanged(float volume, bool isMuted) => owner.Changed?.Invoke();
        public void OnStateChanged(AudioSessionState state) => owner.Changed?.Invoke();
        public void OnDisplayNameChanged(string displayName) { }
        public void OnIconPathChanged(string iconPath) { }
        public void OnChannelVolumeChanged(uint channelCount, IntPtr newChannelVolume, uint changedChannel) { }
        public void OnGroupingParamChanged(ref Guid groupingId) { }
        public void OnSessionDisconnected(AudioSessionDisconnectReason disconnectReason) { }
    }

    private sealed class DeviceEvents(Action changed) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => changed();
        public void OnDeviceAdded(string pwstrDeviceId) => changed();
        public void OnDeviceRemoved(string deviceId) => changed();
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) { if (flow == DataFlow.Render) changed(); }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
