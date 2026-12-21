namespace EdgeBar.Core;

[BrandFamilies]
public static class Bytech372E
{
    public const int Vendor = 0x372E, AulaHeroCable = 0x103E;
    public const string ReceiverFallback = "8K Wireless Keyboard";

    public static readonly (ulong Uuid, string Name)[] Uuids =
    [
        (0x12000000000A, "AULA HERO 68 Air"), (0x120000000010, "AULA HERO 68 XS"), (0x120000000015, "AULA HERO 75 HE"),
        (0x120000000004, "AULA HERO 68 MINI Air"), (0x120000000040, "AULA HERO 75 Air"), (0x11000000000F, "AULA Keyboard"),
        (0x14000000000C, "GravaStar Mercury K98 Pro"), (0x150000000019, "GravaStar Mercury K98 Pro"), (0x14000000000E, "GravaStar Mercury K98 Pro"),
        (0x14000000000F, "GravaStar Mercury K98 Pro"), (0x140000000012, "GravaStar Mercury K98 Pro"),
    ];
    public static string ModelOf(ulong uuid) => Uuids.FirstOrDefault(u => u.Uuid == uuid).Name ?? "";

    public static byte[] Packet(byte reportId, byte command, byte argument, params byte[] data)
    {
        var frame = BrandFamilies.Frame(64, [reportId, command, argument, 0x00, 0x01, 0x00, (byte)data.Length, .. data]);
        int sum = reportId; for (int i = 1; i < 63; i++) sum += frame[i];
        frame[63] = (byte)(0xFF - sum % 256);
        return frame;
    }
    public static byte[] UuidRequest(byte reportId) => Packet(reportId, 0x82, 0x01, new byte[6]);
    public static ulong? Uuid(byte[] r)
    {
        if (r.Length < 13 || r[1] != 0x82 || r[2] != 0x01 || r[6] != 6) return null;
        ulong uuid = 0;
        for (int i = 7; i < 13; i++) uuid = uuid << 8 | r[i];
        return uuid == 0 ? null : uuid;
    }

    public static bool Cable(HidShape s) => s.Vendor == Vendor && s.Product != GravaStar.K98ProReceiver && !GravaStar.K98ProCables.Contains(s.Product)
        && !EweadnMice.BeiyinReceivers.Contains(s.Product) && MouseShapes.Collection(s, 0xFF60, 0x61) && s.OutputLength >= 64 && s.InputLength >= 9
        && s.OutputIds.Any(id => id != 0);

    private static string? NameOf(HidShape s)
    {
        string name = s.Name.Trim();
        return s.Product == AulaHeroCable && name.Length > 0 && !name.StartsWith("AULA", StringComparison.OrdinalIgnoreCase) ? "AULA " + name : null;
    }

    public static IEnumerable<BrandFamily> Families =>
    [
        new("Bytech keyboard (372E)", Cable, s => s.OutputIds.Where(id => id != 0).Order().Take(1)
            .Select(id => new BrandWay("bytech.battery", WayTransport.Output, AtkOfficial.BytechRequest(id, id), AtkOfficial.BytechBattery) { TimeoutMs = 600 })
            .ToList())
        { Kind = _ => DeviceKind.Keyboard, Prefix = "bytech372e", DisplayName = NameOf },
    ];
}
