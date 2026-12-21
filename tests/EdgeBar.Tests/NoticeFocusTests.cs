using EdgeBar.Core.Notices;

// Which existing window opening a notice's application brings forward (NoticeAppWindows), with a fake window system.
internal static class NoticeFocusTests
{
    private const int Self = 100;

    private sealed class Fake : IAppWindowSystem
    {
        public readonly List<nint> Order = [];
        public readonly Dictionary<nint, AppWindowInfo> Windows = [];
        public readonly Dictionary<int, string> Paths = [];
        public readonly List<(nint Handle, bool Restore)> Raised = [];
        public bool Accept = true;
        public Action<nint>? OnSecondLook;
        private readonly HashSet<nint> _seen = [];

        public Fake Add(nint handle, int pid, string? path, Func<AppWindowInfo, AppWindowInfo>? change = null)
        {
            var info = new AppWindowInfo(pid, true, false, false, false, false, true, false, false);
            Order.Add(handle); Windows[handle] = change?.Invoke(info) ?? info;
            if (path is not null) Paths[pid] = path;
            return this;
        }

        public IReadOnlyList<nint> TopLevelWindows() => Order.ToList();
        public AppWindowInfo? Inspect(nint handle)
        {
            if (!_seen.Add(handle)) OnSecondLook?.Invoke(handle);
            return Windows.TryGetValue(handle, out var info) ? info : null;
        }
        public string? ImagePath(int pid) => Paths.GetValueOrDefault(pid);
        public bool Foreground(nint handle, bool restore) { Raised.Add((handle, restore)); return Accept; }
    }

    private static readonly AppProcessHint VsCode = NoticeAppWindows.Hint("Microsoft.VisualStudioCode", null);
    private const string VsCodePath = @"C:\Program Files\Microsoft VS Code\Code.exe";

    public static void Run(Action<string, bool> check)
    {
        Hints(check);
        Selection(check);
        Stale(check);
    }

    private static void Hints(Action<string, bool> check)
    {
        check("Focus hints: matches known/desktop/Office/packaged apps and enforces install-folder boundary",
            VsCode.Matches(VsCodePath) && !VsCode.Matches(@"C:\x\Code2.exe")
            && NoticeAppWindows.Hint(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\Discord\Discord.exe", null).Matches(@"C:\Apps\DISCORD.EXE")
            && NoticeAppWindows.Hint("Microsoft.Office.OUTLOOK.EXE.16", null).Matches(@"C:\O\OUTLOOK.EXE")
            && NoticeAppWindows.Hint("Fam_8we!App", @"C:\Program Files\WindowsApps\Fam_1.0_x64__8we").Matches(@"C:\Program Files\WindowsApps\Fam_1.0_x64__8we\App.exe")
            && !NoticeAppWindows.Hint("Fam_8we!App", @"C:\Program Files\WindowsApps\Fam_1.0_x64__8we").Matches(@"C:\Program Files\WindowsApps\Fam_1.0_x64__8we2\App.exe")
            && !NoticeAppWindows.Hint("Fam_8we!App", null).Matches(@"C:\x\App.exe"));

        check("Focus hints: unknown/empty ids yield empty hint and unreadable process paths never match",
            NoticeAppWindows.Hint("NotifyIconGeneratedAumid_123", null).IsEmpty && NoticeAppWindows.Hint("Some.Dotted.Id", null).IsEmpty
            && NoticeAppWindows.Hint("", null).IsEmpty && !VsCode.Matches(null) && !VsCode.Matches(""));
    }

    private static void Selection(Action<string, bool> check)
    {
        var none = new Fake().Add(1, 5, @"C:\Windows\notepad.exe");
        var empty = new Fake().Add(1, 5, VsCodePath);
        var several = new Fake().Add(1, 7, @"C:\x\other.exe").Add(2, 6, VsCodePath).Add(3, 8, @"D:\more\Code.exe");
        var minimised = new Fake().Add(3, 6, VsCodePath, i => i with { Minimized = true });
        var refused = new Fake { Accept = false }.Add(2, 6, VsCodePath).Add(3, 8, VsCodePath);
        check("Focus selection: picks topmost match, restores minimized, stops on refusal, and no-ops when unmatched",
            !NoticeAppWindows.TryFocus(VsCode, none, Self) && !NoticeAppWindows.TryFocus(new AppProcessHint([], null), empty, Self)
            && NoticeAppWindows.TryFocus(VsCode, several, Self) && several.Raised is [(2, false)]
            && NoticeAppWindows.TryFocus(VsCode, minimised, Self) && minimised.Raised is [(3, true)]
            && !NoticeAppWindows.TryFocus(VsCode, refused, Self) && refused.Raised.Count == 1);

        var skipped = new Fake()
            .Add(1, 6, VsCodePath, i => i with { Visible = false })
            .Add(2, 6, VsCodePath, i => i with { Cloaked = true })
            .Add(3, 6, VsCodePath, i => i with { ToolWindow = true })
            .Add(4, 6, VsCodePath, i => i with { HasOwner = true })
            .Add(5, 6, VsCodePath, i => i with { HasTitle = false })
            .Add(6, 6, VsCodePath, i => i with { IsShell = true })
            .Add(7, Self, VsCodePath);
        var listed = new Fake().Add(1, 6, VsCodePath, i => i with { ToolWindow = true, AppWindowStyle = true });
        var behind = new Fake().Add(1, 6, VsCodePath, i => i with { Cloaked = true }).Add(2, 6, VsCodePath);
        check("Focus selection: skips unusable/own windows while accepting taskbar tool windows and falling through to usable ones",
            !NoticeAppWindows.TryFocus(VsCode, skipped, Self) && skipped.Raised.Count == 0
            && NoticeAppWindows.TryFocus(VsCode, listed, Self) && listed.Raised is [(1, false)]
            && NoticeAppWindows.TryFocus(VsCode, behind, Self) && behind.Raised is [(2, false)]);
    }

    private static void Stale(Action<string, bool> check)
    {
        var closed = new Fake().Add(1, 6, VsCodePath);
        closed.OnSecondLook = h => closed.Windows.Remove(h);
        var reused = new Fake().Add(1, 6, VsCodePath);
        reused.OnSecondLook = h => reused.Windows[h] = reused.Windows[h] with { Pid = 9 };
        var pid = new Fake().Add(1, 6, VsCodePath);
        pid.OnSecondLook = _ => pid.Paths[6] = @"C:\Windows\notepad.exe";
        var hidden = new Fake().Add(1, 6, VsCodePath);
        hidden.OnSecondLook = h => hidden.Windows[h] = hidden.Windows[h] with { Visible = false };
        check("Focus TOCTOU: refuses to raise windows that closed, changed PID/image, or hid before activation",
            !NoticeAppWindows.TryFocus(VsCode, closed, Self) && closed.Raised.Count == 0
            && !NoticeAppWindows.TryFocus(VsCode, reused, Self) && reused.Raised.Count == 0
            && !NoticeAppWindows.TryFocus(VsCode, pid, Self) && pid.Raised.Count == 0
            && !NoticeAppWindows.TryFocus(VsCode, hidden, Self) && hidden.Raised.Count == 0);
    }
}
