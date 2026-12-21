namespace EdgeBar.Core;

[BrandFamilies]
public static class Edifier
{
    public const int Vendor = 0x2D99, HaloSpace = 0xE049;

    public static byte[] Request() => BrandFamilies.Frame(7, 0x2E, 0xAA, 0xEC, 0xD0, 0x00, 0x00, 0x66);
    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length < 8 || r[0] != 0x2F || r[1] != 0xBB || r[2] != 0xEC || r[3] != 0xD0 || r[4] != 0x00 || r[5] != 0x01) return null;
        int sum = 0;
        for (int i = 1; i <= 6; i++) sum += r[i];
        int percent = r[6] ^ 0xA5;
        return (byte)sum == r[7] && percent is > 0 and <= 100 ? new(percent) : null;
    }

    private static bool Takes(HidShape s) => s.Vendor == Vendor && s.Product == HaloSpace && HeadsetPages.Is(s, 0xFF14) && s.Usage == 0x0001
        && s.InputLength >= 64 && s.OutputLength >= 64;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("EDIFIER", Takes, _ => [new BrandWay("edifier.battery", WayTransport.Output, Request(), Battery) { TimeoutMs = 800 }])
        { Kind = _ => DeviceKind.Headphones, Prefix = "edifier" },
    ];
}
