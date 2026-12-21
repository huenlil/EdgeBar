namespace EdgeBar.Core;

// usage and the lengths as wushuai0802/myfinder-device-battery's atk_headset.py has them, AGPL, facts only): output report
// ATKN9V2UltimateProvider.cs (MIT; checked on the dongle against ATK HUB: 55 65 64 02 02 00 00 04 ..., 100 %). FIFINE's HT6
[BrandFamilies]
public static class AtkHeadsets
{
    public const int Vendor = 0x373B, N9V2Ultimate = 0x1262;

    public static byte[] Request() => BrandFamilies.Frame(4, 0x55, 0x65, 0x01, 0x00);

    public static readonly (int Product, string Name)[] SerialProducts =
        [(0x11CB, "ATK N9 Pro"), (0x11CA, "ATK N9 Pro"), (0x1204, "ATK N9 Ultra"), (0x1203, "ATK N9 Ultra")];
    public const int SerialBaud = 9600, SerialPacket = 64;
    public static byte[] SerialRequest() => BrandFamilies.Frame(SerialPacket, 0x02, 0x00, 0x03);
    public static BatteryRead? SerialBattery(byte[] r)
    {
        if (r.Length < 5 || r[0] < 2 || r[1] != 0x00 || r[2] != 0x03) return null;
        int level = r[4] & 0x7F;
        return level is > 0 and <= 100 ? new(level, (r[4] & 0x80) != 0) : null;
    }

    public const int InputMin = 22, InputMax = 64;
    public static BatteryRead? StateBattery(byte[] r)
    {
        if (r.Length is < InputMin or > InputMax || r[0] != 0x55) return null;
        if (r[1] == 0x0A) return r[2] == 0x01 ? new(null, Asleep: true) : null;
        if (r[1] != 0x65) return null;
        if (r[3] == 0x1A) return new(null, Asleep: true);
        return r[3] is 0x02 or 0x03 or 0x04 && r[2] <= 100 ? new(r[2], r[3] == 0x03) : null;
    }

    private static readonly (int Product, string Name)[] Models =
        [(N9V2Ultimate, "ATK N9 V2 Ultimate"), (0x1261, "ATK N9 V2 Ultimate"),
         (0x12D4, "ATK N9 V2 PRO"), (0x12D3, "ATK N9 V2 PRO"), (0x12D6, "ATK N9 V2 ULTRA"), (0x12D5, "ATK N9 V2 ULTRA")];
    public static string? CableName(int product) => product is 0x1261 or 0x12D3 or 0x12D5 ? Models.First(d => d.Product == product).Name : null;

    private static bool Takes(HidShape s) => s.Vendor == Vendor && Models.Any(d => d.Product == s.Product) && HeadsetPages.Is(s, 0xFF90) && s.Usage == 0x0001
        && s.InputLength is >= InputMin and <= InputMax && s.OutputLength >= 64;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("ATK Headset", Takes, _ => [new BrandWay("atk-headset.state", WayTransport.Output, Request(), StateBattery) { TimeoutMs = 1000, Undeclared = true }])
        { Kind = _ => DeviceKind.Headphones, Prefix = "atk-headset", DisplayName = s => Models.First(d => d.Product == s.Product).Name },
    ];
}
