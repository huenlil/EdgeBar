namespace EdgeBar.Core;

[BrandFamilies]
public static class Bytech916
{
    public const int FeatureLength = 520;
    public const byte Command = 0x87;

    public static readonly (int Vendor, int Product, byte Report, string? Name)[] Vgn =
    [
        (0x258A, 0x024E, 0x09, "VGN V98Pro V3"), (0x258A, 0x027E, 0x09, "VGN V98Pro V3"), (0x258A, 0x026A, 0x09, "VGN V87 V2"),
        (0x258A, 0x010C, 0x06, null), (0x391D, 0x2003, 0x09, "VGN N75 V2"), (0x391D, 0x2004, 0x09, "VGN N75 V2"),
        (0x391D, 0x2005, 0x09, "VGN V108"), (0x391D, 0x2006, 0x09, "VGN V108"),
    ];
    public static readonly (int Vendor, int Product)[] OneKHub =
    [
        (0x258A, 0x019D), (0x258A, 0x0293), (0x258A, 0x0294), (0x258A, 0x0295), (0x258A, 0x0296), (0x258A, 0x0297), (0x258A, 0x02A5),
        (0x258A, 0x02DD), (0x258A, 0x02E9), (0x379A, 0xA000), (0x379A, 0xA001), (0x379A, 0xA004), (0x379A, 0xA005), (0x379A, 0xA008),
        (0x258A, 0x01B9),
    ];

    public static readonly (int Vendor, int Product)[] OneKHubReceivers = [(0x258A, 0x0150), (0x379A, 0xA002), (0x379A, 0xA006), (0x379A, 0xA009)];

    public static BatteryRead? ReceiverBattery(byte[] r)
        => r.Length >= 7 && r[0] == 0x13 && r[1] == 0x4A && r[2] == 0x01 && r[3] == 0x00 && r[4] == 0x02 && r[5] is > 0 and <= 100
            ? new(r[5], (r[6] & 0xF0) != 0) : null;

    public static byte[] Request(byte reportId)
    {
        var frame = new byte[FeatureLength];
        frame[0] = reportId; frame[1] = Command; frame[4] = 0x01; frame[6] = 0x02;
        return frame;
    }

    public static BatteryRead? Battery(byte reportId, byte[] r)
        => r.Length >= 10 && r[0] == reportId && r[1] == Command && r[2] == 0x00 && r[3] == 0x00 && r[4] == 0x01 && r[5] == 0x00 && r[6] == 0x02
            && r[8] is >= 1 and <= 100
            ? new(r[8], (r[9] >> 4 & 0xF) == 1) : null;

    private static bool Shape(HidShape s) => MouseShapes.VendorPage(s) && s.FeatureLength >= FeatureLength && s.FeatureIds.Count > 0;
    private static (int Vendor, int Product, byte Report, string? Name)? VgnOf(HidShape s)
        => Vgn.Any(p => p.Vendor == s.Vendor && p.Product == s.Product) ? Vgn.First(p => p.Vendor == s.Vendor && p.Product == s.Product) : null;
    private static bool IsVgn(HidShape s) => VgnOf(s) is { } p && Shape(s) && s.FeatureIds.Contains(p.Report);
    private static bool IsOneKHub(HidShape s) => OneKHub.Contains((s.Vendor, s.Product)) && Shape(s) && s.FeatureIds.Count == 1 && s.InputLength > 0;

    private static bool IsOneKHubReceiver(HidShape s) => OneKHubReceivers.Contains((s.Vendor, s.Product)) && MouseShapes.VendorPage(s)
        && s.InputLength >= 20 && s.OutputLength >= 20 && s.OutputIds.Contains(0x13);

    private static IReadOnlyList<BrandWay> Ways(byte id, string name)
        => [new BrandWay(name, WayTransport.Feature, Request(id), r => Battery(id, r)) { GapMs = 25, FeatureLength = FeatureLength, TimeoutMs = 600 }];

    public static IEnumerable<BrandFamily> Families =>
    [
        new("VGN keyboard", IsVgn, s => Ways(VgnOf(s)!.Value.Report, "vgn-v98pro-v3-wired.battery"))
        { Kind = _ => DeviceKind.Keyboard, Prefix = "vgn", DisplayName = s => VgnOf(s)?.Name },
        new("Bytech 916 keyboard", IsOneKHub, s => Ways(s.FeatureIds.Order().First(), "bytech916.battery")) { Kind = _ => DeviceKind.Keyboard, Prefix = "bytech" },
        new("Bytech 916 receiver", IsOneKHubReceiver, _ => [new BrandWay("bytech916.13", WayTransport.Output, VgnV108.Request(), ReceiverBattery) { TimeoutMs = 600 }])
        { Kind = _ => DeviceKind.Keyboard, Prefix = "bytech" },
    ];
}
