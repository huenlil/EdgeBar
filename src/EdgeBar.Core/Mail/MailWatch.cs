using System.Net.Sockets;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Proxy;
using MailKit.Search;
using MailKit.Security;

namespace EdgeBar.Core.Mail;

public sealed record MailEndpoint(string Host, int Port, string UserName, bool Tls = true);

public sealed record MailSecret(string? Password, string? AccessToken = null);

public sealed class MailSecretException(string message) : Exception(message);

public sealed record MailMessage(uint UidValidity, uint Uid, string FromName, string FromAddress, string Subject, string Preview, DateTimeOffset Date, string? Text = null);

public enum MailState { Connecting, Watching, Retrying, Refused }
public sealed record MailStatus(MailState State, string Detail = "");

public sealed record MailPace
{
    public TimeSpan Idle { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan Poll { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);
    public IReadOnlyList<TimeSpan> Retry { get; init; } = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(5)];
}

public sealed class MailWatch(MailEndpoint endpoint, Func<CancellationToken, Task<MailSecret>> secret, Action<MailMessage> arrived, Action<MailStatus> status, MailPace? pace = null) : IDisposable
{
    public const int MaxAtOnce = 20;
    public const int MaxPreview = 300;
    public const int MaxDownload = 1 << 20;

    static MailWatch() => System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

    private readonly MailPace _pace = pace ?? new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _signIn = new(1, 1);
    private readonly object _gate = new();
    private CancellationTokenSource? _round;
    private Task? _run;
    private uint _validity, _next;
    private volatile bool _refused;

    public void Start() { lock (_gate) _run ??= Task.Run(() => RunAsync(_stop.Token)); }

    public void Nudge(bool refused = true) { lock (_gate) { if (_refused && !refused) return; try { _round?.Cancel(); } catch (ObjectDisposedException) { } } }

    public void Dispose()
    {
        try { _stop.Cancel(); } catch (ObjectDisposedException) { }
    }

