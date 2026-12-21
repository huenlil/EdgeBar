namespace EdgeBar.Core;

// The answer is read as myfinder-device-battery's vgn_beiying.py and upstream-protocols.md read it (AGPL; facts only): bytes 0
[BrandFamilies]
public static class VgnV108
{
    public const int Vendor = 0x391D, Receiver = 0x2A02;

    public static byte[] Request()
    {
        var frame = BrandFamilies.Frame(20, 0x13, 0x4A, 0x01);
        frame[19] = Sum(frame);
        return frame;
    }
    private static byte Sum(byte[] frame) { int sum = 0; for (int i = 0; i < 19; i++) sum += frame[i]; return (byte)sum; }

    public static BatteryRead? Battery(byte[] r)
        => r.Length >= 20 && r[0] == 0x13 && r[1] == 0x4A && r[2] == 0x01 && r[3] == 0x00 && r[5] <= 100 && r[19] == Sum(r) && !r.AsSpan(0, 20).SequenceEqual(Request())
            ? new(r[5], (r[6] & 0xF0) != 0) : null;
    public static BatteryRead? Bit10Battery(byte[] r) => Battery(r) is { } read ? read with { Charging = (r[6] & 0x10) != 0 } : null;
    public const int Bit10Vendor = 0x258A, Bit10Receiver = 0x024F;

    private static bool Standard(HidShape shape) => shape.UsagePage == 0x0001 && shape.Usage != 0 || shape.UsagePage == 0x000C;

    public static readonly (int Vendor, int Product, string Name)[] Receivers =
        [(0x258A, 0x024F, "VGN V98pro V3"), (0x258A, 0x027F, "VGN V98pro V3"), (0x258A, 0x027B, "VGN V87 V2"), (0x391D, 0x2A01, "VGN N75 V2")];

    public static IEnumerable<BrandFamily> Families =>
    [
        new("VGN V108", shape => shape.Vendor == Vendor && shape.Product == Receiver && shape.Interface == 1 && !Standard(shape)
                && shape.InputLength >= 20 && shape.OutputLength >= 20 && shape.OutputIds.Contains(0x13),
            _ => [new BrandWay("vgn-v108.battery", WayTransport.Output, Request(), Battery) { TimeoutMs = 600 }])
        { Kind = _ => DeviceKind.Keyboard, Prefix = "vgn", DisplayName = _ => "VGN V108" },
        new("VGN 13 receiver", shape => Receivers.Any(r => r.Vendor == shape.Vendor && r.Product == shape.Product) && MouseShapes.Collection(shape, 0xFF02, 0x0002)
                && shape.InputLength >= 20 && shape.OutputLength >= 20 && shape.OutputIds.Contains(0x13),
            shape => [new BrandWay("vgn.13", WayTransport.Output, Request(), shape.Vendor == Bit10Vendor && shape.Product == Bit10Receiver ? Bit10Battery : Battery) { TimeoutMs = 1000, Attempts = 1 }])
        {
            Kind = _ => DeviceKind.Keyboard, Prefix = "vgn",
            DisplayName = shape => shape.Name.Length > 0 ? null : Receivers.First(r => r.Vendor == shape.Vendor && r.Product == shape.Product).Name,
        },
    ];
}
