using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgeBar.Core;

namespace EdgeBar.Native;

public sealed class MuseAccount(string folder)
{
    private readonly object _gate = new();
    private string FilePath(Guid login) => Path.Combine(folder, login == Guid.Empty ? "muse-session.dat" : $"muse-session-{login:N}.dat");

    public bool SignedIn(Guid login) => File.Exists(FilePath(login));

    public string? Read(Guid login)
    {
        lock (_gate) return ProtectedFile.ReadText(FilePath(login));
    }

    public void Renew(Guid login, string session)
    {
        lock (_gate) if (SignedIn(login)) ProtectedFile.WriteText(FilePath(login), session);
    }

    public void SignOut(Guid login)
    {
        lock (_gate) { try { File.Delete(FilePath(login)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    public sealed class SignInException(string message) : Exception(message);

    private static readonly string[] Chromium = ["chrome.exe", "msedge.exe", "brave.exe", "vivaldi.exe", "chromium.exe"];

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, EntryPoint = "AssocQueryStringW")]
    private static extern int AssocQueryString(int flags, int kind, string association, string? extra, StringBuilder? output, ref uint length);

    public static string? FindBrowser()
    {
        const int IsProtocol = 0x1000, Executable = 2;
        uint length = 1024; var output = new StringBuilder((int)length);
        if (AssocQueryString(IsProtocol, Executable, "https", null, output, ref length) == 0 && output.ToString() is { Length: > 0 } path
            && File.Exists(path) && Chromium.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)) return path;
        return new[] { "ProgramFiles(x86)", "ProgramFiles", "LOCALAPPDATA" }.Select(Environment.GetEnvironmentVariable).OfType<string>()
            .SelectMany(root => new[] { Path.Combine(root, "Microsoft", "Edge", "Application", "msedge.exe"), Path.Combine(root, "Google", "Chrome", "Application", "chrome.exe") })
            .FirstOrDefault(File.Exists);
    }

    public async Task SignInAsync(Guid login, Action reading, CancellationToken cancellation)
    {
        var browser = FindBrowser() ?? throw new SignInException(Loc.S("museaccount.browser_not_found"));
        var profiles = Path.Combine(folder, "muse-sign-in");
        if (Directory.Exists(profiles))
            foreach (var stale in Directory.GetDirectories(profiles))
                if (Directory.GetCreationTimeUtc(stale) < DateTime.UtcNow.AddHours(-1)) _ = Task.Run(() => Delete(stale));
        var profile = Path.Combine(profiles, Convert.ToHexString(RandomNumberGenerator.GetBytes(8)));
        Directory.CreateDirectory(profile);
        Process? window = null;
        try
        {
            window = Start(browser, profile, "--remote-debugging-port=0", "--new-window", MuseUsage.Origin + "/");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromMinutes(10));
            using var http = MuseUsage.CreateClient();
            var session = await WatchAsync(window, profile, http, deadline.Token);
            reading();
            session ??= await ReadClosedAsync(window, browser, profile, deadline.Token);
            session = await QuotaAsync(http, session, deadline.Token);
            cancellation.ThrowIfCancellationRequested();
            lock (_gate) ProtectedFile.WriteText(FilePath(login), session.Serialize());
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { throw new SignInException(Loc.S("museaccount.sign_in_timeout")); }
        finally
        {
            End(window);
            _ = Task.Run(() => Delete(profile));
        }
    }

    internal static async Task Delete(string profile)
    {
        for (int attempt = 0; attempt < 60; attempt++)
        {
            try { if (Directory.Exists(profile)) Directory.Delete(profile, true); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Delay(1000); }
        }
    }

    private static Uri? Endpoint(string profile)
    {
        const string prefix = "/devtools/browser/";
        try
        {
            var lines = File.ReadAllLines(Path.Combine(profile, "DevToolsActivePort"));
            if (lines.Length >= 2 && int.TryParse(lines[0], out var port) && port is > 0 and <= 65535
                && lines[1].StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(lines[1][prefix.Length..], "D", out _))
                return new Uri($"ws://127.0.0.1:{port}{lines[1]}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    private static async Task<ClientWebSocket?> ConnectAsync(string profile, TimeSpan timeout, CancellationToken deadline)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(deadline);
        wait.CancelAfter(timeout);
        try
        {
            while (true)
            {
                wait.Token.ThrowIfCancellationRequested();
                if (Endpoint(profile) is { } socket)
                {
                    var client = new ClientWebSocket();
                    client.Options.Proxy = null;
                    try
                    {
                        await client.ConnectAsync(socket, wait.Token);
                        return client;
                    }
                    catch (WebSocketException) { client.Dispose(); }
                    catch { client.Dispose(); throw; }
                }
                await Task.Delay(300, wait.Token);
            }
        }
        catch (OperationCanceledException) when (!deadline.IsCancellationRequested) { return null; }
    }

    private static async Task<JsonElement> CallAsync(ClientWebSocket client, int id, string method, CancellationToken cancellation)
    {
        var command = JsonSerializer.SerializeToUtf8Bytes(new { id, method });
        await client.SendAsync(command, WebSocketMessageType.Text, true, cancellation);
        var buffer = new byte[64 * 1024];
        while (true)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await client.ReceiveAsync(buffer, cancellation);
                if (result.MessageType == WebSocketMessageType.Close) throw new WebSocketException(WebSocketError.ConnectionClosedPrematurely);
                message.Write(buffer, 0, result.Count);
                if (message.Length > 8 * 1024 * 1024) throw new SignInException(Loc.S("museaccount.cannot_read_sign_in"));
            } while (!result.EndOfMessage);
            using var doc = JsonDocument.Parse(message.ToArray());
            if (doc.RootElement.Get("id").Number() != id) continue;
            return doc.RootElement.Get("result").Clone();
        }
    }

    private static Process Start(string browser, string profile, params string[] arguments)
    {
        var start = new ProcessStartInfo(browser) { UseShellExecute = false };
        foreach (var argument in new[] { "--user-data-dir=" + profile, "--no-first-run", "--no-default-browser-check", "--disable-background-mode" }.Concat(arguments))
            start.ArgumentList.Add(argument);
        return Process.Start(start) ?? throw new SignInException(Loc.S("museaccount.cannot_open_sign_in"));
    }

    private static void End(Process? process)
    {
        try { if (process is { HasExited: false }) process.Kill(true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        process?.Dispose();
    }

    private static async Task<MuseUsage.Session> SessionAsync(ClientWebSocket client, int id, string agent, CancellationToken deadline) =>
        new(MuseUsage.CookieHeader((await CallAsync(client, id, "Storage.getCookies", deadline)).Get("cookies").Items()
            .Select(c => (c.Get("name").Text(), c.Get("value").Text(), c.Get("domain").Text())).ToList(), MuseUsage.Host), agent);

    private static async Task<string> AgentAsync(ClientWebSocket client, CancellationToken deadline) =>
        (await CallAsync(client, 1, "Browser.getVersion", deadline)).Get("userAgent").Text().Replace("HeadlessChrome", "Chrome", StringComparison.Ordinal);

    private static async Task<MuseUsage.Session?> WatchAsync(Process window, string profile, HttpClient http, CancellationToken deadline)
    {
        var timeout = TimeSpan.FromSeconds(30);
        string tried = "";
        long retryAt = 0;
        while (true)
        {
            using var client = await ConnectAsync(profile, timeout, deadline);
            if (client is null) return null;
            try
            {
                var agent = await AgentAsync(client, deadline);
                for (int id = 2; ; id++)
                {
                    await Task.Delay(1000, deadline);
                    var session = await SessionAsync(client, id, agent, deadline);
                    if (session.Cookie.Length == 0 || session.Cookie == tried && Environment.TickCount64 < retryAt) continue;
                    tried = session.Cookie;
                    retryAt = Environment.TickCount64 + 10_000;
                    try { session = await MuseUsage.CheckAsync(http, session, deadline); }
                    catch (Exception ex) when (ex is MuseUsage.RejectedException or HttpRequestException || ex is OperationCanceledException && !deadline.IsCancellationRequested) { continue; }
                    try { await client.SendAsync("""{"id":0,"method":"Browser.close"}"""u8.ToArray(), WebSocketMessageType.Text, true, deadline); }
                    catch (WebSocketException) { }
                    return session;
                }
            }
            catch (WebSocketException) when (!deadline.IsCancellationRequested)
            { timeout = TimeSpan.FromSeconds(window.HasExited ? 1 : 4); }
        }
    }

    private static async Task<MuseUsage.Session> ReadClosedAsync(Process window, string browser, string profile, CancellationToken deadline)
    {
        await window.WaitForExitAsync(deadline);
        await Task.Delay(1000, deadline);
        try { File.Delete(Path.Combine(profile, "DevToolsActivePort")); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var reader = Start(browser, profile, "--headless=new", "--remote-debugging-port=0", "--restore-last-session", "about:blank");
        try
        {
            using var client = await ConnectAsync(profile, TimeSpan.FromSeconds(30), deadline)
                ?? throw new SignInException(Loc.S("museaccount.cannot_read_sign_in"));
            return await SessionAsync(client, 2, await AgentAsync(client, deadline), deadline);
        }
        finally { End(reader); }
    }

    private static async Task<MuseUsage.Session> QuotaAsync(HttpClient http, MuseUsage.Session session, CancellationToken deadline)
    {
        static SignInException NotSignedIn() => new(Loc.S("museaccount.closed_before_sign_in"));
        if (session.Cookie.Length == 0) throw NotSignedIn();
        try
        {
            session = await MuseUsage.FindActionAsync(http, session, deadline);
            return (await MuseUsage.ReadAsync(http, session, deadline)).Session;
        }
        catch (MuseUsage.RejectedException) { throw NotSignedIn(); }
        catch (Exception ex) when (ex is MuseUsage.StaleActionException or InvalidDataException or JsonException)
        { throw new SignInException(Loc.S("museaccount.quota_unreadable")); }
    }
}
