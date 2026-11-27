using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BeaconFix.Core;

public sealed class WidgetSnapshot
{
    public int Schema { get; set; } = 1;
    public long Generated { get; set; }
    public string App { get; set; } = "BeaconFix";
    public string Version { get; set; } = "3.13.0";
    public LocationSnapshot Location { get; set; } = new();
    public FixSnapshot Fix { get; set; } = new();
    public WeatherSnapshot Weather { get; set; } = new();
    public LinkSnapshot Links { get; set; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public void WriteAtomic(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, ToJson());
        File.Move(temp, path, true);
    }

    public static WidgetSnapshot? Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json)) return null;
            return JsonSerializer.Deserialize<WidgetSnapshot>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch
        {
            return null;
        }
    }
}

public sealed class LocationSnapshot
{
    public string Place { get; set; } = "Unknown Fix";
    public string City { get; set; } = "";
    public string Region { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }
    public double Accuracy { get; set; }
    public string Source { get; set; } = "wifi";
    public double? Elevation { get; set; }
    public bool Fresh { get; set; }
    public string FixAge { get; set; } = "";
    public string Coords => $"{Lat:0.00000}, {Lon:0.00000}";
}

public sealed class FixSnapshot
{
    public int ApCount { get; set; }
    public int ApUsed { get; set; }
    public bool AtHome { get; set; }
    public string AwayText { get; set; } = "AWAY";
    public double DistanceTodayKm { get; set; }
    public int Wpa3 { get; set; }
    public int Open { get; set; }
    public int Total { get; set; }
}

public sealed class WeatherSnapshot
{
    public string Provider { get; set; } = "";
    public List<SourceSummary> Sources { get; set; } = [];
    public RadioSnapshot? Radio { get; set; }
    public long Fetched { get; set; }
    public long NowcastFetched { get; set; }
    public bool Stale { get; set; }
    public bool Offline { get; set; }
    public string SourceDetail { get; set; } = "";
    public string NwrStation { get; set; } = "";
    public long NwrHeard { get; set; }
    public string Error { get; set; } = "";
    public int Units { get; set; }
    public int WindUnit { get; set; }
    public bool IsDay { get; set; } = true;
    public CurrentWeather Current { get; set; } = new();
    public List<HourEntry> Hourly { get; set; } = [];
    public List<DayEntry> Daily { get; set; } = [];
    public List<AlertEntry> Alerts { get; set; } = [];
    public SunMoonEntry Sun { get; set; } = new();
    public FrostEntry Frost { get; set; } = new();
    public RainEntry Rain { get; set; } = new();
    public string Updated => WeatherUnits.RelAge(Fetched);
}

/// <summary>One independent weather origin rendered side by side: internet forecast and
/// the NOAA Weather Radio transcript from SpectraNode.</summary>
public sealed class SourceSummary
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "internet";
    public string Temp { get; set; } = "—";
    public string Condition { get; set; } = "";
    public string Glyph { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Updated { get; set; } = "";
    public string Badge { get; set; } = "";
}

public sealed class RadioSnapshot
{
    public string Station { get; set; } = "";
    public string Frequency { get; set; } = "";
    public string Heard { get; set; } = "";
    public string Home { get; set; } = "";
    public string Synopsis { get; set; } = "";
    public string Current { get; set; } = "";
    public List<RadioPeriod> Periods { get; set; } = [];
    public List<AlertEntry> Alerts { get; set; } = [];
}

public sealed class RadioPeriod
{
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public string Hi { get; set; } = "";
    public string Lo { get; set; } = "";
    public string Pop { get; set; } = "";
    public string Glyph { get; set; } = "";
}

