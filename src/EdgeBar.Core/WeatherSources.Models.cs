using System.Text.Json.Serialization;
using EdgeBar.Core;

namespace EdgeBar.Core;

public sealed class MinutePoint
{
    public string Time { get; set; } = "";
    public double? Precip { get; set; }
    public int SpanMinutes { get; set; }
    public string? PrecipType { get; set; }
}

public sealed class WarningItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string Level { get; set; } = "";
    public string Type { get; set; } = "";
    public string Instruction { get; set; } = "";
    public string Sender { get; set; } = "";
    public DateTimeOffset? IssuedAt { get; set; }
    public DateTimeOffset? EffectiveAt { get; set; }
    public DateTimeOffset? ExpireTime { get; set; }
    public string[]? SupersedesIds { get; set; }
}

public sealed class IndexItem
{
    public string Type { get; set; } = "";
    public string Name { get; set; } = "";
    public string Level { get; set; } = "";
    public string Category { get; set; } = "";
    public string Text { get; set; } = "";
}

public sealed class CurrentPart
{
    public CurrentPart Copy() => (CurrentPart)MemberwiseClone();
    public DateTimeOffset? ObservedAt;
    public double? Temperature;
    public double? FeelsLike;
    public int? Humidity;
    public double? WindKmh;
    public double? WindGustKmh;
    public double? WindDirDeg;
    public string? WindDir;
    public double? PressureHpa;
    public double? VisibilityKm;
    public double? DewPointC;
    public double? Uv;
    public double? CloudPercent;
    public double? PrecipMm;
    public int? Code;
    public bool? IsDay;
    public int? WindScale;
    public double? PrecipRateMmH;
    public string? PrecipType;
    public string? Condition;
}

public sealed class AirPart
{
    public int? Aqi { get; set; }
    public int? AqiGlobal { get; set; }
    public int? Pm25 { get; set; }
    public int? Pm10 { get; set; }
    public int? Level { get; set; }
    public string? Text { get; set; }
    public string? Standard { get; set; }
    public string? Primary { get; set; }
    public string? PrimaryName { get; set; }
    public string? HealthEffect { get; set; }
    public string? HealthGeneral { get; set; }
    public string? HealthSensitive { get; set; }
    public Dictionary<string, double> Pollutants { get; set; } = [];
    public Dictionary<string, int> HourAqi { get; set; } = [];
    [JsonIgnore] public bool HasData => Aqi is not null || Pm25 is not null || Pm10 is not null || Pollutants.Count > 0 || HourAqi.Count > 0;
}

public sealed class HourPoint
{
    public bool HasData() => Temperature.HasValue || FeelsLike.HasValue || Humidity.HasValue || Code.HasValue
        || RainProb.HasValue || PrecipMm.HasValue || WindKmh.HasValue || WindGustKmh.HasValue || WindDirDeg.HasValue
        || PressureHpa.HasValue || Uv.HasValue || DewPointC.HasValue || CloudPercent.HasValue || VisibilityKm.HasValue || Aqi.HasValue;
    public string Time { get; set; } = "";
    public double? Temperature { get; set; }
    public double? FeelsLike { get; set; }
    public int? Humidity { get; set; }
    public int? Code { get; set; }
    public int? RainProb { get; set; }
    public double? PrecipMm { get; set; }
    public double? WindKmh { get; set; }
    public double? WindGustKmh { get; set; }
    public double? WindDirDeg { get; set; }
    public double? PressureHpa { get; set; }
    public double? Uv { get; set; }
    public double? DewPointC { get; set; }
    public double? CloudPercent { get; set; }
    public double? VisibilityKm { get; set; }
    public int? Aqi { get; set; }
    public DateTimeOffset? ObservedAt { get; set; }
}

public sealed class DayPoint
{
    public string Date = "";
    public int? Code;
    public string? Condition;
    public double? HighC;
    public double? LowC;
    public double? FeelsHighC;
    public double? FeelsLowC;
    public string? Sunrise;
    public string? Sunset;
    public int? RainProb;
    public double? PrecipMm;
    public double? UvMax;
    public double? WindMaxKmh;
    public double? GustMaxKmh;
    public double? WindDirDeg;
    public string? WindDir;
    public int? Humidity;
    public double? PressureHpa;
    public string? MoonPhase;
    public string? Moonrise;
    public string? Moonset;
    public string? SolarNoon;
    public string? MoonTransit;
    public double? AvgTempC;
    public int? Aqi;
    public double? CloudPercent;
    public int? NightCode;
    public string? NightCondition;
    public int? NightHumidity;
    public double? NightWindMaxKmh;
    public double? NightGustMaxKmh;
    public double? NightWindDirDeg;
    public string? NightWindDir;
    public double? NightPrecipMm;
    public int? NightRainProb;
    public double? NightCloudPercent;
}

