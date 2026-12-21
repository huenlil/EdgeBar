namespace EdgeBar.Core;

public static class DisplayLayout
{
    public sealed record Plan(string Main, IReadOnlyList<string> Others)
    {
        public IReadOnlyDictionary<string, Guid?> Profiles { get; init; } = new Dictionary<string, Guid?>();
        public bool Hidden { get; init; }
        public Guid? ProfileOf(string monitor) => Profiles.GetValueOrDefault(monitor);
    }

    public static Plan Arrange(DisplayPlacement placement, IReadOnlyCollection<string> chosen, IReadOnlyList<(string Id, bool Primary)> monitors)
        => Arrange(placement, chosen.Select(id => new ChosenDisplay(id, "")).ToList(), null, monitors);

    public static Plan Arrange(DisplayPlacement placement, IReadOnlyList<ChosenDisplay> chosen, ProfileRule? rule, IReadOnlyList<(string Id, bool Primary)> monitors)
    {
        if (monitors.Count == 0) return new Plan("", []);
        string primary = monitors.FirstOrDefault(m => m.Primary).Id ?? monitors[0].Id;
        var shown = new Dictionary<string, Guid?>();
        if (placement == DisplayPlacement.Chosen)
            foreach (var choice in chosen)
                if (monitors.Any(m => m.Id == choice.Id)) shown.TryAdd(choice.Id, choice.Profile);
        if (shown.Count == 0) shown[primary] = null;
        foreach (var display in rule?.Displays ?? [])
        {
            if (!monitors.Any(m => m.Id == display.Id)) continue;
            if (display.Hidden) shown.Remove(display.Id); else shown[display.Id] = display.Profile;
        }
        if (shown.Count == 0) return new Plan(primary, []) { Hidden = true };
        var order = monitors.Select(m => m.Id).Where(shown.ContainsKey).ToList();
        string main = order.Contains(primary) ? primary : order[0];
        return new Plan(main, order.Where(id => id != main).ToList()) { Profiles = shown };
    }
}
