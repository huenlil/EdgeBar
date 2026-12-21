namespace EdgeBar.Core;

[BrandFamilies]
public static class MachenikeMice
{
    public const int TelinkVendor = 0x248A, EvisionVendor = 0x320F;
    public const int L7MixCable = 0xFF4E, L7MixReceiver = 0xFF4C, L8ProCable = 0xFFE1, L8ProReceiver = 0xFFE2, G7 = 0x22A4;

    private static bool Telink(HidShape shape) => shape.Vendor == TelinkVendor && shape.FeatureLength >= 21 && shape.Product switch
    {
        L7MixCable or L7MixReceiver => MouseShapes.Collection(shape, 0x008C, 0x01),
        L8ProCable or L8ProReceiver => MouseShapes.Collection(shape, 0xFF01, 0x01),
        _ => false
    };
    private static bool Evision(HidShape shape) => shape.Vendor == EvisionVendor && shape.Product == G7
        && MouseShapes.Collection(shape, 0xFF1C, 0x92) && shape.OutputLength >= 64;

    public static BatteryRead? G7Battery(byte[] r) => Dongles.EvisionKeyboardBattery(r) is { Percent: > 0 and var level } ? new(level) : null;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Machenike mouse", shape => Telink(shape) || Evision(shape), shape => Telink(shape)
            ? [shape.Product is L7MixReceiver or L8ProReceiver
                ? new BrandWay("machenike.identity", WayTransport.Feature, DarmosharkMice.IdentityRequest(), DarmosharkMice.ReceiverIdentity)
                    { Before = [DarmosharkMice.BondRequest()], GapMs = 120, FeatureLength = 21 }
                : new BrandWay("machenike.identity", WayTransport.Feature, DarmosharkMice.IdentityRequest(), DarmosharkMice.Identity) { GapMs = 120, FeatureLength = 21 }]
            : [new BrandWay("machenike.g7", WayTransport.Output, Dongles.VgnRequest(), G7Battery) { TimeoutMs = 500 }])
        {
            Kind = _ => DeviceKind.Mouse, Prefix = "machenike",
            DisplayName = shape => shape.Product switch
            {
                L7MixCable or L7MixReceiver => "Machenike L7 Mix", L8ProCable or L8ProReceiver => "Machenike L8 Pro", G7 => "Machenike G7", _ => null
            },
        },
    ];
}
