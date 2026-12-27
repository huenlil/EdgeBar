namespace EdgeBar.Core;

//   MIT License; see ThirdPartyNotices.txt), whose flow, battery features and voltage curve are ported; the HID++ 1.0 battery
//   headsets' names: as myfinder-device-battery's logitech.py reads them (AGPL; facts only).
// - Razer: after razer-battery-report by Timofey Gelazoniya (https://github.com/xzeldon/razer-battery-report, MIT License;
// - ATK/VXE (Nordic "BitMouse") and Compx frames: after Lkig/ATK-A9-Battery and cobanov/atkctl (MIT); Inphic IN9: after
//   InphicBatteryTray by Tan-TanZi (MIT). See ThirdPartyNotices.txt.
//   Rockeyxx/aj179-linux (MIT; see ThirdPartyNotices.txt) and a read-only PoC on a 249A:5C2F / M041 dongle — not the AJ 8K
// - After HaloBattery (https://github.com/HeyOkay/HaloBattery, MIT; see ThirdPartyNotices.txt): the Compx 17-byte frame's
// - After vigil-watt (https://github.com/evren-oct/vigil-watt, MIT): the ATK, HECATE and VGN collections for the Compx frame,
//   (https://github.com/marsuyone/mchose-battery-tray, no license; the bytes only), with HaloBattery's mchose_kb.py (the K87)
//   alexfrih/mchose-linux lists it (MIT; names only).
// - Rapoo's first generation: after mousectl's rapoo_vt3pro driver (https://github.com/D3m0nZOnFire/mousectl, MIT).
//   after incconutwo's and misaka310's mouse-battery-tray (MIT). Rapoo: also Iris-0109's rapoo-tray (MIT). The LAMZU Inca on
//   the 0x83 exchange: Fan4Metal's mouse_tray and MouseDock's device table (MIT) list it.
//   table (Fan4Metal's mouse_tray, no license), the Steam Controller puck's reports (SDL) and the PULSE 3D's status report
// - The models added later to brands already read, each noted where it is: HaloBattery (MIT: the Compx pairs of pulsar.py and
//   the Logitech headsets, Rapoo's V700DIY, the Razer ids), MouseDock (MIT: its verified profiles, the G7's
//   cable rule, the 3554:FA09 frames), vigil-watt (MIT: Rapoo's collection, the 3554:FA09 model codes), Klegus/mchose-macos
//   and NaoCoding/ShowMeTheConnection (MIT), G-Helper (GPL, facts only) and wzk112/MchoseHub (no license, ids only).

public enum BatteryAccuracy { Exact, Steps, Voltage }

public readonly record struct BatteryRead(int? Percent, bool Charging = false, BatteryAccuracy Accuracy = BatteryAccuracy.Exact, bool Asleep = false)
{
    public IReadOnlyList<PartBattery>? Parts { get; init; }
    public string? Model { get; init; }
}

public static class UsagePages
{
    public static int Swapped(int page) => (page & 0xFF) << 8 | page >> 8 & 0xFF;
    public static bool Is(int reported, int page) => reported == page || reported == Swapped(page);
    public static bool Vendor(int reported) => reported >= 0xFF00 || Swapped(reported) >= 0xFF00;
}

public static class Hidpp
{
    public const int Vendor = 0x046D;
    public const byte Short = 0x10, Long = 0x11;
    public const byte SoftwareId = 0x0E;
    public const int ShortLength = 7, LongLength = 20;
    public const int DeviceInfo = 0x0003, DeviceName = 0x0005, BatteryStatus = 0x1000, BatteryVoltage = 0x1001, UnifiedBattery = 0x1004, AdcMeasurement = 0x1F20;
    // Error codes (Solaar's hidpp10_constants ErrorCode, as myfinder-device-battery's logitech.py reads them; AGPL, facts only):
    public const int InvalidSubId = 0x01, ConnectFail = 0x04, UnknownDevice = 0x08, ResourceError = 0x09;

    public enum PingError { Empty, Off, Legacy, Other }
    public static PingError Ping(int code) => code switch
    {
        UnknownDevice => PingError.Empty, ResourceError or ConnectFail => PingError.Off, InvalidSubId => PingError.Legacy, _ => PingError.Other
    };

    public const int RequestTimeoutMs = 600, PingTimeoutMs = 2000;
    public static int PingTimeout(bool silent) => silent ? RequestTimeoutMs : PingTimeoutMs;

    // (myfinder-device-battery's logitech.py after HeadsetControl; AGPL, facts only). Taken by its shape too: it must declare
    public const int G535 = 0x0AC4;
    public static bool HeadsetCollection(int product, int usagePage, int usage, int inputLength, IReadOnlySet<byte> outputIds)
        => (product == G535 ? usagePage == 0x000C && usage == 0x0001 : UsagePages.Is(usagePage, 0xFF43) && usage == 0x0202)
            && inputLength >= LongLength && outputIds.Contains(Long);

    public static string? HeadsetName(int product) => product switch
    {
        0x0A66 => "Logitech G533", 0x0AC4 => "Logitech G535", 0x0A5C => "Logitech G633", 0x0A89 => "Logitech G635", 0x0A5B => "Logitech G933",
        0x0A87 => "Logitech G935", 0x0AB5 or 0x0AFE or 0x0B1F => "Logitech G733", 0x0AA7 => "Logitech G PRO", 0x0AAA or 0x0ABA => "Logitech G PRO X",
        0x0AFB or 0x0AFC => "Logitech G PRO X 2", _ => null
    };

    public static bool IsReceiver(int product, string productName) => product is >= 0xC500 and <= 0xC5FF || productName.Contains("receiver", StringComparison.OrdinalIgnoreCase);
    public static IReadOnlyList<byte> Indices(bool receiver) => receiver ? [1, 2, 3, 4, 5, 6] : [0xFF];

    public static byte[] Request(byte device, byte feature, int function, params byte[] parameters)
    {
        var message = new byte[LongLength];
        message[0] = Long; message[1] = device; message[2] = feature; message[3] = (byte)((function << 4) | SoftwareId);
        Array.Copy(parameters, 0, message, 4, Math.Min(parameters.Length, LongLength - 4));
        return message;
    }

    public static (byte[]? Reply, int? Error) Match(byte[] report, byte device, byte feature, int function)
    {
        byte fsw = (byte)((function << 4) | SoftwareId);
        if (report.Length < 6 || report[0] is not (Short or Long) || report[1] != device) return (null, null);
        if (report[2] == feature && report[3] == fsw) return (report[4..], null);
        if (report[0] == Long && report[2] == 0xFF && report[3] == feature && report[4] == fsw) return (null, report[5]);
        if (report[0] == Short && report[2] == 0x8F && report[3] == feature && report[4] == fsw) return (null, report[5]);
        return (null, null);
    }

    public static byte[] FeatureParameters(int feature) => [(byte)(feature >> 8), (byte)feature];

    private static readonly (int Millivolts, int Percent)[] Curve =
        [(4186, 100), (4067, 90), (3989, 80), (3922, 70), (3859, 60), (3811, 50), (3778, 40), (3751, 30), (3717, 20), (3671, 10), (3646, 5), (3579, 2), (3500, 0)];
    public static int VoltageToPercent(int millivolts)
    {
        if (millivolts >= Curve[0].Millivolts) return 100;
        for (int i = 1; i < Curve.Length; i++)
        {
            var (high, highPercent) = Curve[i - 1]; var (low, lowPercent) = Curve[i];
            if (millivolts >= low) return (int)Math.Round(lowPercent + (highPercent - lowPercent) * (millivolts - low) / (double)(high - low));
        }
        return 0;
    }

    // The battery replies as myfinder-device-battery's logitech.py reads them (after Solaar; AGPL, facts only). Each is null when
    private static bool OnCharger(byte status) => status is >= 1 and <= 4;

    public static BatteryRead? Unified(byte[] status)
    {
        if (status[0] is > 0 and <= 100) return new(status[0], OnCharger(status[2]));
        int? step = status[0] == 0 ? status[1] switch { 8 => 90, 4 => 50, 2 => 20, 1 => 5, _ => null } : null;
        return step is { } percent ? new(percent, OnCharger(status[2]), BatteryAccuracy.Steps) : null;
    }

    public static BatteryRead? Status(byte[] reply) => reply[2] == 3 ? new(100, true)
        : reply[0] is > 0 and <= 100 ? new(reply[0], OnCharger(reply[2])) : null;

    public static BatteryRead? Voltage(byte[] reply) => Millivolts(reply, (reply[2] & 0x80) != 0);
    public static BatteryRead? Adc(byte[] reply, bool g535 = false) => (reply[2] & 0x01) == 0 ? null : Millivolts(reply, (reply[2] & 0x02) != 0, g535);
    private static BatteryRead? Millivolts(byte[] reply, bool charging, bool g535 = false)
    {
        int millivolts = (reply[0] << 8) | reply[1];
        return millivolts < 2500 ? null : new(g535 ? G535Percent(millivolts) : VoltageToPercent(millivolts), charging, Accuracy: BatteryAccuracy.Voltage);
    }
    private static readonly (int Millivolts, int Percent)[] G535Curve = [(4175, 100), (3817, 50), (3766, 30), (3730, 20), (3664, 5), (3310, 0)];
    public static int G535Percent(int millivolts)
    {
        if (millivolts >= G535Curve[0].Millivolts) return 100;
        for (int i = 1; i < G535Curve.Length; i++)
        {
            var (high, highPercent) = G535Curve[i - 1]; var (low, lowPercent) = G535Curve[i];
            if (millivolts >= low) return (int)Math.Round(lowPercent + (highPercent - lowPercent) * (millivolts - low) / (double)(high - low));
        }
        return 0;
    }

    public static byte[] RegisterRequest(byte device, byte register) => [Short, device, 0x81, register, 0, 0, 0];
    public static byte[] RegisterWrite(byte device, byte register, byte p0, byte p1, byte p2) => [Short, device, 0x80, register, p0, p1, p2];

    public const byte NotificationFlags = 0x00, WirelessNotifications = 0x01;
    public static byte[]? Flags(byte[] report) => report.Length >= 7 && report[0] == Short && report[1] == 0xFF && report[2] == 0x81 && report[3] == NotificationFlags
        ? report[4..7] : null;
    public static (byte Device, bool Linked)? Connection(byte[] report) => report.Length >= 5 && report[0] is Short or Long && report[2] == 0x41
        ? (report[1], (report[4] & 0x40) == 0) : null;
    public static (byte Device, byte Feature, int Event, byte[] Parameters)? Event(byte[] report) => report.Length >= LongLength && report[0] == Long
        && report[2] is > 0 and < 0x40 && (report[3] & 0x0F) == 0 ? (report[1], report[2], report[3] >> 4, report[4..LongLength]) : null;

    // hidpp10; AGPL, facts only); null when the bytes carry no level. Register 0x0D (battery charge): the percentage 1 to 100, and
    public static BatteryRead? Mileage(byte[] reply) => reply[0] is > 0 and <= 100 ? new(reply[0], (reply[2] & 0xF0) is 0x50 or 0x90) : null;
    public static BatteryRead? Level(byte[] reply)
    {
        int? percent = reply[0] switch { 7 => 90, 5 or 6 => 50, 3 or 4 => 20, 1 or 2 => 5, _ => null };
        bool charging = reply[1] is 0x21 or 0x22 or 0x24 or 0x25 or 0x26;
        return percent is { } level ? new(level, charging, BatteryAccuracy.Steps) : null;
    }

    public static DeviceKind Kind(int type) => type switch
    {
        0 or 2 => DeviceKind.Keyboard, 3 or 4 or 5 => DeviceKind.Mouse, 8 => DeviceKind.Headphones, 11 or 12 => DeviceKind.Controller, _ => DeviceKind.Other
    };
}

public static class Razer
{
    public const int Vendor = 0x1532, ReportLength = 90;
    public const byte Success = 0x02, Busy = 0x01, NoResponse = 0x04;
    public static readonly (byte Class, byte Id, byte Size) Battery = (0x07, 0x80, 0x02), ChargingState = (0x07, 0x84, 0x02);

    public static byte[] Request(byte transaction, (byte Class, byte Id, byte Size) command)
    {
        var bytes = new byte[ReportLength];
        bytes[1] = transaction; bytes[5] = command.Size; bytes[6] = command.Class; bytes[7] = command.Id;
        bytes[88] = Checksum(bytes);
        return bytes;
    }
    public static byte Checksum(byte[] bytes) { byte crc = 0; for (int i = 2; i < 88; i++) crc ^= bytes[i]; return crc; }

    public static (byte Status, byte Value)? Reply(byte[] bytes, (byte Class, byte Id, byte Size) command)
    {
        if (bytes.Length != ReportLength || Checksum(bytes) != bytes[88] || bytes[6] != command.Class || bytes[7] != command.Id) return null;
        return (bytes[0], bytes[9]);
    }
    public static int Percent(byte raw) => raw * 100 / 255;

    public static readonly IReadOnlySet<int> ReplaceableCell = new HashSet<int>
    {
        0x0083, 0x0082,
        0x0094, 0x0095, 0x00E0, 0x00E1,
        0x009A, 0x009B,
        0x009C, 0x009D,
        0x00B4, 0x00B5,
        0x00B8,
        0x00B9, 0x00BA,
    };
    private static readonly HashSet<string> ReplaceableCellHardware = [.. ReplaceableCell.Select(product => Devices.Hardware(Vendor, product))];
    public static BatteryRead Level(string? hardware, int percent)
        => hardware is null || !ReplaceableCellHardware.Contains(hardware) ? new(percent)
            : new(percent < 10 ? percent : percent / 10 * 10, Accuracy: BatteryAccuracy.Steps);

    public sealed record Model(int Product, string Name, byte Transaction, int Interface, int WaitMicroseconds, DeviceKind Kind = DeviceKind.Mouse);
    public static readonly IReadOnlySet<int> NoCharging = new HashSet<int> { 0x0062, 0x0083, 0x0094, 0x0095, 0x00E0, 0x009C, 0x00B4, 0x00B8, 0x00B9, 0x00D3, 0x00D4 };

    // The Viper V4 Pro (00E5 on its cable, 00E6 on its receiver), as myfinder-device-battery's razer_v4.py reads it (AGPL; facts
    public const int ViperV4Gets = 3, ViperV4GapMs = 10;
    public static bool IsViperV4(int product) => product is 0x00E5 or 0x00E6;
    public static bool ViperV4Collection(int iface, int usagePage, int usage, int featureLength, IReadOnlySet<byte> featureIds)
        => iface == 3 && usagePage == 0x000C && usage == 0x0001 && featureLength == ReportLength + 1 && featureIds.Count == 1 && featureIds.Contains(0);
    public static int? ViperV4Level(byte[] reply)
        => reply.Length == ReportLength + 1 && reply[0] == 0 && reply[1] == Success && reply[2] == 0x1F && reply[6] == 0x02 && reply[7] == 0x07
            && reply[8] == 0x80 && reply[10] != 0 ? Percent(reply[10]) : null;
    public static bool? ViperV4Charging(byte[] reply)
        => reply.Length == ReportLength + 1 && reply[0] == 0 && reply[1] == Success && reply[2] == 0x1F && reply[6] == 0x02 && reply[7] == 0x07
            && reply[8] == 0x84 ? reply[10] != 0 : null;

    // Razer's devices not in the catalog, as myfinder-device-battery's razer.py reads them (AGPL; facts only): only those whose
    public static readonly string[] UnlistedWords = ["hyperspeed", "wireless", "receiver", "dongle", "dock", "blackshark", "barracuda", "nari"];
    public static readonly byte[] UnlistedTransactions = [0x1F, 0x3F, 0xFF, 0x9F, 0x08];
    public static readonly int[] KeptOut = [0x052E, 0x053A, 0x0095, 0x00CB, 0x0552];
    public static bool Unlisted(int product, string name)
        => Find(product) is null && !KeptOut.Contains(product) && !HeadsetProducts().Contains(product)
            && UnlistedWords.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));
    public static IEnumerable<int> HeadsetProducts() => RazerHeadsets.Status2020.Concat(RazerHeadsets.Pa).Append(RazerHeadsets.BarracudaPro)
        .Concat(RazerHeadsets.MtkModels.Select(model => model.Product)).Concat(RazerHeadsets.V3x)
        .Concat(RazerBlackSharkV3.Products);
    public static int UnlistedOrder(int usagePage, int iface) => (usagePage is 0x0001 or 0xFF00 ? 0 : 1000) + (iface < 0 ? 999 : iface);
    public static string UnlistedWay(byte transaction) => $"razer.tid-{transaction:x2}";
    public static readonly IReadOnlyList<Model> Catalog =
    [
        new(0x001F, "Razer Naga Epic", 0xFF, 0, 600), new(0x0024, "Razer Mamba 2012", 0xFF, 0, 600), new(0x0025, "Razer Mamba 2012", 0xFF, 0, 600),
        new(0x0032, "Razer Ouroboros", 0xFF, 0, 600), new(0x003E, "Razer Naga Epic Chroma", 0xFF, 0, 600), new(0x003F, "Razer Naga Epic Chroma", 0xFF, 0, 600),
        new(0x0044, "Razer Mamba Chroma", 0xFF, 0, 600), new(0x0045, "Razer Mamba Chroma", 0xFF, 0, 600),
        new(0x0059, "Razer Lancehead", 0x3F, 0, 600), new(0x005A, "Razer Lancehead", 0x3F, 0, 600),
        new(0x0062, "Razer Atheris", 0x1F, 0, 400_000), new(0x006F, "Razer Lancehead Wireless", 0x1F, 0, 31_000), new(0x0070, "Razer Lancehead Wireless", 0x1F, 0, 31_000),
        new(0x0072, "Razer Mamba Wireless", 0x3F, 0, 31_000), new(0x0073, "Razer Mamba Wireless", 0x3F, 0, 31_000),
        new(0x0077, "Razer Pro Click", 0x1F, 0, 31_000), new(0x007A, "Razer Viper Ultimate", 0xFF, 0, 59_900), new(0x007B, "Razer Viper Ultimate", 0xFF, 0, 59_900),
        new(0x007C, "Razer DeathAdder V2 Pro", 0x3F, 0, 59_900), new(0x007D, "Razer DeathAdder V2 Pro", 0x3F, 0, 59_900),
        new(0x0080, "Razer Pro Click", 0x1F, 0, 31_000), new(0x0083, "Razer Basilisk X HyperSpeed", 0xFF, 0, 31_000),
        new(0x0086, "Razer Basilisk Ultimate", 0x1F, 0, 31_000), new(0x0088, "Razer Basilisk Ultimate", 0x1F, 0, 31_000),
        new(0x008F, "Razer Naga Pro", 0x1F, 0, 600), new(0x0090, "Razer Naga Pro", 0x1F, 0, 31_000),
        new(0x0094, "Razer Orochi V2", 0x1F, 0, 400_000),
        new(0x00E0, "Razer Orochi V2", 0x1F, 0, 400_000),
        new(0x009A, "Razer Pro Click Mini", 0x1F, 0, 31_000), new(0x009C, "Razer DeathAdder V2 X HyperSpeed", 0x1F, 0, 31_000),
        new(0x009E, "Razer Viper Mini SE", 0x1F, 0, 59_900), new(0x009F, "Razer Viper Mini SE", 0x1F, 0, 59_900),
        new(0x00A5, "Razer Viper V2 Pro", 0x1F, 0, 31_000), new(0x00A6, "Razer Viper V2 Pro", 0x1F, 0, 31_000),
        new(0x00A7, "Razer Naga V2 Pro", 0x1F, 0, 31_000), new(0x00A8, "Razer Naga V2 Pro", 0x1F, 0, 31_000),
        new(0x00AA, "Razer Basilisk V3 Pro", 0x1F, 0, 31_000), new(0x00AB, "Razer Basilisk V3 Pro", 0x1F, 0, 31_000),
        new(0x00AF, "Razer Cobra Pro", 0x1F, 0, 31_000), new(0x00B0, "Razer Cobra Pro", 0x1F, 0, 31_000),
        new(0x00B3, "Razer HyperPolling Wireless Dongle", 0x1F, 0, 59_900), new(0x00B4, "Razer Naga V2 HyperSpeed", 0x1F, 0, 31_000),
        new(0x00B6, "Razer DeathAdder V3 Pro", 0x1F, 0, 31_000), new(0x00B7, "Razer DeathAdder V3 Pro", 0x1F, 0, 31_000),
        new(0x00B8, "Razer Viper V3 HyperSpeed", 0x1F, 0, 59_900), new(0x00B9, "Razer Basilisk V3 X HyperSpeed", 0x1F, 0, 31_000),
        new(0x00BE, "Razer DeathAdder V4 Pro", 0x1F, 0, 31_000), new(0x00BF, "Razer DeathAdder V4 Pro", 0x1F, 0, 31_000),
        new(0x00C0, "Razer Viper V3 Pro", 0x1F, 0, 31_000), new(0x00C1, "Razer Viper V3 Pro", 0x1F, 0, 59_900),
        new(0x00C2, "Razer DeathAdder V3 Pro", 0x1F, 0, 31_000), new(0x00C3, "Razer DeathAdder V3 Pro", 0x1F, 0, 31_000),
        new(0x00C4, "Razer DeathAdder V3 HyperSpeed", 0x1F, 0, 31_000), new(0x00C5, "Razer DeathAdder V3 HyperSpeed", 0x1F, 0, 31_000),
        new(0x00C7, "Razer Pro Click V2 Vertical Edition", 0x1F, 0, 31_000), new(0x00C8, "Razer Pro Click V2 Vertical Edition", 0x1F, 0, 31_000),
        new(0x00CC, "Razer Basilisk V3 Pro 35K", 0x1F, 0, 31_000), new(0x00CD, "Razer Basilisk V3 Pro 35K", 0x1F, 0, 31_000),
        new(0x00D0, "Razer Pro Click V2", 0x1F, 0, 31_000), new(0x00D1, "Razer Pro Click V2", 0x1F, 0, 31_000),
        new(0x00D3, "Razer Basilisk Mobile", 0x1F, 0, 31_000), new(0x00D4, "Razer Basilisk Mobile", 0x1F, 0, 31_000),
        new(0x00D6, "Razer Basilisk V3 Pro 35K Phantom Green Edition", 0x1F, 0, 31_000), new(0x00D7, "Razer Basilisk V3 Pro 35K Phantom Green Edition", 0x1F, 0, 31_000),
        new(0x00DA, "Razer Cobra HyperSpeed", 0x1F, 0, 31_000), new(0x00DB, "Razer Cobra HyperSpeed", 0x1F, 0, 31_000),
        new(0x00DE, "Razer Viper V3 Pro SE", 0x1F, 0, 31_000), new(0x00DF, "Razer Viper V3 Pro SE", 0x1F, 0, 59_900),
        new(0x00E2, "Razer Basilisk V4 Pro", 0x1F, 3, 59_900), new(0x00E3, "Razer Basilisk V4 Pro", 0x1F, 3, 59_900),
        new(0x00E5, "Razer Viper V4 Pro", 0x1F, 3, 65_000), new(0x00E6, "Razer Viper V4 Pro", 0x1F, 3, 65_000),
        new(0x0296, "Razer DeathStalker V2 Pro TKL", 0x9F, 2, 31_000, DeviceKind.Keyboard), new(0x0298, "Razer DeathStalker V2 Pro TKL", 0x1F, 3, 31_000, DeviceKind.Keyboard),
        new(0x0290, "Razer DeathStalker V2 Pro", 0x9F, 2, 31_000, DeviceKind.Keyboard), new(0x0292, "Razer DeathStalker V2 Pro", 0x1F, 3, 31_000, DeviceKind.Keyboard),
        new(0x025C, "Razer BlackWidow V3 Pro", 0x9F, 2, 31_000, DeviceKind.Keyboard), new(0x025A, "Razer BlackWidow V3 Pro", 0x3F, 2, 31_000, DeviceKind.Keyboard),
        new(0x0271, "Razer BlackWidow V3 Mini HyperSpeed", 0x9F, 3, 31_000, DeviceKind.Keyboard), new(0x0258, "Razer BlackWidow V3 Mini HyperSpeed", 0x1F, 3, 31_000, DeviceKind.Keyboard),
        new(0x02BA, "Razer BlackWidow V4 Mini HyperSpeed", 0x9F, 3, 31_000, DeviceKind.Keyboard), new(0x02B9, "Razer BlackWidow V4 Mini HyperSpeed", 0x1F, 3, 31_000, DeviceKind.Keyboard),
        new(0x02D5, "Razer BlackWidow V4 Tenkeyless HyperSpeed", 0x9F, 2, 31_000, DeviceKind.Keyboard), new(0x02D7, "Razer BlackWidow V4 Tenkeyless HyperSpeed", 0x1F, 3, 31_000, DeviceKind.Keyboard),
        new(0x02CD, "Razer Joro", 0x1F, 3, 31_000, DeviceKind.Keyboard),
        // HaloBattery's razer.py (MIT): the Mouse Dock Pro (0x1F, OpenRazer's id), and the Pro Type Ultra's receiver (0x9F, its
        new(0x00A4, "Razer Mouse Dock Pro", 0x1F, -1, 31_000), new(0x027B, "Razer Pro Type Ultra", 0x9F, -1, 31_000, DeviceKind.Keyboard),
        // razer_profiles.py lists it (AGPL; facts only; not measured). Its 0555 and 0556 are read with the PA protocol
        new(0x0557, "Razer BlackShark V2 Pro", 0x3F, -1, 31_000, DeviceKind.Headphones),
    ];
    public static Model? Find(int product) => Catalog.FirstOrDefault(model => model.Product == product);
}

