using System.Globalization;
using System.Text.Json;

namespace BeaconFix.Core;

public sealed class Forecast
{
    public long Fetched { get; set; }
    public string Provider { get; set; } = "open-meteo";
    public int StepH { get; set; } = 1;
    public string Model { get; set; } = "best match";
    public string Warning { get; set; } = "";
    public double? Lat { get; set; }
    public double? Lon { get; set; }
    public List<long> Ts { get; } = [];
    public List<double?> Temp { get; } = [];
    public List<double?> Dew { get; } = [];
    public List<double?> Feels { get; } = [];
    public List<double?> U { get; } = [];
    public List<double?> V { get; } = [];
    public List<double?> Gust { get; } = [];
    public List<double?> Precip { get; } = [];
    public List<double?> Snow { get; } = [];
    public List<double?> Rh { get; } = [];
    public List<double?> Pressure { get; } = [];
    public List<int?> PType { get; } = [];
    public List<double?> LClouds { get; } = [];
    public List<double?> MClouds { get; } = [];
    public List<double?> HClouds { get; } = [];
    public List<double?> Cape { get; } = [];
    public List<int?> Code { get; } = [];
    public List<double?> Pop { get; } = [];
    public List<double?> Uv { get; } = [];
    public List<double?> Vis { get; } = [];

    public int Count => Ts.Count;
    public bool Loaded => Ts.Count > 0;

    public long StepMs => Math.Max(1, StepH) * 3_600_000L;

    public int NowIndex(long? nowMs = null)
    {
        if (Ts.Count == 0) return -1;
        var t = nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var half = StepMs / 2.0;
        var best = 0;
        for (var i = 0; i < Ts.Count; i++)
        {
            if (Ts[i] <= t + half) best = i;
            else break;
        }
        return best;
    }

    private static double? At(List<double?> values, int index)
        => index >= 0 && index < values.Count && values[index] is { } v && !double.IsNaN(v) ? v : null;

    private static int? At(List<int?> values, int index)
        => index >= 0 && index < values.Count ? values[index] : null;

    public ForecastStep? StepAt(int index)
    {
        if (index < 0 || index >= Ts.Count) return null;
        var u = At(U, index) ?? 0;
        var v = At(V, index) ?? 0;
        var p = new ForecastStep
        {
            Ts = Ts[index],
            TempK = At(Temp, index),
            DewK = At(Dew, index),
            U = u,
            V = v,
            Gust = At(Gust, index),
            PrecipM = At(Precip, index) ?? 0,
            SnowM = At(Snow, index) ?? 0,
            Rh = At(Rh, index) ?? 0,
            Pressure = At(Pressure, index),
            PType = At(PType, index) ?? 0,
            LClouds = At(LClouds, index) ?? 0,
            MClouds = At(MClouds, index) ?? 0,
            HClouds = At(HClouds, index) ?? 0,
            Cape = At(Cape, index) ?? 0,
            Code = At(Code, index),
            Pop = At(Pop, index),
            Uv = At(Uv, index),
            Vis = At(Vis, index),
        };
        p.WindMs = WeatherUnits.WindSpeedMs(p.U, p.V);
        var feels = At(Feels, index);
        p.FeelsK = feels ?? WeatherUnits.FeelsLikeK(p.TempK ?? WeatherUnits.Kelvin, p.Rh, p.WindMs);
        return p;
    }

    public int StepsPerDay() => Math.Max(1, (int)WeatherUnits.JsRound(24.0 / Math.Max(1, StepH)));

    public List<ForecastStep> Hourly(int? count = null)
    {
        var output = new List<ForecastStep>();
        var i0 = NowIndex();
        if (i0 < 0) return output;
        var wanted = count ?? StepsPerDay();
        for (var i = i0; i < Ts.Count && output.Count < wanted; i++)
        {
            var step = StepAt(i);
            if (step is not null) output.Add(step);
        }
        return output;
    }

