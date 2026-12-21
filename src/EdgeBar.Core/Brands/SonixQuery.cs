namespace EdgeBar.Core;

//   interface number moved. vigil-watt (MIT; GANSS capture 97 %, F108 Pro checked on the keyboard), aula-keyboard-battery-tray
//   and Aula-F75-Max-Driver (MIT; the same query and answer for the F75 Max).
//   reports and must not be written). vigil-watt (MIT; from the driver, measured at 100 %). The AULA F87 Pro V2D's receiver
//   carries 0C45:FEFE as well (aula-keyboard-battery-tray, MIT), so the receiver's own product string names the keyboard,
[BrandFamilies]
public static class SonixQuery
{
    public const int AppleVendor = 0x05AC, BorrowedReceiver = 0x024F, SonixVendor = 0x0C45, EweadnReceiver = 0xFEFE;

    public static byte[] Request()
    {
        var frame = BrandFamilies.Frame(33, 0x00, 0x20, 0x01);
        int sum = 0; for (int i = 0; i < 32; i++) sum += frame[i];
        frame[32] = (byte)sum;
        return frame;
    }

    public static BatteryRead? Battery(byte[] r)
    {
        if (r.Length < 32 || r[0] != 0x20 || r[1] != 0x01 || r[2] != 0x00 || r[3] is 0 or > 100) return null;
        int sum = 0; for (int i = 0; i < 31; i++) sum += r[i];
        return (byte)sum == r[31] ? new(r[3]) : null;
    }

    public static byte[] HuafendaRequest(int outputLength)
        => outputLength >= 65 ? BrandFamilies.Frame(65, 0x00, 0xAA, 0x10, 0x38, 0x00, 0x00, 0x00, 0x01, 0x00)
            : BrandFamilies.Frame(33, 0x00, 0xAA, 0x10, 0x18, 0x00, 0x00, 0x00, 0x00, 0x00);
    public static BatteryRead? Huafenda(byte[] r)
    {
        if (r.Length < 27 || r[0] != 0x55 || r[1] != 0x10 || r[2] < 19 || r[3] != 0x00 || r[4] != 0x00) return null;
        return r[25] is > 0 and <= 100 ? new(r[25], r[26] is 1 or 2) : null;
    }

    // receiver below), as myfinder-device-battery's docs/epomaker-hub-rongyuan.md gives them (AGPL; facts only; not
    public static readonly (int Vendor, int Product)[] HuafendaProducts =
    [
        .. new[] { 0xFEF9, 0xFEFA, 0xFEFC, 0xFEFD, 0x8006, 0x800A, 0x8009, 0x8010, 0x8100, 0x8007, 0x800B, 0x8011, 0x8012, 0x8092, 0xFEFE }.Select(product => (SonixVendor, product)),
        .. new[] { 0x8008, 0x8076, 0x8077, 0x8078, 0x8079, 0x8080, 0x8081, 0x8083, 0x8088, 0x8089, 0x808A, 0x8094, 0x8095, 0x80A1, 0x80A7, 0x80A8,
            0x80AA, 0x80AB, 0x80B2, 0x80B5, 0x80B7, 0x80BB, 0x80D3, 0x80E1, 0x8501, 0x880C }.Select(product => (SonixVendor, product)),
        (SonixVendor, 0x8032), (SonixVendor, 0x80A2),
        .. new[] { 0x8039, 0x8047, 0x80C1, 0x8016, 0x8019 }.Select(product => (SonixVendor, product)),
        (AppleVendor, 0x0250),
    ];
    private static readonly HashSet<int> HuafendaReceivers = [0xFEF9, 0xFEFA, 0xFEFC, 0xFEFD, 0x8012];
    public static bool HuafendaCollection(HidShape shape)
        => shape.Usage == 0x0061 && shape.InputLength is 33 or 65 && shape.OutputLength is 33 or 65
            && (Nut75(shape) ? Page(shape.UsagePage, 0xFF60) && shape.InputLength == 65 && shape.OutputLength == 65 && shape.Interface != 4
                : shape.Vendor == SonixVendor && HuafendaReceivers.Contains(shape.Product)
                ? Page(shape.UsagePage, 0xFF60) && shape.Interface == 3 : Page(shape.UsagePage, 0xFF68));
    public static bool TakesHuafenda(HidShape shape) => HuafendaProducts.Contains((shape.Vendor, shape.Product)) && HuafendaCollection(shape)
        || AulaKeyboard(shape) || AulaDongle(shape);