public static class Dongles
{
    public const int AulaVendor = 0x3554;
    public const int AulaF87Pro = 0xFA09;
    public static byte[] AulaRequest(byte command)
    {
        var frame = new byte[20];
        frame[0] = 0x13; frame[1] = command; frame[2] = 0x01;
        int sum = 0; for (int i = 0; i < 19; i++) sum += frame[i];
        frame[19] = (byte)sum;
        return frame;
    }
    // the keyboard with six bytes at 5: the codes below, as vigil-watt measured them (aula.md, lingbao.md and mchose.md, MIT:
    // the F99 Pro, the K98 and the G75 Pro) and its table from M HUB lists the KX75's, and MouseDock (MIT) the K75 V2's (which
    public static readonly (byte[] Code, string Name)[] AulaModels =
    [
        ([0x03, 0x00, 0x00, 0x00, 0x01, 0x58], "AULA F99 Pro"), ([0x03, 0x00, 0x00, 0x00, 0x02, 0x12], "LINGBAO K98"),
        ([0x03, 0x00, 0x00, 0x00, 0x01, 0x15], "MCHOSE G75 Pro"),
        ([0x03, 0x00, 0x00, 0x00, 0x00, 0xCD], "AULA F75"),
        ([0x03, 0x00, 0x00, 0x00, 0x03, 0xA2], "KZZI K75 V2"), ([0x03, 0x00, 0x00, 0x00, 0x01, 0xC7], "MCHOSE KX75"),
        // NaoCoding/ShowMeTheConnection's kzzi_k75_lite.py (MIT), from KZZI's own driver (asked with 06 at 4 there as well).
        ([0x03, 0x00, 0x00, 0x00, 0x01, 0x44], "KZZI K75 Lite"),
        ([0x03, 0x00, 0x00, 0x00, 0x03, 0xF3], "KZZI I98"), ([0x03, 0x00, 0x00, 0x00, 0x01, 0x68], "KZZI I75"), ([0x03, 0x00, 0x00, 0x00, 0x03, 0xBB], "KZZI Z75"),
        ([0x03, 0x00, 0x00, 0x00, 0x00, 0xA2], "LEOBOG Hi75"), ([0x03, 0x00, 0x00, 0x00, 0x00, 0x9B], "LEOBOG Hi75 RGB"),
        ([0x03, 0x00, 0x00, 0x00, 0x00, 0xA3], "LEOBOG Hi75C Pro"), ([0x03, 0x00, 0x00, 0x00, 0x00, 0x65], "LEOBOG A75"),
        ([0x03, 0x00, 0x00, 0x00, 0x03, 0x3C], "LEOBOG A98"), ([0x03, 0x00, 0x00, 0x00, 0x00, 0xCA], "LEOBOG Hi8"),
        ([0x03, 0x00, 0x00, 0x00, 0x01, 0x3F], "LEOBOG Hi8SE"), ([0x03, 0x00, 0x00, 0x00, 0x01, 0x8D], "LEOBOG Hi86"),
        ([0x03, 0x00, 0x00, 0x00, 0x01, 0x21], "LEOBOG Hi98"), ([0x03, 0x00, 0x00, 0x00, 0x01, 0xAD], "LANGTU L18"),
        // The rest of M HUB's keyboardPwds table, as myfinder-device-battery's mchose_by_keyboard.py lists it (AGPL; facts
        ([0x03, 0x00, 0x00, 0x00, 0x02, 0x1C], "MCHOSE G87"), ([0x03, 0x00, 0x00, 0x00, 0x00, 0x77], "MCHOSE K99"),
        ([0x03, 0x00, 0x00, 0x00, 0x01, 0xDF], "MCHOSE K99 V2"), ([0x03, 0x00, 0x00, 0x00, 0x01, 0x32], "MCHOSE G98"),
        ([0x03, 0x00, 0x00, 0x00, 0x00, 0xD6], "MCHOSE X75"), ([0x0A, 0x00, 0x00, 0x00, 0x00, 0x03], "MCHOSE G98 Pro"),
        ([0x03, 0x00, 0x00, 0x00, 0x01, 0xC6], "MCHOSE X75 V2"), ([0x0A, 0x00, 0x00, 0x00, 0x00, 0x18], "MCHOSE G98 V2"),
        ([0x0A, 0x00, 0x00, 0x00, 0x00, 0x2B], "MCHOSE UT98"), ([0x0A, 0x00, 0x00, 0x00, 0x00, 0x01], "MCHOSE Z75"),
        ([0x0A, 0x00, 0x00, 0x00, 0x00, 0x09], "MCHOSE Z75S"), ([0x03, 0x00, 0x00, 0x00, 0x01, 0x74], "MCHOSE GX87"),
        ([0x03, 0x00, 0x00, 0x00, 0x01, 0xED], "MCHOSE GX87 V2"), ([0x03, 0x00, 0x00, 0x00, 0x01, 0x35], "MCHOSE K87"),
        ([0x03, 0x00, 0x00, 0x00, 0x03, 0x35], "MCHOSE G75 V2"), ([0x0A, 0x00, 0x00, 0x00, 0x00, 0x34], "MCHOSE G87 V2"),
    ];
    private static bool AulaChecked(byte[] r)
    {
        if (r.Length < 20 || r[0] != 0x13) return false;
        int sum = 0; for (int i = 0; i < 19; i++) sum += r[i];
        return (byte)sum == r[19];
    }
    public static (string? Name, bool Known)? AulaIdentity(byte[] r)
    {
        if (!AulaChecked(r) || r[1] != 0x05 || r[2] != 0x01 || r[3] != 0x00 || r.AsSpan(0, 20).SequenceEqual(AulaRequest(0x05))) return null;
        foreach (var (code, name) in AulaModels)
            if (r.AsSpan(5, 6).SequenceEqual(code)) return (name, true);
        return (null, false);
    }
    public static string? AulaModel(byte[] r) => AulaIdentity(r)?.Name;
    public static BatteryRead? AulaBattery(byte[] r, string? model)
    {
        if (!AulaChecked(r) || r[2] != 0x01 || r[3] != 0x00) return null;
        int at = r[1] == 0x0A && r[4] == 0x04 && r[5] == 0x05 ? 6 : r[1] == 0x4A && r[4] == 0x02 ? 5 : -1;
        if (at < 0 || r[at] > 100) return null;
        if (IsMchoseModel(model)) return ByFlags(r[at], r[at + 1], modelKnown: true);
        return new(r[at], (r[at + 1] & 0xF0) != 0);
    }
    public static bool IsMchoseModel(string? model) => model is not null && model.StartsWith("MCHOSE ", StringComparison.Ordinal);

    public const int AtkVendor = 0x373B;
    public static byte[] BitMouseRequest(byte command, byte target = 1)
    {
        var frame = new byte[64];
        frame[0] = 0x08; frame[2] = 0x72; frame[3] = 0x02; frame[4] = 0; frame[5] = target; frame[6] = command; frame[7] = 0x01;
        int sum = 0; for (int i = 2; i < 64; i++) sum += frame[i];
        frame[1] = (byte)sum;
        return frame;
    }
    public static BatteryRead? BitMouseBattery(byte[] reply)
    {
        if (reply.Length < 10 || reply[0] != 0x08 || reply[1] != 0x72 || reply[5] != 0x07 || reply[2] != 0) return null;
        int percent = reply[7], millivolts = reply[8] | (reply[9] << 8);
        if (percent > 100 || percent == 0 && millivolts < 2000) return null;
        return new(percent);
    }
    public static bool? BitMouseCharging(byte[] reply) => reply.Length >= 8 && reply[0] == 0x08 && reply[1] == 0x72 && reply[5] == 0x0F && reply[2] == 0 ? reply[7] == 1 : null;

    // battery's pulsar.py and upstream-protocols.md, AGPL; facts only; not measured by us). Charging is then asked with command
    public const int AtkNano = 0x1216;
    public static byte? AtkNanoInput(int inputLength, IReadOnlySet<byte> inputIds) => inputLength is >= 8 and <= 64 && inputIds.Count == 1 ? inputIds.First() : null;
    public static BatteryRead? AtkNanoBattery(byte[] reply, byte inputId)
    {
        int payload = reply.Length - 1;
        if (payload is < 7 or > 63 || reply[0] != inputId || reply[2] != 0 || reply[5] != 0x07 || reply[6] < 1 || reply[6] > payload - 6 || reply[7] > 100) return null;
        return new(reply[7]);
    }
    public static bool? AtkNanoCharging(byte[] reply, byte inputId)
    {
        int payload = reply.Length - 1;
        if (payload is < 7 or > 63 || reply[0] != inputId || reply[2] != 0 || reply[5] != 0x0F || reply[6] < 1 || reply[6] > payload - 6) return null;
        return reply[7] == 1;
    }

    public static byte[] CompxRequest(byte command, params byte[] data)
    {
        var frame = new byte[17];
        frame[0] = 0x08; frame[1] = command;
        data.CopyTo(frame, 2);
        int sum = 0; for (int i = 0; i < 16; i++) sum += frame[i];
        frame[16] = (byte)(0x55 - sum);
        return frame;
    }
    public static BatteryRead? CompxBattery(byte[] reply)
        => reply.Length >= 8 && reply[0] == 0x08 && reply[1] == 0x04 && reply[6] <= 100 ? new(reply[6], reply[7] == 1) : null;

    // AGPL; facts only).
    public const int VgnVendor = 0x320F, VgnWaitMs = 2500;
    public static byte[] VgnRequest() { var frame = new byte[64]; frame[0] = 0x04; frame[3] = 0x1A; frame[4] = 0x06; return frame; }
    public static BatteryRead? VgnBattery(byte[] reply)
    {
        if (KeyboardAsleep(reply)) return new(null, Asleep: true);
        if (reply.Length < 10 || reply[0] != 0x04 || reply[3] != 0x1A || reply[4] != 0x06 || reply[8] > 100 || reply.AsSpan().SequenceEqual(VgnRequest())) return null;
        return new(reply[8], reply[9] != 0);
    }
    private static bool KeyboardAsleep(byte[] reply) => reply.Length >= 10 && reply[0] == 0x04 && reply[1] == 0x00 && reply[2] == 0x00 && reply[3] == 0xFF && reply[4] == 0x06;
    public static BatteryRead? EvisionKeyboardBattery(byte[] reply)
    {
        if (KeyboardAsleep(reply)) return new(null, Asleep: true);
        return reply.Length >= 10 && reply[0] == 0x04 && reply[3] == 0x1A && reply[8] <= 100 ? new(reply[8], reply[9] != 0) : null;
    }

    public static readonly (int Product, string Name)[] AtkKeyboards =
    [
        (0x1012, "ATK Z87 Pro"), (0x1013, "ATK Z87 Pro"), (0x1023, "YOGO Q75"), (0x1029, "VGN S87"), (0x10DA, "ATK TV88"), (0x118D, "ATK S99"),
        (0x118F, "ATK S87"), (0x11FB, "ATK TV99"), (0x305F, "ATK V100"), (0x3060, "ATK V100 Pro"), (0x4288, "ATK TV108"),
    ];
    public static BatteryRead? AtkKeyboardBattery(byte[] reply) => EvisionKeyboardBattery(reply) is { Percent: > 0 } read ? read with { Charging = reply[9] == 2 } : null;
    public static string? AtkKeyboard(int product)
    {
        foreach (var (id, name) in AtkKeyboards) if (id == product) return name;
        return null;
    }

    public const int EndgameVendor = 0x3367;
    public static byte[] EndgameRequest(int length) { var frame = new byte[Math.Max(2, length)]; frame[0] = 0xA1; frame[1] = 0xB4; return frame; }
    public static BatteryRead? EndgameBattery(byte[] reply) => reply.Length >= 17 && reply[0] == 0xA1 && reply[1] == 0x01 && reply[16] <= 100 ? new(reply[16]) : null;

    public const int VaxeeVendor = 0x3057;
    public static readonly int[] PulsarVaxeeProducts = [0x9604, 0x5602, 0x9605];
    public static byte[] VaxeeRequest(int length) { var frame = new byte[Math.Max(5, length)]; frame[0] = 0x0E; frame[1] = 0xA5; frame[2] = 0x0B; frame[3] = 0x01; frame[4] = 0x01; return frame; }
    public static BatteryRead? VaxeeBattery(byte[] reply) => reply.Length >= 6 && reply[0] == 0x0E && reply[5] <= 20 ? new(reply[5] * 5, Accuracy: BatteryAccuracy.Steps) : null;

    // and cables (SprimeProducts, from HaloBattery's providers/ninjutso_sprime.py, MIT) are sent to. Through a receiver, offline
    public const int NordicVendor = 0x1915;
    public static readonly int[] NinjutsoProducts = [0xAE1C, 0xAE11, 0xAE12, 0xAE13, 0xAE14, 0xAE15, 0xAE16, 0xAE8A, 0xAE8C];
    public static readonly int[] SprimeProducts = [0xAC1C, 0xAD8C, 0xAC11, 0xAC12, 0xAC13];
    public static bool IsSprime(int product) => SprimeProducts.Contains(product);
    public static bool IsNordic(int product) => NinjutsoProducts.Contains(product) || SprimeProducts.Contains(product);
    public static bool IsNordicCable(int product) => product is 0xAE11 or 0xAE12 or 0xAE13 or 0xAE14 or 0xAE15 or 0xAE16 or 0xAC11 or 0xAC12 or 0xAC13;
    public static byte[] NordicRequest(int length) { var frame = new byte[Math.Max(5, length)]; frame[0] = 0x05; frame[1] = 0x15; frame[4] = 0x01; return frame; }
    public static BatteryRead? NordicBattery(byte[] reply, bool cable = false)
    {
        if (reply.Length < 13 || reply[0] != 0x05 || reply[9] > 100) return null;
        bool full = reply[11] != 0;
        if (!cable && reply[12] == 0) return new(null, Asleep: true);
        if (reply[9] == 0 && !full)
        {
            if (!cable) return new(null, Asleep: true);
            return reply[10] != 0 ? new(100, true) : null;
        }
        return new(full ? 100 : reply[9], (reply[10] != 0 || cable) && !full);
    }

    // written. myfinder-device-battery's ninjutso_legacy.py and upstream-protocols.md (AGPL; facts only; not measured by us).
    public const string NinjutsoLegacyName = "Ninjutso Sora V2";
    public const int NinjutsoLegacyProduct = 0xAE1C, NinjutsoProfileLength = 32, NinjutsoSettingsLength = 704;
    public static bool NinjutsoLegacy(int product, string productName, int usage, int featureLength, IReadOnlyDictionary<byte, int>? featureSizes)
        => product == NinjutsoLegacyProduct && productName == NinjutsoLegacyName && usage == 0x0001 && featureLength == NinjutsoSettingsLength
        && featureSizes is { Count: > 0 } && featureSizes.Values.All(size => size is >= 2 and <= NinjutsoSettingsLength)
        && featureSizes.GetValueOrDefault((byte)0x04) == NinjutsoSettingsLength && featureSizes.GetValueOrDefault((byte)0x05) == NinjutsoProfileLength;
    public static byte[] NinjutsoProfileRequest()
    {
        var frame = new byte[NinjutsoProfileLength];
        frame[0] = 0x05; frame[1] = 0x0D; frame[4] = 0x01; frame[7] = 0x16;
        return frame;
    }
    public static byte[] NinjutsoSettingsRequest(byte profile)
    {
        var frame = new byte[NinjutsoSettingsLength];
        frame[0] = 0x04; frame[1] = 0x26; frame[4] = 0x01; frame[6] = profile;
        return frame;
    }
    public static int? NinjutsoProfile(byte[] reply)
        => reply.Length == NinjutsoProfileLength && reply[0] == 0x05 ? reply[9] : null;
    public static BatteryRead? NinjutsoSettingsBattery(byte[] reply)
    {
        if (reply.Length != NinjutsoSettingsLength || reply[0] != 0x04 || reply[16] > 100 || reply[17] > 1) return null;
        int sum = 0;
        for (int i = 0; i < 701; i++) sum += reply[i];
        return sum == (reply[702] | reply[703] << 8) ? new(reply[16], reply[17] == 1) : null;
    }

