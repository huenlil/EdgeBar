using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdgeBar.Core;

public sealed record UpdatePackage(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("sha256")] string Sha256);

public sealed record UpdateManifest(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("notes")] ReleaseNotes Notes,
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("portable"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] UpdatePackage? Portable = null)
{
    public const string FileName = "update.json";
    private const long MaxSize = 1L << 30;

    public static UpdateManifest Parse(string json)
    {
        var manifest = JsonSerializer.Deserialize<UpdateManifest>(json) ?? throw new InvalidDataException("Empty update manifest.");
        return manifest.IsValid ? manifest with { Notes = manifest.Notes ?? ReleaseNotes.Of("") } : throw new InvalidDataException("Invalid update manifest.");
    }

    public string ToJson() => JsonSerializer.Serialize(this);

    public UpdatePackage? Package(UpdateMode mode) => mode == UpdateMode.Portable
        ? Portable ?? (File.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? new UpdatePackage(File, Size, Sha256) : null)
        : null;

    private bool IsValid => IsVersion(Version)
        && ((Portable is not null && IsPackage(Portable, ".zip")
                && (string.IsNullOrEmpty(File) || IsPackage(new(File, Size, Sha256), ".exe") || IsPackage(new(File, Size, Sha256), ".zip")))
            || (Portable is null && IsPackage(new(File, Size, Sha256), ".zip")));

    private static bool IsPackage(UpdatePackage package, string extension) => package.Size is > 0 and <= MaxSize &&
        !string.IsNullOrEmpty(package.File) && package.File.EndsWith(extension, StringComparison.OrdinalIgnoreCase) &&
        package.File.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') &&
        package.Sha256 is { Length: 64 } && package.Sha256.All(char.IsAsciiHexDigit);

    private static bool IsVersion(string? value) => value is not null && Regex.IsMatch(value, @"^\d+\.\d+\.\d+(-[0-9A-Za-z]+(\.[0-9A-Za-z]+)*)?\z");
}

public enum UpdateMode { None, Portable }

public enum RestartFailure { Declined, Failed }

public sealed class InstallerUpdateBackend : IAppUpdateBackend
{
    private const string PendingFile = "pending.json";
    private const string PortableFolder = "portable";
    private readonly HttpClient _http;
    private readonly Uri _manifest;
    private readonly Uri? _betaManifest;
    private readonly Func<UpdateManifest, UpdatePackage, Uri> _package;
    private readonly string _directory;
    private readonly string _appPath;
    private readonly Func<ProcessStartInfo, bool> _launch;
    private readonly DownloadRoutes? _routes;
    private UpdateManifest? _available;

    public InstallerUpdateBackend(HttpClient http, Uri manifest, Func<UpdateManifest, UpdatePackage, Uri> package, string currentVersion,
        string directory, UpdateMode mode, Func<ProcessStartInfo, bool>? launch = null, string? appPath = null, Uri? betaManifest = null,
        DownloadRoutes? routes = null)
    {
        _http = http; _manifest = manifest; _betaManifest = betaManifest; _package = package; _directory = directory; Mode = mode; _routes = routes;
        CurrentVersion = currentVersion;
        _appPath = appPath ?? Environment.ProcessPath ?? "";
        _launch = launch ?? (start => { using var process = Process.Start(start); return process is not null; });
    }

    public string CurrentVersion { get; }
    public UpdateMode Mode { get; }
    public bool CanInstall => Mode != UpdateMode.None;
    public string RestartFailureFile => Path.Combine(_directory, PortableUpdate.FailureFile);

    public AppRelease? PendingRelease
    {
        get
        {
            if (Pending() is { } manifest) return Describe(manifest);
            DeleteDownloads(); return null;
        }
    }

