using System.Text.Json.Serialization;

namespace EdgeBar.Core;

public enum MonitorMain { Cpu, Gpu }
public enum CompactMonitorMode { Full, Brief, Custom }
public enum DriveGauge { Space, Activity }
public enum CompactSmoothing { Off = 0, Ten = 10, Thirty = 30 }

[Flags]
public enum CompactMonitorItems
{
    None = 0, Columns = 1, Cpu = 2, Memory = 4, Gpu = 8, Download = 16, Upload = 32,
    All = Columns | Cpu | Memory | Gpu | Download | Upload,
    Temperature = 64, Storage = 128,
    Battery = 256,
    Power = 512, Charge = 1024,
    Frames = 2048,
    DownloadTotal = 4096, UploadTotal = 8192
}

public sealed class CompactReading
{
    public CompactMonitorItems Item { get; set; }
    public bool Visible { get; set; } = true;
    public bool ShowValue { get; set; } = true;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? Figures { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool FiguresInLine { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? Sources { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DriveGauge? Gauge { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool OnlyHighest { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Color { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string?>? ExtraColors { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? WarningColor { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? CriticalColor { get; set; }
    [JsonIgnore] public bool HasOwnColors => Color is not null || WarningColor is not null || CriticalColor is not null || ExtraColors?.Any(color => color is not null) == true;
    public void ResetColors() { Color = WarningColor = CriticalColor = null; ExtraColors = null; }
    public CompactReading Copy()
    {
        var copy = (CompactReading)MemberwiseClone();
        copy.ExtraColors = ExtraColors?.ToList();
        copy.Figures = Figures?.ToList();
        copy.Sources = Sources?.ToList();
        return copy;
    }
}

public static class CompactMonitor
{
    public static readonly IReadOnlyList<CompactMonitorItems> Order =
        [CompactMonitorItems.Columns, CompactMonitorItems.Cpu, CompactMonitorItems.Memory, CompactMonitorItems.Gpu, CompactMonitorItems.Storage, CompactMonitorItems.Download,
            CompactMonitorItems.DownloadTotal, CompactMonitorItems.Upload, CompactMonitorItems.UploadTotal, CompactMonitorItems.Power, CompactMonitorItems.Charge, CompactMonitorItems.Frames];
    public const CompactMonitorItems Every = CompactMonitorItems.All | CompactMonitorItems.Storage | CompactMonitorItems.Power | CompactMonitorItems.Charge | CompactMonitorItems.Frames
        | Traffic;
    public const CompactMonitorItems Traffic = CompactMonitorItems.DownloadTotal | CompactMonitorItems.UploadTotal;
    public static readonly IReadOnlyList<CompactMonitorItems> LeaveOrder =
        [CompactMonitorItems.Frames, CompactMonitorItems.Power, CompactMonitorItems.Storage, CompactMonitorItems.Charge, CompactMonitorItems.UploadTotal, CompactMonitorItems.DownloadTotal, CompactMonitorItems.Upload, CompactMonitorItems.Gpu, CompactMonitorItems.Download, CompactMonitorItems.Columns, CompactMonitorItems.Memory, CompactMonitorItems.Cpu];

    public const CompactMonitorItems Rings = CompactMonitorItems.Cpu | CompactMonitorItems.Memory | CompactMonitorItems.Gpu;
    public static bool HasValueChoice(CompactMonitorItems item) => item is CompactMonitorItems.Cpu or CompactMonitorItems.Memory or CompactMonitorItems.Gpu;
    public static int Channels(CompactMonitorItems item) => Roles.TryGetValue(item, out var roles) ? roles.Length : 1;
    public static readonly IReadOnlyDictionary<CompactMonitorItems, MonitorRole[]> Roles = new Dictionary<CompactMonitorItems, MonitorRole[]>
    {
        [CompactMonitorItems.Columns] = [MonitorRole.Cpu, MonitorRole.Efficiency], [CompactMonitorItems.Cpu] = [MonitorRole.Cpu],
        [CompactMonitorItems.Memory] = [MonitorRole.Memory], [CompactMonitorItems.Gpu] = [MonitorRole.Gpu],
        [CompactMonitorItems.Download] = [MonitorRole.Download], [CompactMonitorItems.Upload] = [MonitorRole.Upload],
        [CompactMonitorItems.DownloadTotal] = [MonitorRole.Download], [CompactMonitorItems.UploadTotal] = [MonitorRole.Upload],
        [CompactMonitorItems.Storage] = [MonitorRole.Storage],
        [CompactMonitorItems.Power] = [MonitorRole.Power], [CompactMonitorItems.Charge] = [MonitorRole.Battery],
        [CompactMonitorItems.Frames] = [MonitorRole.Frames]
    };
    public static MonitorRole Role(CompactMonitorItems item, int channel = 0) =>
        Roles.TryGetValue(item, out var roles) ? roles[Math.Clamp(channel, 0, roles.Length - 1)] : MonitorRole.Cpu;

    public static void MoveColors(AppSettings settings)
    {
        var readings = settings.CompactReadings;
        if (!readings.Any(reading => reading.HasOwnColors)) return;
        var moved = settings.MonitorPalette == MonitorPalette.Custom ? settings.MonitorCustomColors.Copy() : new MonitorCustomColors { Base = settings.MonitorPalette };
        CompactReading? Of(CompactMonitorItems item) => readings.FirstOrDefault(reading => reading.Item == item);
        void Take(MonitorRole role, string? color) { if (color is not null) moved.Set(role, color); }
        Take(MonitorRole.Cpu, Of(CompactMonitorItems.Cpu)?.Color ?? Of(CompactMonitorItems.Columns)?.Color);
        Take(MonitorRole.Efficiency, Of(CompactMonitorItems.Columns)?.ExtraColors?.FirstOrDefault());
        Take(MonitorRole.Memory, Of(CompactMonitorItems.Memory)?.Color);
        Take(MonitorRole.Gpu, Of(CompactMonitorItems.Gpu)?.Color);
        Take(MonitorRole.Download, Of(CompactMonitorItems.Download)?.Color);
        Take(MonitorRole.Upload, Of(CompactMonitorItems.Upload)?.Color);
        if (moved.Changed) { settings.MonitorCustomColors = moved; settings.MonitorPalette = MonitorPalette.Custom; }
        settings.CompactWarningColor ??= readings.Select(reading => reading.WarningColor).FirstOrDefault(color => color is not null);
        settings.CompactCriticalColor ??= readings.Select(reading => reading.CriticalColor).FirstOrDefault(color => color is not null);
        foreach (var reading in readings) reading.ResetColors();
    }

    public static CompactMonitorItems Items(CompactMonitorMode mode, CompactMonitorItems custom) => mode switch
    {
        CompactMonitorMode.Full => CompactMonitorItems.All,
        CompactMonitorMode.Brief => CompactMonitorItems.Cpu | CompactMonitorItems.Memory | CompactMonitorItems.Gpu,
        _ => (custom & CompactMonitorItems.All) is var chosen && chosen != CompactMonitorItems.None ? chosen : CompactMonitorItems.Cpu
    };

    public static List<CompactReading> Readings(CompactMonitorMode mode, CompactMonitorItems custom)
    {
        var shown = Items(mode, custom);
        return [.. Order.Select(item => new CompactReading { Item = item, Visible = (shown & item) != 0, ShowValue = mode != CompactMonitorMode.Brief })];
    }

    public static List<CompactReading> Normalize(IEnumerable<CompactReading?>? readings)
    {
        static string? Valid(string? color) => AppPresets.NormalizeColor(color) is { Length: > 0 } valid ? valid : null;
        static List<string?>? Extra(CompactReading reading)
        {
            var extra = Enumerable.Range(0, Channels(reading.Item) - 1).Select(index => Valid(reading.ExtraColors?.ElementAtOrDefault(index))).ToList();
            return extra.Any(color => color is not null) ? extra : null;
        }
        var list = (readings ?? []).OfType<CompactReading>().Where(reading => Order.Contains(reading.Item)).DistinctBy(reading => reading.Item)
            .Select(reading => new CompactReading { Item = reading.Item, Visible = reading.Visible, ShowValue = reading.ShowValue, Color = Valid(reading.Color),
                ExtraColors = Extra(reading), WarningColor = Valid(reading.WarningColor), CriticalColor = Valid(reading.CriticalColor),
                Figures = reading.Item == CompactMonitorItems.Frames ? CompactFrames.Normalize(reading.Figures) : CompactFigures.Normalize(reading.Item, reading.Figures), FiguresInLine = CompactFigures.Has(reading.Item) && reading.FiguresInLine, Sources = CompactSources.Normalize(reading.Item, reading.Sources),
                Gauge = reading.Gauge is DriveGauge.Space or DriveGauge.Activity ? reading.Gauge : null,
                OnlyHighest = reading.Item == CompactMonitorItems.Storage && reading.OnlyHighest }).ToList();
        foreach (var (rate, traffic) in new[] { (CompactMonitorItems.Download, CompactMonitorItems.DownloadTotal), (CompactMonitorItems.Upload, CompactMonitorItems.UploadTotal) })
            if (list.All(reading => reading.Item != traffic) && list.FindIndex(reading => reading.Item == rate) is var at and >= 0)
                list.Insert(at + 1, new CompactReading { Item = traffic, Visible = false });
        list.AddRange(Order.Where(item => list.All(reading => reading.Item != item)).Select(item => new CompactReading { Item = item, Visible = false }));
        foreach (var reading in list) reading.Gauge = reading.Item == CompactMonitorItems.Storage ? reading.Gauge ?? DriveGauge.Space : null;
        return list;
    }

    public static CompactMonitorItems Visible(IEnumerable<CompactReading> readings) =>
        readings.Where(reading => reading.Visible).Aggregate(CompactMonitorItems.None, (items, reading) => items | reading.Item) & Every;
    public static CompactMonitorItems Values(IEnumerable<CompactReading> readings) =>
        readings.Where(reading => reading.ShowValue).Aggregate(CompactMonitorItems.None, (items, reading) => items | reading.Item) & Rings;
    public static CompactMonitorItems Shown(IEnumerable<CompactReading> readings) => Visible(readings) is var shown && shown != CompactMonitorItems.None ? shown : CompactMonitorItems.Cpu;

    public static (CompactMonitorItems Host, CompactMonitorItems Absorbed) CombinedRates(
        IEnumerable<CompactMonitorItems> order, CompactMonitorItems shown, bool combine)
        => CombinedPair(order, shown, combine, CompactMonitorItems.Download, CompactMonitorItems.Upload);

    public static (CompactMonitorItems Host, CompactMonitorItems Absorbed) CombinedTotals(
        IEnumerable<CompactMonitorItems> order, CompactMonitorItems shown, bool combine)
        => CombinedPair(order, shown, combine, CompactMonitorItems.DownloadTotal, CompactMonitorItems.UploadTotal);

    private static (CompactMonitorItems Host, CompactMonitorItems Absorbed) CombinedPair(
        IEnumerable<CompactMonitorItems> order, CompactMonitorItems shown, bool combine,
        CompactMonitorItems first, CompactMonitorItems second)
    {
        var both = first | second;
        if (!combine || (shown & both) != both) return (CompactMonitorItems.None, CompactMonitorItems.None);
        foreach (var item in order)
        {
            if (item == first) return (first, second);
            if (item == second) return (second, first);
        }
        return (first, second);
    }

    public static CompactMonitorMode? Preset(IEnumerable<CompactReading> readings)
    {
        var all = readings.ToList();
        var (shown, values) = (Visible(all) & ~Traffic, Values(all));
        bool figures = all.All(reading => (!CompactFigures.Has(reading.Item) || CompactFigures.Of(reading).SequenceEqual(FullFigures(reading.Item)))
            && (reading.Item != CompactMonitorItems.Frames || CompactFrames.Shows(reading, CompactFrames.Icon))
            && (reading.Item != CompactMonitorItems.Storage || reading.ShowValue));
        return shown == (Every & ~Traffic) && values == Rings && figures ? CompactMonitorMode.Full
            : shown == Rings && values == CompactMonitorItems.None ? CompactMonitorMode.Brief : null;
    }
    private static string[] FullFigures(CompactMonitorItems item) => item == CompactMonitorItems.Storage
        ? [CompactFigures.Speed] : [CompactFigures.Usage, CompactFigures.Temperature];

    public static void Apply(IEnumerable<CompactReading> readings, CompactMonitorMode preset)
    {
        if (preset == CompactMonitorMode.Custom) return;
        bool full = preset == CompactMonitorMode.Full;
        foreach (var reading in readings)
        {
            if ((reading.Item & Traffic) != 0) continue;
            bool ring = HasValueChoice(reading.Item);
            reading.Visible = full || ring;
            if (ring) reading.ShowValue = full;
            if (!full) continue;
            if (reading.Item == CompactMonitorItems.Storage) reading.ShowValue = true;
            if (CompactFigures.Has(reading.Item)) reading.Figures = [.. FullFigures(reading.Item)];
            if (reading.Item == CompactMonitorItems.Frames) reading.Figures = null;
        }
    }

    public static Func<CompactMonitorItems, double> Widths(CompactMonitorItems values, double ring, Func<CompactMonitorItems, double> figure, double bareRing, double columns, double rate, double storage = 0, double power = 0, double charge = 0, double frames = 0, double traffic = 0) => item => item switch
    {
        CompactMonitorItems.Columns => columns,
        CompactMonitorItems.Cpu or CompactMonitorItems.Memory or CompactMonitorItems.Gpu => (values & item) != 0 ? ring + figure(item) : bareRing,
        CompactMonitorItems.Download or CompactMonitorItems.Upload => rate,
        CompactMonitorItems.Storage => storage,
        CompactMonitorItems.Power => power,
        CompactMonitorItems.Charge => charge,
        CompactMonitorItems.Frames => frames,
        CompactMonitorItems.DownloadTotal or CompactMonitorItems.UploadTotal => traffic,
        _ => 0
    };
    public static bool RingsOnly(CompactMonitorItems shown, CompactMonitorItems values) => shown != CompactMonitorItems.None && (shown & ~Rings) == 0 && (shown & values) == 0;

    public static (List<(CompactMonitorItems Item, double X, double Width, double Presence)> Items, double Total) Arrange(IEnumerable<CompactMonitorItems> order,
        CompactMonitorItems shown, Func<CompactMonitorItems, double> width, double gap, Func<CompactMonitorItems, double> presence)
    {
        var items = new List<(CompactMonitorItems, double, double, double)>();
        return (items, Arrange([.. order.Distinct()], shown, width, gap, presence, items));
    }

    public static double Arrange(IReadOnlyList<CompactMonitorItems> order, CompactMonitorItems shown, Func<CompactMonitorItems, double> width, double gap,
        Func<CompactMonitorItems, double> presence, List<(CompactMonitorItems Item, double X, double Width, double Presence)> items)
    {
        items.Clear();
        double x = 0, last = 0;
        for (int i = 0; i < order.Count; i++)
        {
            var item = order[i];
            if ((shown & item) == 0 || !Order.Contains(item)) continue;
            double p = Math.Clamp(presence(item), 0, 1), w = Math.Max(0, width(item));
            if (p <= 0) continue;
            items.Add((item, x, w, p));
            x += (w + gap) * p; last = p;
        }
        return Math.Max(0, x - gap * last);
    }

    public static (double Column, double Gap, double Width) CoreColumns(int cores, double scale)
    {
        cores = Math.Max(1, cores);
        double gap = Math.Max(.5, scale), column = Math.Max(1.5, 2 * scale), room = Math.Round(ColumnsRoom * scale);
        if (cores * column + (cores - 1) * gap <= room) return (column, gap, cores * column + (cores - 1) * gap);
        if ((room - (cores - 1) * gap) / cores is var shared and >= 1) return (shared, gap, room);
        gap = .5;
        if ((room - (cores - 1) * gap) / cores is var narrow and >= 1) return (narrow, gap, room);
        return (1, gap, cores + (cores - 1) * gap);
    }

    public const double ColumnsRoom = 56, ColumnsHeight = 14;

    public static bool CoreColumnsFit(int cores, double scale) => CoreColumns(cores, scale) is var (_, _, width) && width <= Math.Round(ColumnsRoom * scale) + 1e-9;

    public static bool UsesMatrix(CoreDisplay display, int cores, double scale) => display == CoreDisplay.Matrix || display == CoreDisplay.Auto && !CoreColumnsFit(cores, scale);

    public static double CoreWidth(CoreDisplay display, int cores, double scale, double dpi, int matrixColumns = 0)
        => UsesMatrix(display, cores, scale) ? CoreMatrix.Strip(cores, scale, dpi, matrixColumns).Width : CoreColumns(cores, scale).Width;

    public static double Width(CompactMonitorItems items, Func<CompactMonitorItems, double> width, double gap)
    {
        double total = 0; int count = 0;
        for (int i = 0; i < Order.Count; i++)
        {
            var item = Order[i];
            if ((items & item) == 0) continue;
            total += Math.Max(0, width(item)); count++;
        }
        return count == 0 ? 0 : total + (count - 1) * Math.Max(0, gap);
    }

    public static CompactMonitorItems Fit(CompactMonitorItems items, Func<CompactMonitorItems, double> width, double gap, double available)
    {
        if (!double.IsFinite(available) || available <= 0) return CompactMonitorItems.None;
        var shown = items & Every;
        foreach (var item in LeaveOrder)
        {
            if (Width(shown, width, gap) <= available + 1e-9) return shown;
            shown &= ~item;
        }
        return Width(shown, width, gap) <= available + 1e-9 ? shown : CompactMonitorItems.None;
    }

}

public sealed class StripColors(MonitorColors palette)
{
    public MonitorColors Palette { get; } = palette;

    public string Normal(CompactMonitorItems item, int channel = 0) => Palette[CompactMonitor.Role(item, channel)];
    public string At(CompactMonitorItems item, MemoryLevel level, int channel = 0) => Palette.Level(level, Normal(item, channel));
    public string Memory(MemoryLevel level) => At(CompactMonitorItems.Memory, level);

    public string Core(int group, int groups, MemoryLevel level = MemoryLevel.Normal) => Palette.Level(level, Palette.Core(group, groups));
}

public static class DevicePixels
{
    public static double Down(double value, double dpi) => double.IsFinite(value) && value > 0 && dpi > 0 ? Math.Floor(value * dpi + .001) / dpi : 0;
    public static double Up(double value, double dpi) => !double.IsFinite(value) || value <= 0 ? 0 : double.IsFinite(dpi) && dpi > 0 ? Math.Ceiling(value * dpi - .001) / dpi : value;
}
