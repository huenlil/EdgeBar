namespace EdgeBar.Core;

// vgn_dragonfly3.py and upstream-protocols.md give it (AGPL; facts only; no answer from a mouse is quoted). The request read back
[BrandFamilies]
public static class VgnDragonfly3Se
{
    public const int Vendor = 0x391D, Receiver = 0x1A01;

    public static byte[] Request() => BrandFamilies.Frame(65, 0x00, 0x55, 0x30);
    public static BatteryRead? Battery(byte[] r) => r.Length >= 10 && r[1] == 0x30 && r[9] != 1 && r[8] is > 0 and <= 100 ? new(r[8]) : null;

    public static bool Takes(HidShape s) => s.Vendor == Vendor && s.Product == Receiver && MouseShapes.Collection(s, 0xFF01, 0x0010)
        && s.InputLength == 65 && s.OutputLength == 65;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("VGN Dragonfly3 SE", Takes, _ => [new BrandWay("vgn.dragonfly3se", WayTransport.Output, Request(), Battery) { TimeoutMs = 700, StripZero = true }])
        { Kind = _ => DeviceKind.Mouse, Prefix = "vgn-df3se", DisplayName = _ => "VGN Dragonfly3 SE" },
    ];
}
