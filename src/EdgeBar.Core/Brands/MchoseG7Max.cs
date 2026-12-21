namespace EdgeBar.Core;

[BrandFamilies]
public static class MchoseG7Max
{
    public const int Vendor = 0x41E4;
    public static readonly IReadOnlySet<int> Products = new HashSet<int> { 0x1204, 0x1001, 0x1003 };

    private static bool Takes(HidShape s) => s.Vendor == Vendor && Products.Contains(s.Product) && EweadnMice.BeiyinShape(s);

    public static IEnumerable<BrandFamily> Families =>
    [
        new("MCHOSE G7 MAX", Takes, _ => [new BrandWay("mchose.g7max", WayTransport.Feature, EweadnMice.BeiyinRequest(), EweadnMice.Beiyin)
            { GapMs = 60, Attempts = 3, FeatureLength = 64 }])
        { Kind = _ => DeviceKind.Mouse, Prefix = "mchose" },
    ];
}
