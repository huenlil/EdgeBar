using System.ComponentModel;
using System.Diagnostics;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using EdgeBar.Protocol;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("linux")]

namespace EdgeBar.WslAgent;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args is ["serve", .. var options])
        {
            var idle = WslLink.IdleLimit;
            if (options is ["--idle-minutes", var minutes] && int.TryParse(minutes, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n <= 24 * 60)
                idle = TimeSpan.FromMinutes(n);
            return await AgentHost.RunAsync(idle);
        }
        bool cli = args is ["edgebar-cli", ..];
        s_name = cli ? "edgebar-cli" : "edgebar-notify";
        var command = cli ? EdgeBarCommandLine.Parse(args[1..], Environment.GetEnvironmentVariable(EdgeBarCommandLine.SourceVariable)) : NotifyCommandLine.Parse(args is ["notify", .. var rest] ? rest : args);
        return await NotifyCli.RunAsync(command, new NotifySender(Version, SendAsync, Start,
            Unreachable: "EdgeBar could not be reached (is it running, with this distribution switched on under notices?).",
            NotReceiving: "EdgeBar is not receiving notices from this distribution.")
        {
            Name = s_name, Usage = cli ? EdgeBarCommandLine.Usage : NotifyCommandLine.Usage, SendWaiting = SendWaitingAsync,
            SendQuick = message => SendAsync(message, quick: true)
        });
    }

    private static string s_name = "edgebar-notify";

    internal static string Version => typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";

    private static (Process? Process, int Failure, bool Report) Start(IReadOnlyList<string> program)
    {
        if (Native.FindProgram(program[0]) is not { } path) { Console.Error.WriteLine(s_name + ": " + program[0] + ": command not found"); return (null, 127, false); }
        var start = new ProcessStartInfo(path) { UseShellExecute = false };
        foreach (var argument in program.Skip(1)) start.ArgumentList.Add(argument);
        try { return (Process.Start(start), 127, false); }
        catch (Win32Exception ex) { Console.Error.WriteLine("edgebar-notify: could not start " + program[0] + ": " + ex.Message); return (null, 127, false); }
    }

    private static Task<NoticeMessage?> SendAsync(NoticeMessage message) => SendAsync(message, quick: false);

    private static async Task<NoticeMessage?> SendAsync(NoticeMessage message, bool quick)
    {
        message.EventId ??= Guid.NewGuid().ToString("N");
        NoticeProtocol.Stamp(message, DateTimeOffset.UtcNow);
        message.Distro ??= Environment.GetEnvironmentVariable("WSL_DISTRO_NAME");
        var (reply, written) = await ViaSocketAsync(message, quick ? QuickConnect : Connect);
        if (written) return reply ?? NoticeProtocol.Reply(NoticeResults.Rejected, "no-reply", message.EventId);
        return (await ViaHelperAsync(message, null, quick)).Reply;
    }

    private static readonly TimeSpan Connect = TimeSpan.FromSeconds(5), QuickConnect = TimeSpan.FromSeconds(1);

    private static async Task<(NoticeMessage? Reply, NoticeMessage? Result)> SendWaitingAsync(NoticeMessage message)
    {
        message.EventId ??= Guid.NewGuid().ToString("N");
        NoticeProtocol.Stamp(message, DateTimeOffset.UtcNow);
        message.Distro ??= Environment.GetEnvironmentVariable("WSL_DISTRO_NAME");
        var wait = TimeSpan.FromMilliseconds(message.TimeoutMs ?? NoticeProtocol.MaxTimeoutMs) + WslLink.ResultSlack + WslLink.ResultSlack;
        var path = AgentPaths.Socket();
        if (path is not null && File.Exists(path))
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            bool written = false;
            try
            {
                using (var connecting = new CancellationTokenSource(Connect)) await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), connecting.Token);
                await using var stream = new NetworkStream(socket);
                (var reply, written) = await NoticeFrames.ExchangeAsync(stream, message, WslLink.CliReplyWait);
                if (written)
                {
                    reply ??= NoticeProtocol.Reply(NoticeResults.Rejected, "no-reply", message.EventId);
                    return (reply, reply.Waiting == true ? await ResultAsync(stream, wait) : null);
                }
            }
            catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException) { if (written) return (NoticeProtocol.Reply(NoticeResults.Rejected, "no-reply", message.EventId), null); }
        }
        return await ViaHelperAsync(message, wait);
    }

    private static async Task<NoticeMessage?> ResultAsync(Stream stream, TimeSpan wait)
    {
        using var limit = new CancellationTokenSource(wait);
        try
        {
            while (await NoticeFrames.ReadMessageAsync(stream, limit.Token) is { } next)
                if (next.Type == NoticeTypes.Result) return next;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or SocketException or ObjectDisposedException) { }
        return null;
    }

    private static async Task<(NoticeMessage? Reply, bool Written)> ViaSocketAsync(NoticeMessage message, TimeSpan connect)
    {
        var path = AgentPaths.Socket();
        if (path is null || !File.Exists(path)) return (null, false);
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            using (var connecting = new CancellationTokenSource(connect)) await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), connecting.Token);
            await using var stream = new NetworkStream(socket);
            return await NoticeFrames.ExchangeAsync(stream, message, WslLink.CliReplyWait);
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException) { return (null, false); }
    }

    private static async Task<(NoticeMessage? Reply, NoticeMessage? Result)> ViaHelperAsync(NoticeMessage message, TimeSpan? resultWait, bool quick = false)
    {
        string? helper = null;
        if (AgentPaths.BridgeConfig is not { } config) return default;
        try
        {
            var json = await File.ReadAllBytesAsync(config);
            helper = JsonSerializer.Deserialize(json, NoticeJson.Default.AgentBridgeConfig)?.Helper;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        if (string.IsNullOrEmpty(helper) || !Path.IsPathRooted(helper) || !File.Exists(helper)) return default;
        var start = new ProcessStartInfo(helper) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true };
        start.ArgumentList.Add("--stdio");
        if (quick) WslLink.MarkQuick(start.Environment);
        Process? process;
        try { process = Process.Start(start); }
        catch (Win32Exception) { return default; }
        if (process is null) return default;
        using (process)
        {
            NoticeMessage? reply = null;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await NoticeFrames.WriteAsync(process.StandardInput.BaseStream, message, timeout.Token);
                process.StandardInput.Close();
                reply = await NoticeFrames.ReadMessageAsync(process.StandardOutput.BaseStream, timeout.Token);
                if (reply is { Result: NoticeResults.Rejected, Detail: "unreachable" }) reply = null;
                NoticeMessage? result = null;
                if (reply?.Waiting == true && resultWait is { } wait)
                {
                    result = await ResultAsync(process.StandardOutput.BaseStream, wait);
                    timeout.CancelAfter(TimeSpan.FromSeconds(10));
                }
                await process.WaitForExitAsync(timeout.Token);
                return (reply, result);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(true); } catch (Exception kill) when (kill is InvalidOperationException or Win32Exception) { }
                return (reply, null);
            }
        }
    }
}

