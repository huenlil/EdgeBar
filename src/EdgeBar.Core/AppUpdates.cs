using System.Net;
using System.Text.Json;

namespace EdgeBar.Core;

public enum AppUpdateStage { Idle, Checking, Available, Downloading, Ready, Installing }
public sealed record AppRelease(string Version, ReleaseNotes Notes, long Size);

public interface IAppUpdateBackend
{
    string CurrentVersion { get; }
    bool CanInstall { get; }
    AppRelease? PendingRelease { get; }
    Task<AppRelease?> CheckAsync(CancellationToken cancellation);
    Task<AppRelease?> CheckAsync(bool beta, CancellationToken cancellation) => CheckAsync(cancellation);
    Task DownloadAsync(AppRelease release, Action<int> progress, CancellationToken cancellation);
    void PrepareRestart();
    RestartFailure? LastRestartFailure => null;
}

public sealed class UpdateCheckException(HttpStatusCode status, TimeSpan? retryAfter)
    : HttpRequestException($"The update manifest request failed with status {(int)status}.", null, status)
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

public sealed class UpdateWriteException(Exception inner) : Exception("The update package could not be written.", inner);

public static class UpdateSchedule
{
    public static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(90);
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);
    public static readonly TimeSpan MaxRetryAfter = TimeSpan.FromDays(1);

    public static TimeSpan Backoff(int failures) => failures switch
    {
        <= 0 => TimeSpan.Zero, 1 => TimeSpan.FromMinutes(15), 2 => TimeSpan.FromHours(1), _ => TimeSpan.FromHours(4)
    };

    public static DateTimeOffset NextCheck(DateTimeOffset started, DateTimeOffset? lastSuccess, int failures, DateTimeOffset? lastFailure, DateTimeOffset? retryUntil)
    {
        var due = started + StartupDelay;
        if (lastSuccess is { } success && success + Interval > due) due = success + Interval;
        if (failures > 0 && lastFailure is { } failure && failure + Backoff(failures) > due) due = failure + Backoff(failures);
        if (retryUntil is { } retry && retry > due) due = retry;
        return due;
    }
}

public sealed class AppUpdateState
{
    public DateTimeOffset? LastSuccess { get; set; }
    public string? AvailableVersion { get; set; }
    public string? PromptedVersion { get; set; }
    public string? SkippedVersion { get; set; }
    public bool AutoCheck { get; set; } = false;
    public bool Beta { get; set; }
    public string? RunVersion { get; set; }
    public string? UpdatedFrom { get; set; }
}

public sealed class AppUpdates
{
    private readonly IAppUpdateBackend _backend;
    private readonly string _stateFile;
    private readonly Func<DateTimeOffset> _clock;
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private readonly AppUpdateState _state = new();
    private readonly DateTimeOffset _started;
    private int _failures;
    private DateTimeOffset? _lastFailure, _retryUntil;
    private Task? _check;
    private bool _quiet;
    private CancellationTokenSource? _download;
    public event Action? Changed;
    public AppUpdateStage Stage { get; private set; }
    public AppRelease? Release { get; private set; }
    public string CurrentVersion => _backend.CurrentVersion;
    public bool CanInstall => _backend.CanInstall;
    public bool HasUpdate => Release is not null;
    public bool IsBusy => Stage is AppUpdateStage.Checking or AppUpdateStage.Downloading or AppUpdateStage.Installing;
    public int Progress { get; private set; }
    public string? Error { get; private set; }
    public DateTimeOffset? LastChecked { get; private set; }
    public bool RestartFailed { get; }
    public DateTimeOffset NextBackgroundCheck => UpdateSchedule.NextCheck(_started, LastChecked, _failures, _lastFailure, _retryUntil);

