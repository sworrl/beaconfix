using System.Globalization;
using System.Text.Json;

namespace BeaconFix.Core;

public sealed class NwrStation
{
    public string Call { get; set; } = "";
    public long FreqHz { get; set; }
    public string Name { get; set; } = "";
    public string Office { get; set; } = "";
    public int PowerW { get; set; }
    public double Lat { get; set; }
    public double Lon { get; set; }
    public DateTimeOffset? LastHeard { get; set; }
    public int Transcripts { get; set; }
}

public sealed class NwrObs
{
    public string Place { get; set; } = "";
    public string State { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }
    public DateTimeOffset? ObsTime { get; set; }
    public DateTimeOffset? Heard { get; set; }
    public string Sky { get; set; } = "";
    public int? TempF { get; set; }
    public int? DewF { get; set; }
    public int? Rh { get; set; }
    public string WindDir { get; set; } = "";
    public int? WindMph { get; set; }
    public double? PressureInHg { get; set; }
    public string PressureTrend { get; set; } = "";
    public bool Regional { get; set; }
    public string Text { get; set; } = "";
}

public sealed class NwrPeriod
{
    public string Name { get; set; } = "";
    public string Date { get; set; } = "";
    public bool Night { get; set; }
    public string Text { get; set; } = "";
    public string Sky { get; set; } = "";
    public int? TempMinF { get; set; }
    public int? TempMaxF { get; set; }
    public int? PopPct { get; set; }
    public string Wind { get; set; } = "";
    public DateTimeOffset? Heard { get; set; }
    public bool Partial { get; set; }
}

public sealed class NwrHazard
{
    public string Event { get; set; } = "";
    public string Until { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTimeOffset? Heard { get; set; }
}

public sealed class NwrWeather
{
    public string BaseUrl { get; set; } = "";
    public NwrStation Station { get; set; } = new();
    public string Home { get; set; } = "";
    public NwrObs? Current { get; set; }
    public List<NwrPeriod> Periods { get; set; } = [];
    public List<NwrHazard> Alerts { get; set; } = [];
    public string Synopsis { get; set; } = "";
    public string Zone { get; set; } = "";
    public string Sunrise { get; set; } = "";
    public string Sunset { get; set; } = "";
    public DateTimeOffset? Heard { get; set; }
    public string Error { get; set; } = "";

    public bool HasData => Current is not null || Periods.Count > 0;
    public bool Stale(DateTimeOffset now) => Heard is null || now - Heard.Value > TimeSpan.FromHours(3);
}

/// <summary>
/// SpectraNode's offline weather: speech-to-text from NOAA Weather Radio. The hub
/// serves the parsed picture at GET /api/weather with no internet dependency.
/// </summary>
public static class SpectraNodeWeather
{
    public static string NormalizeBase(string? baseUrl)
    {
        var value = (baseUrl ?? "").Trim();
        if (value.Length == 0) return "";
        if (!value.Contains("://", StringComparison.Ordinal)) value = "http://" + value;
        return value.TrimEnd('/');
    }

    public static async Task<NwrWeather> GetAsync(string baseUrl, CancellationToken ct = default)
    {
        var norm = NormalizeBase(baseUrl);
        if (norm.Length == 0) return new NwrWeather { Error = "not configured" };
        var url = norm + "/api/weather";
        var result = new NwrWeather { BaseUrl = url };
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            Log("nwr start " + url);
            using var client = LanHttp.Create(TimeSpan.FromSeconds(4), new Uri(url).Host);
            var json = await client.GetStringAsync(url, timeout.Token).ConfigureAwait(false);
            Log("nwr response " + json.Length);
            return Parse(json, url);
        }
        catch (Exception ex)
        {
            Log("nwr failed: " + ex);
            result.Error = ex.Message;
            return result;
        }
    }

    private static void Log(string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"),
                $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch { /* diagnostics */ }
    }

