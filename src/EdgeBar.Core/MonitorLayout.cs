using System.Text.Json.Serialization;

namespace EdgeBar.Core;

// The system monitor page's color schemes: ftop's three palettes by Nongfsq (https://github.com/Nongfsq/ftop, MIT License;
public enum MonitorPalette { Sea, Graphite, Warm, Theme, Custom }

public enum MonitorRole { Cpu, Efficiency, Memory, Gpu, Download, Upload, Storage, Power, Battery, Frames }

public sealed record MonitorColors(string Performance, string Efficiency, string Memory, string Gpu, string Download, string Upload, string Warning, string Critical)
{
    public static MonitorColors For(MonitorPalette palette, bool dark = true)
    {
        var (performance, efficiency, gpu) = (palette, dark) switch
        {
            (MonitorPalette.Graphite, true) => ("#F3F4F6", "#9AA1AD", "#C9B98F"),
            (MonitorPalette.Graphite, false) => ("#1F2937", "#6B7280", "#8A6D2F"),
            (MonitorPalette.Warm, true) => ("#FF8468", "#FFC857", "#FF8FC4"),
            (MonitorPalette.Warm, false) => ("#DC4A2B", "#B9770A", "#B83280"),
            (_, true) => ("#5B9BFF", "#45D1BD", "#B294FF"),
            _ => ("#1F5FE0", "#0B8F7E", "#7A4FD6")
        };
        var (warning, critical) = dark ? ("#F0B54A", "#FF6B5E") : ("#B26A00", "#D23F31");
        return new(performance, efficiency, efficiency, gpu, performance, efficiency, warning, critical);
    }

    public static MonitorColors FromTheme(string accent, IReadOnlyList<string> others, string warning, string critical)
    {
        const double Apart = 64;
        string Pick(params string[] taken) => others.FirstOrDefault(color => taken.All(other => ColorMath.Distance(color, other) >= Apart))
            ?? others.Where(color => !taken.Contains(color, StringComparer.OrdinalIgnoreCase)).DefaultIfEmpty(taken[^1]).First();
        string efficiency = Pick(accent), gpu = Pick(accent, efficiency);
        return new(accent, efficiency, efficiency, gpu, accent, efficiency, warning, critical);
    }

    public string? Drives { get; init; }
    public string? Power { get; init; }
    public string? Battery { get; init; }
    public string? FrameRate { get; init; }
    public string Storage => Drives ?? Memory;

    public string this[MonitorRole role] => role switch
    {
        MonitorRole.Efficiency => Efficiency, MonitorRole.Memory => Memory, MonitorRole.Gpu => Gpu, MonitorRole.Download => Download,
        MonitorRole.Upload => Upload, MonitorRole.Storage => Storage, MonitorRole.Power => Power ?? Performance, MonitorRole.Battery => Battery ?? Performance,
        MonitorRole.Frames => FrameRate ?? Gpu, _ => Performance
    };
    public MonitorColors With(MonitorRole role, string color) => role switch
    {
        MonitorRole.Efficiency => this with { Efficiency = color }, MonitorRole.Memory => this with { Memory = color }, MonitorRole.Gpu => this with { Gpu = color },
        MonitorRole.Download => this with { Download = color }, MonitorRole.Upload => this with { Upload = color }, MonitorRole.Storage => this with { Drives = color },
        MonitorRole.Power => this with { Power = color }, MonitorRole.Battery => this with { Battery = color }, MonitorRole.Frames => this with { FrameRate = color },
        _ => this with { Performance = color }
    };
    public MonitorColors Map(Func<string, string> drawn) =>
        new(drawn(Performance), drawn(Efficiency), drawn(Memory), drawn(Gpu), drawn(Download), drawn(Upload), drawn(Warning), drawn(Critical))
        {
            Drives = Drives is null ? null : drawn(Drives), Power = Power is null ? null : drawn(Power), Battery = Battery is null ? null : drawn(Battery),
            FrameRate = FrameRate is null ? null : drawn(FrameRate)
        };

    public string Core(int group, int groups) => ColorMath.Mix(Performance, Efficiency, groups > 1 ? Math.Clamp(group, 0, groups - 1) / (double)(groups - 1) : 0);
    public string Level(MemoryLevel level, string normal) => level switch { MemoryLevel.Critical => Critical, MemoryLevel.Elevated => Warning, _ => normal };

    public static string Name(MonitorPalette palette) => palette switch
    {
        MonitorPalette.Graphite => Loc.S("monitorlayout.graphite"), MonitorPalette.Warm => Loc.S("monitorlayout.warm"), MonitorPalette.Theme => Loc.S("monitorlayout.theme"),
        MonitorPalette.Custom => Loc.S("common.custom"), _ => Loc.S("monitorlayout.sea")
    };
}

public sealed class MonitorCustomColors
{
    public MonitorPalette Base { get; set; } = MonitorPalette.Theme;
    public string? Cpu { get; set; }
    public string? Efficiency { get; set; }
    public string? Memory { get; set; }
    public string? Gpu { get; set; }
    public string? Download { get; set; }
    public string? Upload { get; set; }
    public string? Storage { get; set; }
    public string? Power { get; set; }
    public string? Battery { get; set; }
    public string? Frames { get; set; }