    public AppUpdates(IAppUpdateBackend backend, string dataDirectory, Func<DateTimeOffset>? clock = null)
    {
        _backend = backend; _clock = clock ?? (() => DateTimeOffset.UtcNow); _started = _clock();
        _stateFile = Path.Combine(dataDirectory, "update-state.json");
        var legacyFile = Path.Combine(dataDirectory, "update-prompt.txt");
        bool ranBefore = File.Exists(_stateFile) || File.Exists(legacyFile);
        LoadState(legacyFile);
        RecordRun(ranBefore);
        LastChecked = _state.LastSuccess;
        var failure = backend.LastRestartFailure;
        Release = backend.PendingRelease;
        Stage = Release is null ? AppUpdateStage.Idle : AppUpdateStage.Ready;
        RestartFailed = failure is not null;
        Error = failure switch
        {
            RestartFailure.Declined => Loc.S("appupdates.administrator_rights_were_not_granted_so"),
            RestartFailure.Failed => Loc.S("appupdates.the_program_files_could_not_be"),
            _ => null
        };
    }

    public bool AutoCheck
    {
        get => _state.AutoCheck;
        set { if (_state.AutoCheck == value) return; _state.AutoCheck = value; SaveState(); Notify(); }
    }

    public bool Beta
    {
        get => _state.Beta;
        set
        {
            if (_state.Beta == value) return;
            _state.Beta = value;
            if (!value)
            {
                if (ApplicationVersion.IsPrerelease(_state.AvailableVersion)) _state.AvailableVersion = null;
                if (ApplicationVersion.IsPrerelease(Release?.Version))
                {
                    if (Stage == AppUpdateStage.Checking) Release = null;
                    else if (Stage == AppUpdateStage.Available) { Release = null; Stage = AppUpdateStage.Idle; }
                }
            }
            SaveState(); Notify();
        }
    }

    public string? UpdatedFrom => _state.UpdatedFrom;

    public void MarkNotesSeen()
    {
        if (_state.UpdatedFrom is null) return;
        _state.UpdatedFrom = null; SaveState(); Notify();
    }

    private void RecordRun(bool ranBefore)
    {
        string? previous = _state.RunVersion, current = CurrentVersion;
        if (previous == current) return;
        int order = previous is null ? 1 : ApplicationVersion.Compare(current, previous);
        if (order > 0 && (previous is not null || ranBefore)) _state.UpdatedFrom = _state.UpdatedFrom is { Length: > 0 } earlier ? earlier : previous ?? "";
        else if (order < 0) _state.UpdatedFrom = null;
        _state.RunVersion = current; SaveState();
    }

    public bool IsSkipped(string? version) => version is not null && version == _state.SkippedVersion;

    public string? NoticeVersion
    {
        get
        {
            var version = Release?.Version ?? _state.AvailableVersion;
            return version is not null && !IsSkipped(version) && ApplicationVersion.Compare(version, CurrentVersion) > 0 ? version : null;
        }
    }

    public void SkipVersion()
    {
        if (Release is null || IsSkipped(Release.Version)) return;
        _state.SkippedVersion = Release.Version; SaveState(); Notify();
    }

    public Task CheckAsync(bool manual, CancellationToken cancellation = default)
    {
        if (!manual) return Task.CompletedTask;
        if (_check is { IsCompleted: false }) { _quiet = false; return _check; }
        if (Stage is AppUpdateStage.Downloading or AppUpdateStage.Ready or AppUpdateStage.Installing) return Task.CompletedTask;
        _quiet = false;
        return _check = CheckCoreAsync(cancellation);
    }

    public Task CheckInBackgroundAsync(bool networkAvailable, CancellationToken cancellation = default) => Task.CompletedTask;

