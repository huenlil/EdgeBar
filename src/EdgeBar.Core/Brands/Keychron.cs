namespace EdgeBar.Core;

// From HaloBattery's keychron.py (MIT) and OpenMouse's Keychron 8K driver (AGPL; facts only: the collection, the output
[BrandFamilies]
public static class KeychronMice
{
    public const int Vendor = 0x3434;
    public const int L7MixCable = 0xFFD4;
    public const string L7MixName = "Machenike L7 Mix 8K";
    public static readonly int[] NordicProducts = [0xD077, 0x2801, 0xD05B, 0xD078];

    public static byte[] Request() => BrandFamilies.Frame(2, 0xB3, 0x06);
    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length < 21 || r[0] != 0xB4 || r[1] != 0x06) return null;
        int level = r[20] & 0x7F;
        return level is > 0 and <= 100 ? new(level, (r[20] & 0x80) != 0) : null;
    }

    public static bool Takes(HidShape shape) => shape.Vendor == Vendor && !NordicProducts.Contains(shape.Product)
        && MouseShapes.Collection(shape, 0xFFC1, 0x01) && shape.InputLength >= 21;

    //   LANMIN-X/Jingzao-JZM5-Battery's JZM5BatteryTray.swift (MIT; measured on the receiver).
    // - RIDLAG Owl X 8K, its receiver 362D:FF09 on 0xFFC1 / 1: from MouseDock's device database (MIT; from static analysis).
    //   Motospeed module (AGPL; facts only, not verified on hardware). On its cable (FFF1) the mouse answers a random level,
    public static readonly int[] VgnReceivers = [0x1A20, 0x1A21, 0x1A22, 0x1A23, 0x1A35, 0x1A36, 0x1A3B, 0x1A3C, 0x1A3E];
    public static readonly IReadOnlyDictionary<int, string> VgnCables = new Dictionary<int, string>
    {
        [0x1023] = "VGN Dragonfly 3 Turbo", [0x1024] = "VGN Dragonfly 3 Turbo+",
        [0x1025] = "VGN Dragonfly F1 V5 Turbo", [0x1026] = "VGN Dragonfly F1 V5 Turbo+",
        [0x103C] = "VGN Dragonfly 3 MINI Turbo", [0x103D] = "VGN Dragonfly 3 MINI Turbo+",
        [0x1042] = "VGN Dragonfly F1 V5 Air Turbo", [0x1043] = "VGN Dragonfly F1 V5 Air Turbo+", [0x1045] = "VGN Dragonfly 3 RT+",
    };
    private static readonly (string Brand, string Prefix, string Name, int Vendor, int Product, int Page, int? Cable)[] Partners =
    [
        ("JD Jingzao mouse", "jingzao", "brands.jingzao_jzm5", 0x362D, 0xD107, 0x008C, null),
        ("RIDLAG mouse", "ridlag", "RIDLAG Owl X 8K", 0x362D, 0xFF09, 0xFFC1, null),
        ("Motospeed mouse", "motospeed", "Motospeed X6", 0x0BDA, 0xFFE0, 0xFFC1, null),
        ("Machenike 8K mouse", "machenike", L7MixName, 0x0BDA, 0xFFE6, 0xFFC1, L7MixCable),
    ];

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Keychron mouse", Takes, _ =>
        [
            new BrandWay("keychron.status", WayTransport.Output, Request(), Battery) { TimeoutMs = 500 },
            new BrandWay("keychron.status-feature", WayTransport.FeatureListen, Request(), Battery) { TimeoutMs = 500 },
        ])
        { Kind = _ => DeviceKind.Mouse, Prefix = "keychron" },
        .. Partners.Select(partner => new BrandFamily(partner.Brand,
            shape => shape.Vendor == partner.Vendor && (shape.Product == partner.Product || shape.Product == partner.Cable && shape.Interface == 2)
                && MouseShapes.Collection(shape, partner.Page, 0x01) && shape.InputLength >= 21,
            _ => [new BrandWay(partner.Prefix + ".status", WayTransport.Output, Request(), Battery) { TimeoutMs = 500 }])
        { Kind = _ => DeviceKind.Mouse, Prefix = partner.Prefix, DisplayName = _ => partner.Name.StartsWith("brands.", StringComparison.Ordinal) ? Loc.S(partner.Name) : partner.Name }),
        new("VGN mouse", shape => shape.Vendor == 0x391D && (VgnReceivers.Contains(shape.Product) || shape.Interface == 2 && VgnCables.ContainsKey(shape.Product))
            && MouseShapes.Collection(shape, 0xFFC1, 0x01) && shape.InputLength >= 21,
            _ => [new BrandWay("vgn.b3", WayTransport.Output, Request(), Battery) { TimeoutMs = 500 }])
        { Kind = _ => DeviceKind.Mouse, Prefix = "vgn", DisplayName = s => VgnCables.GetValueOrDefault(s.Product) },
    ];
}