public sealed class CurrentWeather
{
    public string Temp { get; set; } = "—";
    public double? TempValue { get; set; }
    public string Feels { get; set; } = "—";
    public double? FeelsValue { get; set; }
    public string Condition { get; set; } = "";
    public string Glyph { get; set; } = "☀️";
    public string Icon { get; set; } = "";
    public string Wind { get; set; } = "—";
    public double? WindDeg { get; set; }
    public double? WindSpeedMph { get; set; }
    public string Gusts { get; set; } = "";
    public double? GustSpeedMph { get; set; }
    public int Humidity { get; set; }
    public string DewPoint { get; set; } = "—";
    public string Pressure { get; set; } = "—";
    public string PressureTrend { get; set; } = ""; // "rising", "falling", "steady", ""
    public string Precip { get; set; } = "—";
    public string Precip24 { get; set; } = "—";
    public double? Pop { get; set; }
    public double? Uv { get; set; }
    public string UvLabel { get; set; } = "";
    public string Visibility { get; set; } = "";
    public int Cloud { get; set; }
    public double? Aqi { get; set; }
    public string AqiLabel { get; set; } = "";
    public string AqiColor { get; set; } = "";
    public string Pollen { get; set; } = "";
}

public sealed class HourEntry
{
    public string Time { get; set; } = "";
    public string Glyph { get; set; } = "";
    public string Icon { get; set; } = "";
    public bool IsDay { get; set; } = true;
    public string Temp { get; set; } = "";
    public double? TempValue { get; set; }
    public string Wind { get; set; } = "";
    public double? Pop { get; set; }
    public string Precip { get; set; } = "";
    public bool Snow { get; set; }
    public bool IsNow { get; set; }
    public string Label => IsNow ? "Now" : Time;
}

public sealed class DayEntry
{
    public string Day { get; set; } = "";
    public string Glyph { get; set; } = "";
    public string Icon { get; set; } = "";
    public string Text { get; set; } = "";
    public string Hi { get; set; } = "";
    public string Lo { get; set; } = "";
    public string Precip { get; set; } = "";
    public double? Pop { get; set; }
    public double? Uv { get; set; }
    public string Frost { get; set; } = "";
}

public sealed class AlertEntry
{
    public string Event { get; set; } = "";
    public string Severity { get; set; } = "";
    public string Color { get; set; } = "";
    public string Headline { get; set; } = "";
    public string Ends { get; set; } = "";
}

public sealed class SunMoonEntry
{
    public string Rise { get; set; } = "—";
    public string Set { get; set; } = "—";
    public string DayLength { get; set; } = "";
    public string Moon { get; set; } = "";
    public string MoonGlyph { get; set; } = "";
    public int MoonIllumination { get; set; }
    public string Polar { get; set; } = "";
}

public sealed class FrostEntry
{
    public string Level { get; set; } = "";
    public string Text { get; set; } = "";
    public string Low { get; set; } = "";
    public bool HasFreeze { get; set; }
    public bool ActiveNow { get; set; }
    public bool HardFreeze { get; set; }
    public bool OpenEnded { get; set; }
    public string FreezeStart { get; set; } = "";
    public string FreezeEnd { get; set; } = "";
    public string FreezeMin { get; set; } = "";
    public int HoursUntilFreeze { get; set; }
    public int FreezeDurationHours { get; set; }
    public string FreezeSummary { get; set; } = "";
}

public sealed class RainEntry
{
    public string Text { get; set; } = "";
    public string Short { get; set; } = "";
    public string Color { get; set; } = Nowcast.Colors.None;
    public string Level { get; set; } = "unknown";
    public string Detail { get; set; } = "";
    public int? Minutes { get; set; }
}

public sealed class LinkSnapshot
{
    public string Windy { get; set; } = "";
    public string RainViewer { get; set; } = "";
}

