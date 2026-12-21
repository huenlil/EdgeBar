namespace EdgeBar.Core;

[BrandFamilies]
public static class Iqunix
{
    public const int Vendor = 0x3869;
    public static readonly (int Product, string Name)[] Models =
        [(0x60EA, "IQUNIX ITX Pro"), (0x771A, "IQUNIX ITX Pro"), (0x6CBE, "IQUNIX Q101"), (0x7D68, "IQUNIX Q101")];

    public static byte[] HeadsetRequest() => BrandFamilies.Frame(3, 0x55, 0x65, 0x01);
    public static BatteryRead? HeadsetBattery(byte[] r)
    {
        if (r.Length < 8 || r[0] != 0x55 || r[1] != 0x65) return null;
        if (r[2] == 0xFE) return new(null, Asleep: true);
        if (r[2] == 0x01 && r.AsSpan(3).IndexOfAnyExcept((byte)0) < 0) return null;
        if (r[3] == 0x1A) return new(null, Asleep: true);
        return r[2] is > 0 and <= 100 ? new(r[2], r[3] == 0x03) : null;
    }

    public static byte[] MouseRequest() => BrandFamilies.Frame(9, 0x00, 0x82);
    public static BatteryRead? MouseBattery(byte[] r)
    {
        if (r.Length < 9 || r[0] != 0x82) return null;
        int level = Math.Min(100, r[8] & 0x7F);
        return level > 0 ? new(level, (r[8] & 0x80) != 0) : null;
    }

    private static bool Headset(HidShape s) => s.Vendor == Vendor && HeadsetPages.Is(s, 0xFF90) && s.Usage == 0x0001 && s.InputLength >= 8;
    private static bool Mouse(HidShape s) => s.Vendor == Vendor && HeadsetPages.Is(s, 0xFF10) && s.Usage == 0x0001 && s.InputLength >= 10;
    private static string? Name(HidShape s) => Models.FirstOrDefault(m => m.Product == s.Product).Name;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("IQUNIX Headset", Headset, _ => [new BrandWay("iqunix.headset", WayTransport.Output, HeadsetRequest(), HeadsetBattery) { TimeoutMs = 1000 }])
        { Kind = _ => DeviceKind.Headphones, Prefix = "iqunix", DisplayName = Name },
        new("IQUNIX Mouse", Mouse, _ => [new BrandWay("iqunix.mouse", WayTransport.FeatureListen, MouseRequest(), MouseBattery) { TimeoutMs = 800, StripZero = true }])
        { Kind = _ => DeviceKind.Mouse, Prefix = "iqunix", DisplayName = Name },
    ];
}
