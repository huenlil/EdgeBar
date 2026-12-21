using System.Net;
using MailKit.Net.Proxy;

namespace EdgeBar.Core.Mail;

internal static class MailProxy
{
    public static IProxyClient? System(string host, int port) => For(HttpClient.DefaultProxy, host, port);

    internal static IProxyClient? For(IWebProxy system, string host, int port)
    {
        var target = new UriBuilder(Uri.UriSchemeHttps, host, port).Uri;
        if (system.IsBypassed(target) || system.GetProxy(target) is not { } proxy || proxy == target) return null;
        var credential = system.Credentials?.GetCredential(proxy, "Basic");
        return proxy.Scheme.ToLowerInvariant() switch
        {
            "http" => credential is null ? new HttpProxyClient(proxy.Host, proxy.Port) : new HttpProxyClient(proxy.Host, proxy.Port, credential),
            "https" => credential is null ? new HttpsProxyClient(proxy.Host, proxy.Port) : new HttpsProxyClient(proxy.Host, proxy.Port, credential),
            "socks4" => credential is null ? new Socks4Client(proxy.Host, proxy.Port) : new Socks4Client(proxy.Host, proxy.Port, credential),
            "socks4a" => credential is null ? new Socks4aClient(proxy.Host, proxy.Port) : new Socks4aClient(proxy.Host, proxy.Port, credential),
            "socks5" => credential is null ? new Socks5Client(proxy.Host, proxy.Port) : new Socks5Client(proxy.Host, proxy.Port, credential),
            _ => null
        };
    }
}
