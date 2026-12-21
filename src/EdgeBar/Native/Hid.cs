using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace EdgeBar.Native;

// from device-battery-viewer by CharlesGool (https://github.com/CharlesGool/device-battery-viewer, src/Hid.cs, MIT License;

internal enum BatteryReportType { Input = 0, Feature = 2 }
internal readonly record struct HidBatteryField(BatteryReportType Type, byte ReportId, ushort Page, ushort Usage, ushort Link, int Min, int Max, bool Button = false)
{
    public bool Charging => Page == 0x85 && Usage == 0x44;
}

internal sealed class HidInfo
{
    public required string Path;
    public int Vendor, Product, UsagePage, Usage, InputLength, OutputLength, FeatureLength;
    public string ProductName = "", Serial = "";
    public List<HidBatteryField> BatteryFields = [];
    public bool HasStandardBattery => BatteryFields.Count > 0 && !Bluetooth && UsagePage is not (0x84 or 0x85);
    public HashSet<byte> InputIds = [], OutputIds = [], FeatureIds = [];
    public IReadOnlyDictionary<byte, int>? FeatureSizes;
    public int Interface => _interface ??= Hid.Number(Hid.InterfaceIn, Path);
    public int Collection => _collection ??= Hid.Number(Hid.CollectionIn, Path);
    public string Group => _group ??= Hid.Group(Path);
    private int? _interface, _collection;
    private string? _group;
    internal bool Sorted;
    internal Func<HidInfo, HashSet<string>, IEnumerable<EdgeBar.Core.DeviceBattery>>? Dongle;
    internal (EdgeBar.Core.BrandFamily Family, IReadOnlyList<EdgeBar.Core.BrandWay> Ways)? Brand;
    public bool Bluetooth => Hid.IsBluetooth(Path);
}

