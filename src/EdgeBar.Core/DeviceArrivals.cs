namespace EdgeBar.Core;

public enum DeviceEventKind { Connected, Charged, Warning, Low }
public sealed record DeviceEvent(DeviceEventKind Kind, DeviceBattery Device);

public sealed class DeviceArrivals
{
    public const int ChargedPercent = 80;
    public static readonly TimeSpan Rejoin = TimeSpan.FromSeconds(5);

    private readonly Dictionary<string, int?> _charge = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _left = new(StringComparer.Ordinal);
    private bool _primed;

    public IReadOnlyList<DeviceEvent> Observe(IReadOnlyList<DeviceBattery> devices, bool settled, DateTimeOffset now, int warning, int low)
    {
        if (!settled) { _primed = false; _charge.Clear(); _left.Clear(); return []; }
        var events = new List<DeviceEvent>();
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var device in devices)
        {
            if (device.Earlier || !present.Add(device.Key)) continue;
            int? lowest = device.Lowest;
            if (_charge.TryGetValue(device.Key, out var before))
            {
                bool charging = Charging(device);
                if (charging && lowest >= ChargedPercent && before < ChargedPercent) events.Add(new(DeviceEventKind.Charged, device));
                else if (!charging && lowest <= low && before > low) events.Add(new(DeviceEventKind.Low, device));
                else if (!charging && lowest <= warning && before > warning) events.Add(new(DeviceEventKind.Warning, device));
            }
            else if (_primed && !(_left.TryGetValue(device.Key, out var left) && now - left < Rejoin))
                events.Add(new(DeviceEventKind.Connected, device));
            _charge[device.Key] = lowest ?? before;
        }
        foreach (var key in _charge.Keys.Where(key => !present.Contains(key)).ToList()) { _charge.Remove(key); _left[key] = now; }
        foreach (var key in _left.Where(pair => now - pair.Value >= Rejoin).Select(pair => pair.Key).ToList()) _left.Remove(key);
        _primed = true;
        return events;
    }

    private static bool Charging(DeviceBattery device) => device.Charging || device.Parts.Any(part => part.Part != BatteryPart.Case && part.Charging);
}
