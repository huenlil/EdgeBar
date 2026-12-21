namespace EdgeBar.Core;

//   V3 for PlayStation (101E, 101F): OpenSynapse's table of Synapse's device bundles (AGPL; facts only), where each cable's
// is no reading. From HaloBattery's blackshark_v3.py (MIT; after a Synapse capture of this dongle on Windows showing 97 %,
[BrandFamilies]
public static class RazerBlackSharkV3
{
    public const int Vendor = 0x1532;
    public const byte Battery = 0x21, Charging = 0x2A, Init = 0x02;
    private const byte Dongled = 0x80, Wired = 0x00;

    public sealed record Model(string Name, int Dongle, int Cable);
    public static readonly Model[] Models =
    [
        new("Razer BlackShark V3", 0x057A, 0x0579),
        new("Razer BlackShark V3 Pro", 0x0577, 0x0576),
        new("Razer BlackShark V3 Pro for PlayStation", 0x101B, 0x101C),
        new("Razer BlackShark V3 Pro for Xbox", 0x0A55, 0x0A4E),
        new("Razer BlackShark V3 for PlayStation", 0x101E, 0x101F),
        new("Razer BlackShark V3 for Xbox", 0x0A58, 0x0A51),
    ];
    public static IEnumerable<int> Products => Models.SelectMany(model => new[] { model.Dongle, model.Cable });
    private static Model? Find(int product) => Array.Find(Models, model => model.Dongle == product || model.Cable == product);
    private static bool IsCable(int product) => Models.Any(model => model.Cable == product);

    public static byte[] Frame(byte command, byte transport = Dongled)
    {
        var frame = BrandFamilies.Frame(64, 0x02, 0x00, 0x60, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, transport, command);
        byte xor = 0;
        for (int i = 0; i < 62; i++) xor ^= frame[i];
        frame[62] = xor;
        return frame;
    }

    public static BatteryRead? Level(byte[] r)
    {
        if (r.Length < 63 || r[0] != 0x02 || r[1] != 0x02 || r[2] != 0x60 || r[10] != Battery || r[11] is not (0x01 or 0x02) || r[12] < 1) return null;
        byte xor = 0;
        for (int i = 1; i < 62; i++) xor ^= r[i];
        return (xor == r[62] || (byte)(xor ^ r[0]) == r[62]) && r[13] is > 0 and <= 100 ? new(r[13]) : null;
    }

    private static bool Takes(HidShape s) => s.Vendor == Vendor && Find(s.Product) is not null && s.UsagePage == 0xFF14 && s.Usage == 0x0001
        && s.Interface is 5 or -1 && s.OutputLength >= 64 && s.InputLength >= 64;

    private static BrandWay DongleRead() => new("blackshark-v3.battery", WayTransport.Output, Frame(Battery), Level)
    {
        Before = [Frame(Init, Wired), Frame(Charging, Wired), Frame(Charging)], GapMs = 50, TimeoutMs = 1000, Attempts = 1, MinIntervalMs = 300_000
    };
    private static BrandWay CableRead() => new("blackshark-v3.cable", WayTransport.Output, Frame(Battery, Wired), Level)
    {
        GapMs = 50, TimeoutMs = 1000, Attempts = 1, MinIntervalMs = 300_000
    };

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Razer BlackShark V3", Takes, s => IsCable(s.Product) ? [CableRead(), DongleRead()] : [DongleRead()])
        { Kind = _ => DeviceKind.Headphones, Prefix = "razer-headset", DisplayName = s => Find(s.Product)?.Name },
    ];
}
