namespace EdgeBar.Core;

public static class AppleMagic
{
    public const int BluetoothVendor = 0x004C, UsbVendor = 0x05AC;
    public const byte BatteryReport = 0x90;
    private const byte ExternalPower = 0x02;

    public sealed record Model(int Product, string Name, DeviceKind Kind);

    private static readonly Model[] Models =
    [
        new(0x0265, "Magic Trackpad", DeviceKind.Mouse),
        new(0x0324, "Magic Trackpad", DeviceKind.Mouse),
        new(0x0269, "Magic Mouse", DeviceKind.Mouse),
        new(0x0323, "Magic Mouse", DeviceKind.Mouse),
        new(0x0267, "Magic Keyboard", DeviceKind.Keyboard),
        new(0x026C, "Magic Keyboard", DeviceKind.Keyboard),
        new(0x029C, "Magic Keyboard", DeviceKind.Keyboard),
        new(0x029A, "Magic Keyboard", DeviceKind.Keyboard),
        new(0x029F, "Magic Keyboard", DeviceKind.Keyboard),
        new(0x0320, "Magic Keyboard", DeviceKind.Keyboard),
        new(0x0321, "Magic Keyboard", DeviceKind.Keyboard),
        new(0x0322, "Magic Keyboard", DeviceKind.Keyboard),
    ];

    public static Model? Find(int vendor, int product)
        => vendor is BluetoothVendor or UsbVendor ? Array.Find(Models, model => model.Product == product) : null;

    public static bool Collection(int vendor, int product, IReadOnlySet<byte> inputIds, int inputLength)
        => Find(vendor, product) is not null && inputIds.Contains(BatteryReport) && inputLength >= 3;

    public static BatteryRead? Battery(byte[] report)
    {
        if (report.Length < 3 || report[0] != BatteryReport || report[2] > 100) return null;
        return new(report[2], Charging: (report[1] & ExternalPower) != 0);
    }
}
