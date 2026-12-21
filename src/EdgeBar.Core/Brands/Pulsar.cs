namespace EdgeBar.Core;

// cable the mouse charges: HaloBattery reports it charging. From HaloBattery's pulsar.py (MIT; measured on a receiver on
// where its reply was not captured), after jonkristian/pulsar-x3-python (MIT), whose PROTOCOL_ANALYSIS lists the query
// 08 81 01 with the percent at 6 on the X3, and MouseDock's Sonix reader (MIT; the collection and the reply's 01).
[BrandFamilies]
public static class PulsarMice
{
    public const int Vendor = 0x3710, Receiver = 0x5403, Cable = 0x3402;
    public static readonly int[] Products = [Receiver, Cable];

    public static byte[] Request()
    {
        var frame = BrandFamilies.Frame(65, 0x00, 0x00, 0x08, 0x81, 0x01);
        int sum = 0;
        for (int i = 1; i < 63; i++) sum += frame[i];
        frame[63] = (byte)sum;
        frame[64] = (byte)(sum >> 8);
        return frame;
    }
    public static BatteryRead? Battery(byte[] r)
        => r.Length >= 8 && r[0] == 0x00 && r[1] == 0x01 && r[2] == 0x08 && r[3] == 0x81 && r[4] == 0x01 && r[7] is > 0 and <= 100 ? new(r[7]) : null;
    public static BatteryRead? CableBattery(byte[] r) => Battery(r) is { } read ? read with { Charging = true } : null;

    public static bool Takes(HidShape shape) => shape.Vendor == Vendor && Products.Contains(shape.Product) && shape.Interface == 3
        && MouseShapes.Collection(shape, 0xFFFF, 0x01) && shape.FeatureLength == 65;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Pulsar", Takes, shape => [new BrandWay("pulsar.sonix", WayTransport.Feature, Request(), shape.Product == Cable ? CableBattery : Battery)
            { GapMs = 50, FeatureLength = 65 }])
        { Kind = _ => DeviceKind.Mouse, Prefix = "pulsar-sonix", DisplayName = _ => "Pulsar X2 V3 Mini" },
    ];
}
