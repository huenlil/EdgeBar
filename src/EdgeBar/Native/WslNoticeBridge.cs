using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using EdgeBar.Core;
using EdgeBar.Core.Notices;
using EdgeBar.Protocol;

namespace EdgeBar.Native;

public enum WslAgentState { Off, NotRunning, NotPackaged, Installing, Starting, Server, Monitor, MonitorDenied, NoBus, Failed, Idle, Unsupported }

// ran nothing there for WslLink.IdleLimit, since an agent that never ends keeps the distribution and WSL's virtual machine
internal sealed class WslNoticeBridge : IDisposable
{
    public static readonly TimeSpan RunningCheck = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan IdleWsl1Check = TimeSpan.FromMinutes(2);
    private const int QuickWsl1Checks = 3;
    public static readonly TimeSpan StopWait = TimeSpan.FromMilliseconds(1500);
    private readonly Dictionary<string, WslNoticeAgent> _agents = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task> _stopping = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private bool _looping;
    private bool? _wsl1;
    private int _idleChecks;

    public event Action<string, NoticeMessage>? Received;
    public event Action? StateChanged;

    public static string? AgentPath(string rid) => WslPlatform.Find(AppContext.BaseDirectory, rid, File.Exists);
    public static string WslExe => Path.Combine(Environment.SystemDirectory, "wsl.exe");
    public static string HelperPath => Path.Combine(AppContext.BaseDirectory, "EdgeBar.Notify.exe");
    public static bool AgentPackaged => WslPlatform.AnyPackaged(AppContext.BaseDirectory, File.Exists);

    public IReadOnlyDictionary<string, (WslAgentState State, string Detail, bool Conflict)> States
    {
        get { lock (_agents) return _agents.ToDictionary(pair => pair.Key, pair => (pair.Value.State, pair.Value.Detail, pair.Value.Conflict), StringComparer.OrdinalIgnoreCase); }
    }

