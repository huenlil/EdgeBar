namespace EdgeBar.Core;

// the collection. From HaloBattery's lofree.py (MIT; checked on a Flow Lite84: level and charging).
[BrandFamilies]
public static class Lofree
{
    public const int Vendor = 0x05AC, Receiver = 0x024F;
    public const string ReceiverName = "2.4G Wireless Receiver";

    public static byte[] Request(byte command)
    {
        var frame = BrandFamilies.Frame(17, 0x08, command, 0x00, 0x00, 0x00, 0x80);
        int sum = 0; for (int i = 0; i < 16; i++) sum += frame[i];
        frame[16] = (byte)(0x55 - sum);
        return frame;
    }
    private static bool Reply(byte[] r, byte command)
    {
        if (r.Length < 17 || r[0] != 0x08 || r[1] != command || r[2] != 0x00) return false;
        int sum = 0; for (int i = 0; i < 17; i++) sum += r[i];
        return (byte)sum == 0x55;
    }
    public static bool? Online(byte[] r) => Reply(r, 0x03) && !r.AsSpan(0, 17).SequenceEqual(Request(0x03))
        ? r[6] switch { 1 => true, 0 => false, _ => null } : null;
    public static BatteryRead? Battery(byte[] r) => Reply(r, 0x04) && r[6] is > 0 and <= 100 ? new(r[6], r[7] == 1) : null;

    private static bool Page(int actual, int page) => actual == page || actual == ((page & 0xFF) << 8 | page >> 8);
    public static bool Takes(HidShape shape) => shape.Vendor == Vendor && shape.Product == Receiver && Page(shape.UsagePage, 0xFF02)
        && shape.Usage == 0x0002 && shape.Interface == 1 && shape.OutputLength == 17 && shape.InputLength >= 17
        && string.Equals(shape.Name.Trim(), ReceiverName, StringComparison.OrdinalIgnoreCase);

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Lofree", Takes,
            _ => [new BrandWay("lofree.flow", WayTransport.Output, Request(0x04), Battery) { TimeoutMs = 800, Gate = Request(0x03), Gated = Online }])
        { Kind = _ => DeviceKind.Keyboard, Prefix = "lofree", DisplayName = _ => "Lofree Flow Lite84" },
    ];
}
