using EdgeBar.Core;

internal static class WeatherCwaTests
{
    private const string SampleCurrent = """
    {
      "success": "true",
      "records": {
        "Station": [
          {
            "StationName": "臺北",
            "StationId": "466920",
            "ObsTime": { "DateTime": "2026-12-20T12:00:00+08:00" },
            "GeoInfo": {
              "Coordinates": [
                { "CoordinateName": "WGS84", "StationLatitude": 25.0377, "StationLongitude": 121.5149 }
              ],
              "CountyName": "臺北市",
              "TownName": "中正區"
            },
            "WeatherElement": {
              "Weather": "多雲短暫陣雨",
              "VisibilityDescription": "11-15公里",
              "Now": { "Precipitation": 1.5 },
              "WindDirection": 45,
              "WindSpeed": 3.0,
              "AirTemperature": 21.4,
              "RelativeHumidity": 76,
              "AirPressure": 1018.5,
              "UVIndex": 2,
              "GustInfo": { "PeakGustSpeed": 6.5 }
            }
          },
          {
            "StationName": "故障站",
            "StationId": "BAD01",
            "GeoInfo": {
              "Coordinates": [
                { "CoordinateName": "WGS84", "StationLatitude": 25.0330, "StationLongitude": 121.5654 }
              ],
              "CountyName": "臺北市"
            },
            "WeatherElement": {
              "Weather": "-99",
              "AirTemperature": -99,
              "RelativeHumidity": -99
            }
          },
          {
            "StationName": "高雄",
            "StationId": "467441",
            "GeoInfo": {
              "Coordinates": [
                { "CoordinateName": "WGS84", "StationLatitude": 22.5660, "StationLongitude": 120.3157 }
              ],
              "CountyName": "高雄市"
            },
            "WeatherElement": {
              "Weather": "晴",
              "AirTemperature": 26.8,
              "RelativeHumidity": 62
            }
          }
        ]
      }
    }
    """;

    private const string SampleHourly = """
    {
      "success": "true",
      "records": {
        "Locations": [
          {
            "LocationsName": "臺灣",
            "Location": [
              {
                "LocationName": "臺北市",
                "Latitude": "25.032969",
                "Longitude": "121.565418",
                "WeatherElement": [
                  {
                    "ElementName": "溫度",
                    "Time": [
                      { "DataTime": "2026-12-20T12:00:00+08:00", "ElementValue": [ { "Temperature": "22" } ] },
                      { "DataTime": "2026-12-20T15:00:00+08:00", "ElementValue": [ { "Temperature": "19" } ] }
                    ]
                  },
                  {
                    "ElementName": "體感溫度",
                    "Time": [
                      { "DataTime": "2026-12-20T12:00:00+08:00", "ElementValue": [ { "ApparentTemperature": "23" } ] },
                      { "DataTime": "2026-12-20T15:00:00+08:00", "ElementValue": [ { "ApparentTemperature": "18" } ] }
                    ]
                  },
                  {
                    "ElementName": "相對濕度",
                    "Time": [
                      { "DataTime": "2026-12-20T12:00:00+08:00", "ElementValue": [ { "RelativeHumidity": "70" } ] },
                      { "DataTime": "2026-12-20T15:00:00+08:00", "ElementValue": [ { "RelativeHumidity": "82" } ] }
                    ]
                  },
                  {
                    "ElementName": "3小時降雨機率",
                    "Time": [
                      { "StartTime": "2026-12-20T12:00:00+08:00", "EndTime": "2026-12-20T15:00:00+08:00", "ElementValue": [ { "ProbabilityOfPrecipitation": "30" } ] }
                    ]
                  },
                  {
                    "ElementName": "天氣現象",
                    "Time": [
                      { "StartTime": "2026-12-20T12:00:00+08:00", "EndTime": "2026-12-20T15:00:00+08:00", "ElementValue": [ { "Weather": "多雲短暫陣雨", "WeatherCode": "08" } ] }
                    ]
                  },
                  {
                    "ElementName": "風速",
                    "Time": [
                      { "DataTime": "2026-12-20T12:00:00+08:00", "ElementValue": [ { "WindSpeed": "4" } ] },
                      { "DataTime": "2026-12-20T15:00:00+08:00", "ElementValue": [ { "WindSpeed": "2" } ] }
                    ]
                  },
                  {
                    "ElementName": "風向",
                    "Time": [
                      { "DataTime": "2026-12-20T12:00:00+08:00", "ElementValue": [ { "WindDirection": "東北風" } ] }
                    ]
                  },
                  {
                    "ElementName": "天氣預報綜合描述",
                    "Time": [
                      { "StartTime": "2026-12-20T12:00:00+08:00", "EndTime": "2026-12-20T15:00:00+08:00", "ElementValue": [ { "WeatherDescription": "多雲短暫陣雨，降雨機率30%，東北風" } ] }
                    ]
                  }
                ]
              }
            ]
          }
        ]
      }
    }
    """;

