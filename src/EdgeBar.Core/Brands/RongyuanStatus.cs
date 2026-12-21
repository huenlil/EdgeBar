namespace EdgeBar.Core;

// Facts from: HaloBattery's monsgeek.py (MIT; MonsGeek's driver, 3151:5026 measured at 54 % and 52 %); mousedock (MIT;
// vigil-watt (MIT; AK870 3151:4011 measured at 41 %); YesCharge (MIT; CAROTMAS Mars68 3151:502B, its receiver status);
[BrandFamilies]
public static class RongyuanStatus
{
    public const int FlEsportsVendor = 0x38A9, FlEsportsReceiver = 0x0002;
    public const byte Status = 0xF7;

    public static byte[] Request(bool checksum) => checksum ? BrandFamilies.Frame(65, 0x00, Status, 0, 0, 0, 0, 0, 0, 0xFF - Status) : BrandFamilies.Frame(65, 0x00, Status);

    public static BatteryRead? Battery(byte[] r) => Battery(r, false);
    public static BatteryRead? MouseBattery(byte[] r) => Battery(r, true);
    private static BatteryRead? Battery(byte[] r, bool mouse)
    {
        if (r.Length < 10 || r[0] != 0x00 || r[1] > 1 || r[7] is not (1 or 2 or 3) || r[9] == 1) return null;
        if (mouse && r[7] == 1) return null;
        bool mouseFields = mouse || r[7] == 2;
        int level = mouseFields ? r[3] : r[2], offline = mouseFields ? r[5] : r[4];
        if (offline == 1) return new(null, Asleep: true);
        return offline == 0 && level is >= 1 and <= 100 ? new(level) : null;
    }

    // interface 1 (VGN HUB's MI_01). myfinder-device-battery's vgn_ry_ms.py and upstream-protocols.md (AGPL; facts only; a
    public static readonly HashSet<(int, int)> VgnRyMs = [(0x391D, 0x1A04), (0x391D, 0x1A08), (0x391D, 0x1A13), (0x391D, 0x1A25), (0x391D, 0x1A2B), (0x391D, 0x1A41)];
    public const int VgnRyMsGapMs = 60;
    public static BatteryRead? VgnRyMsBattery(byte[] r)
    {
        if (r.Length < 10 || r[0] != 0x00 || r[1] != 0x00 || !r.AsSpan(1).ContainsAnyExcept((byte)0) || r[3] > 100 || r[5] > 1) return null;
        return r[5] == 1 ? new(null, Asleep: true) : new(r[3]);
    }

    public static bool Collection(HidShape shape) => shape.UsagePage == 0xFFFF && shape.Usage == 0x0002 && shape.FeatureLength == 65;

    // user's 61 % and 48 % in myfinder-device-battery #914 (its veekos_shine60.py; AGPL, facts only). Where the collection
    public static BatteryRead? Page83(byte[] r) => r.Length >= 8 && r[0] == 0x83 && r[1] == 0x00 && r[3] == 100 && r[7] is 1 or 3 && r[2] is > 0 and <= 100 ? new(r[2]) : null;
    private static IEnumerable<BrandWay> Extra(string prefix, HidShape shape) => (shape.Vendor, shape.Product) switch
    {
        (0x3151, 0x4011) => [new BrandWay(prefix + ".status-bare", WayTransport.Feature, Request(false), Battery) { GapMs = 100, FeatureLength = 65 }],
        (0x3151, 0x5026) => [new BrandWay(prefix + ".page83", WayTransport.FeatureGet, [0x83], Page83) { FeatureLength = 65 }],
        _ => []
    };
    private static IEnumerable<BrandWay> StatusWay(string prefix, bool checksum, bool checksumFallback, HidShape shape)
    {
        if (VgnRyMs.Contains((shape.Vendor, shape.Product)))
            return shape.Product != 0x1A04 && shape.Interface != 1 ? []
                : [new BrandWay(prefix + ".status", WayTransport.Feature, Request(checksum), VgnRyMsBattery) { GapMs = VgnRyMsGapMs, FeatureLength = 65, Attempts = 1 }];
        Func<byte[], BatteryRead?> parse = MouseReceivers.Contains((shape.Vendor, shape.Product)) ? MouseBattery : Battery;
        var primary = new BrandWay(prefix + ".status", WayTransport.Feature, Request(checksum), parse) { GapMs = 100, FeatureLength = 65 };
        return !checksum && checksumFallback && (shape.Vendor, shape.Product) != (0x3151, 0x5007)
            ? [primary, new BrandWay(prefix + ".status-sum", WayTransport.Feature, Request(true), parse) { GapMs = 100, FeatureLength = 65 }]
            : [primary];
    }

    private static readonly HashSet<(int, int)> MouseReceivers =
        [(0x391D, 0x1A04), (0x391D, 0x1A08), (0x391D, 0x1A0E), (0x391D, 0x1A13), (0x391D, 0x1A25), (0x391D, 0x1A2B), (0x391D, 0x1A41),
         (0x3151, 0x5007), (0x3151, 0x5020), (0x3151, 0x504B), (0x374A, 0xA329)];

