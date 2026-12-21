using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using EdgeBar.Native;
using EdgeBar.Protocol;

namespace EdgeBar.Notify;

internal static class Program
{
    private static readonly bool Cli = typeof(Program).Assembly.GetName().Name == "edgebar-cli";
    private static string Name => Cli ? "edgebar-cli" : "edgebar-notify";
    private static readonly TimeSpan ResultSlack = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan ReplyWait = TimeSpan.FromSeconds(10);

    private static async Task<int> Main(string[] args)
    {
        Encoding? previous = null;
        try { previous = Console.OutputEncoding; Console.OutputEncoding = new UTF8Encoding(false); }
        catch (IOException) { previous = null; }
        try
        {
            var command = Cli ? EdgeBarCommandLine.Parse(args, Environment.GetEnvironmentVariable(EdgeBarCommandLine.SourceVariable)) : NotifyCommandLine.Parse(args);
            if (command.Kind == NotifyCommandKind.Stdio) return await RelayAsync(Console.OpenStandardInput(), Console.OpenStandardOutput());
            return await NotifyCli.RunAsync(command, new NotifySender(Version, SendAsync, Start,
                Unreachable: "EdgeBar is not running, or notices are switched off in its settings.",
                NotReceiving: "EdgeBar is not receiving notices (not running, or notices are off).")
            {
                Name = Name, Usage = Cli ? EdgeBarCommandLine.Usage : NotifyCommandLine.Usage, SendWaiting = SendWaitingAsync, SendQuick = SendQuickAsync
            });
        }
        finally
        {
            if (previous is not null)
                try { Console.OutputEncoding = previous; }
                catch (IOException) { }
        }
    }

    private static string Version => typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";

    internal static string PipeName()
        => NoticeProtocol.PipeName(Process.GetCurrentProcess().SessionId, WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName);

