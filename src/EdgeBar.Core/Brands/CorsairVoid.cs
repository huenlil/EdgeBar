namespace EdgeBar.Core;

// is no reading. From HaloBattery's corsair.py (MIT) and HeadsetControl's corsair_void_rich.hpp (GPL; facts only). 1B1C is
[BrandFamilies]
public static class CorsairVoid
{
    public const int Vendor = 0x1B1C, Product = 0x0A55;
    public static readonly int[] Products = [Product, 0x0A0C, 0x0A2B, 0x1B23, 0x1B25, 0x1B27, 0x0A14, 0x0A16, 0x0A1A, 0x0A51, 0x0A75, 0x0A38, 0x0A4F];

    public static byte[] Request() => [0xC9, 0x64];
    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length < 5 || r[0] != 0x64 || r[3] != 0xB1) return null;
        if (r[4] == 0) return new(null, Asleep: true);
        if (r[4] is not (1 or 2 or 4 or 5)) return null;
        int level = r[2] & 0x7F;
        return level <= 100 ? new(level, r[4] is 4 or 5) : null;
    }

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Corsair Void", shape => shape.Vendor == Vendor && Products.Contains(shape.Product) && UsagePages.Is(shape.UsagePage, 0xFFC5) && shape.Usage == 0x0001,
            _ => [new BrandWay("corsair.void", WayTransport.Output, Request(), Battery) { TimeoutMs = 500 }])
        { Kind = _ => DeviceKind.Headphones, Prefix = "corsair" },
    ];
}
