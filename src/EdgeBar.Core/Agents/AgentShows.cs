using EdgeBar.Core.Notices;
using EdgeBar.Protocol;

namespace EdgeBar.Core.Agents;

public sealed record NoticeShow(NoticeLevel Level, NoticeStyle Style, TimeSpan Stay)
{
    public TimeSpan OnIsland => Level switch
    {
        NoticeLevel.Silent => TimeSpan.Zero, NoticeLevel.Persistent => Stay, _ => TimeSpan.FromSeconds(Style.Seconds)
    };
}

public enum AgentWaitKind { Tell, Answer }

public readonly record struct AgentWait(AgentWaitKind Kind, TimeSpan For);

public static class AgentShows
{
    public static AgentMoment? Moment(string? replaceKey, bool questions, NoticeCategory category)
    {
        if (AgentKeys.Started(replaceKey) is not null) return AgentMoment.Start;
        if (AgentKeys.Done(replaceKey) is not null) return AgentMoment.Done;
        if (AgentKeys.Ask(replaceKey) is not null) return questions || category == NoticeCategory.Info ? AgentMoment.Question : AgentMoment.Approval;
        return null;
    }

    public static AgentMoment? Moment(Notice notice) => Moment(notice.ReplaceKey, notice.Questions.Count > 0, notice.Category);
    public static AgentMoment? Moment(NoticeMessage message) => Moment(message.ReplaceId, message.Questions is { Count: > 0 }, NoticeKeys.Category(message.Category));

    public static AgentMomentLook? LookOf(Notice notice, AppSettings settings)
        => AgentKeys.Harness(notice.ReplaceKey) is { } harness && Moment(notice) is { } moment ? settings.AgentStyleFor(harness).Of(moment) : null;

    public static NoticeShow Of(Notice notice, NoticeAppRule? rule, AppSettings settings, DateTimeOffset now, AgentMomentLook? look)
    {
        if (look is null) return General(notice, rule, settings, now);
        var level = NoticeLevels.Resolve(notice, rule, now);
        level = level == NoticeLevel.Silent || look.Show == AgentShow.None ? NoticeLevel.Silent
            : look.Show == AgentShow.Text ? NoticeLevel.Plain
            : look.Show == AgentShow.Stay && notice.SourcePresent ? NoticeLevel.Persistent : NoticeLevel.Glow;
        return new(level, Style(look, level, rule, settings, notice.Call), Stay(look, settings));
    }

    private static NoticeLevel LevelOf(AgentShow show) => show switch
    {
        AgentShow.Text => NoticeLevel.Plain, AgentShow.Stay => NoticeLevel.Persistent, _ => NoticeLevel.Glow
    };

    public static NoticeShow General(Notice notice, NoticeAppRule? rule, AppSettings settings, DateTimeOffset now)
    {
        var level = NoticeLevels.Resolve(notice, rule, now);
        var most = TimeSpan.FromSeconds(settings.NoticeStaySeconds);
        return new(level, NoticeLevelStyles.Of(level, rule, settings.NoticeStyles, notice.Call), notice.Timeout is { } asked && asked < most ? asked : most);
    }

    private static NoticeStyle Style(AgentMomentLook look, NoticeLevel level, NoticeAppRule? rule, AppSettings settings, bool call)
    {
        if (!look.Own || level == NoticeLevel.Plain) return NoticeLevelStyles.Of(level, rule, settings.NoticeStyles, call);
        return (look.Look ?? new()).Copy();
    }

    private static TimeSpan Stay(AgentMomentLook look, AppSettings settings) => TimeSpan.FromSeconds(look.Own ? look.StaySeconds : settings.NoticeStaySeconds);

    public static bool Shows(AgentMomentLook look, NoticeAppRule? rule) => look.Show != AgentShow.None && rule?.Level != NoticeLevel.Silent;

    public static AgentWait? Wait(AppSettings settings, NoticeMessage ask, NoticeAppRule? rule)
    {
        if (ask.Wait != true || AgentKeys.Ask(ask.ReplaceId) is not var (harness, _) || Moment(ask) is not { } moment) return null;
        if (AgentAsks.OnlyTold(settings, ask) || ask.Holds == true && !Shows(settings.AgentStyleFor(harness).Of(moment), rule))
            return new(AgentWaitKind.Tell, TimeSpan.Zero);
        return new(AgentWaitKind.Answer, TimeSpan.FromMilliseconds(NoticeProtocol.MaxTimeoutMs));
    }
}
