namespace EdgeBar.Core;

// vigil-watt's darkrim.md and DarkrimCodec.cs (MIT; measured: FE 00 11 00 03 00 00 03 00 01 01 5A 98 B4, 90 %).
[BrandFamilies]
public static class Darkrim
{
    public const int Vendor = 0x3654, Shadow = 0x6901;

    public static byte[] Request() => BrandFamilies.Frame(65, 0x00, 0xFE, 0x00, 0x10, 0x00, 0x02, 0x00, 0x00, 0x03, 0x00, 0x09, 0x01, 0x00, 0xE2, 0x3C);

    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (byte b in data)
        {
            crc ^= (ushort)(b << 8);
            for (int i = 0; i < 8; i++) crc = (crc & 0x8000) != 0 ? (ushort)(crc << 1 ^ 0x1021) : (ushort)(crc << 1);
        }
        return crc;
    }

    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length < 11 || r[0] != 0xFE || r[2] != 0x11) return null;
        int length = r[7], end = 9 + length;
        if (length < 3 || end + 2 > r.Length || Crc16(r.AsSpan(0, end)) != (r[end] << 8 | r[end + 1]) || r[9] != 0x01) return null;
        int values = Math.Min(r[10], length - 2);
        if (values < 1) return null;
        var read = r.AsSpan(11, Math.Min(values, 2)).ToArray().Where(value => (value & 0x7F) is > 0 and <= 100).ToList();
        if (read.Count > 0) return new(read.Min(value => value & 0x7F), read.Any(value => (value & 0x80) != 0));
        return values > 1 && r.AsSpan(11, Math.Min(values, 3)).IndexOfAnyExcept((byte)0) < 0 ? new(null, Asleep: true) : null;
    }

    private static bool Takes(HidShape s) => s.Vendor == Vendor && s.Product == Shadow && HeadsetPages.Is(s, 0xFF02) && s.Usage == 0x0002
        && s.Interface is 3 or -1 && s.OutputLength >= 65 && s.InputLength >= 65;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("DARKRIM", Takes, _ => [new BrandWay("darkrim.basicinfo", WayTransport.Output, Request(), Battery) { TimeoutMs = 1000, StripZero = true }])
        { Kind = _ => DeviceKind.Headphones, Prefix = "darkrim", StandAsideFor = ["DARKRIM.exe"] },
    ];
}