    private static async Task<NamedPipeClientStream?> ConnectAsync(int wait = 2000)
    {
        var pipe = new NamedPipeClientStream(".", PipeName(), PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await pipe.ConnectAsync(wait);
            if (PipeOwner.IsMine(pipe)) return pipe;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { }
        await pipe.DisposeAsync();
        return null;
    }

    private static async Task<NoticeMessage?> SendAsync(NoticeMessage message)
    {
        message.EventId ??= Guid.NewGuid().ToString("N");
        NoticeProtocol.Stamp(message, DateTimeOffset.UtcNow);
        await using var pipe = await ConnectAsync();
        if (pipe is null) return null;
        return (await NoticeFrames.ExchangeAsync(pipe, message, ReplyWait)).Reply;
    }

    private static async Task<NoticeMessage?> SendQuickAsync(NoticeMessage message)
    {
        message.EventId ??= Guid.NewGuid().ToString("N");
        NoticeProtocol.Stamp(message, DateTimeOffset.UtcNow);
        await using var pipe = await ConnectAsync(400);
        if (pipe is null) return null;
        return (await NoticeFrames.ExchangeAsync(pipe, message, TimeSpan.FromSeconds(3))).Reply;
    }

    private static async Task<(NoticeMessage? Reply, NoticeMessage? Result)> SendWaitingAsync(NoticeMessage message)
    {
        message.EventId ??= Guid.NewGuid().ToString("N");
        NoticeProtocol.Stamp(message, DateTimeOffset.UtcNow);
        await using var pipe = await ConnectAsync();
        if (pipe is null) return (null, null);
        var reply = (await NoticeFrames.ExchangeAsync(pipe, message, ReplyWait)).Reply;
        if (reply?.Waiting != true) return (reply, null);
        using var limit = new CancellationTokenSource(TimeSpan.FromMilliseconds(message.TimeoutMs ?? NoticeProtocol.MaxTimeoutMs) + ResultSlack);
        try
        {
            while (await NoticeFrames.ReadMessageAsync(pipe, limit.Token) is { } next)
                if (next.Type == NoticeTypes.Result) return (reply, next);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException) { }
        return (reply, null);
    }

    private static (Process? Process, int Failure, bool Report) Start(IReadOnlyList<string> program)
    {
        string name = program[0];
        string? path = Environment.GetEnvironmentVariable("PATH"), pathExt = Environment.GetEnvironmentVariable("PATHEXT");
        var file = WindowsPrograms.Find(name, path, pathExt, File.Exists, skip: AppContext.BaseDirectory);
        if (file is null && WindowsPrograms.Reparses(name))
        {
            Console.Error.WriteLine(Name + ": " + name + " reads its arguments a second time, expanding %NAME% in them; refused. Run the program itself, or through cmd /c.");
            return (null, NotifyCli.Usage, false);
        }
        bool builtin = file is null && WindowsPrograms.IsBuiltin(name);
        if (file is null && !builtin)
        {
            bool here = WindowsPrograms.Find(Path.Combine(".", name), path, pathExt, File.Exists) is not null;
            Console.Error.WriteLine(Name + ": " + name + ": command not found" + (here ? " (a program in the current folder is run as ." + Path.DirectorySeparatorChar + name + ")" : ""));
            return (null, WindowsPrograms.NotFound, true);
        }
        ProcessStartInfo start;
        if (file is not null && WindowsPrograms.RunsDirectly(file))
        {
            start = new ProcessStartInfo(file) { UseShellExecute = false };
            foreach (var argument in program.Skip(1)) start.ArgumentList.Add(argument);
        }
        else
        {
            if (WindowsPrograms.CmdArguments(file ?? name, program.Skip(1), builtin) is not { } arguments)
            {
                Console.Error.WriteLine(Name + ": " + name + " runs through cmd, which cannot be given a line break in an argument; refused.");
                return (null, NotifyCli.Usage, false);
            }
            start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), arguments) { UseShellExecute = false };
        }
        try
        {
            var process = Process.Start(start);
            if (process is null) Console.Error.WriteLine(Name + ": could not start " + name);
            return (process, NotifyCli.Usage, false);
        }
        catch (Win32Exception ex) { Console.Error.WriteLine(Name + ": could not start " + name + ": " + ex.Message); return (null, NotifyCli.Usage, false); }
    }

    internal static async Task<int> RelayAsync(Stream input, Stream output)
    {
        NamedPipeClientStream? pipe = null;
        int wait = WslLink.HelperPipeWait(Environment.GetEnvironmentVariable(WslLink.QuickVariable));
        try
        {
            while (true)
            {
                NoticeMessage? message;
                try { message = await NoticeFrames.ReadMessageAsync(input); }
                catch (InvalidDataException) { return NotifyCli.Refused; }
                if (message is null) return 0;
                NoticeMessage? reply = null;
                bool written = false;
                for (int attempt = 0; attempt < 2 && reply is null && !written; attempt++)
                {
                    pipe ??= await ConnectAsync(wait);
                    if (pipe is null) break;
                    (reply, written) = await NoticeFrames.ExchangeAsync(pipe, message, ReplyWait);
                    if (reply is null) { await pipe.DisposeAsync(); pipe = null; }
                }
                await NoticeFrames.WriteAsync(output, reply ?? NoticeProtocol.Reply(NoticeResults.Rejected, written ? "no-reply" : "unreachable", message.EventId));
                if (reply?.Waiting == true && pipe is not null)
                {
                    using var limit = new CancellationTokenSource(TimeSpan.FromMilliseconds(message.TimeoutMs ?? NoticeProtocol.MaxTimeoutMs) + ResultSlack);
                    try
                    {
                        while (await NoticeFrames.ReadMessageAsync(pipe, limit.Token) is { } next)
                            if (next.Type == NoticeTypes.Result) { await NoticeFrames.WriteAsync(output, next); break; }
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException) { }
                    await pipe.DisposeAsync(); pipe = null;
                }
            }
        }
        finally { if (pipe is not null) await pipe.DisposeAsync(); }
    }
}
