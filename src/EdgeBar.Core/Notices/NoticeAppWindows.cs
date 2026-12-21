using System.Text.RegularExpressions;

namespace EdgeBar.Core.Notices;

public sealed record AppWindowInfo(
    int Pid, bool Visible, bool Cloaked, bool ToolWindow, bool AppWindowStyle, bool HasOwner, bool HasTitle, bool Minimized, bool IsShell);

public interface IAppWindowSystem
{
    IReadOnlyList<nint> TopLevelWindows();
    AppWindowInfo? Inspect(nint handle);
    string? ImagePath(int pid);
    bool Foreground(nint handle, bool restore);
}

public sealed record AppProcessHint(IReadOnlyList<string> ProcessNames, string? InstallDirectory)
{
    public bool IsEmpty => ProcessNames.Count == 0 && string.IsNullOrEmpty(InstallDirectory);

    public bool Matches(string? imagePath)
    {
        if (string.IsNullOrEmpty(imagePath)) return false;
        if (!string.IsNullOrEmpty(InstallDirectory))
        {
            string dir = InstallDirectory.TrimEnd('\\', '/') + "\\";
            if (imagePath.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) return true;
        }
        string name = imagePath[(imagePath.LastIndexOfAny(['\\', '/']) + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return ProcessNames.Any(known => string.Equals(known, name, StringComparison.OrdinalIgnoreCase));
    }
}

public static partial class NoticeAppWindows
{
    private static readonly (string Id, string[] Names)[] Known =
    [
        ("Microsoft.VisualStudioCode", ["Code"]), ("Anysphere.Cursor", ["Cursor"]), ("md.obsidian", ["Obsidian"])
    ];

    [GeneratedRegex(@"^Microsoft\.Office\.(?<name>[A-Za-z0-9]+)\.EXE\.\d+$", RegexOptions.IgnoreCase)]
    private static partial Regex OfficeId();

    public static AppProcessHint Hint(string appId, string? packageDirectory)
    {
        var names = new List<string>();
        string? dir = string.IsNullOrWhiteSpace(packageDirectory) ? null : packageDirectory;
        if (dir is null && appId.Length > 0 && !appId.Contains('!') && !appId.StartsWith(WindowsNoticeApps.TrayPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var known = Known.FirstOrDefault(entry => string.Equals(entry.Id, appId, StringComparison.OrdinalIgnoreCase));
            if (known.Names is not null) names.AddRange(known.Names);
            else if (OfficeId().Match(appId) is { Success: true } office) names.Add(office.Groups["name"].Value);
            else if (appId.Contains('\\') || appId.Contains('/') || appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                string file = appId[(appId.LastIndexOfAny(['\\', '/']) + 1)..];
                if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) file = file[..^4];
                if (file.Length > 0) names.Add(file);
            }
            else if (!appId.Contains('.')) names.Add(appId);
        }
        return new AppProcessHint(names, dir);
    }

    private static bool Usable(AppWindowInfo? info, int selfPid)
        => info is { Visible: true, Cloaked: false, HasOwner: false, HasTitle: true, IsShell: false } && info.Pid != selfPid
           && (!info.ToolWindow || info.AppWindowStyle);

    public static bool TryFocus(AppProcessHint hint, IAppWindowSystem system, int selfPid)
    {
        if (hint.IsEmpty) return false;
        var paths = new Dictionary<int, bool>();
        foreach (var handle in system.TopLevelWindows())
        {
            var info = system.Inspect(handle);
            if (!Usable(info, selfPid)) continue;
            if (!paths.TryGetValue(info!.Pid, out bool runs)) paths[info.Pid] = runs = hint.Matches(system.ImagePath(info.Pid));
            if (!runs) continue;
            var again = system.Inspect(handle);
            if (!Usable(again, selfPid) || again!.Pid != info.Pid || !hint.Matches(system.ImagePath(info.Pid))) continue;
            return system.Foreground(handle, again.Minimized);
        }
        return false;
    }
}
