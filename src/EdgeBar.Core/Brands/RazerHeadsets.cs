namespace EdgeBar.Core;

//   byte is not the battery's, so only the charging state is given. From HaloBattery's blackshark2020.py (MIT; measured on a
//   license stated; facts only) has the same request and answer layout (FF 0F 05 FE 12 04 1F 08 05 03 05 02 0D E0 1E:
//   HaloBattery's blackshark.py (MIT) and vigil-watt's razer-headset.md (MIT, measured on a 0555: 02 0E 50 49 08 CE 92 DE 05
//   answer) or 02 (a notice) at 14, the length at 15, the level at 16 (HaloBattery's barracuda.py, MIT, from a capture of
//   device type of 057D and 0A5B in Synapse's device bundles (OpenSynapse's table of them; AGPL, facts only).
[BrandFamilies]
public static class RazerHeadsets
{
    public const int Vendor = 0x1532;
    public static readonly int[] Status2020 = [0x0528, 0x051C];
    public static readonly int[] Pa = [0x0555, 0x0556, 0x0583];
    public static readonly int[] V3x = [0x057D, 0x0A5B, 0x1021];
    public const int BarracudaPro = 0x053A, KrakenV4 = 0x056C;
    private const byte Battery = 0x21;

    public sealed record MtkModel(int Product, string Name, byte Domain, bool BothPages, bool AskCharging);
    public static readonly MtkModel[] MtkModels =
    [
        new(KrakenV4, "Razer Kraken V4", 0x80, BothPages: false, AskCharging: false),
        new(0x0565, "Razer BlackShark V2 HyperSpeed", 0x80, BothPages: false, AskCharging: true),
        new(0x056E, "Razer BlackShark V2 HyperSpeed", 0x00, BothPages: false, AskCharging: true),
        new(0x0568, "Razer Kraken V4 Pro", 0x80, BothPages: true, AskCharging: true),
        new(0x0567, "Razer Kraken V4 Pro", 0x00, BothPages: true, AskCharging: true),
        new(0x0588, "Razer Kraken Kitty V3 Pro", 0x80, BothPages: true, AskCharging: true),
        new(0x0587, "Razer Kraken Kitty V3 Pro", 0x00, BothPages: true, AskCharging: true),
    ];
    private static MtkModel? FindMtk(int product) => Array.Find(MtkModels, model => model.Product == product);

    public static byte[] StatusRequest() => BrandFamilies.Frame(64, 0xFF, 0x0A, 0x00, 0xFD, 0x04, 0x12, 0xF1, 0x02, 0x05);
    private static readonly byte[] StatusPrefix = [0xFF, 0x0F, 0x05, 0xFE, 0x12, 0x04, 0x1F, 0x08, 0x05];
    private static readonly byte[] StalePrefix = [0xFF, 0x01, 0x00, 0xFE, 0x12, 0x04, 0x1F, 0x08, 0x05];
    public static BatteryRead? StatusBattery(byte[] r)
    {
        if (r.Length < 15 || !r.AsSpan(0, StatusPrefix.Length).SequenceEqual(StatusPrefix)) return null;
        int millivolts = r[12] << 8 | r[13];
        if (millivolts == 0) return new(null, Asleep: true);
        if (r[11] == 0x09) return new(null, Charging: true);
        return r[14] is > 0 and <= 100 ? new(r[14], Accuracy: BatteryAccuracy.Steps) : null;
    }
    public static bool StatusStale(byte[] r) => r.Length >= 15 && r.AsSpan(0, StalePrefix.Length).SequenceEqual(StalePrefix);
    public static Func<byte[], BatteryRead?> StatusReads()
    {
        int stale = 0;
        return r => StatusBattery(r) ?? (StatusStale(r) && ++stale >= 2 ? new BatteryRead(null, Asleep: true) : null);
    }

    public static byte[] PaRemote(bool on) => BrandFamilies.Frame(64, 0x02, 0x80, 0x07, 0x00, 0x00, 0x50, 0x41, 0x0E, 0x00, 0x02, 0xE1, on ? (byte)1 : (byte)0);
    public static byte[] PaQuery(byte command) => BrandFamilies.Frame(64, 0x02, 0x80, 0x08, 0x00, 0x00, 0x50, 0x41, 0x08, 0x00, 0x03, command);
    public static BatteryRead? PaBattery(byte[] r)
        => r.Length >= 16 && r[0] == 0x02 && r[2] == 0x50 && r[3] == 0x49 && r[12] == Battery && r[13] == 0x01 && r[14] >= 1 && r[15] is > 0 and <= 100
            ? new(r[15]) : null;
    public const byte Charge = 0x2A;
    public static bool? PaCharging(byte[] r)
        => r.Length >= 16 && r[0] == 0x02 && r[2] == 0x50 && r[3] == 0x49 && r[12] == Charge && r[13] == 0x01 && r[14] >= 1 ? r[15] != 0 : null;

    public static byte[] BarracudaRemote(bool on) => BrandFamilies.Frame(64, 0x01, 0x80, 0x07, 0x50, 0x41, 0x0E, 0x08, 0x02, 0xE1, on ? (byte)1 : (byte)0);
    public static byte[] BarracudaQuery(byte command) => BrandFamilies.Frame(64, 0x01, 0x80, 0x08, 0x50, 0x41, 0x08, 0x08, 0x03, command);
    public static BatteryRead? BarracudaBattery(byte[] r)
        => r.Length >= 17 && r[0] == 0x01 && r[3] == 0x50 && r[4] == 0x49 && r[13] == Battery && r[14] is 0x01 or 0x02 && r[15] is > 0 and <= 32
            && r[16] is > 0 and <= 100 ? new(r[16]) : null;
    public static bool? BarracudaCharging(byte[] r)
        => r.Length >= 17 && r[0] == 0x01 && r[3] == 0x50 && r[4] == 0x49 && r[13] == Charge && r[14] is 0x01 or 0x02 && r[15] is > 0 and <= 32 ? r[16] != 0 : null;

