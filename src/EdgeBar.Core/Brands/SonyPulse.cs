namespace EdgeBar.Core;

[BrandFamilies]
public static class SonyPulse
{
    public const int Vendor = 0x054C, Receiver = 0x0ECC, Case = 0x0ED0;
    public const byte Report = 0xB0;
    private const int Length = 64;

    private static int Percent(int step) => (step * 100 + 7) / 15;

    private static bool Header(byte[] r, byte model) => r.Length >= Length && r[0] == Report && r[1] == 0x50 && r[2] == 0x01 && r[29] == 0x11 && r[30] == model;

    public static BatteryRead? Wireless(byte[] r)
    {
        if (!Header(r, 0x00)) return null;
        bool linked = (r[39] & 0x01) != 0, left = linked && (r[56] & 0x10) != 0, right = linked && (r[56] & 0x20) != 0;
        if (!left && !right) return new(null, Asleep: true);
        int low = Math.Min(left ? Percent(r[55] & 0x0F) : 100, right ? Percent(r[55] >> 4) : 100);
        return low > 0 ? new(low, Accuracy: BatteryAccuracy.Steps) : null;
    }

    public static BatteryRead? Usb(byte[] r)
    {
        if (!Header(r, 0x01)) return null;
        bool left = (r[56] & 0x10) != 0, right = (r[56] & 0x20) != 0;
        if (!left && !right) return new(null, Asleep: true);
        int low = Math.Min(left ? Percent(r[55] & 0x0F) : 100, right ? Percent(r[55] >> 4) : 100);
        return low > 0 ? new(low, Charging: low < 100, Accuracy: BatteryAccuracy.Steps) : null;
    }

    private static bool Takes(HidShape s) => s.Vendor == Vendor && s.FeatureLength == Length && s.InputLength == Length && s.Product switch
    {
        Receiver => s.UsagePage == 0xFF01 && s.Usage == 0x0020 && s.OutputLength == 0,
        Case => s.UsagePage == 0xFF13 && s.Usage == 0x0001 && s.OutputLength == 62 && string.Equals(s.Name.Trim(), "PULSE Explore", StringComparison.OrdinalIgnoreCase),
        _ => false
    };

    private static IReadOnlyList<BrandWay> Ways(HidShape s) => s.Product == Receiver
        ? [new BrandWay("pulse.receiver", WayTransport.FeatureGet, [Report], Wireless) { FeatureLength = Length }]
        : [new BrandWay("pulse.case", WayTransport.FeatureGet, [Report], Usb) { FeatureLength = Length }];

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Sony PULSE", Takes, Ways) { Kind = _ => DeviceKind.Earbuds, Prefix = "pulse", DisplayName = _ => "PULSE Explore" },
    ];
}
