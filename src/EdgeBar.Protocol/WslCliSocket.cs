namespace EdgeBar.Protocol;

public static class WslCliSocket
{
    public static bool Relays(string? type) => type is NoticeTypes.Notify or NoticeTypes.List or NoticeTypes.Remove or NoticeTypes.Agent;

    public static async Task ServeAsync(Stream stream, Func<NoticeMessage, Task<NoticeMessage>> relay, Func<string> status,
        Func<string, long?, Task> waitResult, CancellationToken token)
    {
        try
        {
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
            idle.CancelAfter(TimeSpan.FromSeconds(30));
            while (await NoticeFrames.ReadMessageAsync(stream, idle.Token) is { } message)
            {
                NoticeMessage reply;
                if (message.Type == NoticeTypes.Status) reply = NoticeProtocol.Reply(NoticeResults.Accepted, status());
                else if (!Relays(message.Type)) reply = NoticeProtocol.Reply(NoticeResults.Rejected, "unknown-type");
                else reply = await relay(message);
                await NoticeFrames.WriteAsync(stream, reply, idle.Token);
                if (reply.Waiting == true && message.EventId is { } id) { await waitResult(id, message.TimeoutMs); return; }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or System.Net.Sockets.SocketException) { }
    }
}
