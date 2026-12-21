namespace EdgeBar.Core;

// ThunderobotCodec and its notes (MIT; tags from Thunderobot's own DLL, the layout from a measured answer:
[BrandFamilies]
public static class ThunderobotMice
{
    public const int Vendor = 0x369B, Ml903 = 0x0234;

    public static byte[] Request() => BrandFamilies.Frame(2, 0xA0, 0x02);
    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length < 5 || r[0] != 0xA1 || r[1] != 0x02) return null;
        int? level = null;
        for (int at = 1; at < r.Length;)
        {
            if (r[at] == 0)
            {
                for (int i = at; i < r.Length; i++) if (r[i] != 0) return null;
                break;
            }
            if (at + 2 > r.Length) return null;
            int length = (r[at] << 8 | r[at + 1]) switch { 0x0204 => 2, 0x0211 => 4, 0x0213 => 6, 0x0225 or 0x0226 => 1, _ => 0 };
            if (length == 0 || at + 2 + length > r.Length) return null;
            if (r[at] == 0x02 && r[at + 1] == 0x25)
            {
                if (level is not null) return null;
                level = r[at + 2];
            }
            at += 2 + length;
        }
        return level is > 0 and <= 100 ? new(level.Value) : null;
    }

    public static bool Takes(HidShape shape) => shape.Vendor == Vendor && shape.Product == Ml903
        && MouseShapes.Collection(shape, 0xFFA0, 0x02) && shape.InputLength >= 25;

    public static BrandWay Info() => new("thunderobot.info", WayTransport.Output, Request(), Battery) { TimeoutMs = 800 };

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Thunderobot", Takes, _ => [Info()])
        { Kind = _ => DeviceKind.Mouse, Prefix = "thunderobot", DisplayName = _ => "Thunderobot ML903" },
    ];
}
