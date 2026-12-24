namespace EdgeBar.Core;

// notes, MIT: the receiver's placeholder while not ready). From oitsukiii/betop-battery (MIT; Kunpeng 20, checked against
// BETOP's own client on Windows 11) and HaloBattery's beitong.py (MIT; KP40D, from a capture of the official client).
// battery report, command or layout (myfinder-device-battery's research/batch4-protocols.md, AGPL; facts only).
[BrandFamilies]
public static class Betop
{
    public const int Vendor = 0x20BC, SecondVendor = 0x20DD;

    private static readonly byte[] Nibbles = [0x0, 0xA, 0x6, 0xF, 0x1, 0xC, 0x2, 0x9, 0xE, 0x3, 0x7, 0xD, 0x4, 0xB, 0x5, 0x8];
    private static readonly byte[] Unscrambled = Inverse();

    private static readonly HashSet<int> ScrambledProducts = [0x5126, 0x5128, 0x5125, 0x5127, 0x5145, 0x5146, 0x5154, 0x5155, 0x515D, 0x515E, 0x5169, 0x516A];
    private static readonly HashSet<int> BothProducts = [0x5125, 0x5127];
    private static readonly HashSet<int> PlainProducts = [0x5158, 0x5159, 0x516F, 0x5170, 0x515B, 0x515C, 0x5163, 0x5164, 0x5165, 0x5166,
        0x5133, 0x5134, 0x5149, 0x514A, 0x5150, 0x5151, 0x5152, 0x5153, 0x512F, 0x5130, 0x515F, 0x5160, 0x516D, 0x516E];

    public static byte Scramble(byte value) => (byte)((Nibbles[value >> 4] << 4) | ((value & 0x0F) ^ 0x08));
    public static byte Unscramble(byte value) => Unscrambled[value];

    private static byte[] Inverse()
    {
        var inverse = new byte[256];
        for (int value = 0; value < 256; value++) inverse[Scramble((byte)value)] = (byte)value;
        return inverse;
    }

    public static bool Scrambles(int product) => ScrambledProducts.Contains(product);
    public const int Kunpeng20Elite = 0x5191;

    public static byte[] Request() => BrandFamilies.Frame(2, 0x02, 0x15);
    public static BatteryRead? Battery(byte[] r)
        => r.Length >= 5 && r[0] == 0x02 && r[1] == 0x15 && r[3] == 0x00 && (r[4] & 0xF0) == 0x50 && r[2] is > 0 and <= 100 ? new(r[2], (r[4] & 0x0F) != 0) : null;

    public static byte[] ScrambledRequest() => BrandFamilies.Frame(2, 0x02, Scramble(0x15));
    public static BatteryRead? ScrambledBattery(byte[] r)
    {
        if (r.Length < 5 || r[0] != 0x02 || Unscramble(r[1]) != 0x15 || Unscramble(r[3]) != 0x00) return null;
        int level = Unscramble(r[2]);
        return level is > 0 and <= 100 ? new(level, (Unscramble(r[4]) & 0x0F) != 0) : null;
    }

    private static readonly BrandWay Plain = new("betop.status", WayTransport.Output, Request(), Battery) { TimeoutMs = 800 };
    private static readonly BrandWay Scrambled = new("betop.status.scrambled", WayTransport.Output, ScrambledRequest(), ScrambledBattery) { TimeoutMs = 800 };

    private static BrandWay BaseInfo(string layout, int levelIndex, bool receiver = false)
    {
        byte[] request = receiver ? [2, 0x90, 0, 0, 0x10] : [2, 0, 0, 0x10];
        return new("betop.base." + layout, WayTransport.Output, request, report =>
        {
            if (report.Length < 9 || !report.AsSpan().StartsWith(request)) return null;
            int level;
            if (levelIndex != 0) level = report[levelIndex];
            else if (report[6] == report[7] || report[7] > 100) level = report[6];
            else if (report[6] > 100) level = report[7];
            else return null;
            return level is > 0 and <= 100 ? new BatteryRead(level) : null;
        }) { TimeoutMs = 800 };
    }

    private static readonly BrandWay Sparta = BaseInfo("sparta", 7);
    private static readonly BrandWay AsuraNs = BaseInfo("asura-ns", 6);
    private static readonly BrandWay AsuraReceiver = BaseInfo("receiver", 7, receiver: true);
    private static readonly BrandWay UnknownBase = BaseInfo("common", 0);