public static class SnapshotBuilder
{
    public static WidgetSnapshot Build(
        BeaconState state,
        Forecast? forecast,
        AirQuality? airQuality,
        IReadOnlyList<WeatherAlert>? alerts,
        RainSummary? rain,
        DesktopSettings settings,
        string? weatherError = null,
        long nowcastFetched = 0,
        NwrWeather? nwr = null)
    {
        var now = DateTimeOffset.Now;
        var nowMs = now.ToUnixTimeMilliseconds();
        var units = settings.Units;
        var snapshot = new WidgetSnapshot
        {
            Generated = nowMs,
            Location = new LocationSnapshot
            {
                Place = string.IsNullOrWhiteSpace(settings.PlaceLabel) ? state.Place : settings.PlaceLabel,
                City = state.City,
                Region = state.Region,
                Lat = state.Lat,
                Lon = state.Lon,
                Accuracy = state.Accuracy,
                Source = state.Source,
                Elevation = state.Elevation,
                Fresh = state.Source is not ("spectranode-lan" or "beaconfix-last-known") &&
                        state.ReadAt > DateTimeOffset.UtcNow.AddMinutes(-10),
                FixAge = state.Source == "spectranode-lan"
                    ? "station anchor"
                    : WeatherUnits.RelAge(state.ReadAt.ToUnixTimeMilliseconds()),
            },
            Fix = new FixSnapshot
            {
                ApCount = state.ApCount,
                ApUsed = state.ApUsed,
                AtHome = state.Stats.AtHome,
                AwayText = state.Stats.AwayText,
                DistanceTodayKm = state.Stats.DistanceTodayKm,
                Wpa3 = state.Security.Wpa3,
                Open = state.Security.Open,
                Total = state.Security.Total,
            },
            Links = new LinkSnapshot
            {
                Windy = $"https://www.windy.com/?{state.Lat:0.0000},{state.Lon:0.0000},9",
                RainViewer = WeatherApi.RainViewerUrl(state.Lat, state.Lon, settings.NowcastZoom),
            },
        };

        var weather = snapshot.Weather;
        weather.Units = units;
        weather.WindUnit = settings.WindUnit;
        weather.Error = weatherError ?? "";
        var isDay = SunMoon.IsDaytime(now, state.Lat, state.Lon);
        weather.IsDay = isDay;
        var sun = SunMoon.SunTimes(now, state.Lat, state.Lon);
        var moon = SunMoon.MoonPhaseAt(now);
        weather.Sun = new SunMoonEntry
        {
            Rise = WeatherUnits.FmtClock(sun.Rise, settings.Clock24),
            Set = WeatherUnits.FmtClock(sun.Set, settings.Clock24),
            DayLength = SunMoon.DayLength(sun),
            Moon = moon.Name,
            MoonGlyph = moon.Glyph,
            MoonIllumination = (int)WeatherUnits.JsRound(moon.Illumination * 100),
            Polar = sun.Polar,
        };

        var useNwr = nwr is { HasData: true } && (settings.WeatherSource == 2 || forecast is not { Loaded: true });
        if (useNwr)
        {
            ApplyNwr(weather, nwr!, airQuality, settings, now, nowMs);
        }
        else if (forecast is { Loaded: true })
        {
            weather.Provider = ForecastShaping.ProviderLabel(forecast);
            weather.Fetched = forecast.Fetched;
            weather.NowcastFetched = nowcastFetched;
            weather.Stale = forecast.Fetched > 0 && nowMs - forecast.Fetched > Math.Max(1, settings.RefreshMinutes) * 3L * 60_000L;
            var nowIdx = forecast.NowIndex(nowMs);
            var current = forecast.StepAt(nowIdx);
            if (current is not null)
            {
                var hourly24 = forecast.Hourly();
                var precip24 = hourly24.Sum(h => (h.PrecipM ?? 0) + (h.SnowM ?? 0));
                var aqi = airQuality?.Aqi is { } value ? WeatherUnits.AqiInfo(value) : WeatherUnits.AqiInfo(null);
                double? windDeg = Math.Abs(current.U) > 0.01 || Math.Abs(current.V) > 0.01
                    ? Math.Round(WeatherUnits.WindDirDeg(current.U, current.V), 1)
                    : null;

                var pressureTrend = "";
                if (current.Pressure is { } curP && !double.IsNaN(curP))
                {
                    var prevP = forecast.StepAt(nowIdx - 3)?.Pressure;
                    double? pDelta = prevP is { } pp && !double.IsNaN(pp) ? curP - pp : null;
                    if (pDelta is null)
                    {
                        var nextP = forecast.StepAt(nowIdx + 3)?.Pressure;
                        if (nextP is { } np && !double.IsNaN(np)) pDelta = np - curP;
                    }
                    if (pDelta is { } d)
                        pressureTrend = d >= 100.0 ? "rising" : d <= -100.0 ? "falling" : "steady";
                }

                weather.Current = new CurrentWeather
                {
                    Temp = WeatherUnits.FmtTemp(current.TempK, units),
                    TempValue = current.TempK is { } temp ? Math.Round(WeatherUnits.ToDisplayTemp(temp, units), 1) : null,
                    Feels = WeatherUnits.FmtTemp(current.FeelsK, units),
                    FeelsValue = current.FeelsK is { } feels ? Math.Round(WeatherUnits.ToDisplayTemp(feels, units), 1) : null,
                    Condition = Conditions.ConditionText(current),
                    Glyph = Conditions.Glyph(current, isDay),
                    Icon = Conditions.ConditionIcon(current, isDay),
                    Wind = $"{WeatherUnits.WindDir(current.U, current.V)} {WeatherUnits.FmtWind(current.WindMs, units, settings.WindUnit)}",
                    WindDeg = windDeg,
                    WindSpeedMph = Math.Round(current.WindMs * 2.23693629, 1),
                    Gusts = current.Gust is { } gust ? WeatherUnits.FmtWind(gust, units, settings.WindUnit) : "",
                    GustSpeedMph = current.Gust is { } g2 ? Math.Round(g2 * 2.23693629, 1) : null,
                    Humidity = (int)WeatherUnits.JsRound(current.Rh),
                    DewPoint = WeatherUnits.FmtTemp(current.DewK, units),
                    Pressure = WeatherUnits.FmtPressure(current.Pressure, units),
                    PressureTrend = pressureTrend,
                    Precip = WeatherUnits.FmtPrecip((current.PrecipM ?? 0) + (current.SnowM ?? 0), units),
                    Precip24 = WeatherUnits.FmtPrecip(precip24, units),
                    Pop = current.Pop,
                    Uv = current.Uv,
                    UvLabel = WeatherUnits.UvInfo(current.Uv).Label,
                    Visibility = current.Vis is { } vis && vis < 16000 ? WeatherUnits.FmtVis(vis, units) : "",
                    Cloud = (int)WeatherUnits.JsRound(Math.Max(current.LClouds ?? 0, Math.Max(current.MClouds ?? 0, current.HClouds ?? 0))),
                    Aqi = airQuality?.Aqi,
                    AqiLabel = aqi.Label,
                    AqiColor = aqi.Color,
                    Pollen = airQuality?.Pollen is { } pollen && pollen.Level != "low" ? $"{pollen.Kind} pollen {pollen.Level}" : "",
                };

                var hours = forecast.Hourly(8);
                for (var i = 0; i < hours.Count; i++)
                {
                    var h = hours[i];
                    var hourDay = SunMoon.IsDaytime(DateTimeOffset.FromUnixTimeMilliseconds(h.Ts), state.Lat, state.Lon);
                    weather.Hourly.Add(new HourEntry
                    {
                        Time = WeatherUnits.FmtHour(h.Ts, settings.Clock24),
                        Glyph = Conditions.Glyph(h, hourDay),
                        Icon = Conditions.ConditionIcon(h, hourDay),
                        IsDay = hourDay,
                        Temp = WeatherUnits.FmtTemp(h.TempK, units, false),
                        TempValue = h.TempK is { } ht ? Math.Round(WeatherUnits.ToDisplayTemp(ht, units), 1) : null,
                        Wind = $"{WeatherUnits.WindDir(h.U, h.V)} {WeatherUnits.FmtWind(h.WindMs, units, settings.WindUnit, false)}",
                        Pop = h.Pop,
                        Precip = (h.PrecipM ?? 0) + (h.SnowM ?? 0) > 0.0001 ? WeatherUnits.FmtPrecip((h.PrecipM ?? 0) + (h.SnowM ?? 0), units) : "",
                        Snow = (h.SnowM ?? 0) > 0.00001 || (h.TempK is { } hk && hk <= WeatherUnits.Kelvin + 0.5 && (h.PrecipM ?? 0) > 0.0001),
                        IsNow = i == 0,
                    });
                }

                var days = forecast.Daily(5, nowMs);
                for (var i = 0; i < days.Count; i++)
                {
                    var d = days[i];
                    weather.Daily.Add(new DayEntry
                    {
                        Day = i == 0 ? "Today" : WeatherUnits.FmtDay(d.Ts),
                        Glyph = d.Glyph,
                        Icon = d.Icon,
                        Text = d.Text,
                        Hi = WeatherUnits.FmtTemp(d.HiK, units, false),
                        Lo = WeatherUnits.FmtTemp(d.LoK, units, false),
                        Precip = d.PrecipM + d.SnowM > 0.0001 ? WeatherUnits.FmtPrecip(d.PrecipM + d.SnowM, units) : "dry",
                        Pop = d.PopMax,
                        Uv = d.UvMax,
                        Frost = d.Frost,
                    });
                }
            }

            var frost = ForecastShaping.FrostOutlook(forecast, nowMs);
            var freeze = ForecastShaping.AnalyzeFreeze(forecast, nowMs, 36);
            weather.Frost = BuildFrostEntry(frost, freeze, units, settings.Clock24, now);
        }

        if (!useNwr && alerts is not null && settings.AlertsEnabled)
        {
            foreach (var alert in alerts.Where(a => WeatherUnits.SeverityRank(a.Severity) >= settings.AlertsMinSeverity).Take(5))
            {
                weather.Alerts.Add(new AlertEntry
                {
                    Event = alert.Event,
                    Severity = alert.Severity,
                    Color = alert.Color,
                    Headline = alert.Headline.Length > 0 ? alert.Headline : alert.Area,
                    Ends = FormatEnds(alert.Ends, settings.Clock24),
                });
            }
        }

        if (rain is not null)
        {
            weather.Rain = new RainEntry
            {
                Text = rain.Text,
                Short = rain.Short,
                Color = rain.Color,
                Level = rain.Level,
                Detail = rain.Detail,
                Minutes = rain.Minutes,
            };
        }

        AddSources(weather, forecast, nwr, settings, useNwr, now);
        return snapshot;
    }

