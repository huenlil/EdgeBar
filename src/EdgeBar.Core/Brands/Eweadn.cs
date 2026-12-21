namespace EdgeBar.Core;

//   HaloBattery's eweadn.py (MIT; measured on an S9, its answer 30 00 01 0B 4D 31 35 36 .. 46 01: M156, 70 %, and the
//   MouseDock's AulaBatteryProtocol (MIT; measured on an SC580 receiver, M137 at 82 %) sends it. The device id is not used
//   (myfinder-device-battery's eweadn_s9pro.py and upstream-protocols.md, AGPL; facts only). From vigil-watt's
//   EweadnMouseCodec and its notes (MIT; from EWEADN's web HUB, its answer 03 50 00 0B 02 01 49 ..: 73 %, reported by a
[BrandFamilies]
public static class EweadnMice
{
    public const int ReceiverVendor = 0x089D, Receiver = 0x062F, CableVendor = 0x088D, Cable = 0x062E, BeiyinVendor = 0x372E, BeiyinReceiver = 0x1026;

    public static byte[] InfoRequest() => BrandFamilies.Frame(33, 0x00, 0x30);
    public static byte[] IdentifyRequest() => BrandFamilies.Frame(33, 0x00, 0x30, 0x00, 0x01);
    public static BatteryRead? Info(byte[] r)
    {
        if (r.Length < 15 || r[0] != 0x30) return null;
        if (r[1] == 0x02) return new(null, Asleep: true);
        if (r[1] != 0x00 || r[2] != 0x01 || r[3] != 0x0B || r[12] > 1 || r[14] > 1) return null;
        for (int i = 4; i < 8; i++) if (r[i] is < 0x20 or > 0x7E) return null;
        if (r[14] == 0) return new(null, Asleep: true);
        return r[13] is > 0 and <= 100 ? new(r[13], r[12] == 1) : null;
    }
    public static BatteryRead? CableInfo10(byte[] r)
    {
        if (r.Length < 15 || r[0] != 0x10 || r[12] > 1) return null;
        for (int i = 4; i < 8; i++) if (r[i] is < 0x20 or > 0x7E) return null;
        return r[13] is > 0 and <= 100 ? new(r[13], true) : null;
    }
    public static BatteryRead? CableInfo(byte[] r) => Info(r) is { Percent: not null } read ? read with { Charging = true } : Info(r);

    public static byte[] Info10Request() => BrandFamilies.Frame(33, 0x00, 0x10);
    public static BatteryRead? Info10(byte[] r)
    {
        if (r.Length < 15 || r[0] != 0x10 || r[12] > 1 || r[14] > 1) return null;
        for (int i = 4; i < 8; i++) if (r[i] is < 0x20 or > 0x7E) return null;
        if (r[14] == 0) return new(null, Asleep: true);
        return r[13] is > 0 and <= 100 ? new(r[13], r[12] == 1) : null;
    }

    public static byte[] BeiyinRequest()
    {
        var frame = BrandFamilies.Frame(64, 0x03, 0x00, 0x50, 0x00, 0x02, 0x4F, 0x81);
        int sum = 0;
        for (int i = 2; i < frame.Length; i++) sum += frame[i];
        frame[1] = (byte)sum;
        return frame;
    }
    public const int BeiyinGapMs = 100;
    public static BatteryRead? Beiyin(byte[] r)
    {
        // myfinder-device-battery #315 (03 50 00 0B 00 01 <percent> 21 07 01 90 65 04 A5 5A 00, 23 % to 98 %; AGPL, facts only).
        if (r.Length < 7 || r[0] != 0x03 || r[1] != 0x50 || r[2] != 0x00 || r[3] != 0x0B || r[4] is not (0x02 or 0x00) || r[5] != 0x01) return null;
        int level = r[6] & 0x7F;
        return level is > 0 and <= 100 ? new(level, (r[6] & 0x80) != 0) : null;
    }

    private static bool Hub(HidShape shape) => shape.Vendor == ReceiverVendor && shape.Product == Receiver || shape.Vendor == CableVendor && shape.Product == Cable;
    private static bool InfoCollection(HidShape shape) => MouseShapes.Collection(shape, 0xFF01, 0x10) && shape.OutputLength >= 33 && shape.InputLength >= 16;
    private static bool IdentifyCollection(HidShape shape) => MouseShapes.Collection(shape, 0xFF02, 0x00) && shape.OutputLength == 33 && shape.InputLength == 33;
    public static readonly IReadOnlySet<int> BeiyinReceivers = new HashSet<int> { BeiyinReceiver, 0x1027, 0x1029, 0x103D, 0x105E, 0x106E, 0x107B, 0x107C, 0x108A, 0x108D,
        0x101F, 0x1020, 0x104F };
    public static bool BeiyinShape(HidShape shape) => MouseShapes.Collection(shape, 0xFF00, 0x01) && shape.FeatureLength >= 64;
    private static bool BeiyinCollection(HidShape shape) => shape.Vendor == BeiyinVendor && BeiyinReceivers.Contains(shape.Product) && BeiyinShape(shape);

    public static bool Takes(HidShape shape) => Hub(shape) && (InfoCollection(shape) || IdentifyCollection(shape)) || BeiyinCollection(shape);

    public static IReadOnlyList<BrandWay> Ways(HidShape shape)
    {
        if (BeiyinCollection(shape)) return [new BrandWay("eweadn.beiyin", WayTransport.Feature, BeiyinRequest(), Beiyin) { GapMs = BeiyinGapMs, FeatureLength = 64 }];
        Func<byte[], BatteryRead?> parse = shape.Vendor == CableVendor ? CableInfo : Info;
        if (InfoCollection(shape)) return
        [
            new BrandWay("eweadn.info", WayTransport.Output, InfoRequest(), parse) { TimeoutMs = 600, StripZero = true },
            new BrandWay("eweadn.info10", WayTransport.Output, Info10Request(), shape.Vendor == CableVendor ? CableInfo10 : Info10) { TimeoutMs = 600, StripZero = true },
        ];
        return [new BrandWay("eweadn.identify", WayTransport.Output, IdentifyRequest(), parse) { TimeoutMs = 600, StripZero = true }];
    }

    public static IEnumerable<BrandFamily> Families =>
    [
        new("EWEADN mouse", Takes, Ways) { Kind = _ => DeviceKind.Mouse, Prefix = "eweadn" },
    ];
}
