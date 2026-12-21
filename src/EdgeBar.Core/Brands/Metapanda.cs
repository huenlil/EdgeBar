namespace EdgeBar.Core;

[BrandFamilies]
public static class MetapandaMice
{
    public const int P1 = 0x00B3;
    public const byte Charging = 188, Charged = 189;

    public static byte[] Request() => BrandFamilies.Frame(2, 0xA0, 0x50);

    public static BatteryRead? Status(byte[] r)
    {
        if (r.Length < 9 || r[0] != 0xA1 || r[1] != 0x50 || r[4] == 0) return null;
        int end = 5 + r[4];
        if (end > r.Length) return null;
        int? level = null;
        for (int at = 5; at < end;)
        {
            if (at + 2 > end) return null;
            int type = r[at], length = r[at + 1];
            if (at + 2 + length > end) return null;
            if (type == 0x02)
            {
                if (level is not null || length < 2 || r[at + 2] != 0x25) return null;
                level = r[at + 3];
            }
            at += 2 + length;
        }
        return level switch
        {
            Charging => new(null, Charging: true),
            Charged => new(100),
            > 0 and <= 100 => new(level.Value),
            _ => null
        };
    }
    public static BatteryRead? StatusOrAsleep(byte[] r)
        => r.Length >= 9 && r[0] == 0xA1 && r[1] == 0x50 && r.AsSpan(2).IndexOfAnyExcept((byte)0) < 0 ? new(null, Asleep: true) : Status(r);

    private static bool Collection(HidShape shape) => shape.Vendor == ThunderobotMice.Vendor && MouseShapes.Collection(shape, 0xFFA0, 0x02) && shape.InputLength >= 9;
    public static bool Takes(HidShape shape) => shape.Product == P1 && Collection(shape);
    public static bool Others(HidShape shape) => shape.Product is not (P1 or ThunderobotMice.Ml903) && Collection(shape)
        && shape.InputLength >= 25 && shape.OutputIds.Contains(0xA0);

    public static readonly IReadOnlySet<int> MachenikeNearLink = new HashSet<int> { 0x0043, 0x0044, 0x0053, 0x0054, 0x0123, 0x0144, 0x0133, 0x0154, 0x01B3, 0x0204 };

    private static BrandWay Way(Func<byte[], BatteryRead?> parse) => new("metapanda.status", WayTransport.Output, Request(), parse) { TimeoutMs = 600 };

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Metapanda", Takes, _ => [Way(StatusOrAsleep)])
        { Kind = _ => DeviceKind.Mouse, Prefix = "nearlink", DisplayName = _ => "Metapanda NearLink Mouse" },
        new("NearLink receiver", Others, _ => [Way(Status) with { Attempts = 1 }, ThunderobotMice.Info()])
        { Prefix = "nearlink", Kind = shape => MachenikeNearLink.Contains(shape.Product) ? DeviceKind.Mouse : null },
    ];
}
