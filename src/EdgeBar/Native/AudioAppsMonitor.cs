using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using EdgeBar.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace EdgeBar.Native;

internal sealed class AudioAppsMonitor : IDisposable
{
    private const int CoarseMs = 600;
    private const int DetailedMs = 220;
    private const int MaxVersionCache = 256;
    private static readonly int SelfPid = Environment.ProcessId;

    private readonly Dispatcher _dispatcher;
    private readonly AudioAppTracker _tracker = new();
    private readonly Dictionary<string, (string Description, string Product)> _versionCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();
    private readonly object _writeLock = new();
    private readonly System.Threading.Timer _timer;

    private bool _active;
    private bool _detailed;
    private bool _disposed;
    private int _polling;
    private string? _primaryKey;

    private IReadOnlyList<AudioAppInfo> _apps = [];
    private AudioAppInfo? _primary;
    private int _extraSoundingCount;

    public AudioAppsMonitor(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _timer = new System.Threading.Timer(_ => PollSafe(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public event Action? Changed;

    public IReadOnlyList<AudioAppInfo> Apps
    {
        get { lock (_sync) return _apps; }
    }

    public AudioAppInfo? Primary
    {
        get { lock (_sync) return _primary; }
    }

    public int ExtraSoundingCount
    {
        get { lock (_sync) return _extraSoundingCount; }
    }

    public void SetDemand(bool active, bool detailed)
    {
        lock (_sync)
        {
            if (_disposed) return;
            bool wasActive = _active;
            bool wasDetailed = _detailed;
            _active = active;
            _detailed = detailed;

            if (!active)
            {
                _timer.Change(Timeout.Infinite, Timeout.Infinite);
                _tracker.Reset();
                _primaryKey = null;
                if (_apps.Count > 0 || _primary is not null || _extraSoundingCount != 0)
                {
                    _apps = [];
                    _primary = null;
                    _extraSoundingCount = 0;
                    _dispatcher.BeginInvoke(() => { if (!_disposed) Changed?.Invoke(); });
                }
                return;
            }

            int interval = detailed ? DetailedMs : CoarseMs;
            int due = !wasActive || (!wasDetailed && detailed) ? 0 : interval;
            _timer.Change(due, interval);
        }
    }

    public void SetVolume(string appKey, float volume)
    {
        if (string.IsNullOrWhiteSpace(appKey)) return;
        float clamped = float.IsFinite(volume) ? Math.Clamp(volume, 0f, 1f) : 1f;

        lock (_sync)
        {
            if (_disposed) return;
            var list = new List<AudioAppInfo>(_apps.Count);
            foreach (var app in _apps)
            {
                if (string.Equals(app.Key, appKey, StringComparison.OrdinalIgnoreCase))
                {
                    bool unmute = clamped > 0.001f && app.Muted;
                    list.Add(app with { Volume = clamped, Muted = unmute ? false : app.Muted });
                }
                else
                {
                    list.Add(app);
                }
            }
            _apps = list;
        }

        ThreadPool.QueueUserWorkItem(_ => WriteToAppSessions(appKey, clamped, muted: null));
    }

    public void SetMuted(string appKey, bool muted)
    {
        if (string.IsNullOrWhiteSpace(appKey)) return;

        lock (_sync)
        {
            if (_disposed) return;
            var list = new List<AudioAppInfo>(_apps.Count);
            foreach (var app in _apps)
            {
                if (string.Equals(app.Key, appKey, StringComparison.OrdinalIgnoreCase))
                    list.Add(app with { Muted = muted, Sounding = muted ? false : app.Sounding });
                else
                    list.Add(app);
            }
            _apps = list;
            _primary = AudioAppTracker.SelectPrimary(_apps, _primaryKey, out int extra);
            _primaryKey = _primary?.Key;
            _extraSoundingCount = extra;
        }

        ThreadPool.QueueUserWorkItem(_ => WriteToAppSessions(appKey, volume: null, muted: muted));
    }

    private void PollSafe()
    {
        lock (_sync)
        {
            if (!_active || _disposed) return;
        }
        if (Interlocked.Exchange(ref _polling, 1) != 0) return;

        try
        {
            var samples = ReadSamples();
            long nowMs = Environment.TickCount64;
            bool raiseChanged;

            lock (_sync)
            {
                if (!_active || _disposed) return;
                var nextApps = _tracker.Update(samples, nowMs);
                var nextPrimary = AudioAppTracker.SelectPrimary(nextApps, _primaryKey, out int nextExtra);
                _primaryKey = nextPrimary?.Key;

                raiseChanged = HasMeaningfulChange(_apps, _primary, _extraSoundingCount, nextApps, nextPrimary, nextExtra, _detailed);
                _apps = nextApps;
                _primary = nextPrimary;
                _extraSoundingCount = nextExtra;
            }

            if (raiseChanged)
                _dispatcher.BeginInvoke(() => { if (!_disposed) Changed?.Invoke(); });
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException or ObjectDisposedException)
        {
        }
        finally
        {
            Interlocked.Exchange(ref _polling, 0);
        }
    }

    private List<AudioAppSample> ReadSamples()
    {
        var samples = new List<AudioAppSample>();
        using var enumerator = new MMDeviceEnumerator();
        var endpoints = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);

        for (int d = 0; d < endpoints.Count; d++)
        {
            using var device = endpoints[d];
            AudioSessionManager? manager;
            try { manager = device.AudioSessionManager; }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException) { continue; }
            if (manager is null) continue;

            var sessions = manager.Sessions;
            if (sessions is null) continue;

            for (int i = 0; i < sessions.Count; i++)
            {
                using var session = sessions[i];
                try
                {
                    if (session.IsSystemSoundsSession) continue;
                    int pid = unchecked((int)session.GetProcessID);
                    if (pid <= 0 || pid == SelfPid) continue;

                    var state = session.State;
                    if (state == AudioSessionState.AudioSessionStateExpired) continue;
                    bool active = state == AudioSessionState.AudioSessionStateActive;

                    float peak = 0f;
                    try { peak = session.AudioMeterInformation?.MasterPeakValue ?? 0f; }
                    catch (COMException) { }

                    float volume = 1f;
                    bool muted = false;
                    try
                    {
                        if (session.SimpleAudioVolume is { } sav)
                        {
                            volume = sav.Volume;
                            muted = sav.Mute;
                        }
                    }
                    catch (COMException) { }

                    var (procName, imagePath) = AppIdentity.NameAndPath(pid);
                    string key = AudioAppNames.NormalizeKey(imagePath, procName);
                    if (key.Length == 0) continue;

                    string? sessionDisplay = null;
                    try { sessionDisplay = session.DisplayName; } catch (COMException) { }

                    var (description, product) = ReadVersionInfo(imagePath);
                    string name = AudioAppNames.CleanDisplayName(sessionDisplay, description, product, procName);
                    if (!string.IsNullOrWhiteSpace(imagePath)) ProcessIcons.Prepare(imagePath);

                    samples.Add(new AudioAppSample(key, name, imagePath, peak, volume, muted, active));
                }
                catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException or ObjectDisposedException)
                {
                }
            }
        }

        return samples;
    }