    private static BrandFamily Family(string brand, string prefix, bool checksum, bool checksumFallback, params (int Vendor, int Product, string Name)[] models)
        => new(brand, shape => Collection(shape) && models.Any(model => model.Vendor == shape.Vendor && model.Product == shape.Product),
            shape => [.. StatusWay(prefix, checksum, checksumFallback, shape), .. Extra(prefix, shape)])
        {
            Kind = shape => MouseReceivers.Contains((shape.Vendor, shape.Product)) ? DeviceKind.Mouse : DeviceKind.Keyboard, Prefix = prefix,
            DisplayName = shape => !string.IsNullOrWhiteSpace(shape.Name) ? null : models.FirstOrDefault(model => model.Vendor == shape.Vendor && model.Product == shape.Product).Name,
        };

    private static readonly (int Vendor, int Product, string Name)[] Shared =
    [
        .. new[] { 0x4014, 0x4017, 0x4021, 0x4027, 0x4038, 0x5006, 0x5007, 0x5008, 0x5020, 0x5037, 0x503D, 0x503F, 0x5040, 0x5042, 0x5045,
            0x504B, 0x504E, 0x5050, 0x5052, 0x505A, 0x5072 }.Select(product => (0x3151, product, "2.4G receiver")),
        .. new[] { 0x1A0E, 0x1A34, 0x2017 }.Select(product => (0x391D, product, "2.4G receiver")),
        .. new[] { 0x7000, 0x7003, 0x7004, 0x7005, 0x7006, 0x7007, 0x7008, 0x7009, 0x9019 }.Select(product => (0x39AB, product, "2.4G receiver")),
        .. new[] { 0xE3E0, 0xE3E1, 0xE3E2, 0xE3E6, 0xE3E7, 0xE3E8, 0xE3F5, 0xE3F6, 0xE3F7, 0xE3FB, 0xE3FC, 0xE3FD }.Select(product => (0x342D, product, "2.4G receiver")),
        .. new[] { 0xA205, 0xA217, 0xA220, 0xA223, 0xA226, 0xA229, 0xA234, 0xA237, 0xA251, 0xA263, 0xA268, 0xA311, 0xA314, 0xA319, 0xA322, 0xA329, 0xA355, 0xA364 }
            .Select(product => (0x374A, product, "2.4G receiver")),
        (0x38EE, 0x0000, "2.4G receiver"), (0x38EE, 0x0002, "2.4G receiver"), (0x38EE, 0x0004, "2.4G receiver"), (0x38EE, 0x0039, "2.4G receiver"),
        (0x347A, 0xA302, "2.4G receiver"), (0x347A, 0xA305, "2.4G receiver"), (0x379A, 0x1804, "2.4G receiver"), (0x379A, 0x1807, "2.4G receiver"),
        (0x25AA, 0x2008, "2.4G receiver"), (0x25AA, 0x4008, "2.4G receiver"), (0x25AA, 0x4018, "2.4G receiver"),
        (0x0DB0, 0x197E, "2.4G receiver"), (0x0DB0, 0x8E9A, "2.4G receiver"),
        (0x145F, 0x0376, "2.4G receiver"), (0x145F, 0x038D, "2.4G receiver"), (0x145F, 0x03B5, "2.4G receiver"), (0x145F, 0x03B6, "2.4G receiver"),
        (0x14A5, 0xC045, "2.4G receiver"), (0x046A, 0x012F, "2.4G receiver"),
    ];

    public static IEnumerable<BrandFamily> Families =>
    [
        Family("AJAZZ", "ajazz", true, false, (0x3151, 0x4011, "2.4G keyboard receiver")),
        Family("CAROTMAS", "carotmas", true, false, (0x3151, 0x502B, "CAROTMAS Mars68")),
        Family("FL·ESPORTS", "flesports", false, true, (FlEsportsVendor, FlEsportsReceiver, "FL·ESPORTS 2.4G receiver")),
        Family("MonsGeek", "monsgeek", false, false, (0x3151, 0x5026, "MonsGeek FUN60 Pro"), (0x3151, 0x5038, "MonsGeek M2 V5 HE")),
        Family("VGN", "vgn", true, false, (0x391D, 0x2A05, "VGN Neon75 Air"), (0x391D, 0x2A07, "VGN Neon75 Turbo"), (0x3151, 0x5055, "VGN Neon75 Extreme"),
            (0x391D, 0x1A04, "VGN Dragonfly3 Pro Max"), (0x391D, 0x1A08, "VGN Dragonfly Y2 V2 Pro Max"),
            (0x391D, 0x1A13, "VGN Dragonfly F1 V2 Pro Max"), (0x391D, 0x1A25, "VGN Dragonfly 3 Ultra"), (0x391D, 0x1A2B, "VGN Dragonfly F1 V5 Ultra"),
            (0x391D, 0x1A41, "VGN Dragonfly F2 V2 Ultra")),
        Family("Rongyuan receiver", "rongyuan", false, true, Shared),
    ];
}
