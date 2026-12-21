using System.Runtime.InteropServices;
using System.Windows.Threading;
using EdgeBar.Core;
using Windows.Gaming.Input;

namespace EdgeBar.Native;

internal sealed class GamingBatteries(Dispatcher dispatcher, Action<DeviceSource, IReadOnlyList<DeviceBattery>> report) : IDeviceSource
{
    private DispatcherTimer? _poll;
    private bool _running, _reading, _rerun, _rerunAtOnce;
    private Dictionary<string, DeviceBattery> _shown = [];
    private int _generation;
    public bool Listed => true;

    public void Start(DeviceDemand demand)
    {
        if (demand != DeviceDemand.Watch) { Stop(); return; }
        if (_running) return;
        _running = true;
        try
        {
            RawGameController.RawGameControllerAdded += Changed;
            RawGameController.RawGameControllerRemoved += Changed;
        }
        catch { }
        _poll ??= DevicePolling.Ask.Timer(dispatcher, () => Read(atOnce: false));
        _poll.Start();
        Read(atOnce: true);
    }

    public void Stop()
    {
        if (!_running) return;
        _generation++;
        _running = false;
        _reading = false;
        _rerun = _rerunAtOnce = false;
        _shown = [];
        try
        {
            RawGameController.RawGameControllerAdded -= Changed;
            RawGameController.RawGameControllerRemoved -= Changed;
        }
        catch { }
        _poll?.Stop();
        report(DeviceSource.Gaming, []);
    }

