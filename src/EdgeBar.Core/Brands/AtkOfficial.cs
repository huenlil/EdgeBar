namespace EdgeBar.Core;

[BrandFamilies]
public static class AtkOfficial
{
    public const int AtkVendor = 0x373B, VgnVendor = 0x391D;

    public static readonly int[] HfdProducts = [0x111F, 0x114E, 0x1152, 0x111E, 0x114D, 0x1151, 0x1231];
    public static byte[] HfdRequest() => BrandFamilies.Frame(33, 0x00, 0x02, 0x96, 0x24);
    public static BatteryRead? HfdBattery(byte[] r)
        => r.Length >= 6 && r[0] == 0x00 && r[1] == 0x02 && r[2] == 0x96 && r[3] == 0x24 && r[4] is > 0 and <= 100 ? new(r[4], r[5] != 0) : null;

    public static readonly (int Vendor, int Product)[] BytechReceivers =
        [(AtkVendor, 0x1242), (AtkVendor, 0x1244), (AtkVendor, 0x124B), (AtkVendor, 0x1255),
         (VgnVendor, 0x2A03), (VgnVendor, 0x2A04), (VgnVendor, 0x2A0A), (VgnVendor, 0x2A06), (VgnVendor, 0x2A08),
         (VgnVendor, 0x200B), (VgnVendor, 0x200C), (VgnVendor, 0x201C), (VgnVendor, 0x2015), (VgnVendor, 0x2018)];
    public static byte[] BytechRequest(byte reportId, byte seed)
    {
        var frame = BrandFamilies.Frame(64, reportId, 0x87, 0x00, 0x00, 0x01, 0x00, 0x00);
        int sum = seed; for (int i = 1; i < 63; i++) sum += frame[i];
        frame[63] = (byte)(0xFF - sum % 256);
        return frame;
    }
    public static BatteryRead? BytechBattery(byte[] r)
        => r.Length >= 9 && r[1] == 0x87 && r[7] is > 0 and <= 100 ? new(r[7], (r[8] & 0xF0) != 0) : null;

    public static readonly int[] NearlinkProducts = [0x108B, 0x108C, 0x1156, 0x1179, 0x11B5];
    public static byte[] NearlinkRequest(byte reportId) => BrandFamilies.Frame(64, reportId, 0x00, 0x00, 0x1A);
    public static BatteryRead? NearlinkBattery(byte[] r)
        => r.Length >= 10 && r[0] is 0x04 or 0x05 && r[3] == 0x1A && r[8] is > 0 and <= 100 ? new(r[8], r[9] != 0) : null;

    public static readonly int[] YogoProducts = [0x1200, 0x11FF, 0x119C, 0x119B];
    public const byte YogoStart = 0x10, YogoPower = 0x30, YogoStartSequence = 0x01, YogoPowerSequence = 0x02;
    public static byte[] YogoFrame(byte command, byte sequence, int outputLength)
        => BrandFamilies.Frame(outputLength >= 65 ? 65 : 33, 0x00, 0xAA, command, 0x00, 0x00, 0x00, sequence, 0x00);
    public static BatteryRead? YogoBattery(byte[] r)
        => r.Length >= 10 && r[0] == 0xAA && r[2] != 0xFF && r[5] == YogoPowerSequence && r[6] == 0x00 && r[8] is > 0 and <= 100
            ? new(r[8], r[9] == 2) : null;

    public static readonly int[] HechiProducts = [0x1147, 0x1148, 0x1196];
    public static byte[] HechiRequest() => BrandFamilies.Frame(64, 0x0B, 0x13);
    public static BatteryRead? HechiBattery(byte[] r) => Hechi(r, receiver: true);
    public static BatteryRead? HechiCableBattery(byte[] r) => Hechi(r, receiver: false);
    private static BatteryRead? Hechi(byte[] r, bool receiver)
    {
        if (r.Length < 21 || r[0] != 0x0B || r[1] != 0x13 || r[2] == 0 || r[3] == 0xFF) return null;
        if (receiver && r[20] != 1) return new(null, Asleep: true);
        return r[18] is > 0 and <= 100 ? new(r[18], r[17] == 1) : null;
    }

    private static bool Hfd(HidShape s) => s.Vendor == AtkVendor && HfdProducts.Contains(s.Product) && MouseShapes.Collection(s, 0xFF60, 0x61) && s.OutputLength >= 6;
    private static bool Bytech(HidShape s) => BytechReceivers.Contains((s.Vendor, s.Product)) && MouseShapes.Collection(s, 0xFF60, 0x61) && s.OutputLength >= 64;
    private static bool Nearlink(HidShape s) => s.Vendor == AtkVendor && NearlinkProducts.Contains(s.Product) && MouseShapes.Collection(s, 0xFFB2, 0x01) && s.OutputLength >= 10;
    private static bool Yogo(HidShape s) => s.Vendor == AtkVendor && YogoProducts.Contains(s.Product) && MouseShapes.Collection(s, 0xFF60, 0x61)
        && s.OutputLength is 33 or 65 && s.InputLength >= 11;
    private static bool Hechi(HidShape s) => s.Vendor == AtkVendor && HechiProducts.Contains(s.Product) && MouseShapes.Collection(s, 0xFFA0, 0x02) && s.OutputLength >= 21;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("ATK HFD keyboard", Hfd, _ => [new BrandWay("atk.hfd", WayTransport.Output, HfdRequest(), HfdBattery) { TimeoutMs = 600 }])
        { Kind = _ => DeviceKind.Keyboard, Prefix = "atkkb" },
        new("Bytech keyboard", Bytech, s => s.OutputIds.Where(id => id != 0).Order().Take(1)
            .Select(id => new BrandWay("bytech.battery", WayTransport.Output, BytechRequest(id, id), BytechBattery) { TimeoutMs = 600 }).ToList())
        { Kind = _ => DeviceKind.Keyboard, Prefix = "bytech" },
        new("ATK Nearlink mouse", Nearlink, s => s.OutputIds.Contains(0x05)
            ? [new BrandWay("atk.nearlink", WayTransport.Output, NearlinkRequest(0x05), NearlinkBattery) { TimeoutMs = 600 }]
            : [new BrandWay("atk.nearlink-cable", WayTransport.Output, NearlinkRequest(0x04), NearlinkBattery) { TimeoutMs = 600 }])
        { Kind = _ => DeviceKind.Mouse, Prefix = "atk" },
        new("ATK Evision V2 keyboard", Yogo, s =>
        [
            new BrandWay("atk.evision-v2", WayTransport.Output, YogoFrame(YogoPower, YogoPowerSequence, s.OutputLength), YogoBattery)
            {
                Before = [YogoFrame(YogoStart, YogoStartSequence, s.OutputLength)], GapMs = 50, TimeoutMs = 1500, StripZero = true,
            },
        ])
        { Kind = _ => DeviceKind.Keyboard, Prefix = "atkkb" },
        new("ATK HECHI mouse", Hechi, s => [new BrandWay("atk.hechi", WayTransport.Output, HechiRequest(), s.Product == 0x1147 ? HechiCableBattery : HechiBattery) { TimeoutMs = 800 }])
        { Kind = _ => DeviceKind.Mouse, Prefix = "atk" },
    ];
}
