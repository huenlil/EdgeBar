namespace EdgeBar.Core;

public static class GamepadBattery
{
    public static readonly IReadOnlySet<int> XboxBluetooth = new HashSet<int> { 0x02E0, 0x02FD, 0x0B05, 0x0B0C, 0x0B13, 0x0B20, 0x0B21, 0x0B22 };

    public static BatteryRead Read(int vendor, int product, int? remaining, int? full, int? design)
    {
        if (remaining is not { } left || full is not > 0) return new(null);
        if (vendor == XInputBattery.Microsoft && XboxBluetooth.Contains(product) && left == 100 && full == 1000) return new(null);
        int percent = Devices.Clamp((int)Math.Round(left * 100.0 / full.Value));
        return new(percent, Accuracy: design is null && percent is 10 or 40 or 70 or 100 ? BatteryAccuracy.Steps : BatteryAccuracy.Exact);
    }
}
