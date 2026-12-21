namespace EdgeBar.Core;

[BrandFamilies]
public static class Fifine
{
    public const int Vendor = 0x3142;

    public static byte[] Request() => BrandFamilies.Frame(4, 0x55, 0x65, 0x01, 0x00);
    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length < 4 || r[0] != 0x55) return null;
        if (r[1] == 0x0A) return new(null, Asleep: true);
        if (r[1] != 0x65 || r[3] == 0x00) return null;
        if (r[3] == 0x1A) return new(null, Asleep: true);
        if (r[3] == 0x04 && r[2] <= 100) return new(100);
        return r[2] is > 0 and <= 100 ? new(r[2], r[3] == 0x03) : null;
    }

    private static bool Takes(HidShape s) => s.Vendor == Vendor && HeadsetPages.Is(s, 0xFF90) && s.Usage == 0x0001 && s.OutputLength >= 64 && s.InputLength >= 4;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("FIFINE", Takes, _ => [new BrandWay("fifine.state", WayTransport.Output, Request(), Battery) { TimeoutMs = 1000, Undeclared = true }])
        { Kind = _ => DeviceKind.Headphones, Prefix = "fifine" },
    ];
}
