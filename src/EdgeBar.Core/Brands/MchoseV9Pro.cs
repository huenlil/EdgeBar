namespace EdgeBar.Core;

//   wushuai0802/myfinder-device-battery, AGPL, facts only, holds the level frozen then and hides it, which HaloBattery's
//   mchose_headset.py, AGPL; facts only);
[BrandFamilies]
public static class MchoseV9Pro
{
    public const int Vendor = 0x291D, Product = 0x385D;

    public static byte[] Request() => BrandFamilies.Frame(64, 0x55, 0x65, 0x01);
    public static bool Original(string name) => name.Trim().Equals("MCHOSE V9 PRO", StringComparison.OrdinalIgnoreCase);
    public static BatteryRead? Battery(byte[] r, bool original)
    {
        if (r.Length < 4 || r[0] != 0x55 || r[1] != 0x65) return null;
        int level = r[2], state = r[3];
        if (state == 0x1A) return new(null, Asleep: true);
        if (state is not (0x00 or 0x02 or 0x03 or 0x04) || level > 100) return null;
        if (state == 0x00 && level == 0x01) return null;
        if (state == 0x04 && !original) return null;
        if (level == 0) return new(null, Asleep: true);
        return state switch
        {
            0x03 => new(null, true),
            0x04 => level == 100 ? new(100) : new(null),
            _ => new(level, state == 0x00)
        };
    }

    public static BatteryRead? G9Battery(byte[] r) => r.Length >= 4 && r[3] == 0x00 ? null : Battery(r, original: false);

    private static bool Takes(HidShape s) => s.Vendor == Vendor && s.Product == Product && s.InputLength >= 4 && s.OutputLength >= 64
        && (HeadsetPages.Is(s, 0xFF90) && s.Usage == 0x0001 && s.Name.Contains("V9 PRO", StringComparison.OrdinalIgnoreCase)
            || HeadsetPages.Vendor(s) && s.Name.Contains("G9 PRO", StringComparison.OrdinalIgnoreCase));

    public static IEnumerable<BrandFamily> Families =>
    [
        new("MCHOSE V9 Pro", Takes, shape => shape.Name.Contains("G9 PRO", StringComparison.OrdinalIgnoreCase)
            ? [new BrandWay("mchose.v9pro", WayTransport.Output, Request(), G9Battery) { TimeoutMs = 500 }]
            : [new BrandWay("mchose.v9pro", WayTransport.Output, Request(), r => Battery(r, Original(shape.Name)))
                { TimeoutMs = 500, Undeclared = true }])
        { Kind = _ => DeviceKind.Headphones, Prefix = "headset" },
    ];
}
