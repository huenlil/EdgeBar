using System.IO;
#if ENABLE_MAIL
using EdgeBar.Core.Mail;
#endif
using EdgeBar.Core.Notices;

namespace EdgeBar;

internal static class AppBrandIcons
{
    public static string? Fallback(string appKey)
        => appKey.StartsWith("windows:", StringComparison.Ordinal) && appKey != NoticeKeys.UnknownWindowsApp ? "aumid:" + appKey["windows:".Length..] : null;

    public static byte[]? Read(string name)
    {
#if ENABLE_MAIL
        string? resource = MailProviders.Listed.Any(provider => "brand:" + name == MailProviders.IconRef(provider)) ? "EdgeBar.Mail." + name["mail-".Length..] + ".png"
            : AgentIcons.IsBrand(name) ? "EdgeBar.Agents." + name["agent-".Length..] + ".png" : null;
#else
        string? resource = AgentIcons.IsBrand(name) ? "EdgeBar.Agents." + name["agent-".Length..] + ".png" : null;
#endif
        if (resource is null) return null;
        using var stream = typeof(AppBrandIcons).Assembly.GetManifestResourceStream(resource);
        if (stream is null) return null;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
