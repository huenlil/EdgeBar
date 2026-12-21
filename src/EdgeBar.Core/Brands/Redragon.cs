namespace EdgeBar.Core;

// authentication handshake first and is not read. From OpenMouse's Redragon M690 PRO module and notes (AGPL; facts only,
[BrandFamilies]
public static class RedragonMice
{
    public const int Vendor = 0x258A, Cable = 0x002E, Receiver = 0x002F;

    public static byte[] Request() => BrandFamilies.Frame(8, 0x05, 0x90);
    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length < 4 || r[0] != 0x05 || r[1] != 0x90) return null;
        return r[2] switch
        {
            0x11 when r[3] is > 0 and <= 100 => new(r[3]),
            0x10 when r[3] == 0x01 => new(null, true),
            0x10 when r[3] == 0x02 => new(100),
            _ => null
        };
    }
    public static byte[] LinkRequest() => BrandFamilies.Frame(8, 0x05, 0x80);
    public static bool? Linked(byte[] r) => r.Length >= 3 && r[0] == 0x05 && r[1] == 0x80 && r[2] <= 1 ? r[2] == 1 : null;

    public static bool Takes(HidShape shape) => shape.Vendor == Vendor && shape.Product is Cable or Receiver
        && MouseShapes.Collection(shape, 0xFF00, 0x01) && shape.FeatureLength >= 8;

    public static string? Name(HidShape shape) => shape.Name.Contains("machenike", StringComparison.OrdinalIgnoreCase) ? null : "Redragon M690 PRO";

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Redragon mouse", Takes, shape => [new BrandWay("redragon.m690", WayTransport.Feature, Request(), Battery)
            { GapMs = 60, FeatureLength = 8, Gate = shape.Product == Receiver ? LinkRequest() : null, Gated = Linked }])
        { Kind = _ => DeviceKind.Mouse, Prefix = "redragon", DisplayName = Name },
    ];
}