    private (string Description, string Product) ReadVersionInfo(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath)) return ("", "");
        lock (_versionCache)
        {
            if (_versionCache.TryGetValue(imagePath, out var cached)) return cached;
        }

        string desc = "", product = "";
        try
        {
            if (File.Exists(imagePath))
            {
                var info = FileVersionInfo.GetVersionInfo(imagePath);
                desc = info.FileDescription?.Trim() ?? "";
                product = info.ProductName?.Trim() ?? "";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }

        lock (_versionCache)
        {
            if (_versionCache.Count >= MaxVersionCache) _versionCache.Clear();
            _versionCache[imagePath] = (desc, product);
        }
        return (desc, product);
    }

    private void WriteToAppSessions(string appKey, float? volume, bool? muted)
    {
        lock (_writeLock)
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                var endpoints = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
                for (int d = 0; d < endpoints.Count; d++)
                {
                    using var device = endpoints[d];
                    AudioSessionManager? manager;
                    try { manager = device.AudioSessionManager; }
                    catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException) { continue; }
                    if (manager is null) continue;

                    var sessions = manager.Sessions;
                    if (sessions is null) continue;

                    for (int i = 0; i < sessions.Count; i++)
                    {
                        using var session = sessions[i];
                        try
                        {
                            if (session.IsSystemSoundsSession) continue;
                            int pid = unchecked((int)session.GetProcessID);
                            if (pid <= 0 || pid == SelfPid) continue;
                            if (session.State == AudioSessionState.AudioSessionStateExpired) continue;

                            var (procName, imagePath) = AppIdentity.NameAndPath(pid);
                            if (!string.Equals(AudioAppNames.NormalizeKey(imagePath, procName), appKey, StringComparison.OrdinalIgnoreCase))
                                continue;

                            var sav = session.SimpleAudioVolume;
                            if (sav is null) continue;
                            if (muted is { } targetMute) sav.Mute = targetMute;
                            if (volume is { } targetVol)
                            {
                                sav.Volume = targetVol;
                                if (targetVol > 0.001f && sav.Mute) sav.Mute = false;
                            }
                        }
                        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException or ObjectDisposedException)
                        {
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException or ObjectDisposedException)
            {
            }
        }
    }

    private static bool HasMeaningfulChange(
        IReadOnlyList<AudioAppInfo> oldApps, AudioAppInfo? oldPrimary, int oldExtra,
        IReadOnlyList<AudioAppInfo> newApps, AudioAppInfo? newPrimary, int newExtra,
        bool detailed)
    {
        if (oldPrimary?.Key != newPrimary?.Key
            || oldPrimary?.Name != newPrimary?.Name
            || oldExtra != newExtra
            || (oldApps.Count > 0) != (newApps.Count > 0))
            return true;

        if (!detailed) return false;

        if (oldApps.Count != newApps.Count) return true;
        for (int i = 0; i < oldApps.Count; i++)
        {
            var a = oldApps[i];
            var b = newApps[i];
            if (!string.Equals(a.Key, b.Key, StringComparison.OrdinalIgnoreCase)
                || a.Name != b.Name
                || a.Sounding != b.Sounding
                || a.Muted != b.Muted
                || Math.Abs(a.Volume - b.Volume) > 0.005f
                || Math.Abs(a.Peak - b.Peak) > 0.015f
                || (a.Peak > 0f) != (b.Peak > 0f))
                return true;
        }
        return false;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _active = false;
        }
        _timer.Dispose();
    }
}
