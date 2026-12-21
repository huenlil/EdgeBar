namespace EdgeBar.Core;

public sealed record PowerTableRow(string Label, IReadOnlyList<string> Cells);
public sealed record PowerTable(IReadOnlyList<string> Columns, IReadOnlyList<PowerTableRow> Rows, bool Sum, IReadOnlyList<string> Notes);

public static class PowerText
{
    public const string Gap = "  ";
    private static string Line(string label, string value) => label + Gap + value;

    public static string Watts(double watts) => PowerFormat.Watts(watts) + " W";
    public static string Percent(double percent) => MonitorFormat.Percent(percent / 100) + "%";

    private static string Quality(PowerSample power) => power.Estimated ? Loc.S("monitorstrip.estimated") : Loc.S("monitorstrip.measured");
    private static string Bracket(string text) => Loc.S("common.text_2", text);

    private static string Source(PowerSample power)
    {
        if (power.Source == PowerSource.SystemMeter) return Loc.S("powertext.system_meter") + Bracket(Loc.S("monitorstrip.measured"));
        if (power.Source == PowerSource.Battery) return Loc.S("powertext.battery_discharge") + Bracket(Loc.S("monitorstrip.measured"));
        string parts = string.Join(" + ", power.Parts.Select(part => part.Key switch { "cpu" => "CPU", "gpu" => "GPU", _ => Loc.S("powertext.memory") }).Distinct());
        if (power.MissingCpuReason.Length > 0) return Loc.S("powertext.system_estimate_includes_only", parts);
        return parts + Loc.S("powertext.estimate_display_drives_fans_and_others");
    }
    public static string NoPower(string reason) => Line(Loc.S("powertext.system_power"), "—") + "\n" + Line(Loc.S("powertext.reason"), reason);

    public static PowerTable? Table(Reading<PowerSample> power, PowerSummary? whole, PowerTrack cpu, PowerTrack gpu)
    {
        if (!power.TryGet(out var sample)) return null;
        double? cpuNow = PowerResolver.PartWatts(sample, "cpu"), gpuNow = PowerResolver.PartWatts(sample, "gpu");
        bool hasCpu = cpuNow is not null || cpu.Summary is not null || sample.MissingCpuReason.Length > 0;
        bool hasGpu = gpuNow is not null || gpu.Summary is not null || sample.Missing.Count > 0;
        string Cell(double? watts) => watts is { } value ? Watts(value) : "—";
        List<string> Cells(double? all, double? processor, double? graphics)
        {
            var cells = new List<string> { Cell(all) };
            if (hasCpu) cells.Add(Cell(processor));
            if (hasGpu) cells.Add(Cell(graphics));
            return cells;
        }
        var columns = new List<string> { ViewName(PowerView.Whole) };
        if (hasCpu) columns.Add(ViewName(PowerView.Cpu));
        if (hasGpu) columns.Add(ViewName(PowerView.Gpu));
        var rows = new List<PowerTableRow> { new(Loc.S("powertext.now"), Cells(sample.Watts, cpuNow, gpuNow)) };
        if (whole is { Count: > 0 })
        {
            string span = PowerFormat.Span(whole.Seconds);
            rows.Add(new(Loc.S("powertext.peak", span), Cells(whole.Peak, cpu.Summary?.Peak, gpu.Summary?.Peak)));
            rows.Add(new(Loc.S("powertext.mean_2", span), Cells(whole.Average, cpu.Summary?.Average, gpu.Summary?.Average)));
        }
        bool sum = sample.Source == PowerSource.Components && sample.MissingCpuReason.Length == 0 && columns.Count > 1 && sample.Parts.All(part => part.Key is "cpu" or "gpu");
        var notes = new List<string>();
        if (sample.MissingCpuReason.Length > 0) notes.Add(Line("CPU", sample.MissingCpuReason));
        if (sample.Missing.Count > 0) notes.Add(Line(Loc.S("powertext.not_read"), string.Join(Loc.S("common.text_4"), sample.Missing)));
        notes.Add(Line(Loc.S("common.source"), Source(sample)));
        return new PowerTable(columns, rows, sum, notes);
    }

    public static string ViewName(PowerView view) => view switch { PowerView.Cpu => "CPU", PowerView.Gpu => "GPU", _ => Loc.S("powertext.system") };

    public static string Mean(double watts) => Loc.S("powertext.mean") + PowerFormat.Compact(watts, 9999) + " W";

    public static string State(BatterySample battery) => battery.State switch
    {
        BatteryState.Charging => Loc.S("powertext.charging") + (battery.HasRate ? " " + Watts(battery.Watts) : ""),
        BatteryState.Full => Loc.S("powertext.full"),
        BatteryState.PluggedIn => Loc.S("powertext.plugged_in_not_charging"),
        _ => Loc.S("powertext.discharging") + (battery.HasRate ? " " + Watts(battery.Watts) : "")
    };

    public static string Brief(BatterySample battery) => battery.State switch
    {
        BatteryState.Charging when battery.TimeToFull is { } full => Loc.S("powertext.full_in") + PowerFormat.Clock(full),
        BatteryState.Discharging when battery.TimeLeft is { } left => Loc.S("powertext.left", PowerFormat.Clock(left)),
        _ => ""
    };

    public static string Battery(Reading<BatterySample> battery)
    {
        if (!battery.TryGet(out var sample))
            return Line(Loc.S("noticeglyphs.battery"), "—") + "\n" + Line(Loc.S("powertext.reason"), battery.Reason);
        var lines = new List<string> { Line(Loc.S("noticeglyphs.battery"), Percent(sample.Percent) + (sample.RemainingWh is { } wh ? Bracket(Loc.S("powertext.text") + wh.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + Loc.S("powertext.wh_stored")) : "")) };
        lines.Add(Line(Loc.S("powertext.state"), State(sample)));
        if (sample.TimeLeft is { } left) lines.Add(Line(Loc.S("powertext.remaining"), PowerFormat.Duration(left)));
        else if (sample.TimeToFull is { } full) lines.Add(Line(Loc.S("powertext.to_full"), PowerFormat.Duration(full)));
        if (BatteryModel.ModeName(sample.Mode) is { Length: > 0 } mode) lines.Add(Line(Loc.S("powertext.power_mode_2"), mode));
        if (sample.BatterySaver) lines.Add(Line(Loc.S("powertext.battery_saver"), Loc.S("powertext.on")));
        if (sample.Health is { } health && sample.FullWh is { } fullWh && sample.DesignWh is { } design)
            lines.Add(Line(Loc.S("powertext.health"), MonitorFormat.Percent(health) + "%" + Bracket(Loc.S("powertext.full_2") + fullWh.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " Wh / " + Loc.S("powertext.design") + design.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " Wh")));
        if (sample.Count > 1) lines.Add(Line(Loc.S("powertext.batteries"), sample.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return string.Join("\n", lines);
    }

    public static string Spoken(Reading<PowerSample> power, Reading<BatterySample> battery, bool batteryShown)
    {
        string text = power.TryGet(out var sample)
            ? Loc.S("monitorstrip.system_power") + Watts(sample.Watts) + Loc.S("common.text_5") + Quality(sample)
            : Loc.S("powertext.system_power_no_reading");
        if (batteryShown && battery.TryGet(out var cell))
            text += Loc.S("powertext.battery") + Percent(cell.Percent) + Loc.S("common.text_5") + State(cell)
                + (BatteryModel.ModeName(cell.Mode) is { Length: > 0 } mode ? Loc.S("powertext.power_mode") + mode : "");
        return text;
    }
}