    public string? Get(MonitorRole role) => role switch
    {
        MonitorRole.Efficiency => Efficiency, MonitorRole.Memory => Memory, MonitorRole.Gpu => Gpu, MonitorRole.Download => Download,
        MonitorRole.Upload => Upload, MonitorRole.Storage => Storage, MonitorRole.Power => Power, MonitorRole.Battery => Battery,
        MonitorRole.Frames => Frames, _ => Cpu
    };
    public void Set(MonitorRole role, string? color)
    {
        switch (role)
        {
            case MonitorRole.Efficiency: Efficiency = color; break;
            case MonitorRole.Memory: Memory = color; break;
            case MonitorRole.Gpu: Gpu = color; break;
            case MonitorRole.Download: Download = color; break;
            case MonitorRole.Upload: Upload = color; break;
            case MonitorRole.Storage: Storage = color; break;
            case MonitorRole.Power: Power = color; break;
            case MonitorRole.Battery: Battery = color; break;
            case MonitorRole.Frames: Frames = color; break;
            default: Cpu = color; break;
        }
    }
    [JsonIgnore] public bool Changed => Enum.GetValues<MonitorRole>().Any(role => Get(role) is not null);
    public MonitorColors Over(MonitorColors colors, Func<string, string>? drawn = null) =>
        Enum.GetValues<MonitorRole>().Aggregate(colors, (result, role) => Get(role) is { } own ? result.With(role, drawn is null ? own : drawn(own)) : result);
    [JsonIgnore] public string Key => string.Join(",", Enum.GetValues<MonitorRole>().Select(Get).Prepend(Base.ToString()));
    public MonitorCustomColors Copy() => (MonitorCustomColors)MemberwiseClone();
    public void Normalize()
    {
        if (!Enum.IsDefined(Base) || Base == MonitorPalette.Custom) Base = MonitorPalette.Theme;
        foreach (var role in Enum.GetValues<MonitorRole>())
            Set(role, AppPresets.NormalizeColor(Get(role)) is { Length: > 0 } valid ? valid : null);
    }
}

public enum ListPlacement { None, Side, Below }
// How memory and network are shown: both on one line, one line each, or memory as a block with its bar and commit line under the
public enum MetricsMode { Line, Lines, Blocks }

public sealed record MonitorLayout(double Figure, double Body, double Caption, MetricsMode Metrics, ListPlacement List, double RowHeight)
{
    public bool CompactMetrics => Metrics == MetricsMode.Line;
    public bool Processes => List != ListPlacement.None;
    public const int MaximumRows = 14, MaximumColumns = 2;
    public const int MinimumRows = 2;
    public const double ListHead = 26;
    public const double StackedReadings = 170;
    public const double ListShare = .42, ListMinimum = 220, ListMaximum = 560, TwoColumns = 470;

    public int StorageLines { get; init; }
    public int StorageColumns { get; init; }
    public const double MinimumGraph = 40, StorageTwoColumns = 450;
    public const int MaximumStorageLines = 3, MaximumStorageColumns = 2;
    public double StorageRow => StorageRowFor(Body);
    private static double StorageRowFor(double body) => Math.Ceiling(body * 1.5);
    public static int StorageRoom(double readings, MetricsMode metrics, double figure, double body)
    {
        var (head, margins, rest, storageMargin) = Fixed(metrics, figure, body);
        return Math.Clamp((int)Math.Floor((readings - head - margins - rest - storageMargin - MinimumGraph) / StorageRowFor(body)), 0, MaximumStorageLines);
    }

    private static double LinesFrom(double figure, double body)
    {
        var (head, margins, rest, storageMargin) = Fixed(MetricsMode.Lines, figure, body);
        return Math.Max(150, head + margins + rest + storageMargin + MinimumGraph + StorageRowFor(body));
    }

    public int PowerLines { get; init; }
    public bool FrameLine { get; init; }
    public static int PowerRoom(double readings, MetricsMode metrics, double figure, double body, int storageLines)
    {
        var (head, margins, rest, storageMargin) = Fixed(metrics, figure, body);
        double row = StorageRowFor(body);
        double drives = storageLines > 0 ? storageMargin + storageLines * row : 0;
        return Math.Clamp((int)Math.Floor((readings - head - margins - rest - drives - storageMargin - MinimumGraph) / row), 0, 2);
    }

    private static (double Head, double Margins, double Metrics, double StorageMargin) Fixed(MetricsMode metrics, double figure, double body)
    {
        double line = Math.Ceiling(body * 1.7);
        return (Math.Ceiling(figure * 1.4), metrics == MetricsMode.Line ? 10 : 16, metrics switch
        {
            MetricsMode.Line => line,
            MetricsMode.Lines => 2 * line + 6,
            // Memory's block (the figure, the bar and the commit line), then network on one line (NetworkBlock).
            _ => Math.Ceiling(body * 1.7 + 19) + Math.Ceiling(body * 1.7) + 10
        }, metrics switch { MetricsMode.Line => 2, MetricsMode.Lines => 4, _ => 8 });
    }