    private const string SampleDaily = """
    {
      "success": "true",
      "records": {
        "Locations": [
          {
            "LocationsName": "臺灣",
            "Location": [
              {
                "LocationName": "臺北市",
                "Latitude": "25.032969",
                "Longitude": "121.565418",
                "WeatherElement": [
                  {
                    "ElementName": "最高溫度",
                    "Time": [
                      { "StartTime": "2026-12-20T06:00:00+08:00", "EndTime": "2026-12-20T18:00:00+08:00", "ElementValue": [ { "MaxTemperature": "23" } ] },
                      { "StartTime": "2026-12-20T18:00:00+08:00", "EndTime": "2026-12-21T06:00:00+08:00", "ElementValue": [ { "MaxTemperature": "18" } ] }
                    ]
                  },
                  {
                    "ElementName": "最低溫度",
                    "Time": [
                      { "StartTime": "2026-12-20T06:00:00+08:00", "EndTime": "2026-12-20T18:00:00+08:00", "ElementValue": [ { "MinTemperature": "17" } ] },
                      { "StartTime": "2026-12-20T18:00:00+08:00", "EndTime": "2026-12-21T06:00:00+08:00", "ElementValue": [ { "MinTemperature": "15" } ] }
                    ]
                  },
                  {
                    "ElementName": "12小時降雨機率",
                    "Time": [
                      { "StartTime": "2026-12-20T06:00:00+08:00", "EndTime": "2026-12-20T18:00:00+08:00", "ElementValue": [ { "ProbabilityOfPrecipitation": "40" } ] },
                      { "StartTime": "2026-12-20T18:00:00+08:00", "EndTime": "2026-12-21T06:00:00+08:00", "ElementValue": [ { "ProbabilityOfPrecipitation": "20" } ] }
                    ]
                  },
                  {
                    "ElementName": "天氣現象",
                    "Time": [
                      { "StartTime": "2026-12-20T06:00:00+08:00", "EndTime": "2026-12-20T18:00:00+08:00", "ElementValue": [ { "Weather": "多雲短暫陣雨", "WeatherCode": "08" } ] },
                      { "StartTime": "2026-12-20T18:00:00+08:00", "EndTime": "2026-12-21T06:00:00+08:00", "ElementValue": [ { "Weather": "多雲", "WeatherCode": "04" } ] }
                    ]
                  },
                  {
                    "ElementName": "紫外線指數",
                    "Time": [
                      { "StartTime": "2026-12-20T06:00:00+08:00", "EndTime": "2026-12-20T18:00:00+08:00", "ElementValue": [ { "UVIndex": "4" } ] }
                    ]
                  }
                ]
              }
            ]
          }
        ]
      }
    }
    """;

    private const string SampleWarnings = """
    {
      "success": "true",
      "records": {
        "dataset": {
          "location": [
            {
              "locationName": "臺北市",
              "geocode": "63",
              "hazardConditions": {
                "hazards": [
                  {
                    "info": {
                      "language": "zh-TW",
                      "phenomena": "大雨",
                      "significance": "特報"
                    },
                    "validTime": {
                      "startTime": "2026-12-20T10:00:00+08:00",
                      "endTime": "2026-12-20T22:00:00+08:00"
                    }
                  }
                ]
              }
            },
            {
              "locationName": "臺中市",
              "geocode": "66",
              "hazardConditions": {}
            }
          ]
        }
      }
    }
    """;

    private sealed class StubOpenMeteo(DateTimeOffset today) : IWeatherSource
    {
        public WeatherSourceInfo Info { get; } = new(OpenMeteoSource.Id, "Open-Meteo",
            [WeatherDomain.Current, WeatherDomain.Hourly, WeatherDomain.Daily, WeatherDomain.Air, WeatherDomain.History, WeatherDomain.Minutely]);
        public bool CanServe(City city, WeatherSettings settings) => true;
        public Task<WeatherPart?> FetchAsync(City city, WeatherSettings settings, IReadOnlyCollection<WeatherDomain> need, CancellationToken token)
        {
            string todayKey = WeatherClock.DateKey(today.Date);
            string day8Key = WeatherClock.DateKey(today.Date.AddDays(8));
            return Task.FromResult<WeatherPart?>(new WeatherPart
            {
                TimeZone = "Asia/Taipei",
                Current = new CurrentPart { Temperature = 99.0, CloudPercent = 65 },
                Air = new AirPart { Aqi = 42, Pm25 = 12, Standard = "us_aqi" },
                Days =
                [
                    new DayPoint { Date = todayKey, HighC = 99, Sunrise = "06:34", Sunset = "17:08" },
                    new DayPoint { Date = day8Key, HighC = 24, LowC = 17, Code = 1 }
                ]
            });
        }
    }

