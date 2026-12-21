using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using EdgeBar.Core;
using EdgeBar.Core.Notices;
using EdgeBar.Protocol;

namespace EdgeBar.Native;

internal sealed class NoticePipeServer : IDisposable
{
    internal sealed record Answer(NoticeMessage Reply, Task<NoticeMessage>? Result = null, Action? Abandoned = null);

    private const int Instances = 4;
    internal const int Waiters = 16;
    private static readonly TimeSpan WaitLimit = TimeSpan.FromMilliseconds(NoticeProtocol.MaxTimeoutMs) + TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ReplyLimit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ReleaseLimit = TimeSpan.FromSeconds(2);
    private static Task s_released = Task.CompletedTask;
    private readonly Func<NoticeMessage, Task<Answer>> _handle;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _listeners = [];
    private readonly object _gate = new();
    private readonly List<Task> _waits = [];
    private int _waiting;
    // (sec-L2). It is above the notices' own limit (NoticeCenter.Admit), which still decides for notices.
    private readonly IntakeGate _intake = new(300, TimeSpan.FromSeconds(10));
    private int _live;
    public string Name { get; }
    public string? Error { get; private set; }
    public Action<Exception>? Failed { get; set; }

    private static readonly Lazy<PipeSecurity> s_security = new(BuildSecurity);

    public NoticePipeServer(Func<NoticeMessage, Task<Answer>> handle, string? name = null)
    {
        _handle = handle;
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        using var identity = WindowsIdentity.GetCurrent();
        Name = name ?? NoticeProtocol.PipeName(process.SessionId, identity.User?.Value ?? Environment.UserName);
    }

    public void Start()
    {
        var previous = s_released;
        for (int i = 0; i < Instances; i++) _listeners.Add(Task.Run(() => ListenAsync(previous)));
    }

    private static PipeSecurity BuildSecurity()
    {
        var security = new PipeSecurity();
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User!;
        security.SetOwner(user);
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance | PipeAccessRights.Synchronize, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        return security;
    }

    private async Task ListenAsync(Task previous)
    {
        try { await previous.WaitAsync(ReleaseLimit, _stop.Token); }
        catch (Exception) when (!_stop.IsCancellationRequested) { }
        catch (OperationCanceledException) { return; }
        var retry = TimeSpan.FromMilliseconds(200);
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            bool first = false;
            try
            {
                lock (_gate)
                {
                    first = _live == 0;
                    var options = PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : PipeOptions.None);
                    pipe = NamedPipeServerStreamAcl.Create(Name, PipeDirection.InOut, Instances + Waiters, PipeTransmissionMode.Byte, options, 0, 0, s_security.Value);
                    _live++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Error = first && HeldByAnotherUser()
                    ? Loc.S("noticepipeserver.another_user_holds_the_channel_s")
                    : ex.Message;
                try { await Task.Delay(retry, _stop.Token); } catch (OperationCanceledException) { return; }
                retry = TimeSpan.FromTicks(Math.Min(retry.Ticks * 2, TimeSpan.FromSeconds(5).Ticks));
                continue;
            }
            Error = null;
            retry = TimeSpan.FromMilliseconds(200);
            bool kept = false;
            try
            {
                await pipe.WaitForConnectionAsync(_stop.Token);
                kept = await ServeAsync(pipe);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or InvalidDataException) { }
            finally
            {
                if (!kept)
                {
                    await pipe.DisposeAsync();
                    lock (_gate) _live--;
                }
            }
        }
    }

    private async Task WaitAsync(NamedPipeServerStream pipe, Answer answer)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            limit.CancelAfter(WaitLimit);
            var gone = pipe.ReadAsync(new byte[1], limit.Token).AsTask();
            _ = gone.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
            var first = await Task.WhenAny(answer.Result!, gone);
            if (first == answer.Result)
            {
                using var reply = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                reply.CancelAfter(ReplyLimit);
                await NoticeFrames.WriteAsync(pipe, await answer.Result!, reply.Token);
            }
            else answer.Abandoned?.Invoke();
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or InvalidDataException) { answer.Abandoned?.Invoke(); }
        catch (Exception ex) { Failed?.Invoke(ex); answer.Abandoned?.Invoke(); }
        finally
        {
            await pipe.DisposeAsync();
            lock (_gate) { _live--; _waiting--; }
        }
    }

    private bool HeldByAnotherUser()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", Name, PipeDirection.InOut, PipeOptions.None);
            client.Connect(200);
            return !PipeOwner.IsMine(client);
        }
        catch (UnauthorizedAccessException) { return true; }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException) { return false; }
    }

    private async Task<bool> ServeAsync(NamedPipeServerStream pipe)
    {
        while (!_stop.IsCancellationRequested)
        {
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            idle.CancelAfter(Idle);
            NoticeMessage? message;
            try { message = await NoticeFrames.ReadMessageAsync(pipe, idle.Token); }
            catch (InvalidDataException)
            {
                idle.CancelAfter(ReplyLimit);
                await NoticeFrames.WriteAsync(pipe, NoticeProtocol.Reply(NoticeResults.Rejected, "bad-frame"), idle.Token);
                return false;
            }
            if (message is null) return false;
            Answer answer;
            if (!_intake.Admit(Environment.TickCount64)) answer = new(NoticeProtocol.Reply(NoticeResults.Rejected, "rate-limited", message.EventId));
            else
            {
                try { answer = await _handle(message); }
                catch (Exception ex) when (ex is not OperationCanceledException) { Failed?.Invoke(ex); answer = new(NoticeProtocol.Reply(NoticeResults.Rejected, "internal-error")); }
            }
            // A wait beyond the limit is not kept: the sender hears that nobody waits and the notice is given up.
            bool waits = answer.Result is not null;
            if (waits)
            {
                bool room;
                lock (_gate) { room = _waiting < Waiters; if (room) _waiting++; }
                if (!room)
                {
                    answer.Abandoned?.Invoke();
                    answer = new(NoticeProtocol.Reply(NoticeResults.Rejected, "too-many-waiting", message.EventId));
                    waits = false;
                }
            }
            idle.CancelAfter(ReplyLimit);
            try { await NoticeFrames.WriteAsync(pipe, answer.Reply, idle.Token); }
            catch when (waits)
            {
                lock (_gate) _waiting--;
                answer.Abandoned?.Invoke();
                throw;
            }
            if (!waits) continue;
            var wait = WaitAsync(pipe, answer);
            lock (_gate) { _waits.RemoveAll(task => task.IsCompleted); _waits.Add(wait); }
            return true;
        }
        return false;
    }

    public void Dispose()
    {
        _stop.Cancel();
        Task[] waits;
        lock (_gate) waits = [.. _waits];
        var all = Task.WhenAll([.. _listeners, .. waits]);
        s_released = all;
        _ = all.ContinueWith(_ => _stop.Dispose(), TaskScheduler.Default);
    }
}