    public static bool AulaKeyboard(HidShape shape) => shape.Vendor == AulaMice.Vendor && Page(shape.UsagePage, 0xFF68) && shape.Usage == 0x0061
        && shape.InputLength is 33 or 65 && shape.OutputLength is 33 or 65 && !shape.Name.Contains("boot", StringComparison.OrdinalIgnoreCase);
    public static readonly string[] AulaDongles =
        ["AULA F108ProV2C Dongle", "AULA F108ProV2 Dongle", "AULA F87ProV2C Dongle", "AULA NOVA75 Pro", "F75 V2 Dongle", "AULA F75 V2 Dongle",
         "AULA NOVA87 Dongle", "AULA NOVA98 Dongle", "MINI60HE MAX Dongle", "MINI68HE MAX Dongle"];
    public static bool AulaDongle(HidShape shape) => shape.Vendor == SonixVendor && shape.Product == 0xFEFC
        && AulaDongles.Contains(shape.Name.Trim(), StringComparer.OrdinalIgnoreCase)
        && (Page(shape.UsagePage, 0xFF68) && shape.Usage == 0x0061 || Page(shape.UsagePage, 0xFF80) && shape.Usage is 0x0001 or 0x0071)
        && shape.InputLength is 33 or 65 && shape.OutputLength is 33 or 65;
    public static string? AulaName(HidShape shape)
    {
        if (!AulaKeyboard(shape) && !AulaDongle(shape) && !(shape.Vendor == SonixVendor && shape.Product is 0x8032 or 0x80A2)) return null;
        string name = shape.Name.Trim();
        if (name.EndsWith(" Dongle", StringComparison.OrdinalIgnoreCase)) name = name[..^" Dongle".Length].TrimEnd();
        if (name.Length == 0 || name.Equals("AULA", StringComparison.OrdinalIgnoreCase)) return "AULA Keyboard";
        return name.Contains("AULA", StringComparison.OrdinalIgnoreCase) ? name : "AULA " + name;
    }
    private static BrandWay HuafendaWay(HidShape shape)
        => new("huafenda.info", WayTransport.Output, Nut75(shape) ? Nut75Request() : HuafendaRequest(shape.OutputLength), Huafenda)
            { TimeoutMs = 600, StripZero = true, Attempts = Nut75(shape) ? 1 : 2 };
    // answers each, myfinder-device-battery's upstream-protocols.md, a contributor's capture; AGPL; facts only), so it shows no

    // read as above. myfinder-device-battery's weikav_nut75.py and upstream-protocols.md (AGPL; facts only; from a public
    public const string Nut75Name = "NUT75 2.4G";
    public static bool Nut75(HidShape shape) => shape.Vendor == SonixVendor && shape.Product == 0xFEF9 && shape.Name == Nut75Name;
    public static byte[] Nut75Request() => BrandFamilies.Frame(65, 0x00, 0xAA, 0x10, 0x30, 0x00, 0x00, 0x00, 0x01, 0x00);

    private static bool Page(int actual, int page) => actual == page || actual == ((page & 0xFF) << 8 | page >> 8);
    public static bool Collection(HidShape shape) => Page(shape.UsagePage, 0xFF60) && shape.Usage == 0x0061 && shape.InputLength == 33 && shape.OutputLength == 33;

    public static string? Named(string name)
        => name.Contains("F108", StringComparison.OrdinalIgnoreCase) ? "AULA F108 Pro"
            : name.Contains("GANSS", StringComparison.OrdinalIgnoreCase) || name.Contains("GS3104", StringComparison.OrdinalIgnoreCase) ? "GANSS GS3104T-Pro"
            : null;

    public static bool TakesBorrowed(HidShape shape) => shape.Vendor == AppleVendor && shape.Product == BorrowedReceiver && Collection(shape)
        && (shape.Interface == 3 || Named(shape.Name) is not null);
    public static bool TakesEweadn(HidShape shape) => shape.Vendor == SonixVendor && shape.Product == EweadnReceiver && Collection(shape) && shape.Interface == 3;

    private static IReadOnlyList<BrandWay> Ways(string prefix, HidShape shape) =>
        [new BrandWay(prefix + ".query", WayTransport.Output, Request(), Battery) { TimeoutMs = 800, StripZero = true }, HuafendaWay(shape)];

    public static IEnumerable<BrandFamily> Families =>
    [
        new("AULA / GANSS", TakesBorrowed, shape => Ways("sonix", shape))
        { Kind = _ => DeviceKind.Keyboard, Prefix = "sonix", DisplayName = shape => Named(shape.Name) },
        new("EWEADN", TakesEweadn, shape => Ways("eweadn", shape))
        { Kind = _ => DeviceKind.Keyboard, Prefix = "eweadn" },
        new("Huafenda keyboard", TakesHuafenda, shape => [HuafendaWay(shape)])
        { Kind = _ => DeviceKind.Keyboard, Prefix = "huafenda", DisplayName = AulaName },
    ];
}
