using System.Globalization;

namespace EdgeBar.Core.Notices;

public static class NoticeText
{
    public static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        if (span.TotalSeconds < 10) return span.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + Loc.S("common.s");
        if (span.TotalMinutes < 1) return ((int)span.TotalSeconds).ToString(CultureInfo.InvariantCulture) + Loc.S("common.s");
        if (span.TotalHours < 1) return Loc.S("noticetext.min_s", (int)span.TotalMinutes, span.Seconds);
        return Loc.S("noticetext.h_min", (int)span.TotalHours, span.Minutes);
    }

    public static string Relative(DateTimeOffset time, DateTimeOffset now)
    {
        var age = now - time;
        if (age < TimeSpan.FromMinutes(1)) return Loc.S("noticetext.just_now");
        if (age < TimeSpan.FromHours(1)) return Loc.S("noticetext.min_ago", (int)age.TotalMinutes);
        var local = time.ToLocalTime();
        if (local.Date == now.ToLocalTime().Date) return local.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (local.Date == now.ToLocalTime().Date.AddDays(-1)) return Loc.S("noticetext.yesterday") + local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return local.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    public static string Count(int count) => Loc.T($"{count} 条新通知", Loc.Count(count, "new notice", "new notices"));

    public static (string Title, string Summary) Presented(Notice notice, CodeMask codes = CodeMask.Off)
    {
        string title = notice.Title, body = notice.Body;
        if (codes != CodeMask.Off && NoticeCodes.Words(notice, true) is { HasCode: true } words)
        {
            title = codes == CodeMask.Spoken ? words.SpokenTitle : words.Title;
            body = codes == CodeMask.Spoken ? words.SpokenBody : words.Body;
        }
        return (title.Length > 0 ? title : notice.AppName, Summary(body));
    }

    public static string Summary(string body)
    {
        var line = body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        return string.Join(' ', line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public static bool RightToLeft(string text)
    {
        foreach (char c in text)
        {
            if (c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFF') { if (char.IsLetter(c)) return true; continue; }
            if (char.IsLetter(c)) return false;
        }
        return false;
    }

    public static string Clean(string text, bool singleLine = false) => EdgeBar.Protocol.NoticeProtocol.Clean(text, singleLine);

    public static string CategoryName(NoticeCategory category) => category switch
    {
        NoticeCategory.Task => Loc.S("noticeglyphs.task"), NoticeCategory.Success => Loc.S("common.done"), NoticeCategory.Warning => Loc.S("common.warning"),
        NoticeCategory.Error => Loc.S("noticetext.failed"), NoticeCategory.Info => Loc.S("noticetext.info"), _ => Loc.S("noticeglyphs.message")
    };

    public static string OriginName(NoticeOrigin origin, string? distro) => origin switch
    {
        NoticeOrigin.Windows => "Windows", NoticeOrigin.Wsl => "WSL" + (distro is { Length: > 0 } ? " · " + distro : ""),
        NoticeOrigin.Cli => "edgebar-notify" + (distro is { Length: > 0 } ? " · " + distro : ""), _ => "EdgeBar"
    };
}
