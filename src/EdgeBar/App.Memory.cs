using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public partial class App
{
    private DispatcherTimer? _trim, _release, _tidy, _finalizerPass, _unseenRelease;
    private DateTime _usedAt = DateTime.UtcNow;
    private DateTime? _trimmedAt;
    private bool _unseen;
    private DateTime _seenAt = DateTime.MinValue;
    private DateTime? _unseenReleasedAt;
    private bool _deepReleased, _prewarming;
    private bool _finalizerTrimWs;
    internal MemoryPlan MemoryPlan => MemoryPlan.For(Settings.MemoryMode);

    internal void RequestTrim() { _usedAt = DateTime.UtcNow; ScheduleTrim(); TidySoon(); ScheduleAskedRelease(AfterClosing); }

    private bool _releaseAsked;
    private DateTime _askedReleaseAt = DateTime.MinValue;
    private DispatcherTimer? _askedRelease, _askedMeasure;
    private long _askedBefore;
    private string? _memoryNoticeId;
    private static readonly TimeSpan AskedNow = TimeSpan.FromMilliseconds(200);
    private TimeSpan AfterClosing => TimeSpan.FromMilliseconds(Math.Clamp(Settings.AnimationDuration, 0, 2000) + 400);
    private static readonly TimeSpan MeasureAfter = TimeSpan.FromMilliseconds(1500);

    internal bool ReleaseMemoryNow()
    {
        if (Exiting || _releaseAsked) return true;
        if (MemoryNotice.Cooling(_askedReleaseAt, DateTime.UtcNow)) { PostMemoryNotice(MemoryNotice.Kind.Recent); return false; }
        _releaseAsked = true;
        if (!Panels.Any(panel => panel.IsExpanded) && PanelOrSettingsBusy()) PostMemoryNotice(MemoryNotice.Kind.AfterSettings);
        ScheduleAskedRelease(AskedNow);
        return true;
    }

    private void ScheduleAskedRelease(TimeSpan after)
    {
        if (!_releaseAsked || Exiting) return;
        if (_askedRelease is null)
        {
            _askedRelease = new DispatcherTimer(DispatcherPriority.ApplicationIdle, Dispatcher);
            _askedRelease.Tick += (_, _) => RunAskedRelease();
        }
        _askedRelease.Stop(); _askedRelease.Interval = after; _askedRelease.Start();
    }

    private void RunAskedRelease()
    {
        _askedRelease?.Stop();
        if (!_releaseAsked || Exiting || PanelOrSettingsBusy()) return;
        _releaseAsked = false;
        _askedReleaseAt = DateTime.UtcNow;
        _askedBefore = PrivateWorkingSet();
        if (MemoryPlan.TrimWhenIdle) { TrimNow(); ScheduleTrim(); }
        else DeepRelease(synchronous: false);
        if (_askedMeasure is null)
        {
            _askedMeasure = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = MeasureAfter };
            _askedMeasure.Tick += (_, _) =>
            {
                _askedMeasure.Stop();
                if (Exiting) return;
                long after = PrivateWorkingSet();
                PostMemoryNotice(MemoryNotice.Kind.Released, _askedBefore > 0 && after > 0 ? Math.Max(0, _askedBefore - after) : -1);
            };
        }
        _askedMeasure.Stop(); _askedMeasure.Start();
    }

    private void PostMemoryNotice(MemoryNotice.Kind kind, long freedBytes = 0)
    {
        if (Notices is not { } notices || !Settings.NoticesEnabled) return;
        if (_memoryNoticeId is { } previous && !notices.IsPending(previous)) { notices.Hub.Delete(previous); _memoryNoticeId = null; }
        if (notices.Post(MemoryNotice.Input(kind, freedBytes, DateTimeOffset.Now)).Notice is { } notice) _memoryNoticeId = notice.Id;
    }

    private static long PrivateWorkingSet()
    {
        var counters = new PROCESS_MEMORY_COUNTERS_EX2 { cb = (uint)Marshal.SizeOf<PROCESS_MEMORY_COUNTERS_EX2>() };
        return GetProcessMemoryInfo(GetCurrentProcess(), ref counters, counters.cb) ? (long)counters.PrivateWorkingSetSize : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_MEMORY_COUNTERS_EX2
    {
        public uint cb, PageFaultCount;
        public nuint PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage,
            QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage, PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }
    [DllImport("psapi.dll")] private static extern bool GetProcessMemoryInfo(IntPtr process, ref PROCESS_MEMORY_COUNTERS_EX2 counters, uint size);

    internal void WeatherReleased()
    {
        WeatherData.ReleaseCachedSnapshots(KeepWeatherKey());
        _trimmedAt = null;
        ScheduleTrim();
    }

    private string? KeepWeatherKey()
    {
        if (!ShownSettings.Any(s => s.WeatherPage)) return null;
        return WeatherData.ActiveCityKey(Settings);
    }

    private bool PanelOrSettingsBusy() =>
        Panels.Any(panel => panel.IsExpanded || panel.IsResizing) || _settingsWindow is { WindowState: not WindowState.Minimized };

    internal bool CanTrimBackgroundWork => !Exiting && !PanelOrSettingsBusy();

    private void ScheduleTrim()
    {
        _trim?.Stop();
        if (Exiting || MemoryPlan.NextTrim(_usedAt, _trimmedAt, _seenAt, _unseen) is not { } due) return;
        if (_trim is null)
        {
            _trim = new DispatcherTimer(DispatcherPriority.ApplicationIdle, Dispatcher);
            _trim.Tick += (_, _) => Trim();
        }
        var wait = due - DateTime.UtcNow;
        _trim.Interval = wait > TimeSpan.FromSeconds(1) ? wait : TimeSpan.FromSeconds(1);
        _trim.Start();
    }

    private bool _powerWarmed;

    internal void WarmPowerIfNeeded()
    {
        if (Exiting || _powerWarmed || !MemoryPlan.WarmAtStart) return;
        if (!ShownSettings.Any(s => s.MonitorPage && s.ShowsExpanded(ExpandedItem.Power))) return;
        _powerWarmed = true;
        PowerWarm.Start(Dispatcher);
    }

    private void Trim()
    {
        _trim?.Stop();
        if (Exiting || _unseen || MemoryPlan.TrimDue(_usedAt, _trimmedAt) is null) return;
        if (PanelOrSettingsBusy()) { RequestTrim(); return; }
        TrimNow();
        ScheduleTrim();
    }

    private void TrimNow()
    {
        _trimmedAt = DateTime.UtcNow;
        WeatherData.ReleaseCachedSnapshots(KeepWeatherKey());
        WeatherCache.ReleaseMemory();
        WeatherNotices.PruneExpired();
        PlaceFinder.Shared.ReleaseMemory();
        NoticeSoundPlayer.ClearCache();
        if (!MemoryPlan.KeepCaches)
        {
            CompactText.ClearCaches();
            UI.ClearStaticCaches();
            MonitorDraw.ClearStaticCaches();
            Notices?.Icons.TrimCache(32);
            Lyrics?.TrimCache(16);
#if ENABLE_CLIPBOARD
            Shelf?.TrimCache(32);
            ShelfFiles.TrimCache(128, 32);
#endif
            ModelDetails.ClearStaticCaches();
            QuotaBar.ClearStaticCaches();
            IslandDecor.ClearCaches();
        }
        foreach (var panel in Panels) panel.TrimNoticeWindowGpuCaches();
        CollectAndCompact(trimWorkingSet: true, synchronous: false);
    }

    private void CollectAndCompact(bool trimWorkingSet, bool synchronous)
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        if (synchronous)
        {
            GC.WaitForPendingFinalizers();
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            OptimizeNativeHeaps(trimWorkingSet);
            return;
        }
        _finalizerTrimWs |= trimWorkingSet;
        if (_finalizerPass is null)
        {
            _finalizerPass = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(140) };
            _finalizerPass.Tick += (_, _) => RunFinalizerCompactionPass();
        }
        _finalizerPass.Stop();
        _finalizerPass.Start();
    }

    private void RunFinalizerCompactionPass()
    {
        _finalizerPass?.Stop();
        bool trimWs = _finalizerTrimWs;
        _finalizerTrimWs = false;
        if (Exiting || PanelOrSettingsBusy()) return;
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        OptimizeNativeHeaps(trimWs);
        if (!trimWs) ThreadPool.QueueUserWorkItem(_ => HeapPages.Trim());
    }

    private static void OptimizeNativeHeaps(bool trimWorkingSet)
    {
        HeapPages.OptimizeHeaps();
        if (trimWorkingSet) SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
    }

    private void ScheduleTidy()
    {
        if (Exiting || _unseen || MemoryPlan.TidyEvery is not { } every) { _tidy?.Stop(); return; }
        if (_tidy is null)
        {
            _tidy = new DispatcherTimer(DispatcherPriority.ApplicationIdle, Dispatcher);
            _tidy.Tick += (_, _) => Tidy();
        }
        if (_tidy.Interval != every) _tidy.Interval = every;
        if (!_tidy.IsEnabled) _tidy.Start();
    }

    private static readonly TimeSpan TidyAfterUse = TimeSpan.FromSeconds(15);
    private void TidySoon()
    {
        if (Exiting || _unseen || MemoryPlan.TidyEvery is null) return;
        ScheduleTidy();
        _tidy!.Stop(); _tidy.Interval = TidyAfterUse; _tidy.Start();
    }

    private void Tidy()
    {
        if (Exiting || _unseen || MemoryPlan.TidyEvery is not { } every) { _tidy?.Stop(); return; }
        if (_tidy!.Interval != every) _tidy.Interval = every;
        if (PanelOrSettingsBusy()) return;

        if (MemoryPlan.IdleRelease is { } idleThreshold)
        {
            var idle = UserInputIdle();
            if (!_deepReleased && idle >= idleThreshold)
            {
                DeepRelease(synchronous: false);
                return;
            }
            if (_deepReleased && idle < TimeSpan.FromSeconds(30))
            {
                TriggerPrewarm();
                return;
            }
        }

        long used = GC.GetGCMemoryInfo(GCKind.FullBlocking).PromotedBytes;
        if (used > 0 && GC.GetGCMemoryInfo().TotalCommittedBytes - used < MemoryPlan.TidyAbove) return;
        CollectAndCompact(trimWorkingSet: false, synchronous: false);
    }

    private void DeepRelease(bool synchronous)
    {
        _unseenRelease?.Stop();
        StopKeptReadings();
        if (Exiting || MemoryPlan.TrimWhenIdle || PanelOrSettingsBusy()) return;
        _deepReleased = true;
        _prewarming = false;
        _trimmedAt = DateTime.UtcNow;
        WeatherData.ReleaseCachedSnapshots(KeepWeatherKey());
        WeatherCache.ReleaseMemory();
        WeatherNotices.PruneExpired();
        PlaceFinder.Shared.ReleaseMemory();
        NoticeSoundPlayer.ClearCache();
        Notices?.Icons.TrimCache(48);
        Lyrics?.TrimCache(16);
#if ENABLE_CLIPBOARD
        Shelf?.TrimCache(48);
        ShelfFiles.TrimCache(128, 32);
#endif
        BrowserLabel.ReleaseHiddenDrawings(Dispatcher);
        CompactText.ClearCaches();
        foreach (var panel in Panels) panel.TrimNoticeWindowGpuCaches();
        CollectAndCompact(trimWorkingSet: true, synchronous: synchronous);
    }

    internal void TriggerPrewarm()
    {
        ResumeKeptReadings();
        if (Exiting || !_deepReleased || _prewarming || MemoryPlan.TrimWhenIdle) return;
        _deepReleased = false;
        _prewarming = true;
        if (KeepWeatherKey() is { Length: > 0 } key) WeatherData.PrewarmSnapshotAsync(key);
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            if (Exiting || MemoryPlan.TrimWhenIdle) { _prewarming = false; return; }
            BrowserRaster.WarmScratchTarget();
            var panel = MainPanel;
            if (panel is null || panel.IsExpanded) { _prewarming = false; return; }
            BrowserLabel.PrewarmLabels(Dispatcher, panel.ExpandedHost, () => _prewarming = false);
        });
    }

    internal void OnPointerApproaching(bool entered)
    {
        if (entered && HeapPages.Out) ThreadPool.QueueUserWorkItem(_ => HeapPages.Prefetch());
        ResumeKeptReadings();
        if (_deepReleased && !MemoryPlan.TrimWhenIdle) TriggerPrewarm();
    }

    private bool _keptReadingsAway;
    private bool KeepsPageReadings => MemoryPlan.KeepReading && !DisplayPower.Unseen && !_keptReadingsAway && ShownSettings.Any(s => PanelPages.Shown(s, PanelPage.Monitor));
    private void StopKeptReadings()
    {
        if (!MemoryPlan.KeepReading || Exiting) return;
        _keptReadingsAway = true;
        if (!_pageExtras || _presentingMonitor.Count > 0) return;
        _pageLinger?.Stop(); _pageExtras = false;
        ApplyMonitorDemand(lingered: true);
    }
    private void ResumeKeptReadings()
    {
        if (!_keptReadingsAway || Exiting || DisplayPower.Unseen) return;
        _keptReadingsAway = false;
        if (_pageExtras) { LingerPageExtras(); return; }
        StartKeptReadings();
    }
    internal void StartKeptReadings()
    {
        if (Exiting || _presentingMonitor.Count > 0 || !KeepsPageReadings) return;
        var demand = ExpandedDemand.None;
        bool power = false;
        foreach (var panel in Panels)
            if (panel.KeptMonitorDemand is { } shown) { demand |= shown; power |= panel.KeptMonitorPower; }
        if (demand == ExpandedDemand.None) return;
        if (_lastPageDemand == ExpandedDemand.None) _pagePower = power;
        if (_pageExtras && demand == _lastPageDemand) return;
        _lastPageDemand = demand;
        _pageExtras = true;
        ApplyMonitorDemand(lingered: false);
    }

    internal void OnPanelExpanded()
    {
        if (HeapPages.Out) ThreadPool.QueueUserWorkItem(_ => HeapPages.Prefetch());
        _unseenRelease?.Stop();
        _deepReleased = false;
    }

    internal void InstallMemorySessionWatch()
    {
        _heapPages = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = HeapPagesEvery };
        _heapPages.Tick += (_, _) =>
        {
            if (Exiting || _unseen || PanelOrSettingsBusy()) return;
            ThreadPool.QueueUserWorkItem(_ => HeapPages.Trim());
        };
        if (!_unseen) _heapPages.Start();
        bool first = true;
        _bootTrim = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(2) };
        _bootTrim.Tick += (_, _) =>
        {
            _bootTrim.Stop();
            if (first && !Exiting)
            {
                first = false;
                _bootTrim.Interval = TimeSpan.FromSeconds(12);
                _bootTrim.Start();
                if (!_unseen && !PanelOrSettingsBusy() && PrivateWorkingSet() > (80L << 20))
                    ThreadPool.QueueUserWorkItem(_ => HeapPages.Trim());
                return;
            }
            if (Exiting || PanelOrSettingsBusy()) return;
            CollectAndCompact(trimWorkingSet: true, synchronous: false);
        };
        _bootTrim.Start();
    }

    private DispatcherTimer? _heapPages, _bootTrim, _refreshTidy;
    private static readonly TimeSpan HeapPagesEvery = TimeSpan.FromSeconds(20);

    internal void TidyAfterUsageRefresh()
    {
        if (Exiting || _unseen || PanelOrSettingsBusy()) return;
        if (_refreshTidy is null)
        {
            _refreshTidy = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(1500) };
            _refreshTidy.Tick += (_, _) =>
            {
                _refreshTidy.Stop();
                if (Exiting || _unseen || PanelOrSettingsBusy()) return;
                if (GC.GetGCMemoryInfo().TotalCommittedBytes > (12L << 20))
                    CollectAndCompact(trimWorkingSet: false, synchronous: false);
                else
                    ThreadPool.QueueUserWorkItem(_ => HeapPages.Trim());
            };
        }
        _refreshTidy.Stop();
        _refreshTidy.Start();
    }

    internal void UninstallMemorySessionWatch()
    {
        _heapPages?.Stop();
        _bootTrim?.Stop();
        _refreshTidy?.Stop();
        _finalizerPass?.Stop();
        _unseenRelease?.Stop();
        _askedRelease?.Stop();
        _askedMeasure?.Stop();
    }

    private void OnUnseenChanged()
    {
        if (Exiting) return;
        bool unseen = DisplayPower.Unseen;
        if (unseen == _unseen)
        {
            if (unseen && DisplayPower.Locked && _unseenRelease?.IsEnabled == true) { _unseenRelease.Stop(); QueueUnseenRelease(); }
            return;
        }
        _unseen = unseen;
        if (unseen)
        {
            StopKeptReadings();
            _trim?.Stop(); _tidy?.Stop(); _heapPages?.Stop(); _refreshTidy?.Stop();
            if (DisplayPower.Locked) QueueUnseenRelease();
            else
            {
                if (_unseenRelease is null)
                {
                    _unseenRelease = new DispatcherTimer(DispatcherPriority.ApplicationIdle, Dispatcher) { Interval = UnseenReleaseAfter };
                    _unseenRelease.Tick += (_, _) => ReleaseUnseen();
                }
                _unseenRelease.Stop(); _unseenRelease.Start();
            }
            return;
        }
        _unseenRelease?.Stop();
        _seenAt = DateTime.UtcNow;
        ResumeKeptReadings();
        if (!MemoryPlan.TrimWhenIdle && _deepReleased) TriggerPrewarm();
        ScheduleTrim();
        ScheduleTidy();
        _heapPages?.Start();
    }

    private static readonly TimeSpan UnseenReleaseAfter = TimeSpan.FromSeconds(10);
    private void QueueUnseenRelease() => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, ReleaseUnseen);

    private void ReleaseUnseen()
    {
        _unseenRelease?.Stop();
        if (Exiting || !_unseen) return;
        if (MemoryPlan.TrimWhenIdle)
        {
            if (PanelOrSettingsBusy() || !MemoryPlan.ReleasesWhenUnseen(_usedAt, _trimmedAt, _unseenReleasedAt)) return;
            TrimNow();
            _unseenReleasedAt = _trimmedAt;
        }
        else if (!_deepReleased) DeepRelease(synchronous: false);
    }

    internal void ApplyMemoryMode()
    {
        var plan = MemoryPlan;
        RowFrames.Use(plan);
        _keptReadingsAway = false;
        BrowserLabel.KeepDrawingsWhenHidden = plan.KeepCaches;
        if (!plan.KeepCaches)
        {
            _deepReleased = false;
            _prewarming = false;
            BrowserLabel.ReleaseHiddenDrawings(Dispatcher);
        }
        foreach (var panel in Panels) { panel?.ScheduleWeatherRelease(); panel?.ScheduleAgendaRelease(); }
        Monitor?.UsePlan(plan);
        if (Monitor is not null) ApplyMonitorDemand(lingered: false);
        Devices?.UsePlan(plan);
        if (Media is not null) UseMediaPlan(Media, plan);
        if (plan.WarmAtStart) { WarmMonitor(); WarmPowerIfNeeded(); PageWarm.Start(Dispatcher, Settings); }
        if (plan.KeepReading) Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, StartKeptReadings);
        RequestTrim();
        ScheduleTidy();
    }

    private static void UseMediaPlan(MediaSessions media, MemoryPlan plan) => media.MeterLinger = plan.MediaLinger;

    private void WarmMonitor()
    {
        if (Exiting || !ShownSettings.Any(s => PanelPages.Shown(s, PanelPage.Monitor))) return;
        Monitor ??= CreateMonitor();
        Monitor.Warm();
    }

    internal void RequestRelease()
    {
        if (Exiting) return;
        if (_release is null)
        {
            _release = new DispatcherTimer(DispatcherPriority.ApplicationIdle, Dispatcher);
            _release.Tick += (_, _) => ReleaseUnused();
        }
        _release.Stop(); _release.Interval = MemoryPlan.ReleaseAfter; _release.Start();
    }

    private void ReleaseUnused()
    {
        _release?.Stop();
        if (Exiting) return;
        var shown = ShownSettings.ToList();
        bool monitorWanted = shown.Any(s => s.MonitorPage || s.ShowsMonitor(s.Style));
        bool devicesWanted = shown.Any(s => s.DevicesPage || s.ShowsDevices(s.Style));
#if ENABLE_CLIPBOARD
        bool clipboardWanted = shown.Any(s => s.ClipboardPage);
#endif
        bool musicWanted = shown.Any(s => s.MediaWanted);
        bool noticesWanted = shown.Any(s => s.NoticesEnabled);
        bool released = false, later = false;
        foreach (var panel in Panels) released |= panel.ReleaseHiddenPages();
        if (Monitor is { } monitor && !monitorWanted && _presentingMonitor.Count + _stripMonitor.Count + _heldStrip.Count == 0 && !_pageExtras)
        {
            if (!monitor.Resting) later = true;
            else { Monitor = null; monitor.Dispose(); released = true; }
        }
        if (Devices is { } devices && !devicesWanted && _devicePages.Count + _deviceStrips.Count == 0 && !_deviceSettings)
        {
            if (devices.Demand != DeviceDemand.None) later = true;
            else { Devices = null; _deviceNotices = null; devices.Changed -= DeviceBatteriesChanged; devices.Dispose(); released = true; }
        }
        if (_restingMedia is { } media) { _restingMedia = null; media.Dispose(); released = true; }
        if (!musicWanted && Media is null && _restingMedia is null) Lyrics?.Rest();
#if ENABLE_CLIPBOARD
        if (!clipboardWanted) released |= Shelf.Rest();
#endif
        if (!noticesWanted) Notices?.Icons.Clear();
        if (!QuotaWantedAnywhere) Usage?.ReleaseAll();
        else Usage?.PruneDisabled(DataSettings());
        if (later) { _release!.Interval = TimeSpan.FromSeconds(15); _release.Start(); }
        if (released) { _trimmedAt = null; ScheduleTrim(); }
    }

    private static TimeSpan UserInputIdle()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
        uint elapsedMs = unchecked((uint)Environment.TickCount - info.dwTime);
        return TimeSpan.FromMilliseconds(elapsedMs);
    }

    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, nint minimum, nint maximum);

#if MEM_BENCH
    internal void BenchTriggerRelease(int arg)
    {
        if (MemoryPlan.TrimWhenIdle)
        {
            foreach (var panel in Panels) { panel.BenchReleaseHiddenTransientViews(); }
            _trimmedAt = null;
            _usedAt = DateTime.UtcNow - TimeSpan.FromHours(1);
            Trim();
            if (_finalizerPass?.IsEnabled == true)
            {
                _finalizerPass.Stop();
                GC.WaitForPendingFinalizers();
                RunFinalizerCompactionPass();
            }
        }
        else
        {
            if (arg == 1) CollectAndCompact(trimWorkingSet: false, synchronous: true);
            else DeepRelease(synchronous: true);
        }
    }

    internal void BenchTriggerPrewarm()
    {
        TriggerPrewarm();
    }
#endif
}
