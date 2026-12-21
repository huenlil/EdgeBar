namespace EdgeBar.Core.Agents;

public enum AgentLabel
{
    Approval, Question,
    Waiting,
    Elapsed,
    Working,
    Done
}

public sealed record AgentStackGroup(AgentSession Session, int Count);

public sealed record AgentStack(IReadOnlyList<AgentStackGroup> Shown, AgentSession Front, AgentLabel Label, int Count);

public static class AgentStacks
{
    public const int MaxShown = 5;

    public static AgentStack? Of(IReadOnlyList<AgentSession> active)
    {
        if (active.Count == 0) return null;
        var groups = Group(active);
        var front = groups[0].Session;
        var shown = groups.Take(MaxShown).Reverse().ToList();
        int waiting = active.Count(Waits), working = active.Count(s => s.State == AgentState.Working);
        var (label, count) = waiting > 1 ? (AgentLabel.Waiting, waiting)
            : waiting == 1 ? (front.State == AgentState.Question ? AgentLabel.Question : AgentLabel.Approval, 1)
            : working > 1 ? (AgentLabel.Working, working)
            : working == 1 ? (AgentLabel.Elapsed, 1)
            : (AgentLabel.Done, active.Count);
        return new(shown, front, label, count);
    }

    public static List<AgentStackGroup> Group(IReadOnlyList<AgentSession> active)
        => [.. Order(active).GroupBy(s => s.Harness, StringComparer.Ordinal).Select(tool => new AgentStackGroup(tool.First(), tool.Count()))];

    public static List<AgentSession> Order(IReadOnlyList<AgentSession> active)
    {
        var urgent = active.OrderBy(s => AgentSessions.Rank(s.State)).ThenBy(s => Waits(s) ? s.UpdatedAt.UtcTicks : -s.UpdatedAt.UtcTicks).ThenBy(s => s.Key, StringComparer.Ordinal);
        return [.. urgent.GroupBy(s => s.Harness, StringComparer.Ordinal).SelectMany(tool => tool)];
    }

    public static bool Waits(AgentSession session) => session.State is AgentState.Approval or AgentState.Question;

    public static string Elapsed(TimeSpan time)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
    }

    public static string ElapsedPattern(TimeSpan time) => new([.. Elapsed(time).Select(c => char.IsDigit(c) ? '0' : c)]);
}