    private static void AddSources(WeatherSnapshot weather, Forecast? forecast, NwrWeather? nwr,
        DesktopSettings settings, bool primaryIsRadio, DateTimeOffset now)
    {
        var internetAvailable = forecast is { Loaded: true };
        var radioAvailable = nwr is { HasData: true };

        if (internetAvailable)
        {
            var current = weather.Current;
            weather.Sources.Add(new SourceSummary
            {
                Name = ForecastShaping.ProviderLabel(forecast),
                Kind = "internet",
                Temp = current.Temp,
                Condition = current.Condition,
                Glyph = current.Glyph,
                Detail = string.Join(" · ", new[]
                {
                    current.Wind.Length > 0 ? "Wind " + current.Wind : "",
                    current.Humidity > 0 ? current.Humidity + "% RH" : "",
                    current.Pressure.Length > 0 ? current.Pressure : "",
                }.Where(s => s.Length > 0)),
                Updated = WeatherUnits.RelAge(forecast!.Fetched),
                Badge = "LIVE",
            });
        }

        if (!radioAvailable) return;
        var radio = BuildRadio(nwr!, settings, now);
        weather.Radio = radio;
        weather.Sources.Add(new SourceSummary
        {
            Name = "NOAA Weather Radio · " + (nwr!.Station.Call.Length > 0 ? nwr.Station.Call : "NWR"),
            Kind = "radio",
            Temp = radio.Periods.Count > 0 || nwr.Current is not null
                ? WeatherUnits.FmtTemp(nwr.Current?.TempF is { } f ? SpectraNodeWeather.FToK(f) : double.NaN, settings.Units)
                : "—",
            Condition = nwr.Current is { } c ? SpectraNodeWeather.SkyText(c.Sky) : "Radio forecast",
            Glyph = nwr.Current is { } c2 ? SpectraNodeWeather.SkyGlyph(c2.Sky) : "📻",
            Detail = nwr.Current is { } obs
                ? string.Join(" · ", new[]
                {
                    obs.WindDir.Length > 0 ? "Wind " + obs.WindDir.ToUpperInvariant() + (obs.WindMph is { } mph ? $" {mph} mph" : "") : "",
                    obs.Rh is { } rh ? rh + "% RH" : "",
                    obs.PressureInHg is { } p ? p.ToString("0.00") + " inHg" : "",
                }.Where(s => s.Length > 0))
                : (nwr.Periods.FirstOrDefault()?.Text ?? ""),
            Updated = nwr.Heard is { } heard ? "heard " + WeatherUnits.RelAge(heard.ToUnixTimeMilliseconds()) : "heard recently",
            Badge = primaryIsRadio ? "RADIO" : "RADIO",
        });

        if (!primaryIsRadio)
        {
            var labels = new List<string>();
            if (internetAvailable) labels.Add(ForecastShaping.ProviderLabel(forecast));
            labels.Add("NOAA Weather Radio · SpectraNode");
            weather.Provider = string.Join(" + ", labels);
        }
    }

