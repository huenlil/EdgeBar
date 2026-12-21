namespace EdgeBar.Core.Notices;

public readonly record struct NoticeListFilter(bool UnreadOnly, NoticeFamily Family = NoticeFamily.All, string Query = "", bool CodesHidden = false)
{
    public IReadOnlyList<string> Terms => NoticeSearch.Terms(Query);
}

public static class NoticePageFocus
{
    public const int PageRows = 30;

    public static bool Listed(Notice notice, NoticeListFilter filter, IReadOnlySet<string> fresh, IReadOnlyList<string>? terms = null)
    {
        terms ??= filter.Terms;
        return (!filter.UnreadOnly || fresh.Contains(notice.Id)) && NoticeFamilies.In(notice, filter.Family)
            && (terms.Count == 0 || NoticeSearch.Matches(notice, terms, filter.CodesHidden));
    }

    public static (string? Picked, NoticeListFilter Filter) Settle(IReadOnlyList<Notice> notices, string? picked, string? openedFor,
        NoticeListFilter filter, IReadOnlySet<string> fresh, Func<Notice, int> row)
    {
        if (picked is null || notices.FirstOrDefault(n => n.Id == picked) is not { } notice) return (null, filter);
        if (openedFor == picked)
            return (picked, filter with
            {
                UnreadOnly = filter.UnreadOnly && fresh.Contains(picked),
                Family = NoticeFamilies.In(notice, filter.Family) ? filter.Family : NoticeFamily.All,
                Query = NoticeSearch.Matches(notice, filter.Terms, filter.CodesHidden) ? filter.Query : ""
            });
        return Listed(notice, filter, fresh) && row(notice) is >= 0 and < PageRows ? (picked, filter) : (null, filter);
    }

    public static double Offset(double rowTop, double rowHeight, double viewport, double foot)
        => rowTop + rowHeight <= viewport - foot ? 0 : Math.Max(0, rowTop);
}
