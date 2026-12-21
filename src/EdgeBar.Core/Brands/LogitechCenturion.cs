namespace EdgeBar.Core;

// at 6 says the headset is off. From vigil-watt's CenturionCodec (MIT; measured on the receiver on Windows, so the page as
// the acknowledgement and the power notices) and HaloBattery's logitech_centurion.py (MIT; the same). Only this one product:
[BrandFamilies]
public static class LogitechCenturion
{
    public const int Vendor = 0x046D, Product = 0x0AF7;

    public static byte[] Request() => BrandFamilies.Frame(64, 0x51, 0x08, 0x00, 0x03, 0x1A, 0x00, 0x03, 0x00, 0x04, 0x0A);
    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length >= 7 && r[0] == 0x51 && r[1] == 0x05 && r[6] == 0x00) return new(null, Asleep: true);
        return r.Length >= 13 && r[0] == 0x51 && r[1] == 0x0B && r[8] == 0x04 && r[10] <= 100 ? new(r[10], r[12] == 0x02) : null;
    }

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Logitech Centurion", shape => shape.Vendor == Vendor && shape.Product == Product && shape.UsagePage == 0xFFA0 && shape.Usage == 0x0001
                && shape.InputLength >= 64 && shape.OutputLength >= 64,
            _ => [new BrandWay("logitech.centurion", WayTransport.Output, Request(), Battery) { TimeoutMs = 800 }])
        { Kind = _ => DeviceKind.Headphones, Prefix = "centurion", DisplayName = shape => shape.Name.Length > 0 ? null : "PRO X 2 LIGHTSPEED" },
    ];
}