    private static RadioSnapshot BuildRadio(NwrWeather nwr, DesktopSettings settings, DateTimeOffset now)
    {
        var radio = new RadioSnapshot
        {
            Station = nwr.Station.Call.Length > 0 ? nwr.Station.Call : "NWR",
            Frequency = nwr.Station.FreqHz > 0 ? $"{nwr.Station.FreqHz / 1_000_000.0:0.000} MHz" : "",
            Heard = nwr.Heard is { } heard ? WeatherUnits.RelAge(heard.ToUnixTimeMilliseconds()) : "",
            Home = nwr.Home,
            Synopsis = nwr.Synopsis,
            Current = nwr.Current is { } current
                ? $"{WeatherUnits.FmtTemp(SpectraNodeWeather.FToK(current.TempF ?? 0), settings.Units)} {SpectraNodeWeather.SkyText(current.Sky)}" +
                  (current.ObsTime is { } obsTime ? $" · observed {WeatherUnits.FmtClock(obsTime, settings.Clock24)}" : "")
                : "",
        };
        foreach (var period in nwr.Periods.Take(8))
        {
            radio.Periods.Add(new RadioPeriod
            {
                Name = period.Name,
                Text = period.Text,
                Hi = period.TempMaxF is { } hi ? WeatherUnits.FmtTemp(SpectraNodeWeather.FToK(hi), settings.Units, false) : "—",
                Lo = period.TempMinF is { } lo ? WeatherUnits.FmtTemp(SpectraNodeWeather.FToK(lo), settings.Units, false) : "—",
                Pop = period.PopPct is { } pop ? pop + "%" : "",
                Glyph = SpectraNodeWeather.SkyGlyph(period.Sky),
            });
        }
        foreach (var alert in nwr.Alerts.Take(4))
        {
            radio.Alerts.Add(new AlertEntry
            {
                Event = alert.Event,
                Severity = "Moderate",
                Color = "#f2a900",
                Headline = alert.Text,
                Ends = alert.Until,
            });
        }
        return radio;
    }