    public static readonly (int Vendor, int Product)[] CompxFramed =
    [
        (AtkVendor, 0x12DA),
        (AtkVendor, 0x101B), (AtkVendor, 0x101A), (AtkVendor, 0x1303), (AtkVendor, 0x11D9), (AtkVendor, 0x11E4), (AtkVendor, 0x1278),
        (AtkVendor, 0x1015), (AtkVendor, 0x12A9), (AtkVendor, 0x1293),
        (AtkVendor, 0x10C9), (AtkVendor, 0x10C7), (AtkVendor, 0x1085), (AtkVendor, 0x1031), (AtkVendor, 0x102E), (AtkVendor, 0x11B6),
        (AtkVendor, 0x104D), (AtkVendor, 0x103F), (AtkVendor, 0x1040), (AtkVendor, 0x104C),
        (0x3554, 0xF508), (0x3554, 0xF507), (0x3554, 0xF58A), (0x3554, 0xF58C), (0x3554, 0xF58E), (0x3554, 0xF58F),
        (0x3554, 0xFB56), (0x3554, 0xFB57), (0x3554, 0xF503), (0x3554, 0xF502), (0x3554, 0xFB3E), (0x3554, 0xFB3D),
        (0x3554, 0xF524), (0x3554, 0xF526), (0x3554, 0xF5F7), (0x3554, 0xF5F6),
        (0x3710, 0x5406), (0x3710, 0x3414), (0x3770, 0x0200), (0x3770, 0x0100),
        (0x35BB, 0xD3FB), (0x35BB, 0xD3FD), (0x35BB, 0xD3FA), (0x35BB, 0xD3FC),
        (0x260D, 0x1175), (0x260D, 0x1193), (0x260D, 0x1154), (0x260D, 0x1196),
        // HaloBattery's pulsar.py and lamzu.py (MIT): the Cougar Revenger Pro's receivers and cable (measured, #354), VGN's
        (0x3554, 0xF5DF), (0x3554, 0xF5DE), (0x3554, 0xF5DC), (0x3554, 0xF505), (0x3554, 0xF506), (0x3554, 0xF5D5), (0x3554, 0xF55E),
        (0x3554, 0xF523), (0x3554, 0xF510), (0x3554, 0xF50F), (0x3770, 0x0300), (0x1B1C, 0x2B2A),
        (0x1B1C, 0x2B34), (0x1B1C, 0x2B35),
        // MouseDock's profiles verified upstream (MIT): the EWEADN Z7's receiver and the ATK Zero; and the two its reader
        (0x3554, 0xF517), (AtkVendor, 0x11D8), (AtkVendor, 0x12E9), (0x3554, 0xF50D),
    ];
    private static readonly HashSet<(int, int)> CompxFramedSet = [.. CompxFramed];
    public static bool IsCompxFramed(int vendor, int product) => CompxFramedSet.Contains((vendor, product));
    public static readonly (int Vendor, int Product)[] CompxOfficial =
    [
        (AtkVendor, 0x1014), (AtkVendor, 0x1016), (AtkVendor, 0x1017), (AtkVendor, 0x1018), (AtkVendor, 0x1019), (AtkVendor, 0x102F),
        (AtkVendor, 0x1030), (AtkVendor, 0x103C), (AtkVendor, 0x103D), (AtkVendor, 0x103E), (AtkVendor, 0x1045), (AtkVendor, 0x104A),
        (AtkVendor, 0x104B), (AtkVendor, 0x105B), (AtkVendor, 0x1065), (AtkVendor, 0x1066), (AtkVendor, 0x1067), (AtkVendor, 0x1068),
        (AtkVendor, 0x1069), (AtkVendor, 0x106A), (AtkVendor, 0x1084), (AtkVendor, 0x1086), (AtkVendor, 0x1087), (AtkVendor, 0x10AC),
        (AtkVendor, 0x10C8), (AtkVendor, 0x10CA), (AtkVendor, 0x10CB), (AtkVendor, 0x10CC), (AtkVendor, 0x10E7), (AtkVendor, 0x10E8),
        (AtkVendor, 0x10E9), (AtkVendor, 0x10FD), (AtkVendor, 0x1106), (AtkVendor, 0x1107), (AtkVendor, 0x110D), (AtkVendor, 0x110E),
        (AtkVendor, 0x1115), (AtkVendor, 0x1116), (AtkVendor, 0x1117), (AtkVendor, 0x111B), (AtkVendor, 0x1135), (AtkVendor, 0x113E),
        (AtkVendor, 0x113F), (AtkVendor, 0x1149), (AtkVendor, 0x114A), (AtkVendor, 0x114B), (AtkVendor, 0x114C), (AtkVendor, 0x1157),
        (AtkVendor, 0x1158), (AtkVendor, 0x1159), (AtkVendor, 0x115B), (AtkVendor, 0x115C), (AtkVendor, 0x115D), (AtkVendor, 0x115E),
        (AtkVendor, 0x11A0), (AtkVendor, 0x11A6), (AtkVendor, 0x11A7), (AtkVendor, 0x11A9), (AtkVendor, 0x11AA), (AtkVendor, 0x11AB),
        (AtkVendor, 0x11B3), (AtkVendor, 0x11C8), (AtkVendor, 0x11CC), (AtkVendor, 0x11CD), (AtkVendor, 0x11CE), (AtkVendor, 0x11CF),
        (AtkVendor, 0x11D2), (AtkVendor, 0x11DD), (AtkVendor, 0x11E3), (AtkVendor, 0x11E5), (AtkVendor, 0x11E7), (AtkVendor, 0x11EC),
        (AtkVendor, 0x11ED), (AtkVendor, 0x11F0), (AtkVendor, 0x11F2), (AtkVendor, 0x11F3), (AtkVendor, 0x11F4), (AtkVendor, 0x11F5),
        (AtkVendor, 0x11F6), (AtkVendor, 0x11F7), (AtkVendor, 0x11F9), (AtkVendor, 0x11FD), (AtkVendor, 0x11FE), (AtkVendor, 0x1201),
        (AtkVendor, 0x120A), (AtkVendor, 0x120B), (AtkVendor, 0x120D), (AtkVendor, 0x120E), (AtkVendor, 0x121F), (AtkVendor, 0x1230),
        (AtkVendor, 0x1245), (AtkVendor, 0x1246), (AtkVendor, 0x1248), (AtkVendor, 0x1249), (AtkVendor, 0x124A), (AtkVendor, 0x124E),
        (AtkVendor, 0x1256), (AtkVendor, 0x125A), (AtkVendor, 0x1266), (AtkVendor, 0x1269), (AtkVendor, 0x126C), (AtkVendor, 0x126D),
        (AtkVendor, 0x126E), (AtkVendor, 0x126F), (AtkVendor, 0x1270), (AtkVendor, 0x1271), (AtkVendor, 0x1272), (AtkVendor, 0x1273),
        (AtkVendor, 0x1274), (AtkVendor, 0x1279), (AtkVendor, 0x127A), (AtkVendor, 0x127C), (AtkVendor, 0x127E), (AtkVendor, 0x127F),
        (AtkVendor, 0x1285), (AtkVendor, 0x1286), (AtkVendor, 0x1289), (AtkVendor, 0x128A), (AtkVendor, 0x128B), (AtkVendor, 0x128C),
        (AtkVendor, 0x128D), (AtkVendor, 0x128E), (AtkVendor, 0x1292), (AtkVendor, 0x1296), (AtkVendor, 0x129B), (AtkVendor, 0x129C),
        (AtkVendor, 0x129D), (AtkVendor, 0x12A2), (AtkVendor, 0x12A7), (AtkVendor, 0x12A8), (AtkVendor, 0x12AB), (AtkVendor, 0x12AF),
        (AtkVendor, 0x12B0), (AtkVendor, 0x12B3), (AtkVendor, 0x12B4), (AtkVendor, 0x12BF), (AtkVendor, 0x12C6), (AtkVendor, 0x12CC),
        (AtkVendor, 0x12D7), (AtkVendor, 0x12F7), (AtkVendor, 0x12F9), (AtkVendor, 0x12FA), (AtkVendor, 0x12FB), (AtkVendor, 0x12FF),
        (AtkVendor, 0x1316), (AtkVendor, 0x131A), (AtkVendor, 0x132A), (AtkVendor, 0x132B), (AtkVendor, 0x133B), (AtkVendor, 0x1340),
        (AtkVendor, 0x1341), (AtkVendor, 0x1342), (AtkVendor, 0x1358), (AtkVendor, 0x1359), (AtkVendor, 0x1363), (0x3554, 0xF50A), (0x3554, 0xF50B),
        (0x3554, 0xF58D), (0x3554, 0xFB12),
        (0x3554, 0xF511), (0x3554, 0xFB51), (0x3554, 0xFB50), (0x3554, 0xFB49), (0x3554, 0xFB4A), (0x3554, 0xFB4B), (0x3554, 0xFB53),
        (0x3554, 0xFB52), (0x3554, 0xFB55), (0x3554, 0xFB54), (0x3554, 0xFB58), (0x3554, 0xFB59), (0x391D, 0x1005), (0x391D, 0x1A05),
        (0x391D, 0x101D), (0x391D, 0x1A1A), (0x391D, 0x1034), (0x391D, 0x1A2F), (0x391D, 0x1032), (0x391D, 0x102D), (0x391D, 0x1036),
        (0x391D, 0x1A31), (0x391D, 0x1035), (0x391D, 0x1A30), (0x391D, 0x1038), (0x391D, 0x1A32), (0x391D, 0x1039), (0x391D, 0x1A33),
        (0x3710, 0x5603), (0x3710, 0x5601), (0x3710, 0x5407), (0x3710, 0x5501), (0x3710, 0x5502), (0x3710, 0x5503), (0x3710, 0x5504), (0x3710, 0x3415),
        (0x3710, 0x3501), (0x3710, 0x3502), (0x3710, 0x3503), (0x3710, 0x3504), (0x3710, 0x3505), (0x3710, 0x3506), (0x3710, 0x3507),
        (0x3710, 0x3508), (0x3710, 0x3509), (0x3710, 0x3510), (0x3710, 0x3511), (0x3710, 0x3512), (0x3710, 0x3513), (0x3710, 0x3514),
        (0x3710, 0x3515), (0x3710, 0x3516), (0x3710, 0x3517), (0x3710, 0x3518), (0x3710, 0x3519), (0x3710, 0x3520), (0x3710, 0x3521),
        (0x3710, 0x3522), (0x3710, 0x3523), (0x3710, 0x3524), (0x3710, 0x3525), (0x3710, 0x3526), (0x3710, 0x3527), (0x3710, 0x3528),
        (0x3710, 0x3529), (0x3710, 0x7501), (0x3710, 0x7502), (0x3710, 0x7503), (0x3710, 0x7504), (0x3710, 0x7505), (0x3710, 0x7506),
        (0x3710, 0x7507), (0x3710, 0x7508), (0x3710, 0x7509), (0x3710, 0x7510), (0x3710, 0x9502), (0x3710, 0x9601), (0x3710, 0x7601),
        (0x3710, 0x3601), (0x3710, 0x7602), (0x3710, 0x7604), (0x3710, 0x3603),
        (0x3710, 0x7603), (0x3710, 0x9503), (0x3710, 0x3611), (0x3710, 0x3604), (0x3710, 0x3605), (0x3710, 0x3606), (0x3710, 0x3607),
        (0x3710, 0x3608), (0x3710, 0x3609), (0x3710, 0x3612), (0x3710, 0x3613), (0x3710, 0x3614), (0x3710, 0x3615), (0x3710, 0x3618),
        (0x3710, 0x3619), (0x3710, 0x3610), (0x3710, 0x7605),
        (0x3554, 0xF5F4), (0x3554, 0xF515), (0x3554, 0xFB43), (0x3554, 0xFB44), (0x3554, 0xF50E), (0x3554, 0xF516), (0x3554, 0xF809),
        (0x3554, 0xF59F), (0x3554, 0xF5A0), (0x3554, 0xF5B2), (0x3554, 0xF5B3), (0x3554, 0xF5B5), (0x3554, 0xFB35), (0x3554, 0xFB36),
        (0x3554, 0xFB45), (0x3554, 0xFB47), (0x3554, 0xFB48), (0x3554, 0xFB5E), (0x3554, 0xFB5F), (0x3554, 0xF564), (0x3554, 0xF567),
        (0x3554, 0xF545), (0x3554, 0xF566), (0x3554, 0xF546), (0x3554, 0xFB26), (0x3554, 0xFB23), (0x3554, 0xFB25), (0x260D, 0x1108),
        (0x260D, 0x1114), (0x260D, 0x1115), (0x260D, 0x1135), (0x260D, 0x1156), (0x260D, 0x1163), (0x260D, 0x1219), (0x260D, 0x1227),
        (0x260D, 0x1238), (0x260D, 0x1246), (0x260D, 0x1257), (0x260D, 0x1258), (0x260D, 0x1261), (0x260D, 0x1288), (0x260D, 0x1333),
        (0x3554, 0xF54B), (0x3554, 0xF575), (0x3554, 0xF548), (0x3554, 0xF577), (0x3554, 0xF576), (0x3554, 0xF549),
        (0x3554, 0xF54D), (0x3554, 0xF54C), (0x3554, 0xF54F),
        (0x3554, 0xFB1E), (0x3554, 0xFB1D),
    ];
    private static readonly HashSet<(int, int)> CompxOfficialSet = [.. CompxOfficial];
    public static bool IsCompxOfficial(int vendor, int product) => CompxOfficialSet.Contains((vendor, product));
    public static readonly (int Vendor, int Product)[] CompxBesideF83 = [(GwolvesVendor, 0x3854), (GwolvesVendor, 0x4719)];
    public static DeviceKind CompxKind(int vendor, int product) => (vendor, product) is (0x3554, 0xF523) or (0x3554, 0xF809) ? DeviceKind.Keyboard : DeviceKind.Mouse;
    public static string CompxName(int vendor, int product) => (vendor, product) switch
    {
        (0x3554, 0xFB43 or 0xFB44) => "ATTACK SHARK R11 Ultra",
        (0x3554, 0xF50E or 0xF516) => "ATTACK SHARK",
        _ => "Compx",
    };
    public static bool CompxFramedCollection(int usagePage, int usage, int inputLength, int outputLength)
        => usagePage == 0xFF02 && usage == 0x0002 && inputLength == 17 && outputLength == 17;
    public const int PulsarVendor = 0x3710;
    public static BatteryRead? CompxFrame(byte[] reply, bool pulsar = false)
    {
        if (reply.Length < 17 || reply[0] != 0x08 || reply[1] != 0x04 || pulsar && reply[2] != 0x00 || reply[6] > 100) return null;
        int sum = 0; for (int i = 0; i < 17; i++) sum += reply[i];
        if ((byte)sum != 0x55) return null;
        bool echo = true; for (int i = 2; i < 16; i++) echo &= reply[i] == 0;
        return echo ? null : new(reply[6], reply[7] == 1);
    }

    // (MIT): irocks.py (iRocks M31R, measured on both ids in #309; its receiver answers from a cache while the mouse is off,
    public sealed record CompxSplitModel(int Vendor, int Product, string Name, bool Online, bool Status, int Receiver = -1, bool Data = false, bool Shared = false);
    public static readonly IReadOnlyList<CompxSplitModel> CompxSplit =
    [
        new(0x14A5, 0xC009, "iRocks M31R", Online: true, Status: false), new(0x14A5, 0xC010, "iRocks M31R", Online: false, Status: false, Receiver: 0xC009),
        new(0x260D, 0x1074, "DAREU A950", Online: false, Status: false, Data: true), new(0x260D, 0x1084, "DAREU", Online: false, Status: false, Data: true),
        new(EndgameVendor, 0x1961, "Endgame Gear XM2we", Online: false, Status: true, Data: true),
        new(AresonVendor, AresonReceiver, "2.4G mouse", Online: false, Status: true, Data: true, Shared: true),
        new(AresonVendor, AresonCable, "2.4G mouse", Online: false, Status: true, Data: true, Shared: true),
    ];
    public const int AresonVendor = 0x25A7, AresonReceiver = 0xFA7C, AresonCable = 0xFA7B;
    public static CompxSplitModel? CompxSplitFind(int vendor, int product) => CompxSplit.FirstOrDefault(model => model.Vendor == vendor && model.Product == product);
    public static bool CompxSplitCommand(int usagePage, int usage, int featureLength) => UsagePages.Is(usagePage, 0xFF02) && usage == 0x0002 && featureLength >= 17;
    public static bool CompxSplitReply(int usagePage, int usage, int inputLength) => UsagePages.Is(usagePage, 0xFF01) && usage == 0x0000 && inputLength >= 17;
    public static bool CompxSplitDeclared(CompxSplitModel model, IReadOnlySet<byte> featureIds, IReadOnlySet<byte> inputIds)
        => !model.Shared || featureIds.Contains(0x08) && inputIds.Contains(0x09);
    private static bool CompxSplitFrame(byte[] r, byte command)
    {
        if (r.Length < 17 || r[0] is not (0x08 or 0x09) || r[1] != command) return false;
        int sum = 0; for (int i = 0; i < 17; i++) sum += r[i];
        if ((byte)sum != 0x55) return false;
        bool echo = true; for (int i = 2; i < 16; i++) echo &= r[i] == 0;
        return !echo;
    }
    public static BatteryRead? CompxSplitBattery(CompxSplitModel model, byte[] r)
    {
        if (!CompxSplitFrame(r, 0x04) || r[6] > 100) return null;
        if (model.Data && r[2] != 0 || model.Status && (r[3] != 0 || r[4] != 0 || r[5] is < 1 or > 10)) return null;
        return new(r[6], r[7] != 0);
    }
    public static bool? CompxSplitOnline(byte[] r) => CompxSplitFrame(r, 0x03) && r[2] == 0 ? r[6] == 1 : null;
    public static byte[] CompxIdentityRequest() => CompxRequest(0x01, 0x00, 0x00, 0x00, 0x08, 0x4A, 0x2E, 0x45, 0x35);
    public static string? CompxIdentity(byte[] r) => !CompxSplitFrame(r, 0x01) || r[0] != 0x09 || r[2] != 0 || r[5] != 0x08 ? null
        : (r[10], r[11]) switch
        {
            (0x40, 0x01) => Aj199Name,
            (0x2A, 0x02) => PanteraProName,
            _ => ""
        };
    private const string Aj199Name = "AJAZZ AJ199", PanteraProName = "Fallen Pantera Pro";
    private static bool AresonShadowed(DeviceBattery device, IEnumerable<DeviceBattery> devices)
    {
        static bool Named(DeviceBattery mouse) => mouse.Name is Aj199Name or PanteraProName;
        return device.Hardware == Devices.Hardware(AresonVendor, AresonReceiver)
            && devices.Any(other => other.Hardware == Devices.Hardware(AresonVendor, AresonCable) && !other.Asleep && other.Percent is not null
                && (other.Name == device.Name || !Named(other) && !Named(device)));
    }
    private static bool Ak966Shadowed(DeviceBattery device, IEnumerable<DeviceBattery> devices)
        => device.Asleep && device.Hardware == Devices.Hardware(AjazzDevices.EvisionVendor, AjazzDevices.Ak966Receiver) && AjazzDevices.IsAk966(device.Name)
            && devices.Any(other => other.Hardware == Devices.Hardware(AjazzDevices.EvisionVendor, AjazzDevices.Ak966Cable) && !other.Asleep && other.Percent is not null);

    public enum F83Exchange { New, Old }
    public sealed record F83Model(int Vendor, int Product, string Name, bool Cable, F83Exchange Exchange = F83Exchange.New, bool Strict = false,
        bool Clamp = false, int Interface = -1, int Receiver = -1, bool BrandOnly = false);
    public const int WlmouseVendor = 0x36A7, GwolvesVendor = 0x33E4, LamzuVendor = 0x37B0;
    public static readonly IReadOnlySet<int> LamzuBootloaderProducts = new HashSet<int>
        { 0x0002, 0x0004, 0x0006, 0x0008, 0x000A, 0x0012, 0x0018, 0x002F, 0x0033, 0x0037, 0x0041, 0x0043 };
    public static readonly IReadOnlyList<F83Model> F83Models = BuildF83();
    private static List<F83Model> BuildF83()
    {
        var models = new List<F83Model>
        {
            new(WlmouseVendor, 0xA880, "WLmouse Beast X Max", false), new(WlmouseVendor, 0xA887, "WLmouse Beast X", false),
            new(WlmouseVendor, 0xA868, "WLmouse Beast X Mini Pro", false),
            new(WlmouseVendor, 0xA882, "WLmouse", false, BrandOnly: true),
            new(0x373E, 0x0065, "WLmouse", false, BrandOnly: true),
            new(WlmouseVendor, 0xA863, "WLmouse Huan", false), new(WlmouseVendor, 0xA864, "WLmouse Huan", true, Receiver: 0xA863),
            new(WlmouseVendor, 0xA859, "WLmouse Huan M", true, Receiver: 0xA863),
            new(WlmouseVendor, 0xA866, "WLmouse Beast Miao", false), new(WlmouseVendor, 0xA867, "WLmouse Beast Miao", true, Receiver: 0xA866),
            new(WlmouseVendor, 0xA869, "WLmouse Beast X Mini Pro", true, Receiver: 0xA868),
            new(WlmouseVendor, 0xA870, "WLmouse Beast X Pro", false), new(WlmouseVendor, 0xA871, "WLmouse Beast X Pro", true, Receiver: 0xA870),
            new(WlmouseVendor, 0xA872, "WLmouse Strider", false), new(WlmouseVendor, 0xA873, "WLmouse Strider", true, Receiver: 0xA872),
            new(WlmouseVendor, 0xA874, "WLmouse Ying", false), new(WlmouseVendor, 0xA875, "WLmouse Ying", true, Receiver: 0xA874),
            new(WlmouseVendor, 0xA878, "WLmouse Sword X", false), new(WlmouseVendor, 0xA879, "WLmouse Sword X", true, Receiver: 0xA878),
            new(WlmouseVendor, 0xA881, "WLmouse Beast X Max", true, Receiver: 0xA880),
            new(WlmouseVendor, 0xA883, "WLmouse Beast X", false), new(WlmouseVendor, 0xA884, "WLmouse Beast X", true, Receiver: 0xA883),
            new(WlmouseVendor, 0xA885, "WLmouse Beast X Mini", false), new(WlmouseVendor, 0xA886, "WLmouse Beast X Mini", true, Receiver: 0xA885),
            new(WlmouseVendor, 0xA860, "WLmouse Beast G", false), new(WlmouseVendor, 0xA861, "WLmouse Beast G", true, Receiver: 0xA860),
            new(WlmouseVendor, 0xA856, "WLmouse Beast X V2", false), new(WlmouseVendor, 0xA857, "WLmouse Beast X V2", true, Receiver: 0xA856),
            new(0x373E, 0x001E, "LAMZU Maya X", false, Interface: 2), new(0x373E, 0x001C, "LAMZU Maya X", true, Interface: 2, Receiver: 0x001E),
            new(0x37B0, 0x0010, "LAMZU Inca", false, Interface: 2), new(0x37B0, 0x0009, "LAMZU Inca", true, Interface: 2, Receiver: 0x0010),
            new(0x2023, 0xF013, "MCHOSE A5 Pro Max", false, Clamp: true), new(0x2023, 0xF015, "MCHOSE A5 Pro Max", false, Clamp: true),
            new(0x2023, 0xF019, "MCHOSE A5 Pro Max", true, Clamp: true),
            // The A5 Pro's and AX5's ids, by Klegus/mchose-macos's table (MIT), whose transport (feature report 0 on interface 2,
            new(0x2023, 0xF017, "MCHOSE A5 Pro", true, Clamp: true, Interface: 2), new(0x2023, 0xF022, "MCHOSE AX5 Pro Max", true, Clamp: true, Interface: 2),
            new(0x2023, 0xF024, "MCHOSE AX5 Pro", false, Clamp: true, Interface: 2),
            new(0x2023, 0xF026, "MCHOSE AX5 Pro", true, Clamp: true, Interface: 2, Receiver: 0xF024),
            new(GwolvesVendor, 0x3854, "G-Wolves", false, Strict: true),
        };
        foreach (var product in new[] { 0x0001, 0x0003, 0x000B, 0x000C, 0x000D, 0x000E, 0x000F, 0x0013, 0x0015, 0x0019, 0x001B,
            0x001E, 0x0023, 0x0027, 0x002A, 0x002B, 0x002E, 0x0032, 0x0036, 0x003B, 0x003F, 0x0048, 0x0054 })
            models.Add(new(LamzuVendor, product, "LAMZU", false, Interface: 2, BrandOnly: true));
        foreach (var (product, receiver, name) in new[]
        {
            (0x0005, 0x000C, "LAMZU Tachi"), (0x0007, 0x000E, "LAMZU Paro"), (0x0011, 0x0015, "LAMZU Maya"),
            (0x0017, 0x001B, "LAMZU Thorn"), (0x001C, 0x001E, "LAMZU Tachi Lite"), (0x001F, -1, "LAMZU Maya X V2"),
            (0x0021, 0x0023, "LAMZU Thorn V2"), (0x0025, 0x0027, "LAMZU Atlantis OG Champion"), (0x0028, 0x002A, "LAMZU Atlantis Mini"),
            (0x002C, 0x002E, "LAMZU Maya M"), (0x0030, 0x0032, "LAMZU Thorn V2"), (0x0034, 0x0036, "LAMZU"),
            (0x0038, 0x0036, "LAMZU"), (0x003A, 0x003B, "LAMZU Maya X"), (0x003C, 0x0036, "LAMZU Maya"),
            (0x003E, 0x003F, "LAMZU Atlantis Mini"), (0x0040, 0x002E, "LAMZU Thorn V2"), (0x0042, 0x0036, "LAMZU Orcus"),
            (0x0044, 0x0048, "LAMZU Maya X"), (0x0046, 0x0054, "LAMZU Atlantis Mini"), (0x0050, 0x0048, "LAMZU Maya"),
            (0x0052, 0x0048, "LAMZU Maya M"), (0x0056, 0x0048, "LAMZU Orcus V2"), (0x0058, 0x0048, "LAMZU LX11"),
            (0x005A, 0x0048, "LAMZU Inca V2"),
        })
            models.Add(new(LamzuVendor, product, name, true, Interface: 2, Receiver: receiver, BrandOnly: true));
        models.Add(new(0x373E, 0x0016, "LAMZU", false, Interface: 2, BrandOnly: true));
        models.Add(new(0x373E, 0x001D, "LAMZU", false, Interface: 2, BrandOnly: true));
        foreach (var (product, name) in new[] { (0x5418, "HTS Plus"), (0x5419, "HTS Plus"), (0x5219, "HTS Plus Pro"), (0x4718, "Lycan"), (0x4719, "Lycan"),
            (0x5618, "HTXU"), (0x5619, "HTXU"), (0x3619, "Fenrir Pro"), (0x3519, "Fenrir Asym"), (0x2719, "HTX Mini"), (0x4219, "WARG") })
            models.Add(new(GwolvesVendor, product, "G-Wolves " + name, true, Strict: true, Receiver: 0x3854));
        foreach (var (receiver, cable, name, exchange) in new[]
        {
            (0x3817, 0x3808, "HTM Plus", F83Exchange.New), (0x6817, 0x6808, "HSK Pro 2.0", F83Exchange.New), (0x5617, 0x5608, "HTXU", F83Exchange.New),
            (0x3617, 0x3608, "Fenrir Pro", F83Exchange.New), (0x3917, 0x3908, "VUK", F83Exchange.Old), (0x7913, 0x7904, "HT-S2", F83Exchange.Old),
            (0x3717, 0x3708, "Fenrir Max", F83Exchange.Old), (0x5317, 0x5308, "HTS Ultra", F83Exchange.Old), (0x7713, 0x7704, "HTR", F83Exchange.Old),
            (0x3517, 0x3508, "Fenrir", F83Exchange.Old), (0x7917, 0x7908, "HT-S2 Pro", F83Exchange.Old), (0x5817, 0x5808, "HSK Pro", F83Exchange.Old),
            (0x5807, -1, "HSK Pro", F83Exchange.Old), (0x2717, 0x2708, "HTX Mini", F83Exchange.Old), (0x5417, 0x5408, "HTS Plus", F83Exchange.Old),
            (0x5407, -1, "HTS Plus", F83Exchange.Old), (0x5717, 0x5708, "HTX", F83Exchange.Old), (0x5707, -1, "HTX", F83Exchange.Old),
            (0x5917, 0x5908, "HSK Plus", F83Exchange.Old), (0x5907, -1, "HSK Plus", F83Exchange.Old), (0x7203, 0x7204, "HSK Lite", F83Exchange.Old),
            (0x7717, 0x7708, "HTR Pro", F83Exchange.Old), (0x5803, 0x5804, "HSK Pro ACE", F83Exchange.Old), (0x5403, 0x5404, "HTS Plus ACE", F83Exchange.Old),
            (0x5703, 0x5704, "HTX ACE", F83Exchange.Old), (0x5903, 0x5904, "HSK Plus ACE", F83Exchange.Old),
        })
        {
            models.Add(new(GwolvesVendor, receiver, "G-Wolves " + name, false, exchange, Strict: true));
            if (cable >= 0) models.Add(new(GwolvesVendor, cable, "G-Wolves " + name, true, exchange, Strict: true, Receiver: receiver));
        }
        return models;
    }
    public static F83Model? F83Find(int vendor, int product) => F83Models.FirstOrDefault(model => model.Vendor == vendor && model.Product == product)
        ?? (vendor == WlmouseVendor && product is >= 0xA800 and <= 0xA8FF ? new(WlmouseVendor, product, "WLmouse", false, BrandOnly: true)
            : vendor == LamzuVendor && !LamzuBootloaderProducts.Contains(product) ? new(LamzuVendor, product, "LAMZU", false, Interface: 2, BrandOnly: true) : null);
    public static bool IsWlmouseF83(F83Model model) => model.Vendor == WlmouseVendor || (model.Vendor == 0x373E && model.Product == 0x0065);
    public static bool IsLamzuF83(F83Model model) => model.Vendor == LamzuVendor || (model.Vendor == 0x373E && model.Product is 0x0016 or 0x001C or 0x001D or 0x001E);
    public static bool F83Collection(F83Model model, int iface, int usagePage, int featureLength, string productName = "")
        => model.Vendor == GwolvesVendor ? featureLength == 65
        : IsWlmouseF83(model)
            ? usagePage == 0xFFFF && featureLength == 65
              && !productName.Contains("DFU", StringComparison.OrdinalIgnoreCase) && !productName.Contains("Boot", StringComparison.OrdinalIgnoreCase)
        : IsLamzuF83(model)
            ? (model.Vendor == LamzuVendor ? iface != 0 : iface == 2) && featureLength == 65 && UsagePages.Vendor(usagePage)
              && !productName.Contains("DFU", StringComparison.OrdinalIgnoreCase) && !productName.Contains("Boot", StringComparison.OrdinalIgnoreCase)
        : usagePage == 0xFFFF && featureLength >= 65 && (model.Interface < 0 || iface == model.Interface);