    public void Apply(IReadOnlyCollection<string> distributions)
    {
        var stopped = new List<WslNoticeAgent>();
        lock (_agents)
        {
            foreach (var name in _agents.Keys.Where(name => !distributions.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList())
            { stopped.Add(_agents[name]); _agents.Remove(name); }
            foreach (var name in _stopping.Where(pair => pair.Value.IsCompleted).Select(pair => pair.Key).ToList()) _stopping.Remove(name);
            foreach (var name in distributions.Where(name => !_agents.ContainsKey(name)))
            {
                var agent = new WslNoticeAgent(name, _stopping.GetValueOrDefault(name));
                agent.Received += message => Received?.Invoke(name, message);
                agent.StateChanged += () => StateChanged?.Invoke();
                _agents[name] = agent;
            }
            _wsl1 = null;
            _idleChecks = 0;
            if (_agents.Count > 0 && !_looping) { _looping = true; _ = Task.Run(LoopAsync); }
        }
        if (stopped.Count > 0)
        {
            var ending = stopped.Select(agent => (agent.Distribution, Process: agent.BeginStop())).Where(pair => pair.Process is not null).ToList();
            if (ending.Count > 0)
            {
                var finish = Task.Run(() => WslNoticeAgent.FinishStop(ending.Select(pair => pair.Process!).ToList(), StopWait));
                lock (_agents) foreach (var (name, _) in ending) _stopping[name] = finish;
            }
        }
        Wake();
        StateChanged?.Invoke();
    }

    public void Send(string distribution, NoticeMessage message)
    {
        WslNoticeAgent? agent;
        lock (_agents) _agents.TryGetValue(distribution, out agent);
        agent?.Send(message);
    }

    private void Wake() { try { _wake.Release(); } catch (SemaphoreFullException) { } }

    private async Task LoopAsync()
    {
        while (true)
        {
            List<WslNoticeAgent> idle;
            lock (_agents)
            {
                if (_agents.Count == 0 || _stop.IsCancellationRequested) { _looping = false; return; }
                idle = _agents.Values.Where(agent => agent.NeedsStart).ToList();
            }
            var wait = RunningCheck;
            try { if (idle.Count > 0) wait = await StartRunningAsync(idle); }
            catch (Exception) when (_stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                NoticeCenter.Log(ex);
                foreach (var agent in idle) agent.Fail(ex.GetType().Name);
            }
            try { await _wake.WaitAsync(wait, _stop.Token); } catch (OperationCanceledException) { }
        }
    }

    private async Task<TimeSpan> StartRunningAsync(List<WslNoticeAgent> idle)
    {
        if (_wsl1 is null)
        {
            var versions = await VersionsAsync(_stop.Token);
            _wsl1 = idle.Any(agent => versions.TryGetValue(agent.Distribution, out int version) && version == 1);
        }
        var running = await RunningDistributionsAsync(_stop.Token, anyWsl1: _wsl1 == true);
        bool waiting = false;
        foreach (var agent in idle)
        {
            if (running.Contains(agent.Distribution)) { if (agent.MayStart()) _ = agent.StartAsync(_stop.Token); }
            else { agent.MarkNotRunning(); waiting = true; }
        }
        if (_wsl1 != true || !waiting) { _idleChecks = 0; return RunningCheck; }
        return ++_idleChecks > QuickWsl1Checks ? IdleWsl1Check : RunningCheck;
    }

    public static async Task<HashSet<string>> RunningDistributionsAsync(CancellationToken token, bool anyWsl1 = false)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!anyWsl1 && !VirtualMachineRuns()) return names;
        return ParseRunning(await RunWslAsync(["--list", "--running", "--quiet"], token, Encoding.Unicode));
    }

    internal static HashSet<string> ParseRunning(string? output)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (output ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (line.Trim('\0', '﻿').Trim() is { Length: > 0 } name) names.Add(name);
        return names;
    }

    private static bool VirtualMachineRuns()
    {
        nint snap = CreateToolhelp32Snapshot(0x00000002, 0);
        if (snap == -1 || snap == 0) return false;
        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            if (!Process32FirstW(snap, ref entry)) return false;
            do
            {
                var name = (entry.szExeFile ?? "").AsSpan();
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
                if (name.Equals("vmmemWSL", StringComparison.OrdinalIgnoreCase) || name.Equals("vmmem", StringComparison.OrdinalIgnoreCase))
                    return true;
            } while (Process32NextW(snap, ref entry));
            return false;
        }
        finally { CloseHandle(snap); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize, cntUsage, th32ProcessID;
        public nuint th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool Process32FirstW(nint snapshot, ref PROCESSENTRY32W entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool Process32NextW(nint snapshot, ref PROCESSENTRY32W entry);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(nint handle);

    public static async Task<Dictionary<string, int>> VersionsAsync(CancellationToken token)
    {
        var versions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var output = await RunWslAsync(["--list", "--verbose"], token, Encoding.Unicode);
        foreach (var line in (output ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Skip(1))
        {
            var parts = line.Trim('\0').TrimStart('*').Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 && int.TryParse(parts[^1], out int version)) versions[parts[0]] = version;
        }
        return versions;
    }

    internal static async Task<string?> RunWslAsync(IEnumerable<string> arguments, CancellationToken token, Encoding? encoding = null, TimeSpan? timeout = null)
        => await RunWslWithCodeAsync(arguments, token, encoding, timeout) is (0, var text) ? text : null;

    internal static async Task<(int? Code, string Output)> RunWslWithCodeAsync(IEnumerable<string> arguments, CancellationToken token, Encoding? encoding = null, TimeSpan? timeout = null)
    {
        var start = new ProcessStartInfo(WslExe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = encoding ?? Encoding.UTF8 };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        WslLink.ClearOutputVariables(start.Environment);
        try
        {
            using var process = Process.Start(start);
            if (process is null) return (null, "");
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(timeout ?? TimeSpan.FromSeconds(20));
            var read = process.StandardOutput.ReadToEndAsync(limit.Token);
            _ = BoundedLines.ReadAsync(process.StandardError.BaseStream, 200, _ => { });
            try { await process.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException) { try { process.Kill(true); } catch (InvalidOperationException) { } return (null, ""); }
            var text = await read;
            return (process.ExitCode, text);
        }
        // The time limit may also end the reading just after the process exited (life-L5).
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or OperationCanceledException) { return (null, ""); }
    }

    public static (string Stamp, string? Hash) AgentStamp(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var hash = Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
            return (ApplicationVersion.Current + "-" + hash[..12], hash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (ApplicationVersion.Current, null); }
    }

    public void Dispose()
    {
        _stop.Cancel();
        List<Process> processes;
        lock (_agents) { processes = _agents.Values.Select(agent => agent.BeginStop()).OfType<Process>().ToList(); _agents.Clear(); }
        WslNoticeAgent.FinishStop(processes, StopWait);
    }
}

