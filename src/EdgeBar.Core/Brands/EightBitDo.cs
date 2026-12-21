namespace EdgeBar.Core;

// of the ordinary report, not an empty battery, so it is no reading (HaloBattery's eightbitdo.py, MIT; a Pro 3 read on
[BrandFamilies]
public static class EightBitDo
{
    public const int Vendor = 0x2DC8;

    public static readonly int[] Pads = [0x6000, 0x6100, 0x6001, 0x6101, 0x6003, 0x6006, 0x6009, 0x6012, 0x202F];

    public static bool Collection(HidShape shape) => shape.Vendor == Vendor && Pads.Contains(shape.Product) && shape.UsagePage == 0x0001
        && shape.Usage is 0x0004 or 0x0005 && shape.InputLength >= 15;

    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length < 15 || r[0] != 0x04) return null;
        int level = r[14] & 0x7F;
        return level is >= 1 and <= 100 ? new(level, (r[14] & 0x80) != 0) : null;
    }

    public static IEnumerable<BrandFamily> Families =>
    [
        new("8BitDo", Collection, _ => [new BrandWay("8bitdo.report", WayTransport.Listen, [], Battery) { TimeoutMs = 500, Attempts = 1 }])
        { Kind = _ => DeviceKind.Controller, Prefix = "8bitdo" },
    ];
}
