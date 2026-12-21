namespace EdgeBar.Core;

public enum ExpandedItem { Cpu, Gpu, Memory, Download, Frames, Storage, Power, Processes, Upload }

public sealed class ExpandedReading
{
    public ExpandedItem Item { get; set; }
    public bool Visible { get; set; } = true;
    public ExpandedReading Copy() => (ExpandedReading)MemberwiseClone();
}

public sealed record ExpandedCard(ExpandedItem Item, string? Letter = null, bool Wide = false)
{
    public bool CompactMemoryBar { get; init; }
}

public static class ExpandedCards
{
    public const double VerticalPadding = 4, RowGap = 4;
    public static double LineHeight(double body) => Math.Ceiling(body * FontMetrics.DefaultLineFactor);
    public static double MemoryHeight(double body) => LineHeight(body) + 19;

    public static bool IsCard(ExpandedItem item) => item is ExpandedItem.Memory or ExpandedItem.Download or ExpandedItem.Upload or ExpandedItem.Storage;
    public static bool IsInline(ExpandedItem item) => item is ExpandedItem.Power or ExpandedItem.Frames;

    public static ExpandedItem PageSection(ExpandedItem item, bool inlinePower, bool inlineFrames)
        => IsCard(item) || item == ExpandedItem.Power && inlinePower || item == ExpandedItem.Frames && inlineFrames
            ? ExpandedItem.Memory : item == ExpandedItem.Gpu ? ExpandedItem.Cpu : item;

    public static List<ExpandedReading> ArrangePageSections(IEnumerable<ExpandedReading> readings, IEnumerable<ExpandedItem> order,
        bool inlinePower, bool inlineFrames)
    {
        var groups = ExpandedMonitor.Normalize(readings).GroupBy(reading => PageSection(reading.Item, inlinePower, inlineFrames)).ToList();
        var bySection = groups.ToDictionary(group => group.Key);
        var requested = order.Where(bySection.ContainsKey).Distinct().ToArray();
        var moved = requested.ToHashSet();
        var next = new Queue<ExpandedItem>(requested);
        return [.. groups.SelectMany(group => moved.Contains(group.Key) ? bySection[next.Dequeue()] : group)];
    }

    public static List<ExpandedCard> Normalize(IEnumerable<ExpandedCard?>? cards)
    {
        var seen = new HashSet<(ExpandedItem, string?)>();
        var result = new List<ExpandedCard>();
        foreach (var card in (cards ?? []).OfType<ExpandedCard>())
        {
            if (!IsCard(card.Item) && !IsInline(card.Item)) continue;
            var letter = card.Item == ExpandedItem.Storage ? card.Letter?.Trim().ToUpperInvariant() : null;
            if (card.Item == ExpandedItem.Storage && letter is not [>= 'A' and <= 'Z', ':']) continue;
            if (seen.Add((card.Item, letter)))
                result.Add(card with { Letter = letter, Wide = !IsInline(card.Item) && card.Wide,
                    CompactMemoryBar = card.Item == ExpandedItem.Memory && card.CompactMemoryBar });
        }
        return result;
    }

    public static List<ExpandedCard> Resolve(IEnumerable<ExpandedCard?>? cards, IEnumerable<ExpandedItem> items, IEnumerable<string> letters)
    {
        var defaults = items.Where(IsCard).SelectMany(item => item == ExpandedItem.Storage
            ? letters.Order(StringComparer.OrdinalIgnoreCase).Select(letter => new ExpandedCard(item, letter))
            : [new ExpandedCard(item)]);
        return Normalize((cards ?? []).Concat(defaults));
    }

    public static bool TwoColumns(double width, double scale) => width >= 430 * scale;

    public static IReadOnlyList<(int Row, int Column, int Span)> Place(IReadOnlyList<ExpandedCard> cards, bool twoColumns)
    {
        var slots = new List<(int, int, int)>(cards.Count);
        static bool Half(ExpandedCard card) => !card.Wide && !IsInline(card.Item);
        for (int i = 0, row = 0; i < cards.Count; i++, row++)
        {
            if (twoColumns && Half(cards[i]) && i + 1 < cards.Count && Half(cards[i + 1]))
            {
                slots.Add((row, 0, 1));
                slots.Add((row, 1, 1));
                i++;
            }
            else slots.Add((row, 0, 2));
        }
        return slots;
    }

