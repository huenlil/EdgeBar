using EdgeBar.Core;

internal static class SettingsFilterTests
{
    public static void Run(Action<string, bool> check)
    {
        var catalog = SettingsFilter.DefaultCatalog;

        check("SettingsFilter: default catalog has non-empty titles across core pages",
            catalog.Count >= 40
            && catalog.All(i => !string.IsNullOrWhiteSpace(i.TitleZh) && !string.IsNullOrWhiteSpace(i.TitleEn) && !string.IsNullOrWhiteSpace(i.PageZh))
            && new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 15, 16, 19, 20, 21, 23, 24 }.All(p => catalog.Any(i => i.PageId == p)));

        check("SettingsFilter: empty, whitespace, and unmatched queries return no hits",
            SettingsFilter.Match(catalog, "").Count == 0
            && SettingsFilter.Match(catalog, "   ").Count == 0
            && SettingsFilter.Match(catalog, null).Count == 0
            && SettingsFilter.Match(catalog, "zzznonexistenttoken999").Count == 0);

        var tempTrad = SettingsFilter.Match(catalog, "溫度");
        var tempSimp = SettingsFilter.Match(catalog, "温度");
        var tempEn = SettingsFilter.Match(catalog, "temperature");
        check("SettingsFilter: matches Traditional, Simplified, and English temperature queries",
            tempTrad.Any(h => h.Item.PageId == 9) && tempTrad.Any(h => h.Item.PageId == 10)
            && tempSimp.Any(h => h.Item.PageId == 9) && tempSimp.Any(h => h.Item.PageId == 10)
            && tempEn.Any(h => h.Item.PageId == 9) && tempEn.Any(h => h.Item.PageId == 10));

        check("SettingsFilter: supports multi-token AND matching across scripts and keywords",
            SettingsFilter.Match(catalog, "cwa 天氣").Any(h => h.Item.PageId == 24)
            && SettingsFilter.Match(catalog, "無痕 移除").Any(h => h.Item.PageId == 7)
            && SettingsFilter.Match(catalog, "liquid 玻璃").Any(h => h.Item.PageId == 8)
            && SettingsFilter.Match(catalog, "edgebar-cli path").Any(h => h.Item.PageId == 20)
            && SettingsFilter.Match(catalog, "dock 扇形").Any(h => h.Item.PageId is 2 or 11)
            && SettingsFilter.Match(catalog, "行事曆").Any(h => h.Item.PageId == 23)
            && SettingsFilter.Match(catalog, "行事历").Any(h => h.Item.PageId == 23)
            && SettingsFilter.Match(catalog, "workweek").Any(h => h.Item.PageId == 23));

        var custom = new SettingsSearchItem[]
        {
            new(1, "基础设置", "Basics", "收起", "Collapsed", "天气", "Weather", "misc"),
            new(2, "基础设置", "Basics", "展开", "Expanded", "其他", "Other", "天气 extra"),
        };
        var ranked = SettingsFilter.Match(custom, "天氣");
        check("SettingsFilter: ranks title matches above keyword-only matches",
            ranked.Count == 2 && ranked[0].Item.PageId == 1 && ranked[0].Score > ranked[1].Score);

        var allowed = new HashSet<int> { 0, 1, 2, 7, 24 };
        var filtered = SettingsFilter.Match(catalog, "剪貼簿", allowed);
        var mailFiltered = SettingsFilter.Match(catalog, "imap", allowed);
        check("SettingsFilter: allowedPages excludes disabled clipboard and mail pages",
            filtered.All(h => allowed.Contains(h.Item.PageId))
            && !filtered.Any(h => h.Item.PageId is 13 or 14 or 17)
            && mailFiltered.Count == 0);

        check("SettingsFilter: MatchesText performs cross-script case-insensitive matching",
            SettingsFilter.MatchesText("系統清理與無痕移除", SettingsFilter.Tokens("无痕"))
            && SettingsFilter.MatchesText("Right-click opens settings", SettingsFilter.Tokens("right-click"))
            && !SettingsFilter.MatchesText("Hello", SettingsFilter.Tokens("world"))
            && !SettingsFilter.MatchesText("Hello", []));
    }
}
