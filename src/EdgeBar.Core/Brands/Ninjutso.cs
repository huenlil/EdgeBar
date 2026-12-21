namespace EdgeBar.Core;

// (MIT; verified on a Sora V3 on both receiver EB02 and cable E010 in #462 and #483), and Wireless-Device-Battery-Monitor-CN's
[BrandFamilies]
public static class NinjutsoMice
{
    public const int Vendor = 0x093A;
    public const int SoraV3Receiver = 0xEB02, SoraV3Cable = 0xE010;
    public const int TenReceiver = 0xEB01, TenCable = 0xE020, TenAltCable = 0xEA01;
    public const int Pixart3Receiver = 0xEB03, Pixart3Cable = 0xE021;

    public const byte Report = 0x06, ChargingCommand = 0x11, BatteryCommand = 0x12, OnlineCommand = 0x13;
    public const int Length = 16;

    public static readonly int[] Receivers = [SoraV3Receiver, TenReceiver, Pixart3Receiver];
    public static readonly int[] Products = [SoraV3Receiver, SoraV3Cable, TenReceiver, TenCable, TenAltCable, Pixart3Receiver, Pixart3Cable];
    public static readonly (int Receiver, int Cable)[] Pairs =
    [
        (SoraV3Receiver, SoraV3Cable),
        (TenReceiver, TenCable),
        (TenReceiver, TenAltCable),
        (Pixart3Receiver, Pixart3Cable),
    ];

    public static bool IsReceiver(int product) => Receivers.Contains(product);

    public static byte[] Request(byte command) => BrandFamilies.Frame(Length, Report, command, 0x00, 0x00, 0x01);

    private static byte? Value(byte[] r, byte command)
    {
        if (r.Length < Length || r[0] != Report || r[1] != command) return null;
        if (r.AsSpan(0, Length).SequenceEqual(Request(command))) return null;
        return r[8];
    }

    public static bool? Online(byte[] r) => Value(r, OnlineCommand) switch { 0 => false, 1 => true, _ => null };

    public static BatteryRead? Battery(byte[] r) => Value(r, BatteryCommand) is > 0 and <= 100 and var level ? new(level) : null;

    public static bool? Charging(byte[] r) => Value(r, ChargingCommand) is { } state ? state != 0 : null;

    public static bool Takes(HidShape shape) => shape.Vendor == Vendor && Products.Contains(shape.Product)
        && MouseShapes.Collection(shape, 0xFF01, 0x0001) && shape.FeatureLength >= Length;

    private static string? DisplayName(HidShape shape) => shape.Product switch
    {
        SoraV3Receiver or SoraV3Cable => "Ninjutso Sora V3",
        TenReceiver or TenCable or TenAltCable => shape.Name.Length > 0 ? null : "Ninjutso TEN / TEN AIR",
        _ => null,
    };

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Ninjutso", Takes, shape =>
        {
            bool receiver = IsReceiver(shape.Product);
            return
            [
                new BrandWay("ninjutso.pixart", WayTransport.Feature, Request(BatteryCommand), Battery)
                {
                    GapMs = 60,
                    Attempts = 4,
                    Gate = receiver ? Request(OnlineCommand) : null,
                    Gated = receiver ? Online : null,
                    Then = Request(ChargingCommand),
                    Charging = Charging,
                },
            ];
        })
        {
            Kind = _ => DeviceKind.Mouse,
            Prefix = "ninjutso",
            DisplayName = DisplayName,
        },
    ];
}
