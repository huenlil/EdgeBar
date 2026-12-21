namespace EdgeBar.Core;

//   BlueEve04/G3M-PRO-Controller (MIT; their author's notes say it was used on Windows), not measured by a user.
//   zcmk123/cherry-battery-state (MIT) and a contributor's readings (55 %, 58 % charging, 63 % on the cable, a few points from
// All three as myfinder-device-battery gives them (aula_mouse.py, g3m.py, cherry.py and upstream-protocols.md; AGPL, facts only).
[BrandFamilies]
public static class Report04Status
{
    public const int EvisionVendor = 0x320F, AulaV9ProPlus = 0x22BA, HecateG3m = 0x706E;
    public const int CherryVendor = 0x046A, CherryMx2Dongle = 0x01E0, CherryMx2Cable = 0x01DE;

    public static byte[] AulaRequest() => BrandFamilies.Frame(64, 0x04, 0x00, 0x00, 0x1A, 0x00);
    public const int Aula8KDongle = 0x22A0;
    public static readonly int[] AulaCables = [0x22B6, 0x22B7, 0x22B8];
    public static byte[] VisionRequest(bool cable) => BrandFamilies.Frame(64, 0x04, 0x00, 0x00, 0x1A, (byte)(cable ? 0x38 : 0x18));
    public static byte[] SumRequest()
    {
        var frame = BrandFamilies.Frame(64, 0x04, 0x00, 0x00, 0x1A, 0x06);
        int sum = 0;
        for (int i = 3; i < 64; i++) sum += frame[i];
        frame[1] = (byte)sum; frame[2] = (byte)(sum >> 8);
        return frame;
    }

    public static BatteryRead? Aula(byte[] r)
        => r.Length >= 10 && r[0] == 0x04 && r[1] == 0x00 && r[2] == 0x00 && r[3] == 0x1A && r[8] is > 0 and <= 100 && r[9] <= 1
            ? new(r[8], r[9] == 1) : null;
    public static BatteryRead? Vision(byte[] r)
        => r.Length >= 10 && r[0] == 0x04 && r[1] == 0x00 && r[2] == 0x00 && r[3] == 0x1A && r[8] is > 0 and <= 100 ? new(r[8], r[9] == 1) : null;
    public static BatteryRead? Hecate(byte[] r)
        => r.Length >= 10 && r[0] == 0x04 && r[3] == 0x1A && r[7] is not (0xFE or 0xFF) && r[8] is > 0 and <= 100 ? new(r[8]) : null;
    public static BatteryRead? Cherry(byte[] r)
    {
        var head = SumRequest();
        if (r.Length < 10 || !r.AsSpan(0, 5).SequenceEqual(head.AsSpan(0, 5)) || r[7] != 0 || r[9] > 1) return null;
        return r[8] is > 0 and <= 100 ? new(r[8], r[9] == 1) : null;
    }

    private static bool Collection(HidShape s) => s.UsagePage == 0xFF1C && s.Usage == 0x0092 && s.InputLength == 64 && s.OutputLength == 64;
    private static bool Named(HidShape s, string name) => s.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase);

    public static bool TakesAula(HidShape s) => s.Vendor == EvisionVendor && s.Product == AulaV9ProPlus && Collection(s)
        && s.Interface is 1 or -1 && Named(s, "AULA-V9Pro+");
    private static bool AulaNamed(HidShape s) => s.Name.TrimStart().StartsWith("AULA", StringComparison.OrdinalIgnoreCase);
    public static bool TakesAulaVision(HidShape s) => s.Vendor == EvisionVendor && Collection(s) && AulaNamed(s) && !TakesAula(s)
        && (s.Product is AulaV9ProPlus or Aula8KDongle || AulaCables.Contains(s.Product));
    private static string AulaVisionName(HidShape s) => s.Product != Aula8KDongle && s.Name.Trim()[4..].TrimStart('-', ' ') is { Length: > 0 } model
        ? "AULA " + model : AulaMice.MouseFallback;
    public static bool TakesHecate(HidShape s) => s.Vendor == EvisionVendor && s.Product == HecateG3m && Collection(s);
    public static bool TakesCherry(HidShape s) => s.Vendor == CherryVendor && Collection(s) && s.Interface is 1 or -1 && s.Product switch
    {
        CherryMx2Dongle => Named(s, "MX 2.0S Pro Dongle"),
        CherryMx2Cable => Named(s, "MX 2.0S WL Pro"),
        _ => false
    };

    public static IEnumerable<BrandFamily> Families =>
    [
        new("AULA V9Pro+", TakesAula, _ => [new BrandWay("aula.v9proplus", WayTransport.Output, AulaRequest(), Aula) { TimeoutMs = 700 }])
        { Kind = _ => DeviceKind.Mouse, Prefix = "aula-v9", DisplayName = _ => "AULA V9Pro+" },
        new("AULA vision mouse", TakesAulaVision, s => [new BrandWay("aula.vision", WayTransport.Output, VisionRequest(AulaCables.Contains(s.Product)), Vision) { TimeoutMs = 700 }])
        { Kind = _ => DeviceKind.Mouse, Prefix = "aula-v9", DisplayName = AulaVisionName },
        new("HECATE G3M PRO", TakesHecate, _ => [new BrandWay("hecate.g3m", WayTransport.Output, SumRequest(), Hecate) { TimeoutMs = 700 }])
        { Kind = _ => DeviceKind.Mouse, Prefix = "hecate-g3m", DisplayName = _ => "HECATE G3M PRO" },
        new("CHERRY MX 2.0S", TakesCherry, _ => [new BrandWay("cherry.mx2s", WayTransport.Output, SumRequest(), Cherry) { TimeoutMs = 1000 }])
        { Kind = _ => DeviceKind.Keyboard, Prefix = "cherry-mx2s", DisplayName = _ => "CHERRY MX 2.0S WL Pro" },
    ];
}
