namespace EdgeBar.Core;

// What the batteries are doing as a whole. PluggedIn: on mains and not charging, below full (a charge limit or a battery held
public enum BatteryState { Discharging, Charging, Full, PluggedIn }

public enum PowerMode { Unknown, BestEfficiency, Balanced, BestPerformance, BetterPerformance }

public sealed record BatteryCell(string Id, double? RemainingMwh, double? FullMwh, double? DesignMwh, double? RateMilliwatts, bool Charging = false, bool Discharging = false);

public sealed record BatteryInputs(IReadOnlyList<BatteryCell> Cells, bool? AcOnline = null, bool BatterySaver = false, PowerMode Mode = PowerMode.Unknown,
    double? WindowsPercent = null, TimeSpan? WindowsRemaining = null);

public sealed record BatterySample(double Percent, BatteryState State, int Count)
{
    public double Watts { get; init; }
    public bool HasRate { get; init; }
    public TimeSpan? TimeLeft { get; init; }
    public TimeSpan? TimeToFull { get; init; }
    public double? RemainingWh { get; init; }
    public double? FullWh { get; init; }
    public double? DesignWh { get; init; }
    public double? Health { get; init; }
    public bool BatterySaver { get; init; }
    public bool AcOnline { get; init; }
    public PowerMode Mode { get; init; }
    public bool Charging => State == BatteryState.Charging;
}

public static class BatteryModel
{
    public const double RateFloorMilliwatts = 500;
    public static readonly TimeSpan LongestTime = TimeSpan.FromHours(48);
    public const double FullPercent = 97;

    public static Reading<BatterySample> Build(BatteryInputs inputs)
    {
        var cells = inputs.Cells;
        if (cells.Count == 0) return Reading<BatterySample>.Unavailable(NoBattery);

        double remaining = 0, full = 0, design = 0, rate = 0;
        bool hasRemaining = true, hasFull = true, hasDesign = true, hasRate = true, charging = false, discharging = false, sharable = true;
        double shareRemaining = 0, shareFull = 0;
        foreach (var cell in cells)
        {
            if (cell.RemainingMwh is { } r && Plausible(r)) remaining += r; else hasRemaining = false;
            if (cell.FullMwh is { } f && Plausible(f) && f > 0) full += f; else hasFull = false;
            if (cell.DesignMwh is { } d && Plausible(d) && d > 0) design += d; else hasDesign = false;
            if (cell.RateMilliwatts is { } w && double.IsFinite(w)) rate += w; else hasRate = false;
            charging |= cell.Charging; discharging |= cell.Discharging;
            if (cell.RemainingMwh is { } cr && Plausible(cr) && cell.FullMwh is { } cf && Plausible(cf) && cf > 0) { shareRemaining += cr; shareFull += cf; } else sharable = false;
        }
        double? percent = null;
        if (shareFull > 0 && (sharable || !inputs.WindowsPercent.HasValue)) percent = shareRemaining / shareFull * 100;
        else if (inputs.WindowsPercent is { } system && double.IsFinite(system)) percent = system;
        if (percent is not { } share) return Reading<BatterySample>.Unavailable(Loc.S("batterymodel.battery_reports_no_charge"));
        share = Math.Clamp(share, 0, 100);

        bool moving = hasRate && Math.Abs(rate) >= RateFloorMilliwatts;
        BatteryState state;
        if (charging && !discharging || !discharging && moving && rate > 0) state = BatteryState.Charging;
        else if (discharging && !charging || !charging && moving && rate < 0) state = BatteryState.Discharging;
        else if (inputs.AcOnline == false) state = BatteryState.Discharging;
        else state = share >= FullPercent ? BatteryState.Full : BatteryState.PluggedIn;
        if (state == BatteryState.Discharging && inputs.AcOnline == true && !moving) state = share >= FullPercent ? BatteryState.Full : BatteryState.PluggedIn;

        double watts = hasRate ? Math.Abs(rate) / 1000 : 0;
        TimeSpan? left = null, toFull = null;
        if (state == BatteryState.Discharging)
        {
            if (inputs.WindowsRemaining is { } known && known > TimeSpan.Zero && known <= LongestTime) left = known;
            else if (hasRemaining && moving && rate < 0) left = Bounded(TimeSpan.FromHours(remaining / -rate));
        }
        else if (state == BatteryState.Charging && hasRemaining && hasFull && moving && rate > 0)
            toFull = Bounded(TimeSpan.FromHours(Math.Max(0, full - remaining) / rate));

        double? health = hasFull && hasDesign ? Math.Clamp(full / design, 0, 1) : null;
        return new BatterySample(share, state, cells.Count)
        {
            Watts = watts, HasRate = hasRate && moving, TimeLeft = left, TimeToFull = toFull,
            RemainingWh = hasRemaining ? remaining / 1000 : null, FullWh = hasFull ? full / 1000 : null, DesignWh = hasDesign ? design / 1000 : null,
            Health = health, BatterySaver = inputs.BatterySaver, AcOnline = inputs.AcOnline == true || state is BatteryState.Charging or BatteryState.Full or BatteryState.PluggedIn,
            Mode = inputs.Mode
        };
    }

    public static string NoBattery => Loc.S("batterymodel.no_battery");

    private static bool Plausible(double mwh) => double.IsFinite(mwh) && mwh >= 0 && mwh < 1e9;
    private static TimeSpan? Bounded(TimeSpan time) => time > TimeSpan.Zero && time <= LongestTime ? time : null;

    public static Reading<double> Discharge(BatteryInputs inputs, Reading<BatterySample> battery)
        => battery.TryGet(out var sample) && sample.State == BatteryState.Discharging && sample.HasRate && inputs.AcOnline != true ? sample.Watts : Reading<double>.Unavailable(
            Loc.S("batterymodel.not_on_battery"));

    public const int LowPercent = 15;
    public static MemoryLevel Level(BatterySample? battery, int low)
    {
        if (battery is null || battery.State != BatteryState.Discharging) return MemoryLevel.Normal;
        int percent = (int)Math.Round(battery.Percent);
        return percent <= low ? MemoryLevel.Critical : percent <= low + 10 ? MemoryLevel.Elevated : MemoryLevel.Normal;
    }

    public static string ModeName(PowerMode mode) => mode switch
    {
        PowerMode.BestEfficiency => Loc.S("batterymodel.best_power_efficiency"),
        PowerMode.Balanced => Loc.S("batterymodel.balanced"),
        PowerMode.BestPerformance => Loc.S("batterymodel.best_performance"),
        PowerMode.BetterPerformance => Loc.S("batterymodel.better_performance"),
        _ => ""
    };

    public static PowerMode ModeOf(Guid overlay) => overlay.ToString().ToLowerInvariant() switch
    {
        "961cc777-2547-4f9d-8174-7d86181b8a7a" => PowerMode.BestEfficiency,
        "00000000-0000-0000-0000-000000000000" => PowerMode.Balanced,
        "ded574b5-45a0-4f42-8737-46345c09c238" => PowerMode.BestPerformance,
        "3af9b8d9-7c97-431d-ad78-34a8bfea439f" => PowerMode.BetterPerformance,
        _ => PowerMode.Unknown
    };
}