internal static class AgentPaths
{
    public static string? Home => Environment.GetEnvironmentVariable("HOME") is { Length: > 0 } home && Path.IsPathRooted(home) ? home : null;
    public static string? BridgeConfig => Home is { } home ? Path.Combine(home, ".local", "share", "edgebar", "bridge.json") : null;

    public static string? Socket()
    {
        var runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (string.IsNullOrEmpty(runtime) || !Directory.Exists(runtime)) return null;
        try
        {
            if (File.GetUnixFileMode(runtime) != (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute)) return null;
            var uid = Native.UserId();
            if (uid == Native.Unknown || Native.OwnerOf(runtime) != uid) return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        return Path.Combine(runtime, "edgebar-notify.sock");
    }
}

internal static class Native
{
    public static uint UserId()
    {
        try
        {
            foreach (var line in File.ReadLines("/proc/self/status"))
                if (line.StartsWith("Uid:", StringComparison.Ordinal)
                    && uint.TryParse(line[4..].Trim().Split('\t', ' ')[0], out var uid)) return uid;
        }
        catch (IOException) { }
        return Unknown;
    }
    public const uint Unknown = uint.MaxValue;

    private static nint _statx = -1;
    private static nint StatxFunction()
    {
        if (_statx == -1)
            _statx = System.Runtime.InteropServices.NativeLibrary.TryLoad("libc.so.6", out var library)
                && System.Runtime.InteropServices.NativeLibrary.TryGetExport(library, "statx", out var function) ? function : 0;
        return _statx;
    }