    public List<DailySummary> Daily(int days = 5, long? nowMs = null)
    {
        var output = new List<DailySummary>();
        var now = nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var i0 = NowIndex(now);
        if (i0 < 0) return output;

        var nowStepTs = Ts[i0];
        var todayDate = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(nowStepTs).ToLocalTime().DateTime);
        var startIdx = i0;
        while (startIdx > 0)
        {
            var prevDate = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(Ts[startIdx - 1]).ToLocalTime().DateTime);
            if (prevDate == todayDate) startIdx--;
            else break;
        }

        var byDay = new Dictionary<DateOnly, List<ForecastStep>>();
        var order = new List<DateOnly>();
        for (var i = startIdx; i < Ts.Count; i++)
        {
            var p = StepAt(i);
            if (p is null) continue;
            var key = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(p.Ts).ToLocalTime().DateTime);
            if (!byDay.TryGetValue(key, out var list))
            {
                list = [];
                byDay[key] = list;
                order.Add(key);
            }
            list.Add(p);
        }

        var minFullDaySteps = Math.Max(4, StepsPerDay() / 2);

        foreach (var key in order)
        {
            if (output.Count >= days) break;
            var steps = byDay[key];
            var isToday = key == todayDate;
            double hi = double.MinValue, lo = double.MaxValue, precip = 0, snow = 0, gust = 0;
            double? popMax = null, uvMax = null;
            ForecastStep? worst = null;
            var worstScore = double.MinValue;
            ForecastStep? fallbackWorst = null;
            var fallbackScore = double.MinValue;

            foreach (var q in steps)
            {
                var temp = q.TempK ?? double.NaN;
                if (!double.IsNaN(temp))
                {
                    if (temp > hi) hi = temp;
                    if (temp < lo) lo = temp;
                }
                precip += q.PrecipM ?? 0;
                snow += q.SnowM ?? 0;
                if ((q.Gust ?? 0) > gust) gust = q.Gust ?? 0;
                if (q.Pop is { } pop && (popMax is null || pop > popMax)) popMax = pop;
                if (q.Uv is { } uv && (uvMax is null || uv > uvMax)) uvMax = uv;

                var hour = DateTimeOffset.FromUnixTimeMilliseconds(q.Ts).ToLocalTime().Hour;
                var dayWeight = hour is >= 9 and <= 18 ? 1.5 : 1.0;
                var w = Conditions.WmoInfo(q.Code, true);
                var cloud = Math.Max(q.LClouds ?? 0, Math.Max(q.MClouds ?? 0, (q.HClouds ?? 0) * 0.6));
                var score = (((q.PrecipM ?? 0) + (q.SnowM ?? 0)) * 1000 * 10 + cloud / 10 + (w?.Rank ?? 0) * 2) * dayWeight;
                if (score > fallbackScore) { fallbackScore = score; fallbackWorst = q; }
                if ((!isToday || q.Ts >= nowStepTs) && score > worstScore) { worstScore = score; worst = q; }
            }

            // If a provider lacks past hours late in the evening (< half a day of steps in Today),
            // expand Today's Hi/Lo across the rolling 24-hour window so it never collapses to a 1-2h stub.
            if (isToday && steps.Count < minFullDaySteps)
            {
                var rollingEndTs = nowStepTs + 86_400_000L;
                for (var i = i0; i < Ts.Count && Ts[i] <= rollingEndTs; i++)
                {
                    if (Temp[i] is { } tk && !double.IsNaN(tk))
                    {
                        if (tk > hi) hi = tk;
                        if (tk < lo) lo = tk;
                    }
                }
            }

            worst ??= fallbackWorst;
            if (worst is null) continue;
            if (hi == double.MinValue || double.IsInfinity(hi)) hi = worst.TempK ?? WeatherUnits.Kelvin;
            if (lo == double.MaxValue || double.IsInfinity(lo)) lo = hi;
            output.Add(new DailySummary
            {
                Ts = steps[0].Ts,
                HiK = hi,
                LoK = lo,
                PrecipM = precip,
                SnowM = snow,
                Gust = gust,
                PopMax = popMax,
                UvMax = uvMax,
                Frost = ForecastShaping.FrostLevel(lo),
                Icon = Conditions.ConditionIcon(worst, true),
                Glyph = Conditions.Glyph(worst, true),
                Text = Conditions.ConditionText(worst),
                Steps = steps.Count,
            });
        }
        return output;
    }
}

public sealed class ForecastStep
{
    public long Ts { get; set; }
    public double? TempK { get; set; }
    public double? DewK { get; set; }
    public double U { get; set; }
    public double V { get; set; }
    public double? Gust { get; set; }
    public double? PrecipM { get; set; }
    public double? SnowM { get; set; }
    public double Rh { get; set; }
    public double? Pressure { get; set; }
    public int PType { get; set; }
    public double? LClouds { get; set; }
    public double? MClouds { get; set; }
    public double? HClouds { get; set; }
    public double? Cape { get; set; }
    public int? Code { get; set; }
    public double? Pop { get; set; }
    public double? Uv { get; set; }
    public double? Vis { get; set; }
    public double WindMs { get; set; }
    public double FeelsK { get; set; }
    public string Condition => Conditions.ConditionText(this);
}

