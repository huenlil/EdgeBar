namespace EdgeBar.Core;

[BrandFamilies]
public static class Epos
{
    public const int Vendor = 0x1395, ReportLength = 107;
    public const ushort Device = 0x0001, Headset = 0x0005;

    private enum Link { Dongle, Cable, Either }
    private static readonly (int Product, string? Name, Link Link)[] Products =
    [
        (0x0303, "EPOS H3PRO Hybrid", Link.Dongle), (0x0101, "EPOS H3PRO Hybrid", Link.Cable),
        (0x0089, "Sennheiser GSP 670", Link.Dongle), (0x0300, "EPOS GSP 670", Link.Dongle), (0x008A, "EPOS GSP 670", Link.Cable),
        (0x0301, null, Link.Dongle), (0x009E, "EPOS GTW 270 Hybrid", Link.Either), (0x0102, "EPOS H3 Hybrid", Link.Either),
    ];
    private static readonly int[] InSteps = [0x0303, 0x0101];

    public static byte Crc8(ReadOnlySpan<byte> data)
    {
        byte crc = 0xFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 0x80) != 0 ? (byte)((crc << 1) ^ 0x07) : (byte)(crc << 1);
        }
        return crc;
    }

    public static byte[] Request(ushort target)
    {
        byte[] payload = [0x12, 0x00, 0x03, 0x00];
        var frame = BrandFamilies.Frame(ReportLength, 0x01, 0xEB, 0xFE, 0x01, 0x00, 0x04, 0x00, (byte)target, (byte)(target >> 8),
            (byte)payload.Length, 0x00, Crc8(payload), 0x00);
        payload.CopyTo(frame, 13);
        return frame;
    }

    public static Func<byte[], BatteryRead?> Battery(ushort target, bool steps = false) => r =>
    {
        if (r.Length < 13 || r[0] != 0x01 || r[1] != 0xEB || r[2] != 0xFE) return null;
        int Word(int at) => r[at] | r[at + 1] << 8;
        int length = Word(9);
        if (length < 4 || length % 2 != 0 || 13 + length > r.Length || Word(11) != Crc8(r.AsSpan(13, length))) return null;
        if (Word(13) != 0x12 || Word(15) != 0x03) return null;
        int from = Word(7);
        if (target == Headset && from == Device) return new(null, Asleep: true);
        if (from != target - 1 || length != 6 || Word(17) > 100) return null;
        return new(Word(17), Accuracy: steps ? BatteryAccuracy.Steps : BatteryAccuracy.Exact);
    };

    private static bool Takes(HidShape s) => s.Vendor == Vendor && Products.Any(p => p.Product == s.Product)
        && (HeadsetPages.Is(s, 0xFFFF) || HeadsetPages.Is(s, 0xFFCD) || HeadsetPages.Vendor(s)) && s.Usage == 0x0001
        && s.OutputLength == ReportLength && s.InputLength >= 19;

    private static IReadOnlyList<BrandWay> Ways(HidShape s)
    {
        bool steps = InSteps.Contains(s.Product);
        BrandWay headset = new("epos.headset", WayTransport.Output, Request(Headset), Battery(Headset, steps)) { TimeoutMs = 1000 },
            device = new("epos.device", WayTransport.Output, Request(Device), Battery(Device, steps)) { TimeoutMs = 1000 };
        return Products.First(p => p.Product == s.Product).Link switch
        {
            Link.Dongle => [headset],
            Link.Cable => [device],
            _ => [headset with { ProbeOnAsleep = true }, device],
        };
    }

    public static IEnumerable<BrandFamily> Families =>
    [
        new("EPOS", Takes, Ways)
        { Kind = _ => DeviceKind.Headphones, Prefix = "epos", DisplayName = s => Products.FirstOrDefault(p => p.Product == s.Product).Name },
    ];

    public static readonly (int Product, string Name)[] SerialProducts = [(0x009A, "Sennheiser GSP 370"), (0x00AB, "EPOS GSP 370")];
    public const int SerialBaud = 921600, SerialSettleMs = 500;
    public static byte[] SerialRequest() => [0x01, 0x9C, 0xFC, 0x00];

    public static BatteryRead? SerialBattery(ReadOnlySpan<byte> received, out bool whole)
    {
        whole = false;
        for (int i = 0; i + 6 < received.Length; i++)
        {
            if (received[i] != 0x04 || received[i + 1] != 0x0E || received[i + 3] != 0x01 || received[i + 4] != 0x9C || received[i + 5] != 0xFC) continue;
            int length = received[i + 2];
            if (length < 4 || i + 3 + length > received.Length) return null;
            whole = true;
            byte status = received[i + 6];
            if (status == 0x0C) return new(null, Asleep: true);
            return status == 0x00 && length == 5 && received[i + 7] <= 100 ? new(received[i + 7]) : null;
        }
        return null;
    }
}
