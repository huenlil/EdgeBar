namespace EdgeBar.Core;

// (MIT; a base station read on Windows on that page and usage, so the page is taken as is). The GET read back has a length of
[BrandFamilies]
public static class AstroA50
{
    public const int Vendor = 0x046D, Gen5 = 0x0B1C;

    public static byte[] Request() => BrandFamilies.Frame(6, 0x02, 0x0C, 0x03, 0x00, 0x06, 0x0C);
    public static BatteryRead? Battery(byte[] r)
        => r.Length >= 9 && r[0] == 0x02 && r[1] == 0x0C && r[2] > 3 && r[3] == 0x00 && r[4] == 0x06 && r[6] is > 0 and <= 100 ? new(r[6], r[8] != 0) : null;

    private static bool Takes(HidShape s) => s.Vendor == Vendor && s.Product == Gen5 && s.UsagePage == 0xFF32 && s.Usage == 0x0074 && s.OutputLength >= 64
        && s.InputLength >= 64;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("ASTRO", Takes, _ => [new BrandWay("astro.battery", WayTransport.Output, Request(), Battery) { TimeoutMs = 1000 }])
        { Kind = _ => DeviceKind.Headphones, Prefix = "astro" },
    ];
}
