namespace EdgeBar.Core;

[BrandFamilies]
public static class LenovoHeadsets
{
    public const int Vendor = 0x17EF, VoipReceiver = 0xA07D;

    public static byte[] Request() => BrandFamilies.Frame(61, 0x24, 0x01);
    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length < 8 || r[0] != 0x27 || r[1] != 0x01) return null;
        if (r[2] != 0x00) return new(null, Asleep: true);
        return r[7] is > 0 and <= 100 ? new(r[7]) : null;
    }

    private static bool Takes(HidShape s) => s.Vendor == Vendor && s.Product == VoipReceiver && HeadsetPages.Is(s, 0xFF07) && s.Usage == 0x0222
        && s.Interface is 3 or -1 && s.InputLength >= 8;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Lenovo Headset", Takes, _ => [new BrandWay("lenovo-headset.status", WayTransport.FeatureListen, Request(), Battery) { TimeoutMs = 1000 }])
        { Kind = _ => DeviceKind.Headphones, Prefix = "lenovo-headset" },
    ];
}