internal sealed class WslNoticeAgent(string distribution, Task? previous = null)
{
    public static readonly TimeSpan RepeatedInstallFailure = TimeSpan.FromMinutes(30);
    private const string WrapperLines = "'#!/bin/sh' '# edgebar-notify, installed by EdgeBar: shows a notice in EdgeBar on Windows. EdgeBar replaces this file only while it is unchanged.' 'exec \"$HOME/.local/share/edgebar/edgebar-agent\" notify \"$@\"'";
    private const string CliWrapperLines = "'#!/bin/sh' '# edgebar-cli, installed by EdgeBar: the command line of EdgeBar on Windows. EdgeBar replaces this file only while it is unchanged.' 'exec \"$HOME/.local/share/edgebar/edgebar-agent\" edgebar-cli \"$@\"'";
    private const string EarlierWrapperLines = "'#!/bin/sh' '# Installed by EdgeBar: shows a notice in EdgeBar on Windows.' 'exec \"$HOME/.local/share/edgebar/edgebar-agent\" notify \"$@\"'";
    private static readonly string InstallScript = $$"""
        set -eu
        umask 022
        dir="$HOME/.local/share/edgebar"
        bin="$HOME/.local/bin"
        sha() {
          if command -v sha256sum >/dev/null 2>&1; then sha256sum "$1"
          elif command -v busybox >/dev/null 2>&1 && busybox sha256sum /dev/null >/dev/null 2>&1; then busybox sha256sum "$1"
          elif command -v openssl >/dev/null 2>&1; then openssl dgst -sha256 -r "$1"
          elif command -v python3 >/dev/null 2>&1; then python3 -c 'import hashlib, sys; print(hashlib.sha256(open(sys.argv[1], "rb").read()).hexdigest())' "$1"
          else return 1; fi
        }
        if ! sha /dev/null >/dev/null 2>&1; then echo "refused: no sha256sum, busybox, openssl or python3" >&2; exit 5; fi
        mkdir -p "$dir"
        if [ -L "$dir" ] || [ ! -O "$dir" ]; then echo "refused: $dir is a link or not owned by $(id -un)" >&2; exit 3; fi
        chmod 700 "$dir"
        case $(ls -ld "$dir") in d????-??-*) ;; *) echo "refused: others can write to $dir" >&2; exit 3;; esac
        trap 'rm -f "$dir"/.new.??????' EXIT
        put() { t=$(mktemp "$dir/.new.XXXXXX"); cat > "$t"; chmod "$2" "$t"; mv -f "$t" "$1"; }
        src=$(wslpath -u "$1" 2>/dev/null) || src=""
        if [ -z "$src" ] || [ ! -r "$src" ]; then echo "refused: Windows' drives cannot be reached from here (automount off?)" >&2; exit 6; fi
        t=$(mktemp "$dir/.new.XXXXXX")
        cat < "$src" > "$t"
        sum=$(sha "$t")
        if [ "${sum%% *}" != "$4" ]; then echo "refused: the agent changed while it was copied" >&2; exit 4; fi
        chmod 755 "$t"
        mv -f "$t" "$dir/edgebar-agent"
        helper=$(wslpath -u "$2" 2>/dev/null || true)
        printf '{"helper":"%s","version":"%s"}\n' "$helper" "$3" | put "$dir/bridge.json" 644
        mkdir -p "$bin"
        b="$bin/edgebar-notify"
        ours() { printf '%s\n' {{WrapperLines}} | cmp -s - "$1" || printf '%s\n' {{EarlierWrapperLines}} | cmp -s - "$1"; }
        if [ -L "$b" ] || { [ -e "$b" ] && ! ours "$b"; }; then
          echo conflict
        else
          printf '%s\n' {{WrapperLines}} | put "$b" 755
          echo ok
        fi
        c="$bin/edgebar-cli"
        if [ ! -L "$c" ] && { [ ! -e "$c" ] || printf '%s\n' {{CliWrapperLines}} | cmp -s - "$c"; }; then
          printf '%s\n' {{CliWrapperLines}} | put "$c" 755
        fi
        printf '%s' "$3" | put "$dir/agent.version" 644
        """.ReplaceLineEndings("\n");
    private static readonly string CheckScript = $$"""
        cat "$HOME/.local/share/edgebar/agent.version" 2>/dev/null; echo
        b="$HOME/.local/bin/edgebar-notify"
        if [ -L "$b" ]; then echo conflict
        elif [ ! -e "$b" ]; then echo missing
        elif printf '%s\n' {{WrapperLines}} | cmp -s - "$b"; then echo ok
        elif printf '%s\n' {{EarlierWrapperLines}} | cmp -s - "$b"; then echo stale
        else echo conflict; fi
        {{WslPlatform.Probe}}
        """.ReplaceLineEndings("\n");
    private readonly object _gate = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private Process? _process;
    private bool _installed, _disposed;
    private volatile string? _lastError;
    private DateTimeOffset _retryAt = DateTimeOffset.MinValue;
    private readonly RetryBackoff _backoff = new();
    // This distribution's notices, counted before they are queued for the UI thread (W5). Above NoticeCenter.Admit's own
    // limit, which still decides which are shown.
    private readonly IntakeGate _intake = new(300, TimeSpan.FromSeconds(10));
    private (string Hash, int? Code)? _installFailure;
    private DateTimeOffset? _idleSince;