    /// <summary>Build the weather card from SpectraNode's NOAA Weather Radio transcript feed.</summary>
    private static void ApplyNwr(WeatherSnapshot weather, NwrWeather nwr, AirQuality? airQuality, DesktopSettings settings,
        DateTimeOffset now, long nowMs)
    {
        var units = settings.Units;
        weather.Provider = "NOAA Weather Radio · SpectraNode (offline)";
        weather.Offline = true;
        weather.Fetched = nwr.Heard?.ToUnixTimeMilliseconds() ?? 0;
        weather.NwrHeard = weather.Fetched;
        weather.NwrStation = nwr.Station.Call.Length > 0
            ? $"{nwr.Station.Call} {nwr.Station.FreqHz / 1_000_000.0:0.000} MHz"
            : "NWR";
        weather.SourceDetail = $"{weather.NwrStation} · heard {WeatherUnits.RelAge(weather.Fetched)}";
        weather.Stale = nwr.Stale(now);
        var aqi = airQuality?.Aqi is { } value ? WeatherUnits.AqiInfo(value) : WeatherUnits.AqiInfo(null);

        if (nwr.Current is { } current)
        {
            var tempK = current.TempF is { } temp ? SpectraNodeWeather.FToK(temp) : WeatherUnits.Kelvin;
            var dewK = current.DewF is { } dew ? SpectraNodeWeather.FToK(dew) : (double?)null;
            var windMs = (current.WindMph ?? 0) * 0.44704;
            var pressurePa = current.PressureInHg is { } inhg ? inhg * 3386.389 : (double?)null;
            weather.Current = new CurrentWeather
            {
                Temp = WeatherUnits.FmtTemp(tempK, units),
                TempValue = Math.Round(WeatherUnits.ToDisplayTemp(tempK, units), 1),
                Feels = WeatherUnits.FmtTemp(tempK, units),
                FeelsValue = Math.Round(WeatherUnits.ToDisplayTemp(tempK, units), 1),
                Condition = SpectraNodeWeather.SkyText(current.Sky),
                Glyph = SpectraNodeWeather.SkyGlyph(current.Sky),
                Icon = SpectraNodeWeather.SkyIcon(current.Sky),
                Wind = current.WindDir.ToLowerInvariant() == "calm"
                    ? "calm"
                    : $"{current.WindDir.ToUpperInvariant()} {WeatherUnits.FmtWind(windMs, units, settings.WindUnit)}",
                WindSpeedMph = current.WindMph,
                Humidity = current.Rh ?? 0,
                DewPoint = WeatherUnits.FmtTemp(dewK, units),
                Pressure = WeatherUnits.FmtPressure(pressurePa, units),
                Precip = "—",
                Precip24 = "—",
                Pop = null,
                Uv = null,
                UvLabel = "",
                Visibility = "",
                Cloud = SpectraNodeWeather.SkyClouds(current.Sky),
                Aqi = airQuality?.Aqi,
                AqiLabel = aqi.Label,
                AqiColor = aqi.Color,
                Pollen = airQuality?.Pollen is { } pollen && pollen.Level != "low" ? $"{pollen.Kind} pollen {pollen.Level}" : "",
            };
            weather.Hourly.Add(new HourEntry
            {
                Time = "Now",
                Glyph = SpectraNodeWeather.SkyGlyph(current.Sky),
                Icon = SpectraNodeWeather.SkyIcon(current.Sky),
                IsDay = weather.IsDay,
                Temp = WeatherUnits.FmtTemp(tempK, units, false),
                TempValue = Math.Round(WeatherUnits.ToDisplayTemp(tempK, units), 1),
                Wind = current.WindDir.ToUpperInvariant(),
                IsNow = true,
            });
        }

        foreach (var day in SpectraNodeWeather.AsDaily(nwr))
        {
            weather.Daily.Add(new DayEntry
            {
                Day = weather.Daily.Count == 0 ? "Today" : WeatherUnits.FmtDay(day.Ts),
                Glyph = day.Glyph,
                Icon = day.Icon,
                Text = day.Text,
                Hi = WeatherUnits.FmtTemp(day.HiK, units, false),
                Lo = WeatherUnits.FmtTemp(day.LoK, units, false),
                Precip = "—",
                Pop = day.PopMax,
                Uv = null,
                Frost = day.Frost,
            });
        }

        foreach (var alert in nwr.Alerts.Take(5))
        {
            weather.Alerts.Add(new AlertEntry
            {
                Event = alert.Event,
                Severity = "Moderate",
                Color = "#f2a900",
                Headline = alert.Text,
                Ends = alert.Until,
            });
        }

        if (nwr.Sunrise.Length > 0) weather.Sun.Rise = nwr.Sunrise;
        if (nwr.Sunset.Length > 0) weather.Sun.Set = nwr.Sunset;

        var lows = nwr.Periods.Where(p => p.TempMinF is not null).Select(p => p.TempMinF!.Value).ToList();
        if (lows.Count > 0)
        {
            var minF = lows.Min();
            var minK = SpectraNodeWeather.FToK(minF);
            var activeNow = nwr.Current?.TempF is { } curF && curF <= 32.4;
            var hasFreeze = activeNow || minF <= 32.4;
            weather.Frost = new FrostEntry
            {
                Level = ForecastShaping.FrostLevel(minK),
                Text = ForecastShaping.FrostLevel(minK) switch
                {
                    "hard freeze" => "Hard freeze",
                    "freeze" => "Freeze",
                    "frost" => "Frost possible",
                    _ => "",
                },
                Low = WeatherUnits.FmtTemp(minK, units),
                HasFreeze = hasFreeze,
                ActiveNow = activeNow,
                HardFreeze = minF <= 28.0,
                FreezeStart = activeNow ? "Now" : "Tonight",
                FreezeMin = WeatherUnits.FmtTemp(minK, units, false),
                FreezeSummary = hasFreeze ? $"Freeze low {WeatherUnits.FmtTemp(minK, units)}" : "",
            };
        }

        if (weather.Rain.Text.Length == 0)
        {
            weather.Rain = new RainEntry
            {
                Text = "Offline weather: NOAA Weather Radio has the forecast; radar needs the internet or Atlas.",
                Short = "NWR offline",
                Level = "nodata",
                Color = Nowcast.Colors.None,
            };
        }
        weather.Error = nwr.Error.Length > 0 ? nwr.Error : "";
        weather.Stale = nwr.Stale(now);
    }

