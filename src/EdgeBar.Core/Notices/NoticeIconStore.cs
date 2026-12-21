namespace EdgeBar.Core.Notices;

public static class NoticeIconStore
{
    public static readonly TimeSpan MarkEvery = TimeSpan.FromDays(1);

    public static bool NeedsMark(DateTime lastWriteUtc, DateTime nowUtc) => nowUtc - lastWriteUtc >= MarkEvery || lastWriteUtc - nowUtc > TimeSpan.FromMinutes(1);
}