    public string Distribution { get; } = distribution;
    public WslAgentState State { get; private set; } = WslAgentState.Off;
    public string Detail { get; private set; } = "";
    public bool Conflict { get; private set; }
    public event Action<NoticeMessage>? Received;
    public event Action? StateChanged;

    public bool NeedsStart { get { lock (_gate) return !_disposed && _process is null && State != WslAgentState.Installing && State != WslAgentState.Starting && DateTimeOffset.UtcNow >= _retryAt; } }

    public void MarkNotRunning()
    {
        lock (_gate) _idleSince = null;
        if (State is WslAgentState.Off or WslAgentState.NotRunning or WslAgentState.Failed or WslAgentState.Idle) SetState(WslAgentState.NotRunning, "");
    }

    public bool MayStart()
    {
        lock (_gate) return _idleSince is not { } since || WslLink.StartAfterIdle(true, DateTimeOffset.UtcNow - since);
    }

    public void Fail(string detail) => Retry(detail);

    public async Task StartAsync(CancellationToken token)
    {
        if (!WslNoticeBridge.AgentPackaged) { SetState(WslAgentState.NotPackaged, ""); return; }
        bool installed;
        lock (_gate) { if (_disposed || _process is not null) return; installed = _installed; _idleSince = null; }
        try
        {
            if (previous is { IsCompleted: false })
            {
                SetState(WslAgentState.Starting, "");
                try { await previous.WaitAsync(WslNoticeBridge.StopWait * 2, token); } catch (TimeoutException) { }
            }
            if (!installed)
            {
                SetState(WslAgentState.Installing, "");
                if (await WslNoticeBridge.RunWslAsync(["-d", Distribution, "--exec", "/bin/sh", "-c", CheckScript], token) is not { } output) { Retry(InstallFailure(null)); return; }
                var check = output.Split('\n', StringSplitOptions.TrimEntries);
                var (rid, machine, libc) = WslPlatform.Select(check.Length > 2 ? check[2] : null);
                if (rid is null) { Unavailable(WslAgentState.Unsupported, Unsupported(machine, libc)); return; }
                if (WslNoticeBridge.AgentPath(rid) is not { } path) { Unavailable(WslAgentState.NotPackaged, rid); return; }
                var (stamp, hash) = WslNoticeBridge.AgentStamp(path);
                if (hash is null) { Retry("install"); return; }
                string wrapper = check.Length > 1 ? check[1] : "";
                if (check[0] != stamp || wrapper is "missing" or "stale")
                {
                    var (code, result) = await WslNoticeBridge.RunWslWithCodeAsync(["-d", Distribution, "--exec", "/bin/sh", "-c", InstallScript, "sh", path, WslNoticeBridge.HelperPath, stamp, hash], token, timeout: TimeSpan.FromSeconds(60));
                    if (code != 0) { InstallFailed(hash, code); return; }
                    wrapper = result.Contains("conflict", StringComparison.Ordinal) ? "conflict" : "ok";
                }
                Conflict = wrapper == "conflict";
                lock (_gate) { _installed = true; _installFailure = null; }
            }
            SetState(WslAgentState.Starting, "");
            var start = new ProcessStartInfo(WslNoticeBridge.WslExe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in new[] { "-d", Distribution, "--cd", "~", "--exec", "/bin/sh", "-c", "exec \"$HOME/.local/share/edgebar/edgebar-agent\" serve" }) start.ArgumentList.Add(argument);
            WslLink.ClearOutputVariables(start.Environment);
            var process = Process.Start(start);
            if (process is null) { Retry("start"); return; }
            lock (_gate)
            {
                if (_disposed) { try { process.Kill(); } catch (InvalidOperationException) { } process.Dispose(); return; }
                _process = process;
            }
            _lastError = null;
            _ = BoundedLines.ReadAsync(process.StandardError.BaseStream, 200, line => _lastError = NoticeProtocol.Clip(line, 200));
            _ = ReadAsync(process);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (ex is not (System.ComponentModel.Win32Exception or IOException or InvalidOperationException)) NoticeCenter.Log(ex);
            Retry(ex.Message);
        }
    }

