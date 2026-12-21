namespace EdgeBar.Core;

// headset asleep; any other refusal is no reading (the other address may be the headset's). From HaloBattery's jabra.py (MIT;
[BrandFamilies]
public static class Jabra
{
    public const int Vendor = 0x0B0E;
    public const byte Dongle = 0x04, Usb = 0x08;
    private const byte Sequence = 0x20;
    public static readonly int[] OnUsb = [0x2519];

    public static byte[] Request(byte to) => BrandFamilies.Frame(7, 0x05, to, 0x00, Sequence, 0x46, 0x12, 0x02);

    public static Func<byte[], BatteryRead?> Battery(byte from) => r =>
    {
        if (r.Length < 9 || r[0] != 0x05 || r[1] != 0x00 || r[2] != from || r[3] != Sequence || (r[4] & 0xC0) != 0xC0) return null;
        if (r[5] == 0xFE) return from == Dongle && r[6] == 0xF3 ? new BatteryRead(null, Asleep: true) : null;
        int length = r[4] & 0x3F;
        if (r[5] != 0x12 || r[6] != 0x02 || length < 8 || length + 1 > r.Length) return null;
        return r[8] is > 0 and <= 100 ? new(r[8], (r[7] & 0x01) != 0) : null;
    };

    private static bool Takes(HidShape s) => s.Vendor == Vendor && HeadsetPages.Is(s, 0xFF00) && s.Usage is 0x0001 or 0x0005
        && s.OutputLength >= 64 && s.InputLength >= 64;

    private static IReadOnlyList<BrandWay> Ways(HidShape s)
    {
        BrandWay dongle = new("jabra.dongle", WayTransport.Output, Request(Dongle), Battery(Dongle)) { TimeoutMs = 800 },
            usb = new("jabra.usb", WayTransport.Output, Request(Usb), Battery(Usb)) { TimeoutMs = 800 };
        return OnUsb.Contains(s.Product) ? [usb, dongle] : [dongle, usb];
    }

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Jabra", Takes, Ways) { Kind = _ => DeviceKind.Headphones, Prefix = "jabra" },
    ];
}