    public static byte[] F83Request(F83Model model)
    {
        var frame = new byte[65];
        if (model.Exchange == F83Exchange.Old) { frame[2] = 0x02; frame[3] = 0x8F; frame[4] = (byte)(model.Cable ? 0x00 : 0x01); }
        else { frame[3] = 0x02; frame[4] = 0x02; frame[6] = 0x83; }
        return frame;
    }
    public static BatteryRead? F83Battery(F83Model model, byte[] reply)
    {
        foreach (int at in new[] { 1, 0 })
        {
            if (reply.Length < at + (model.Exchange == F83Exchange.Old ? 6 : 8)) continue;
            byte marker = reply[at];
            bool shaped = model.Exchange == F83Exchange.Old
                ? reply[at + 1] == 0x02 && reply[at + 2] == 0x8F
                : (reply[at + 4] == 0x00 || IsLamzuF83(model) && reply[at + 3] == 0x02) && reply[at + 5] == 0x83;
            if (!shaped || marker is not (0xA1 or 0xA2)) continue;
            if (marker == 0xA2 && (model.Strict || model.Exchange == F83Exchange.Old)) return new(null, Asleep: true);
            if (marker == 0xA2 && model.Clamp) continue;
            int charging = model.Exchange == F83Exchange.Old ? reply[at + 4] : reply[at + 6], level = model.Exchange == F83Exchange.Old ? reply[at + 5] : reply[at + 7];
            if (marker == 0xA2 && level == 0 && charging == 0) continue;
            if (level > 100 && !model.Clamp) return null;
            return new(Math.Min(level, 100), charging != 0);
        }
        return null;
    }

    public static BatteryRead? WlmouseHeartbeat(byte[] reply)
    {
        foreach (int at in new[] { 0, 1 })
            if (reply.Length >= at + 4 && reply[at] == 0x03 && reply[at + 1] == 0x00 && reply[at + 2] is > 0 and <= 100 && reply[at + 3] <= 1)
                return new(reply[at + 2], reply[at + 3] != 0);
        return null;
    }

    // myfinder-device-battery's mchose.py reads it (AGPL; facts only; HaloBattery and Voltide measured 1 on the cable); on the
    public const int MchoseRealtek = 0x5253;
    public static readonly IReadOnlySet<int> MchoseRealtekProducts = new HashSet<int> { 0x1001, 0x100A, 0x100B, 0x1020, 0x4015, 0x4018, 0x4019, 0x4021, 0x4022, 0x4023 };
    public static byte[] MchoseRealtekRequest(bool longReport)
    {
        var frame = new byte[longReport ? 65 : 21];
        frame[0] = (byte)(longReport ? 0x12 : 0x11);
        frame[1] = 0x06 ^ 0xFF;
        for (int i = 2; i < frame.Length; i++) frame[i] = 0xFF;
        return frame;
    }
    public static (BatteryRead Read, int Model)? MchoseRealtekBattery(byte[] reply, int device)
    {
        if (reply.Length < 13 || reply[0] is not (0x11 or 0x12) || reply[1] != (0x06 ^ 0xFF)) return null;
        int Byte(int at) => reply[2 + at] ^ 0xFF;
        int vendor = Byte(0) | Byte(1) << 8;
        if (vendor is not (MchoseRealtek or MchoseVendor or MchoseKeyboardVendor) || Byte(9) > 100) return null;
        int model = Byte(2) | Byte(3) << 8;
        bool charging = device == MchoseKeyboardVendor ? Byte(10) == 1 : Byte(10) != 0;
        return Byte(9) == 0 ? (new(null, Asleep: true), model) : (new(Byte(9), charging), model);
    }

    // The A5 V2 Ultra's receiver 3837:100C, as myfinder-device-battery's mchose.py reads it (AGPL; facts only; from M HUB's
    // when no two do, the last answer stands, as WanCixiong/MCHOSE-Tray-Indicator (MIT, measured on a 100C) takes the first
    public const int MchoseA5V2Receiver = 0x100C;
    public const int MchoseA5V2Rounds = 20, MchoseA5V2WaitMs = 90, MchoseA5V2BudgetMs = 2000;
    public static byte[]? MchoseA5V2Request(int length)
    {
        if (length is not (21 or 65)) return null;
        var frame = new byte[length];
        frame[0] = 0x11; frame[1] = 0x06 ^ 0xFF;
        for (int i = 2; i < 21; i++) frame[i] = 0xFF;
        return frame;
    }
    public static byte[]? MchoseA5V2Payload(byte[] reply)
    {
        if (reply.Length < 13 || reply[0] != 0x11 || reply[1] != (0x06 ^ 0xFF)) return null;
        var payload = new byte[11];
        for (int i = 0; i < 11; i++) payload[i] = (byte)(reply[2 + i] ^ 0xFF);
        if (payload.All(b => b == 0) || (payload[0] | payload[1] << 8) is not (MchoseVendor or MchoseKeyboardVendor)
            || (payload[2] | payload[3] << 8) == 0 || payload[9] > 100) return null;
        return payload;
    }
    public static (BatteryRead Read, int Model) MchoseA5V2Battery(byte[] payload) => (new(payload[9], payload[10] != 0), payload[2] | payload[3] << 8);
    public static string? MchoseRealtekModel(int model) => model switch
    {
        0x00B0 => "MCHOSE L7 Pro", 0x00B1 => "MCHOSE L7 Ultra", 0x00C0 => "MCHOSE L7",
        0x0020 => "MCHOSE M7", 0x0030 => "MCHOSE M7 Pro", 0x0031 => "MCHOSE M7 Ultra", 0x0070 => "MCHOSE A7",
        _ => null
    };

    public enum MchoseRead { Realtek, Status, Audio, Frame4D, Gmouse, Config, Qhw, By }
    // K20 (60C4) and K20 GT (60C6) speakers, by wzk112/MchoseHub's device catalog (no license; the ids only).
    public static DeviceKind? MchoseKind(int product, string name, bool legacy = false) => product switch
    {
        0x1012 or 0x6008 => DeviceKind.Other,
        _ when Devices.Named(name) is { } named => named,
        0x600A or 0x6045 => DeviceKind.Headphones,
        0x6009 or 0x600D or 0x6011 or 0x6013 when !legacy => DeviceKind.Headphones,
        0x6003 or 0x60C4 or 0x60C6 when !legacy => DeviceKind.Speaker,
        0x1015 or 0x2023 or 0x2025 or 0x201B => DeviceKind.Keyboard,
        _ when MchoseConfigProducts.Contains(product) => DeviceKind.Keyboard,
        _ => null
    };
    public static IReadOnlyList<MchoseRead> MchoseReads(int product, string name, int usagePage, int usage, int featureLength, int outputLength,
        IReadOnlySet<byte>? outputIds = null, IReadOnlySet<byte>? featureIds = null, IReadOnlySet<byte>? inputIds = null)
    {
        MchoseRead[] order = MchoseUpdateProducts.Contains(product) ? []
            : product == MchoseA5V2Receiver ? [MchoseRead.Realtek]
            : MchoseConfigProducts.Contains(product) ? [MchoseRead.Config]
            : MchoseQhwProducts.Contains(product) ? [MchoseRead.Qhw, MchoseRead.Status]
            : product == 0x201B ? [MchoseRead.By]
            : MchoseKind(product, name) switch
        {
            DeviceKind.Mouse => [MchoseRead.Realtek, MchoseRead.Frame4D, MchoseRead.Gmouse, MchoseRead.Status],
            DeviceKind.Keyboard => [MchoseRead.Status],
            DeviceKind.Headphones or DeviceKind.Earbuds or DeviceKind.Speaker when MchoseStatusHeadsets.Contains(product) => [MchoseRead.Status],
            DeviceKind.Headphones or DeviceKind.Earbuds or DeviceKind.Speaker => [MchoseRead.Audio, MchoseRead.Status],
            null => [MchoseRead.Realtek, MchoseRead.Frame4D, MchoseRead.Gmouse, MchoseRead.Audio, MchoseRead.Status],
            _ => []
        };
        bool Output(byte id) => outputIds is null || outputIds.Contains(id);
        bool unlisted55 = outputIds is { Count: 0 } && inputIds is not null && inputIds.Contains(0x55);
        bool audio = MchoseKind(product, name) is DeviceKind.Headphones or DeviceKind.Earbuds or DeviceKind.Speaker;
        return [.. order.Where(read => read switch
        {
            MchoseRead.Realtek => product == MchoseA5V2Receiver
                ? usagePage == 0xFF01 && usage == 0x0001 && featureLength is 21 or 65 && (featureIds is null || featureIds.Contains(0x11))
                : MchoseRealtekProducts.Contains(product) && usagePage == 0xFF01 && featureLength >= 21 && (featureIds is null || featureIds.Contains(0x11) || featureIds.Contains(0x12)),
            MchoseRead.Audio => usagePage >= 0xFF00 && outputLength >= 64 && (Output(0x55) || unlisted55),
            MchoseRead.Status => usagePage >= 0xFF00 && outputLength >= 64 && (Output(0x55) || unlisted55 && audio),
            MchoseRead.Frame4D => usagePage is 0xFF01 or 0xFF0B && usage != 0x0010 && Output(0x4D),
            MchoseRead.Gmouse => usagePage == 0xFF01 && usage == 0x0010 && outputLength >= 65 && Output(0x00),
            MchoseRead.Config => MchoseConfigProducts.Contains(product) && usagePage == 0x0001 && usage == 0x0000 && outputLength >= 65 && Output(0x00),
            MchoseRead.Qhw => MchoseQhwProducts.Contains(product) && !name.Contains("CH585", StringComparison.OrdinalIgnoreCase)
                && usagePage == 0xFF80 && usage == 0x0001 && outputLength >= 9 && Output(0x4D),
            MchoseRead.By => product == 0x201B && usagePage == 0xFF02 && outputLength >= 20 && Output(0x13),
            _ => false
        })];
    }

    public static readonly IReadOnlySet<int> MchoseUpdateProducts = new HashSet<int>
        { 0x1017, 0x2024, 0x2026, 0x200F, 0x2010, 0x2019, 0x201F, 0x2022, 0x3009, 0x300B, 0x3014, 0x3027, 0x3029, 0x3034, 0x303D, 0x301F };
    public const int MchoseConfigReceiver = 0x3033;
    public static readonly IReadOnlySet<int> MchoseConfigProducts = new HashSet<int> { MchoseConfigReceiver, 0x200E, 0x2015, 0x2020, 0x2021 };
    public static byte[] MchoseConfigRequest()
    {
        var frame = new byte[65];
        new byte[] { 0x00, 0x55, 0x05, 0x00, 0x38, 0x38, 0x00, 0x00, 0x00 }.CopyTo(frame, 0);
        return frame;
    }
    public static BatteryRead? MchoseConfig(byte[] r)
    {
        if (r.Length < 41 || r[0] != 0xAA || r[1] != 0x05 || r[5] != 0x00 || r[6] != 0x00) return null;
        int size = r[4];
        if (size is < 33 or > 0x38 || r.Length < 8 + size) return null;
        int sum = 0;
        for (int i = 4; i < 8 + size; i++) sum += r[i];
        if (r[3] != (byte)sum) return null;
        int level = r[40] & 0x7F;
        return level is > 0 and <= 100 ? new(level, (r[40] & 0x80) != 0) : null;
    }

    // sequence one more on every request (myfinder-device-battery's mchose_qhw_keyboard.py, AGPL; facts only). The answer has
    public static readonly IReadOnlySet<int> MchoseQhwProducts = new HashSet<int> { 0x1015, 0x2025, 0x2023 };
    public static byte[] MchoseQhwRequest(byte sequence) => [0x4D, 0x01, 0x03, 0x00, 0x04, 0x09, 0x00, sequence, (byte)(0x0E ^ sequence)];
    public static BatteryRead? MchoseQhw(byte[] r, byte sequence)
    {
        if (r.Length < 11 || r[0] != 0x4D || r[1] != 0x01 || r[2] != 0x03 || r[3] != 0x02 || r[4] != 0x04 || r[5] != 0x09 || r[6] != 0x00 || r[7] != sequence) return null;
        int level = r[9];
        return level <= 100 && r[8] <= 2 ? new(level, r[8] == 1) : null;
    }

    public static byte[] MchoseStatusRequest() { var frame = new byte[64]; frame[0] = 0x55; frame[1] = 0x65; frame[2] = 0x01; return frame; }
    public static BatteryRead? MchoseStatus(byte[] r) => r.Length < 4 || r[0] != 0x55 || r[1] != 0x65 ? null : r[3] switch
    {
        26 => new(null, Asleep: true),
        2 or 3 or 4 when r[2] <= 100 => new(r[2], r[3] == 3),
        _ => null
    };
    // reads them (AGPL; facts only; upstream-protocols.md's V9 Turbo+ and X9 sections): 2 the level on battery (the Turbo+'s
    public static readonly IReadOnlySet<int> MchoseStatusHeadsets = new HashSet<int> { 0x600A, 0x6045 };
    public static BatteryRead? MchoseHeadsetStatus(byte[] r) => r.Length < 4 || r[0] != 0x55 || r[1] != 0x65 ? null : r[3] switch
    {
        26 => new(null, Asleep: true),
        2 when r[2] <= 100 => new(r[2]),
        0 when r[2] == 0x01 => null,
        0 or 3 => new(null, true),
        _ => null
    };

    public static byte[] MchoseAudioRequest()
    {
        var frame = new byte[64];
        new byte[] { 0x55, 0xAA, 0x01, 0x00, 0x01, 0x00, 0x01, 0x0B, 0x00 }.CopyTo(frame, 0);
        return frame;
    }
    public static BatteryRead? MchoseAudio(byte[] r)
    {
        if (r.Length < 11 || r[0] != 0x55 || r[1] != 0xAA || r[5] != 0x00 || r[6] != 0x01 || r[7] != 0x0B) return null;
        int flags = r[3], length = r[4];
        if (flags > 1 || length < 3 || r.Length < 8 + length) return null;
        int check = flags ^ length ^ r[5] ^ r[6] ^ r[7];
        for (int i = 8; i < 8 + length - 1; i++) check ^= r[i];
        if (r[8 + length - 1] != (flags == 1 ? check : 0)) return null;
        if (r[8] == 0) return new(null, Asleep: true);
        int level = r[9] & 0x7F;
        return level <= 100 ? new(level, (r[9] & 0x80) != 0) : null;
    }

    // charging is the high nibble 1 below 100 % (myfinder-device-battery's mchose_by_keyboard.py, AGPL; facts only, from M HUB's
    // read. Facts only from marsuyone's notes (no license); HaloBattery is MIT, kmizmal/mchose-battery GPL (facts only).
    public const int MchoseKeyboardVendor = 0x41E4, MchoseKeyboardReceiver = 0x2001, MchoseG98V2Receiver = 0x2004;
    // MIT, measured; its receiver is 3837:100C).
    public const int MchoseA5Cable = 0x1101;
    public const int MchoseRealtekV2Receiver = 0x1102;
    public static byte[] MchoseKeyboardRequest()
    {
        var frame = new byte[20]; frame[0] = 0x13; frame[1] = 0x4A; frame[2] = 0x01;
        frame[19] = MchoseKeyboardSum(frame);
        return frame;
    }
    private static byte MchoseKeyboardSum(byte[] frame) { int sum = 0; for (int i = 0; i < 19; i++) sum += frame[i]; return (byte)sum; }
    public static BatteryRead? MchoseKeyboardBattery(byte[] reply, bool modelKnown)
        => reply.Length >= 20 && reply[0] == 0x13 && reply[1] == 0x4A && reply[4] > 0 && reply[5] is > 0 and <= 100 && reply[19] == MchoseKeyboardSum(reply)
            ? modelKnown ? ByFlags(reply[5], reply[6], modelKnown) : new(reply[5], (reply[6] & 0xF0) != 0) : null;
    public static BatteryRead? ByFlags(int level, byte flags, bool modelKnown)
        => (flags & 0x0F) > 1 || flags >> 4 > 1 ? null : new(level, modelKnown && flags >> 4 == 1 && level < 100);

