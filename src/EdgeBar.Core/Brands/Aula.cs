namespace EdgeBar.Core;

//   first). From OpenMouse's AULA SC380 Pro module (AGPL; facts only, from AULA's utility, verified on a receiver on
//   percent at 18. From vigil-watt's AulaL9Codec (MIT; reported by a contributor; only the 0xFFA8 collection answers) and,
//   for the usage, MouseDock's AULA FFA8 family (MIT). The SC800 Max on its receiver 38A6:28E9 takes the same read: AULA's
//   upstream-protocols.md, AGPL; facts only; not measured). Its boot id 28ED is never sent to.
[BrandFamilies]
public static class AulaMice
{
    public const int Sc380Vendor = 0x258A, Sc380Receiver = 0x0138, L9Vendor = 0x38A6, L9Receiver = 0x28FD, Sc800MaxReceiver = 0x28E9;
    public const int Vendor = 0x38A6;

    public static readonly (string Name, int Cable, int Receiver)[] Models =
    [
        ("AULA L9", 0x28F7, 0x28F9), ("AULA L9 Ultra", 0x28FB, 0x28FD), ("AULA L9 Ultra+", 0x2F1E, 0x28FD),
        ("AULA SC800 Max", 0x2EE0, 0x28E9), ("AULA SC880 Max", 0x28E7, 0x28F9), ("AULA SC880 Ultra", 0x28FF, 0x28F9),
        ("AULA X5", 0x2F20, 0x28F9), ("AULA X5 MAX", 0x28E8, 0x28F9), ("AULA X5 Ultra", 0x2F08, 0x28F9), ("AULA X5 mini", 0x2F10, -1),
        ("AULA L5 Ultra", 0x2F0C, 0x28F9), ("AULA X6 MAX", 0x2F0A, 0x28F9), ("AULA X7 MAX", 0x2F0E, 0x28F9), ("AULA X9 Ultra", 0x2F14, 0x28F9),
        ("AULA V3 MAX", 0x2F18, 0x28F9), ("AULA V5 Ultra", 0x2EF8, 0x28F9), ("AULA V5 MAX", 0x2EFA, 0x28F9),
        ("AULA V9 Ultra", 0x2EF2, 0x28F9), ("AULA V9 Ultra+", 0x2EEE, 0x28F9),
        ("AULA SC900 V2", 0x2EFC, 0x28F9), ("AULA SC900 V2 Pro", 0x2EFE, 0x28F9), ("AULA SC900 V2 Ultra", 0x2EF4, 0x28F9),
        ("AULA SC900 V2 Master", 0x2EF6, 0x28F9),
        ("AULA GT330B MAX", 0x2EEC, 0x28F9), ("AULA GT330B Ultra", 0x2F12, 0x28F9), ("AULA GT340B MAX", 0x2EF0, 0x28F9),
        ("AULA GT340B Ultra", 0x2F16, 0x28F9),
        ("AULA M9 Pro Ultra", 0x2EE2, 0x2EE4), ("AULA M9 Pro Max", 0x2EE6, 0x2EE4), ("AULA GT310 Ultra", 0x2EE8, 0x2EE4), ("AULA GT310 MAX", 0x2EEA, 0x2EE4),
        ("G508 Mouse", 0x2F00, 0x2F04), ("G298 Mouse", 0x2F02, 0x2F04),
        ("SI-A01 Mouse", 0x2F06, 0x28F9), ("SI-A05 Mouse", 0x28EA, 0x28F9), ("SI-A15", 0x2F1C, -1), ("SI-A15 Ultra", 0x2F22, -1),
    ];
    public static readonly HashSet<int> Receivers = [0x28E9, 0x28F9, 0x28FD, 0x2EE4, 0x2F04, 0x2F1A];
    public static readonly HashSet<int> BootIds =
    [
        0x28EB, 0x28EC, 0x28ED, 0x28EE, 0x28F8, 0x28FA, 0x28FC, 0x28FE, 0x2900, 0x2EE1, 0x2EE3, 0x2EE5, 0x2EE7, 0x2EE9, 0x2EEB, 0x2EED,
        0x2EEF, 0x2EF1, 0x2EF3, 0x2EF5, 0x2EF7, 0x2EF9, 0x2EFB, 0x2EFD, 0x2EFF, 0x2F01, 0x2F03, 0x2F05, 0x2F07, 0x2F09, 0x2F0B, 0x2F0D,
        0x2F0F, 0x2F11, 0x2F13, 0x2F15, 0x2F17, 0x2F19, 0x2F1B, 0x2F1D, 0x2F1F, 0x2F21, 0x2F23,
    ];
    public const string MouseFallback = "AULA Mouse";
    public static readonly (int Vendor, int Product, string Name)[] Kin =
        [(0x384C, 0x1258, "V3 Ultra B"), (0x384C, 0x2262, "V3 Ultra B"), (0x1A86, 0x00BB, "6011 Receiver"), (0x1A86, 0x00BA, "6011 Mouse")];
    private static bool IsKin(HidShape shape)
        => Kin.Any(k => k.Vendor == shape.Vendor && k.Product == shape.Product && k.Name.Equals(shape.Name.Trim(), StringComparison.OrdinalIgnoreCase));

