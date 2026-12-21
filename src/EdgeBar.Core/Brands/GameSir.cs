namespace EdgeBar.Core;

//   zeros) is no answer. From WWWyyy452/GamesirBatteryTray (MIT; Nova 2 on 3537:1098, checked against GameSir Connect). On
//   its cable (3537:100F) the Nova 2 Lite answers FF at 19: charging, no percent (YesCharge, MIT, on hardware). A percent of 0
//   before the controller is ready, not a level (vigil-watt's GameSir notes, MIT). From agnostos-t/gamesir-battery-tray (MIT;
[BrandFamilies]
public static class GameSir
{
    public const int Vendor = 0x3537;
    public const int TarantulaCe = 0x103D;

    public static bool StatusCollection(HidShape shape) => shape.Vendor == Vendor && shape.UsagePage is 0xFF7A or 0x7AFF && shape.Usage == 0x0001
        && shape.InputLength >= 65 && shape.OutputLength >= 65;
    public static bool HeartbeatCollection(HidShape shape) => shape.Vendor == Vendor && shape.UsagePage is 0xFFF0 or 0xF0FF && shape.Usage == 0x0040
        && shape.InputLength >= (shape.Product == TarantulaCe ? 29 : 37);

    public static byte[] StatusRequest() => BrandFamilies.Frame(4, 0x00, 0x01, 0x01, 0x00);
    public static BatteryRead? Status(byte[] r)
    {
        if (r.Length < 20 || r[0] != 0x00) return null;
        if (r.AsSpan(1, 6).IndexOfAnyExcept((byte)0) < 0) return null;
        if (r[1] == 0x01 && r[2] == 0x01 && r.AsSpan(3).IndexOfAnyExcept((byte)0) < 0) return null;
        if (r[19] == 0xFF) return new(null, Charging: true);
        return r[19] is > 0 and <= 100 ? new(r[19]) : null;
    }

    public static byte[] Heartbeat() => [0x0F, 0xF2, 0x00];
    public static BatteryRead? Report(byte[] r, bool tarantulaCe)
    {
        int level = tarantulaCe ? 28 : 36, charge = level - 1;
        if (r.Length <= level || r[0] != 0x12 || r[level] is 0 or > 100) return null;
        return new(r[level], (r[charge] & 0x01) != 0);
    }

    public static IEnumerable<BrandFamily> Families =>
    [
        new("GameSir", shape => StatusCollection(shape) || HeartbeatCollection(shape), shape =>
        {
            if (StatusCollection(shape)) return [new BrandWay("gamesir.status", WayTransport.Output, StatusRequest(), Status) { TimeoutMs = 800 }];
            bool tarantulaCe = shape.Product == TarantulaCe;
            return [new BrandWay("gamesir.heartbeat", WayTransport.OutputListen, Heartbeat(), r => Report(r, tarantulaCe)) { TimeoutMs = 600 }];
        })
        { Kind = _ => DeviceKind.Controller, Prefix = "gamesir" },
    ];
}