    public static readonly (int Vendor, int Product) AjazzGmouseReceiver = (0xA8A5, 0x2266);
    private static readonly (int Vendor, int Product) AjazzGmouseCable = (0xA8A4, 0x2266);
    public static readonly (int Vendor, int Product)[] Gmouse = [(0xA8A5, 0x2255), AjazzGmouseReceiver, AjazzGmouseCable];
    public static bool IsAjazzGmouse(int vendor, int product) => (vendor, product) == AjazzGmouseReceiver || (vendor, product) == AjazzGmouseCable;
    // "MCHOSE G7" or "MCHOSE G7 Pro" (MouseDock's rule for it, MIT; not measured there).
    public static bool GmouseNamed(int vendor, int product, string name)
        => vendor == 0xA8A4 && product == 0x2255 && name.Trim() is var trimmed
        && (trimmed.Equals("MCHOSE G7", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("MCHOSE G7 Pro", StringComparison.OrdinalIgnoreCase));
    public static byte[] GmouseRequest() { var frame = new byte[65]; new byte[] { 0x00, 0x55, 0x30, 0xA5, 0x0B, 0x2E, 0x01, 0x01, 0x01 }.CopyTo(frame, 0); return frame; }
    // asks it (AGPL; facts only; from M HUB's battery page): 00 55 ED, zeros to 65 bytes, answered by an input report starting
    public const int MchoseG3V2 = 0x4245;
    public static byte[] G3V2OnlineRequest() => BrandFamilies.Frame(65, 0x00, 0x55, 0xED);
    public static int? G3V2Online(byte[] reply)
    {
        int at = reply.Length > 1 && reply[0] == 0xAA && reply[1] == 0xED ? 0 : reply.Length > 2 && reply[1] == 0xAA && reply[2] == 0xED ? 1 : -1;
        return at < 0 || reply.Length < at + 9 ? null : reply[at + 8];
    }
    public static readonly (int Vendor, int Product) N87Cable = (0xA8A4, 0x2355);
    public static readonly (int Vendor, int Product)[] N87Ids = [(0xA8A5, 0x2255), N87Cable];
    public static byte[] N87Request() => BrandFamilies.Frame(64, 0xF0, 0x30, 0x02, 0x00, 0x02);
    public static BatteryRead? N87Battery(byte[] r)
    {
        if (r.Length < 10 || r[0] != 0xF0 || r[1] != 0x30 || r[2] != 0x02 || r[4] is < 2) return null;
        int sum = 0; for (int i = 4; i < r.Length && i < 64; i++) sum += r[i];
        if (r[3] != (byte)sum) return null;
        return r[8] is > 0 and <= 100 ? new(r[8], r[9] == 1) : null;
    }
    public static BatteryRead? GmouseBattery(byte[] reply)
    {
        int at = reply.Length > 1 && reply[0] == 0xAA && reply[1] == 0x30 ? 0 : reply.Length > 2 && reply[1] == 0xAA && reply[2] == 0x30 ? 1 : -1;
        if (at < 0 || reply.Length < at + 10 || reply[at + 8] is 0 or > 100) return null;
        return new(reply[at + 8], reply[at + 9] != 0);
    }

    // families-2026-11.md, AGPL; facts only), so one without a product string is named for the receiver, not a model.
    public const string LingbaoFallbackName = "2.4G Wireless Receiver";
    public static byte[] LingbaoRequest() { var frame = new byte[65]; frame[1] = 0xF7; return frame; }
    public static BatteryRead? LingbaoBattery(byte[] reply)
        => reply.Length >= 6 && reply[0] == 0 && reply[2] == 0 && reply[4] == 0x01 && reply[3] <= 100 ? new(reply[3], reply[5] == 1) : null;

    public static byte[] NzxtRequest() { var frame = new byte[64]; frame[0] = 0x4E; frame[1] = 0x02; frame[2] = 0x81; frame[4] = 0xB0; return frame; }
    public static BatteryRead? NzxtBattery(byte[] reply)
    {
        if (reply.Length < 27 || reply[0] != 0x4E || reply[1] != 0x02 || reply[2] != 0x97) return null;
        int level = reply[17] | reply[18] << 8;
        return level <= 100 ? new(level, (reply[22] & 0x01) != 0) : null;
    }

    public enum StatusBlock { Cherry, Hecate }
    public static byte[] StatusBlockRequest(StatusBlock kind) { var frame = new byte[64]; frame[0] = 0x04; frame[3] = 0x1A; frame[4] = (byte)(kind == StatusBlock.Cherry ? 0x04 : 0x00); return frame; }
    public static BatteryRead? StatusBlockBattery(StatusBlock kind, byte[] reply)
        => reply.Length >= 10 && reply[0] == 0x04 && reply[3] == 0x1A && reply[8] <= 100
            ? new(reply[8], kind == StatusBlock.Cherry ? (reply[9] & 0x01) != 0 : reply[9] == 1) : null;

    // (MIT; measured on a 1231 receiver): output report 0xBA [link (A5 the receiver, FF the cable), AA (the battery query; A4
    public const int RapooVendor = 0x24AE;
    public static readonly int[] RapooGen1Products = [0x1231, 0x4431];
    public const byte RapooGen1Report = 0xBA;
    public static byte[] RapooGen1Request(bool cable) { var frame = new byte[8]; frame[0] = RapooGen1Report; frame[1] = (byte)(cable ? 0xFF : 0xA5); frame[2] = 0xAA; return frame; }
    public static bool RapooQueryCollection(int product, int usagePage, int usage, int outputLength, IReadOnlySet<byte>? outputIds)
        => !RapooGen1Products.Contains(product) && !Pushes.RapooProducts.Contains(product) && !Pushes.RapooListenedKeyboard(product)
        && UsagePages.Vendor(usagePage) && outputLength >= 8 && (outputIds is null ? usage == 0x000E : outputIds.Contains(RapooGen1Report));
    public static bool? RapooGen1Status(byte[] reply)
    {
        int at = reply.Length > 1 && reply[0] == RapooGen1Report ? 1 : 0;
        return reply.Length > at ? reply[at] == 0x01 : null;
    }
    public static BatteryRead? RapooGen1Battery(byte[] reply)
    {
        int at = reply.Length > 1 && reply[0] == RapooGen1Report ? 1 : 0;
        if (reply.Length < at + 3 || reply[at] != 0x01 || reply[at + 1] is not (1 or 2)) return null;
        return new(Math.Min((int)reply[at + 2], 100), reply[at + 1] == 2);
    }

    public static readonly (string Receiver, string Cable)[] Twins = BuildTwins();
    private static (string, string)[] BuildTwins()
    {
        var twins = new List<(string, string)>();
        void Pair(int vendor, int receiver, int cable) => twins.Add((Devices.Hardware(vendor, receiver), Devices.Hardware(vendor, cable)));
        foreach (var cable in F83Models.Where(model => model.Receiver >= 0)) Pair(cable.Vendor, cable.Receiver, cable.Product);
        Pair(0x2023, 0xF013, 0xF019); Pair(0x2023, 0xF015, 0xF019);
        foreach (int receiver in new[] { 0xAE1C, 0xAE8A, 0xAE8C })
            foreach (int cable in new[] { 0xAE11, 0xAE12, 0xAE13, 0xAE14, 0xAE15, 0xAE16 })
                Pair(NordicVendor, receiver, cable);
        foreach (int receiver in new[] { 0xAC1C, 0xAD8C })
            foreach (int cable in new[] { 0xAC11, 0xAC12, 0xAC13 })
                Pair(NordicVendor, receiver, cable);
        foreach (var (receiver, cable) in NinjutsoMice.Pairs) Pair(NinjutsoMice.Vendor, receiver, cable);
        foreach (var cable in CompxSplit.Where(model => model.Receiver >= 0)) Pair(cable.Vendor, cable.Receiver, cable.Product);
        Pair(0x1E71, 0x2101, 0x2129);
        // myfinder-device-battery (AGPL; facts only): its users' diagnostics show both entries of these mice while they charge,
        Pair(AtkVendor, 0x1278, 0x1293);
        twins.Add((Devices.Hardware(0x089D, 0x062F), Devices.Hardware(0x088D, 0x062E)));
        foreach (var (receiver, cable) in Asus.Pairs) Pair(Asus.Vendor, receiver, cable);
        foreach (var (receiver, cable) in SteelSeriesMice.Pairs) Pair(Headsets.SteelSeries, receiver, cable);
        foreach (var (receiver, cable) in AulaMice.Twins) Pair(AulaMice.Vendor, receiver, cable);
        foreach (var cable in F83Models.Where(model => model.Vendor == WlmouseVendor && model.Cable))
        {
            Pair(WlmouseVendor, 0xA882, cable.Product);
            twins.Add((Devices.Hardware(0x373E, 0x0065), Devices.Hardware(WlmouseVendor, cable.Product)));
        }
        Pair(WlmouseVendor, 0xA887, 0xA884);
        foreach (var (receiver, cable) in new[] { (0x000B, 0x0005), (0x000D, 0x0007), (0x000F, 0x0009), (0x0013, 0x0011),
            (0x0019, 0x0017), (0x002B, 0x0028), (0x0032, 0x0040) })
            Pair(LamzuVendor, receiver, cable);
        Pair(0x373E, 0x001D, 0x001C);
        twins.Add((Devices.Hardware(0x373E, 0x0016), Devices.Hardware(LamzuVendor, 0x001F)));
        foreach (var (receiver, cable) in new[] { (0xAA20, 0xAA10), (0xAA20, 0xAA23), (0xAA20, 0xAA25), (0xAA22, 0xAA21),
            (0xAA22, 0xAA27), (0xAA22, 0xAA28), (0xAA06, 0xAA05), (0xAA09, 0xAA05), (0xAA06, 0xAA02), (0xAA09, 0xAA02),
            (0xAA06, 0xAA03), (0xAA09, 0xAA03), (0xAA04, 0xAA02), (0xAA04, 0xAA03) })
            Pair(Xiberia.Vendor, receiver, cable);
        Pair(0x3554, 0x1112, 0x1111); Pair(0x3554, 0xFB1E, 0xFB1D);
        return [.. twins.Distinct()];
    }
    public static readonly (string Receiver, string Cable)[] CableWins = BuildCableWins();
    private static (string, string)[] BuildCableWins()
    {
        var pairs = new List<(string, string)>
        {
            (Devices.Hardware(AirohaRace.Audeze, AirohaRace.Maxwell), Devices.Hardware(AirohaRace.Audeze, AirohaRace.MaxwellCable)),
            (Devices.Hardware(AirohaRace.Audeze, AirohaRace.MaxwellXbox), Devices.Hardware(AirohaRace.Audeze, AirohaRace.MaxwellCable)),
            (Devices.Hardware(WobRainy.Vendor, WobRainy.Receiver), Devices.Hardware(WobRainy.Vendor, WobRainy.Cable)),
            (Devices.Hardware(WobRainy.Vendor, 0x3091), Devices.Hardware(WobRainy.Vendor, 0x3098)),
            (Devices.Hardware(WobRainy.Vendor, WobRainy.RdrReceiver), Devices.Hardware(WobRainy.Vendor, 0x3004)),
            (Devices.Hardware(WobRainy.Vendor, WobRainy.RdrReceiver), Devices.Hardware(WobRainy.Vendor, 0x3009)),
            (Devices.Hardware(WobRainy.Vendor, WobRainy.RdrReceiver), Devices.Hardware(WobRainy.Vendor, 0x3025)),
            (Devices.Hardware(RazerHeadsets.Vendor, 0x0565), Devices.Hardware(RazerHeadsets.Vendor, 0x056E)),
            (Devices.Hardware(RazerHeadsets.Vendor, 0x0568), Devices.Hardware(RazerHeadsets.Vendor, 0x0567)),
            (Devices.Hardware(RazerHeadsets.Vendor, 0x0588), Devices.Hardware(RazerHeadsets.Vendor, 0x0587)),
            (Devices.Hardware(NuPhy.Vendor, 0x8F01), Devices.Hardware(NuPhy.Vendor, 0xA011)),
            (Devices.Hardware(NuPhy.Vendor, 0x8F01), Devices.Hardware(NuPhy.Vendor, 0x6139)),
            (Devices.Hardware(Headsets.HyperXHp, 0x0995), Devices.Hardware(Headsets.HyperXHp, 0x0795)),
        };
        foreach (var model in RazerBlackSharkV3.Models)
            pairs.Add((Devices.Hardware(RazerBlackSharkV3.Vendor, model.Dongle), Devices.Hardware(RazerBlackSharkV3.Vendor, model.Cable)));
        foreach (var product in NuPhy.KnownNames.Keys)
            if (product is >= 0x1026 and <= 0x10FF)
                pairs.Add((Devices.Hardware(NuPhy.Vendor, NuPhy.U1Dongle), Devices.Hardware(NuPhy.Vendor, product)));
        foreach (var cable in F83Models.Where(model => model.Vendor == WlmouseVendor && model.Cable))
        {
            pairs.Add((Devices.Hardware(WlmouseVendor, 0xA882), Devices.Hardware(WlmouseVendor, cable.Product)));
            pairs.Add((Devices.Hardware(0x373E, 0x0065), Devices.Hardware(WlmouseVendor, cable.Product)));
            if (cable.Receiver >= 0) pairs.Add((Devices.Hardware(WlmouseVendor, cable.Receiver), Devices.Hardware(WlmouseVendor, cable.Product)));
        }
        pairs.Add((Devices.Hardware(WlmouseVendor, 0xA887), Devices.Hardware(WlmouseVendor, 0xA884)));
        return [.. pairs.Distinct()];
    }
    private static bool TryParseHardware(string hardware, out int vendor, out int product)
    {
        vendor = 0; product = 0;
        return hardware.Length == 9 && hardware[4] == ':'
            && int.TryParse(hardware.AsSpan(0, 4), System.Globalization.NumberStyles.HexNumber, null, out vendor)
            && int.TryParse(hardware.AsSpan(5, 4), System.Globalization.NumberStyles.HexNumber, null, out product);
    }
    public static bool Shadowed(DeviceBattery device, IEnumerable<DeviceBattery> devices)
    {
        if (device.Hardware is not { } hardware) return false;
        if (AresonShadowed(device, devices) || Ak966Shadowed(device, devices)) return true;
        if (device.Asleep && Twins.Any(twin => twin.Receiver == hardware && devices.Any(other => !other.Asleep && other.Percent is not null && other.Hardware == twin.Cable)))
            return true;
        if (CableWins.Any(twin => twin.Receiver == hardware && devices.Any(other => !other.Asleep && other.Percent is not null && other.Hardware == twin.Cable)))
            return true;
        if (hardware == Devices.Hardware(WlmouseVendor, 0xA882) || hardware == Devices.Hardware(0x373E, 0x0065))
            return devices.Any(other => !other.Asleep && other.Percent is not null && other.Hardware is { } h
                && TryParseHardware(h, out int v, out int p) && v == WlmouseVendor && p is >= 0xA800 and <= 0xA8FF
                && (other.Charging || F83Models.Any(m => m.Vendor == WlmouseVendor && m.Product == p && m.Cable))
                && !F83Models.Any(m => m.Vendor == WlmouseVendor && m.Product == p && !m.Cable));
        if (hardware == Devices.Hardware(NuPhy.Vendor, NuPhy.U1Dongle))
            return devices.Any(other => !other.Asleep && other.Percent is not null && other.Hardware is { } h
                && TryParseHardware(h, out int v, out int p) && v == NuPhy.Vendor
                && p is (>= 0x1026 and <= 0x10FF) or 0xA011 or 0x6139 && !NuPhy.IsExcluded(p));
        return false;
    }

    public const int InphicVendor = 0x248A, InphicWireless = 0x249A;
    public static byte[] InphicRequest(byte command, byte sequence, params byte[] payload)
    {
        var frame = new byte[33];
        frame[0] = 0x0C; frame[1] = 0x01; frame[2] = command; frame[4] = sequence;
        Array.Copy(payload, 0, frame, 5, Math.Min(payload.Length, frame.Length - 5));
        return frame;
    }
    public static (BatteryRead Read, byte[] Reply)? InphicExchange(Func<byte, bool> send, Func<byte[]?> fetch, Action<int> sleep, Func<byte> sequence)
    {
        for (int round = 0; round < 2; round++)
        {
            if (!send(sequence())) return null;
            for (int fetchCount = 0; fetchCount < 4; fetchCount++)
            {
                sleep(fetchCount == 0 ? 10 : 30);
                if (fetch() is { } reply && InphicBattery(reply) is { } battery) return (battery, reply);
            }
        }
        return null;
    }
    public static readonly IReadOnlyDictionary<string, string> InphicModels = new Dictionary<string, string>
    {
        ["M263"] = "Machenike M7 Pro", ["M230"] = "Machenike M720", ["M285"] = "Machenike M840", ["M909"] = "Inphic IN9",
    };
    public static string? InphicModel(byte[] reply)
        => reply.Length >= 12 && InphicModels.TryGetValue(System.Text.Encoding.ASCII.GetString(reply, 8, 4), out var name) ? name : null;
    public static BatteryRead? InphicBattery(byte[] reply)
    {
        if (reply.Length < 0x14 || reply[0] != 0x0C || reply[2] != 0x20 || reply[6] == 0 || reply[0x12] > 100) return null;
        if (InphicModel(reply) is { } model && model.StartsWith("Machenike", StringComparison.Ordinal))
            return reply[0x13] switch { 1 => new(null, true), 2 => new(100, true), _ => new(reply[0x12]) };
        return new(reply[0x12], reply[0x13] is 1 or 2);
    }

    public const int MchoseVendor = 0x3837;
    public static byte[] MchoseRequest()
    {
        var frame = new byte[64];
        frame[0] = 0x4D; frame[1] = 0x01; frame[2] = 0x01; frame[3] = 0x00; frame[4] = 0x00; frame[5] = 0x09;
        byte xor = 0; for (int i = 2; i < 8; i++) xor ^= frame[i];
        frame[8] = xor;
        return frame;
    }
    // 1016) answer (AGPL; facts only; OpenMouse's V3 codec): the payload at least 14 bytes, its first two the vendor 0x3837,
    public static BatteryRead? MchoseBattery(byte[] reply)
    {
        if (reply.Length < 9 || reply[0] != 0x4D || reply[1] != 0x01 || reply[2] > 1 || reply[4] != 0x00 || reply[5] != 0x09 || reply[8] == 0xFF) return null;
        int length = reply[3], end = 8 + length;
        if (length < 14 || end + reply[2] > reply.Length) return null;
        if (reply[2] == 1)
        {
            byte check = 0;
            for (int i = 2; i < end; i++) check ^= reply[i];
            if (reply[end] != check) return null;
        }
        if ((reply[8] | reply[9] << 8) != MchoseVendor || reply[8 + 10] == 0) return null;
        int level = reply[8 + 12];
        return level is > 0 and <= 100 ? new(level, reply[8 + 11] == 1) : null;
    }

    // with its 2.4 GHz receiver also on 248A:5C2F beside 249A:5C2F: myfinder-device-battery's docs/inphic-in9-xichen.md (AGPL;
    public const int AjazzWirelessVendor = 0x249A, AjazzReceiverProduct = 0x5C2F;
    public const int AjazzWiredVendor = 0x248A;
    public static readonly int[] AjazzWiredProducts = [0x5C2E, 0x5D2E, 0x5E2E];
    public const int AjazzReportLength = 32;
    public const byte AjazzCmdInfo = 0x10, AjazzStatus = 0xC0;

    public static bool IsAjazzReceiver(int product) => product == AjazzReceiverProduct;
    public static bool IsAjazzWired(int product) => Array.IndexOf(AjazzWiredProducts, product) >= 0;
    public static bool IsAjazz(int vendor, int product)
        => vendor is AjazzWirelessVendor or AjazzWiredVendor && IsAjazzReceiver(product)
        || vendor == AjazzWiredVendor && IsAjazzWired(product);

    public static bool AjazzCollection(int iface, int usagePage, int usage, int inputLength, int outputLength)
    {
        if (outputLength < 32 || inputLength < 32) return false;
        if (iface == 2) return true;
        return usagePage == 0x01 && usage == 0x00 && outputLength >= 33 && inputLength >= 33;
    }

    public static byte[] AjazzInfoRequest()
    {
        var frame = new byte[AjazzReportLength + 1];
        frame[1] = AjazzCmdInfo;
        int sum = 0;
        for (int i = 5; i < frame.Length - 1; i++) sum += frame[i];
        frame[^1] = (byte)(sum & 0xFF);
        return frame;
    }

    public readonly record struct AjazzInfo(int Percent, bool Charging, bool Connected, string DeviceId);

    public static AjazzInfo? AjazzParseInfo(byte[] reply)
    {
        int o = reply.Length > 15 && reply[0] == 0 && reply[1] == AjazzCmdInfo ? 1 : 0;
        if (reply.Length < o + 15 || reply[o] != AjazzCmdInfo) return null;
        int bat = reply[o + 13];
        if (bat > 100) return null;
        bool connected = reply[o + 14] != 0;
        if (!connected && bat == 0) return null;
        return new(bat, reply[o + 12] != 0, connected, AjazzDeviceId(reply, o + 4));
    }

    public static (bool Online, int? Percent, bool Charging)? AjazzParseStatus(byte[] reply)
    {
        int o = reply.Length > 2 && reply[0] == 0 && reply[1] == AjazzStatus ? 1 : 0;
        if (reply.Length < o + 3 || reply[o] != AjazzStatus) return null;
        int bat = reply[o + 2];
        return (reply[o + 1] == 1, bat <= 100 ? bat : null, reply.Length > o + 3 && reply[o + 3] != 0);
    }
    public static string? AjazzModel(string deviceId) => deviceId == "M910" ? "Inphic IN9" : null;

    public static BatteryRead? AjazzBattery(AjazzInfo info, bool cable = false)
        => new(info.Percent, info.Charging, Asleep: !cable && !info.Connected);

    public static bool AjazzShadowed(DeviceBattery device, IEnumerable<DeviceBattery> devices)
        => device.Asleep && (device.Hardware == Devices.Hardware(AjazzWirelessVendor, AjazzReceiverProduct) || device.Hardware == Devices.Hardware(AjazzWiredVendor, AjazzReceiverProduct))
        && devices.Any(other => other.Hardware is { } hardware && IsAjazzCable(hardware) && !other.Asleep && other.Percent is not null && other.Name == device.Name);
    private static bool IsAjazzCable(string hardware) => AjazzWiredProducts.Any(product => hardware == Devices.Hardware(AjazzWiredVendor, product));

    private static string AjazzDeviceId(byte[] reply, int at)
    {
        if (reply.Length < at + 4) return "";
        Span<char> chars = stackalloc char[4];
        int n = 0;
        for (int i = 0; i < 4; i++)
        {
            byte b = reply[at + i];
            if (b is < 0x20 or > 0x7E) break;
            chars[n++] = (char)b;
        }
        return n == 0 ? "" : new string(chars[..n]);
    }

    public enum Protocol
    {
        BitMouse, Compx, Vgn, Endgame, Vaxee, Inphic, Mchose, Ajazz, CompxFramed, F83, Nordic, MchoseRealtek, Gmouse, Lingbao, Nzxt, Cherry, Hecate,
        Asus, SteelSeries, RapooGen1, Aula, MchoseKeyboard, CompxSplit, AtkSerial, RapooQuery, EposSerial
    }

    private static readonly (int Vendor, int Product, int UsagePage)[] CompxVerified = [(AtkVendor, 0x1119, 0xFF04), (AtkVendor, 0x111A, 0xFF04)];

    public static Protocol? Find(int vendor, int product, int usagePage, string productName, int featureLength, int iface = -1, int usage = -1,
        int inputLength = 0, int outputLength = 0, int collection = -1, IReadOnlySet<byte>? outputIds = null)
    {
        if (IsAjazz(vendor, product)) return AjazzCollection(iface, usagePage, usage, inputLength, outputLength) ? Protocol.Ajazz : null;
        if (vendor == AulaVendor && product == AulaF87Pro)
            return usagePage == 0xFF02 && usage == 0x0002 && inputLength == 20 && outputLength == 20 && featureLength == 0 && (outputIds is null || outputIds.Contains(0x13)) ? Protocol.Aula : null;
        if (IsCompxFramed(vendor, product)) return CompxFramedCollection(usagePage, usage, inputLength, outputLength) ? Protocol.CompxFramed : null;
        if (IsCompxOfficial(vendor, product) && CompxFramedCollection(usagePage, usage, inputLength, outputLength)) return Protocol.CompxFramed;
        if (F83Find(vendor, product) is { } f83)
            return F83Collection(f83, iface, usagePage, featureLength, productName) ? Protocol.F83
                : CompxBesideF83.Contains((vendor, product)) && CompxFramedCollection(usagePage, usage, inputLength, outputLength) ? Protocol.CompxFramed : null;
        if (Gmouse.Contains((vendor, product)) || GmouseNamed(vendor, product, productName) || (vendor, product) == N87Cable)
            return usagePage == 0xFF01 && usage == 0x0010
                && (outputLength >= 65 && (outputIds is null || outputIds.Contains(0x00)) && (vendor, product) != N87Cable
                    || N87Ids.Contains((vendor, product)) && outputLength >= 64 && outputIds?.Contains(0xF0) == true)
                ? Protocol.Gmouse : null;
        if (CompxSplitFind(vendor, product) is not null) return CompxSplitCommand(usagePage, usage, featureLength) ? Protocol.CompxSplit : null;
        if (vendor == NordicVendor && IsNordic(product)) return usagePage == 0xFFA0 && featureLength >= 32 ? Protocol.Nordic : null;
        if (vendor == MchoseRealtek) return usagePage == 0xFF01 && featureLength >= 21 ? Protocol.MchoseRealtek : null;
        if (vendor == MchoseVendor) return MchoseReads(product, productName, usagePage, usage, featureLength, outputLength).Count > 0 ? Protocol.Mchose : null;
        if (vendor == MchoseKeyboardVendor && product is MchoseA5Cable or MchoseRealtekV2Receiver) return usagePage == 0xFF01 && featureLength >= 21 ? Protocol.MchoseRealtek : null;
        if (vendor == MchoseKeyboardVendor && product is MchoseKeyboardReceiver or MchoseG98V2Receiver)
            return usagePage == 0xFF02 && inputLength >= 20 && outputLength >= 20 && (outputIds is null || outputIds.Contains(0x13)) ? Protocol.MchoseKeyboard : null;
        if (vendor == 0x3151 && product == 0x402D) return iface == 2 && usagePage == 0xFFFF && usage == 0x0002 && featureLength == 65 ? Protocol.Lingbao : null;
        if (vendor == 0x1E71 && product is 0x2101 or 0x2129) return usagePage == 0xFFCA && usage == 0x0001 && outputLength >= 64 ? Protocol.Nzxt : null;
        if (vendor == 0x046A && product is 0x01E4 or 0x01E2) return usagePage == 0xFF1C && usage == 0x0092 && outputLength >= 64 ? Protocol.Cherry : null;
        if (vendor == 0x35BB && product == 0xD00B) return usagePage == 0xFF1C && usage == 0x0092 && outputLength >= 64 ? Protocol.Hecate : null;
        if (Asus.Find(vendor, product) is { } asus) return Asus.Collection(asus, iface, collection, usagePage, outputLength) ? Protocol.Asus : null;
        if (SteelSeriesMice.Find(vendor, product) is { } mouse) return SteelSeriesMice.Collection(mouse, iface, usagePage, outputLength) ? Protocol.SteelSeries : null;
        if (vendor == RapooVendor && RapooGen1Products.Contains(product)) return usagePage >= 0xFF00 && outputLength >= 33 ? Protocol.RapooGen1 : null;
        if (vendor == RapooVendor && RapooQueryCollection(product, usagePage, usage, outputLength, outputIds)) return Protocol.RapooQuery;
        if (vendor == AtkVendor && product == AtkNano)
            return usagePage == 0xFF05 && usage == 0x0001 && outputLength == 64 && (outputIds is null || outputIds.Contains(0x08)) ? Protocol.BitMouse : null;
        if (vendor == AtkVendor && usagePage == 0xFF05) return Protocol.BitMouse;
        if (vendor == AtkVendor && AtkHeadsets.SerialProducts.Any(p => p.Product == product))
            return usagePage == 0x000C && usage == 0x0001 ? Protocol.AtkSerial : null;
        if (vendor == Epos.Vendor && Epos.SerialProducts.Any(p => p.Product == product))
            return usagePage == 0x000C && usage == 0x0001 ? Protocol.EposSerial : null;
        if (CompxVerified.Contains((vendor, product, usagePage))) return Protocol.Compx;
        if (vendor == VgnVendor && usagePage == 0xFF1C && product == 0x5088) return AjazzDevices.IsAk966(productName) ? null : Protocol.Vgn;
        if (vendor == AtkVendor && AtkKeyboard(product) is not null) return usagePage == 0xFF1C && usage == 0x0092 && outputLength >= 64 ? Protocol.Vgn : null;
        if (vendor == EndgameVendor && usagePage == 0xFF01) return Protocol.Endgame;
        if (vendor == VaxeeVendor && usagePage == 0xFF05) return Protocol.Vaxee;
        if (vendor == 0x3710 && PulsarVaxeeProducts.Contains(product)) return usagePage == 0xFF05 && featureLength >= 6 ? Protocol.Vaxee : null;
        if (vendor == InphicVendor && product is 0x5B2E or 0x5B2F && featureLength >= 33) return Protocol.Inphic;
        if (vendor == InphicWireless && usagePage >= 0xFF00 && featureLength >= 33) return Protocol.Inphic;
        return null;
    }
}

public static class Asus
{
    public const int Vendor = 0x0B05;
    public enum Family { Mouse, Keyboard, Headset }
    public sealed record Model(int Product, string Name, Family Family, int Interface, byte ReportId = 0, bool Steps = false, int LevelAt = 5, int Collection = -1,
        bool Buds = false);
    public static readonly IReadOnlyList<Model> Catalog =
    [
        new(0x18E5, "ROG Chakram", Family.Mouse, 0, Steps: true), new(0x18E3, "ROG Chakram", Family.Mouse, 0, Steps: true),
        new(0x1960, "ROG Keris Wireless", Family.Mouse, 0, Steps: true), new(0x195E, "ROG Keris Wireless", Family.Mouse, 0, Steps: true),
        new(0x1A59, "ROG Keris Wireless EVA Edition", Family.Mouse, 0, Steps: true), new(0x1A57, "ROG Keris Wireless EVA Edition", Family.Mouse, 0, Steps: true),
        new(0x1908, "ROG Pugio II", Family.Mouse, 0, Steps: true), new(0x1906, "ROG Pugio II", Family.Mouse, 0, Steps: true),
        new(0x1949, "ROG Strix Impact II Wireless", Family.Mouse, 0, Steps: true), new(0x1947, "ROG Strix Impact II Wireless", Family.Mouse, 0, Steps: true),
        new(0x18A0, "ROG Gladius II Wireless", Family.Mouse, 2, Steps: true), new(0x18B4, "ROG Strix Carry", Family.Mouse, 1, Steps: true, LevelAt: 7),
        new(0x1A72, "ROG Gladius III Aimpoint", Family.Mouse, 0), new(0x1A70, "ROG Gladius III Aimpoint", Family.Mouse, 0),
        new(0x1B0C, "ROG Gladius III Aimpoint EVA-02", Family.Mouse, 0), new(0x1B0A, "ROG Gladius III Aimpoint EVA-02", Family.Mouse, 0),
        new(0x197F, "ROG Gladius III Wireless", Family.Mouse, 0), new(0x197D, "ROG Gladius III Wireless", Family.Mouse, 0),
        new(0x1A1A, "ROG Chakram X", Family.Mouse, 0), new(0x1A18, "ROG Chakram X", Family.Mouse, 0),
        new(0x1A94, "ROG Harpe Ace Aim Lab Edition", Family.Mouse, 0), new(0x1A92, "ROG Harpe Ace Aim Lab Edition", Family.Mouse, 0),
        new(0x1B67, "ROG Harpe Ace Extreme", Family.Mouse, 0), new(0x1B63, "ROG Harpe Ace Mini", Family.Mouse, 0),
        new(0x1A68, "ROG Keris Wireless Aimpoint", Family.Mouse, 0), new(0x1A66, "ROG Keris Wireless Aimpoint", Family.Mouse, 0),
        new(0x1979, "ROG Spatha X", Family.Mouse, 0), new(0x1977, "ROG Spatha X", Family.Mouse, 0),
        new(0x19F4, "TUF Gaming M4 Wireless", Family.Mouse, 0), new(0x1A8D, "TX Gaming Mouse", Family.Mouse, 0),
        new(0x1AF5, "TX Gaming Mini", Family.Mouse, 0), new(0x1AF3, "TX Gaming Mini", Family.Mouse, 0),
        new(0x1C57, "TUF Gaming Mini Miku", Family.Mouse, 0), new(0x1C56, "TUF Gaming Mini Miku", Family.Mouse, 0),
        // HaloBattery's asus.py (MIT): the TX Gaming Mouse Mini Miku on the mice's frame; not measured by us.
        new(0x1C5A, "TX Gaming Mouse Mini Miku", Family.Mouse, 0),
        new(0x1C69, "ROG Harpe II Ace", Family.Mouse, 0), new(0x1AD0, "ROG Harpe II Ace", Family.Mouse, 2, ReportId: 0x03, Collection: 3),
        new(0x1B16, "ROG Keris II Ace", Family.Mouse, 0), new(0x1C0C, "ROG Keris II Origin", Family.Mouse, 0), new(0x1D4C, "ROG Keris II Origin KJP", Family.Mouse, 0),
        new(0x1A24, "ASUS MD200", Family.Mouse, 2), new(0x1CD3, "ASUS MD301", Family.Mouse, 3), new(0x1CD5, "ASUS MD301", Family.Mouse, 3),
        new(0x1A83, "ROG Azoth", Family.Keyboard, 1, LevelAt: 6), new(0x1A85, "ROG Azoth", Family.Keyboard, 1, LevelAt: 6),
        new(0x1B3F, "ROG Azoth Extreme", Family.Keyboard, 1, LevelAt: 6), new(0x1CEF, "ROG Azoth Extreme SE", Family.Keyboard, 1, LevelAt: 6),
        new(0x1C24, "ROG Azoth X", Family.Keyboard, 1, LevelAt: 6), new(0x1C25, "ROG Azoth X", Family.Keyboard, 1, LevelAt: 6),
        new(0x193C, "ROG Falchion", Family.Keyboard, 1, LevelAt: 11), new(0x193E, "ROG Falchion", Family.Keyboard, 1, LevelAt: 11),
        new(0x1AAE, "ROG Strix Scope II 96 Wireless", Family.Keyboard, 1, LevelAt: 6), new(0x1B78, "ROG Strix Scope II 96 RX Wireless", Family.Keyboard, 1, LevelAt: 6),
        new(0x1AFA, "ROG Delta II", Family.Headset, -1, ReportId: 0xCC, LevelAt: 6), new(0x1D41, "ROG Delta II", Family.Headset, -1, ReportId: 0xCC, LevelAt: 6),
        new(0x1B84, "ROG Pelta", Family.Headset, -1, ReportId: 0xCC, LevelAt: 6),
        new(0x1A07, "ROG Strix Scope RX TKL Wireless", Family.Keyboard, -1, LevelAt: 6), new(0x1B04, "ROG Falchion RX", Family.Keyboard, -1, LevelAt: 11),
        new(0x196B, "ROG Claymore II", Family.Keyboard, -1, LevelAt: 6),
        new(0x1AD3, "ROG Cetra SpeedNova", Family.Headset, -1, ReportId: 0xCC, LevelAt: 6, Buds: true),
    ];
    public static readonly (int Receiver, int Cable)[] Pairs =
    [
        (0x18E5, 0x18E3), (0x1960, 0x195E), (0x1A59, 0x1A57), (0x1908, 0x1906), (0x1949, 0x1947), (0x1A72, 0x1A70), (0x1B0C, 0x1B0A), (0x197F, 0x197D),
        (0x1A1A, 0x1A18), (0x1A94, 0x1A92), (0x1A68, 0x1A66), (0x1979, 0x1977), (0x1AF5, 0x1AF3), (0x1C57, 0x1C56), (0x1AD0, 0x1C69), (0x1CD3, 0x1CD5),
    ];
    public static Model? Find(int vendor, int product) => vendor == Vendor ? Catalog.FirstOrDefault(model => model.Product == product) : null;
    // asus.py asks G-Helper's mice (AGPL; facts only); the models on another interface, which it does not read, as before.
    public static bool Collection(Model model, int iface, int collection, int usagePage, int outputLength)
        => outputLength >= 64 && (model.Interface < 0 || iface == model.Interface) && (model.Collection < 0 || collection == model.Collection)
        && (model.Family != Family.Mouse || model.Interface != 0 || usagePage >= 0xFF00)
        && (model.Family != Family.Headset || (model.Buds ? UsagePages.Is(usagePage, 0xFF00) : usagePage == 0xFF00))
        && (model.Family != Family.Keyboard || model.Interface >= 0 || UsagePages.Vendor(usagePage));

