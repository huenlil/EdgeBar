namespace EdgeBar.Core;

// asus.py (MIT) reads it, from G-Helper's reading of the model corrected on the reporter's headset (3743 mV at 50 %, 3831 mV
[BrandFamilies]
public static class AsusStrixGo
{
    public const int Vendor = 0x0B05, Dongle = 0x18D6, Cable = 0x18D7;

    public static byte[] Request() => BrandFamilies.Frame(64, 0xFF, 0x08, 0x00, 0xFD, 0x04, 0x12, 0xF1, 0x03, 0x52, 0x01);

    public static Func<byte[], BatteryRead?> Battery(bool cable) => r =>
    {
        if (r.Length < 13 || r[0] != 0xFF) return null;
        if (r[1] == 0x00 && r[2] == 0x00 && r[3] == 0x00) return new(null, Asleep: true);
        if (r[1] != 0x1B) return null;
        int millivolts = r[11] | r[12] << 8;
        if (millivolts is < 3000 or > 4500) return null;
        bool charging = cable || r[9] == 0x0A;
        if (r[9] == 0x0A && millivolts < 4100) millivolts -= 160;
        int level = millivolts >= 4096 ? 100 : millivolts >= 3800 ? 75 : millivolts >= 3700 ? 50 : millivolts >= 3500 ? 25 : 10;
        return new(level, charging, Accuracy: BatteryAccuracy.Voltage);
    };

    private static bool Takes(HidShape s) => s.Vendor == Vendor && s.Product is Dongle or Cable && HeadsetPages.Vendor(s) && s.FeatureLength >= 64;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("ASUS Headset", Takes, s => [new BrandWay("asus-headset.status", WayTransport.Feature, Request(), Battery(s.Product == Cable)) { GapMs = 35 }])
        { Kind = _ => DeviceKind.Headphones, Prefix = "asus-headset", DisplayName = _ => "ROG Strix Go 2.4" },
    ];
}
