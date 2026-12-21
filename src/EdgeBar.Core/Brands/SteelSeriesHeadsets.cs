namespace EdgeBar.Core;

//   myfinder-device-battery's steelseries.py (AGPL; facts only, after HeadsetControl's steelseries_arctis_pro_wireless); the
// steelseries_elite.py (MIT) for the B0 echo every answer starts with and the Elite (measured: 01 b0 00 00 01 00 1f 64 ...,
[BrandFamilies]
public static class SteelSeriesHeadsets
{
    public const int Vendor = 0x1038;
    public enum Exchange { Arctis1, Arctis7Plus, Nova5, GameBuds, Elite, Omni, ProWireless }

    public static Exchange? Find(int product) => product switch
    {
        0x12B3 or 0x12B6 or 0x12D7 or 0x12D5 => Exchange.Arctis1,
        0x220E or 0x2212 or 0x2216 or 0x2236 => Exchange.Arctis7Plus,
        0x2269 or 0x226D or 0x2232 or 0x2253 => Exchange.Nova5,
        // The GameBuds X (2317) on the GameBuds' exchange: HaloBattery's steelseries.py (MIT), checked against GG on its user's
        0x230A or 0x2317 => Exchange.GameBuds,
        0x2244 => Exchange.Elite,
        0x2290 => Exchange.Omni,
        0x1290 => Exchange.ProWireless,
        _ => null
    };

    public static byte[] Request(Exchange exchange) => exchange switch
    {
        Exchange.Arctis1 => [0x06, 0x12],
        Exchange.Elite or Exchange.Omni => BrandFamilies.Frame(64, 0x01, 0xB0),
        Exchange.ProWireless => BrandFamilies.Frame(31, 0x40, 0xAA),
        _ => [0x00, 0xB0]
    };

    public static Func<byte[], BatteryRead?> Battery(Exchange exchange) => exchange switch
    {
        Exchange.Arctis1 => r => r.Length < 4 || r[0] != 0x06 || r[1] != 0x12 ? null
            : r[2] == 0x01 ? new(null, Asleep: true) : r[3] is > 0 and <= 100 ? new(r[3]) : null,
        Exchange.Arctis7Plus => r => r.Length < 4 || r[0] != 0xB0 ? null
            : r[1] == 0x01 ? new(null, Asleep: true) : r[2] is > 0 and <= 4 ? new(r[2] * 25, r[3] == 0x01, Accuracy: BatteryAccuracy.Steps) : null,
        Exchange.Nova5 => r => r.Length < 5 || r[0] != 0xB0 ? null
            : r[1] == 0x02 ? new(null, Asleep: true) : r[3] is > 0 and <= 100 ? new(r[3], r[4] == 0x01) : null,
        Exchange.GameBuds => GameBudsBattery,
        Exchange.Elite => r => r.Length < 16 || r[0] != 0x01 || r[1] != 0xB0 ? null
            // 0 % then (myfinder-device-battery's steelseries_elite.py, its user's station, #138; AGPL, facts only). The request
            : r[14] == 0x01 || r[6] == 0 && r[14] != 0 ? new(null, Asleep: true) : r[6] is > 0 and <= 100 ? new(r[6], r[15] == 0x02 || r[14] == 0x02) : null,
        Exchange.ProWireless => r => r.Length >= 1 && r[0] <= 4 ? new(r[0] * 25, Accuracy: BatteryAccuracy.Steps) : null,
        _ => r => r.Length < 16 || r[0] != 0x01 || r[1] != 0xB0 ? null
            : r[15] == 0x01 ? new(null, Asleep: true) : r[15] is 0x02 or 0x08 && r[6] is > 0 and <= 100 ? new(r[6], r[15] == 0x02) : null,
    };

    public static byte[] ProWirelessGate() => BrandFamilies.Frame(31, 0x41, 0xAA);
    public static bool? ProWirelessOn(byte[] r) => r.Length < 1 ? null : r[0] switch { 0x04 => true, 0x02 => false, _ => null };

    private static BatteryRead? GameBudsBattery(byte[] r)
    {
        if (r.Length < 7 || r[0] != 0xB0) return null;
        var levels = new List<int>();
        for (int bud = 0; bud < 2; bud++)
            if (r[3 + bud] == 0x03 && r[5 + bud] is > 0 and <= 100) levels.Add(r[5 + bud]);
        if (levels.Count > 0) return new(levels.Min());
        return r[3] is 0x02 or 0x03 && r[4] is 0x02 or 0x03 ? new(null, Asleep: true) : null;
    }

    private static bool Takes(HidShape s)
    {
        if (s.Vendor != Vendor || Find(s.Product) is not { } exchange) return false;
        if (exchange == Exchange.ProWireless) return s.Interface is 0 or -1 && s.UsagePage >= 0xFF00 && s.OutputLength >= 31;
        if (s.Interface is not (3 or -1) || s.OutputLength < 2) return false;
        return exchange == Exchange.Arctis1 ? HeadsetPages.Is(s, 0xFF43) && s.Usage == 0x0202 : HeadsetPages.Is(s, 0xFFC0) && s.Usage == 0x0001;
    }

    private static IReadOnlyList<BrandWay> Ways(HidShape s)
    {
        var exchange = Find(s.Product)!.Value;
        if (exchange == Exchange.ProWireless)
            return [new BrandWay("steelseries-headset.pro-wireless", WayTransport.Output, Request(exchange), Battery(exchange))
                { Gate = ProWirelessGate(), Gated = ProWirelessOn, TimeoutMs = 1000, StripZero = true }];
        string name = exchange switch
        {
            Exchange.Arctis1 => "steelseries-headset.arctis1", Exchange.Elite or Exchange.Omni => "steelseries-headset.status1",
            _ => "steelseries-headset.status"
        };
        return [new BrandWay(name, WayTransport.Output, Request(exchange), Battery(exchange)) { TimeoutMs = 1000, StripZero = exchange is not (Exchange.Arctis1 or Exchange.Elite or Exchange.Omni) }];
    }

    public static IEnumerable<BrandFamily> Families =>
    [
        new("SteelSeries Headset", Takes, Ways)
        { Kind = s => Find(s.Product) == Exchange.GameBuds ? DeviceKind.Earbuds : DeviceKind.Headphones, Prefix = "steelseries-headset" },
    ];
}