    internal static (double Total, double Tallest) MeasureRows(ExpandedCardContent content, bool twoColumns, double body)
    {
        double line = LineHeight(body), spacing = 2 * VerticalPadding + RowGap;
        double single = line + spacing + 1, memoryExtra = MemoryHeight(body) - line;
        var slots = Place(content.Cards, twoColumns);
        int rows = slots.Count == 0 ? 0 : slots[^1].Row + 1;
        int memoryRows = 0, lastMemoryRow = -1;
        for (int i = 0; i < slots.Count; i++)
        {
            int row = slots[i].Row;
            if (content.Cards[i].Item != ExpandedItem.Memory || row == lastMemoryRow) continue;
            memoryRows++;
            lastMemoryRow = row;
        }
        return ((rows + (content.AwaitingDrives ? 1 : 0)) * single + memoryRows * memoryExtra,
            single + (memoryRows > 0 ? memoryExtra : 0));
    }
}

[Flags]
public enum ExpandedDemand
{
    None = 0, Cpu = 1, Gpu = 2, Memory = 4, Network = 8, Frames = 16, Storage = 32, Power = 64, Processes = 128,
    Temperatures = 256
}

public static class ExpandedMonitor
{
    public static readonly IReadOnlyList<ExpandedItem> Order =
        [ExpandedItem.Cpu, ExpandedItem.Gpu, ExpandedItem.Memory, ExpandedItem.Download, ExpandedItem.Upload, ExpandedItem.Frames, ExpandedItem.Storage, ExpandedItem.Power, ExpandedItem.Processes];

    public static List<ExpandedReading> Defaults(bool processes = true, bool storage = true, bool power = true, bool frames = false)
        => [.. Order.Select(item => new ExpandedReading
        {
            Item = item,
            Visible = item switch { ExpandedItem.Processes => processes, ExpandedItem.Storage => storage, ExpandedItem.Power => power, ExpandedItem.Frames => frames, _ => true }
        })];

    public static readonly IReadOnlyList<IReadOnlyList<ExpandedItem>> Blocks =
    [
        [ExpandedItem.Cpu, ExpandedItem.Gpu], [ExpandedItem.Memory, ExpandedItem.Download, ExpandedItem.Upload],
        [ExpandedItem.Frames], [ExpandedItem.Storage], [ExpandedItem.Power], [ExpandedItem.Processes]
    ];
    public static IReadOnlyList<ExpandedItem> BlockOf(ExpandedItem item) => Blocks.First(block => block.Contains(item));
    public static List<IReadOnlyList<ExpandedItem>> BlocksIn(IEnumerable<ExpandedReading> readings) => [.. readings.Select(reading => BlockOf(reading.Item)).Distinct()];

    public static List<ExpandedReading> Normalize(IEnumerable<ExpandedReading?>? readings)
    {
        var list = (readings ?? []).OfType<ExpandedReading>().Where(reading => Enum.IsDefined(reading.Item)).DistinctBy(reading => reading.Item)
            .Select(reading => new ExpandedReading { Item = reading.Item, Visible = reading.Visible }).ToList();
        if (list.All(reading => reading.Item != ExpandedItem.Upload) && list.Find(reading => reading.Item == ExpandedItem.Download) is { } download)
            list.Add(new ExpandedReading { Item = ExpandedItem.Upload, Visible = download.Visible });
        list.AddRange(Defaults().Where(item => list.All(reading => reading.Item != item.Item)));
        var at = list.Select((reading, index) => (reading.Item, index)).ToDictionary(entry => entry.Item, entry => entry.index);
        var byItem = list.ToDictionary(reading => reading.Item);
        IEnumerable<ExpandedItem> Inside(IReadOnlyList<ExpandedItem> block)
        {
            if (block[0] != ExpandedItem.Memory) return block;
            ExpandedItem[] network = at[ExpandedItem.Download] < at[ExpandedItem.Upload] ? [ExpandedItem.Download, ExpandedItem.Upload] : [ExpandedItem.Upload, ExpandedItem.Download];
            return at[ExpandedItem.Memory] < at[network[0]] ? [ExpandedItem.Memory, .. network] : [.. network, ExpandedItem.Memory];
        }
        return [.. Blocks.OrderBy(block => block.Min(item => at[item])).SelectMany(block => Inside(block).Select(item => byItem[item]))];
    }

