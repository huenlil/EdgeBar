namespace EdgeBar.Core.Notices;

public static partial class WindowsNoticeApps
{
    public sealed record Reading(string AppId, string? DisplayName, string? RegisteredName, IReadOnlyList<string> Texts);

    public sealed record Identity(string AppKey, string AppName, string Title, string Body, NoticeCategory Category, bool Call = false);

    private static readonly string[] Browsers = ["Chrome", "ChromeBeta", "ChromeDev", "ChromeCanary", "Chromium", "MSEdge", "MSEdgeBeta", "MSEdgeDev", "MSEdgeCanary", "Brave", "Vivaldi", "Opera"];
    private static readonly string[] BrowserPackages = ["Microsoft.MicrosoftEdge"];

    private static readonly (string Host, string Name, string? English)[] Sites =
    [
        ("whatsapp.com", "WhatsApp", null), ("facebook.com", "Facebook", null), ("messenger.com", "Messenger", null), ("instagram.com", "Instagram", null),
        ("telegram.org", "Telegram", null), ("discord.com", "Discord", null), ("slack.com", "Slack", null), ("mail.google.com", "Gmail", null),
        ("calendar.google.com", "Google Calendar", null), ("chat.google.com", "Google Chat", null), ("gemini.google.com", "Gemini", null),
        ("outlook.live.com", "Outlook", null), ("outlook.office.com", "Outlook", null), ("outlook.office365.com", "Outlook", null),
        ("teams.microsoft.com", "Teams", null), ("teams.live.com", "Teams", null), ("youtube.com", "YouTube", null), ("x.com", "X", null), ("twitter.com", "X", null),
        ("github.com", "GitHub", null), ("gitlab.com", "GitLab", null), ("notion.so", "Notion", null), ("chatgpt.com", "ChatGPT", null), ("claude.ai", "Claude", null),
        ("outlook.cloud.microsoft", "Outlook", null), ("meet.google.com", "Google Meet", null), ("zoom.us", "Zoom", null), ("web.skype.com", "Skype", null),
        ("reddit.com", "Reddit", null), ("linear.app", "Linear", null), ("figma.com", "Figma", null)
    ];

    private static readonly string[] MailSites = ["mail.google.com", "outlook.live.com", "outlook.office.com", "outlook.office365.com", "outlook.cloud.microsoft",
        "mail.yahoo.com", "mail.proton.me"];
    private static readonly string[] CalendarSites = ["calendar.google.com"];

    private static readonly (string Id, string Name, string? English)[] KnownApps =
    [
        ("com.google.gemini.windows", "Gemini", null), ("Microsoft.VisualStudioCode", "Visual Studio Code", null), ("Anysphere.Cursor", "Cursor", null),
        ("md.obsidian", "Obsidian", null), ("party.mihomo.app", "Clash Party", null),
        ("io.github.clash-verge-rev.clash-verge-rev", "Clash Verge", null), ("com.nvidia.nvapp", "NVIDIA App", null), ("Adobe.CreativeCloud", "Adobe Creative Cloud", null),
        ("Microsoft.Office.OUTLOOK.EXE.15", "Outlook", null), ("Microsoft.Office.OUTLOOK.EXE.16", "Outlook", null), ("Microsoft.Office.lync.exe.15", "Skype for Business", null),
        ("Microsoft.Office.lync.exe.16", "Skype for Business", null)
    ];

    public static string? KnownName(string appId) => KnownApps.FirstOrDefault(app => string.Equals(app.Id, appId, StringComparison.OrdinalIgnoreCase)) is { Id: not null } known
        ? Loc.IsEnglish && known.English is { } english ? english : known.Name : null;