    public static byte[] Request(Model model) => Frame(model, model.Family == Family.Keyboard ? (byte)0x01 : (byte)0x07);
    public static byte[]? ChargingRequest(Model model) => model.Family == Family.Headset ? Frame(model, 0x08) : null;
    private static byte[] Frame(Model model, byte command) { var frame = new byte[65]; frame[0] = model.ReportId; frame[1] = 0x12; frame[2] = command; return frame; }

    public static readonly object Refused = new();
    public static object? Reply(Model model, byte[] r)
    {
        byte command = model.Family == Family.Keyboard ? (byte)0x01 : (byte)0x07;
        if (r.Length < 12 || r[0] != model.ReportId) return null;
        if (r[1] == 0xFF && r[2] == 0xAA || r[1] == 0 && r[2] == 0 && r[3] == 0) return Refused;
        if (r[1] != 0x12 || r[2] != command) return null;
        int raw = r[model.LevelAt];
        if (model.Buds)
        {
            if (raw > 100) return Refused;
            return new BatteryRead(r[7] <= 100 ? Math.Min(raw, r[7]) : raw);
        }
        return model.Family switch
        {
            Family.Mouse when raw == 0 && r[10] == 0 => new BatteryRead(null, Asleep: true),
            Family.Mouse when model.Steps => raw <= 4 ? new BatteryRead(raw * 25, r[10] != 0, Accuracy: BatteryAccuracy.Steps) : Refused,
            Family.Mouse => raw <= 100 ? new BatteryRead(raw, r[10] != 0) : Refused,
            Family.Keyboard => raw <= 100 ? new BatteryRead(raw, r[9] == 1) : Refused,
            _ => raw <= 100 ? new BatteryRead(raw) : Refused
        };
    }
    public static bool? Charging(Model model, byte[] r) => model.Family == Family.Headset && r.Length >= 6 && r[0] == model.ReportId && r[1] == 0x12 && r[2] == 0x08
        ? model.Buds ? (r[5] & 0x03) != 0 : r[5] == 1 : null;
    public static IReadOnlyList<PartBattery> Parts(Model model, byte[] r)
    {
        if (!model.Buds || r.Length < 9 || r[0] != model.ReportId || r[1] != 0x12 || r[2] != 0x07) return [];
        int? Level(byte value) => value <= 100 ? value : null;
        return [new(BatteryPart.Left, Level(r[6]), false), new(BatteryPart.Right, Level(r[7]), false), new(BatteryPart.Case, Level(r[8]), false)];
    }

    public static DeviceKind Kind(Model model) => model.Buds ? DeviceKind.Earbuds
        : model.Family switch { Family.Keyboard => DeviceKind.Keyboard, Family.Headset => DeviceKind.Headphones, _ => DeviceKind.Mouse };

    public const int OmniReceiver = 0x1ACE, OmniInterface = 2, OmniTableCollection = 1;
    private static readonly IReadOnlyList<Model> OmniModels =
    [
        new(0x1B65, "ROG Harpe Ace Mini", Family.Mouse, OmniInterface), new(0x1C0E, "ROG Keris II Origin", Family.Mouse, OmniInterface),
        new(0x1D4E, "ROG Keris II Origin KJP", Family.Mouse, OmniInterface), new(0x1A94, "ROG Harpe Ace Aim Lab Edition", Family.Mouse, OmniInterface),
        new(0x1AD7, "ROG Strix Impact III Wireless", Family.Mouse, OmniInterface), new(0x1A72, "ROG Gladius III Aimpoint", Family.Mouse, OmniInterface),
        new(0x1A68, "ROG Keris Wireless Aimpoint", Family.Mouse, OmniInterface), new(0x1A6A, "ROG Keris Wireless Aimpoint", Family.Mouse, OmniInterface),
        new(0x1B1A, "ROG Keris II Ace", Family.Mouse, OmniInterface), new(0x1B18, "ROG Keris II Ace", Family.Mouse, OmniInterface),
        new(0x1B68, "ROG Harpe Ace Extreme", Family.Mouse, OmniInterface), new(0x1B69, "ROG Harpe Ace Extreme", Family.Mouse, OmniInterface),
        new(0x1A85, "ROG Azoth", Family.Keyboard, OmniInterface, LevelAt: 6), new(0x1B42, "ROG Azoth Extreme", Family.Keyboard, OmniInterface, LevelAt: 6),
        new(0x1CF1, "ROG Azoth Extreme SE", Family.Keyboard, OmniInterface, LevelAt: 6), new(0x1AB0, "ROG Strix Scope II 96 Wireless", Family.Keyboard, OmniInterface, LevelAt: 6),
        new(0x1B7A, "ROG Strix Scope II 96 RX Wireless", Family.Keyboard, OmniInterface, LevelAt: 6),
        new(0x1B06, "ROG Falchion RX Low Profile", Family.Keyboard, OmniInterface, LevelAt: 11),
    ];
    public static byte[] OmniTableRequest() { var frame = new byte[64]; frame[0] = 0x01; frame[1] = 0xA0; return frame; }
    public static IReadOnlyList<Model>? OmniTable(byte[] r)
    {
        if (r.Length < 5 || r[0] != 0x01 || r[1] != 0xA0 || r[2] != 0x00) return null;
        var paired = new List<Model>();
        for (int i = 0, at = 5; i < r[3] && at + 3 < r.Length; i++, at += 4)
        {
            int product = r[at] | r[at + 1] << 8;
            if (product == 0) break;
            if (OmniModels.FirstOrDefault(model => model.Product == product) is { } known && r[at + 2] is > 0 and < 16)
                paired.Add(known with { ReportId = r[at + 2], Collection = r[at + 2] });
        }
        return paired;
    }
}

public static class SteelSeriesMice
{
    public enum Exchange { AeroxReceiver, AeroxCable, Rival }
    public sealed record Model(int Product, string Name, int Interface, Exchange Exchange);
    public static readonly IReadOnlyList<Model> Catalog =
    [
        new(0x1838, "SteelSeries Aerox 3 Wireless", 3, Exchange.AeroxReceiver), new(0x183A, "SteelSeries Aerox 3 Wireless", 3, Exchange.AeroxCable),
        new(0x1878, "SteelSeries Aerox 3 Wireless", 3, Exchange.AeroxReceiver), new(0x187A, "SteelSeries Aerox 3 Wireless", 3, Exchange.AeroxCable),
        new(0x1852, "SteelSeries Aerox 5 Wireless", 3, Exchange.AeroxReceiver), new(0x1854, "SteelSeries Aerox 5 Wireless", 3, Exchange.AeroxCable),
        new(0x185C, "SteelSeries Aerox 5 Wireless", 3, Exchange.AeroxReceiver), new(0x185E, "SteelSeries Aerox 5 Wireless", 3, Exchange.AeroxCable),
        new(0x1860, "SteelSeries Aerox 5 Wireless", 3, Exchange.AeroxReceiver), new(0x1862, "SteelSeries Aerox 5 Wireless", 3, Exchange.AeroxCable),
        new(0x1858, "SteelSeries Aerox 9 Wireless", 3, Exchange.AeroxReceiver), new(0x185A, "SteelSeries Aerox 9 Wireless", 3, Exchange.AeroxCable),
        new(0x1874, "SteelSeries Aerox 9 Wireless", 3, Exchange.AeroxReceiver), new(0x1876, "SteelSeries Aerox 9 Wireless", 3, Exchange.AeroxCable),
        new(0x1840, "SteelSeries Prime Wireless", 3, Exchange.AeroxReceiver), new(0x1842, "SteelSeries Prime Wireless", 3, Exchange.AeroxCable),
        new(0x1848, "SteelSeries Prime Mini Wireless", 3, Exchange.AeroxReceiver), new(0x184A, "SteelSeries Prime Mini Wireless", 3, Exchange.AeroxCable),
        new(0x1830, "SteelSeries Rival 3 Wireless", 3, Exchange.Rival), new(0x1872, "SteelSeries Rival 3 Wireless Gen 2", 3, Exchange.Rival),
        new(0x1726, "SteelSeries Rival 650 Wireless", 0, Exchange.Rival), new(0x172B, "SteelSeries Rival 650 Wireless", 0, Exchange.Rival),
    ];
    public static readonly (int Receiver, int Cable)[] Pairs =
        [(0x1838, 0x183A), (0x1878, 0x187A), (0x1852, 0x1854), (0x185C, 0x185E), (0x1860, 0x1862), (0x1858, 0x185A), (0x1874, 0x1876), (0x1840, 0x1842), (0x1848, 0x184A)];
    public static Model? Find(int vendor, int product) => vendor == Headsets.SteelSeries ? Catalog.FirstOrDefault(model => model.Product == product) : null;
    public static bool Collection(Model model, int iface, int usagePage, int outputLength) => iface == model.Interface && usagePage >= 0xFF00 && outputLength > 0;