    public RestartFailure? LastRestartFailure
    {
        get
        {
            try
            {
                if (!File.Exists(RestartFailureFile)) return null;
                var code = File.ReadLines(RestartFailureFile).FirstOrDefault();
                File.Delete(RestartFailureFile);
                return code == PortableUpdate.Declined ? RestartFailure.Declined : RestartFailure.Failed;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    public Task<AppRelease?> CheckAsync(CancellationToken cancellation) => CheckAsync(false, cancellation);

    public async Task<AppRelease?> CheckAsync(bool beta, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var manifest = await ReadManifestAsync(_manifest, timeout.Token).ConfigureAwait(false);
        if (beta && _betaManifest is not null)
        {
            try
            {
                var newest = await ReadManifestAsync(_betaManifest, timeout.Token).ConfigureAwait(false);
                if (ApplicationVersion.Compare(newest.Version, manifest.Version) > 0) manifest = newest;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or JsonException ||
                ex is OperationCanceledException && !cancellation.IsCancellationRequested) { }
        }
        _available = IsNewer(manifest) ? manifest : null;
        return _available is null ? null : Describe(_available);
    }

    private async Task<UpdateManifest> ReadManifestAsync(Uri uri, CancellationToken cancellation)
    {
        using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new UpdateCheckException(response.StatusCode, RetryAfter(response.Headers.RetryAfter));
        return UpdateManifest.Parse(await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false));
    }

    private static TimeSpan? RetryAfter(System.Net.Http.Headers.RetryConditionHeaderValue? value) =>
        value?.Delta ?? (value?.Date is { } date ? date - DateTimeOffset.UtcNow : null);

    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);
    public async Task DownloadAsync(AppRelease release, Action<int> progress, CancellationToken cancellation)
    {
        var manifest = _available is { } available && available.Version == release.Version ? available
            : throw new InvalidOperationException("Update selection changed.");
        var package = manifest.Package(Mode) ?? throw new InvalidDataException("The release has no package for this copy.");
        Directory.CreateDirectory(_directory);
        var target = Path.Combine(_directory, package.File); var partial = target + ".partial";
        var direct = _package(manifest, package);
        var routes = _routes is null ? [direct] : await _routes.OrderAsync(direct, package.Size, cancellation).ConfigureAwait(false);
        try
        {
            await using var download = new PackageDownload(partial, package, progress);
            ExceptionDispatchInfo? failure = null;
            for (int i = 0; i < routes.Count;)
            {
                try { await DownloadFromAsync(routes[i], download, i == routes.Count - 1, cancellation).ConfigureAwait(false); failure = null; break; }
                catch (Exception ex) when (ex is not UpdateWriteException && (ex is not OperationCanceledException || !cancellation.IsCancellationRequested))
                {
                    failure = ExceptionDispatchInfo.Capture(ex);
                    if (ex is InvalidDataException)
                    {
                        bool inheritedPrefix = download.FirstSource is { } first && first != routes[i];
                        download.Restart();
                        if (inheritedPrefix) continue;
                    }
                    i++;
                }
            }
            failure?.Throw();
        }
        catch { TryDelete(partial); throw; }
        File.Move(partial, target, true);
        var pending = Path.Combine(_directory, PendingFile);
        File.WriteAllText(pending + ".tmp", manifest.ToJson());
        File.Move(pending + ".tmp", pending, true);
    }

    internal const int MaxIdle = 5;
    internal const int MaxBreaks = 20;
    internal static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(30);
    internal TimeSpan ResumeWait { get; init; } = TimeSpan.FromSeconds(2);

    private async Task DownloadFromAsync(Uri uri, PackageDownload download, bool last, CancellationToken cancellation)
    {
        var buffer = new byte[81920]; var size = download.Package.Size;
        int breaks = 0, idle = 0;
        while (download.Total < size)
        {
            long before = download.Total;
            try { await ReceiveAsync(uri, download, buffer, cancellation).ConfigureAwait(false); }
            catch (Exception ex) when (!cancellation.IsCancellationRequested && Resumable(ex))
            {
                if (download.Total == size) break;
                idle = download.Total > before ? 0 : idle + 1;
                var wait = ResumeWait * Math.Max(idle, 1);
                if (ex is PackageRequestException { RetryAfter: { } after })
                {
                    if (after > MaxRetryAfter) throw;
                    if (after > wait) wait = after;
                }
                if (++breaks > MaxBreaks || idle > (last ? MaxIdle : 0)) throw;
                await Task.Delay(wait, cancellation).ConfigureAwait(false);
            }
        }
        download.Verify();
    }

    private async Task ReceiveAsync(Uri uri, PackageDownload download, byte[] buffer, CancellationToken cancellation)
    {
        long size = download.Package.Size;
        download.Trim();
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (download.Total > 0) request.Headers.Range = new RangeHeaderValue(download.Total, null);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new PackageRequestException(response.StatusCode, RetryAfter(response.Headers.RetryAfter));
        var headers = response.Content.Headers;
        long end;
        if (response.StatusCode == HttpStatusCode.PartialContent)
        {
            if (headers.ContentRange is not { Unit: "bytes", From: { } from, To: { } to } range || from != download.Total || to < from || to >= size ||
                range.Length is { } whole && whole != size)
                throw new InvalidDataException("Package size mismatch.");
            end = to + 1;
        }
        else
        {
            if (download.Total > 0) download.Restart();
            end = size;
        }
        if (headers.ContentLength is { } length && length != end - download.Total) throw new InvalidDataException("Package size mismatch.");
        await using var source = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        stall.CancelAfter(StallTimeout);
        int read;
        while ((read = await source.ReadAsync(buffer, stall.Token).ConfigureAwait(false)) > 0)
        {
            stall.CancelAfter(StallTimeout);
            if (download.Total + read > end) throw new InvalidDataException("Package size mismatch.");
            await download.AppendAsync(uri, buffer.AsMemory(0, read), cancellation).ConfigureAwait(false);
        }
        if (download.Total < end) throw new IOException("The package ended early.");
    }

    private static bool Resumable(Exception ex) => ex switch
    {
        InvalidDataException or UpdateWriteException => false,
        HttpRequestException { StatusCode: { } status } => status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)status >= 500,
        HttpRequestException or IOException or OperationCanceledException => true,
        _ => false
    };