public sealed class DailySummary
{
    public long Ts { get; set; }
    public double HiK { get; set; }
    public double LoK { get; set; }
    public double PrecipM { get; set; }
    public double SnowM { get; set; }
    public double Gust { get; set; }
    public double? PopMax { get; set; }
    public double? UvMax { get; set; }
    public string Frost { get; set; } = "";
    public string Icon { get; set; } = "";
    public string Glyph { get; set; } = "";
    public string Text { get; set; } = "";
    public int Steps { get; set; }
}

public static class ForecastShaping
{
    public const string OpenMeteoHourly =
        "temperature_2m,relative_humidity_2m,dew_point_2m,apparent_temperature," +
        "precipitation_probability,rain,showers,snowfall,weather_code,pressure_msl," +
        "cloud_cover_low,cloud_cover_mid,cloud_cover_high,visibility," +
        "wind_speed_10m,wind_direction_10m,wind_gusts_10m,uv_index,cape";

    public static string OpenMeteoUrl(double lat, double lon) =>
        "https://api.open-meteo.com/v1/forecast?latitude=" + lat.ToString("0.0000", CultureInfo.InvariantCulture) +
        "&longitude=" + lon.ToString("0.0000", CultureInfo.InvariantCulture) +
        "&hourly=" + OpenMeteoHourly +
        "&wind_speed_unit=ms&timezone=auto&timeformat=unixtime&past_hours=24&forecast_hours=144";

