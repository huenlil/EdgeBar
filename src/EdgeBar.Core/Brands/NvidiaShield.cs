namespace EdgeBar.Core;

// byte and the request from HaloBattery's shield.py (MIT; checked on a v01.04 controller over USB and Bluetooth on Windows 11).
[BrandFamilies]
public static class NvidiaShield
{
    public const int Vendor = 0x0955, Product = 0x7214, Product2015 = 0x7210;

    public static bool Collection(HidShape shape) => shape.Vendor == Vendor && shape.Product is Product or Product2015
        && !(shape.UsagePage == 0x0001 && shape.Usage is 0x0002 or 0x0006) && shape.UsagePage != 0x000C
        && shape.InputLength >= (shape.Product == Product2015 ? 6 : 15);

    public static byte[] Request() => BrandFamilies.Frame(33, 0x04, 0x07, 0x00);
    private static BatteryRead? Battery2015(byte[] r) => r.Length >= 6 && r[0] == 0x03 && r[1] == 0x07 && r[2] == 0 && r[5] <= 5
        ? new(r[5] * 20, Accuracy: BatteryAccuracy.Steps) : null;
    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length < 15 || r[0] != 0x03 || r[1] != 0x07 || r[2] != 0x00 || r[14] > 100) return null;
        if (r.AsSpan(3, 12).IndexOfAnyExcept((byte)0) < 0) return null;
        return new(r[14]);
    }

    public static IEnumerable<BrandFamily> Families =>
    [
        new("NVIDIA", Collection, s => [new BrandWay("shield.battery", WayTransport.Output, Request(), s.Product == Product2015 ? Battery2015 : Battery) { TimeoutMs = 800 }])
        { Kind = _ => DeviceKind.Controller, Prefix = "shield", DisplayName = _ => "NVIDIA SHIELD Controller" },
    ];
}
