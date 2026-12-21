namespace EdgeBar.Core;

public enum BridgeReading { Temperature, Power }

public sealed record BridgeSensor(string Device, string Label, BridgeReading Kind, double Value);

public static class MonitorBridges
{
    private static readonly string[] Temperatures = ["CPU Package", "CPU (Tctl/Tdie)", "Core (Tctl/Tdie)", "CPU Die (average)", "Core (Tctl)", "CPU (Tctl)", "Core Max", "Core Average"];
    private static readonly string[] Powers = ["CPU Package Power", "CPU Package", "Package", "CPU PPT"];

    public static (double? Celsius, double? Watts) Cpu(IEnumerable<BridgeSensor> sensors)
    {
        var cpu = sensors.Where(sensor => IsCpu(sensor.Device) && double.IsFinite(sensor.Value)).ToList();
        double? Pick(BridgeReading kind, string[] labels, Func<double, bool> plausible)
        {
            foreach (var label in labels)
                foreach (var sensor in cpu)
                    if (sensor.Kind == kind && sensor.Label.Equals(label, StringComparison.OrdinalIgnoreCase) && plausible(sensor.Value)) return sensor.Value;
            return null;
        }
        return (Pick(BridgeReading.Temperature, Temperatures, celsius => celsius > 0 && EdgeBar.Core.Temperatures.Plausible(celsius) is not null),
            Pick(BridgeReading.Power, Powers, PowerResolver.Plausible));
    }

    private static bool IsCpu(string device) => device.StartsWith("CPU [", StringComparison.OrdinalIgnoreCase)
        || device.StartsWith("/intelcpu/", StringComparison.OrdinalIgnoreCase) || device.StartsWith("/amdcpu/", StringComparison.OrdinalIgnoreCase);
}