    public static Forecast ShapeOpenMeteo(string json, int maxSteps = 168)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("hourly", out var h))
            throw new FormatException("Open-Meteo reply has no hourly block");

        var time = ReadLongs(h, "time");
        var n = Math.Min(time.Count, maxSteps);
        var fc = new Forecast { Fetched = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Provider = "open-meteo", StepH = 1, Model = "best match" };
        for (var i = 0; i < n; i++)
        {
            var tc = ReadDouble(h, "temperature_2m", i);
            var dc = ReadDouble(h, "dew_point_2m", i);
            var ac = ReadDouble(h, "apparent_temperature", i);
            var spd = ReadDouble(h, "wind_speed_10m", i);
            var dir = ReadDouble(h, "wind_direction_10m", i);
            var rain = (ReadDouble(h, "rain", i) ?? 0) + (ReadDouble(h, "showers", i) ?? 0);
            var snowCm = ReadDouble(h, "snowfall", i) ?? 0;
            var code = (int?)ReadDouble(h, "weather_code", i);
            var w = Conditions.WmoInfo(code, true);
            var pmsl = ReadDouble(h, "pressure_msl", i);
            fc.Ts.Add(time[i] * 1000);
            fc.Temp.Add(tc is null ? null : Round3(tc.Value + WeatherUnits.Kelvin));
            fc.Dew.Add(dc is null ? null : Round3(dc.Value + WeatherUnits.Kelvin));
            fc.Feels.Add(ac is null ? null : Round3(ac.Value + WeatherUnits.Kelvin));
            fc.U.Add(spd is null || dir is null ? null : Round3(-spd.Value * Math.Sin(dir.Value * Math.PI / 180)));
            fc.V.Add(spd is null || dir is null ? null : Round3(-spd.Value * Math.Cos(dir.Value * Math.PI / 180)));
            fc.Gust.Add(Round3(ReadDouble(h, "wind_gusts_10m", i)));
            fc.Precip.Add(Round3(rain / 1000));
            // Open-Meteo reports snowfall in cm; / 1000 gives water-equivalent metres (~10:1 snow ratio)
            // when combined with rain/showers in 24 h precip totals.
            fc.Snow.Add(Round3(snowCm / 1000));
            fc.Rh.Add(ReadDouble(h, "relative_humidity_2m", i));
            fc.Pressure.Add(pmsl is null ? null : WeatherUnits.JsRound(pmsl.Value * 100));
            fc.PType.Add(w?.PType ?? 0);
            fc.LClouds.Add(ReadDouble(h, "cloud_cover_low", i));
            fc.MClouds.Add(ReadDouble(h, "cloud_cover_mid", i));
            fc.HClouds.Add(ReadDouble(h, "cloud_cover_high", i));
            fc.Cape.Add(ReadDouble(h, "cape", i));
            fc.Code.Add(code);
            fc.Pop.Add(ReadDouble(h, "precipitation_probability", i));
            fc.Uv.Add(Round3(ReadDouble(h, "uv_index", i)));
            fc.Vis.Add(ReadDouble(h, "visibility", i));
        }
        return fc;
    }

    /// <summary>Shape a Windy point-forecast reply (GFS, 3-hourly, precipitation in metres).</summary>
    public static Forecast ShapeWindy(string json, int maxSteps = 48)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var fc = new Forecast
        {
            Fetched = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Provider = "windy",
            StepH = 3,
            Model = root.TryGetProperty("model", out var model) ? model.GetString() ?? "gfs" : "gfs",
            Warning = root.TryGetProperty("warning", out var warning) ? warning.GetString() ?? "" : "",
        };
        if (!root.TryGetProperty("ts", out var tsArray) || tsArray.ValueKind != JsonValueKind.Array)
            throw new FormatException("Windy reply has no ts array");
        var ts = new List<long>();
        foreach (var e in tsArray.EnumerateArray())
        {
            var value = e.GetDouble();
            ts.Add(value < 1e12 ? (long)(value * 1000) : (long)value);
        }
        var n = Math.Min(ts.Count, maxSteps);
        string[] doubles = ["temp-surface", "dewpoint-surface", "wind_u-surface", "wind_v-surface", "gust-surface", "past3hprecip-surface", "past3hsnowprecip-surface", "rh-surface", "pressure-surface", "ptype-surface", "lclouds-surface", "mclouds-surface", "hclouds-surface", "cape-surface"];
        var arrays = doubles.ToDictionary(k => k, k => ReadDoubleArray(root, k));
        for (var i = 0; i < n; i++)
        {
            double? Get(string key) => i < arrays[key].Count ? arrays[key][i] : null;
            fc.Ts.Add(ts[i]);
            fc.Temp.Add(Round3(Get("temp-surface")));
            fc.Dew.Add(Round3(Get("dewpoint-surface")));
            fc.Feels.Add(null);
            fc.U.Add(Round3(Get("wind_u-surface")));
            fc.V.Add(Round3(Get("wind_v-surface")));
            fc.Gust.Add(Round3(Get("gust-surface")));
            fc.Precip.Add(Round3(Get("past3hprecip-surface")));
            fc.Snow.Add(Round3(Get("past3hsnowprecip-surface")));
            fc.Rh.Add(Get("rh-surface"));
            fc.Pressure.Add(Get("pressure-surface"));
            fc.PType.Add((int?)Get("ptype-surface") ?? 0);
            fc.LClouds.Add(Get("lclouds-surface"));
            fc.MClouds.Add(Get("mclouds-surface"));
            fc.HClouds.Add(Get("hclouds-surface"));
            fc.Cape.Add(Get("cape-surface"));
            fc.Code.Add(null);
            fc.Pop.Add(null);
            fc.Uv.Add(null);
            fc.Vis.Add(null);
        }
        return fc;
    }

    public static string ProviderLabel(Forecast? fc) => fc is null ? "" :
        fc.Provider == "open-meteo" ? "Open-Meteo (best-match models)" : "GFS via Windy";

    public static string FrostLevel(double? k)
    {
        if (k is null || double.IsNaN(k.Value)) return "";
        var c = WeatherUnits.ToCelsius(k.Value);
        return c <= -2.2 ? "hard freeze" : c <= 0.25 ? "freeze" : c <= 2.0 ? "frost" : "";
    }

    public static FrostOutlook FrostOutlook(Forecast fc, long? nowMs = null)
    {
        if (!fc.Loaded) return new FrostOutlook("", null, 0, "");
        var now = nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var local = DateTimeOffset.FromUnixTimeMilliseconds(now).ToLocalTime();
        var end = new DateTimeOffset(local.Year, local.Month, local.Day, 10, 0, 0, local.Offset).ToUnixTimeMilliseconds();
        if (end <= now) end += 86_400_000;
        double? minK = null;
        long at = 0;
        for (var i = 0; i < fc.Ts.Count; i++)
        {
            if (fc.Ts[i] < now - fc.StepMs || fc.Ts[i] > end) continue;
            if (fc.Temp[i] is { } temp && (minK is null || temp < minK)) { minK = temp; at = fc.Ts[i]; }
        }
        var level = FrostLevel(minK);
        var word = level switch
        {
            "hard freeze" => "Hard freeze",
            "freeze" => "Freeze",
            "frost" => "Frost possible",
            _ => "",
        };
        var hour = local.Hour;
        var when = hour >= 10 || hour < 4 ? "tonight" : "this morning";
        return new FrostOutlook(level, minK, at, word.Length > 0 ? $"{word} {when}" : "");
    }

    /// <summary>
    /// Finds the next (or currently active) sub-freezing stretch (≤ 0°C / 32°F) within lookaheadHours
    /// and computes when it begins, when it thaws, how many hours it stays ≤ freezing, and its minimum Kelvin temp.
    /// </summary>
    public static FreezeWindow AnalyzeFreeze(Forecast fc, long? nowMs = null, int lookaheadHours = 36)
    {
        if (!fc.Loaded) return FreezeWindow.None;

        const double FreezeThresholdC = 0.25;     // ≤ 32.4°F (anything displaying as ≤ 32°F / 0°C)
        const double HardFreezeThresholdC = -2.2; // ≤ 28°F

        var now = nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var i0 = fc.NowIndex(now);
        if (i0 < 0) return FreezeWindow.None;

        var horizonMs = now + Math.Max(6, lookaheadHours) * 3_600_000L;
        var startIdx = -1;
        for (var i = i0; i < fc.Ts.Count && fc.Ts[i] <= horizonMs; i++)
        {
            if (fc.Temp[i] is { } tk && !double.IsNaN(tk) && WeatherUnits.ToCelsius(tk) <= FreezeThresholdC)
            {
                startIdx = i;
                break;
            }
        }

        if (startIdx < 0) return FreezeWindow.None;

        var activeNow = startIdx == i0;
        var minK = double.MaxValue;
        var lastFreezeIdx = startIdx;
        var thawIdx = fc.Ts.Count;
        var consecutiveNulls = 0;

        for (var j = startIdx; j < fc.Ts.Count; j++)
        {
            if (fc.Temp[j] is { } tk && !double.IsNaN(tk))
            {
                consecutiveNulls = 0;
                if (WeatherUnits.ToCelsius(tk) <= FreezeThresholdC)
                {
                    if (tk < minK) minK = tk;
                    lastFreezeIdx = j;
                }
                else
                {
                    thawIdx = j;
                    break;
                }
            }
            else if (++consecutiveNulls >= 2)
            {
                thawIdx = j;
                break;
            }
        }

        var startTs = fc.Ts[startIdx];
        var thawTs = thawIdx < fc.Ts.Count ? fc.Ts[thawIdx] : fc.Ts[lastFreezeIdx] + fc.StepMs;
        var effectiveStartMs = activeNow ? Math.Min(thawTs - 1_800_000L, Math.Max(startTs, now)) : startTs;
        var durationHours = Math.Max(Math.Max(1, fc.StepH), (int)Math.Round((thawTs - effectiveStartMs) / 3_600_000.0));
        var hoursUntil = activeNow ? 0 : Math.Max(1, (int)Math.Round((startTs - now) / 3_600_000.0));
        var hardFreeze = WeatherUnits.ToCelsius(minK) <= HardFreezeThresholdC;
        var openEnded = thawIdx >= fc.Ts.Count;

        return new FreezeWindow(
            HasFreeze: true,
            ActiveNow: activeNow,
            HardFreeze: hardFreeze,
            OpenEnded: openEnded,
            StartTs: startTs,
            ThawTs: thawTs,
            HoursUntil: hoursUntil,
            DurationHours: durationHours,
            MinK: minK);
    }

    private static double? Round3(double? value) => value is null ? null : WeatherUnits.JsRound(value.Value * 1000) / 1000.0;

    private static List<long> ReadLongs(JsonElement parent, string name)
    {
        var list = new List<long>();
        if (!parent.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in array.EnumerateArray()) list.Add((long)e.GetDouble());
        return list;
    }

    private static double? ReadDouble(JsonElement parent, string name, int index)
    {
        if (!parent.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array) return null;
        if (index < 0 || index >= array.GetArrayLength()) return null;
        var e = array[index];
        if (e.ValueKind != JsonValueKind.Number) return null;
        var value = e.GetDouble();
        return double.IsNaN(value) ? null : value;
    }

    private static List<double?> ReadDoubleArray(JsonElement parent, string name)
    {
        var list = new List<double?>();
        if (!parent.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in array.EnumerateArray())
            list.Add(e.ValueKind == JsonValueKind.Number ? e.GetDouble() : null);
        return list;
    }
}

public sealed record FrostOutlook(string Level, double? MinK, long At, string Text);

public sealed record FreezeWindow(
    bool HasFreeze,
    bool ActiveNow,
    bool HardFreeze,
    bool OpenEnded,
    long StartTs,
    long ThawTs,
    int HoursUntil,
    int DurationHours,
    double? MinK)
{
    public static readonly FreezeWindow None = new(false, false, false, false, 0, 0, 0, 0, null);
}