    private static readonly (string Prefix, NoticeCategory Category)[] Categories =
    [
        ("Claude_", NoticeCategory.Task), ("OpenAI.Codex_", NoticeCategory.Task), ("OpenAI.ChatGPT", NoticeCategory.Task),
        ("com.google.gemini.windows", NoticeCategory.Task), ("Anysphere.Cursor", NoticeCategory.Task),
        ("Windows.SystemToast.", NoticeCategory.Info), ("Windows.Defender.", NoticeCategory.Info), ("Windows.ActionCenter.", NoticeCategory.Info),
        ("windows.immersivecontrolpanel_", NoticeCategory.Info), ("Microsoft.WindowsStore_", NoticeCategory.Info), ("com.nvidia.", NoticeCategory.Info),
        ("Adobe.CreativeCloud", NoticeCategory.Info), ("party.mihomo.app", NoticeCategory.Info), ("Microsoft.ScreenSketch_", NoticeCategory.Info),
        ("Microsoft.SecHealthUI_", NoticeCategory.Info), ("io.github.clash-verge-rev.", NoticeCategory.Info), ("Microsoft.YourPhone_8wekyb3d8bbwe!YourPhoneSetup", NoticeCategory.Info),
        ("AppUp.IntelGraphicsExperience_", NoticeCategory.Info), ("Microsoft.XboxGamingOverlay_", NoticeCategory.Info)
    ];

    public const string TrayPrefix = "NotifyIconGeneratedAumid_";

    public static Identity Identify(Reading reading, int maxName = 256)
    {
        string appId = reading.AppId;
        var texts = reading.Texts.ToList();
        string appKey = NoticeKeys.Windows(appId);
        string name = Name(reading);
        if (WebAppSite(appId) is { } webSite)
        {
            name = SiteName(webSite);
            if (texts.Count >= 2 && string.Equals(texts[^1], webSite, StringComparison.OrdinalIgnoreCase)) texts.RemoveAt(texts.Count - 1);
        }
        else if (IsBrowser(appId) && texts.Count >= 3 && Host(texts[^1]) is { } site)
        {
            texts.RemoveAt(texts.Count - 1);
            appKey += "|" + site;
            name = SiteName(site) + " · " + name;
        }
        string title = texts.Count > 0 ? texts[0] : "";
        string body = string.Join("\n", texts.Skip(1));
        name = Clip(name, maxName);
        return new Identity(appKey, name, title, body, Category(appId), ReadsAsCall(appKey, name, title, body));
    }

