using System.Xml;
using System.Xml.Linq;

namespace EdgeBar.Core.Notices;

public enum ToastActivationKind
{
    Fallback,
    Protocol,
    PackageLaunch
}

public readonly record struct ToastActivationPlan(ToastActivationKind Kind, string? Uri = null, string? Arguments = null)
{
    public static ToastActivationPlan Fallback => new(ToastActivationKind.Fallback);
}

public readonly record struct ToastLaunch(string Launch, string ActivationType);

public static class ToastActivation
{
    public const int MaxLaunch = 2048;
    private const int MaxToastXml = 1 << 20;

    public static ToastLaunch? ParseToast(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml) || xml.Length > MaxToastXml) return null;
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var root = XDocument.Load(reader).Root;
            if (root is null || !string.Equals(root.Name.LocalName, "toast", StringComparison.OrdinalIgnoreCase)) return null;
            return new((string?)root.Attribute("launch") ?? "", (string?)root.Attribute("activationType") ?? "");
        }
        catch (XmlException) { return null; }
    }

    public static string? ProtocolUri(string? text)
    {
        var uri = (text ?? "").Trim();
        if (uri.Length is 0 or > MaxLaunch || uri.Any(char.IsControl)) return null;
        int colon = uri.IndexOf(':');
        if (colon is < 2 or > 32 || colon == uri.Length - 1) return null;
        var scheme = uri[..colon];
        return char.IsAsciiLetter(scheme[0]) && scheme.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.') ? uri : null;
    }

    public static ToastLaunch? Kept(ToastLaunch? toast)
        => toast is { } t && t.Launch.Trim() is { Length: > 0 and <= MaxLaunch } launch && !launch.Any(char.IsControl) ? new ToastLaunch(launch, t.ActivationType.Trim()) : null;

    public static ToastActivationPlan Decide(bool enabled, ToastLaunch? toast, string appId, bool packaged)
    {
        if (!enabled || toast is not { } t) return ToastActivationPlan.Fallback;
        var launch = t.Launch.Trim();
        if (launch.Length is 0 or > MaxLaunch || launch.Any(char.IsControl)) return ToastActivationPlan.Fallback;
        var type = t.ActivationType.Trim();
        if (type.Equals("protocol", StringComparison.OrdinalIgnoreCase))
            return ProtocolUri(launch) is { } uri ? new(ToastActivationKind.Protocol, Uri: uri) : ToastActivationPlan.Fallback;
        if ((type.Length == 0 || type.Equals("foreground", StringComparison.OrdinalIgnoreCase)) && packaged && WindowsNoticeList.IsAppId(appId))
            return new(ToastActivationKind.PackageLaunch, Arguments: launch);
        return ToastActivationPlan.Fallback;
    }

    public static uint? NotificationId(string instanceKey, string appId)
    {
        var prefix = "windows:" + appId + ":";
        if (!instanceKey.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var parts = instanceKey[prefix.Length..].Split(':');
        return parts.Length == 2 && uint.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) && long.TryParse(parts[1], out _) ? id : null;
    }
}