    public static async Task<bool> IsAliveAsync(string baseUrl, CancellationToken ct = default)
    {
        try
        {
            var url = NormalizeBase(baseUrl) + "/api/weather";
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            var json = await WeatherApi.GetStringAsync(url, cts.Token).ConfigureAwait(false);
            return json.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    public static NwrWeather Parse(string json, string baseUrl = "")
    {
        var result = new NwrWeather { BaseUrl = baseUrl };
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("station", out var station) && station.ValueKind == JsonValueKind.Object)
        {
            result.Station = new NwrStation
            {
                Call = Str(station, "call"),
                FreqHz = Long(station, "freq_hz") ?? 0,
                Name = Str(station, "name"),
                Office = Str(station, "office"),
                PowerW = (int)(Long(station, "power_w") ?? 0),
                Lat = Double(station, "lat") ?? 0,
                Lon = Double(station, "lon") ?? 0,
                LastHeard = Time(station, "last_heard"),
                Transcripts = (int)(Long(station, "transcripts") ?? 0),
            };
            result.Heard = result.Station.LastHeard;
        }
        result.Home = Str(root, "home");
        if (root.TryGetProperty("current", out var current) && current.ValueKind == JsonValueKind.Object)
            result.Current = ParseObs(current);
        if (root.TryGetProperty("forecast", out var forecast) && forecast.ValueKind == JsonValueKind.Object)
        {
            result.Zone = Str(forecast, "zone");
            if (forecast.TryGetProperty("periods", out var periods) && periods.ValueKind == JsonValueKind.Array)
                foreach (var period in periods.EnumerateArray())
                    result.Periods.Add(ParsePeriod(period));
        }
        if (root.TryGetProperty("alerts", out var alerts) && alerts.ValueKind == JsonValueKind.Array)
            foreach (var alert in alerts.EnumerateArray())
                result.Alerts.Add(new NwrHazard
                {
                    Event = Str(alert, "event"),
                    Until = Str(alert, "until"),
                    Text = Str(alert, "text"),
                    Heard = Time(alert, "heard"),
                });
        if (root.TryGetProperty("synopsis", out var synopsis) && synopsis.ValueKind == JsonValueKind.Object)
            result.Synopsis = Str(synopsis, "text");
        if (root.TryGetProperty("sun", out var sun) && sun.ValueKind == JsonValueKind.Object)
        {
            result.Sunrise = Str(sun, "sunrise");
            result.Sunset = Str(sun, "sunset");
        }
        if (result.Heard is null && result.Current?.Heard is { } currentHeard) result.Heard = currentHeard;
        return result;
    }

    private static NwrObs ParseObs(JsonElement element) => new()
    {
        Place = Str(element, "place"),
        State = Str(element, "state"),
        Lat = Double(element, "lat") ?? 0,
        Lon = Double(element, "lon") ?? 0,
        ObsTime = Time(element, "obs_time"),
        Heard = Time(element, "heard"),
        Sky = Str(element, "sky"),
        TempF = Int(element, "temp_f"),
        DewF = Int(element, "dewpoint_f"),
        Rh = Int(element, "rh_pct"),
        WindDir = Str(element, "wind_dir"),
        WindMph = Int(element, "wind_mph"),
        PressureInHg = Double(element, "pressure_inhg"),
        PressureTrend = Str(element, "pressure_trend"),
        Regional = Bool(element, "regional") ?? false,
        Text = Str(element, "text"),
    };

    private static NwrPeriod ParsePeriod(JsonElement element) => new()
    {
        Name = Str(element, "name"),
        Date = Str(element, "date"),
        Night = Bool(element, "night") ?? false,
        Text = Str(element, "text"),
        Sky = Str(element, "sky"),
        TempMinF = Int(element, "temp_f_min"),
        TempMaxF = Int(element, "temp_f_max"),
        PopPct = Int(element, "pop_pct"),
        Wind = Str(element, "wind"),
        Heard = Time(element, "heard"),
        Partial = Bool(element, "partial") ?? false,
    };

    public static string Str(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    public static double? Double(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
    }

    public static long? Long(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.Number ? (long)value.GetDouble() : null;
    }

    public static int? Int(JsonElement parent, string name)
    {
        var v = Double(parent, name);
        return v is null ? null : (int)Math.Round(v.Value);
    }

    public static bool? Bool(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value)) return null;
        return value.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };
    }

    public static DateTimeOffset? Time(JsonElement parent, string name)
    {
        var s = Str(parent, name);
        return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value) ? value : null;
    }

    /// <summary>Convert NWR Fahrenheit/mph/inHg into the same shape the online path uses.</summary>
    public static Forecast AsForecast(NwrWeather nwr)
    {
        var fc = new Forecast
        {
            Fetched = nwr.Heard?.ToUnixTimeMilliseconds() ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Provider = "nwr",
            StepH = 1,
            Model = "NOAA Weather Radio",
        };
        if (nwr.Current is { } current)
        {
            var tempK = current.TempF is { } tf ? FToK(tf) : WeatherUnits.Kelvin;
            var dewK = current.DewF is { } df ? FToK(df) : (double?)null;
            var speed = (current.WindMph ?? 0) * 0.44704;
            var dir = WindDegrees(current.WindDir);
            var rh = current.Rh ?? 0;
            var pressure = current.PressureInHg is { } inhg ? inhg * 3386.389 : (double?)null;
            fc.Ts.Add(nwr.Heard?.ToUnixTimeMilliseconds() ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            fc.Temp.Add(tempK);
            fc.Dew.Add(dewK);
            fc.Feels.Add(WeatherUnits.FeelsLikeK(tempK, rh, speed));
            fc.U.Add(-speed * Math.Sin(dir * Math.PI / 180));
            fc.V.Add(-speed * Math.Cos(dir * Math.PI / 180));
            fc.Gust.Add(null);
            fc.Precip.Add(0);
            fc.Snow.Add(0);
            fc.Rh.Add(rh);
            fc.Pressure.Add(pressure);
            fc.PType.Add(0);
            var clouds = SkyClouds(current.Sky);
            fc.LClouds.Add(clouds);
            fc.MClouds.Add(clouds);
            fc.HClouds.Add(clouds);
            fc.Cape.Add(0);
            fc.Code.Add(SkyCode(current.Sky));
            fc.Pop.Add(null);
            fc.Uv.Add(null);
            fc.Vis.Add(null);
        }
        return fc;
    }

    public static List<DailySummary> AsDaily(NwrWeather nwr)
    {
        var byDate = new Dictionary<string, List<NwrPeriod>>();
        var order = new List<string>();
        foreach (var period in nwr.Periods)
        {
            var key = period.Date.Length > 0 ? period.Date : order.Count.ToString(CultureInfo.InvariantCulture);
            if (!byDate.TryGetValue(key, out var list)) { list = []; byDate[key] = list; order.Add(key); }
            list.Add(period);
        }
        var output = new List<DailySummary>();
        foreach (var key in order.Take(5))
        {
            var periods = byDate[key];
            var highs = periods.Where(p => p.TempMaxF is not null).Select(p => p.TempMaxF!.Value).ToList();
            var lows = periods.Where(p => p.TempMinF is not null).Select(p => p.TempMinF!.Value).ToList();
            int? max = highs.Count > 0 ? highs.Max() : null;
            int? min = lows.Count > 0 ? lows.Min() : null;
            var worst = periods.OrderByDescending(p => p.PopPct ?? 0).First();
            var first = periods[0];
            var ts = DateTimeOffset.TryParse(first.Date + "T12:00:00", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d)
                ? d.ToUnixTimeMilliseconds()
                : nwr.Heard?.ToUnixTimeMilliseconds() ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var lowK = min is null ? double.NaN : FToK(min.Value);
            output.Add(new DailySummary
            {
                Ts = ts,
                HiK = max is null ? double.NaN : FToK(max.Value),
                LoK = lowK,
                PrecipM = 0,
                SnowM = 0,
                Gust = 0,
                PopMax = worst.PopPct,
                UvMax = null,
                Frost = min is null ? "" : ForecastShaping.FrostLevel(lowK),
                Glyph = SkyGlyph(worst.Sky),
                Icon = SkyIcon(worst.Sky),
                Text = string.IsNullOrWhiteSpace(worst.Sky) ? worst.Name : SkyText(worst.Sky),
                Steps = periods.Count,
            });
        }
        return output;
    }

    public static double FToK(double f) => (f - 32) * 5.0 / 9.0 + WeatherUnits.Kelvin;

    public static int SkyCode(string sky)
    {
        var s = sky.ToLowerInvariant();
        if (s.Contains("thunder")) return 95;
        if (s.Contains("freezing")) return 66;
        if (s.Contains("snow") || s.Contains("sleet")) return 73;
        if (s.Contains("rain") || s.Contains("shower") || s.Contains("drizzle")) return 63;
        if (s.Contains("fog") || s.Contains("haze") || s.Contains("smoke")) return 45;
        if (s.Contains("overcast")) return 3;
        if (s.Contains("cloudy")) return 2;
        if (s.Contains("fair") || s.Contains("clear") || s.Contains("sunny")) return 0;
        return 2;
    }

    public static int SkyClouds(string sky)
    {
        var s = sky.ToLowerInvariant();
        return s.Contains("overcast") ? 100 : s.Contains("cloudy") ? 75 : s.Contains("partly") ? 45 : s.Contains("fog") ? 60 : 10;
    }

    public static string SkyText(string sky) => sky.Length == 0 ? "—" : char.ToUpperInvariant(sky[0]) + sky[1..];

    public static string SkyGlyph(string sky)
    {
        var s = sky.ToLowerInvariant();
        return s.Contains("thunder") ? "⛈️" : s.Contains("snow") || s.Contains("sleet") ? "❄️"
            : s.Contains("rain") || s.Contains("shower") || s.Contains("drizzle") ? "🌧️"
            : s.Contains("fog") || s.Contains("haze") ? "🌫️"
            : s.Contains("overcast") || s.Contains("cloudy") ? "☁️"
            : s.Contains("partly") ? "⛅" : "☀️";
    }

    public static string SkyIcon(string sky) => SkyGlyph(sky) switch
    {
        "⛈️" => "weather-storm",
        "❄️" => "weather-snow",
        "🌧️" => "weather-showers",
        "🌫️" => "weather-fog",
        "☁️" => "weather-many-clouds",
        "⛅" => "weather-clouds",
        _ => "weather-clear",
    };

    public static double WindDegrees(string dir) => dir.ToLowerInvariant() switch
    {
        "n" or "north" => 0,
        "nne" => 22.5,
        "ne" or "northeast" => 45,
        "ene" => 67.5,
        "e" or "east" => 90,
        "ese" => 112.5,
        "se" or "southeast" => 135,
        "sse" => 157.5,
        "s" or "south" => 180,
        "ssw" => 202.5,
        "sw" or "southwest" => 225,
        "wsw" => 247.5,
        "w" or "west" => 270,
        "wnw" => 292.5,
        "nw" or "northwest" => 315,
        "nnw" => 337.5,
        _ => 0,
    };
}