    private static byte Xor(byte[] frame, int from, int toInclusive)
    {
        byte xor = 0;
        for (int i = from; i <= toInclusive; i++) xor ^= frame[i];
        return xor;
    }

    public static byte[] MtkQuery(byte command, byte domain = 0x80)
    {
        var frame = BrandFamilies.Frame(64, 0x02, 0x00, 0x60, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, domain, command);
        frame[62] = Xor(frame, 0, 61);
        return frame;
    }
    private static bool MtkCheck(byte[] r, byte command, byte domain)
    {
        if (r.Length != 64 || r[0] != 0x02 || r[1] != 0x02 || (r[2] & 0xE0) != 0x60 || r[8] != 0x80
            || (r[9] != domain && !(domain == 0x00 && r[9] == 0x80))
            || r[10] != command || r[11] is not (0x01 or 0x02) || r[12] is < 1 or > 48) return false;
        byte xor1To61 = Xor(r, 1, 61);
        return xor1To61 == r[62] || (byte)(xor1To61 ^ r[0]) == r[62];
    }
    public static BatteryRead? MtkBattery(byte[] r, byte domain = 0x80) => MtkCheck(r, Battery, domain) && r[13] is > 0 and <= 100 ? new(r[13]) : null;
    public static bool? MtkCharging(byte[] r, byte domain = 0x80) => MtkCheck(r, Charge, domain) ? r[13] != 0 : null;
    public static byte[] KrakenQuery(byte command) => MtkQuery(command, 0x80);
    public static BatteryRead? KrakenBattery(byte[] r) => MtkBattery(r, 0x80);

    public static byte[] V3xRequest()
    {
        var frame = BrandFamilies.Frame(64, 0x07, 0x00, 0x03, 0x00, 0x00, 0x00, 0x02, 0x07, 0x80, 0x00);
        frame[62] = Xor(frame, 3, 60);
        return frame;
    }
    public static BatteryRead? V3xBattery(byte[] r)
        => r.Length >= 63 && r[0] == 0x07 && r[6] == 0x02 && r[7] == 0x07 && r[8] == 0x80
            && r[10] is > 0 and <= 100 && Xor(r, 3, 60) == r[62]
            ? new(r[10]) : null;

    private static bool Takes(HidShape s)
    {
        if (s.Vendor != Vendor) return false;
        if (Status2020.Contains(s.Product))
            return (s.Product == 0x0528 ? s.UsagePage == 0xFF00 : HeadsetPages.Is(s, 0xFF00)) && s.Usage == 0x0001 && s.FeatureLength >= 64;
        if (Pa.Contains(s.Product)) return s.UsagePage is 0xFF00 or 0xFF14 && s.Usage == 0x0001 && s.OutputLength >= 64 && s.InputLength >= 64;
        if (s.Product == BarracudaPro) return s.UsagePage == 0xFF00 && s.Usage == 0x0000 && s.OutputLength >= 64 && s.InputLength >= 64;
        if (FindMtk(s.Product) is { } mtk)
            return (mtk.BothPages ? s.UsagePage is 0xFF00 or 0xFF14 : s.UsagePage == 0xFF14)
                && s.Usage == 0x0001 && s.OutputLength >= 64 && s.InputLength >= 64;
        if (V3x.Contains(s.Product)) return UsagePages.Vendor(s.UsagePage) && s.FeatureLength >= 64;
        return false;
    }

    private static IReadOnlyList<BrandWay> Ways(HidShape s)
    {
        if (Status2020.Contains(s.Product))
            return [new BrandWay("razer-headset.status", WayTransport.Feature, StatusRequest(), StatusReads()) { GapMs = 150, Attempts = 2 }];
        if (Pa.Contains(s.Product))
            return [new BrandWay("razer-headset.pa", WayTransport.Output, PaQuery(Battery), PaBattery)
                { Before = [PaRemote(true), PaRemote(true)], After = [PaRemote(false)], GapMs = 35, TimeoutMs = 700, Then = PaQuery(Charge), Charging = PaCharging }];
        if (s.Product == BarracudaPro)
            return [new BrandWay("razer-headset.barracuda", WayTransport.Output, BarracudaQuery(Battery), BarracudaBattery)
                { Before = [BarracudaRemote(true)], After = [BarracudaRemote(false)], GapMs = 50, TimeoutMs = 900, Then = BarracudaQuery(Charge), Charging = BarracudaCharging }];
        if (FindMtk(s.Product) is { } mtk)
            return [new BrandWay("razer-headset.kraken", WayTransport.Output, MtkQuery(Battery, mtk.Domain), r => MtkBattery(r, mtk.Domain))
                {
                    TimeoutMs = 1000,
                    Then = mtk.AskCharging ? MtkQuery(Charge, mtk.Domain) : null,
                    Charging = mtk.AskCharging ? r => MtkCharging(r, mtk.Domain) : null,
                }];
        if (V3x.Contains(s.Product))
            return [new BrandWay("razer-headset.v3x", WayTransport.Feature, V3xRequest(), V3xBattery) { GapMs = 50, Attempts = 2, FeatureLength = 64 }];
        return [];
    }

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Razer Headset", Takes, Ways)
        {
            Kind = _ => DeviceKind.Headphones,
            Prefix = "razer-headset",
            DisplayName = s => FindMtk(s.Product)?.Name ?? (V3x.Contains(s.Product) ? "Razer BlackShark V3 X HyperSpeed" : null),
        },
    ];
}