    public static List<ExpandedReading> InDefaultOrder(IEnumerable<ExpandedReading?>? readings)
    {
        var list = Normalize(readings);
        return [.. Order.Select(item => list.First(reading => reading.Item == item))];
    }

    public static bool IsDefaultOrder(IEnumerable<ExpandedReading?>? readings)
        => Normalize(readings).Select(reading => reading.Item).Where(item => item != ExpandedItem.Processes).SequenceEqual(Order.Where(item => item != ExpandedItem.Processes));

    public static List<ExpandedReading> Swap(IEnumerable<ExpandedReading?>? readings, ExpandedItem item)
    {
        var list = Normalize(readings);
        int start = list.FindIndex(reading => BlockOf(reading.Item)[0] == ExpandedItem.Memory);
        var part = list.GetRange(start, 3);
        var memory = part.First(reading => reading.Item == ExpandedItem.Memory);
        var network = part.Where(reading => reading.Item != ExpandedItem.Memory).ToList();
        List<ExpandedReading> next;
        if (item == ExpandedItem.Memory) next = part[0] == memory ? [.. network, memory] : [memory, .. network];
        else { network.Reverse(); next = part[0] == memory ? [memory, .. network] : [.. network, memory]; }
        list.RemoveRange(start, 3); list.InsertRange(start, next);
        return list;
    }

    public static List<ExpandedReading> Arrange(IEnumerable<ExpandedReading?>? readings, IEnumerable<ExpandedItem> blocks)
    {
        var list = Normalize(readings);
        var moved = blocks.Select(BlockOf).Distinct().ToList();
        var next = new Queue<IReadOnlyList<ExpandedItem>>(moved);
        return [.. BlocksIn(list).Select(block => moved.Contains(block) ? next.Dequeue() : block).SelectMany(block => list.Where(reading => BlockOf(reading.Item) == block))];
    }

    public static List<ExpandedItem> Shown(IEnumerable<ExpandedReading> readings) => [.. readings.Where(reading => reading.Visible).Select(reading => reading.Item).Distinct()];

    public static (bool Processes, bool Storage, bool Power, bool Frames) Switches(IEnumerable<ExpandedReading> readings)
    {
        var shown = Shown(readings);
        return (shown.Contains(ExpandedItem.Processes), shown.Contains(ExpandedItem.Storage), shown.Contains(ExpandedItem.Power), shown.Contains(ExpandedItem.Frames));
    }

    public static ExpandedDemand Demand(IEnumerable<ExpandedItem> shown, bool temperatures)
    {
        var demand = ExpandedDemand.None;
        foreach (var item in shown.Distinct())
            demand |= item switch
            {
                ExpandedItem.Cpu => ExpandedDemand.Cpu, ExpandedItem.Gpu => ExpandedDemand.Gpu, ExpandedItem.Memory => ExpandedDemand.Memory,
                ExpandedItem.Download or ExpandedItem.Upload => ExpandedDemand.Network, ExpandedItem.Frames => ExpandedDemand.Frames, ExpandedItem.Storage => ExpandedDemand.Storage,
                ExpandedItem.Power => ExpandedDemand.Power, ExpandedItem.Processes => ExpandedDemand.Processes, _ => ExpandedDemand.None
            };
        return temperatures && (demand & (ExpandedDemand.Cpu | ExpandedDemand.Gpu | ExpandedDemand.Storage)) != 0 ? demand | ExpandedDemand.Temperatures : demand;
    }
}