    public static async Task Run(Action<string, bool> check)
    {
        // 1. Taiwan geo detection & county resolution
        var taipei = new City("大安區 · 臺北市 · 臺灣", 25.0330, 121.5654) { CountryCode = "TW" };
        var taichung = new City("台中市 · 台湾", 24.1477, 120.6736);
        var englishTaipei = new City("Taipei, Taiwan", 25.0330, 121.5654);
        var coordOnly = new City("當前位置", 25.0330, 121.5654);
        var tokyo = new City("Tokyo · Japan", 35.6762, 139.6503) { CountryCode = "JP" };
        var seattle = new City("Seattle · Washington · US", 47.6062, -122.3321) { CountryCode = "US" };
        var beijing = new City("北京市 · 中国", 39.9042, 116.4074) { CountryCode = "CN" };

        check("CWA InTaiwan matches TW code, Traditional, Simplified, English, and coords",
            CwaSource.InTaiwan(taipei) && CwaSource.InTaiwan(taichung)
            && CwaSource.InTaiwan(englishTaipei) && CwaSource.InTaiwan(coordOnly)
            && !CwaSource.InTaiwan(tokyo) && !CwaSource.InTaiwan(seattle) && !CwaSource.InTaiwan(beijing));

        check("CWA ResolveCounty normalizes aliases and falls back to centroid",
            CwaSource.ResolveCounty(taipei) == "臺北市"
            && CwaSource.ResolveCounty(taichung) == "臺中市"
            && CwaSource.ResolveCounty(englishTaipei) == "臺北市"
            && CwaSource.ResolveCounty(coordOnly) == "臺北市"
            && CwaSource.ResolveCounty(tokyo) is null);

        // 2. O-A0003-001 Current Observation parser (nearest valid station, skips -99 sentinel)
        var current = CwaSource.ParseCurrent(SampleCurrent, taipei, "臺北市");
        check("CWA ParseCurrent picks nearest valid station and skips -99 sentinel",
            current is not null
            && Math.Abs(current.Temperature!.Value - 21.4) < 0.01
            && current.Humidity == 76
            && Math.Abs(current.PressureHpa!.Value - 1018.5) < 0.01
            && Math.Abs(current.WindKmh!.Value - 10.8) < 0.01
            && Math.Abs(current.WindGustKmh!.Value - 23.4) < 0.01
            && Math.Abs(current.PrecipMm!.Value - 1.5) < 0.01
            && Math.Abs(current.Uv!.Value - 2.0) < 0.01
            && Math.Abs(current.VisibilityKm!.Value - 13.0) < 0.01
            && current.Code == 80);

        // 3. F-D0047-089 Hourly Forecast parser (3h -> 1h interpolation + Traditional Chinese wind direction)
        var hourly = CwaSource.ParseHourly(SampleHourly, taipei, "臺北市");
        check("CWA ParseHourly expands 3-hour slots smoothly and parses Traditional wind direction",
            hourly is { Hours.Count: >= 4 } hr
            && hr.Hours[0].Time == "2026-12-20T12:00"
            && Math.Abs(hr.Hours[0].Temperature!.Value - 22.0) < 0.01
            && Math.Abs(hr.Hours[1].Temperature!.Value - 21.0) < 0.01
            && Math.Abs(hr.Hours[2].Temperature!.Value - 20.0) < 0.01
            && Math.Abs(hr.Hours[3].Temperature!.Value - 19.0) < 0.01
            && hr.Hours[0].RainProb == 30
            && hr.Hours[1].RainProb == 30
            && hr.Hours[0].Code == 80
            && hr.Hours[0].WindDirDeg is { } wd && Math.Abs(wd - 45.0) < 0.1
            && hr.Summary is { Length: > 0 });

        // 4. F-D0047-091 Daily Forecast parser (day/night merge)
        var daily = CwaSource.ParseDaily(SampleDaily, taipei, "臺北市");
        check("CWA ParseDaily merges daytime and nighttime 12-hour slots",
            daily is { Count: 1 } ds
            && ds[0].Date == "2026-12-20"
            && Math.Abs(ds[0].HighC!.Value - 23.0) < 0.01
            && Math.Abs(ds[0].LowC!.Value - 15.0) < 0.01
            && ds[0].RainProb == 40
            && ds[0].NightRainProb == 20
            && ds[0].Code == 80
            && ds[0].NightCode == 2
            && Math.Abs(ds[0].UvMax!.Value - 4.0) < 0.01);

        // 5. W-C0033-001 Warnings parser + authentic Taiwanese title preserved in WeatherText.WarningName
        var taipeiWarnings = CwaSource.ParseWarnings(SampleWarnings, "臺北市");
        var taichungWarnings = CwaSource.ParseWarnings(SampleWarnings, "臺中市");
        check("CWA ParseWarnings preserves authentic Taiwanese hazard title and handles empty conditions",
            taipeiWarnings is { Count: 1 } tw
            && tw[0].Title == "大雨特報"
            && WeatherText.WarningName(tw[0]) == "大雨特報"
            && WeatherText.Tone(tw[0]) == WarningTone.Yellow
            && taichungWarnings is { Count: 0 });

        // 6. Routing & Aggregator merge (CWA primary + Open-Meteo backfill, never overwriting CWA data)
        var noKey = new WeatherSettings();
        var withKey = new WeatherSettings { CwaApiKey = "CWA-TEST-KEY" };
        check("CWA Owner routing requires API key and Taiwan location",
            WeatherSources.Owner(WeatherDomain.Current, taipei, noKey, OpenMeteoSource.Id)?.Info.Id == OpenMeteoSource.Id
            && WeatherSources.Owner(WeatherDomain.Current, taipei, withKey, OpenMeteoSource.Id)?.Info.Id == CwaSource.Id
            && WeatherSources.Owner(WeatherDomain.Hourly, taipei, withKey, OpenMeteoSource.Id)?.Info.Id == CwaSource.Id
            && WeatherSources.Owner(WeatherDomain.Daily, taipei, withKey, OpenMeteoSource.Id)?.Info.Id == CwaSource.Id
            && WeatherSources.Owner(WeatherDomain.Warning, taipei, withKey, OpenMeteoSource.Id)?.Info.Id == CwaSource.Id
            && WeatherSources.Owner(WeatherDomain.Air, taipei, withKey, OpenMeteoSource.Id)?.Info.Id == OpenMeteoSource.Id
            && WeatherSources.Owner(WeatherDomain.Current, tokyo, withKey, OpenMeteoSource.Id)?.Info.Id == OpenMeteoSource.Id);

        var prevGet = CwaSource.Get;
        var prevSource = WeatherSources.All[0];
        var fixedNow = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.FromHours(8));
        var fixedClock = new FixedTimeProvider(fixedNow);
        int cwaHits = 0;
        try
        {
            using var fresh = WeatherCache.Fresh();
            CwaSource.NotifyKeyChanged();
            CwaSource.Get = (url, _) =>
            {
                cwaHits++;
                string body = url.Contains("O-A0003-001") ? SampleCurrent
                    : url.Contains("F-D0047-089") ? SampleHourly
                    : url.Contains("F-D0047-091") ? SampleDaily
                    : SampleWarnings;
                return Task.FromResult(new HttpResult(body, 200));
            };
            WeatherSources.All[0] = new StubOpenMeteo(fixedNow);

            var snap = await WeatherAggregator.FetchAsync(taipei, withKey, WeatherSettings.AutoSource, CancellationToken.None, null, fixedClock);
            var todayDay = snap.Days.FirstOrDefault(d => d.Date == "2026-12-20");
            var day8 = snap.Days.FirstOrDefault(d => d.Date == "2026-12-28");

            check("CWA Aggregator keeps CWA temp/forecast/warnings and backfills Open-Meteo sunrise/air/day8",
                cwaHits >= 4
                && snap.Current.Temperature is { } t && Math.Abs(t - 21.4) < 0.01
                && snap.Current.CloudPercent is { } cl && Math.Abs(cl - 65.0) < 0.01
                && snap.Air?.Aqi == 42
                && snap.Warnings.Length == 1 && snap.Warnings[0].Title == "大雨特報"
                && todayDay is { HighC: 23, Sunrise: "06:34", Sunset: "17:08" }
                && day8 is { HighC: 24, LowC: 17 });
        }
        finally
        {
            CwaSource.Get = prevGet;
            WeatherSources.All[0] = prevSource;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }
}