    public static string Name(Reading reading)
    {
        string appId = reading.AppId;
        if (Usable(reading.DisplayName, appId) is { } display) return display;
        if (Usable(reading.RegisteredName, appId) is { } registered) return registered;
        if (appId.StartsWith(TrayPrefix, StringComparison.OrdinalIgnoreCase)) return Loc.S("windowsnoticeapps.tray_app");
        foreach (var (id, known, english) in KnownApps)
            if (string.Equals(appId, id, StringComparison.OrdinalIgnoreCase)) return english is null ? known : Loc.T(known, english);
        if (appId.StartsWith("com.squirrel.", StringComparison.OrdinalIgnoreCase) && appId.LastIndexOf('.') is int dot && dot < appId.Length - 1
            && appId[(dot + 1)..] is { } exe && exe.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            return exe.Any(char.IsAsciiLetterUpper) ? exe : char.ToUpperInvariant(exe[0]) + exe[1..];
        int slash = appId.LastIndexOf('\\');
        if (slash >= 0 && slash < appId.Length - 1 && appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return appId[(slash + 1)..^4];
        return appId.Length > 0 ? appId : Loc.S("windowsnoticeapps.unknown_app");
    }

    private static string? Usable(string? name, string appId)
    {
        name = name?.Trim();
        return string.IsNullOrEmpty(name) || string.Equals(name, appId, StringComparison.OrdinalIgnoreCase) ? null : name;
    }

    public static string? WebAppSite(string appId)
    {
        int bang = appId.IndexOf('!');
        if (bang < 0 || !IsBrowser(appId[..bang])) return null;
        string rest = appId[(bang + 1)..];
        int start = rest.IndexOf("https://", StringComparison.OrdinalIgnoreCase);
        if (start < 0) start = rest.IndexOf("http://", StringComparison.OrdinalIgnoreCase);
        if (start < 0 || start > 0 && rest[start - 1] != ' ') return null;
        return Uri.TryCreate(rest[start..], UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && Host(uri.IdnHost) is { } host ? host : null;
    }

    public static bool IsBrowser(string appId)
    {
        int bang = appId.IndexOf('!');
        string head = bang < 0 ? appId : appId[..bang];
        return Browsers.Contains(head, StringComparer.OrdinalIgnoreCase)
            || BrowserPackages.Any(package => head.StartsWith(package, StringComparison.OrdinalIgnoreCase));
    }

    public static string? Host(string text)
    {
        text = text.Trim();
        if (text.Length is < 3 or > 253 || !text.Contains('.') || text[0] is '.' or '-' || text[^1] is '.' or '-') return null;
        foreach (char c in text)
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '-')) return null;
        if (text.Contains("..", StringComparison.Ordinal) || text.Split('.')[^1].All(char.IsAsciiDigit)) return null;
        return text.ToLowerInvariant();
    }

    public static string SiteName(string host)
    {
        foreach (var (known, name, english) in Sites)
            if (host == known || host.EndsWith("." + known, StringComparison.Ordinal)) return english is null ? name : Loc.T(name, english);
        return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
    }

    public static string? SiteOf(string appKey, string appId)
    {
        int bar = appKey.LastIndexOf('|');
        if (bar > 0 && appKey.StartsWith("windows:", StringComparison.Ordinal) && Host(appKey[(bar + 1)..]) is { } site) return site;
        return WebAppSite(appId);
    }

    public static bool IsMailSite(string host) => Matches(host, MailSites);
    public static bool IsCalendarSite(string host) => Matches(host, CalendarSites);
    private static bool Matches(string host, string[] sites) => sites.Any(known => host == known || host.EndsWith("." + known, StringComparison.Ordinal));

    public static bool ReadsAsCall(string appKey, string appName, string title, string body)
    {
        if (NoticeGlyphs.App(appKey, appName) is not (NoticeGlyph.Chat or NoticeGlyph.Phone)) return false;
        int end = body.IndexOf('\n');
        string first = (end < 0 ? body : body[..end]).Trim();
        return CallWords().IsMatch(title.Trim()) || first.Length <= 120 && CallWords().IsMatch(first);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?:邀请你(?:进行)?(?:语音|视频)通话|(?:语音|视频)通话邀请|发起了?(?:语音|视频)通话|正在呼叫你|向你发起(?:语音|视频)?通话|^(?:语音|视频)?来电(?:$|[:：])|^incoming (?:voice |video |audio )?call\b|\bis calling you\b)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex CallWords();

    public static NoticeCategory Category(string appId)
    {
        foreach (var (prefix, category) in Categories)
            if (appId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return category;
        return NoticeCategory.Message;
    }

    private static string Clip(string text, int limit) => EdgeBar.Protocol.NoticeProtocol.Clip(text, limit)!;
}

public static partial class NoticeReplacements
{
    public sealed record Gone(string InstanceKey, string AppKey, string Title);

    public static string? ToastKey(string? tag, string? group)
        => string.IsNullOrEmpty(tag) ? null : "toast:" + (group ?? "") + "\u001f" + tag;

    public static readonly TimeSpan ProgressWindow = TimeSpan.FromSeconds(15);

    public static bool OnlyNumbersDiffer(string title, string before, string after)
        => before != after && Numbers().Replace(before, "#") == Numbers().Replace(after, "#") && VerificationCode.Find(title, after) is null;

    [System.Text.RegularExpressions.GeneratedRegex(@"\d+(?:[.,:]\d+)*")]
    private static partial System.Text.RegularExpressions.Regex Numbers();

    public static (List<NoticeInput> Added, List<string> Removed) Pair(IReadOnlyList<NoticeInput> added, IReadOnlyList<Gone> removed)
    {
        var left = removed.ToList();
        var result = new List<NoticeInput>(added.Count);
        var addedAt = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < added.Count; i++)
            if (added[i].InstanceKey is { Length: > 0 } key) addedAt.TryAdd(key, i);
        for (int i = 0; i < added.Count; i++)
        {
            var input = added[i];
            int match = input.Title.Length == 0 ? -1 : left.FindIndex(gone => gone.AppKey == input.AppKey && gone.Title == input.Title
                && (!addedAt.TryGetValue(gone.InstanceKey, out int position) || position < i));
            if (match < 0) { result.Add(input); continue; }
            result.Add(input with { Replaces = left[match].InstanceKey });
            left.RemoveAt(match);
        }
        return (result, left.Select(gone => gone.InstanceKey).ToList());
    }
}