    private static readonly BrandWay Pangu = new("betop.pangu", WayTransport.Output, Request(), r =>
        r.Length >= 5 && r[0] == 2 && r[1] == 0x15 && r[2] is > 0 and <= 100
            ? new BatteryRead(r[2], (r[4] & 15) != 0) : null);
    private static readonly BrandWay Honghu = new("betop.honghu", WayTransport.Output, Request(), r =>
        r.Length >= 6 && r[0] == 2 && r[1] == 0x15 && r[5] is > 0 and <= 100 ? new BatteryRead(r[5]) : null);

    private static bool ZeusReceiver(int product) => product is 0x500B or 0x5073 or 0x5074 or 0x5085 or 0x5106 or 0x5107;
    private static bool ZeusProduct(int product) => ZeusReceiver(product) || product is 0x502F or 0x5076 or 0x5077 or 0x5084 or 0x5104 or 0x5105;
    private static BrandWay Zeus(int product) => new("betop.zeus.input", WayTransport.Listen, [], r =>
    {
        if (r.Length != 24 || r[0] != 4) return null;
        if (product is not (0x500B or 0x502F or 0x5084 or 0x5085) && (r[23] & 0x80) != 0) return null;
        if (ZeusReceiver(product) && (r[23] & 0x48) != 0x48) return null;
        int level = r[1] & 7;
        if (level > 4 || (level == 0 && r.AsSpan(1).IndexOfAnyExcept((byte)0) < 0)) return null;
        return new BatteryRead(level switch { 0 => 0, 1 => 50, 2 => 80, _ => 100 }, Accuracy: BatteryAccuracy.Steps);
    });

    private static readonly string[] NameMarkers = Loc.AllValues("brands.betop_names")
        .SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private static bool Takes(HidShape shape)
    {
        bool primary = shape.Vendor == Vendor;
        if (!primary && shape.Vendor != SecondVendor) return false;
        if (UsagePages.Is(shape.UsagePage, 0xFF80) && shape.Usage == 1 && shape.InputLength >= 5)
            return primary || shape.Product == 0x5162;
        if (UsagePages.Is(shape.UsagePage, 0xFF7A) && shape.Usage == 1 && shape.InputLength >= 6) return primary;
        if (!UsagePages.Is(shape.UsagePage, 0xFF00)) return false;
        if (ZeusProduct(shape.Product) && primary)
            return shape.Usage == 2 && shape.InputLength == 24 && shape.InputIds.Contains(4);
        return shape.Usage == 3 && shape.InputLength >= 5 && shape.Product != Kunpeng20Elite
            && (primary || ScrambledProducts.Contains(shape.Product) || PlainProducts.Contains(shape.Product)
                || NameMarkers.Any(marker => shape.Name.Contains(marker, StringComparison.OrdinalIgnoreCase)));
    }

    private static IReadOnlyList<BrandWay> Ways(HidShape shape)
    {
        if (UsagePages.Is(shape.UsagePage, 0xFF80)) return [Pangu];
        if (UsagePages.Is(shape.UsagePage, 0xFF7A)) return [Honghu];
        if (shape.Usage == 2) return [Zeus(shape.Product)];
        if (BothProducts.Contains(shape.Product)) return [Scrambled, Plain];
        if (Scrambles(shape.Product)) return [Scrambled];
        if (PlainProducts.Contains(shape.Product)) return [Plain];
        return shape.Product switch
        {
            0x501B or 0x503B or 0x504C or 0x505B or 0x5064 or 0x5066 or 0x506C => [Sparta, Plain, Scrambled],
            0x505C or 0x5063 or 0x507E or 0x511B or 0x511C or 0x0719 => [AsuraNs, Plain, Scrambled],
            0x507F => [AsuraReceiver],
            _ when shape.InputLength >= 9 && shape.OutputLength >= 4 => [Plain, Scrambled, UnknownBase],
            _ => [Plain, Scrambled]
        };
    }

    public static IEnumerable<BrandFamily> Families =>
    [
        new("BETOP", Takes, Ways)
        { Kind = _ => DeviceKind.Controller, Prefix = "betop" },
    ];
}
