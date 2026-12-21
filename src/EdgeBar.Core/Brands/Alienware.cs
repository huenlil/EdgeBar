namespace EdgeBar.Core;

// HaloBattery's alienware.py and its #287 (MIT; checked against Command Center on the keyboard: 37 % and 92 %, the charging
[BrandFamilies]
public static class Alienware
{
    public const int Vendor = 0x413C, Receiver = 0x211D;

    public static byte[] Request() => BrandFamilies.Frame(65, 0x00, 0x0E, 0xA1);
    public static BatteryRead? Battery(byte[] r)
        => r.Length >= 4 && r[0] == 0x0E && r[1] == 0xA1 && r[2] is >= 1 and <= 100 ? new(r[2], r[3] == 0x04) : null;

    private static bool Page(int actual, int page) => actual == page || actual == ((page & 0xFF) << 8 | page >> 8);
    public static bool Takes(HidShape shape) => shape.Vendor == Vendor && shape.Product == Receiver && Page(shape.UsagePage, 0xFF00)
        && shape.Usage == 0x0001 && shape.Interface == 1 && shape.FeatureLength == 65 && shape.InputLength >= 5;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Alienware", Takes,
            _ => [new BrandWay("alienware.battery", WayTransport.FeatureListen, Request(), Battery) { TimeoutMs = 800, StripZero = true }])
        { Kind = _ => DeviceKind.Keyboard, Prefix = "alienware", DisplayName = _ => "Alienware Pro Wireless" },
    ];
}