    private async Task CheckCoreAsync(CancellationToken cancellation)
    {
        Stage = AppUpdateStage.Checking; Error = null; Notify();
        try
        {
            var release = await _backend.CheckAsync(Beta, cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (!Beta && ApplicationVersion.IsPrerelease(release?.Version))
            {
                release = await _backend.CheckAsync(false, cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (ApplicationVersion.IsPrerelease(release?.Version)) release = null;
            }
            Release = release; LastChecked = _clock();
            _failures = 0; _lastFailure = null; _retryUntil = null;
            _state.LastSuccess = LastChecked; _state.AvailableVersion = release?.Version; SaveState();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _failures++; _lastFailure = _clock();
            if (ex is UpdateCheckException { RetryAfter: { } wait } && wait > TimeSpan.Zero)
                _retryUntil = _lastFailure + (wait < UpdateSchedule.MaxRetryAfter ? wait : UpdateSchedule.MaxRetryAfter);
            if (!_quiet) Error = Loc.S("appupdates.updates_cannot_be_checked_right_now");
        }
        finally { Stage = HasUpdate ? AppUpdateStage.Available : AppUpdateStage.Idle; Notify(); }
    }

    public bool ShouldPrompt(bool settingsVisible, bool settingsActive) => settingsVisible && settingsActive &&
        Stage is AppUpdateStage.Available or AppUpdateStage.Ready && Release?.Version != _state.PromptedVersion && !IsSkipped(Release?.Version);

    public void MarkPromptShown()
    {
        if (Release is null) return;
        _state.PromptedVersion = Release.Version; SaveState();
    }

    public async Task DownloadAsync(CancellationToken cancellation = default)
    {
        if (IsBusy || Release is null || !CanInstall || Stage == AppUpdateStage.Ready) return;
        var release = Release;
        using var download = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        _download = download; Stage = AppUpdateStage.Downloading; Progress = 0; Error = null; Notify();
        try
        {
            await _backend.DownloadAsync(release, value =>
            {
                void Report() { if (Stage != AppUpdateStage.Downloading || _download != download) return; Progress = Math.Clamp(value, 0, 100); Notify(); }
                if (_context is null) Report(); else _context.Post(_ => Report(), null);
            }, download.Token);
            download.Token.ThrowIfCancellationRequested();
            Progress = 100; Stage = AppUpdateStage.Ready;
        }
        catch (OperationCanceledException) when (download.IsCancellationRequested) { Stage = AppUpdateStage.Available; }
        catch (UpdateWriteException) { Stage = AppUpdateStage.Available; Error = Loc.S("appupdates.the_update_package_could_not_be_2"); }
        catch (Exception) { Stage = AppUpdateStage.Available; Error = Loc.S("appupdates.the_update_package_could_not_be"); }
        finally { _download = null; Notify(); }
    }

    public void CancelDownload() => _download?.Cancel();

    public bool PrepareRestart(Action saveSettings)
    {
        if (Stage != AppUpdateStage.Ready || !CanInstall) return false;
        Stage = AppUpdateStage.Installing; Error = null; Notify();
        try { saveSettings(); _backend.PrepareRestart(); return true; }
        catch (Exception) { Stage = AppUpdateStage.Ready; Error = Loc.S("appupdates.the_update_cannot_be_installed_right"); Notify(); return false; }
    }

    private void LoadState(string legacyFile)
    {
        try
        {
            if (File.Exists(_stateFile))
            {
                var saved = JsonSerializer.Deserialize<AppUpdateState>(File.ReadAllText(_stateFile));
                if (saved is not null)
                {
                    _state.LastSuccess = saved.LastSuccess is { } time && time <= _clock() ? time : null;
                    _state.AvailableVersion = saved.AvailableVersion; _state.PromptedVersion = saved.PromptedVersion;
                    _state.SkippedVersion = saved.SkippedVersion; _state.AutoCheck = saved.AutoCheck; _state.Beta = saved.Beta;
                    _state.RunVersion = saved.RunVersion; _state.UpdatedFrom = saved.UpdatedFrom;
                }
            }
            else if (File.Exists(legacyFile))
            {
                _state.PromptedVersion = File.ReadAllText(legacyFile).Trim() is { Length: > 0 } version ? version : null;
                if (SaveState()) File.Delete(legacyFile);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }

    private bool SaveState()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_stateFile)!);
            File.WriteAllText(_stateFile + ".tmp", JsonSerializer.Serialize(_state));
            File.Move(_stateFile + ".tmp", _stateFile, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private void Notify() => Changed?.Invoke();
}