    private async Task RunAsync(CancellationToken stop)
    {
        int failures = 0;
        while (!stop.IsCancellationRequested)
        {
            using var round = CancellationTokenSource.CreateLinkedTokenSource(stop);
            lock (_gate) _round = round;
            bool refused = false;
            _refused = false;
            try
            {
                status(new(MailState.Connecting));
                await SessionAsync(() => failures = 0, round.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (OperationCanceledException) when (round.IsCancellationRequested) { failures = 0; continue; }
            catch (Exception ex) when (ex is AuthenticationException or MailSecretException) { _refused = refused = true; status(new(MailState.Refused, Detail(ex))); }
            catch (Exception ex) when (Transient(ex)) { status(new(MailState.Retrying, Detail(ex))); }
            try
            {
                if (refused) await Task.Delay(Timeout.InfiniteTimeSpan, round.Token).ConfigureAwait(false);
                else await Task.Delay(_pace.Retry[Math.Min(failures++, _pace.Retry.Count - 1)], round.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested) { failures = 0; }
            catch (OperationCanceledException) { break; }
            finally { lock (_gate) _round = null; }
        }
    }

    private static bool Transient(Exception ex) => ex is IOException or SocketException or ProxyProtocolException or ImapProtocolException or ImapCommandException or TimeoutException
        or ServiceNotConnectedException or ServiceNotAuthenticatedException or SslHandshakeException or OperationCanceledException or InvalidOperationException or FolderNotFoundException;

    private static string Detail(Exception ex)
    {
        string text = (ex is ImapCommandException command && command.ResponseText is { Length: > 0 } said ? said : ex.Message).ReplaceLineEndings(" ").Trim();
        return text.Length > 200 ? text[..200] + "…" : text;
    }

    private static async Task<IMailFolder> OpenAsync(ImapClient client, MailEndpoint endpoint, MailSecret secret, MailPace pace, CancellationToken stop)
    {
        client.Timeout = (int)pace.Timeout.TotalMilliseconds;
        client.CheckCertificateRevocation = false;
        if (endpoint.Tls) client.ProxyClient = MailProxy.System(endpoint.Host, endpoint.Port);
        await client.ConnectAsync(endpoint.Host, endpoint.Port, endpoint.Tls ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.None, stop).ConfigureAwait(false);
        if (secret.AccessToken is { Length: > 0 } token) await client.AuthenticateAsync(new SaslMechanismOAuth2(endpoint.UserName, token), stop).ConfigureAwait(false);
        else
        {
            client.AuthenticationMechanisms.Remove("XOAUTH2"); client.AuthenticationMechanisms.Remove("OAUTHBEARER");
            await client.AuthenticateAsync(endpoint.UserName, secret.Password ?? "", stop).ConfigureAwait(false);
        }
        if (client.Capabilities.Contains(ImapCapability.Id))
            await client.IdentifyAsync(new ImapImplementation { Name = "EdgeBar", Version = ApplicationVersion.Current, Vendor = "EdgeBar" }, stop).ConfigureAwait(false);
        var inbox = client.Inbox;
        await inbox.OpenAsync(FolderAccess.ReadOnly, stop).ConfigureAwait(false);
        return inbox;
    }

    public static async Task<(bool Refused, string Detail)?> CheckAsync(MailEndpoint endpoint, MailSecret secret, CancellationToken stop, MailPace? pace = null)
    {
        using var client = new ImapClient();
        try
        {
            await OpenAsync(client, endpoint, secret, pace ?? new(), stop).ConfigureAwait(false);
            await client.DisconnectAsync(true, stop).ConfigureAwait(false);
            return null;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
        catch (AuthenticationException ex) { return (true, Detail(ex)); }
        catch (Exception ex) when (Transient(ex) || ex is ArgumentException) { return (false, Detail(ex)); }
    }

    private async Task<MailSecret> SignInSecretAsync(CancellationToken stop)
    {
        await _signIn.WaitAsync(stop).ConfigureAwait(false);
        try { return await secret(stop).ConfigureAwait(false); }
        finally { _signIn.Release(); }
    }

    public async Task<string?> ReadBodyAsync(uint validity, uint uid, CancellationToken cancel)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancel, _stop.Token);
        var stop = request.Token;
        using var client = new ImapClient();
        var inbox = await OpenAsync(client, endpoint, await SignInSecretAsync(stop).ConfigureAwait(false), _pace, stop).ConfigureAwait(false);
        if (inbox.UidValidity != validity) return null;
        var id = new UniqueId(uid);
        var items = await inbox.FetchAsync([id], new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.BodyStructure), stop).ConfigureAwait(false);
        var message = items.FirstOrDefault(item => item.UniqueId == id);
        if (message is null) return null;
        var part = message.TextBody ?? message.HtmlBody;
        if (part is null) return "";
        try { return await PartTextAsync(inbox, id, part, stop).ConfigureAwait(false); }
        catch (MessageNotFoundException) { return null; }
    }

    private static async Task<string?> PartTextAsync(IMailFolder inbox, UniqueId id, BodyPart part, CancellationToken stop)
    {
        using var entity = await inbox.GetBodyPartAsync(id, part, stop).ConfigureAwait(false);
        if (entity is not MimeKit.TextPart text) return null;
        return Tidy(text.IsHtml ? new MimeKit.Text.HtmlToText().Convert(text.Text) : text.Text);
    }

    private static async Task<string?> TextAsync(IMailFolder inbox, IMessageSummary message, CancellationToken stop)
    {
        if (message.Body is null) return null;
        var part = message.TextBody ?? message.HtmlBody;
        if (part is null) return "";
        if (part.Octets > MaxDownload) return null;
        try { return await PartTextAsync(inbox, message.UniqueId, part, stop).ConfigureAwait(false); }
        catch (Exception ex) when (ex is ImapCommandException or MessageNotFoundException) { return null; }
    }

    private static async Task<string> PreviewAsync(IMailFolder inbox, UniqueId id, CancellationToken stop)
    {
        try
        {
            var items = await inbox.FetchAsync([id], new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.PreviewText), stop).ConfigureAwait(false);
            return Preview(items.FirstOrDefault(item => item.UniqueId == id)?.PreviewText);
        }
        catch (ImapCommandException) { return ""; }
    }

