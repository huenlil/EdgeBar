namespace EdgeBar.Core;

internal static class HeadsetPages
{
    public static bool Is(HidShape shape, int page) => shape.UsagePage == page || shape.UsagePage == ((page & 0xFF) << 8 | page >> 8);
    public static bool Vendor(HidShape shape) => shape.UsagePage >> 8 == 0xFF || (shape.UsagePage & 0xFF) == 0xFF;
}
