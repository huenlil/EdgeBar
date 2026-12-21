using EdgeBar.Core.Notices;

namespace EdgeBar.Core.Agents;

public enum AgentMoment { Start, Done, Approval, Question }

public enum AgentShow { None, Flash, Stay, Text }

public sealed class AgentMomentLook
{
    public static readonly int[] StaySteps = [30, 60, 120, 180, 300, 600, 1800];
    public const int DefaultStaySeconds = 60;

    public AgentShow Show { get; set; }
    public bool Own { get; set; }
    public NoticeStyle Look { get; set; } = new();
    public int StaySeconds { get; set; } = DefaultStaySeconds;

    public static NoticeStyle Fresh(AgentMoment moment, AgentShow show)
        => AgentStyle.Default().Of(moment) is { Own: true } made && made.Show == show ? made.Look.Copy() : new() { Liquid = show == AgentShow.Stay };

    public AgentMomentLook Copy() => new() { Show = Show, Own = Own, Look = (Look ?? new()).Copy(), StaySeconds = StaySeconds };

    internal void Normalize()
    {
        if (!Enum.IsDefined(Show)) Show = AgentShow.None;
        if (Show == AgentShow.Text) Own = false;
        Look ??= new();
        Look.Normalize(allowLiquid: true, allowLight: true, requireVisual: Show == AgentShow.Stay);
        StaySeconds = StaySteps.MinBy(step => Math.Abs(step - StaySeconds));
    }
}

public sealed class AgentStyle
{
    public const string DefaultId = "default";
    public const int MaxName = 40;

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public AgentMomentLook Start { get; set; } = DefaultStart();
    public AgentMomentLook Done { get; set; } = DefaultDone();
    public AgentMomentLook Approval { get; set; } = DefaultApproval();
    public AgentMomentLook Question { get; set; } = DefaultQuestion();

    private static AgentMomentLook DefaultStart() => new() { Show = AgentShow.Text };
    private static AgentMomentLook DefaultDone() => new() { Show = AgentShow.Flash, Own = true, Look = new() { Liquid = true, Color = "#6CC892", Sound = "finish" } };
    private static AgentMomentLook DefaultApproval() => new() { Show = AgentShow.Flash, Own = true, Look = new() { Liquid = true, Color = "#EDA067", Sound = "request" } };
    private static AgentMomentLook DefaultQuestion() => new() { Show = AgentShow.Flash, Own = true, Look = new() { Liquid = true, Color = "#6FA0F2", Sound = "query" } };

    public bool IsDefault => Id == DefaultId;

    public AgentMomentLook Of(AgentMoment moment) => moment switch
    {
        AgentMoment.Start => Start, AgentMoment.Done => Done, AgentMoment.Approval => Approval, _ => Question
    };

    public static AgentStyle Default() => new() { Id = DefaultId };

    public AgentStyle Copy() => new() { Id = Id, Name = Name, Start = Start.Copy(), Done = Done.Copy(), Approval = Approval.Copy(), Question = Question.Copy() };

    internal void Normalize()
    {
        Id = (Id ?? "").Trim();
        Name = (Name ?? "").Trim();
        if (Name.Length > MaxName) Name = Name[..MaxName];
        Start ??= DefaultStart(); Done ??= DefaultDone(); Approval ??= DefaultApproval(); Question ??= DefaultQuestion();
        Start.Normalize(); Done.Normalize(); Approval.Normalize(); Question.Normalize();
    }

    public static List<AgentStyle> Normalize(List<AgentStyle>? styles)
    {
        var kept = new List<AgentStyle>();
        foreach (var style in styles ?? [])
        {
            if (style is null) continue;
            style.Normalize();
            if (style.Id.Length == 0 || kept.Any(known => known.Id == style.Id)) continue;
            kept.Add(style);
        }
        var first = kept.FirstOrDefault(style => style.IsDefault);
        if (first is null) kept.Insert(0, Default());
        else if (kept[0] != first) { kept.Remove(first); kept.Insert(0, first); }
        return kept;
    }
}
