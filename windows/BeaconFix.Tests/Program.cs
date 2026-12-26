using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BeaconFix.Core;

namespace BeaconFix.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;
    private const long Hour = 3_600_000L;

    private static void Main()
    {
        WmoCodes();
        ShapeOpenMeteo();
        NowIndex();
        HourlyStrip();
        DailySummary();
        Frost();
        FreezeWindowAnalysis();
        UvVisAqi();
        AirQualityPollen();
        LocationGuard();
        NearestPlace();
        AlertNotifications();
        OpenMeteoUrl();
        NowcastMaths();
        SnapshotBuild();
        SpectraNodeOfflineWeather();
        WifiLocatorParsingAndOverlap();
        WidgetViewCycleAndSettings();
        SnapshotExtendedFields();
        TaskbarWidgetLayoutTests();
        PlaceNameFormatterTests();
        FullscreenDetectionTests();

        Console.WriteLine();
        Console.WriteLine($"{_passed} passed, {_failed} failed");
        Environment.Exit(_failed == 0 ? 0 : 1);
    }

    private static void Check(bool condition, string what)
    {
        if (condition) { _passed++; return; }
        _failed++;
        Console.Error.WriteLine("FAIL: " + what);
    }

    private static void Equal<T>(T expected, T actual, string what)
        => Check(EqualityComparer<T>.Default.Equals(expected, actual), $"{what}: expected {expected}, got {actual}");

    private static void Near(double expected, double actual, string what, double tolerance = 1e-6)
        => Check(Math.Abs(expected - actual) <= tolerance, $"{what}: expected {expected}, got {actual}");

    private static double K(double c) => c + 273.15;

    private static void WmoCodes()
    {
        Equal("weather-clear", Conditions.WmoInfo(0, true)!.Icon, "clear day");
        Equal("weather-clear-night", Conditions.WmoInfo(0, false)!.Icon, "clear night");
        Equal("weather-showers-day", Conditions.WmoInfo(63, true)!.Icon, "rain day");
        Equal(3, Conditions.WmoInfo(66, true)!.PType, "freezing rain ptype");
        Equal("Thunderstorms, hail", Conditions.WmoInfo(99, true)!.Text, "hail text");
        Check(Conditions.WmoInfo(42, true) is null, "unknown WMO code");
        Equal("Clear", Conditions.ConditionText(new ForecastStep { Code = 0, LClouds = 100 }), "WMO beats cloud heuristic");
        Equal("Overcast", Conditions.ConditionText(new ForecastStep { LClouds = 100 }), "cloud heuristic");
        Equal("weather-storm-night", Conditions.ConditionIcon(new ForecastStep { Code = 95 }, false), "storm night");
        Equal("Sunny.png", Conditions.AssetIconFile("weather-clear", "Clear", true), "day clear asset");
        Equal("Clear.png", Conditions.AssetIconFile("weather-clear-night", "Clear", false), "night clear asset");
        Equal("Partly-Cloudy.png", Conditions.AssetIconFile("weather-few-clouds", "Mostly clear", true), "day mostly clear asset");
        Equal("Mostly-Clear.png", Conditions.AssetIconFile("weather-few-clouds-night", "Mostly clear", false), "night mostly clear asset");
        Equal("Cloudy.png", Conditions.AssetIconFile("weather-many-clouds", "Overcast", true), "overcast asset");
        Equal("Shower.png", Conditions.AssetIconFile("weather-showers-scattered-day", "Light rain", true), "light rain asset");
        Equal("Rain.png", Conditions.AssetIconFile("weather-showers-day", "Rain", true), "rain asset");
        Equal("Freezing-Rain.png", Conditions.AssetIconFile("weather-freezing-rain", "Freezing rain", true), "freezing rain asset");
        Equal("Light-Snow.png", Conditions.AssetIconFile("weather-snow-scattered", "Light snow", true), "light snow asset");
        Equal("Heavy-Snow.png", Conditions.AssetIconFile("weather-snow", "Heavy snow", true), "heavy snow asset");
        Equal("Thunderstorm.png", Conditions.AssetIconFile("weather-storm", "Thunderstorms", true), "storm asset");
    }

    private static void ShapeOpenMeteo()
    {
        var t0 = new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var json = OmReply(t0, 3, new()
        {
            ["rain"] = 1.5,
            ["showers"] = 0.5,
            ["snowfall"] = 2,
        });
        var fc = ForecastShaping.ShapeOpenMeteo(json);
        Equal("open-meteo", fc.Provider, "provider");
        Equal(1, fc.StepH, "step hours");
        Equal(t0, fc.Ts[0], "first timestamp");
        Near(283.15, fc.Temp[0] ?? double.NaN, "temperature");
        Near(281.15, fc.Feels[0] ?? double.NaN, "apparent temperature");
        Near(0.002, fc.Precip[0] ?? double.NaN, "liquid precipitation");
        Near(0.002, fc.Snow[0] ?? double.NaN, "snow water equivalent");
        Near(101320, fc.Pressure[0] ?? double.NaN, "pressure");
        var p = fc.StepAt(0)!;
        Equal("W", WeatherUnits.WindDir(p.U, p.V), "wind direction");
        Near(5, p.WindMs, "wind speed");
        Equal(281.15, p.FeelsK, "feels-like");
        Equal(0d, p.Pop ?? double.NaN, "pop");
        Equal(2d, p.Uv ?? double.NaN, "uv");
    }

    private static void NowIndex()
    {
        var t0 = new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var om = ForecastShaping.ShapeOpenMeteo(OmReply(t0, 48));
        Equal(0, om.NowIndex(t0 + 20 * 60_000), "20 min into first hour");
        Equal(1, om.NowIndex(t0 + 40 * 60_000), "40 min into first hour -> next step");
        var windy = new Forecast { StepH = 3 };
        windy.Ts.AddRange([t0, t0 + 3 * Hour, t0 + 6 * Hour]);
        Equal(0, windy.NowIndex(t0 + 80 * 60_000), "3-hourly 1");
        Equal(1, windy.NowIndex(t0 + 100 * 60_000), "3-hourly 2");
    }

    private static void HourlyStrip()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var om = ForecastShaping.ShapeOpenMeteo(OmReply(now - Hour, 72));
        Equal(24, om.StepsPerDay(), "hourly steps per day");
        Equal(24, om.Hourly().Count, "next 24 hours");
        Equal(8, new Forecast { StepH = 3 }.StepsPerDay(), "3-hourly steps per day");
    }

    private static void DailySummary()
    {
        var local = DateTimeOffset.Now;
        var midnight = new DateTimeOffset(local.Year, local.Month, local.Day, 0, 0, 0, local.Offset);
        var t0 = midnight.AddDays(1).ToUnixTimeMilliseconds();
        var json = OmReply(t0, 72, new()
        {
            ["precipitation_probability"] = (Func<int, double>)(i => i == 30 ? 70 : 10),
            ["uv_index"] = (Func<int, double>)(i => i % 24 == 13 ? 5.6 : 0),
            ["temperature_2m"] = (Func<int, double>)(i => i < 24 ? 5 : i < 48 ? -1 : -4),
        });
        var fc = ForecastShaping.ShapeOpenMeteo(json);
        var days = fc.Daily(5);
        Equal(3, days.Count, "three whole days");
        Equal(70d, days[1].PopMax ?? double.NaN, "day 2 max pop");
        Near(5.6, days[0].UvMax ?? double.NaN, "day 1 max UV");
        Equal("", days[0].Frost, "day 1 frost");
        Equal("freeze", days[1].Frost, "day 2 frost");
        Equal("hard freeze", days[2].Frost, "day 3 frost");
    }

    private static void Frost()
    {
        Equal("", ForecastShaping.FrostLevel(K(3)), "3 C");
        Equal("frost", ForecastShaping.FrostLevel(K(1.5)), "1.5 C");
        Equal("freeze", ForecastShaping.FrostLevel(K(0.15)), "0.15 C (~32.3 F)");
        Equal("freeze", ForecastShaping.FrostLevel(K(0)), "0 C");
        Equal("hard freeze", ForecastShaping.FrostLevel(K(-3)), "-3 C");

        Equal(438, SunMoon.ParseClockMinutes("07:18"), "24h sunrise");
        Equal(1018, SunMoon.ParseClockMinutes("16:58"), "24h sunset");
        Equal(438, SunMoon.ParseClockMinutes("7:18 AM"), "12h sunrise AM");
        Equal(1018, SunMoon.ParseClockMinutes("4:58 PM"), "12h sunset PM");
        Equal(5, SunMoon.ParseClockMinutes("12:05 AM"), "12h midnight AM");
        Equal(750, SunMoon.ParseClockMinutes("12:30 PM"), "12h noon PM");
        Equal((int?)null, SunMoon.ParseClockMinutes("bad"), "invalid clock");

        var local = DateTimeOffset.Now;
        var at17 = new DateTimeOffset(local.Year, local.Month, local.Day, 17, 0, 0, local.Offset);
        var fc = ForecastShaping.ShapeOpenMeteo(OmReply(at17.ToUnixTimeMilliseconds(), 30, new()
        {
            ["temperature_2m"] = (Func<int, double>)(i => i <= 13 ? 8 - i * 0.7 : 5),
        }));
        var outlook = ForecastShaping.FrostOutlook(fc, at17.ToUnixTimeMilliseconds());
        Equal("freeze", outlook.Level, "frost outlook level");
        Equal("Freeze tonight", outlook.Text, "frost outlook text");
        Equal(6, DateTimeOffset.FromUnixTimeMilliseconds(outlook.At).ToLocalTime().Hour, "coldest hour");
        var warm = ForecastShaping.ShapeOpenMeteo(OmReply(at17.ToUnixTimeMilliseconds(), 30));
        Equal("", ForecastShaping.FrostOutlook(warm, at17.ToUnixTimeMilliseconds()).Level, "warm night");
    }

    private static void UvVisAqi()
    {
        Equal("Low", WeatherUnits.UvInfo(2.4).Label, "UV 2.4");
        Equal("High", WeatherUnits.UvInfo(6).Label, "UV 6");
        Equal("Extreme", WeatherUnits.UvInfo(11).Label, "UV 11");
        Equal("10+ mi", WeatherUnits.FmtVis(24000, 0), "visibility 24 km");
        Equal("2.0 mi", WeatherUnits.FmtVis(1609.344 * 2, 0), "visibility 2 miles");
        Equal("5.0 km", WeatherUnits.FmtVis(5000, 1), "visibility 5 km");
        Equal("Good", WeatherUnits.AqiInfo(50).Label, "AQI 50");
        Equal("Moderate", WeatherUnits.AqiInfo(72).Label, "AQI 72");
        Equal(2, WeatherUnits.AqiInfo(101).Rank, "AQI 101 rank");
        Equal(-1, WeatherUnits.AqiInfo(null).Rank, "AQI null");
    }

    private static void AirQualityPollen()
    {
        var us = AirQualityApi.Shape("""{"current":{"us_aqi":72,"pm2_5":7.4,"ozone":79,"grass_pollen":null,"ragweed_pollen":null}}""");
        Equal(72d, us.Aqi ?? double.NaN, "US AQI");
        Check(us.Pollen is null, "no pollen outside Europe");
        var eu = AirQualityApi.Shape("""{"current":{"us_aqi":20,"birch_pollen":12,"grass_pollen":64}}""");
        Equal("Grass", eu.Pollen?.Kind, "worst pollen type");
        Equal(64d, eu.Pollen?.Value ?? double.NaN, "pollen value");
        Equal("high", eu.Pollen?.Level, "pollen level");
    }

    private static void LocationGuard()
    {
        var now = new DateTimeOffset(2026, 10, 10, 15, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var anchor = (lat: 40.7128, lon: -74.0060, acc: 1.0, time: now - Hour);
        var farSite = new LocationFix(39.9526, -75.1652, 50000);
        Equal("keep", Locations.Decision(anchor.lat, anchor.lon, anchor.acc, anchor.time, farSite, now).Action, "keep precise fix");
        Equal("apply", Locations.Decision(anchor.lat, anchor.lon, anchor.acc, now - 7 * Hour, farSite, now).Action, "accept after trust window");
        Equal("apply", Locations.Decision(anchor.lat, anchor.lon, anchor.acc, anchor.time, new LocationFix(40.7580, -73.9855, 80), now).Action, "moved fix");
        Equal("refresh", Locations.Decision(anchor.lat, anchor.lon, anchor.acc, anchor.time, new LocationFix(40.7132, -74.0064, 30), now).Action, "same town");
        Equal("apply", Locations.Decision(anchor.lat, anchor.lon, 0, anchor.time, farSite, now).Action, "unknown accuracy has no guard");
        Equal("keep", Locations.Decision(anchor.lat, anchor.lon, anchor.acc, anchor.time, new LocationFix(39.953, -75.165, 0), now).Action, "missing accuracy is 5 km");
    }

    private static void NearestPlace()
    {
        var elements = new List<OsmPlace>
        {
            new() { Name = "Riverton", Place = "city", Lat = 40.4849, Lon = -74.1427 },
            new() { Name = "Pinebrook", Place = "town", Lat = 40.8956, Lon = -74.1848 },
            new() { Name = "Springfield", Place = "city", Lat = 40.6297, Lon = -73.9559 },
            new() { Name = "Oakdale", Place = "town", Lat = 40.8467, Lon = -73.8998 },
        };
        Equal("Springfield", Locations.PickNearestPlace(elements, 40.7128, -74.0060)?.Name, "city weighting");
        var towns = new List<OsmPlace>
        {
            new() { Name = "Near", Place = "town", Lat = 40.748, Lon = -74.0060 },
            new() { Name = "Far City", Place = "city", Lat = 40.883, Lon = -74.0060, State = "NJ" },
        };
        Equal("Near", Locations.PickNearestPlace(towns, 40.7128, -74.0060)?.Name, "near town beats far city");
        Equal("NJ", Locations.PickNearestPlace([towns[1]], 40.7128, -74.0060)?.State, "state carried");
        Check(Locations.PickNearestPlace([], 0, 0) is null, "empty places");
        Equal("New York", Locations.RegionOf("Springfield, New York"), "region");
    }

    private static void AlertNotifications()
    {
        var alerts = new List<WeatherAlert>
        {
            new() { Id = "a", Severity = "Severe" },
            new() { Id = "b", Severity = "Minor" },
            new() { Id = "c", Severity = "Extreme" },
        };
        Equal("a,c", string.Join(",", Alerts.AlertsToNotify(alerts, new Dictionary<string, long>(), 2).Select(a => a.Id)), "severity filter");
        Equal("b,c", string.Join(",", Alerts.AlertsToNotify(alerts, new Dictionary<string, long> { ["a"] = 1 }, 0).Select(a => a.Id)), "seen filter");
        Equal("critical", WeatherUnits.AlertUrgency("Severe"), "alert urgency");
        Equal("normal", WeatherUnits.AlertUrgency("Moderate"), "moderate urgency");
        var now = 10L * 86_400_000;
        var pruned = Alerts.PruneSeen(new Dictionary<string, long> { ["old"] = now - 4 * 86_400_000, ["recent"] = now - Hour }, now);
        Check(pruned.ContainsKey("recent") && !pruned.ContainsKey("old"), "seen pruning");
    }

    private static void OpenMeteoUrl()
    {
        var url = ForecastShaping.OpenMeteoUrl(40.7128, -74.0060);
        Check(url.Contains("wind_speed_unit=ms"), "wind speed unit");
        Check(url.Contains("timeformat=unixtime"), "unix time");
        foreach (var column in new[] { "temperature_2m", "apparent_temperature", "precipitation_probability", "weather_code", "uv_index", "visibility", "pressure_msl" })
            Check(url.Contains(column), "forecast column " + column);
    }

    private static void NowcastMaths()
    {
        foreach (var (lat, lon) in new[] { (40.7128, -74.0060), (-33.9, 151.2), (64.1, -21.9) })
        {
            const int z = 7;
            Near(lon, Nowcast.TileXToLon(Nowcast.LonToTileX(lon, z), z), "lon tile round-trip", 1e-9);
            Near(lat, Nowcast.TileYToLat(Nowcast.LatToTileY(lat, z), z), "lat tile round-trip", 1e-9);
        }
        Equal("N", Nowcast.Compass(0), "compass north");
        Equal("SW", Nowcast.Compass(225), "compass south-west");

        var grid = new RadarGrid { W = 4, H = 4, V = [.. Enumerable.Repeat(Nowcast.NoEcho, 16)] };
        grid.V[5] = 40;
        Near(40, Nowcast.MaxAround(grid, 1, 1, 1), "max around");
        Near(Nowcast.NoEcho, Nowcast.GridAt(grid, 9, 9), "out of bounds");
    }

    private static void SpectraNodeOfflineWeather()
    {
        const string json = """
        {
          "station": {"call":"KWN35","freq_hz":162475000,"name":"Morgantown","office":"Pittsburgh","power_w":1000,"lat":39.65,"lon":-79.95,"last_heard":"2026-10-23T15:38:34-04:00","transcripts":246},
          "home": "Morgantown",
          "current": {"place":"Morgantown","state":"West Virginia","lat":39.63,"lon":-79.95,"obs_time":"2026-10-23T15:00:00-04:00","heard":"2026-10-23T15:38:34-04:00","sky":"sunny","temp_f":63,"dewpoint_f":43,"rh_pct":48,"wind_dir":"calm","wind_mph":0,"pressure_inhg":30.32,"pressure_trend":"falling","text":"At 3 p.m. at Morgantown, it was sunny."},
          "forecast": {"zone":"WVZ509","periods":[
            {"name":"Tonight","date":"2026-10-23","night":true,"sky":"clear","temp_f_min":42,"pop_pct":5,"text":"Clear. Lows in the lower 40s."},
            {"name":"Saturday","date":"2026-10-24","night":false,"sky":"partly cloudy","temp_f_max":66,"pop_pct":20,"text":"Partly cloudy. Highs in the mid 60s."},
            {"name":"Saturday night","date":"2026-10-24","night":true,"sky":"rain","temp_f_min":48,"pop_pct":70,"text":"Rain likely. Lows in the upper 40s."}
          ]},
          "alerts": [{"event":"Frost Advisory","until":"Saturday 9 AM","text":"Frost expected late tonight.","heard":"2026-10-23T15:38:34-04:00"}],
          "synopsis": {"text":"High pressure will build across the region.","heard":"2026-10-23T15:38:34-04:00"},
          "sun": {"sunrise":"7:38","sunset":"18:29","date":"2026-10-23","heard":"2026-10-23T15:38:34-04:00"},
          "rivers": []
        }
        """;
        var nwr = SpectraNodeWeather.Parse(json, "http://station.example");
        Equal("KWN35", nwr.Station.Call, "NWR station call");
        Equal("Morgantown", nwr.Home, "NWR home");
        Equal(63, nwr.Current?.TempF, "NWR current temp");
        Equal(3, nwr.Periods.Count, "NWR periods");
        Equal(1, nwr.Alerts.Count, "NWR alert");
        Equal("7:38", nwr.Sunrise, "NWR sunrise");
        Equal("63°F", SnapshotBuilder.Build(
            BeaconState.Parse("""{"place":"Morgantown","lat":39.63,"lon":-79.95,"valid":true}"""),
            null, null, [], null,
            new DesktopSettings { Units = WeatherUnits.Imperial, WeatherSource = 2 }, null, 0, nwr)
            .Weather.Current.Temp, "NWR snapshot temp");
        var offline = SnapshotBuilder.Build(
            BeaconState.Parse("""{"place":"Morgantown","lat":39.63,"lon":-79.95,"valid":true}"""),
            null, null, [], null,
            new DesktopSettings { Units = WeatherUnits.Imperial, WeatherSource = 2 }, null, 0, nwr);
        Check(offline.Weather.Offline, "snapshot is offline");
        Equal("KWN35 162.475 MHz", offline.Weather.NwrStation, "NWR station label");
        Check(offline.Weather.Daily.Count >= 2, "NWR daily periods");
        Check(offline.Weather.Alerts.Count == 1, "NWR alerts in snapshot");

        var online = ForecastShaping.ShapeOpenMeteo(OmReply(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Hour, 48));
        var dual = SnapshotBuilder.Build(
            BeaconState.Parse("""{"place":"Morgantown","lat":39.63,"lon":-79.95,"valid":true}"""),
            online, null, [], null,
            new DesktopSettings { Units = WeatherUnits.Imperial }, null, 0, nwr);
        Equal(2, dual.Weather.Sources.Count, "internet and radio sources are both shown");
        Check(dual.Weather.Radio is not null, "radio detail block");
        Check(dual.Weather.Provider.Contains("Open-Meteo", StringComparison.Ordinal) &&
              dual.Weather.Provider.Contains("NOAA", StringComparison.Ordinal), "combined provider label");
        Check(dual.Weather.Sources.Any(s => s.Kind == "internet") &&
              dual.Weather.Sources.Any(s => s.Kind == "radio"), "source kinds");
        Check(!WeatherService.ShouldSkipOnlineRadar(0, online, nwr), "auto mode keeps online radar when internet forecast loaded");
        Check(WeatherService.ShouldSkipOnlineRadar(0, null, nwr), "auto mode skips online radar when offline on radio");
        Check(WeatherService.ShouldSkipOnlineRadar(2, online, nwr), "radio-only mode skips online radar");
        Check(!WeatherService.ShouldSkipOnlineRadar(1, online, nwr), "internet-only mode keeps online radar");
    }

    private static void SnapshotBuild()
    {
        var t0 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Hour;
        var state = BeaconState.Parse("""
            {"place":"Springfield, US","lat":40.7128,"lon":-74.0060,"accuracy":8,"source":"wifi",
             "apCount":12,"apUsed":3,"valid":true,
             "aps":[{"ssid":"Home","bssid":"aa:bb","dbm":-51,"security":"wpa3","home":true}],
             "stats":{"atHome":true,"awayText":"HOME","distanceTodayKm":2.4},
             "securitySummary":{"wpa3":4,"open":1,"total":12}}
            """, "test.json");
        var fc = ForecastShaping.ShapeOpenMeteo(OmReply(t0, 48));
        var settings = new DesktopSettings { Units = WeatherUnits.Imperial, RefreshMinutes = 20 };
        var snapshot = SnapshotBuilder.Build(state, fc, null, [], null, settings);
        Check(snapshot.Weather.Current.Temp.EndsWith("°F"), "snapshot current temperature");
        Equal("Springfield, US", snapshot.Location.Place, "snapshot place");
        Equal(12, snapshot.Fix.ApCount, "snapshot AP count");
        Equal(8, snapshot.Weather.Hourly.Count, "snapshot has hourly entries");
        Check(snapshot.Weather.Hourly[0].Icon.Length > 0, "hourly entry carries icon token");
        Equal(3, snapshot.Weather.Daily.Count, "snapshot has three forecast days");
        Check(snapshot.Weather.Daily[0].Icon.Length > 0, "daily entry carries icon token");
        Check(snapshot.ToJson().Contains("\"location\""), "snapshot JSON");
    }

    private static void FreezeWindowAnalysis()
    {
        var t0 = 1_763_400_000_000L; // aligned epoch hour

        // 1. Mild forecast (10°C throughout) -> no freeze
        var mild = ForecastShaping.ShapeOpenMeteo(OmReply(t0, 48));
        var fwNone = ForecastShaping.AnalyzeFreeze(mild, t0, 36);
        Check(!fwNone.HasFreeze, "no freeze when all hours are 10°C");

        // 2. Upcoming hard freeze starting at +4h for 7 consecutive hours (hours 4..10 inclusive, thaw at hour 11)
        var upcoming = ForecastShaping.ShapeOpenMeteo(OmReply(t0, 48, new Dictionary<string, object>
        {
            ["temperature_2m"] = new Func<int, double>(i => i is >= 4 and <= 10 ? (i == 7 ? -4.0 : -1.0) : 5.0),
        }));
        var fwUp = ForecastShaping.AnalyzeFreeze(upcoming, t0, 36);
        Check(fwUp.HasFreeze, "upcoming freeze detected");
        Check(!fwUp.ActiveNow, "upcoming freeze is not active yet");
        Check(fwUp.HardFreeze, "hard freeze flagged when trough reaches -4°C");
        Equal(4, fwUp.HoursUntil, "freeze starts in 4 hours");
        Equal(7, fwUp.DurationHours, "freeze lasts 7 hours until thaw");
        Check(!fwUp.OpenEnded, "freeze thaws within forecast horizon");

        // 3. Currently below freezing right now for 5 hours (hours 0..4 inclusive, thaw at hour 5)
        var active = ForecastShaping.ShapeOpenMeteo(OmReply(t0, 24, new Dictionary<string, object>
        {
            ["temperature_2m"] = new Func<int, double>(i => i < 5 ? -1.5 : 3.0),
        }));
        var fwNow = ForecastShaping.AnalyzeFreeze(active, t0, 36);
        Check(fwNow.HasFreeze && fwNow.ActiveNow, "active-now freeze detected");
        Check(!fwNow.HardFreeze, "-1.5°C (~29°F) is a light freeze, not hard freeze");
        Equal(0, fwNow.HoursUntil, "0 hours until active freeze");
        Equal(5, fwNow.DurationHours, "5 hours remaining until thaw");
    }

    private static void WifiLocatorParsingAndOverlap()
    {
        const string sampleNetsh = """
            Interface name : Wi-Fi 5
            There are 3 networks currently visible.

            SSID 1 : TestNet-5G
                Authentication          : WPA3-Personal
                BSSID 1                 : 02:00:00:00:01:01
                     Signal             : 90%
                     Band               : 5 GHz
                     Channel            : 157
                     Colocated APs:    : 2
                        BSSID: 02:00:00:00:01:02,  Band: 6 GHz,  Channel: 197
                        BSSID: aa:bb:cc:dd:ee:ff,  Band: 6 GHz,  Channel: 197
                BSSID 2                 : 02:00:00:00:01:02
                     Signal             : 88%
                     Band               : 6 GHz
                     Channel            : 197

            SSID 2 : TestGuest
                Authentication          : OWE
                BSSID 1                 : 02:00:00:00:02:0e
                     Signal             : 50%
                     Band               : 2.4 GHz
                     Channel            : 6
            """;

        var parsed = WifiLocator.ParseNetshBssids(sampleNetsh);
        Equal(3, parsed.Count, "parsed 3 heard BSSIDs and ignored Colocated AP sub-lines");
        Equal("02:00:00:00:01:01", parsed[0].Bssid, "strongest BSSID ordered first and normalized uppercase");
        Equal("wpa3", parsed[0].Security, "WPA3 classified");
        Equal("wpa3", parsed[2].Security, "OWE classified as modern encrypted");
        Equal(6935, WifiLocator.ChannelToFrequencyMHz(197, "6 GHz"), "6 GHz channel 197 frequency");
        Equal(2437, WifiLocator.ChannelToFrequencyMHz(6, "2.4 GHz"), "2.4 GHz channel 6 frequency");

        var homeSiteAps = new List<AccessPoint>
        {
            new() { Bssid = "02:00:00:00:09:01", Ssid = "NeighborNet" },
            new() { Bssid = "02:00:00:00:09:02", Ssid = "HomeNetwork", Home = true },
        };
        Check(!WifiLocator.HasBssidOverlap(parsed, homeSiteAps), "no overlap between travel scan and home APs");
        Check(WifiLocator.HasBssidOverlap(parsed, [new AccessPoint { Bssid = "02:00:00:00:02:0F", Ssid = "TestGuest-2" }]),
            "matches sibling BSSID sharing 5-octet radio base MAC");
    }

    private static void WidgetViewCycleAndSettings()
    {
        Equal(1, WidgetViewCycle.NormalizeMask(0), "zero view mask falls back to view 0");
        Equal(2, WidgetViewCycle.CountEnabled(0b1001), "count enabled views in sparse mask");
        Equal(WidgetViewCycle.Sparkline, WidgetViewCycle.Step(WidgetViewCycle.SunHiLo, WidgetViewCycle.AllMask, 1), "step forward through full mask");
        Equal(WidgetViewCycle.Location, WidgetViewCycle.Step(WidgetViewCycle.SunHiLo, WidgetViewCycle.AllMask, -1), "step backward wraps to last view");
        Equal(WidgetViewCycle.Location, WidgetViewCycle.Step(WidgetViewCycle.SunHiLo, 0b1001, 1), "step forward skips disabled views");
        Equal(WidgetViewCycle.SunHiLo, WidgetViewCycle.Step(WidgetViewCycle.Location, 0b1001, 1), "step forward wraps across sparse mask");
        Equal(WidgetViewCycle.WindPressure, WidgetViewCycle.EnsureEnabled(WidgetViewCycle.Sparkline, 0b0100), "ensure enabled resets disabled view");

        var tmpPath = Path.Combine(Path.GetTempPath(), $"beaconfix-settings-test-{Guid.NewGuid():N}.json");
        try
        {
            var settings = new DesktopSettings
            {
                WidgetScrollWheelCycle = false,
                WidgetAutoCycleEnabled = true,
                WidgetAutoCycleSeconds = 12,
                WidgetCycleViewsMask = 0b1011,
                WidgetShowEventColumn = false,
                WidgetShowHoverSummary = false,
            };
            settings.Save(tmpPath);
            var loaded = DesktopSettings.Load(tmpPath);
            Equal(false, loaded.WidgetScrollWheelCycle, "scroll wheel cycle round-trip");
            Equal(true, loaded.WidgetAutoCycleEnabled, "auto cycle enabled round-trip");
            Equal(12, loaded.WidgetAutoCycleSeconds, "auto cycle seconds round-trip");
            Equal(0b1011, loaded.WidgetCycleViewsMask, "view mask round-trip");
            Equal(false, loaded.WidgetShowEventColumn, "event column flag round-trip");
            Equal(false, loaded.WidgetShowHoverSummary, "hover summary flag round-trip");
        }
        finally
        {
            try { File.Delete(tmpPath); } catch { }
        }
    }

    private static void SnapshotExtendedFields()
    {
        var t0 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 3 * Hour;
        var forecast = ForecastShaping.ShapeOpenMeteo(OmReply(t0, 24, new Dictionary<string, object>
        {
            ["temperature_2m"] = new Func<int, double>(i => 5.0 + i * 0.5),
            ["apparent_temperature"] = 1.0,
            ["wind_speed_10m"] = 20.0,
            ["wind_direction_10m"] = 270.0,
            ["wind_gusts_10m"] = 32.0,
            ["pressure_msl"] = new Func<int, double>(i => 1010.0 + i * 1.2), // +3.6 hPa over 3h -> rising
            ["snowfall"] = new Func<int, double>(i => i == 4 ? 0.5 : 0.0),
        }));
        var state = BeaconState.FromFix(40.7128, -74.0060, 10, "anchor");
        state.Place = "Springfield, US";
        var snap = SnapshotBuilder.Build(state, forecast, null, [], null, new DesktopSettings { Units = WeatherUnits.Imperial });

        Check(snap.Weather.Current.FeelsValue is { } fv && Math.Abs(fv - 33.8) < 2.0, "FeelsValue populated");
        Check(snap.Weather.Current.WindDeg is { } wd && Math.Abs(wd - 270.0) < 5.0, "WindDeg populated from UV components");
        Check(snap.Weather.Current.WindSpeedMph is > 40.0, "WindSpeedMph populated");
        Check(snap.Weather.Current.GustSpeedMph is > 60.0, "GustSpeedMph populated");
        Equal("rising", snap.Weather.Current.PressureTrend, "PressureTrend rising when +3.6 hPa/3h");
        Check(snap.Weather.Hourly.Count == 8, "8 hourly entries populated");
        Check(snap.Weather.Hourly[0].TempValue is not null, "HourEntry.TempValue populated");
        Check(snap.Weather.Hourly.Any(h => h.Snow), "HourEntry.Snow flagged for snowy hour");
    }

    private static void TaskbarWidgetLayoutTests()
    {
        static double MockMeasure(WidgetLayoutTier tier) => tier switch
        {
            WidgetLayoutTier.Full => 380.0,
            WidgetLayoutTier.CompactFull => 330.0,
            WidgetLayoutTier.NoEvent => 296.0,
            WidgetLayoutTier.CompactNoEvent => 256.0,
            WidgetLayoutTier.CoreOnly => 148.0,
            WidgetLayoutTier.TempOnly => 78.0,
            _ => 0.0,
        };

        // 1. Centered 3840x2400 @ 250% DPI with Start button at 880 px -> 334 DIPs free -> picks CompactFull
        var tightSlot = TaskbarWidgetLayout.ComputeHorizontalSlot(0, 3840, 2.5, true, 880, null, null, 460);
        Equal(25, tightSlot.SlotLeftPhys, "centered tight slot left");
        Equal(860, tightSlot.SlotRightPhys, "centered tight slot right clears Start by 20px");
        Near(334.0, tightSlot.AvailableDipWidth, "centered tight available DIP");
        Check(tightSlot.UsedBarrierProbe && !tightSlot.AnchoredRight, "centered tight barrier probe flags");
        var (tightTier, tightW) = TaskbarWidgetLayout.SelectTier(tightSlot.AvailableDipWidth, true, WidgetLayoutTier.Full, MockMeasure);
        Equal(WidgetLayoutTier.CompactFull, tightTier, "tight slot drops Full to CompactFull");
        Check(tightSlot.SlotLeftPhys + (int)Math.Round(tightW * 2.5) <= 860, "pill right edge clears Start button");

        // 2. Centered plenty of room (Start at 1500 px) -> picks Full
        var roomySlot = TaskbarWidgetLayout.ComputeHorizontalSlot(0, 3840, 2.5, true, 1500, null, null, 460);
        Equal(1480, roomySlot.SlotRightPhys, "roomy slot right");
        var (roomyTier, roomyW) = TaskbarWidgetLayout.SelectTier(roomySlot.AvailableDipWidth, true, WidgetLayoutTier.Full, MockMeasure);
        Equal(WidgetLayoutTier.Full, roomyTier, "roomy slot picks Full");
        Near(380.0, roomyW, "roomy slot keeps Full width");

        // 3. Heavily crowded centered taskbar (Start at 500 px -> 182 DIPs) -> CoreOnly
        var crowdedSlot = TaskbarWidgetLayout.ComputeHorizontalSlot(0, 3840, 2.5, true, 500, null, null, 460);
        Near(182.0, crowdedSlot.AvailableDipWidth, "crowded slot available DIP");
        var (crowdedTier, crowdedW) = TaskbarWidgetLayout.SelectTier(crowdedSlot.AvailableDipWidth, true, WidgetLayoutTier.CompactNoEvent, MockMeasure);
        Equal(WidgetLayoutTier.CoreOnly, crowdedTier, "crowded slot collapses to CoreOnly");
        Check(crowdedW <= crowdedSlot.AvailableDipWidth, "crowded width fits available slot");

        // 4. Taskbar completely full (Start at 140 px -> 38 DIPs) -> Hidden
        var fullSlot = TaskbarWidgetLayout.ComputeHorizontalSlot(0, 3840, 2.5, true, 140, null, null, 460);
        Near(38.0, fullSlot.AvailableDipWidth, "full taskbar available DIP");
        var (fullTier, fullW) = TaskbarWidgetLayout.SelectTier(fullSlot.AvailableDipWidth, true, WidgetLayoutTier.CoreOnly, MockMeasure);
        Equal(WidgetLayoutTier.Hidden, fullTier, "full taskbar hides widget");
        Near(0.0, fullW, "hidden tier width is 0");

        // 5. Left-aligned taskbar with TrayNotifyWnd + rightmost task button
        var leftSlot = TaskbarWidgetLayout.ComputeHorizontalSlot(0, 3840, 2.0, false, null, 3500, 1800, 460);
        Check(leftSlot.AnchoredRight && leftSlot.UsedBarrierProbe, "left-aligned slot anchored right");
        Equal(1816, leftSlot.SlotLeftPhys, "left-aligned slot starts 8 DIP after rightmost task button");
        Equal(3488, leftSlot.SlotRightPhys, "left-aligned slot ends 6 DIP before tray");

        // 6. Hysteresis prevents flicker at exact Full boundary when coming from CompactFull
        var (stayCompactTier, _) = TaskbarWidgetLayout.SelectTier(382.0, true, WidgetLayoutTier.CompactFull, MockMeasure);
        Equal(WidgetLayoutTier.CompactFull, stayCompactTier, "hysteresis holds CompactFull below Full+4 DIP");
        var (upgradeTier, _) = TaskbarWidgetLayout.SelectTier(384.0, true, WidgetLayoutTier.CompactFull, MockMeasure);
        Equal(WidgetLayoutTier.Full, upgradeTier, "hysteresis upgrades to Full at Full+4 DIP");

        // 7. UIA bounds normalization (physical vs DIP coords, plus invalid rect rejection)
        var physNorm = TaskbarWidgetLayout.NormalizeUiaHorizontalBounds(880, 2292, 980, 2388, 0, 2280, 3840, 2400, 2.5);
        Check(physNorm is { LeftPhys: 880, RightPhys: 980 }, "physical UIA rect preserved");

        var dipNorm = TaskbarWidgetLayout.NormalizeUiaHorizontalBounds(352, 916.8, 392, 955.2, 0, 2280, 3840, 2400, 2.5);
        Check(dipNorm is { LeftPhys: 880, RightPhys: 980 }, "DIP UIA rect scaled to physical px");

        var zeroTopPhys = TaskbarWidgetLayout.NormalizeUiaHorizontalBounds(880, 12, 980, 108, 0, 0, 3840, 120, 2.5);
        Check(zeroTopPhys is { LeftPhys: 880, RightPhys: 980 }, "top-edge physical UIA rect preserved");

        var offscreen = TaskbarWidgetLayout.NormalizeUiaHorizontalBounds(880, 400, 980, 500, 0, 2280, 3840, 2400, 2.5);
        Check(offscreen is null, "off-taskbar UIA rect rejected");

        var emptyRect = TaskbarWidgetLayout.NormalizeUiaHorizontalBounds(double.NaN, 2290, 900, 2380, 0, 2280, 3840, 2400, 2.5);
        Check(emptyRect is null, "NaN UIA rect rejected");
    }

    private static void PlaceNameFormatterTests()
    {
        var meadowbrook = new LocationSnapshot
        {
            Place = "100 Oak Street, Meadowbrook Township, OH",
            City = "Meadowbrook Township",
            Region = "Ohio",
        };
        Equal("OH", PlaceNameFormatter.FormatRegionShort("Ohio"), "Ohio abbreviates to OH");
        Equal("Meadowbrook Township, OH", PlaceNameFormatter.FormatShortPlace(meadowbrook, compact: false), "full tier preserves Meadowbrook Township");
        Equal("Meadowbrook Twp, OH", PlaceNameFormatter.FormatShortPlace(meadowbrook, compact: true), "compact tier abbreviates Township to Twp");
        Equal("Riverton", PlaceNameFormatter.AbbreviateMunicipality("Township of Riverton"), "leading Township of stripped");
        Equal("St. Clearfield", PlaceNameFormatter.AbbreviateMunicipality("Saint Clearfield"), "long Saint name shortened");
        Equal("Cedar Ridge Boro", PlaceNameFormatter.AbbreviateMunicipality("Cedar Ridge Borough"), "Borough shortened to Boro");
        Equal("Overcast · Meadowbrook Twp",
            PlaceNameFormatter.FormatTravelConditionLine("Overcast", "Meadowbrook Township", "30°", 2.0, compact: false),
            "condition comes before long travel city");
        Equal("Feels 28° · Meadowbrook Twp",
            PlaceNameFormatter.FormatTravelConditionLine("Clear", "Meadowbrook Township", "28°", 8.0, compact: true),
            "feels-like divergence stays first when >=5F");
    }

    private static void FullscreenDetectionTests()
    {
        // Borderless DX12 fullscreen game covering 3840x2400 monitor (1px inset tolerated)
        var borderlessGame = new FullscreenWindowInfo(
            IsVisible: true, IsMinimized: false, IsCloaked: false, IsOwnOrShell: false, IsClickThroughOverlay: false,
            IsMaximized: false, HasCaptionAndThickFrame: false,
            Left: 1, Top: 1, Right: 3839, Bottom: 2399);
        Check(TaskbarWidgetLayout.IsFullscreenAppWindow(borderlessGame, 0, 0, 3840, 2400, taskbarIsAutoHide: false),
            "borderless DX12 fullscreen with 1px tolerance detected");
        Check(TaskbarWidgetLayout.ShouldHideForFullscreen(false, true, 0, true, false),
            "hides when foreground is borderless fullscreen game");

        // QUNS_RUNNING_D3D_FULL_SCREEN (3) hides even if rect probe missed
        Check(TaskbarWidgetLayout.ShouldHideForFullscreen(false, true, (int)UserNotificationState.RunningD3dFullScreen, false, false),
            "QUNS_RUNNING_D3D_FULL_SCREEN hides on active monitor");

        // Start Menu / taskbar active overrides hiding
        Check(!TaskbarWidgetLayout.ShouldHideForFullscreen(true, true, (int)UserNotificationState.RunningD3dFullScreen, true, true),
            "shell/Start Menu foreground keeps widget visible");

        // Normal maximized window stops above taskbar (height 2280 on 2400 monitor)
        var normalMax = new FullscreenWindowInfo(
            IsVisible: true, IsMinimized: false, IsCloaked: false, IsOwnOrShell: false, IsClickThroughOverlay: false,
            IsMaximized: true, HasCaptionAndThickFrame: true,
            Left: 0, Top: 0, Right: 3840, Bottom: 2280);
        Check(!TaskbarWidgetLayout.IsFullscreenAppWindow(normalMax, 0, 0, 3840, 2400, taskbarIsAutoHide: false),
            "normal maximized window does not hide widget");

        // With auto-hide taskbar, a standard maximized caption/thickframe window should NOT trigger game-fullscreen hide
        var autoHideMax = normalMax with { Bottom = 2400 };
        Check(!TaskbarWidgetLayout.IsFullscreenAppWindow(autoHideMax, 0, 0, 3840, 2400, taskbarIsAutoHide: true),
            "auto-hide maximized desktop window ignored");

        // Click-through overlay (e.g. RTSS/Discord/Game Bar) ignored
        var overlay = borderlessGame with { IsClickThroughOverlay = true };
        Check(!TaskbarWidgetLayout.IsFullscreenAppWindow(overlay, 0, 0, 3840, 2400, taskbarIsAutoHide: false),
            "click-through overlay ignored");

        // Fullscreen game behind a small non-shell overlay/dialog still hides
        Check(TaskbarWidgetLayout.ShouldHideForFullscreen(false, true, 0, false, occludedByBackgroundFullscreen: true),
            "occluded background fullscreen game hides widget");
    }

    private static string OmReply(long t0, int n, Dictionary<string, object>? overrides = null)
    {
        var defaults = new Dictionary<string, object>
        {
            ["temperature_2m"] = 10d,
            ["relative_humidity_2m"] = 80d,
            ["dew_point_2m"] = 6d,
            ["apparent_temperature"] = 8d,
            ["precipitation_probability"] = 0d,
            ["rain"] = 0d,
            ["showers"] = 0d,
            ["snowfall"] = 0d,
            ["weather_code"] = 3,
            ["pressure_msl"] = 1013.2,
            ["cloud_cover_low"] = 90d,
            ["cloud_cover_mid"] = 20d,
            ["cloud_cover_high"] = 0d,
            ["visibility"] = 24000d,
            ["wind_speed_10m"] = 5d,
            ["wind_direction_10m"] = 270d,
            ["wind_gusts_10m"] = 9d,
            ["uv_index"] = 2d,
            ["cape"] = 0d,
        };
        if (overrides is not null)
            foreach (var (key, value) in overrides) defaults[key] = value;

        var hourly = new JsonObject { ["time"] = new JsonArray() };
        foreach (var key in defaults.Keys) hourly[key] = new JsonArray();
        for (var i = 0; i < n; i++)
        {
            ((JsonArray)hourly["time"]!).Add((t0 + i * Hour) / 1000.0);
            foreach (var (key, value) in defaults)
            {
                var item = value is Func<int, double> f ? f(i) : Convert.ToDouble(value, CultureInfo.InvariantCulture);
                ((JsonArray)hourly[key]!).Add(item);
            }
        }
        var root = new JsonObject { ["hourly"] = hourly };
        return root.ToJsonString();
    }
}

