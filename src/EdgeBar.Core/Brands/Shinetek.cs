namespace EdgeBar.Core;

// poll and first read send exactly this frame), prasoondev/ajazz-linux's PROTOCOL.md (MIT; the AK820 Max Plus on 1A2C:A036,
// measured on the cable: 64 03, 100 % full) and shrey715/openajazz (MIT). Every other command of the protocol writes (macros,
[BrandFamilies]
public static class Shinetek
{
    public const int Vendor = 0x1A2C, Receiver = 0x8FFF;

    private static readonly (int Product, string? Name, DeviceKind Kind)[] Products =
    [
        (0xA047, "LANGTU T98 RGB", DeviceKind.Keyboard), (0xA071, "LANGTU T75", DeviceKind.Keyboard), (0xA036, "AJAZZ AK820 Max Plus", DeviceKind.Keyboard),
        (0xA143, "AJAZZ AK108 V2", DeviceKind.Keyboard), (0xA128, "AJAZZ AK820", DeviceKind.Keyboard),
        (0xA206, "AJAZZ AK820 MAX", DeviceKind.Keyboard), (0xA207, "AJAZZ AK820 MAX", DeviceKind.Keyboard), (0xA208, "AJAZZ AK820 MAX", DeviceKind.Keyboard),
        (0x9015, "Machenike M7 Pro", DeviceKind.Mouse), (0x9016, "Machenike M7 Pro", DeviceKind.Mouse), (0x9018, "Machenike M721", DeviceKind.Mouse),
        (Receiver, null, DeviceKind.Keyboard),
    ];

    public static byte[] Request() => BrandFamilies.Frame(65, 0x00, 0xAA, 0x55, 0xCC, 0x33, 0x0E);
    public static byte[] MouseRequest(bool receiver) => receiver
        ? BrandFamilies.Frame(65, 0x00, 0xBB, 0xAA, 0x99, 0x88, 0x09, 0xFD)
        : BrandFamilies.Frame(65, 0x00, 0x08, 0xFD);

    public static BatteryRead? Battery(byte[] r, bool receiver) => r.Length >= 5 && r[4] == 0x0E ? Status(r, receiver) : null;
    public static BatteryRead? MouseBattery(byte[] r, bool receiver) => receiver && r.Length >= 5 && r[4] == 0x0E ? null : Status(r, receiver);

    private static BatteryRead? Status(byte[] r, bool receiver)
    {
        if (r.Length < 7 || r[0] != 0xAA || r[1] != 0x55 || r[2] != 0xCC || r[3] != 0x33) return null;
        if (r[6] == 0) return receiver ? new(null, Asleep: true) : null;
        return r[6] <= 3 && r[5] is > 0 and <= 100 ? new(r[5], r.Length > 7 && r[7] == 1) : null;
    }

    public static bool Takes(HidShape s) => s.Vendor == Vendor && Products.Any(p => p.Product == s.Product)
        && MouseShapes.Collection(s, 0xFF02, 0x0002) && s.InputLength == 65 && s.OutputLength == 65;

    private static BrandWay KeyboardWay(bool receiver) => new("shinetek.status", WayTransport.Output, Request(), r => Battery(r, receiver))
        { TimeoutMs = 800, StripZero = true, ProbeOnAsleep = receiver };
    private static BrandWay MouseWay(bool receiver) => new("shinetek.mouse", WayTransport.Output, MouseRequest(receiver), r => MouseBattery(r, receiver)) { TimeoutMs = 800, StripZero = true };

    public static IReadOnlyList<BrandWay> Ways(HidShape s) => s.Product == Receiver ? [KeyboardWay(true), MouseWay(true)]
        : Products.First(p => p.Product == s.Product).Kind == DeviceKind.Mouse ? [MouseWay(false)] : [KeyboardWay(false)];

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Shinetek", Takes, Ways)
        {
            Kind = s => Products.FirstOrDefault(p => p.Product == s.Product).Kind, WayKind = way => way == "shinetek.mouse" ? DeviceKind.Mouse : null,
            Prefix = "shinetek", DisplayName = s => Products.FirstOrDefault(p => p.Product == s.Product).Name,
        },
    ];
}