    public void Refresh() { if (_running) Read(atOnce: false); }
    public void ReadNow(bool woke) { if (_running) Read(atOnce: woke); }
    private void Changed(object? sender, RawGameController controller) => dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (_running) Read(atOnce: true); });

    private void Read(bool atOnce)
    {
        if (!_running) return;
        if (_reading) { _rerun = true; _rerunAtOnce |= atOnce; return; }
        _reading = true;
        int generation = _generation;
        var shown = _shown;
        _ = Task.Run(() =>
        {
            var devices = ReadBackground(shown, atOnce);
            dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                _reading = false;
                if (generation != _generation || !_running) return;
                _shown = devices.GroupBy(device => device.Key).ToDictionary(group => group.Key, group => group.First());
                report(DeviceSource.Gaming, devices);
                if (_rerun) { bool again = _rerunAtOnce; _rerun = _rerunAtOnce = false; Read(again); }
            });
        });
    }

    private static List<DeviceBattery> ReadBackground(IReadOnlyDictionary<string, DeviceBattery> shown, bool atOnce)
    {
        var devices = new List<DeviceBattery>();
        bool any = false;
        try
        {
            foreach (var controller in RawGameController.RawGameControllers)
            {
                any = true;
                if (!controller.IsWireless) continue;
                string key = "gip:" + (controller.NonRoamableId ?? Devices.Hardware(controller.HardwareVendorId, controller.HardwareProductId));
                if (shown.TryGetValue(key, out var standing))
                {
                    string? pad = DeviceUse.PadWith(controller.HardwareVendorId, controller.HardwareProductId);
                    if (atOnce) DeviceUse.Asked(pad, InputFrom.Pad, "gaming");
                    else if (!DeviceUse.Due(pad, InputFrom.Pad, "gaming")) { devices.Add(standing); continue; }
                }
                var battery = controller.TryGetBatteryReport();
                if (battery is null || battery.Status == Windows.System.Power.BatteryStatus.NotPresent) continue;
                int vendor = controller.HardwareVendorId, product = controller.HardwareProductId;
                int? left = battery.RemainingCapacityInMilliwattHours, capacity = battery.FullChargeCapacityInMilliwattHours;
                bool xbox360 = vendor == Flydigi.MicrosoftVendor && product == Flydigi.Xbox360Product && left == 1000 && capacity == 1000;
                bool placeholder = Flydigi.WindowsPlaceholder(vendor, product, xbox360 ? HidName(vendor, product) : null, left, capacity);
                if (placeholder && Flydigi.ReadOverHid(vendor, product)) continue;
                int? percent = !placeholder && left is { } remaining && capacity is { } full && full > 0
                    ? Devices.Clamp((int)Math.Round(remaining * 100.0 / full)) : null;
                string hardware = Devices.Hardware(controller.HardwareVendorId, controller.HardwareProductId);
                string name = controller.DisplayName is { Length: > 0 } display ? display : Loc.S("gamingbatteries.game_controller");
                devices.Add(new DeviceBattery(key, name, DeviceKind.Controller, DeviceSource.Gaming, percent)
                {
                    Charging = battery.Status == Windows.System.Power.BatteryStatus.Charging, Hardware = hardware
                });
            }
        }
        catch { }
        string receiver = Devices.Hardware(XInputBattery.Microsoft, XInputBattery.Receiver360);
        if (any && !devices.Any(device => device.Hardware == receiver))
            try { devices.AddRange(XInput.Receiver360(receiver)); } catch { }
        return devices;
    }

    private static readonly Dictionary<string, string> HidNames = new(StringComparer.OrdinalIgnoreCase);
    private static string? HidName(int vendor, int product)
    {
        var names = new List<string>();
        try
        {
            foreach (var path in Hid.Paths())
            {
                if (Hid.IsBluetooth(path) || Hid.Ids(path) != (vendor, product)) continue;
                if (HidNames.TryGetValue(path, out var name)) names.Add(name);
                else if (Hid.Query(path)?.ProductName is { Length: > 0 } read) names.Add(HidNames[path] = read);
            }
        }
        catch { }
        return names.Count > 0 ? string.Join(" | ", names) : null;
    }

    private static class XInput
    {
        private const uint Success = 0;
        private const byte GamepadBattery = 0x00;

        [StructLayout(LayoutKind.Sequential)]
        private struct CapabilitiesEx
        {
            public byte Type, SubType;
            public ushort Flags;
            public ushort Buttons;
            public byte LeftTrigger, RightTrigger;
            public short LeftX, LeftY, RightX, RightY;
            public ushort LeftMotor, RightMotor;
            public ushort VendorId, ProductId, ProductVersion, Unknown1;
            public uint Unknown2;
        }
        [StructLayout(LayoutKind.Sequential)] private struct BatteryInformation { public byte Type, Level; }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate uint GetCapabilitiesEx(uint reserved, uint user, uint flags, out CapabilitiesEx capabilities);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate uint GetBatteryInformation(uint user, byte type, out BatteryInformation information);
        [DllImport("kernel32.dll")] private static extern IntPtr GetProcAddress(IntPtr module, IntPtr ordinal);

        private static readonly Lazy<(GetCapabilitiesEx Capabilities, GetBatteryInformation Battery)?> Api = new(() =>
        {
            if (!NativeLibrary.TryLoad("xinput1_4.dll", typeof(XInput).Assembly, DllImportSearchPath.System32, out var library)) return null;
            IntPtr capabilities = GetProcAddress(library, 108);
            if (capabilities == IntPtr.Zero || !NativeLibrary.TryGetExport(library, "XInputGetBatteryInformation", out var battery)) return null;
            return (Marshal.GetDelegateForFunctionPointer<GetCapabilitiesEx>(capabilities), Marshal.GetDelegateForFunctionPointer<GetBatteryInformation>(battery));
        });

        public static IEnumerable<DeviceBattery> Receiver360(string hardware)
        {
            if (Api.Value is not { } api) yield break;
            for (uint slot = 0; slot < 4; slot++)
            {
                if (api.Capabilities(1, slot, 0, out var capabilities) != Success || !XInputBattery.Receiver360Slot(capabilities.ProductId, capabilities.Flags)) continue;
                if (api.Battery(slot, GamepadBattery, out var information) != Success || XInputBattery.Battery(information.Type, information.Level) is not { } read) continue;
                yield return new DeviceBattery($"xinput:{hardware}:{slot}", Loc.S("gamingbatteries.xbox_360_wireless_controller"), DeviceKind.Controller,
                    DeviceSource.Gaming, read.Percent) { Charging = read.Charging, Accuracy = read.Accuracy, Hardware = hardware };
            }
        }
    }

    public void Dispose() => Stop();
}
