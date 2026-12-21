namespace EdgeBar.Core;

// From mousedock's RkKeyboardProtocol.cs (MIT; taken from RK's own Windows driver, CDev3632::GetPower). A zero percent
[BrandFamilies]
public static class RkKeyboard
{
    public const int Vendor = 0x258A;
    public static readonly int[] Receivers = [0x01BB, 0x0233];
    public const byte Identity = 0x05, Battery = 0x4A;
    private static readonly byte[] R98ProV2 = [0x0A, 0x00, 0x00, 0x00, 0x00, 0x46];

    public static byte[] Request(byte command)
    {
        var frame = BrandFamilies.Frame(20, 0x13, command, 0x01);
        frame[19] = (byte)(0x13 + command + 1);
        return frame;
    }

    private static bool Valid(byte[] r, byte command, byte length)
    {
        if (r.Length != 20 || r[0] != 0x13 || r[1] != command || r[2] != 0x01 || r[3] != 0x00 || r[4] != length) return false;
        int sum = 0;
        for (int i = 0; i < 19; i++) sum += r[i];
        return (byte)sum == r[19];
    }

    public static bool? IsR98ProV2(byte[] r) => Valid(r, Identity, 6) && r.AsSpan(5, 6).SequenceEqual(R98ProV2) ? true : null;
    public static BatteryRead? Level(byte[] r) => Valid(r, Battery, 2) && r[5] is > 0 and <= 100 ? new(r[5]) : null;

    private static bool Takes(HidShape s) => s.Vendor == Vendor && Receivers.Contains(s.Product) && s.UsagePage == 0xFF02 && s.Usage == 0x0002
        && s.InputLength == 20 && s.OutputLength == 20;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("RK", Takes,
            _ => [new BrandWay("rk.r98pro", WayTransport.Output, Request(Battery), Level) { Gate = Request(Identity), Gated = IsR98ProV2, TimeoutMs = 1000 }])
        { Kind = _ => DeviceKind.Keyboard, Prefix = "rk", DisplayName = _ => "RK R98Pro V2" },
    ];
}