    public const int Neos75DongleVendor = 0x6D66, Neos75Dongle = 0x8572, Neos75CableVendor = 0x1EA7, Neos75Cable = 0x4884;
    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        int crc = 0xFFFF;
        foreach (byte b in data)
        {
            crc ^= b << 8;
            for (int i = 0; i < 8; i++) crc = (crc & 0x8000) != 0 ? (crc << 1 ^ 0x1021) & 0xFFFF : crc << 1 & 0xFFFF;
        }
        return (ushort)crc;
    }
    public static byte[] Neos75Request()
    {
        var frame = BrandFamilies.Frame(33, 0x00, 0x51, 0x16);
        ushort crc = Crc16(frame.AsSpan(1, 32));
        frame[7] = (byte)crc; frame[8] = (byte)(crc >> 8);
        return frame;
    }
    public static BatteryRead? Neos75(byte[] r)
        => r.Length >= 32 && r[0] == 0x51 && r[1] == 0x16 && r[2] == 0x00 && r[5] >= 1 && r[8] is > 0 and <= 100 && r[9] <= 2 ? new(r[8], r[9] is 1 or 2) : null;
    private static bool Neos75Collection(HidShape s)
        => MouseShapes.Collection(s, 0xFF60, 0x61) && s.OutputLength >= 33 && s.InputLength >= 33 && (s.OutputIds.Count == 0 || s.OutputIds.Contains(0x00))
            && (s.Vendor == Neos75DongleVendor && s.Product == Neos75Dongle && s.Name.Contains("Neos75", StringComparison.OrdinalIgnoreCase)
                || s.Vendor == Neos75CableVendor && s.Product == Neos75Cable && s.Name.Trim().Equals("AULA-Neos75", StringComparison.OrdinalIgnoreCase));

    public static byte[] IdentifyRequest() => BrandFamilies.Frame(3, 0x0B, 0xA0, 0x00);
    public static string? MouseModel(byte[] r)
    {
        if (r.Length < 8 || r[0] is not (0x0A or 0x0B) || r[1] != 0xA0 || r[3] != 0x00) return null;
        int vendor = r[4] | r[5] << 8, product = r[6] | r[7] << 8;
        if (vendor != Vendor || product == 0) return null;
        return Models.FirstOrDefault(m => m.Cable == product).Name ?? "";
    }
    public static string? CableName(int product) => Models.FirstOrDefault(m => m.Cable == product).Name;

    public static IEnumerable<(int Receiver, int Cable)> Twins => Models.Where(m => m.Receiver >= 0).Select(m => (m.Receiver, m.Cable));

    public static byte[] Sc380Request()
    {
        var frame = BrandFamilies.Frame(8, 0x09, 0x00, 0x09, 0x01, 0x01, 0x00, 0x01, 0x00);
        int sum = 0;
        for (int i = 2; i < frame.Length; i++) sum += frame[i];
        frame[1] = (byte)sum;
        return frame;
    }
    public static BatteryRead? Sc380(byte[] r)
        => r.Length >= 9 && r[0] == 0x09 && r[2] == 0x09 && r[3] == 0x01 && r[4] == 0x01 && r[5] == 0x00 && r[6] == 0x01 && r[7] == 0x00
            && r[8] is > 0 and <= 100 ? new(r[8]) : null;

    public static BatteryRead? AulaA9(byte[] r)
    {
        if (r.Length < 4 || r[0] != 0x55 || r[1] != 0x65 || r[3] == 0x00) return null;
        if (r[3] == 0x1A) return new(null, Asleep: true);
        return r[2] is > 0 and <= 100 ? new(r[2], r[3] is 0x03 or 0x04) : null;
    }

    public static byte[] L9Request() => BrandFamilies.Frame(2, 0x0B, 0x81);
    public static BatteryRead? L9(byte[] r)
        => r.Length >= 19 && r[0] == 0x0A && r[1] == 0x81 && r[17] <= 1 && r[18] is > 0 and <= 100 ? new(r[18], r[17] == 1) : null;

    private static bool Sc380Collection(HidShape shape) => shape.Vendor == Sc380Vendor && (shape.Product == Sc380Receiver || shape.Product == 0x0136 && shape.FeatureLength == 520)
        && MouseShapes.Collection(shape, 0xFF02, 0x02) && shape.FeatureLength >= 9;
    private static bool L9Collection(HidShape shape) => (shape.Vendor == Vendor && !BootIds.Contains(shape.Product)
            && !shape.Name.Contains("boot", StringComparison.OrdinalIgnoreCase) || IsKin(shape))
        && MouseShapes.Collection(shape, 0xFFA8, 0x02) && shape.InputLength >= 19 && shape.OutputLength >= 3;
    private static bool SharedReceiver(HidShape shape) => shape.Vendor == Vendor && shape.Product != Sc800MaxReceiver
        && (Receivers.Contains(shape.Product) || CableName(shape.Product) is null
            && (shape.Name.Contains("Receiver", StringComparison.OrdinalIgnoreCase) || shape.Name.Contains("Dongle", StringComparison.OrdinalIgnoreCase)));
    private static string? MouseName(HidShape shape) => shape.Vendor != Vendor && shape.Vendor != Sc380Vendor ? null : shape.Product switch
    {
        Sc380Receiver or 0x0136 when shape.Vendor == Sc380Vendor => "AULA SC380 Pro",
        Sc800MaxReceiver => "AULA SC800 Max",
        L9Receiver => "AULA L9 Ultra",
        _ when SharedReceiver(shape) => MouseFallback,
        _ => CableName(shape.Product),
    };

    public static IEnumerable<BrandFamily> Families =>
    [
        new("AULA mouse", shape => Sc380Collection(shape) || L9Collection(shape), shape => Sc380Collection(shape)
            ? [new BrandWay("aula.sc380", WayTransport.Feature, Sc380Request(), Sc380)]
            : [new BrandWay("aula.l9", WayTransport.Output, L9Request(), L9)
                { TimeoutMs = 600, Identify = SharedReceiver(shape) ? IdentifyRequest() : null, Identity = SharedReceiver(shape) ? MouseModel : null }])
        {
            Kind = _ => DeviceKind.Mouse, Prefix = "aula-mouse", DisplayName = MouseName,
        },
        new("AULA Neos75", Neos75Collection, _ => [new BrandWay("aula.neos75", WayTransport.Output, Neos75Request(), Neos75) { TimeoutMs = 800, StripZero = true }])
        { Kind = _ => DeviceKind.Keyboard, Prefix = "aula-keyboard", DisplayName = _ => "AULA Neos75" },
        new("AULA headset", shape => shape.Vendor == L9Vendor && shape.Product == 0x001D && HeadsetPages.Is(shape, 0xFF90) && shape.Usage == 0x0001
                && shape.InputLength >= 4 && shape.OutputLength >= 64
                && shape.Name.Trim() is var name && (name.Equals("AULA-A9", StringComparison.OrdinalIgnoreCase) || name.Equals("AULA-A9 PC", StringComparison.OrdinalIgnoreCase)),
            _ => [new BrandWay("aula.a9", WayTransport.Output, BrandFamilies.Frame(64, 0x55, 0x65, 0x00), AulaA9) { TimeoutMs = 1000, Undeclared = true }])
        { Kind = _ => DeviceKind.Headphones, Prefix = "aula-headset", DisplayName = _ => "AULA A9" },
    ];
}
