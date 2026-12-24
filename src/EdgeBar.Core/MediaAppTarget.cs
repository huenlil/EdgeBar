namespace EdgeBar.Core;

public sealed record MediaAppOwner(int? ProcessId, string ProcessName, string AppId)
{
    public string? PackageFamily => AppId.IndexOf('!') is > 0 and var bang ? AppId[..bang] : null;
}

public sealed record MediaAppWindow(nint Handle, int ProcessId, string ProcessName, string? PackageFamily, string AppId,
    bool Visible, bool Minimized, bool Tool, bool Owned, bool Cloaked, string Title);

public sealed record MediaAppProcess(int ProcessId, string ProcessName, string? PackageFamily, string AppId);

public static class MediaAppTarget
{
    public static string ProcessName(string appId)
    {
        bool path = appId.Contains('\\') || appId.Contains('/');
        bool isExe = appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && (path || !appId.Contains('!'));
        if (!isExe && path) return "";
        string name = isExe ? Path.GetFileNameWithoutExtension(appId) : appId;
        string lower = name.ToLowerInvariant();
        if (lower.Contains("msedge")) return "msedge";
        if (lower.Contains("chrome")) return "chrome";
        if (lower.Contains("applemusic")) return "AMPLibraryAgent";
        if (isExe) return name;
        if (appId.Contains('!')) return "";
        return appId.Contains('.') ? "" : appId;
    }

    public static bool Plays(MediaAppOwner owner, MediaAppProcess process)
    {
        if (owner.ProcessId is { } pid && process.ProcessId == pid) return true;
        if (owner.AppId.Length > 0 && string.Equals(process.AppId, owner.AppId, StringComparison.OrdinalIgnoreCase)) return true;
        if (owner.PackageFamily is { } family && string.Equals(process.PackageFamily, family, StringComparison.OrdinalIgnoreCase)) return true;
        return owner.ProcessName.Length > 0 && string.Equals(process.ProcessName, owner.ProcessName, StringComparison.OrdinalIgnoreCase);
    }

    public static string DisplayName(string appId, Func<string, string?> registered)
    {
        string lower = appId.ToLowerInvariant();
        if (lower.Contains("msedge")) return "Microsoft Edge";
        if (lower.Contains("chrome")) return "Google Chrome";
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("itunes") || lower.Contains("applemusic")) return "Apple Music";
        if (lower.Contains("qiyi")) return Loc.S("mediaapptarget.iqiyi");
        string id = appId.Split('!')[0];
        if (lower.EndsWith(".exe", StringComparison.Ordinal)) return Path.GetFileNameWithoutExtension(id);
        return registered(appId) is { Length: > 0 } name ? name : id;
    }

    public static bool Ignores(IEnumerable<IgnoredMediaApp> ignored, string appId, string processName) => ignored.Any(app =>
        appId.Length > 0 && string.Equals(app.AppId, appId, StringComparison.OrdinalIgnoreCase)
        || processName.Length > 0 && ProcessName(app.AppId) is { Length: > 0 } named && string.Equals(named, processName, StringComparison.OrdinalIgnoreCase));

    public static bool Belongs(MediaAppOwner owner, MediaAppWindow window)
    {
        if (owner.ProcessId is { } pid) return window.ProcessId == pid;
        if (owner.AppId.Length > 0 && string.Equals(window.AppId, owner.AppId, StringComparison.OrdinalIgnoreCase)) return true;
        if (owner.PackageFamily is { } family) return string.Equals(window.PackageFamily, family, StringComparison.OrdinalIgnoreCase);
        return owner.ProcessName.Length > 0 && string.Equals(window.ProcessName, owner.ProcessName, StringComparison.OrdinalIgnoreCase);
    }

    public static MediaAppWindow? Choose(MediaAppOwner owner, IEnumerable<MediaAppWindow> zOrder) =>
        zOrder.Where(w => w.Visible && !w.Tool && !w.Owned && w.Title.Length > 0 && Belongs(owner, w))
            .OrderBy(w => w.Cloaked).FirstOrDefault();
}