    private sealed class PackageRequestException(HttpStatusCode status, TimeSpan? retryAfter)
        : HttpRequestException($"The package request failed with status {(int)status}.", null, status)
    {
        public TimeSpan? RetryAfter { get; } = retryAfter;
    }

    private sealed class PackageDownload : IAsyncDisposable
    {
        private readonly FileStream _file;
        private readonly Action<int> _progress;
        private IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private int _reported = -1;

        public PackageDownload(string path, UpdatePackage package, Action<int> progress)
        {
            Package = package; _progress = progress;
            _file = Writing(() => new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true));
        }

        public UpdatePackage Package { get; }
        public long Total { get; private set; }
        public Uri? FirstSource { get; private set; }

        public void Trim() => Writing(() => { _file.SetLength(Total); _file.Position = Total; return 0; });

        public void Restart()
        {
            FirstSource = null; Total = 0; _hash.Dispose(); _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Trim();
        }

        public async Task AppendAsync(Uri source, ReadOnlyMemory<byte> data, CancellationToken cancellation)
        {
            try { await _file.WriteAsync(data, cancellation).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new UpdateWriteException(ex); }
            _hash.AppendData(data.Span);
            FirstSource ??= source;
            Total += data.Length;
            var percent = (int)(Total * 100 / Package.Size);
            if (percent != _reported) { _reported = percent; _progress(percent); }
        }

        public void Verify()
        {
            Writing(() => { _file.Flush(); return 0; });
            if (Total != Package.Size || !Matches(_hash.GetHashAndReset(), Package.Sha256)) throw new InvalidDataException("Package checksum mismatch.");
        }

        public async ValueTask DisposeAsync()
        {
            _hash.Dispose();
            try { await _file.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new UpdateWriteException(ex); }
        }

        private static T Writing<T>(Func<T> write)
        {
            try { return write(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new UpdateWriteException(ex); }
        }
    }

    public void PrepareRestart()
    {
        var manifest = Pending() ?? throw new InvalidOperationException("No verified update is ready.");
        var package = manifest.Package(Mode)!;
        var path = Path.Combine(_directory, package.File);
        bool valid;
        using (var stream = File.OpenRead(path)) valid = stream.Length == package.Size && Matches(SHA256.HashData(stream), package.Sha256);
        if (!valid) { DeleteDownloads(); throw new InvalidDataException("Package checksum mismatch."); }
        if (Mode != UpdateMode.Portable) throw new InvalidOperationException("Only portable copies can install updates.");
        var start = PortableHelper(path);
        if (!_launch(start)) throw new InvalidOperationException("Update did not start.");
    }

    private ProcessStartInfo PortableHelper(string zip)
    {
        var staging = Path.Combine(_directory, PortableFolder);
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        ZipFile.ExtractToDirectory(zip, staging);
        var source = PortableUpdate.FindPackage(staging) ?? throw new InvalidDataException("The portable package has no file list.");
        var helper = Path.Combine(source, Path.GetFileName(_appPath));
        if (!File.Exists(helper)) throw new InvalidDataException("The portable package has no " + Path.GetFileName(_appPath) + ".");
        var start = new ProcessStartInfo(helper) { UseShellExecute = false, WorkingDirectory = source };
        foreach (var argument in PortableUpdate.HelperArguments(Path.GetDirectoryName(_appPath)!, Environment.ProcessId, RestartFailureFile))
            start.ArgumentList.Add(argument);
        return start;
    }

    private UpdateManifest? Pending()
    {
        try
        {
            var path = Path.Combine(_directory, PendingFile);
            if (!File.Exists(path)) return null;
            var manifest = UpdateManifest.Parse(File.ReadAllText(path));
            if (manifest.Package(Mode) is not { } package) return null;
            var file = new FileInfo(Path.Combine(_directory, package.File));
            return IsNewer(manifest) && file.Exists && file.Length == package.Size ? manifest : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { return null; }
    }

    private bool IsNewer(UpdateManifest manifest) => ApplicationVersion.Compare(manifest.Version, CurrentVersion) > 0;
    private AppRelease Describe(UpdateManifest manifest) => new(manifest.Version, manifest.Notes, manifest.Package(Mode)?.Size ?? manifest.Size);
    private static bool Matches(byte[] hash, string expected) => Convert.ToHexString(hash).Equals(expected, StringComparison.OrdinalIgnoreCase);

    private void DeleteDownloads()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