public sealed class WeatherPart
{
    public CurrentPart? Current { get; set; }
    public AirPart? Air { get; set; }
    public List<HourPoint>? Hours { get; set; }
    public List<DayPoint>? Days { get; set; }
    public List<MinutePoint>? Minutes { get; set; }
    public string? MinuteSummary { get; set; }
    public List<WarningItem>? Warnings { get; set; }
    public List<IndexItem>? Indices { get; set; }
    public string? TimeZone { get; set; }
    public string? Summary { get; set; }
    public Dictionary<WeatherDomain, string>? Credits { get; set; }
}

public sealed class WeatherSnapshot
{
    public string Name {get;set;}=""; public DateTimeOffset FetchedAt {get;set;} public string Today {get;set;}="";
    public string CityKey {get;set;}="";
    public int UtcOffsetMinutes {get;set;} = int.MinValue;
    public string TimeZoneId {get;set;}="";

    public CurrentPart Current {get;set;} = new();
    public AirPart? Air {get;set;}
    public HourPoint[] Hours {get;set;}=[];
    public HourPoint[] Earlier {get;set;}=[];
    public DayPoint[] Days {get;set;}=[];
    public MinutePoint[] Minutes {get;set;}=[];
    public string MinuteSummary {get;set;}="";
    public string Summary {get;set;}="";
    public WarningItem[] Warnings {get;set;}=[];
    public IndexItem[] Indices {get;set;}=[];
    public Dictionary<string,string> Sources {get;set;}=[];

    [JsonIgnore] public double? Temperature => Current.Temperature;
    [JsonIgnore] public double? FeelsLike => Current.FeelsLike ?? Current.Temperature;
    [JsonIgnore] public int? HumidityPercent => Current.Humidity;
    [JsonIgnore] public double? WindKmh => Current.WindKmh;
    [JsonIgnore] public double? WindGustKmh => Current.WindGustKmh;
    [JsonIgnore] public double? WindDirectionDeg => Current.WindDirDeg;
    [JsonIgnore] public string WindDirection => Current.WindDir ?? "";
    [JsonIgnore] public double? PressureHpa => Current.PressureHpa;
    [JsonIgnore] public double? VisibilityKm => Current.VisibilityKm;
    [JsonIgnore] public double? DewPointC => Current.DewPointC;
    [JsonIgnore] public double? UvIndex => Current.Uv;
    [JsonIgnore] public double? CloudPercent => Current.CloudPercent;
    [JsonIgnore] public double? PrecipitationMm => Current.PrecipMm;
    [JsonIgnore] public int? WindScale => Current.WindScale;
    [JsonIgnore] public double? PrecipRateMmH => Current.PrecipRateMmH;
    [JsonIgnore] public string PrecipType => Current.PrecipType ?? "";
    [JsonIgnore] public int? WeatherCode => Current.Code;
    [JsonIgnore] public bool IsDay => Current.IsDay ?? true;

    [JsonIgnore] public int? Aqi => Air?.Aqi;
    [JsonIgnore] public int? AqiGlobal => Air?.AqiGlobal;
    [JsonIgnore] public int? Pm25 => Air?.Pm25;
    [JsonIgnore] public int? Pm10 => Air?.Pm10;
    [JsonIgnore] public int? AqiLevel => Air?.Level;
    [JsonIgnore] public string AqiText => Air?.Text ?? "";
    [JsonIgnore] public string AqiStandard => Air?.Standard ?? "";
    [JsonIgnore] public string AirPrimary => Air?.PrimaryName ?? Air?.Primary ?? "";
    [JsonIgnore] public string AirEffect => Air?.HealthEffect ?? "";
    [JsonIgnore] public string AirAdvice => Air?.HealthGeneral ?? "";
    [JsonIgnore] public string AirAdviceSensitive => Air?.HealthSensitive ?? "";

    public WeatherSnapshot ShallowCopy() => (WeatherSnapshot)MemberwiseClone();
}
