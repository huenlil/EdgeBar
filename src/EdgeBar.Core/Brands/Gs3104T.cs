namespace EdgeBar.Core;

// Sources: ksanjeev284/acer-popgo-companion docs/PROTOCOL_MAP.md (MIT; the OnMicro 32C2:0066 command table: 0x01 level,
// pct=0 rule (MIT; facts only). Checked on a GS3104T's receiver (product string "USB Dongle"): the level answer
[BrandFamilies]
public static class Gs3104T
{
    public const int Vendor = 0x05AC, Product = 0x024F;
    public const int Page = 0xFFB5;

    public static byte[] Request() => BrandFamilies.Frame(8, 0xB5, 0x01);

    public static BatteryRead? Battery(byte[] r) => r.Length >= 8 && r[0] == 0xB5 && r[1] == 0x01 && r[3] is > 0 and <= 100 ? new(r[3]) : null;

    public static bool Takes(HidShape shape)
        => shape.Vendor == Vendor && shape.Product == Product && UsagePages.Is(shape.UsagePage, Page)
            && shape.Usage == 0x0001 && shape.InputLength == 8 && shape.OutputLength == 8;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("GANSS GS3104T", Takes,
            _ => [new BrandWay("gs3104t.battery", WayTransport.Output, Request(), Battery) { TimeoutMs = 1000, Attempts = 1, MinIntervalMs = 30_000 }])
        { Kind = _ => DeviceKind.Keyboard, Prefix = "gs3104t", DisplayName = _ => "GS3104T (2.4G)" },
    ];
}
