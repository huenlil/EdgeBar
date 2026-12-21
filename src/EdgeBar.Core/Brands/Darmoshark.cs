namespace EdgeBar.Core;

//   full). From Barba2k2/darmoshark-m3-configurator's PROTOCOL.md (MIT; the channel, the receiver's "no link" state and the
//   identity layout, measured on an M3) and, facts only, Asuka-Liu/M3-N87-battery-viewer (no license; FF30 interface 1,
//   license; the N3 on FF30, the bond answer's link byte, the echoed ids and the power byte 0 discharging, from
//   Darmoshark's web driver) and OpenMouse's Keychron "1k" notes (AGPL; the power state's bits, from Keychron Launcher,
[BrandFamilies]
public static class DarmosharkMice
{
    public const int TelinkVendor = 0x248A, NordicVendor = 0x1915;
    public const int Receiver = 0xFF30, M3Cable = 0xFF12, N3Cable = 0xFF10, M3sReceiver = 0x0723, M3sCable = 0x073C;

    public static byte[] IdentityRequest() => BrandFamilies.Frame(21, 0x51, 0x06);
    public static byte[] BondRequest() => BrandFamilies.Frame(21, 0x51, 0x03);
    public static BatteryRead? Identity(byte[] r)
        => r.Length >= 13 && r[0] == 0x51 && r[1] == 0x06 && r[4] == 0x8A && r[5] == 0x24 && r[11] is > 0 and <= 100
            ? new(r[11], (r[12] & 0x03) == 1) : null;
    public static BatteryRead? ReceiverIdentity(byte[] r)
        => r.Length >= 8 && r[0] == 0x51 && r[1] == 0x03 && r[7] == 0x00 ? new(null, Asleep: true) : Identity(r);

    public static byte[] PowerRequest(bool receiver)
    {
        var frame = BrandFamilies.Frame(65, 0x00, (byte)(receiver ? 0x41 : 0x01), 0x00, 0x81, 0x01);
        int sum = 0;
        for (int i = 1; i < 64; i++) sum += frame[i];
        frame[64] = (byte)(0xA1 - sum);
        return frame;
    }
    public static BatteryRead? Power(byte[] r)
    {
        if (r.Length < 12 || (r[0] & 0x3F) != 0x01 || r[3] != 0x01) return null;
        int level = r[6] == 0x15 && r[7] == 0x19 ? r[11] : r[6];
        return level is > 0 and <= 100 ? new(level) : null;
    }

    private static bool Telink(HidShape shape) => shape.Vendor == TelinkVendor && shape.Product is Receiver or M3Cable or N3Cable
        && MouseShapes.Collection(shape, 0x008C, 0x01) && shape.FeatureLength >= 21;
    private static bool Nordic(HidShape shape) => shape.Vendor == NordicVendor && shape.Product is M3sReceiver or M3sCable
        && MouseShapes.Collection(shape, 0xFF0A, 0x01) && shape.InputLength >= 13 && shape.OutputLength >= 65;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Darmoshark", shape => Telink(shape) || Nordic(shape), shape => Telink(shape)
            ? [new BrandWay("darmoshark.identity", WayTransport.Feature, IdentityRequest(), shape.Product == Receiver ? ReceiverIdentity : Identity)
                { Before = [BondRequest()], GapMs = 120, FeatureLength = 21 }]
            : [new BrandWay("darmoshark.power", WayTransport.Output, PowerRequest(shape.Product == M3sReceiver), Power) { TimeoutMs = 800, StripZero = true }])
        {
            Kind = _ => DeviceKind.Mouse, Prefix = "darmoshark",
            DisplayName = shape => shape.Product switch
            {
                M3Cable => "Darmoshark M3", N3Cable => "Darmoshark N3", M3sReceiver or M3sCable => "Darmoshark M3S Pro", _ => null
            },
        },
    ];
}