    public static byte[] Request(Model model) => model.Exchange switch
    {
        Exchange.AeroxReceiver => [0x00, 0xD2], Exchange.AeroxCable => [0x00, 0x92], _ => [0x00, 0xAA, 0x01]
    };
    public static BatteryRead? Battery(Model model, byte[] r)
    {
        int m = r.Length > 1 && r[0] == 0x00 ? 1 : 0;
        if (model.Exchange == Exchange.Rival)
        {
            if (r.Length >= m + 4 && r[m] == 0xAA) return r[m + 1] <= 100 ? new(r[m + 1], r[m + 3] != 0) : null;
            return r.Length >= m + 3 && r[m] <= 100 && r[m + 2] is 0 or 1 ? new(r[m], r[m + 2] == 1) : null;
        }
        byte echo = model.Exchange == Exchange.AeroxReceiver ? (byte)0xD2 : (byte)0x92;
        if (r.Length < m + 2 || r[m] != echo) return null;
        int value = r[m + 1] & 0x7F;
        if (value == 0) return new(null, Asleep: true);
        bool charging = (r[m + 1] & 0x80) != 0;
        return value > 21 ? new(Math.Min(value, 100), charging) : new((value - 1) * 5, charging, Accuracy: BatteryAccuracy.Steps);
    }
}

//   fa6x_passive.py and upstream-protocols.md, AGPL; facts only). The device id names the mouse as
//   7, 2 or 3 charging, 1 not, 0 unknown, as Rapoo's A HUB shows them (myfinder-device-battery's rapoo.py, AGPL; facts only).
public static class Pushes
{
    public enum Kind { Beken, Delux, InphicZhen, Rapoo, AulaG9, SteamPuck, Jbl, Pulse3D, CloudFlight2, RapooKeyboard, RapooTelink, RapooGcome }
    public static readonly int[] RapooProducts = [0x1412, 0x4612, 0x1B13, 0x4B13, 0x1460, 0x4660, 0x1406, 0x4606, 0x1410, 0x1411, 0x1417,
        0x14A1, 0x14A5, 0x1413, 0x4613, 0x14A9, 0x1453];
    public static readonly int[] RapooKeyboards = [0x1924, 0x4824, 0x1905, 0x4805, 0x1906, 0x4806, 0x1907, 0x4807];
    public static readonly int[] RapooTelinkKeyboards = [0x1914, 0x4814, 0x7204, 0x6204];
    public const int RapooVt68 = 0x4832;
    public static bool RapooListenedKeyboard(int product) => RapooKeyboards.Contains(product) || RapooTelinkKeyboards.Contains(product) || product == RapooVt68;
    private static readonly Dictionary<int, string> RapooKeyboardNames = new()
    {
        [0x1905] = "Rapoo V700DIY-98", [0x4805] = "Rapoo V700DIY-98", [0x1906] = "Rapoo V700DIY-87", [0x4806] = "Rapoo V700DIY-87",
        [0x1907] = "Rapoo V700DIY-75", [0x4807] = "Rapoo V700DIY-75",
        [0x1924] = "Rapoo V700DIY-98 Long Battery Edition", [0x4824] = "Rapoo V700DIY-98 Long Battery Edition",
        [0x7204] = "Rapoo V700DIY-75 Long Battery Edition", [0x6204] = "Rapoo V700DIY-75 Long Battery Edition",
        [0x1914] = "Rapoo A83 Air", [0x4814] = "Rapoo A83 Air", [RapooVt68] = "Rapoo VT68",
    };
    // the device table of Rapoo's web driver (hub.rapoo.cn) as pedro3z0's rapoo-software-linux extracted it (MIT; MyFinder's
    public static readonly IReadOnlyDictionary<int, string> RapooMice = new (int Receiver, int Cable, string Model)[]
    {
        (0x1410, 0x4610, "VT0"), (0x1411, 0x4611, "VT3S"), (0x1412, 0x4612, "VT3"), (0x1413, 0x4613, "VT7"),
        (0x1414, 0x4614, "VT9"), (0x1415, 0x4615, "VT1"), (0x1416, 0x4616, "VT7 MAX"), (0x1417, 0x4617, "VT3 MAX"),
        (0x1418, 0x4618, "VT9 MAX"), (0x1420, 0x4620, "VT0 MAX"), (0x1421, 0x4621, "VT3S MAX"), (0x1422, 0x4622, "VT2"),
        (0x1423, 0x4623, "VT2 MAX"), (0x1444, 0x4644, "VT1 MAX"), (0x144A, 0x464A, "VT0 MAX MASTER"),
        (0x144B, 0x464B, "VT3S MAX MASTER"), (0x1451, 0x4651, "VT6"), (0x1452, 0x4652, "VT6 MAX"), (0x1453, 0x4653, "VT9S V2"),
        (0x1459, 0x4659, "VT7S V2"), (0x145B, 0x465B, "VT4 V2"), (0x145D, 0x465D, "VT2S V2"), (0x1460, 0x4660, "VT7 V2"),
        (0x1462, 0x4662, "VT3 V2"), (0x1464, 0x4664, "VT3S V2"), (0x1466, 0x4666, "VT9 V2"), (0x1468, 0x4668, "VT2 V2"),
        (0x146A, 0x466A, "VT1S V2"), (0x146C, 0x466C, "VT8 V2"), (0x146D, 0x466D, "VT3 MAX MASTER V2"),
        (0x146E, 0x466E, "VT3S MAX MASTER V2"), (0x1470, 0x4670, "VT7 MAX MASTER V2"), (0x1471, 0x4671, "VT7S MAX MASTER V2"),
        (0x1472, 0x4672, "VT2 ULTRA V2"), (0x1473, 0x4673, "VT9 MAX MASTER V2"), (0x1474, 0x4674, "VT9S MAX MASTER V2"),
        (0x1475, 0x4675, "VT2 MAX MASTER V2"), (0x1476, 0x4676, "VT2S MAX MASTER V2"), (0x1477, 0x4677, "VT4 MAX MASTER V2"),
        (0x1478, 0x4678, "VT8 MAX MASTER V2"), (0x14A1, 0x46A1, "VT0 Air MAX"), (0x14A2, 0x46A2, "VT3S Air MAX"),
        (0x14A4, 0x46A4, "VT2K MAX"), (0x14A5, 0x46A5, "VT3 PRO V2"), (0x14A6, 0x46A6, "VT3S PRO V2"),
        (0x14A7, 0x46A7, "VT7 PRO V2"), (0x14A8, 0x46A8, "VT7S PRO V2"), (0x14A9, 0x46A9, "VT9 PRO V2"),
        (0x14AA, 0x46AA, "VT9S PRO V2"), (0x1A00, 0x4A00, "VT7 SE"), (0x1A11, 0x4A11, "VT1 SE"), (0x1B01, 0x4B01, "VT9S MAX V2"),
        (0x1B02, 0x4B02, "VT7S MAX V2"), (0x1B03, 0x4B03, "VT4 MAX V2"), (0x1B04, 0x4B04, "VT2S MAX V2"),
        (0x1B05, 0x4B05, "VT7 MAX V2"), (0x1B06, 0x4B06, "VT3 MAX V2"), (0x1B07, 0x4B07, "VT3S MAX V2"),
        (0x1B08, 0x4B08, "VT9 MAX V2"), (0x1B09, 0x4B09, "VT2 MAX V2"), (0x1B0A, 0x4B0A, "VT1S MAX V2"),
        (0x1B0B, 0x4B0B, "VT8 MAX V2"), (0x1B0C, 0x4B0C, "VT3 Air MAX V2"), (0x1B0D, 0x4B0D, "VT3S Air MAX V2"),
        (0x1B0E, 0x4B0E, "VT7 Air MAX V2"), (0x1B0F, 0x4B0F, "VT7S Air MAX V2"), (0x1B10, 0x4B10, "VT9 Air MAX V2"),
        (0x1B11, 0x4B11, "VT9S Air MAX V2"), (0x1B12, 0x4B12, "VT2 Air MAX V2"), (0x1B13, 0x4B13, "VT2S Air MAX V2"),
        (0x1B14, 0x4B14, "VT4 Air MAX V2"), (0x1B15, 0x4B15, "VT8 Air MAX V2"), (0x1B20, 0x4B20, "VT2 RT V2"),
        (0x1B21, 0x4B21, "VT2 RT MASTER V2")
    }.SelectMany(mouse => new[] { (Id: mouse.Receiver, mouse.Model), (Id: mouse.Cable, mouse.Model) }).ToDictionary(each => each.Id, each => "Rapoo " + each.Model);
    public static bool RapooStatus(int product, int usagePage, int usage, int inputLength)
        => !Dongles.RapooGen1Products.Contains(product)
        && (RapooProducts.Contains(product) && usagePage == 0xFF00 && usage == 0x0002 && inputLength >= 19
            || RapooMice.ContainsKey(product) && (UsagePages.Is(usagePage, 0xFF00) || usage == 0xFF00) && inputLength >= 9
            || (UsagePages.Is(usagePage, 0xFF00) || usage == 0xFF00) && inputLength == 19);
    public static Kind? Find(int vendor, int product, int usagePage, int usage, int iface, int inputLength) => (vendor, product) switch
    {
        (0x1D57, 0xFA60 or 0xFA62) when iface == 2 && usagePage == 0x000A => Kind.Beken,
        (0x1D57, 0xFA65) when usagePage == 0x000A => Kind.Delux,
        (0x1D57, 0xFA65) when usagePage == 0xFF00 && usage == 0x0001 => Kind.InphicZhen,
        (0x24AE, _) when RapooKeyboards.Contains(product) && (UsagePages.Vendor(usagePage) || usage == 0xFF00) && inputLength >= 9 => Kind.RapooKeyboard,
        (0x24AE, _) when RapooTelinkKeyboards.Contains(product) && (UsagePages.Vendor(usagePage) || usage == 0xFF00) && inputLength >= 17 => Kind.RapooTelink,
        (0x24AE, RapooVt68) when usagePage == 0x0001 && usage == 0x0000 && inputLength >= 65 => Kind.RapooGcome,
        (0x24AE, _) when RapooStatus(product, usagePage, usage, inputLength) => Kind.Rapoo,
        (0x38A6, 0x0030) when usagePage == 0xFFAB => Kind.AulaG9,
        (0x28DE, 0x1304 or 0x1305) when iface is >= 2 and <= 5 && usagePage >= 0xFF00 => Kind.SteamPuck,
        (0x0ECB, 0x2088) when usagePage == 0xFF13 && usage == 0x0001 => Kind.Jbl,
        (PlayStation.Vendor, 0x0D5E) when usagePage == 0xFF01 && usage == 0x0020 => Kind.Pulse3D,
        (Headsets.HyperXHp, 0x0AC1) when usagePage == 0xFF90 => Kind.CloudFlight2,
        _ => null
    };

    private static readonly Dictionary<int, string> BekenNames = new()
    {
        [0x01] = "ATTACK SHARK X3 Pro", [0x02] = "ATTACK SHARK X8 SE", [0x04] = "ATTACK SHARK G3", [0x06] = "ATTACK SHARK X8 Plus",
        [0x07] = "ATTACK SHARK X11 SE", [0x08] = "ATTACK SHARK X8 Pro", [0x0E] = "ATTACK SHARK G3 Pro", [0x10] = "ATTACK SHARK X3 / R1",
        [0x24] = "ATTACK SHARK V6", [0x4D] = "ATTACK SHARK X3", [0x4E] = "ATTACK SHARK X3 Max", [0x55] = "ATTACK SHARK X11",
        [0x85] = "ATTACK SHARK X6", [0xB1] = "ATTACK SHARK X1", [0xBE] = "ATTACK SHARK X11 Pro", [0xE5] = "ATTACK SHARK V3 Pro",
        [0xEA] = "ATTACK SHARK V3",
        [0x30] = "DELUX M900 Pro", [0x41] = "Inphic IN6", [0x42] = "Inphic IN9", [0x90] = "Inphic IN9 Ultra", [0x92] = "Inphic IN6 SE",
        [0x93] = "Inphic IN10", [0x99] = "Inphic INX",
        // fa6x_passive.py (AGPL; facts only). Inphic's model bytes are its web driver's (the native program's IN10 is 93).
        [0x76] = "Inphic ZHEN", [0x79] = "Inphic ZHEN", [0x78] = "Inphic IN10", [0x77] = "Inphic IN9 PRO V2", [0xE8] = "ATTACK SHARK X11 SE",
        [0x8E] = "AULA SC650",
    };
    private static readonly Dictionary<int, string> InphicFa65Names = new()
    {
        [0x71] = "Inphic IN10 Pro", [0x90] = "Inphic IN9 Ultra", [0x76] = "Inphic ZHEN", [0x79] = "Inphic ZHEN", [0x78] = "Inphic IN10",
        [0x77] = "Inphic IN9 PRO V2",
    };
    private static readonly HashSet<int> BekenTenths = [0x10, 0x85];

    public static BatteryRead? Apply(Kind kind, BatteryRead? last, byte[] r)
    {
        switch (kind)
        {
            case Kind.Beken when r.Length >= 5 && r[0] == 0x03 && r[2] is 0x40 or 0x41:
                bool tenths = BekenTenths.Contains(r[1]) && r[4] is > 0 and <= 10;
                int level = tenths ? r[4] * 10 : r[4];
                return level is > 0 and <= 100 ? new(level, r[3] is 0x02 or 0x03 or 0x80, Accuracy: tenths ? BatteryAccuracy.Steps : BatteryAccuracy.Exact) : null;
            case Kind.Delux when r.Length >= 5 && r[0] == 0x03 && r[1] == 0x30 && r[2] == 0x40 && r[4] <= 100:
                return new(r[3] == 0x02 ? 100 : r[4], r[3] == 0x03);
            // upstream-protocols.md, from that program; AGPL, facts only; not measured).
            case Kind.Delux when r.Length >= 5 && r[0] == 0x03 && r[1] == 0x93 && r[2] == 0x40 && r[3] is not (0x02 or 0x03) && r[4] is > 0 and <= 100:
                return new(r[4]);
            case Kind.InphicZhen when r.Length >= 5 && r[0] == 0x03 && InphicFa65Names.ContainsKey(r[1]) && r[2] is 0x40 or 0x41 && r[4] is > 0 and <= 100:
                return new(r[4], r[3] == 0x03);
            case Kind.Rapoo or Kind.RapooKeyboard when r.Length >= (kind == Kind.Rapoo ? 9 : 19) && r[0] == 0x07:
                if (r.Length >= 19 && (r[1] & 0x0F) == 0 && (r[18] & 0x80) == 0) return (last ?? new(null)) with { Charging = false, Asleep = true };
                if (kind == Kind.Rapoo && r[7] is not (>= 1 and <= 3)) return null;
                return r[8] is >= 2 and <= 100 ? new(r[8], r[7] is 0x02 or 0x03) : null;
            case Kind.RapooKeyboard when r.Length >= 9 && r[0] == 0xBD && r[1] == 0x01 && r[7] is 1 or 2 && r[8] <= 100:
                return new(r[8], r[7] == 2);
            case Kind.RapooTelink when r.Length >= 17 && r[0] == 0xBD && r[1] == 0x01 && (r[11] >> 6) is >= 1 and <= 3 && r[9] <= 100:
                return new(r[9], r[11] >> 6 >= 2);
            case Kind.RapooGcome when GcomeData(r) is { Length: >= 4 } data && data[0] == 0xFA && data[1] == 0xFB:
                if (data[2] == 0x07 && data.Length >= 6 && data[4] <= 4 && data[5] <= 100) return new(data[5], data[4] > 0);
                if (data[2] == 0x06 && data[3] is 0 or 1) return last is { } linked ? linked with { Asleep = data[3] == 0 } : null;
                return null;
            case Kind.AulaG9 when r.Length >= 8 && r[0] == 0xAB && r[1] == 0x47 && r[2] == 0x4D && r[3] == 0x86 && r[6] <= 100 && (r[6] != 0 || r[7] != 0):
                return new(r[6], r[7] == 0x02);
            case Kind.SteamPuck when r.Length >= 15 && r[0] == 0x43 && r[1] is 1 or 2 or 4 && r[2] <= 100:
                return new(r[2], r[1] == 2);
            case Kind.SteamPuck when r.Length >= 2 && r[0] is 0x79 or 0x46 && r[1] is 1 or 2:
                return last is { } slot ? slot with { Charging = slot.Charging && r[1] == 2, Asleep = r[1] == 1 } : null;
            case Kind.Jbl when r.Length >= 2 && r[0] == 0x08 && r[1] <= 100:
                return new(r[1]);
            case Kind.Jbl when r.Length >= 2 && r[0] == 0x09 && r[1] is 0 or 1:
                return last is { } heard ? heard with { Asleep = r[1] == 0 } : null;
            case Kind.Pulse3D when r.Length >= 5 && r[0] == 0xB0:
                if ((r[4] & 0x08) == 0) return (last ?? new(null)) with { Charging = false, Asleep = true };
                if (r[3] == 0x80) return (last ?? new(null, Accuracy: BatteryAccuracy.Steps)) with { Charging = true, Asleep = false };
                return r[3] <= 100 ? new(r[3], Accuracy: BatteryAccuracy.Steps) : null;
            case Kind.CloudFlight2 when r.Length >= 4 && r[0] == 0xFB && r[1] == 0x13 && r[2] == 0x00 && r[3] <= 100:
                return (last ?? new(null)) with { Percent = r[3], Asleep = false };
            case Kind.CloudFlight2 when r.Length >= 3 && r[0] == 0xFB && r[1] == 0x09 && r[2] is 0 or 1:
                return (last ?? new(null)) with { Charging = r[2] == 1 };
            case Kind.CloudFlight2 when r.Length >= 3 && r[0] == 0xFB && r[1] == 0x0A && r[2] is 0 or 1:
                return last is { } known ? known with { Asleep = r[2] == 0 } : null;
            case Kind.CloudFlight2 when r.Length >= 3 && r[0] == 0x51 && r[1] == 0x02 && r[2] <= 100:
                return (last ?? new(null)) with { Percent = r[2], Asleep = false };
            default:
                return null;
        }
    }
    public static BatteryRead? Battery(Kind kind, byte[] r) => Apply(kind, null, r);

    public static byte[]? GcomeData(byte[] r)
    {
        var frame = r.Length == 65 && r[0] == 0x00 ? r[1..] : r;
        if (frame.Length != 64) return null;
        var s = (byte[])frame.Clone();
        if (s[2] != 0) for (int i = 3; i < s.Length; i++) s[i] ^= s[2];
        int length = s[4];
        if (s[0] != 0xAA || length > 56) return frame;
        int sum = 0;
        for (int i = 4; i < 8 + length; i++) sum = (sum + s[i]) & 0xFF;
        return sum == s[3] ? s[8..(8 + length)] : frame;
    }

    public static string Name(Kind kind, byte[]? report, int product = 0) => kind switch
    {
        Kind.Beken => report is { Length: > 1 } && BekenNames.TryGetValue(report[1], out var name) ? name : "ATTACK SHARK",
        Kind.Rapoo => RapooMice.GetValueOrDefault(product, "Rapoo Mouse"),
        Kind.Delux => report is { Length: > 1 } && report[1] == 0x93 ? "Inphic IN10" : "DELUX M900 Pro",
        Kind.InphicZhen => report is { Length: > 1 } && InphicFa65Names.TryGetValue(report[1], out var inphic) ? inphic : "Inphic ZHEN",
        Kind.AulaG9 => "AULA G9",
        Kind.Jbl => "JBL Quantum 910 Wireless", Kind.Pulse3D => "PULSE 3D Wireless Headset", Kind.CloudFlight2 => "HyperX Cloud Flight 2",
        Kind.RapooKeyboard or Kind.RapooTelink or Kind.RapooGcome => RapooKeyboardNames.GetValueOrDefault(product, "Rapoo Keyboard"), _ => "Steam Controller"
    };
    public static bool Names(Kind kind) => kind is Kind.Beken or Kind.InphicZhen or Kind.Delux;
    public static DeviceKind KindOf(Kind kind) => kind switch
    {
        Kind.AulaG9 or Kind.Jbl or Kind.Pulse3D or Kind.CloudFlight2 => DeviceKind.Headphones, Kind.SteamPuck => DeviceKind.Controller,
        Kind.RapooKeyboard or Kind.RapooTelink or Kind.RapooGcome => DeviceKind.Keyboard, _ => DeviceKind.Mouse
    };
    public static DeviceSource Source(Kind kind) => kind switch { Kind.CloudFlight2 => DeviceSource.HyperX, Kind.Pulse3D => DeviceSource.Sony, _ => DeviceSource.Hid };
}

// Corsair's "bragi" exchange (ckb-next and OpenLinkHub name it), as HaloBattery's corsair.py reads it (MIT): a get-property
public static class Corsair
{
    public const int Vendor = 0x1B1C;
    public const byte RouteReceiver = 0x08, RouteDevice = 0x09, Level = 0x0F, ChargeState = 0x10, Heartbeat = 0x12, Firmware = 0x13;
    public sealed record Model(int Product, string Name, DeviceKind Kind, bool Bare, bool Session = false, bool Cable = false, int Receiver = -1);
    public static readonly IReadOnlyList<Model> Catalog =
    [
        new(0x1B7F, "Corsair Dark Core RGB Pro SE", DeviceKind.Mouse, false),
        new(0x0A40, "Corsair Virtuoso RGB Wireless SE", DeviceKind.Headphones, true, Session: true),
        new(0x0A3E, "Corsair Virtuoso RGB Wireless SE", DeviceKind.Headphones, true),
        new(0x0A3D, "Corsair Virtuoso RGB Wireless SE", DeviceKind.Headphones, true, Cable: true, Receiver: 0x0A3E),
        new(0x0A64, "Corsair Virtuoso RGB Wireless XT", DeviceKind.Headphones, true),
        new(0x0A62, "Corsair Virtuoso RGB Wireless XT", DeviceKind.Headphones, true, Cable: true, Receiver: 0x0A64),
        new(0x2B07, "Corsair K65 PLUS Wireless", DeviceKind.Keyboard, false), new(0x1BDC, "Corsair M75 Wireless", DeviceKind.Mouse, false),
        new(0x2A08, "Corsair Void v2 Wireless", DeviceKind.Headphones, true, Session: true), new(0x2A02, "Corsair Virtuoso Max Wireless", DeviceKind.Headphones, true, Session: true),
        new(0x0A97, "Corsair HS80 Max Wireless", DeviceKind.Headphones, true, Session: true),
        // same frame (HaloBattery's corsair.py, MIT, after ST1CKEL/HS80_Control's measurement); and the Virtuoso Max, HS80 Max
        new(0x1BA6, "Corsair Slipstream Wireless", DeviceKind.Other, false), new(0x2B00, "Corsair Slipstream Wireless", DeviceKind.Other, false),
        new(0x1B65, "Corsair Harpoon RGB Wireless", DeviceKind.Mouse, false), new(0x1B81, "Corsair Dark Core RGB Pro", DeviceKind.Mouse, false),
        new(0x1B66, "Corsair Ironclaw RGB Wireless", DeviceKind.Mouse, false), new(0x1B62, "Corsair K57 RGB Wireless", DeviceKind.Keyboard, false),
        new(0x0A42, "Corsair Virtuoso RGB Wireless", DeviceKind.Headphones, true), new(0x0A44, "Corsair Virtuoso RGB Wireless", DeviceKind.Headphones, true),
        new(0x0A73, "Corsair Wireless Headset", DeviceKind.Headphones, true),
        new(0x0A6B, "Corsair HS80 RGB Wireless", DeviceKind.Headphones, true),
        new(0x0A69, "Corsair HS80 RGB Wireless", DeviceKind.Headphones, true, Cable: true, Receiver: 0x0A6B),
        .. new[] { 0x2A03, 0x2A0F, 0x2A0C, 0x2A05, 0x2A12 }.Select(product => new Model(product, "Corsair Wireless Headset", DeviceKind.Headphones, true, Session: true)),
    ];
    public static Model? Find(int vendor, int product) => vendor == Vendor ? Catalog.FirstOrDefault(model => model.Product == product) : null;
    public static bool AsksCharging(Model model) => model.Bare && model.Product is 0x0A40 or 0x0A3E or 0x0A3D or 0x0A64 or 0x0A62 or 0x0A42 or 0x0A44;
    public static bool Collection(int usagePage) => usagePage == 0xFF42;
    public static IReadOnlyList<byte> Routes(Model model) => model.Cable ? [RouteReceiver, RouteDevice] : model.Product is 0x0A3E or 0x0A64 ? [RouteDevice, RouteReceiver] : [RouteDevice];

