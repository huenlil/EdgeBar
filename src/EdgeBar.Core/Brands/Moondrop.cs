namespace EdgeBar.Core;

// upstream-protocols.md give it (AGPL; facts only), and a user's answer there (#127): 4B 80 27 06 00 00 00 00 01 32, 50 %.
[BrandFamilies]
public static class Moondrop
{
    public const int Vendor = 0x35D8, Gm01Pro = 0x0133;
    private const byte Report = 0x4B;

    public static byte[] Request(int length) => BrandFamilies.Frame(Math.Max(4, length), Report, 0x80, 0x27, 0x00);
    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length < 10 || r[0] != Report || r[2] != 0x27 || r[3] < 6 || r[3] > r.Length - 4 || r[8] == 0) return null;
        return r[9] is > 0 and <= 100 ? new(r[9]) : null;
    }

    public static bool Takes(HidShape s) => s.Vendor == Vendor && s.Product == Gm01Pro && s.InputLength >= 10 && s.OutputLength >= 4
        && (s.UsagePage, s.Usage) is (0x000C, 0x0001) or (0xFF02, 0x0002) && s.OutputIds.Contains(Report) && s.InputIds.Contains(Report);

    public static IEnumerable<BrandFamily> Families =>
    [
        new("MOONDROP", Takes, s => [new BrandWay("moondrop.battery", WayTransport.Output, Request(s.OutputLength), Battery) { TimeoutMs = 1000, Attempts = 1 }])
        { Kind = _ => DeviceKind.Headphones, Prefix = "moondrop", DisplayName = _ => "MOONDROP GM01 Pro" },
    ];
}
