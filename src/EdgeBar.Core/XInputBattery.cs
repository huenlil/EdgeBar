namespace EdgeBar.Core;

public static class XInputBattery
{
    public const int Microsoft = 0x045E, Receiver360 = 0x0719;
    public const ushort Wireless = 0x0002;
    public const byte Disconnected = 0x00, Wired = 0x01, Alkaline = 0x02, NiMH = 0x03;

    public static bool Receiver360Slot(ushort productId, ushort flags) => productId == 0 && (flags & Wireless) != 0;

    public static BatteryRead? Battery(byte type, byte level)
    {
        if (type == Disconnected) return null;
        if (type == Wired) return new(null, Charging: true);
        if (type is not (Alkaline or NiMH) || level > 3) return new(null);
        return new(level switch { 0 => 10, 1 => 40, 2 => 70, _ => 100 }, Accuracy: BatteryAccuracy.Steps);
    }
}