internal static partial class Hid
{
    public static List<string> Paths()
    {
        var paths = new List<string>();
        HidD_GetHidGuid(out var guid);
        IntPtr set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (set == Invalid) return paths;
        IntPtr buffer = IntPtr.Zero;
        int capacity = 0;
        try
        {
            for (int i = 0; ; i++)
            {
                var data = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data)) break;
                SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out int need, IntPtr.Zero);
                if (need <= 0) continue;
                int required = need + 4;
                if (required > capacity)
                {
                    if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                    buffer = Marshal.AllocHGlobal(required);
                    capacity = required;
                }
                Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
                if (SetupDiGetDeviceInterfaceDetail(set, ref data, buffer, need, out need, IntPtr.Zero)) paths.Add(Marshal.PtrToStringUni(buffer + 4) ?? "");
            }
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            SetupDiDestroyDeviceInfoList(set);
        }
        return paths;
    }

    [GeneratedRegex(@"vid[_&][0-9a-f]*?([0-9a-f]{4})[_&]pid[_&]([0-9a-f]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex VidPidRegex();

    public static (int Vendor, int Product) Ids(string path)
    {
        var match = VidPidRegex().Match(path);
        return match.Success ? (Convert.ToInt32(match.Groups[1].Value, 16), Convert.ToInt32(match.Groups[2].Value, 16)) : (0, 0);
    }

    private const System.Text.RegularExpressions.RegexOptions Options = System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled;
    internal static readonly System.Text.RegularExpressions.Regex InterfaceIn = new("mi_([0-9a-f]{2})", Options), CollectionIn = new("&col([0-9a-f]{2})", Options);
    private static readonly System.Text.RegularExpressions.Regex ColIn = new("&col[0-9a-f]+", Options), MiIn = new("&mi_[0-9a-f]+", Options), TailIn = new(@"&[0-9a-f]{4}#\{", Options);
    internal static int Number(System.Text.RegularExpressions.Regex pattern, string path)
        => pattern.Match(path) is { Success: true } m ? Convert.ToInt32(m.Groups[1].Value, 16) : -1;
    internal static string Group(string path) => TailIn.Replace(MiIn.Replace(ColIn.Replace(path.ToLowerInvariant(), ""), ""), "#{");

    public static bool IsBluetooth(string path) => path.Contains("{00001124-", StringComparison.OrdinalIgnoreCase) || path.Contains("{00001812-", StringComparison.OrdinalIgnoreCase)
        || path.Contains("bthledevice", StringComparison.OrdinalIgnoreCase);

    public static HidInfo? Query(string path, bool batteries = false)
    {
        IntPtr handle = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (handle == Invalid) return null;
        try
        {
            var attributes = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
            if (!HidD_GetAttributes(handle, ref attributes)) return null;
            var info = new HidInfo { Path = path, Vendor = attributes.VendorID, Product = attributes.ProductID };
            if (HidD_GetPreparsedData(handle, out var preparsed))
            {
                try
                {
                    var caps = new ushort[32];
                    HidP_GetCaps(preparsed, caps);
                    info.Usage = caps[0]; info.UsagePage = caps[1]; info.InputLength = caps[2]; info.OutputLength = caps[3]; info.FeatureLength = caps[4];
                    var fields = batteries ? info.BatteryFields : null;
                    info.FeatureIds = ReportIds(preparsed, 2, caps[29], caps[30], fields);
                    info.InputIds = ReportIds(preparsed, 0, caps[23], caps[24], fields);
                    info.OutputIds = ReportIds(preparsed, 1, caps[26], caps[27]);
                    info.FeatureSizes = FeatureReportSizes(preparsed, caps[29], caps[30], caps[4]);
                }
                finally { HidD_FreePreparsedData(preparsed); }
            }
            info.ProductName = Text(handle, HidD_GetProductString);
            info.Serial = Text(handle, HidD_GetSerialNumberString);
            return info;
        }
        finally { CloseHandle(handle); }
    }

    internal static void AddBatteryFields(ReadOnlySpan<byte> cap, BatteryReportType type, List<HidBatteryField> found, bool button = false)
    {
        ushort page = BitConverter.ToUInt16(cap);
        ushort first = BitConverter.ToUInt16(cap[56..]), last = cap[12] != 0 ? BitConverter.ToUInt16(cap[58..]) : first;
        if (page == 0x85 && first <= 0x44 && last >= 0x44)
            found.Add(new(type, cap[2], page, 0x44, BitConverter.ToUInt16(cap[6..]), 0, 1, button));
        if (button) return;
        foreach (ushort usage in Core.HidBattery.Usages(page))
            if (first <= usage && usage <= last)
                found.Add(new(type, cap[2], page, usage, BitConverter.ToUInt16(cap[6..]), BitConverter.ToInt32(cap[40..]), BitConverter.ToInt32(cap[44..])));
    }

    private static HashSet<byte> ReportIds(IntPtr preparsed, int type, int buttons, int values, List<HidBatteryField>? fields = null)
    {
        var ids = new HashSet<byte>();
        foreach (var (count, button, read) in new (int, bool, Func<byte[], ushort, (int, ushort)>)[]
        {
            (buttons, true, (buffer, length) => (HidP_GetButtonCaps(type, buffer, ref length, preparsed), length)),
            (values, false, (buffer, length) => (HidP_GetValueCaps(type, buffer, ref length, preparsed), length)),
        })
        {
            if (count <= 0) continue;
            var buffer = new byte[72 * count];
            var (status, length) = read(buffer, (ushort)count);
            if (status != HIDP_STATUS_SUCCESS) continue;
            for (int i = 0; i < length; i++)
            {
                ids.Add(buffer[i * 72 + 2]);
                if (fields is not null) AddBatteryFields(buffer.AsSpan(i * 72, 72), (BatteryReportType)type, fields, button);
            }
        }
        return ids;
    }

    private static Dictionary<byte, int>? FeatureReportSizes(IntPtr preparsed, int buttons, int values, int maximum)
    {
        if (buttons > 0 || values is < 1 or > 32 || maximum is < 2 or > 4096) return null;
        var buffer = new byte[72 * values];
        ushort length = (ushort)values;
        if (HidP_GetValueCaps(2, buffer, ref length, preparsed) != HIDP_STATUS_SUCCESS || length != values) return null;
        var sizes = new Dictionary<byte, int>();
        for (int i = 0; i < length; i++)
        {
            int at = i * 72;
            byte id = buffer[at + 2];
            ushort bits = BitConverter.ToUInt16(buffer, at + 18), count = BitConverter.ToUInt16(buffer, at + 20);
            if (buffer[at + 3] != 0 || bits != 8 || count == 0 || !sizes.TryAdd(id, count + 1)) return null;
        }
        return sizes.Values.Max() == maximum ? sizes : null;
    }

    public static string? ParentAddress(string path)
    {
        if (CM_Locate_DevNodeW(out uint node, InstanceId(path), 0) != 0 || CM_Get_Parent(out uint parent, node, 0) != 0) return null;
        var buffer = new char[512];
        if (CM_Get_Device_IDW(parent, buffer, buffer.Length, 0) != 0) return null;
        string id = new string(buffer).TrimEnd('\0');
        return id.StartsWith(@"BTHENUM\", StringComparison.OrdinalIgnoreCase) ? Core.Devices.AddressIn(id) : null;
    }
    internal static string InstanceId(string path)
    {
        string id = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
        int tail = id.LastIndexOf("#{", StringComparison.Ordinal);
        if (tail > 0) id = id[..tail];
        return id.Replace('#', '\\');
    }

    public static int? BatteryValue(HidDevice device, HidBatteryField battery, HidInfo info)
    {
        var report = device.GetBatteryReport(battery, info, out int received);
        if (report is null || report[0] != battery.ReportId) return null;
        IntPtr handle = device.Handle;
        if (!HidD_GetPreparsedData(handle, out var preparsed)) return null;
        try
        {
            if (battery.Button)
            {
                int maximum = HidP_MaxUsageListLength((int)battery.Type, battery.Page, preparsed);
                if (maximum <= 0) return null;
                var usages = new ushort[maximum];
                return ReceivedValue(report, received, data =>
                {
                    int count = usages.Length;
                    if (HidP_GetUsages((int)battery.Type, battery.Page, battery.Link, usages, ref count, preparsed, data, data.Length) != HIDP_STATUS_SUCCESS) return null;
                    return usages.AsSpan(0, count).Contains(battery.Usage) ? 1 : 0;
                });
            }
            return ReceivedValue(report, received, data => HidP_GetUsageValue((int)battery.Type, battery.Page, battery.Link, battery.Usage,
                out uint value, preparsed, data, (uint)data.Length) == HIDP_STATUS_SUCCESS ? (int)value : null);
        }
        finally { HidD_FreePreparsedData(preparsed); }
    }

    internal static int? ReceivedValue(byte[] report, int received, Func<byte[], int?> parse)
    {
        if (received < 2) return null;
        if (received >= report.Length) return parse(report);
        report.AsSpan(received).Clear();
        var value = parse(report);
        report.AsSpan(received).Fill(0xFF);
        return value.HasValue && parse(report) == value ? value : null;
    }

    private delegate bool StringReader(IntPtr handle, byte[] buffer, int length);
    private static string Text(IntPtr handle, StringReader read)
    {
        var buffer = new byte[256];
        if (!read(handle, buffer, buffer.Length)) return "";
        var text = Encoding.Unicode.GetString(buffer);
        int end = text.IndexOf('\0');
        return (end >= 0 ? text[..end] : text).Trim();
    }

    public static T? Transact<T>(IList<HidDevice> devices, Action send, Func<byte[], T?> match, int timeoutMs) where T : class
    {
        foreach (var device in devices) device.Flush();
        send();
        long deadline = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            long left = deadline - Environment.TickCount64;
            if (left <= 0) return null;
            if (ReadAny(devices, (int)left, out var data) is not null && data is not null && match(data) is { } result) return result;
        }
    }

    public static HidDevice? ReadAny(IList<HidDevice> devices, int timeoutMs, out byte[]? data)
        => ReadAny(devices, IntPtr.Zero, timeoutMs, out data);

    public static HidDevice? ReadAny(IList<HidDevice> devices, IntPtr wakeEvent, int timeoutMs, out byte[]? data)
    {
        data = null;
        int deviceCount = devices.Count;
        bool hasWake = wakeEvent != IntPtr.Zero;
        var events = new IntPtr[deviceCount + (hasWake ? 1 : 0)];
        for (int i = 0; i < deviceCount; i++) { devices[i].ArmRead(); events[i] = devices[i].ReadEvent; }
        if (hasWake) events[deviceCount] = wakeEvent;
        uint waitMs = timeoutMs < 0 ? uint.MaxValue : (uint)timeoutMs;
        uint result = WaitForMultipleObjects((uint)events.Length, events, false, waitMs);
        if (result >= (uint)deviceCount) return null;
        var device = devices[(int)result];
        data = device.CollectRead();
        return device;
    }

    internal static readonly IntPtr Invalid = new(-1);
    private const int DIGCF_PRESENT = 0x02, DIGCF_DEVICEINTERFACE = 0x10;
    internal const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000, FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3, FILE_FLAG_OVERLAPPED = 0x40000000;
    internal const int ERROR_IO_PENDING = 997;
    private const int HIDP_STATUS_SUCCESS = 0x00110000;

    [StructLayout(LayoutKind.Sequential)] private struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] private struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID; public ushort ProductID; public ushort VersionNumber; }

    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetAttributes(IntPtr handle, ref HIDD_ATTRIBUTES attributes);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] internal static extern bool HidD_GetPreparsedData(IntPtr handle, out IntPtr data);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] internal static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, [Out] ushort[] caps);
    [DllImport("hid.dll")] private static extern int HidP_GetValueCaps(int reportType, [Out] byte[] caps, ref ushort length, IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetButtonCaps(int reportType, [Out] byte[] caps, ref ushort length, IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetUsageValue(int reportType, ushort page, ushort link, ushort usage, out uint value, IntPtr data, byte[] report, uint length);
    [DllImport("hid.dll")] private static extern int HidP_MaxUsageListLength(int reportType, ushort page, IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetUsages(int reportType, ushort page, ushort link, [Out] ushort[] usages, ref int count, IntPtr data, byte[] report, int length);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] internal static extern bool HidD_FlushQueue(IntPtr handle);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetProductString(IntPtr handle, byte[] buffer, int length);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetSerialNumberString(IntPtr handle, byte[] buffer, int length);

    [DllImport("setupapi.dll", SetLastError = true)] private static extern IntPtr SetupDiGetClassDevs(ref Guid cls, IntPtr enumerator, IntPtr window, int flags);
    [DllImport("setupapi.dll", SetLastError = true)] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid cls, int index, ref SP_DEVICE_INTERFACE_DATA data);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInterfaceDetailW")]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int need, IntPtr info);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")] private static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_IDW(uint node, [Out] char[] buffer, int length, uint flags);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
    internal static extern IntPtr CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll")] internal static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr CreateEvent(IntPtr security, bool manual, bool initial, string? name);
    [DllImport("kernel32.dll")] internal static extern bool ResetEvent(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool ReadFile(IntPtr handle, IntPtr buffer, int length, IntPtr read, IntPtr overlapped);
    [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool WriteFile(IntPtr handle, IntPtr buffer, int length, IntPtr written, IntPtr overlapped);
    [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool GetOverlappedResult(IntPtr handle, IntPtr overlapped, out int done, bool wait);
    [DllImport("kernel32.dll")] internal static extern bool CancelIoEx(IntPtr handle, IntPtr overlapped);
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool DeviceIoControl(IntPtr handle, uint code, IntPtr input, int inputLength, IntPtr output, int outputLength, IntPtr returned, IntPtr overlapped);
    [DllImport("kernel32.dll")] internal static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")] private static extern uint WaitForMultipleObjects(uint count, IntPtr[] handles, bool all, uint milliseconds);

    internal static IntPtr NewOverlapped()
    {
        int size = 2 * IntPtr.Size + 8 + IntPtr.Size;
        IntPtr overlapped = Marshal.AllocHGlobal(size);
        for (int i = 0; i < size; i++) Marshal.WriteByte(overlapped, i, 0);
        Marshal.WriteIntPtr(overlapped, 2 * IntPtr.Size + 8, CreateEvent(IntPtr.Zero, true, false, null));
        return overlapped;
    }
    internal static IntPtr OverlappedEvent(IntPtr overlapped) => Marshal.ReadIntPtr(overlapped, 2 * IntPtr.Size + 8);
    internal static void FreeOverlapped(IntPtr overlapped) { CloseHandle(OverlappedEvent(overlapped)); Marshal.FreeHGlobal(overlapped); }
}

internal sealed class HidDevice : IDisposable
{
    public readonly string Path;
    public readonly int InputLength, OutputLength, FeatureLength;
    public bool StripZero { get; init; }
    private IntPtr _handle, _readOverlapped, _readBuffer;
    private bool _reading;

    public HidDevice(HidInfo info, bool readWrite = true)
    {
        Path = info.Path;
        _handle = Hid.CreateFile(info.Path, readWrite ? Hid.GENERIC_READ | Hid.GENERIC_WRITE : 0, Hid.FILE_SHARE_READ | Hid.FILE_SHARE_WRITE, IntPtr.Zero, Hid.OPEN_EXISTING,
            Hid.FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (_handle == Hid.Invalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        InputLength = info.InputLength > 0 ? info.InputLength : 64;
        OutputLength = info.OutputLength > 0 ? info.OutputLength : 64;
        FeatureLength = info.FeatureLength > 0 ? info.FeatureLength : 64;
        _readOverlapped = Hid.NewOverlapped();
        _readBuffer = Marshal.AllocHGlobal(InputLength);
    }

    internal IntPtr Handle => _handle;
    internal IntPtr ReadEvent => Hid.OverlappedEvent(_readOverlapped);

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        CancelRead();
        Hid.CloseHandle(_handle);
        if (!_abandoned) { Hid.FreeOverlapped(_readOverlapped); Marshal.FreeHGlobal(_readBuffer); }
        _handle = IntPtr.Zero;
    }

    public void Flush() { CancelRead(); Hid.HidD_FlushQueue(_handle); }

    public void Write(byte[] data, int timeoutMs = 1000)
    {
        var buffer = new byte[Math.Max(OutputLength, data.Length)];
        Array.Copy(data, buffer, data.Length);
        IntPtr overlapped = Hid.NewOverlapped(), memory = Marshal.AllocHGlobal(buffer.Length);
        try
        {
            Marshal.Copy(buffer, 0, memory, buffer.Length);
            if (!Hid.WriteFile(_handle, memory, buffer.Length, IntPtr.Zero, overlapped))
            {
                int error = Marshal.GetLastWin32Error();
                if (error != Hid.ERROR_IO_PENDING) throw new Win32Exception(error);
                if (Hid.WaitForSingleObject(Hid.OverlappedEvent(overlapped), (uint)timeoutMs) != 0)
                {
                    Hid.CancelIoEx(_handle, overlapped);
                    if (Hid.WaitForSingleObject(Hid.OverlappedEvent(overlapped), 1000) != 0) { memory = IntPtr.Zero; overlapped = IntPtr.Zero; }
                    throw new TimeoutException();
                }
            }
            if (!Hid.GetOverlappedResult(_handle, overlapped, out _, true)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { if (memory != IntPtr.Zero) Marshal.FreeHGlobal(memory); if (overlapped != IntPtr.Zero) Hid.FreeOverlapped(overlapped); }
    }

    public byte[]? Read(int timeoutMs = 1000) { Hid.ReadAny([this], timeoutMs, out var data); return data; }

    public byte[]? GetFeature(byte reportId, int length, int timeoutMs = 500)
    {
        var buffer = new byte[Math.Max(length, 2)];
        buffer[0] = reportId;
        return Control(IOCTL_HID_GET_FEATURE, buffer, output: true, timeoutMs, out _) ? buffer : null;
    }
    public bool SetFeature(byte[] data, int timeoutMs = 500)
    {
        var buffer = new byte[Math.Max(FeatureLength, data.Length)];
        Array.Copy(data, buffer, data.Length);
        return Control(IOCTL_HID_SET_FEATURE, buffer, output: false, timeoutMs, out _);
    }
    public byte[]? GetInput(byte reportId, int length, int timeoutMs = 500)
    {
        var buffer = new byte[Math.Max(length, 2)];
        buffer[0] = reportId;
        return Control(IOCTL_HID_GET_INPUT_REPORT, buffer, output: true, timeoutMs, out _) ? buffer : null;
    }
    private const uint IOCTL_HID_SET_FEATURE = 0xB0191, IOCTL_HID_GET_FEATURE = 0xB0192, IOCTL_HID_GET_INPUT_REPORT = 0xB01A2;
    public byte[]? GetBatteryReport(HidBatteryField field, HidInfo info, out int received)
    {
        bool input = field.Type == BatteryReportType.Input;
        int length = input ? info.InputLength : info.FeatureLength;
        received = 0;
        if (length < 2) return null;
        var buffer = new byte[length];
        buffer[0] = field.ReportId;
        if (!Control(input ? IOCTL_HID_GET_INPUT_REPORT : IOCTL_HID_GET_FEATURE, buffer, output: true, 300, out received)) return null;
        if (field.ReportId == 0 && received < length) received++;
        return buffer;
    }
    private bool Control(uint code, byte[] buffer, bool output, int timeoutMs, out int transferred)
    {
        transferred = 0;
        if (_abandoned) throw new IOException("A cancelled read is still pending.");
        IntPtr overlapped = Hid.NewOverlapped(), memory = Marshal.AllocHGlobal(buffer.Length);
        try
        {
            Marshal.Copy(buffer, 0, memory, buffer.Length);
            if (!Hid.DeviceIoControl(_handle, code, memory, buffer.Length, memory, buffer.Length, IntPtr.Zero, overlapped))
            {
                int error = Marshal.GetLastWin32Error();
                if (error != Hid.ERROR_IO_PENDING) return false;
                if (Hid.WaitForSingleObject(Hid.OverlappedEvent(overlapped), (uint)timeoutMs) != 0)
                {
                    Hid.CancelIoEx(_handle, overlapped);
                    if (Hid.WaitForSingleObject(Hid.OverlappedEvent(overlapped), 1000) != 0) { memory = IntPtr.Zero; overlapped = IntPtr.Zero; }
                    throw new TimeoutException();
                }
            }
            if (!Hid.GetOverlappedResult(_handle, overlapped, out transferred, true)) return false;
            if (output) Marshal.Copy(memory, buffer, 0, buffer.Length);
            return true;
        }
        finally { if (memory != IntPtr.Zero) Marshal.FreeHGlobal(memory); if (overlapped != IntPtr.Zero) Hid.FreeOverlapped(overlapped); }
    }

    internal void ArmRead()
    {
        if (_abandoned) throw new IOException("A cancelled read is still pending.");
        if (_reading) return;
        Hid.ResetEvent(ReadEvent);
        if (!Hid.ReadFile(_handle, _readBuffer, InputLength, IntPtr.Zero, _readOverlapped))
        {
            int error = Marshal.GetLastWin32Error();
            if (error != Hid.ERROR_IO_PENDING) throw new Win32Exception(error);
        }
        _reading = true;
    }

    internal byte[]? CollectRead()
    {
        bool ok = Hid.GetOverlappedResult(_handle, _readOverlapped, out int done, false);
        _reading = false;
        if (!ok || done <= 0) return null;
        int skip = StripZero && Marshal.ReadByte(_readBuffer) == 0 ? 1 : 0;
        var data = new byte[done - skip];
        Marshal.Copy(_readBuffer + skip, data, 0, data.Length);
        return data;
    }

    private bool _abandoned;
    private void CancelRead()
    {
        if (!_reading) return;
        Hid.CancelIoEx(_handle, _readOverlapped);
        if (Hid.WaitForSingleObject(ReadEvent, 1000) == 0) Hid.GetOverlappedResult(_handle, _readOverlapped, out _, false);
        else _abandoned = true;
        _reading = false;
    }
}
