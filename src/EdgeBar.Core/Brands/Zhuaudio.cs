namespace EdgeBar.Core;

// research/families-2026-11.md; AGPL, facts only), so those are not asked. XearONE
[BrandFamilies]
public static class Zhuaudio
{
    public const int Vendor = 0x3654, ZhubDongle = 0x5055;
    public const byte Report = 0xCD, LinkCommand = 0x02, PropertyQuery = 0xFE, BatteryProperty = 0x07;

    public static ushort Crc(ReadOnlySpan<byte> data)
    {
        ushort crc = 0;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (ushort)(crc >> 1 ^ 0xA001) : (ushort)(crc >> 1);
        }
        return crc;
    }

    public static byte[] DongleRequest(byte command)
    {
        ushort crc = Crc([0x01, command]);
        return BrandFamilies.Frame(64, Report, 0x07, 0xAA, 0x5A, 0xCC, (byte)crc, (byte)(crc >> 8), 0x01, command);
    }

    public static byte[] PropertyRequest(byte property)
        => BrandFamilies.Frame(64, Report, 0xEE, 0x80, 0x00, 0x06, 0x00, 0xFF, 0x01, 0x02, PropertyQuery, property, 0xAA);

    public static byte[]? DongleAnswer(byte[] r, byte command)
    {
        for (int at = 1; at <= 3 && at + 7 <= r.Length; at++)
        {
            if (r[at] != 0xAA || r[at + 1] != 0xCC) continue;
            int p = r[at + 3];
            if (p is < 1 or > 57 || at + 6 + p > r.Length || r[at + 6] != command) continue;
            ushort crc = (ushort)(r[at + 4] | r[at + 5] << 8);
            bool sound = Crc(r.AsSpan(at + 6, p)) == crc || at + 7 + p <= r.Length && Crc(r.AsSpan(at + 6, p + 1)) == crc;
            if (sound) return r.AsSpan(at + 7, p - 1).ToArray();
        }
        return null;
    }

    public static bool? Linked(byte[] r) => DongleAnswer(r, LinkCommand) is { Length: > 0 } data ? data[0] == 1 : null;

    public static byte[]? HeadsetAnswer(byte[] r, byte command, int? first = null)
    {
        for (int at = 1; at <= 3 && at + 5 <= r.Length; at++)
        {
            if (r[at] is not (0xEE or 0xEA) || r[at + 1] != 0x80) continue;
            int length = r[at + 3] | r[at + 4] << 8, start = at + 5, end = start + length;
            if (length < 5 || length > 58 || end > r.Length) continue;
            for (int f = start; f + 4 < end;)
            {
                if (r[f] != 0xFF) { f++; continue; }
                int n = r[f + 2], close = f + 3 + n;
                if (n < 1 || close >= end || r[close] != 0xAA) { f++; continue; }
                if (r[f + 3] == command && (first is null || n >= 2 && r[f + 4] == first)) return r.AsSpan(f + 4, n - 1).ToArray();
                f = close + 1;
            }
        }
        return null;
    }

    public static BatteryRead? Battery(byte[] r)
    {
        var data = HeadsetAnswer(r, PropertyQuery, BatteryProperty) is { } property ? property[1..] : HeadsetAnswer(r, BatteryProperty);
        if (data is not { Length: >= 3 }) return null;
        int percent = data[0] & 0x7F;
        return percent is > 0 and <= 100 ? new(percent, (data[0] & 0x80) != 0) : null;
    }

    public static readonly (int Vendor, int Product)[] CmediaHeadsets =
        [(0x20F8, 0xA962), (0x20F8, 0xA963), (0x20F8, 0xA964), (0x046A, 0x01ED), (0x4C4A, 0x4255)];
    public static byte[] CmediaRequest() => BrandFamilies.Frame(64, 0x55, 0x65, 0x01);
    public static BatteryRead? CmediaBattery(byte[] r) => CmediaBattery(r, allowZero: false);
    internal static BatteryRead? CmediaBattery(byte[] r, bool allowZero)
    {
        if (r.Length < 4 || r[0] != 0x55 || r[1] != 0x65) return null;
        int level = r[2], state = r[3];
        if (state == 0x1A) return new(null, Asleep: true);
        if (state is not (0x02 or 0x03 or 0x04) || level > 100 || level == 0 && !allowZero) return null;
        return new(level, state == 0x03);
    }

    private static bool TakesCmedia(HidShape s) => CmediaHeadsets.Contains((s.Vendor, s.Product)) && HeadsetPages.Vendor(s) && (s.OutputIds.Contains(0x55) || s.Unlisted(0x55))
        && s.OutputLength >= 64 && s.InputLength >= 4;

    private static bool Takes(HidShape s) => s.Vendor == Vendor && s.Product == ZhubDongle && HeadsetPages.Vendor(s) && s.OutputIds.Contains(Report)
        && s.OutputLength >= 64 && s.InputLength >= 16;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("ZhuAudio", Takes, _ =>
        [
            new BrandWay("zhuaudio.battery", WayTransport.Output, PropertyRequest(BatteryProperty), Battery)
            {
                Gate = DongleRequest(LinkCommand), Gated = Linked, TimeoutMs = 1000,
            },
        ])
        { Kind = _ => DeviceKind.Headphones, Prefix = "zhuaudio" },
        new("ZhuAudio C-Media", TakesCmedia, _ => [new BrandWay("zhuaudio.cmedia", WayTransport.Output, CmediaRequest(), CmediaBattery) { TimeoutMs = 800, Undeclared = true }])
        { Kind = _ => DeviceKind.Headphones, Prefix = "zhuaudio" },
    ];
}
