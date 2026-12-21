namespace EdgeBar.Core;

// Keeps a ranked list from reshuffling on every sample. Ported from ftop's SteadyRanking by Nongfsq
// (https://github.com/Nongfsq/ftop, MIT License; see ThirdPartyNotices.txt).
public sealed class SteadyRanking(double relative, double margin, double fall)
{
    private Dictionary<string, double> _levels = [];
    private List<string> _order = [];

    public double Relative { get; } = relative;
    public double Margin { get; } = margin;
    public double Fall { get; } = fall;

    public static SteadyRanking Cpu() => new(.12, 1, 4);
    public static SteadyRanking Memory() => new(.04, 24 * 1_048_576, 4);
    public static SteadyRanking Gpu() => new(.12, 1, 4);

    public IReadOnlyList<string> Step(IReadOnlyList<(string Id, double Value)> entries, double elapsed, bool hold = false)
    {
        double keep = Fall > 0 ? Math.Exp(-Math.Max(0, elapsed) / Fall) : 0;
        var next = new Dictionary<string, double>();
        foreach (var (id, value) in entries)
        {
            if (next.ContainsKey(id)) continue;
            next[id] = _levels.TryGetValue(id, out var level) ? Math.Max(value, value + (level - value) * keep) : value;
        }
        _levels = next;

        var result = _order.Where(next.ContainsKey).ToList();
        var seen = result.ToHashSet();
        bool known = seen.Count > 0;
        var arrivals = entries.Select((entry, index) => (entry, index)).Where(item => seen.Add(item.entry.Id))
            .OrderByDescending(item => item.entry.Value).ThenBy(item => item.index).Select(item => item.entry.Id);
        result.AddRange(arrivals);
        if (!hold || !known)
        {
            double lowest = double.PositiveInfinity;
            for (int index = 0; index < result.Count; index++)
            {
                double level = next[result[index]];
                if (level > lowest)
                {
                    int target = 0;
                    while (!(level > next[result[target]] * (1 + Relative) + Margin)) target++;
                    var id = result[index]; result.RemoveAt(index); result.Insert(target, id);
                }
                double threshold = level * (1 + Relative) + Margin;
                if (threshold < lowest) lowest = threshold;
            }
        }
        _order = result;
        return result;
    }

    public IReadOnlyList<ProcessSample> Arrange(IReadOnlyList<ProcessSample> samples, Func<ProcessSample, double> value, double elapsed, bool hold)
    {
        var byId = new Dictionary<string, ProcessSample>(StringComparer.OrdinalIgnoreCase);
        foreach (var sample in samples) byId.TryAdd(sample.Id, sample);
        return Step(samples.Select(sample => (sample.Id, value(sample))).ToList(), elapsed, hold).Select(id => byId[id]).ToList();
    }
}
