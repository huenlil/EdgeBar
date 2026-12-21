namespace EdgeBar.Core;

// reading). From OpenMouse's Ryunix and Amkette modules (AGPL; facts only: a capture on a wired XS Flow 2 Speed,
// 04 01 02 01 64 02 00 00 01 20, 100 % full, and the MX1's contributed reports) and MouseDock's X23 Pro reader (MIT).
// five seconds by itself (myfinder-device-battery's eweadn_x23.py, AGPL; facts only; not measured), the level at 4 and, as
[BrandFamilies]
public static class RyunixMice
{
    public const int Vendor = 0x04F3;
    public static readonly int[] Products = [0x026E, 0x026F];
    private static readonly int[] PollingCodes = [0x08, 0x04, 0x02, 0x01, 0x11, 0x12, 0x14];

    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length < 7 || r[0] != 0x04 || r[1] > 1 || !PollingCodes.Contains(r[3]) || r[5] > 2 || r[4] > 100) return null;
        if (r[1] == 0) return new(null, Asleep: true);
        return r[4] > 0 ? new(r[4], r[5] == 1) : null;
    }

    public const string X23Name = "X23 Pro Receiver";
    public const int X23ListenMs = 1200;
    public static bool X23(HidShape shape) => shape.Product == 0x026F && shape.Name == X23Name;
    private static bool X23Collection(HidShape shape) => shape.InputLength == 32 && shape.InputIds.Count == 1 && shape.Interface is 1 or -1;
    public static BatteryRead? X23Battery(byte[] r, byte id)
        => r.Length >= 6 && r[0] == id && r.AsSpan(1).ContainsAnyExcept((byte)0) && r[4] <= 100 ? new(r[4], r[5] == 1) : null;

    public static bool Takes(HidShape shape) => shape.Vendor == Vendor && Products.Contains(shape.Product)
        && (MouseShapes.Collection(shape, 0x000A, 0xC7) || MouseShapes.Collection(shape, 0x000A, 0x00)) && shape.InputLength >= 7;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Ryunix", Takes, shape => X23(shape) ? X23Collection(shape)
                ? [new BrandWay("ryunix.x23", WayTransport.Listen, [], r => X23Battery(r, shape.InputIds.First())) { TimeoutMs = X23ListenMs, Attempts = 1 }] : []
            : [new BrandWay("ryunix.listen", WayTransport.Listen, [], Battery) { TimeoutMs = 600, Attempts = 1 }])
        { Kind = _ => DeviceKind.Mouse, Prefix = "ryunix" },
    ];
}