    private async Task ReadAsync(Process process)
    {
        var stream = process.StandardOutput.BaseStream;
        bool reported = false;
        long started = Environment.TickCount64;
        try
        {
            await NoticeIntake.ReadAgentFramesAsync(stream, _intake, Send, message =>
            {
                reported = true;
                SetState(message.State switch
                {
                    AgentStates.Server => WslAgentState.Server, AgentStates.Monitor => WslAgentState.Monitor,
                    AgentStates.MonitorDenied => WslAgentState.MonitorDenied, AgentStates.NoBus => WslAgentState.NoBus, _ => WslAgentState.Failed
                }, message.Detail ?? "");
            }, message => Received?.Invoke(message), NoticeCenter.Log);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ObjectDisposedException) { }
        catch (Exception ex) { NoticeCenter.Log(ex); }
        int? code = null;
        try { if (process.WaitForExit(3000)) code = process.ExitCode; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        bool idle = reported && code == WslLink.IdleExitCode;
        lock (_gate)
        {
            if (_process == process) _process = null;
            if (!reported) _installed = false;
            _backoff.Ran(TimeSpan.FromMilliseconds(Environment.TickCount64 - started));
            if (idle) _idleSince = DateTimeOffset.UtcNow;
        }
        try { process.Dispose(); } catch (InvalidOperationException) { }
        if (_disposed) return;
        if (idle) SetState(WslAgentState.Idle, "");
        else Retry(_lastError is { } error && !reported ? "exited: " + error : "exited");
    }

    public void Send(NoticeMessage message)
    {
        Process? process;
        lock (_gate) process = _process;
        if (process is null) return;
        _ = Task.Run(async () =>
        {
            await _writeLock.WaitAsync();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await NoticeFrames.WriteAsync(process.StandardInput.BaseStream, message, limit.Token); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException or InvalidDataException or OperationCanceledException) { }
            finally { _writeLock.Release(); }
        });
    }

    private void Retry(string detail, TimeSpan? wait = null)
    {
        lock (_gate)
        {
            var next = _backoff.Next();
            _retryAt = DateTimeOffset.UtcNow + (wait ?? next);
        }
        SetState(WslAgentState.Failed, detail);
    }

    private void InstallFailed(string hash, int? code)
    {
        bool repeated;
        lock (_gate) { repeated = code is 3 or 4 or 5 or 6 && _installFailure == (hash, code); _installFailure = (hash, code); }
        Retry(InstallFailure(code), repeated ? RepeatedInstallFailure : null);
    }

    internal static string InstallFailure(int? code) => code switch
    {
        3 => Loc.S("wslnoticebridge.cannot_install_local_share_edgebar_is"),
        4 => Loc.S("wslnoticebridge.cannot_install_the_copied_agent_differs"),
        5 => Loc.S("wslnoticebridge.cannot_install_the_distribution_has_no"),
        6 => Loc.S("wslnoticebridge.cannot_install_the_distribution_cannot_r"),
        null => Loc.S("wslnoticebridge.install_timed_out_or_wsl_exe"),
        _ => "install (" + code + ")"
    };

    internal static string Unsupported(string machine, string libc)
    {
        return (machine.Length > 0 ? machine : "?") + (libc.Length > 0 ? ", " + libc : "");
    }

    private void Unavailable(WslAgentState state, string detail)
    {
        lock (_gate) _retryAt = DateTimeOffset.UtcNow + RepeatedInstallFailure;
        SetState(state, detail);
    }

    private void SetState(WslAgentState state, string detail)
    {
        if (State == state && Detail == detail) return;
        State = state; Detail = detail;
        StateChanged?.Invoke();
    }

    public Process? BeginStop()
    {
        Process? process;
        lock (_gate) { _disposed = true; process = _process; _process = null; }
        if (process is null) return null;
        try { process.StandardInput.Close(); } catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
        return process;
    }

    public static void FinishStop(IReadOnlyList<Process> processes, TimeSpan budget)
    {
        long deadline = Environment.TickCount64 + (long)budget.TotalMilliseconds;
        foreach (var process in processes)
        {
            try { if (!process.WaitForExit((int)Math.Max(0, deadline - Environment.TickCount64))) process.Kill(true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            process.Dispose();
        }
    }
}
