using EdgeBar.Core.Notices;
using EdgeBar.Protocol;

namespace EdgeBar.Core.Agents;

public static class AgentAsks
{
    public static bool OnlyTold(AppSettings settings, NoticeMessage ask)
        => ask is { Wait: true, Holds: true } && AgentKeys.Ask(ask.ReplaceId) is var (harness, _) && AgentHarnesses.Find(harness) is not null
            && !(ask.Questions is { Count: > 0 } ? settings.AgentQuestionsHeld : settings.AgentApprovalsHeld).Contains(harness);

    public static (NoticeInput Input, AgentWait? Wait) FromPipe(NoticeMessage message, AppSettings settings, Func<string?, string?> icon)
        => Intake(message, ask => NoticeIntake.FromPipe(ask), settings, icon);

    public static (NoticeInput Input, AgentWait? Wait) FromAgent(NoticeMessage message, string distro, bool agentIsServer, AppSettings settings, Func<string?, string?> icon)
        => Intake(message, ask => NoticeIntake.FromAgent(ask, distro, agentIsServer), settings, icon);

    private static (NoticeInput Input, AgentWait? Wait) Intake(NoticeMessage message, Func<NoticeMessage, NoticeInput> read, AppSettings settings, Func<string?, string?> icon)
    {
        var input = read(message);
        var wait = AgentShows.Wait(settings, message, settings.NoticeRule(input.AppKey));
        if (wait?.Kind == AgentWaitKind.Tell) { Tell(message); input = read(message); }
        if (input.IconRef is null && icon(input.ReplaceKey) is { } agentIcon) input = input with { IconRef = agentIcon };
        return (input, wait);
    }

    public static void Tell(NoticeMessage ask)
    {
        ask.Wait = null; ask.Holds = null; ask.TimeoutMs = null; ask.Actions = null; ask.Questions = null;
        ask.Level = "persistent";
        if (string.IsNullOrWhiteSpace(ask.Body)) ask.Body = Loc.S("agentasks.answer_it_in", ask.AppName);
    }
}
