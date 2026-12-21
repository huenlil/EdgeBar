namespace EdgeBar.Core;

// HandleInfoResponse) decides by the device id (149, 150, 152 are the Apex 6) and HaloBattery's flydigi.py (MIT, checked on
// (0 to 6) of wutong233/flydigi-battery (MIT) are another channel's, the Space Station service's pipe, not this byte. Steps
[BrandFamilies]
public static class Flydigi
{
    public const int Vendor = 0x37D7;
    public const int Apex6 = 0x2502;
    private static readonly byte[] Info = [0x5A, 0xA5, 0x01, 0x02, 0x00];
    private static readonly HashSet<int> Apex6Ids = [149, 150, 152];

    public static readonly int[] NotPads = [0x6001];
    public static bool Pad(int product) => !NotPads.Contains(product);

    public static bool Collection(HidShape shape) => shape.Vendor == Vendor && Pad(shape.Product) && shape.UsagePage is 0xFFA0 or 0xA0FF
        && shape.Usage == 0x0001 && shape.InputLength >= 32;

    public static byte[] Request(bool numbered) => [numbered ? (byte)0x03 : (byte)0x00, .. Info];

    public static BatteryRead? Battery(byte[] r, bool apex6)
    {
        int at = r.Length > 0 && r[0] == 0x5A ? 0 : 1;
        if (r.Length - at < 31 || r[at] != 0x5A || r[at + 1] != 0xA5 || r[at + 2] != 0x01) return null;
        if (r[at + 5] == 0) return null;
        bool tens = apex6 || Apex6Ids.Contains(r[at + 5]);
        int state = r[at + 11] >> 4, step = r[at + 11] & 0x0F;
        if (state > 2 || step > (tens ? 10 : 5)) return null;
        return new(state == 2 ? 100 : step * (tens ? 10 : 20), state is 1 or 2, Accuracy: BatteryAccuracy.Steps);
    }

    public const int MicrosoftVendor = 0x045E, Xbox360Product = 0x028E;
    public static bool WindowsPlaceholder(int vendor, int product, string? hidName, int? remaining, int? full)
        => remaining == 1000 && full == 1000 && (vendor == Vendor || vendor == MicrosoftVendor && product == Xbox360Product
            && hidName is { } text && (text.Contains("flydigi", StringComparison.OrdinalIgnoreCase) || text.Contains("vader", StringComparison.OrdinalIgnoreCase)));
    public static bool ReadOverHid(int vendor, int product) => vendor == Vendor && Pad(product);

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Flydigi", Collection, shape =>
        {
            bool numbered = shape.OutputIds.Contains(0x03);
            bool apex6 = shape.Product == Apex6;
            return [new BrandWay("flydigi.info", WayTransport.Output, Request(numbered), r => Battery(r, apex6)) { TimeoutMs = 600 }];
        })
        { Kind = _ => DeviceKind.Controller, Prefix = "flydigi" },
    ];
}