    public static uint OwnerOf(string path)
    {
        if (path.Contains('\0')) return Unknown;
        return OwnerByStatx(path) ?? OwnerByStatCommand(path);
    }

    private static unsafe uint? OwnerByStatx(string path)
    {
        const int AtFdCwd = -100, AtSymlinkNoFollow = 0x100;
        const uint StatxUid = 0x8;
        nint function = StatxFunction();
        if (function == 0) return null;
        byte[] name = System.Text.Encoding.UTF8.GetBytes(path + "\0");
        byte* result = stackalloc byte[256];
        int code;
        fixed (byte* file = name)
            code = ((delegate* unmanaged<int, byte*, int, uint, byte*, int>)function)(AtFdCwd, file, AtSymlinkNoFollow, StatxUid, result);
        if (code != 0 || (*(uint*)result & StatxUid) == 0) return null;
        return *(uint*)(result + 20);
    }

    private static uint OwnerByStatCommand(string path)
    {
        if (new[] { "/usr/bin/stat", "/bin/stat" }.FirstOrDefault(File.Exists) is not { } stat) return Unknown;
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo(stat) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("-c"); start.ArgumentList.Add("%u"); start.ArgumentList.Add("--"); start.ArgumentList.Add(path);
            using var process = System.Diagnostics.Process.Start(start);
            if (process is null) return Unknown;
            if (!process.WaitForExit(3000))
            {
                try { process.Kill(); } catch (InvalidOperationException) { }
                return Unknown;
            }
            var text = process.StandardOutput.ReadToEnd();
            return process.ExitCode == 0 && uint.TryParse(text.Trim(), out var uid) ? uid : Unknown;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return Unknown; }
    }

    public static string? FindProgram(string name)
    {
        if (name.Length == 0) return null;
        if (name.Contains('/')) return Path.GetFullPath(name);
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "/usr/local/bin:/usr/bin:/bin").Split(':'))
        {
            var path = Path.Combine(folder.Length == 0 ? "." : folder, name);
            try
            {
                if (File.Exists(path) && (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0) return Path.GetFullPath(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    public static uint? PeerUser(System.Net.Sockets.Socket socket)
    {
        const int SolSocket = 1, SoPeerCred = 17;
        Span<byte> credentials = stackalloc byte[12];
        try
        {
            int length = socket.GetRawSocketOption(SolSocket, SoPeerCred, credentials);
            return length >= 8 ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(credentials[4..]) : null;
        }
        catch (System.Net.Sockets.SocketException) { return null; }
    }

    public static string MachineId()
    {
        foreach (var path in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" })
            try { if (File.Exists(path)) return File.ReadAllText(path).Trim(); } catch (IOException) { }
        return "";
    }

    public static readonly EdgeBar.Protocol.DBus.BusLookup BusLookup = new(Environment.GetEnvironmentVariable, File.Exists, OwnerOf,
        folder =>
        {
            try { return Directory.Exists(folder) ? Directory.GetFiles(folder) : []; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
        },
        path =>
        {
            try { var info = new FileInfo(path); return info.Exists && info.Length <= 4096 ? File.ReadAllText(path) : null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        },
        MachineId());

    public static string? LinkTarget(string path)
    {
        try { return new FileInfo(path).LinkTarget; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    public static IEnumerable<LinuxProcess> Processes()
    {
        foreach (var folder in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(folder), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var pid)) continue;
            string status;
            try { status = File.ReadAllText(folder + "/status"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (WslIdle.Parse(pid, status) is { } process) yield return process;
        }
    }
}
