namespace EdgeBar.Core;

public static class MouseShapes
{
    public static bool Is(int value, int documented) => value == documented || value == Swap(documented);
    private static int Swap(int value) => (value & 0xFF) << 8 | (value >> 8 & 0xFF);
    public static bool Collection(HidShape shape, int page, int usage) => Is(shape.UsagePage, page) && Is(shape.Usage, usage);
    public static bool VendorPage(HidShape shape) => shape.UsagePage >= 0xFF00 || (shape.UsagePage & 0xFF) == 0xFF;

    public static byte[] Request83() => BrandFamilies.Frame(65, 0x00, 0x00, 0x00, 0x02, 0x02, 0x00, 0x83);
    public static BatteryRead? Battery83(byte[] r)
    {
        if (r.Length < 9 || r[0] != 0x00 || r[5] != 0x00 || r[6] != 0x83) return null;
        if (r[1] == 0xA4) return new(null, Asleep: true);
        return r[1] == 0xA1 && r[8] is > 0 and <= 100 ? new(r[8], r[7] == 1) : null;
    }
}