    private static FrostEntry BuildFrostEntry(FrostOutlook frost, FreezeWindow fw, int units, bool clock24, DateTimeOffset now)
    {
        var entry = new FrostEntry
        {
            Level = frost.Level,
            Text = frost.Text,
            Low = WeatherUnits.FmtTemp(frost.MinK, units),
        };
        if (!fw.HasFreeze) return entry;

        var startLocal = DateTimeOffset.FromUnixTimeMilliseconds(fw.StartTs).ToLocalTime();
        var startClock = WeatherUnits.FmtHour(fw.StartTs, clock24);
        var startStr = fw.ActiveNow
            ? "Now"
            : fw.HoursUntil >= 20 && startLocal.Date > now.LocalDateTime.Date.AddDays(1)
                ? $"{WeatherUnits.FmtDay(fw.StartTs)} {startClock}"
                : startClock;
        var endStr = fw.OpenEnded ? "" : WeatherUnits.FmtHour(fw.ThawTs, clock24);
        var minNoUnit = WeatherUnits.FmtTemp(fw.MinK, units, false);
        var minWithUnit = WeatherUnits.FmtTemp(fw.MinK, units);
        var durLabel = fw.OpenEnded ? $"{fw.DurationHours}h+" : $"{fw.DurationHours}h";
        var freezeMark = units == WeatherUnits.Imperial ? "32°F" : "0°C";

        entry.HasFreeze = true;
        entry.ActiveNow = fw.ActiveNow;
        entry.HardFreeze = fw.HardFreeze;
        entry.OpenEnded = fw.OpenEnded;
        entry.FreezeStart = startStr;
        entry.FreezeEnd = endStr;
        entry.FreezeMin = minNoUnit;
        entry.HoursUntilFreeze = fw.HoursUntil;
        entry.FreezeDurationHours = fw.DurationHours;
        entry.FreezeSummary = fw.ActiveNow
            ? (fw.OpenEnded
                ? $"Freezing now · {durLabel} (low {minWithUnit})"
                : $"Freezing now · {durLabel} left (thaw {endStr})")
            : (fw.OpenEnded
                ? $"≤{freezeMark} at {startStr} for {durLabel} (low {minWithUnit})"
                : $"≤{freezeMark} {startStr}–{endStr} ({durLabel} · low {minWithUnit})");
        return entry;
    }

    private static string FormatEnds(string iso, bool clock24)
    {
        if (string.IsNullOrWhiteSpace(iso)) return "";
        return DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ends)
            ? $"{WeatherUnits.FmtDay(ends.ToUnixTimeMilliseconds())} {WeatherUnits.FmtClock(ends, clock24)}"
            : "";
    }
}
