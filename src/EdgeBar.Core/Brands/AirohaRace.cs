namespace EdgeBar.Core;

// battery command and the refusal), HaloBattery's audeze.py and skullcandy.py (MIT; measured on Windows on a Maxwell dongle
// headroom_race.py (MIT; the recipient byte and the falling run, on a Crusher PLYR 720 on Linux) and vigil-watt's
// docs/hardware/akg.md (MIT; an N9 Hybrid on Windows answering 50 % and 100 %).
[BrandFamilies]
public static class AirohaRace
{
    public const int Audeze = 0x3329, Harman = 0x0ECB, Skullcandy = 0x34F0;
    public const int Maxwell = 0x4B19, MaxwellXbox = 0x4B18, MaxwellCable = 0x4B1A, Maxwell2 = 0x4B29, Maxwell2Xbox = 0x4B28;
    public const int AkgN9 = 0x20D9, Plyr = 0x3210, CrusherPlyr = 0x5310;
    public const byte ReplyId = 0x07;
    private const int ReportLength = 62;

    public static byte[] Request() => BrandFamilies.Frame(ReportLength, 0x06, 0x07, 0x80, 0x05, 0x5A, 0x03, 0x00, 0xD6, 0x0C, 0x00);

    private static readonly byte[] Result = [0x05, 0x5D, 0x05, 0x00, 0xD6, 0x0C, 0x00, 0x00];
    private static readonly byte[] Ack = [0x05, 0x5B, 0x03, 0x00, 0xD6, 0x0C];
    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length < 3 || r[0] != ReplyId || r[2] != 0x80) return null;
        int length = r[1];
        if (length < Result.Length + 1 || length > ReportLength - 3 || 3 + length > r.Length) return null;
        var valid = r.AsSpan(3, length);
        int ack = valid.LastIndexOf(Ack);
        if (ack >= 0)
        {
            if (ack + Ack.Length < valid.Length && valid[ack + Ack.Length] != 0x00) return null;
            valid = valid[(ack + Ack.Length)..];
        }
        int at = valid.LastIndexOf(Result);
        if (at < 0 || at + Result.Length >= valid.Length) return null;
        int percent = valid[at + Result.Length];
        return percent is > 0 and <= 100 ? new(percent) : null;
    }
    public static BatteryRead? CableBattery(byte[] r) => Battery(r) is { } read ? read with { Charging = true } : null;

    private static bool Page(HidShape s, bool measured) => measured ? s.UsagePage == 0xFF13 : HeadsetPages.Is(s, 0xFF13);
    private static bool Collection(HidShape s, bool measured)
        => Page(s, measured) && s.Usage == 0x0001 && s.InputLength >= ReportLength && s.OutputLength >= ReportLength;

    public static bool TakesAudeze(HidShape s) => s.Vendor == Audeze && s.Product switch
    {
        Maxwell or MaxwellXbox or MaxwellCable => Collection(s, measured: true),
        Maxwell2 or Maxwell2Xbox => Collection(s, measured: false),
        _ => false
    };
    public static bool TakesAkg(HidShape s) => s.Vendor == Harman && s.Product == AkgN9 && Collection(s, measured: true) && s.Interface is 3 or -1;
    public static bool TakesSkullcandy(HidShape s) => s.Vendor == Skullcandy && s.Product switch
    {
        Plyr => Collection(s, measured: true),
        CrusherPlyr => Collection(s, measured: false),
        _ => false
    };

    public static bool NoHeadset(HidShape s) => s.Product != MaxwellCable && s.Name.Trim().EndsWith("Dongle", StringComparison.OrdinalIgnoreCase);

    private static BrandWay Way(string name, Func<byte[], BatteryRead?>? parse = null)
        => new(name, WayTransport.OutputGetInput, Request(), parse ?? Battery) { ReplyId = ReplyId, GapMs = 50, TimeoutMs = 1000 };

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Audeze", TakesAudeze, s => NoHeadset(s) ? [] : [Way("audeze.race", s.Product == MaxwellCable ? CableBattery : null)])
        {
            Kind = _ => DeviceKind.Headphones, Prefix = "audeze",
            DisplayName = s => s.Product is Maxwell2 or Maxwell2Xbox ? "Audeze Maxwell 2" : "Audeze Maxwell"
        },
        new("AKG", TakesAkg, _ => [Way("akg.race")]) { Kind = _ => DeviceKind.Headphones, Prefix = "akg", DisplayName = _ => "AKG N9 Hybrid" },
        new("Skullcandy", TakesSkullcandy, _ => [Way("skullcandy.race")])
        {
            Kind = _ => DeviceKind.Headphones, Prefix = "skullcandy",
            DisplayName = s => s.Product == CrusherPlyr ? "Skullcandy Crusher PLYR 720" : "Skullcandy PLYR"
        },
    ];
}