    public static byte[] Request(Model model, byte property, byte route = RouteDevice)
    {
        var frame = new byte[model.Bare ? 64 : 65];
        if (model.Bare) { frame[0] = 0x02; frame[1] = route; frame[2] = 0x02; frame[3] = property; }
        else { frame[1] = route; frame[2] = 0x02; frame[3] = property; }
        return frame;
    }
    public static int? Value(byte[] reply, byte route = RouteDevice)
    {
        var r = reply.Length >= 65 && reply[0] == 0x00 ? reply[1..] : reply;
        if (r.Length < 5 || r[0] != 0x01) return null;
        if (r[1] == 0x02 && r[2] == 0x00) return r[3] | r[4] << 8;
        if (r.Length >= 6 && r[1] == 0x01 && r[2] == 0x02 && r[3] == 0x00) return r[4] | r[5] << 8;
        if (route == RouteReceiver && r.Length >= 6 && r[1] == 0x00 && r[2] == 0x02 && r[3] == 0x00) return r[4] | r[5] << 8;
        return null;
    }
    public static int? Percent(byte[] reply, byte route = RouteDevice) => Value(reply, route) is int value and > 0 and <= 1000 ? value / 10 : null;
    public static bool? Charging(byte[] reply, byte route = RouteDevice) => Value(reply, route) switch { 1 => true, 2 => false, _ => null };
    public const int AskMs = 6000, ConfirmMs = 3000, BudgetMs = 7000;
}

public static class Headsets
{
    public const int SteelSeries = 0x1038, HyperXHp = 0x03F0, HyperXKingston = 0x0951;
    public enum Kind { Arctis7, Arctis7Linked, Arctis9, Nova7Percent, Nova7Steps, NovaPro, CloudAlpha, CloudII, CloudFlight, CloudIII, CloudIIIS, CloudAlpha2, CloudIIKingston }

    // myfinder-device-battery's steelseries.py has it (AGPL; facts only), not measured. The Arctis 7 of 2018 (12AD) is asked
    public static Kind? Find(int vendor, int product) => (vendor, product) switch
    {
        (SteelSeries, 0x1260 or 0x1252) => Kind.Arctis7,
        (SteelSeries, 0x12AD) => Kind.Arctis7Linked,
        (SteelSeries, 0x12C2 or 0x12C4) => Kind.Arctis9,
        (SteelSeries, 0x22A1 or 0x227E or 0x2258 or 0x229E or 0x22AD or 0x22A9 or 0x22A5 or 0x22A7 or 0x2298) => Kind.Nova7Percent,
        (SteelSeries, 0x2202 or 0x2206 or 0x223A or 0x227A or 0x22A4 or 0x220A) => Kind.Nova7Steps,
        (SteelSeries, 0x12E0 or 0x12E5) => Kind.NovaPro,
        (HyperXHp, 0x098D) => Kind.CloudAlpha,
        (HyperXHp, 0x0696 or 0x018B) => Kind.CloudII,
        (HyperXKingston, 0x16C4 or 0x1723) => Kind.CloudFlight,
        (HyperXKingston, 0x1718) => Kind.CloudIIKingston,
        // myfinder-device-battery's hyperx_cloud3.py (AGPL; facts only), read by a user there (#186): 66 89 answered 90 %.
        (HyperXHp, 0x05B7 or 0x0C9D or 0x0FCC or 0x0995 or 0x0795) => Kind.CloudIII,
        (HyperXHp, 0x02CC or 0x06BE) => Kind.CloudIIIS,
        (HyperXHp, 0x08BE) => Kind.CloudAlpha2,
        _ => null
    };
    // (myfinder-device-battery's steelseries.py; AGPL, facts only): the Arctis 7 on 5, the Arctis 9 on 0, the Nova Pro
    public static bool Reads(Kind kind, int iface, int usagePage, int usage)
    {
        bool vendor = usagePage >= 0xFF00;
        return kind switch
        {
            Kind.Arctis7 or Kind.Arctis7Linked => iface == 5 && vendor,
            Kind.Arctis9 => iface == 0 && vendor,
            Kind.NovaPro => iface is 3 or 4 && vendor,
            Kind.Nova7Percent or Kind.Nova7Steps => usagePage == 0xFFC0,
            Kind.CloudII => usagePage == 0xFF90,
            Kind.CloudIII or Kind.CloudIIKingston => usagePage == 0xFF13,
            Kind.CloudAlpha2 => usagePage == 0xFF13 && usage == 0xFF00,
            Kind.CloudIIIS => iface == 3 && vendor,
            _ => vendor
        };
    }
    public static bool AsksOne(Kind kind) => kind == Kind.NovaPro;
    public static bool ReadsSiblings(Kind kind) => kind == Kind.CloudIIIS;
    public static bool FeatureFallback(Kind kind) => kind == Kind.CloudIII;
    public static int Wait(Kind kind) => kind switch { Kind.CloudAlpha2 => 1500, Kind.CloudIII or Kind.CloudIIIS or Kind.CloudIIKingston => 1000, _ => 600 };

    public static byte[] Request(Kind kind) => kind switch
    {
        Kind.Arctis7 or Kind.Arctis7Linked => [0x06, 0x18],
        Kind.Arctis9 => [0x00, 0x20],
        Kind.Nova7Percent or Kind.Nova7Steps => [0x00, 0xB0],
        Kind.NovaPro => Padded([0x06, 0xB0], 31),
        Kind.CloudAlpha => Padded([0x21, 0xBB, 0x0B], 31),
        Kind.CloudII => Padded([0x06, 0xFF, 0xBB, 0x02], 52),
        Kind.CloudFlight => Padded([0x21, 0xFF, 0x05], 20),
        Kind.CloudIII => Padded([0x66, 0x89], 62),
        Kind.CloudIIIS => Padded([0x0C, 0x02, 0x03, 0x01, 0x00, 0x06], 64),
        Kind.CloudAlpha2 => Padded([0x50, 0x02], 64),
        Kind.CloudIIKingston => KingstonRequest(0x02),
        _ => []
    };
    public static byte[]? ConnectionRequest(Kind kind) => kind switch
    {
        Kind.CloudAlpha => Padded([0x21, 0xBB, 0x03], 31), Kind.Arctis7Linked => [0x06, 0x14], _ => null
    };
    public static bool? Connected(Kind kind, byte[] r) => kind switch
    {
        Kind.CloudAlpha when r.Length >= 4 && r[0] == 0x21 && r[1] == 0xBB && r[2] == 0x03 => r[3] != 0x01,
        Kind.Arctis7Linked when r.Length >= 4 && r[0] == 0x06 && r[1] == 0x14 => r[2] == 0x03,
        _ => null
    };
    public static byte[]? ChargingRequest(Kind kind) => kind switch
    {
        Kind.CloudAlpha => Padded([0x21, 0xBB, 0x0C], 31), Kind.CloudII => Padded([0x06, 0xFF, 0xBB, 0x03], 52),
        Kind.CloudIII => Padded([0x66, 0x8A], 62), Kind.CloudIIIS => Padded([0x0C, 0x02, 0x03, 0x01, 0x00, 0x48], 64),
        Kind.CloudIIKingston => KingstonRequest(0x03), _ => null
    };
    private static byte[] KingstonRequest(byte command) => Padded([0x06, 0x00, 0x02, 0x00, 0x9A, 0x00, 0x00, 0x68, 0x4A, 0x8E, 0x0A, 0x00, 0x00, 0x00, 0xBB, command], 62);
    private static byte[] Padded(byte[] head, int length) { var frame = new byte[length]; head.CopyTo(frame, 0); return frame; }

    public static BatteryRead? Battery(Kind kind, byte[] r) => kind switch
    {
        // HeadsetControl reads it. The classic SteelSeries models as myfinder-device-battery's steelseries.py reads them (AGPL;
        Kind.Arctis7 when r.Length >= 4 && r[0] == 0x06 && r[1] == 0x18 => r[2] == 0 ? new(null, Asleep: true) : new(Math.Min((int)r[2], 100)),
        Kind.Arctis7Linked when r.Length >= 4 && r[0] == 0x06 && r[1] == 0x18 => new(Math.Min((int)r[2], 100)),
        Kind.Arctis9 when r.Length >= 5 && r[0] is 0xAA or 0x55 => r[0] == 0xAA && r[1] == 0x01
            ? new((Math.Clamp((int)r[3], 0x64, 0x9A) - 0x64) * 100 / (0x9A - 0x64), r[4] == 0x01) : new(null, Asleep: true),
        // myfinder-device-battery's steelseries.py; AGPL, facts only).
        Kind.Nova7Percent or Kind.Nova7Steps when r.Length >= 4 && r[1] == 0x02 => new(null, Asleep: true),
        Kind.Nova7Percent when r.Length >= 4 && r[3] != 0 && r[2] <= 100 => new(r[2], r[3] is 0x01 or 0x02),
        Kind.Nova7Steps when r.Length >= 4 && r[3] != 0 && r[2] <= 4 => new(r[2] * 25, r[3] is 0x01 or 0x02, Accuracy: BatteryAccuracy.Steps),
        Kind.NovaPro when r.Length >= 16 && r[15] == 0x01 => new(null, Asleep: true),
        Kind.NovaPro when r.Length >= 16 && r[15] is 0x02 or 0x08 && r[6] <= 8 => new(r[6] * 100 / 8, r[15] == 0x02, Accuracy: BatteryAccuracy.Steps),
        Kind.CloudAlpha when r.Length >= 4 && r[0] == 0x21 && r[1] == 0xBB && r[2] == 0x0B && r[3] <= 100 => new(r[3]),
        Kind.CloudII when r.Length >= 8 && r[0] == 0x06 && r[1] == 0xFF && r[2] == 0xBB && r[3] == 0x02 && r[7] <= 100 => new(r[7]),
        Kind.CloudFlight when r.Length >= 5 && r[0] == 0x21 && r[1] == 0xFF && r[2] == 0x05 && ((r[3] << 8) | r[4]) is var mv && mv > 3000
            => new(mv > 4107 ? null : Devices.Clamp((int)Math.Round((mv - 3648) * 100.0 / (3975 - 3648))), mv > 4107, Accuracy: BatteryAccuracy.Voltage),
        Kind.CloudIII when r.Length >= 5 && r[0] == 0x66 && r[1] is 0x89 or 0x0D && (r[2] != 0 || r[3] != 0) && r[4] <= 100 => new(r[4]),
        Kind.CloudIIIS when r.Length >= 7 && r[0] == 0x0C && r[5] == 0x06 && r[6] <= 100 => new(r[6]),
        Kind.CloudIIIS when r.Length >= 6 && r[0] == 0x0D && r[4] == 0x01 && r[5] <= 100 => new(r[5]),
        Kind.CloudAlpha2 when r.Length >= 7 && r[0] == 0x51 && r[1] == 0x02 && r[2] <= 100 => new(r[2], (r[6] & 0x80) != 0),
        Kind.CloudIIKingston when r.Length >= 8 && r[0] == 0x0B && r[2] == 0xBB && r[3] == 0x02 && r[7] <= 100 => new(r[7]),
        _ => null
    };
    public static bool? Charging(Kind kind, byte[] r) => kind switch
    {
        Kind.CloudAlpha when r.Length >= 4 && r[0] == 0x21 && r[1] == 0xBB && r[2] == 0x0C => r[3] == 1,
        Kind.CloudII when r.Length >= 5 && r[0] == 0x06 && r[1] == 0xFF && r[2] == 0xBB && r[3] == 0x03 => r[4] == 1,
        // hyperx_cloud3.py and hyperx_cloud3s.py take them (AGPL; facts only); anything else says nothing.
        Kind.CloudIII when r.Length >= 3 && r[0] == 0x66 && r[1] is 0x8A or 0x0C && r[2] <= 2 => r[2] != 0,
        Kind.CloudIIIS when r.Length >= 7 && r[0] == 0x0C && r[5] == 0x48 && r[6] <= 2 => r[6] != 0,
        Kind.CloudIIIS when r.Length >= 6 && r[0] == 0x0D && r[4] == 0x0A && r[5] <= 2 => r[5] != 0,
        Kind.CloudIIKingston when r.Length >= 5 && r[0] == 0x0B && r[2] == 0xBB && r[3] == 0x03 && r[4] <= 2 => r[4] != 0,
        _ => null
    };

    public static string Name(Kind kind) => kind switch
    {
        Kind.Arctis7 or Kind.Arctis7Linked => "SteelSeries Arctis 7", Kind.Arctis9 => "SteelSeries Arctis 9", Kind.Nova7Percent or Kind.Nova7Steps => "SteelSeries Arctis Nova 7",
        Kind.NovaPro => "SteelSeries Arctis Nova Pro Wireless", Kind.CloudAlpha => "HyperX Cloud Alpha Wireless", Kind.CloudII or Kind.CloudIIKingston => "HyperX Cloud II Wireless",
        Kind.CloudFlight => "HyperX Cloud Flight", Kind.CloudIII => "HyperX Cloud III Wireless", Kind.CloudIIIS => "HyperX Cloud III S Wireless",
        Kind.CloudAlpha2 => "HyperX Cloud Alpha 2", _ => ""
    };
    public static DeviceSource Source(Kind kind) => kind switch
    {
        Kind.CloudAlpha or Kind.CloudII or Kind.CloudFlight or Kind.CloudIII or Kind.CloudIIIS or Kind.CloudAlpha2 or Kind.CloudIIKingston => DeviceSource.HyperX,
        _ => DeviceSource.SteelSeries
    };
}

public static class BatteryService
{
    public static readonly Guid LevelStatus = new("00002BED-0000-1000-8000-00805F9B34FB");

    public static bool? Charging(byte[] value)
    {
        if (value.Length < 3) return null;
        int state = value[1] | value[2] << 8;
        return ((state >> 5) & 3) switch { 1 => true, 2 or 3 => false, _ => ((state >> 1) & 3) == 1 ? true : null };
    }
}

public static class PlayStation
{
    public const int Vendor = 0x054C;
    public static bool IsDualSense(int product) => product is 0x0CE6 or 0x0DF2;
    public static bool IsDualShock(int product) => product is 0x05C4 or 0x09CC or 0x0BA0;

    public static BatteryRead? Battery(int product, byte[] r, bool bluetooth)
    {
        if (IsDualSense(product))
        {
            int at = !bluetooth && r.Length >= 64 && r[0] == 0x01 ? 53 : bluetooth && r.Length >= 78 && r[0] == 0x31 ? 54 : -1;
            if (at < 0) return null;
            int level = r[at] & 0x0F, state = r[at] >> 4;
            return state switch
            {
                0x0 => new(Math.Min(level * 10 + 5, 100)), 0x1 => new(Math.Min(level * 10 + 5, 100), true), 0x2 => new(100), _ => null
            };
        }
        if (IsDualShock(product))
        {
            int at = !bluetooth && r.Length >= 64 && r[0] == 0x01 ? 30 : bluetooth && r.Length >= 78 && r[0] == 0x11 ? 32 : -1;
            if (at < 0) return null;
            int level = r[at] & 0x0F; bool cable = (r[at] & 0x10) != 0;
            if (cable) return level <= 9 ? new(level * 10 + 5, true) : level == 10 ? new(100, true) : level == 11 ? new(100) : null;
            return level <= 10 ? new(Math.Min(level * 10 + 5, 100)) : null;
        }
        return null;
    }
}

public static class HidBattery
{
    public static ReadOnlySpan<ushort> Usages(int page) => page switch
    {
        0x06 => [0x20], 0x0D => [0x3B], 0x85 => [0x64, 0x65, 0x66], _ => [],
    };
    public static bool IsBattery(int page, int usage) => usage is >= 0 and <= ushort.MaxValue && Usages(page).Contains((ushort)usage);
    public static int? Percent(int value, int logicalMin, int logicalMax)
    {
        if (logicalMax <= logicalMin) logicalMax = logicalMin + 100;
        if (value < logicalMin || value > logicalMax) return null;
        return logicalMin == 0 && logicalMax == 100 ? value : Devices.Clamp((int)Math.Round((value - logicalMin) * 100.0 / (logicalMax - logicalMin)));
    }
}

public static class AppleAdvert
{
    public const ushort Company = 0x004C;
    public static string? Model(byte[] data) => data.Length >= 5 ? ((data[3] << 8) | data[4]) switch
    {
        0x0220 or 0x0F20 or 0x1320 => "AirPods", 0x1920 or 0x1B20 => "AirPods 4", 0x0E20 or 0x1420 or 0x2420 or 0x2720 => "AirPods Pro",
        0x0A20 or 0x1F20 => "AirPods Max", 0x0B20 => "Powerbeats Pro", 0x0520 => "BeatsX", 0x1020 => "Beats Flex", 0x0620 => "Beats Solo",
        0x0C20 => "Beats Solo Pro", 0x0920 => "Beats Studio", 0x1720 => "Beats Studio Pro", 0x1120 or 0x1620 => "Beats Studio Buds",
        0x1220 => "Beats Fit Pro", 0x0320 => "Powerbeats", _ => null
    } : null;

    public static string? Product(byte[] data) => data.Length >= 5 ? ((data[3] << 8) | data[4]) switch
    {
        0x0220 => "AirPods 1", 0x0F20 => "AirPods 2", 0x1320 => "AirPods 3", 0x1920 => "AirPods 4", 0x1B20 => Loc.S("deviceprotocols.airpods_4_anc"),
        0x0E20 => "AirPods Pro 1", 0x1420 => "AirPods Pro 2", 0x2420 => "AirPods Pro 2 USB-C", 0x2720 => "AirPods Pro 3",
        0x0A20 => "AirPods Max", 0x1F20 => "AirPods Max USB-C", _ => null
    } : null;

    public static string Shown(string name, string? product)
    {
        var plain = name.Trim();
        return product is not null && System.Text.RegularExpressions.Regex.IsMatch(plain, @"^AirPods( Pro| Max)?( \d+)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            && product.StartsWith(plain, StringComparison.OrdinalIgnoreCase) ? product : name;
    }

    public static bool Owns(DeviceBattery device) => device.Address is not null && (Family(device.Name) is not null
        || device.Kind is DeviceKind.Earbuds or DeviceKind.Headphones && device.Hardware is { } hardware && hardware.StartsWith($"{Company:X4}:", StringComparison.Ordinal));

    public static string? Family(string name) => name.Contains("AirPods", StringComparison.OrdinalIgnoreCase) ? "AirPods"
        : name.Contains("Beats", StringComparison.OrdinalIgnoreCase) ? "Beats" : null;

    public static bool Fits(string? model, string name) => model is null || Family(name) is not { } family || Family(model) == family;

    public static DeviceKind? Kind(byte[] data)
    {
        if (!IsProximity(data)) return null;
        if (((data[3] << 8) | data[4]) is 0x0A20 or 0x1F20 or 0x0620 or 0x0C20 or 0x0920 or 0x1720) return DeviceKind.Headphones;
        return Model(data) is not null || !IsLone(data) ? DeviceKind.Earbuds : null;
    }

    private static bool IsProximity(byte[] data) => data.Length >= 8 && data[0] == 0x07 && data[1] == 0x19;
    private static int? Level(int nibble) => nibble <= 10 ? nibble * 10 : null;
    private static bool IsKnownSingle(byte[] data) => data.Length >= 5 && ((data[3] << 8) | data[4]) is 0x0A20 or 0x1F20 or 0x0620 or 0x0C20 or 0x0920 or 0x1720 or 0x0520 or 0x1020 or 0x0320;
    private static bool IsLone(byte[] data) => IsProximity(data) && Model(data) is null && Level(data[7] & 0x0F) is null
        && (Level(data[6] & 0x0F) is null) != (Level(data[6] >> 4) is null);
    private static bool IsSingle(byte[] data) => IsKnownSingle(data) || IsLone(data);

    public static BatteryRead? Single(byte[] data)
    {
        if (!IsProximity(data) || !IsSingle(data)) return null;
        if (Level(data[6] & 0x0F) is { } low) return new(low, (data[7] & 0x10) != 0, Accuracy: BatteryAccuracy.Steps);
        return IsLone(data) && Level(data[6] >> 4) is { } high ? new(high, (data[7] & 0x20) != 0, Accuracy: BatteryAccuracy.Steps) : null;
    }

    public static IReadOnlyList<PartBattery>? Parts(byte[] data)
    {
        if (!IsProximity(data)) return null;
        if (IsSingle(data)) return [];
        bool flipped = (data[5] & 0x20) == 0;
        int high = data[6] >> 4, low = data[6] & 0x0F, caseLevel = data[7] & 0x0F, charging = data[7] >> 4;
        int left = flipped ? high : low, right = flipped ? low : high;
        bool leftCharging = (charging & (flipped ? 0x02 : 0x01)) != 0, rightCharging = (charging & (flipped ? 0x01 : 0x02)) != 0, caseCharging = (charging & 0x04) != 0;
        var parts = new List<PartBattery>();
        if (Level(left) is not null || Level(right) is not null)
        {
            parts.Add(new(BatteryPart.Left, Level(left), leftCharging));
            parts.Add(new(BatteryPart.Right, Level(right), rightCharging));
        }
        if (Level(caseLevel) is not null) parts.Add(new(BatteryPart.Case, Level(caseLevel), caseCharging));
        return parts;
    }
}
