namespace EdgeBar.Core;

// From HaloBattery's glorious.py (MIT; measured on a 2022 receiver, HaloBattery #281, after GloriousBatteryMonitor-Go, MIT,
// glorious-classic and glorious-core2 modules (AGPL; facts only, from Glorious CORE's own device table and frame builders).
[BrandFamilies]
public static class GloriousMice
{
    public const int Vendor = 0x258A;
    public static readonly IReadOnlyDictionary<int, string> Products = new Dictionary<int, string>
    {
        [0x2022] = "Glorious Model O Wireless", [0x2023] = "Glorious Model D Wireless",
        [0x201B] = "Glorious Model O 2 PRO 4K/8K", [0x2035] = "Glorious Model O 2 PRO 4K/8K",
        [0x201C] = "Glorious Model D 2 PRO 4K/8K", [0x2036] = "Glorious Model D 2 PRO 4K/8K",
    };

    public static bool Takes(HidShape shape) => shape.Vendor == Vendor && Products.ContainsKey(shape.Product) && shape.FeatureLength == 65
        && (MouseShapes.Collection(shape, 0xFFFF, 0) || MouseShapes.Collection(shape, 0xFFFF, 1) || MouseShapes.Collection(shape, 0xFFA0, 1));

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Glorious", Takes, _ => [new BrandWay("glorious.f83", WayTransport.Feature, MouseShapes.Request83(), MouseShapes.Battery83) { GapMs = 100, FeatureLength = 65 }])
        { Kind = _ => DeviceKind.Mouse, Prefix = "glorious", DisplayName = shape => Products.GetValueOrDefault(shape.Product) },
    ];
}