    public IReadOnlyList<(double Top, double Height)> Parts(double readings, double foot = 0)
    {
        var (head, margins, metrics, storageMargin) = Fixed(Metrics, Figure, Body);
        double frames = FrameLine ? storageMargin + StorageRow : 0;
        double storage = StorageLines > 0 ? storageMargin + StorageLines * StorageRow : 0;
        double power = PowerLines > 0 ? storageMargin + PowerLines * StorageRow : 0;
        double graph = Math.Max(16, readings - foot - head - margins - metrics - frames - storage - power);
        double graphTop = head + (Metrics == MetricsMode.Line ? 4 : 6);
        double metricsTop = head + margins + graph, framesTop = metricsTop + metrics;
        return [(0, head), (graphTop, graph), (metricsTop, metrics), (framesTop + frames, storage), (framesTop + frames + storage, power), (framesTop, frames)];
    }

    public const double Hysteresis = 12;

    public static MonitorLayout For(double width, double height, bool processes, int storage, MonitorLayout? previous, int power = 0, bool frames = false)
    {
        var next = For(width, height, processes, storage, power, frames);
        if (previous is null || next == previous) return next;
        foreach (double dw in new[] { 0, -Hysteresis, Hysteresis })
            foreach (double dh in new[] { 0, -Hysteresis, Hysteresis })
                if (For(width + dw, height + dh, processes, storage, power, frames) == previous) return previous;
        return next;
    }

    public static MonitorLayout For(double width, double height, bool processes, int storage = 0, int power = 0, bool frames = false)
    {
        width = double.IsFinite(width) ? Math.Max(0, width) : 0;
        height = double.IsFinite(height) ? Math.Max(0, height) : 0;
        double figure = height < 120 ? 16 : height < 200 ? 19 : 23;
        double body = height < 120 ? 11 : 12, caption = height < 120 ? 10 : 10.5;
        double row = height < 160 ? 19 : 22;
        var list = !processes ? ListPlacement.None
            : width >= 560 && height - ListHead >= MinimumRows * row ? ListPlacement.Side
            : height >= StackedReadings + ListHead + MinimumRows * row ? ListPlacement.Below : ListPlacement.None;
        double readings = list == ListPlacement.Below ? StackedReadings : height;
        var metrics = readings < LinesFrom(figure, body) ? MetricsMode.Line : readings < 250 ? MetricsMode.Lines : MetricsMode.Blocks;
        double readingsWidth = list == ListPlacement.Side ? width - 22 - SideListWidth(width) : width;
        bool firstLine = power > 0 && PowerRoom(readings, metrics, figure, body, 0) >= 1;
        double line = Fixed(metrics, figure, body).StorageMargin + StorageRowFor(body);
        double reserve = firstLine ? line : 0;
        bool frameLine = frames && PowerRoom(readings - reserve, metrics, figure, body, 0) >= 1;
        double frameRoom = frameLine ? line : 0;
        int columns = storage <= 0 ? 0 : readingsWidth >= StorageTwoColumns ? Math.Min(storage, MaximumStorageColumns) : 1;
        int lines = storage <= 0 ? 0 : Math.Min((storage + columns - 1) / columns, StorageRoom(readings - reserve - frameRoom, metrics, figure, body));
        int powerLines = power <= 0 ? 0 : Math.Min(Math.Min(power, 2), Math.Max(PowerRoom(readings - frameRoom, metrics, figure, body, lines), firstLine ? 1 : 0));
        return new(figure, body, caption, metrics, list, row) { StorageLines = lines, StorageColumns = lines > 0 ? columns : 0, PowerLines = powerLines, FrameLine = frameLine };
    }

    public static (int Rows, int Columns) ListGrid(double width, double height, double rowHeight)
    {
        if (!(rowHeight > 0) || !double.IsFinite(width) || !double.IsFinite(height)) return (0, 0);
        int rows = Math.Clamp((int)Math.Floor((height - ListHead) / rowHeight), 0, MaximumRows);
        if (rows < MinimumRows) return (0, 0);
        return (rows, width >= TwoColumns ? MaximumColumns : 1);
    }

    public static double SideListWidth(double width) => Math.Clamp(Math.Round(width * ListShare), ListMinimum, Math.Min(ListMaximum, Math.Max(ListMinimum, width - 260)));
}

public sealed class FootAlignment
{
    public const double Settle = .16;
    private Eased _foot;
    private bool _placed;
    private double _target, _resizedAt = double.NegativeInfinity;

    public void Resize(double foot, double now)
    {
        _target = double.IsFinite(foot) ? Math.Max(0, foot) : 0;
        if (!_placed) { _placed = true; _foot = new Eased(_target); return; }
        _resizedAt = now;
    }

    public bool Step(double now, bool motion)
    {
        if (now - _resizedAt < Settle) return true;
        if (Math.Abs(_foot.Target - _target) > 1e-9) return _foot.Set(_target, motion, now);
        return _foot.Moving(now);
    }

    public double At(double now) => Math.Max(0, _foot.At(now));
}
