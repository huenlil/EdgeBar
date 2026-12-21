using System.Text.Json;

namespace EdgeBar.Core;

public enum GuardedReading { DriveTemperature, CpuTemperature, GpuTemperature, PowerMeter, GpuDriver }

public sealed record GuardedDevice(GuardedReading Reading, string Device, string Name);

public sealed record SensorStop(GuardedReading Reading, string Device, string Name, int Method, DateTimeOffset At);

public static class SensorStops
{
    public const string StopsFile = "sensor-stops.json", PendingFile = "sensor-pending.json";
    public const int StuckSeconds = 10;
    public const int MarkedReadings = 20;

    public static int Method(GuardedReading reading) => reading switch
    {
        GuardedReading.DriveTemperature => 1,
        GuardedReading.CpuTemperature => 1,
        GuardedReading.GpuTemperature => 1,
        _ => 1
    };

    public static bool AlwaysMarked(GuardedReading reading) => reading == GuardedReading.DriveTemperature;

    public static bool Applies(SensorStop stop, GuardedReading reading, string device) =>
        stop.Reading == reading && stop.Device == device && stop.Method == Method(reading);

    public static List<SensorStop> With(IEnumerable<SensorStop> stops, GuardedDevice device, int method, DateTimeOffset at) =>
        [.. stops.Where(stop => stop.Reading != device.Reading || stop.Device != device.Device), new SensorStop(device.Reading, device.Device, device.Name, method, at)];

    public static List<SensorStop> Current(IEnumerable<SensorStop> stops) => [.. stops.Where(stop => stop.Method == Method(stop.Reading))];

    public static string Notice(SensorStop stop) => stop.Reading switch
    {
        GuardedReading.CpuTemperature => Loc.S("sensorstops.stopped_reading_the_cpu_temperature_the"),
        GuardedReading.PowerMeter => Loc.S("sensorstops.stopped_reading_the_power_meter_and"),
        GuardedReading.GpuDriver => Loc.S("sensorstops.stopped_reading_the_usage_and_power", stop.Name),
        _ => Loc.S("sensorstops.stopped_reading_the_temperature_of_the", stop.Name)
    };

    private sealed record Pending(GuardedReading Reading, string Device, string Name, int Method);
    private static readonly JsonSerializerOptions Options = new() { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public static string Serialize(IEnumerable<SensorStop> stops) => JsonSerializer.Serialize(stops.ToList(), Options);
    public static List<SensorStop> Parse(string json)
    {
        try { return [.. (JsonSerializer.Deserialize<List<SensorStop>>(json, Options) ?? []).Where(stop => stop is { Device: not null, Name: not null })]; }
        catch (JsonException) { return []; }
    }

    public static string SerializePending(IEnumerable<GuardedDevice> asking) =>
        JsonSerializer.Serialize(asking.Select(device => new Pending(device.Reading, device.Device, device.Name, Method(device.Reading))).ToList(), Options);
    public static List<SensorStop> ParsePending(string json, DateTimeOffset at)
    {
        try
        {
            return [.. (JsonSerializer.Deserialize<List<Pending>>(json, Options) ?? []).Where(pending => pending is { Device: not null, Name: not null })
                .Select(pending => new SensorStop(pending.Reading, pending.Device, pending.Name, pending.Method, at))];
        }
        catch (JsonException) { return []; }
    }
}