    public static string Tidy(string text)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        int blank = 0;
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            string line = raw.TrimEnd();
            if (line.Length == 0) { if (builder.Length > 0) blank++; continue; }
            if (builder.Length > 0) builder.Append(blank > 0 ? "\n\n" : "\n");
            builder.Append(line);
            blank = 0;
        }
        return builder.ToString();
    }

    private async Task SessionAsync(Action watching, CancellationToken stop)
    {
        using var client = new ImapClient();
        var inbox = await OpenAsync(client, endpoint, await SignInSecretAsync(stop).ConfigureAwait(false), _pace, stop).ConfigureAwait(false);
        try
        {
            uint validity = inbox.UidValidity;
            if (_next == 0 || validity != _validity)
            {
                _validity = validity;
                _next = inbox.UidNext is { } next ? next.Id : await HighestAsync(inbox, stop).ConfigureAwait(false) + 1;
            }
            else await ReportNewAsync(inbox, stop).ConfigureAwait(false);
            watching(); status(new(MailState.Watching));

            bool changed = false;
            CancellationTokenSource? idle = null;
            inbox.CountChanged += (_, _) => { changed = true; try { idle?.Cancel(); } catch (ObjectDisposedException) { } };
            while (true)
            {
                stop.ThrowIfCancellationRequested();
                if (changed) { changed = false; await ReportNewAsync(inbox, stop).ConfigureAwait(false); continue; }
                if (client.Capabilities.Contains(ImapCapability.Idle))
                {
                    using var done = new CancellationTokenSource(_pace.Idle);
                    idle = done;
                    try { await client.IdleAsync(done.Token, stop).ConfigureAwait(false); }
                    finally { idle = null; }
                }
                else await Task.Delay(_pace.Poll, stop).ConfigureAwait(false);
                if (!changed)
                {
                    await client.NoOpAsync(stop).ConfigureAwait(false);
                    await ReportNewAsync(inbox, stop).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (client.IsConnected && !stop.IsCancellationRequested)
                try { using var bye = new CancellationTokenSource(TimeSpan.FromSeconds(5)); await client.DisconnectAsync(true, bye.Token).ConfigureAwait(false); }
                catch (Exception ex) when (Transient(ex)) { }
        }
    }

    private static async Task<uint> HighestAsync(IMailFolder inbox, CancellationToken stop)
    {
        if (inbox.Count == 0) return 0;
        var last = await inbox.FetchAsync(inbox.Count - 1, inbox.Count - 1, new FetchRequest(MessageSummaryItems.UniqueId), stop).ConfigureAwait(false);
        return last.Count > 0 ? last[^1].UniqueId.Id : 0;
    }

    private async Task ReportNewAsync(IMailFolder inbox, CancellationToken stop)
    {
        var found = await inbox.SearchAsync(SearchQuery.Uids(new UniqueIdRange(new UniqueId(_next), UniqueId.MaxValue)), stop).ConfigureAwait(false);
        var fresh = found.Where(uid => uid.Id >= _next).OrderBy(uid => uid.Id).ToList();
        if (fresh.Count == 0) return;
        uint next = fresh[^1].Id + 1;
        if (fresh.Count > MaxAtOnce) fresh = fresh.GetRange(fresh.Count - MaxAtOnce, MaxAtOnce);
        const MessageSummaryItems basic = MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.InternalDate | MessageSummaryItems.Flags;
        IList<IMessageSummary> summaries;
        try { summaries = await inbox.FetchAsync(fresh, new FetchRequest(basic | MessageSummaryItems.BodyStructure), stop).ConfigureAwait(false); }
        catch (ImapCommandException) { summaries = await inbox.FetchAsync(fresh, new FetchRequest(basic), stop).ConfigureAwait(false); }
        foreach (var summary in summaries.OrderBy(s => s.UniqueId.Id))
        {
            if (summary.Flags is { } flags && flags.HasFlag(MessageFlags.Seen)) continue;
            string? text = await TextAsync(inbox, summary, stop).ConfigureAwait(false);
            string preview = text is not null ? Preview(text) : await PreviewAsync(inbox, summary.UniqueId, stop).ConfigureAwait(false);
            var from = summary.Envelope?.From?.Mailboxes.FirstOrDefault();
            arrived(new MailMessage(_validity, summary.UniqueId.Id, from?.Name?.Trim() ?? "", from?.Address?.Trim() ?? "", summary.Envelope?.Subject?.Trim() ?? "",
                preview, summary.InternalDate ?? summary.Envelope?.Date ?? DateTimeOffset.UtcNow, text));
            _next = Math.Max(_next, summary.UniqueId.Id + 1);
        }
        _next = next;
    }

    public static string Preview(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var lines = text.ReplaceLineEndings("\n").Split('\n').Select(line => string.Join(' ', line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).Where(line => line.Length > 0);
        string joined = string.Join('\n', lines);
        return joined.Length > MaxPreview ? joined[..MaxPreview].TrimEnd() + "…" : joined;
    }
}
