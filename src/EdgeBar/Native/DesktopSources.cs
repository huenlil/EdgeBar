using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using EdgeBar.Core;

namespace EdgeBar.Native;

public sealed class DesktopSources(MuseAccount? muse = null) : IDesktopSources
{
    private readonly DesktopDataDirectories _directories = new();
    public string? UserDataDirectory(string application) => _directories.Find(application);
    public string? ReadMuseSession(Guid login) => muse?.Read(login);
    public void SaveMuseSession(Guid login, string session) => muse?.Renew(login, session);
    public ClaudeDesktopState ReadClaudeDesktop(DataLocations locations) => ClaudeDesktopReader.Read(locations);
    public GrokBotSignIn ReadGrokBotDesktop(DataLocations locations) => GrokBotDesktopReader.Read(locations);

    public async Task<string?> ReadAntigravityCliAsync(CancellationToken cancellation)
    {
        var result = await ReadAntigravityCliResultAsync(cancellation).ConfigureAwait(false);
        return result.Status == AntigravityCliStatus.Ok ? result.Report : null;
    }

    public async Task<AntigravityCliResult> ReadAntigravityCliResultAsync(CancellationToken cancellation)
    {
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin");
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Prepend(installed);
        var cli = folders.Select(folder => folder.Trim().Trim('"')).Where(Path.IsPathFullyQualified)
            .Select(folder => Path.Combine(folder, "agy.exe")).FirstOrDefault(File.Exists);
        if (cli is null) return new(AntigravityCliStatus.NotInstalled);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var startInfo = new ProcessStartInfo(cli)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath(),
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("-p");
        startInfo.ArgumentList.Add("/usage");
        startInfo.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
        startInfo.Environment["PATH"] = "";
        startInfo.Environment["NoDefaultCurrentDirectoryInExePath"] = "1";

        using var process = new Process { StartInfo = startInfo };
        bool started = false;
        int authDetected = 0;
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        async Task DrainAsync(StreamReader reader, StringBuilder buffer, CancellationToken ct)
        {
            const int MaxChars = 65_536;
            while (true)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null) break;
                if (buffer.Length < MaxChars)
                {
                    if (buffer.Length > 0) buffer.Append('\n');
                    int take = Math.Min(line.Length, MaxChars - buffer.Length);
                    if (take > 0) buffer.Append(line, 0, take);
                }
                if (line.Contains("Authentication required. Please visit the URL", StringComparison.OrdinalIgnoreCase))
                {
                    Interlocked.Exchange(ref authDetected, 1);
                    try { stop.Cancel(); } catch (ObjectDisposedException) { }
                    break;
                }
            }
        }

        try
        {
            started = process.Start();
            if (!started) return new(AntigravityCliStatus.Failed);
            process.StandardInput.Close();
            using var stdoutReader = process.StandardOutput;
            using var stderrReader = process.StandardError;
            var output = DrainAsync(stdoutReader, stdout, stop.Token);
            var errors = DrainAsync(stderrReader, stderr, stop.Token);
            await Task.WhenAll(output, errors, process.WaitForExitAsync(stop.Token)).ConfigureAwait(false);
            if (Volatile.Read(ref authDetected) != 0) return new(AntigravityCliStatus.AuthRequired);
            return AntigravityUsage.ClassifyCliOutput(process.ExitCode, stdout.ToString(), stderr.ToString());
        }
        catch (OperationCanceledException) when (Volatile.Read(ref authDetected) != 0 && !cancellation.IsCancellationRequested)
        {
            return new(AntigravityCliStatus.AuthRequired);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return new(AntigravityCliStatus.TimedOut);
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            return new(AntigravityCliStatus.Failed);
        }
        finally
        {
            try { if (started && !process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
        }
    }

    public string? UnprotectUserData(string base64)
    {
        byte[]? plain = null;
        try
        {
            plain = ProtectedData.Unprotect(Convert.FromBase64String(base64), null, DataProtectionScope.CurrentUser);
            return System.Text.Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException) { return null; }
        finally { if (plain is not null) CryptographicOperations.ZeroMemory(plain); }
    }

    private const string CursorSafeStorage = "cursor-safe-storage:v1:";

    public string? ReadCursorToken(string database)
    {
        if (!File.Exists(database)) return null;
        string? value;
        IntPtr db = IntPtr.Zero, statement = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(database, out db, 1, IntPtr.Zero) != 0) return null;
            sqlite3_busy_timeout(db, 1000);
            if (sqlite3_prepare_v2(db, "SELECT value FROM ItemTable WHERE key='cursorAuth/accessToken' LIMIT 1", -1, out statement, IntPtr.Zero) != 0) return null;
            value = sqlite3_step(statement) == 100 ? Marshal.PtrToStringUTF8(sqlite3_column_text(statement, 0)) : null;
        }
        finally
        {
            if (statement != IntPtr.Zero) sqlite3_finalize(statement);
            if (db != IntPtr.Zero) sqlite3_close(db);
        }
        if (value is null || !value.StartsWith(CursorSafeStorage, StringComparison.Ordinal)) return value;
        var folder = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(database)))!;
        try { return ChromiumSecrets.DecryptUtf8(Path.Combine(folder, "Local State"), value[CursorSafeStorage.Length..]).Trim(); }
        catch (CryptographicException ex) { throw new IOException("The Cursor sign-in cannot be decrypted.", ex); }
    }

    public IReadOnlyList<string?[]>? QueryDatabase(string database, string sql)
        => QueryDatabase(database, sql, 1000);

    internal IReadOnlyList<string?[]>? QueryDatabase(string database, string sql, int busyMilliseconds)
        => QueryDatabase(database, sql, busyMilliseconds, out _);

    internal IReadOnlyList<string?[]>? QueryDatabase(string database, string sql, int busyMilliseconds, out bool busy)
    {
        busy = false;
        if (!File.Exists(database)) return null;
        IntPtr db = IntPtr.Zero;
        try
        {
            int status = sqlite3_open_v2(database, out db, 1, IntPtr.Zero);
            if (status != 0) { busy = status is 5 or 6; return null; }
            sqlite3_busy_timeout(db, busyMilliseconds);
            var rows = ExecuteQuery(db, sql);
            if (rows is null) busy = (sqlite3_errcode(db) & 255) is 5 or 6;
            return rows;
        }
        finally
        {
            if (db != IntPtr.Zero) sqlite3_close(db);
        }
    }

    public unsafe bool ReadBlobs(string database, string sql, Action<ReadOnlySpan<byte>> visit)
    {
        if (!File.Exists(database)) return false;
        IntPtr db = IntPtr.Zero, statement = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(database, out db, 1, IntPtr.Zero) != 0) return false;
            sqlite3_busy_timeout(db, 1000);
            if (sqlite3_prepare_v2(db, sql, -1, out statement, IntPtr.Zero) != 0 || sqlite3_column_count(statement) != 1) return false;
            int step;
            while ((step = sqlite3_step(statement)) == 100)
            {
                var data = sqlite3_column_blob(statement, 0);
                int bytes = sqlite3_column_bytes(statement, 0);
                if (bytes > 0 && data == IntPtr.Zero) return false;
                visit(new ReadOnlySpan<byte>(data.ToPointer(), bytes));
            }
            return step == 101;
        }
        finally
        {
            if (statement != IntPtr.Zero) sqlite3_finalize(statement);
            if (db != IntPtr.Zero) sqlite3_close(db);
        }
    }

    private static List<string?[]>? ExecuteQuery(IntPtr db, string sql)
    {
        IntPtr statement = IntPtr.Zero;
        try
        {
            if (sqlite3_prepare_v2(db, sql, -1, out statement, IntPtr.Zero) != 0) return null;
            var rows = new List<string?[]>();
            int columns = sqlite3_column_count(statement), step;
            while ((step = sqlite3_step(statement)) == 100)
            {
                var row = new string?[columns];
                for (int i = 0; i < columns; i++) row[i] = Marshal.PtrToStringUTF8(sqlite3_column_text(statement, i));
                rows.Add(row);
            }
            return step == 101 ? rows : null;
        }
        finally
        {
            if (statement != IntPtr.Zero) sqlite3_finalize(statement);
        }
    }

    private (int Id, DateTime Started, IReadOnlyList<LocalEndpoint> Endpoints)[] _antigravity = [];
    public bool AntigravityUnreadable { get; private set; }

    public async Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation)
    {
        AntigravityUnreadable = false;
        var listeners = TcpListeners.Read();
        bool languageServer = false, agy = false;
        var wslIds = new HashSet<int>();
        int self = Environment.ProcessId;
        ProcessSnapshot.ForEach((name, id, parent) =>
        {
            if (IsLanguageServer(name)) languageServer = true;
            else if (IsAgy(name)) agy = true;
            else if (name.Equals("wsl.exe", StringComparison.OrdinalIgnoreCase) && parent != self) wslIds.Add(id);
        });
        var windows = await FindWindowsAntigravityAsync(listeners, languageServer, agy, cancellation);
        var wsl = await FindWslAntigravityAsync(listeners, wslIds, cancellation);
        return wsl.Count == 0 ? windows : [.. windows, .. wsl.Except(windows)];
    }

    private async Task<IReadOnlyList<LocalEndpoint>> FindWindowsAntigravityAsync(List<TcpListeners.Listener> listeners, bool languageServer, bool agy, CancellationToken cancellation)
    {
        var known = _antigravity.Where(p => Alive(p.Id, p.Started) &&
            p.Endpoints.All(e => listeners.Any(l => l.ProcessId == p.Id && l.Port == e.Port))).ToArray();
        if (known.Length > 0 && known.Length == _antigravity.Length) return known.SelectMany(p => p.Endpoints).ToList();
        if (!languageServer && !agy) { _antigravity = []; return []; }
        var found = FromServiceFiles(listeners);
        if (found.Count == 0 && languageServer)
        {
            var processes = await Task.Run(FindAntigravityProcesses, cancellation).WaitAsync(TimeSpan.FromSeconds(15), cancellation);
            foreach (var (pid, command) in processes)
            {
                var match = Regex.Match(command, "--csrf_token(?:=|\\s+)\"?([^\\s\"]+)");
                if (!match.Success) { AntigravityUnreadable |= command.Length == 0; continue; }
                if (StartTime(pid) is not { } started) continue;
                var endpoints = listeners.Where(l => l.ProcessId == pid).Select(l => l.Port).Distinct()
                    .SelectMany(port => new LocalEndpoint[] { new(port, "https", match.Groups[1].Value), new(port, "http", match.Groups[1].Value) }).ToList();
                if (endpoints.Count > 0) found.Add((pid, started, endpoints));
            }
        }
        _antigravity = [.. found];
        return found.SelectMany(p => p.Endpoints).ToList();
    }

    private static bool IsLanguageServer(ReadOnlySpan<char> file) => file.Contains("language_server", StringComparison.OrdinalIgnoreCase);
    private static bool IsAgy(ReadOnlySpan<char> file) => file.Equals("agy.exe", StringComparison.OrdinalIgnoreCase);

    private static List<(int Id, DateTime Started, IReadOnlyList<LocalEndpoint> Endpoints)> FromServiceFiles(List<TcpListeners.Listener> listeners)
    {
        var found = new List<(int, DateTime, IReadOnlyList<LocalEndpoint>)>();
        var folder = AntigravityUsage.DaemonFolder(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        foreach (var server in AntigravityUsage.ReadLanguageServers(folder).GroupBy(s => s.ProcessId))
        {
            int pid = server.Key;
            var endpoints = server.SelectMany(s => new LocalEndpoint[] { new(s.HttpsPort, "https", s.Token), new(s.HttpPort, "http", s.Token) })
                .Where(e => e.Port > 0 && listeners.Any(l => l.ProcessId == pid && l.Port == e.Port)).Distinct().ToList();
            if (endpoints.Count == 0 || Path.GetFileName(AppIdentity.ImagePath(pid)) is var image && !IsLanguageServer(image) && !IsAgy(image)
                || StartTime(pid) is not { } started) continue;
            found.Add((pid, started, endpoints));
        }
        return found;
    }

    private sealed record WslAntigravity(int OwnerId, DateTime OwnerStarted, AntigravityUsage.WslLanguageServer Server);
    private sealed record WslAntigravityScan(List<WslAntigravity> Servers, bool Mirrored);
    private static readonly TimeSpan WslScanWait = TimeSpan.FromSeconds(15), WslCheckWait = TimeSpan.FromSeconds(3);
    private HashSet<int> _wslIds = [];
    private long _wslChangedAt, _wslScannedAt = long.MinValue / 2;
    private bool _wslScanDue, _wslMirrored;
    private List<WslAntigravity> _wslServers = [];
    private Task<WslAntigravityScan>? _wslScan;
    private Task<bool[]>? _wslCheck;

    private async Task<IReadOnlyList<LocalEndpoint>> FindWslAntigravityAsync(List<TcpListeners.Listener> listeners, HashSet<int> wslIds, CancellationToken cancellation)
    {
        long now = Environment.TickCount64;
        if (wslIds.Count == 0)
        {
            _wslIds = []; _wslServers = []; _wslScan = null; _wslScanDue = false;
            return [];
        }
        if (!wslIds.SetEquals(_wslIds)) { _wslIds = wslIds; _wslChangedAt = now; _wslScanDue = true; }
        int had = _wslServers.Count;
        _wslServers = _wslServers.Where(s => wslIds.Contains(s.OwnerId) && Alive(s.OwnerId, s.OwnerStarted)).ToList();
        if (_wslServers.Count < had) _wslScanDue = true;

        if (_wslScan is { IsCompleted: true } finished) TakeWslScan(finished);
        else if (_wslScan is null && AntigravityUsage.WslScanDue(_wslScanDue, _wslServers.Count > 0, now, _wslChangedAt, _wslScannedAt))
        {
            _wslScanDue = false; _wslScannedAt = now;
            var scan = Task.Run(ScanWslAntigravityAsync, CancellationToken.None);
            _ = scan.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
            _wslScan = scan;
            if (await FinishedWithinAsync(scan, WslScanWait, cancellation)) TakeWslScan(scan);
        }
        else if (_wslServers.Count > 0) await CheckWslServersAsync(cancellation);
        return WslEndpoints(listeners);
    }

    private void TakeWslScan(Task<WslAntigravityScan> scan)
    {
        _wslScan = null;
        if (!scan.IsCompletedSuccessfully) { _wslServers = []; return; }
        _wslServers = scan.Result.Servers.Where(s => _wslIds.Contains(s.OwnerId)).ToList();
        _wslMirrored = scan.Result.Mirrored;
    }

    private async Task CheckWslServersAsync(CancellationToken cancellation)
    {
        if (_wslCheck is { IsCompleted: false }) return;
        var servers = _wslServers;
        var check = Task.Run(() => servers.Select(s => AntigravityUsage.IsLiveWslLanguageServer(s.Server.ProcCmdlinePath)).ToArray(), CancellationToken.None);
        _ = check.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        _wslCheck = check;
        if (!await FinishedWithinAsync(check, WslCheckWait, cancellation) || !check.IsCompletedSuccessfully) return;
        var live = check.Result;
        var kept = servers.Where((_, i) => live[i]).ToList();
        if (kept.Count < servers.Count) { _wslServers = kept; _wslScanDue = true; }
    }

    private List<LocalEndpoint> WslEndpoints(List<TcpListeners.Listener> listeners)
    {
        var endpoints = new List<LocalEndpoint>();
        if (_wslServers.Count == 0) return endpoints;
        var images = new Dictionary<int, string>();
        string Image(int pid) => images.TryGetValue(pid, out var image) ? image : images[pid] = Path.GetFileName(AppIdentity.ImagePath(pid));
        foreach (var found in _wslServers)
        {
            var server = found.Server;
            foreach (var (port, scheme) in new[] { (server.HttpsPort, "https"), (server.HttpPort, "http") })
            {
                if (port <= 0) continue;
                var owners = listeners.Where(l => l.Port == port).Select(l => (l.ProcessId, Image(l.ProcessId))).ToList();
                if (AntigravityUsage.ReachesWsl(owners, _wslMirrored)) endpoints.Add(new(port, scheme, server.Token));
            }
        }
        return endpoints.Distinct().ToList();
    }

    private static async Task<bool> FinishedWithinAsync(Task task, TimeSpan wait, CancellationToken cancellation)
    {
        if (!task.IsCompleted)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            await Task.WhenAny(task, Task.Delay(wait, stop.Token)).ConfigureAwait(false);
            stop.Cancel();
        }
        cancellation.ThrowIfCancellationRequested();
        return task.IsCompleted;
    }

    private static async Task<WslAntigravityScan> ScanWslAntigravityAsync()
    {
        var servers = new List<WslAntigravity>();
        bool mirrored = AntigravityUsage.MirroredNetworking(ReadWslConfig());
        var running = await WslNoticeBridge.RunningDistributionsAsync(CancellationToken.None).ConfigureAwait(false);
        if (running.Count == 0) return new(servers, mirrored);
        var targets = AntigravityUsage.ResolveWslTargets(FindWslProcesses(), WslLocations.DefaultDistribution(), running,
            guessFromAnyWsl: mirrored || ProcessSnapshot.Any("wslrelay.exe"));
        foreach (var (distribution, (ownerId, _)) in targets)
        {
            if (StartTime(ownerId) is not { } started) continue;
            foreach (var server in AntigravityUsage.ReadWslLanguageServers(@"\\wsl.localhost\" + distribution))
                servers.Add(new(ownerId, started, server));
        }
        return new(servers, mirrored);
    }

    private static string? ReadWslConfig()
    {
        try { return File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".wslconfig")); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static List<(int Id, string Command)> FindWslProcesses()
    {
        var processes = new List<(int Id, string Command)>();
        var locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
        if (locatorType is null) return processes;
        dynamic locator = Activator.CreateInstance(locatorType)!;
        dynamic? service = null, rows = null;
        int self = Environment.ProcessId;
        try
        {
            service = locator.ConnectServer(".", "root\\cimv2");
            rows = service.ExecQuery("SELECT ProcessId, ParentProcessId, CommandLine FROM Win32_Process WHERE Name = 'wsl.exe'");
            foreach (dynamic row in rows)
            {
                try
                {
                    int pid = Convert.ToInt32(WmiProperty(row, "ProcessId"));
                    int parent = Convert.ToInt32(WmiProperty(row, "ParentProcessId"));
                    string command = WmiProperty(row, "CommandLine") as string ?? "";
                    if (command.Length > 0 && parent != self) processes.Add((pid, command));
                }
                finally { Marshal.FinalReleaseComObject(row); }
            }
        }
        finally
        {
            if (rows is not null) Marshal.FinalReleaseComObject(rows);
            if (service is not null) Marshal.FinalReleaseComObject(service);
            Marshal.FinalReleaseComObject(locator);
        }
        return processes;
    }

    private static DateTime? StartTime(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return process.StartTime; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }
    private static bool Alive(int pid, DateTime started) => StartTime(pid) == started;

    private static List<(int Id, string Command)> FindAntigravityProcesses()
    {
        var processes = new List<(int Id, string Command)>();
        var locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
        if (locatorType is null) return processes;
        dynamic locator = Activator.CreateInstance(locatorType)!;
        dynamic? service = null, rows = null;
        try
        {
            service = locator.ConnectServer(".", "root\\cimv2");
            rows = service.ExecQuery("SELECT ProcessId, CommandLine, ExecutablePath FROM Win32_Process WHERE Name LIKE '%language_server%'");
            foreach (dynamic row in rows)
            {
                try
                {
                    int pid = Convert.ToInt32(WmiProperty(row, "ProcessId"));
                    string path = WmiProperty(row, "ExecutablePath") as string is { Length: > 0 } listed ? listed : AppIdentity.ImagePath(pid);
                    string command = WmiProperty(row, "CommandLine") as string ?? "";
                    if (path.Contains("antigravity", StringComparison.OrdinalIgnoreCase)) processes.Add((pid, command));
                }
                finally { Marshal.FinalReleaseComObject(row); }
            }
        }
        finally
        {
            if (rows is not null) Marshal.FinalReleaseComObject(rows);
            if (service is not null) Marshal.FinalReleaseComObject(service);
            Marshal.FinalReleaseComObject(locator);
        }
        return processes;
    }

    private static object? WmiProperty(object row, string name)
    {
        dynamic? properties = null, property = null;
        try
        {
            properties = ((dynamic)row).Properties_;
            property = properties.Item(name);
            return property.Value;
        }
        finally
        {
            if (property is not null) Marshal.FinalReleaseComObject(property);
            if (properties is not null) Marshal.FinalReleaseComObject(properties);
        }
    }

    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_errcode(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out IntPtr statement, IntPtr tail);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_step(IntPtr statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr sqlite3_column_blob(IntPtr statement, int column);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_bytes(IntPtr statement, int column);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_finalize(IntPtr statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_busy_timeout(IntPtr db, int milliseconds);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_count(IntPtr statement);
}
