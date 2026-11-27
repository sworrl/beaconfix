using System.Globalization;

namespace BeaconFix.Core;

/// <summary>Unit conversion and display formatting shared by the desktop app and widget cards.</summary>
public static class WeatherUnits
{
    public const double Kelvin = 273.15;
    public const int Imperial = 0;
    public const int Metric = 1;

    public static long JsRound(double value) => (long)Math.Floor(value + 0.5);

    public static double ToCelsius(double k) => k - Kelvin;
    public static double ToFahrenheit(double k) => (k - Kelvin) * 9.0 / 5.0 + 32.0;
    public static double ToDisplayTemp(double k, int units) => units == Metric ? ToCelsius(k) : ToFahrenheit(k);
    public static string TempSymbol(int units) => units == Metric ? "°C" : "°F";

    public static string FmtTemp(double? k, int units, bool withSymbol = true)
    {
        if (k is null || double.IsNaN(k.Value)) return "—";
        var value = JsRound(ToDisplayTemp(k.Value, units));
        return withSymbol ? $"{value}{TempSymbol(units)}" : $"{value}°";
    }

    public static double WindSpeedMs(double u, double v) => Math.Sqrt(u * u + v * v);

    public static string WindUnitFor(int units, int windUnit) => windUnit switch
    {
        1 => "mph",
        2 => "km/h",
        3 => "kt",
        4 => "m/s",
        _ => units == Metric ? "km/h" : "mph",
    };

    public static double WindConv(double metresPerSecond, string unit) => unit switch
    {
        "mph" => metresPerSecond * 2.23694,
        "km/h" => metresPerSecond * 3.6,
        "kt" => metresPerSecond * 1.94384,
        _ => metresPerSecond,
    };

    public static string FmtWind(double? ms, int units, int windUnit, bool withUnit = true)
    {
        if (ms is null || double.IsNaN(ms.Value)) return "—";
        var unit = WindUnitFor(units, windUnit);
        var value = JsRound(WindConv(ms.Value, unit));
        return withUnit ? $"{value} {unit}" : $"{value}";
    }

    /// <summary>Meteorological convention: the direction the wind blows FROM.</summary>
    public static double WindDirDeg(double u, double v) => (Math.Atan2(-u, -v) * 180.0 / Math.PI + 360.0) % 360.0;

    private static readonly string[] Compass16 =
    [
        "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE",
        "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW",
    ];

    public static string WindDir(double u, double v) => Compass16[(int)(JsRound(WindDirDeg(u, v) / 22.5) % 16)];

    public static double PrecipMm(double metres) => metres * 1000.0;

    public static string FmtPrecip(double? metres, int units)
    {
        if (metres is null || double.IsNaN(metres.Value)) return "—";
        var mm = PrecipMm(metres.Value);
        if (units == Metric) return mm < 10 ? $"{mm:0.0} mm" : $"{JsRound(mm)} mm";
        var inch = mm / 25.4;
        return (inch < 0.005 ? "0" : inch.ToString("0.00", CultureInfo.InvariantCulture)) + " in";
    }

    public static string FmtPressure(double? pascals, int units)
    {
        if (pascals is null || double.IsNaN(pascals.Value)) return "—";
        return units == Metric
            ? $"{JsRound(pascals.Value / 100.0)} hPa"
            : (pascals.Value * 0.0002953).ToString("0.00", CultureInfo.InvariantCulture) + " inHg";
    }

    /// <summary>
    /// Heat index (Rothfusz) above 27 °C with RH ≥ 40 %, wind chill (JAG/TI) at or below
    /// 10 °C with wind &gt; 4.8 km/h, otherwise the air temperature. Returns kelvin.
    /// </summary>
    public static double FeelsLikeK(double k, double rh, double windMs)
    {
        var tc = ToCelsius(k);
        var tf = ToFahrenheit(k);
        var kmh = windMs * 3.6;
        if (tc >= 27 && rh >= 40)
        {
            var hi = -42.379 + 2.04901523 * tf + 10.14333127 * rh - 0.22475541 * tf * rh
                     - 0.00683783 * tf * tf - 0.05481717 * rh * rh + 0.00122874 * tf * tf * rh
                     + 0.00085282 * tf * rh * rh - 0.00000199 * tf * tf * rh * rh;
            return (hi - 32) * 5.0 / 9.0 + Kelvin;
        }
        if (tc <= 10 && kmh > 4.8)
        {
            var wc = 13.12 + 0.6215 * tc - 11.37 * Math.Pow(kmh, 0.16) + 0.3965 * tc * Math.Pow(kmh, 0.16);
            return wc + Kelvin;
        }
        return k;
    }

    public static UvInfo UvInfo(double? uv)
    {
        if (uv is null || double.IsNaN(uv.Value)) return new UvInfo("", "", -1);
        var r = JsRound(uv.Value);
        return r >= 11 ? new UvInfo("Extreme", "#8f3f97", 5)
            : r >= 8 ? new UvInfo("Very high", "#d7263d", 4)
            : r >= 6 ? new UvInfo("High", "#f0562e", 3)
            : r >= 3 ? new UvInfo("Moderate", "#d4a800", 2)
            : new UvInfo("Low", "#3fa34d", 1);
    }

    public static string FmtVis(double? metres, int units)
    {
        if (metres is null || double.IsNaN(metres.Value)) return "—";
        if (units == Metric)
            return metres.Value >= 20000 ? "20+ km"
                : (metres.Value < 10000 ? (metres.Value / 1000).ToString("0.0", CultureInfo.InvariantCulture) : JsRound(metres.Value / 1000).ToString()) + " km";
        var mi = metres.Value / 1609.344;
        return mi >= 10 ? "10+ mi"
            : (mi < 3 ? mi.ToString("0.0", CultureInfo.InvariantCulture) : JsRound(mi).ToString()) + " mi";
    }

    public static AqiInfo AqiInfo(double? aqi)
    {
        if (aqi is null || double.IsNaN(aqi.Value)) return new AqiInfo("", "", -1);
        return aqi.Value > 300 ? new AqiInfo("Hazardous", "#7e0023", 5)
            : aqi.Value > 200 ? new AqiInfo("Very unhealthy", "#8f3f97", 4)
            : aqi.Value > 150 ? new AqiInfo("Unhealthy", "#d7263d", 3)
            : aqi.Value > 100 ? new AqiInfo("Unhealthy for sensitive groups", "#f0562e", 2)
            : aqi.Value > 50 ? new AqiInfo("Moderate", "#d4a800", 1)
            : new AqiInfo("Good", "#3fa34d", 0);
    }

    public static int SeverityRank(string? severity) => severity switch
    {
        "Extreme" => 4,
        "Severe" => 3,
        "Moderate" => 2,
        "Minor" => 1,
        _ => 0,
    };

    public static string SeverityColor(string? severity) => severity switch
    {
        "Extreme" => "#d7263d",
        "Severe" => "#f0562e",
        "Moderate" => "#f2a900",
        "Minor" => "#e5d352",
        _ => "#8a8f98",
    };

    public static string AlertUrgency(string? severity) => SeverityRank(severity) >= 3 ? "critical" : "normal";

    public static string FmtClock(DateTimeOffset? value, bool clock24)
    {
        if (value is null) return "—";
        var local = value.Value.ToLocalTime();
        return clock24
            ? local.ToString("HH:mm", CultureInfo.InvariantCulture)
            : local.ToString("h:mm tt", CultureInfo.InvariantCulture);
    }

    public static string FmtHour(long unixMs, bool clock24)
    {
        var local = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime();
        return clock24
            ? local.ToString("HH:00", CultureInfo.InvariantCulture)
            : local.ToString("h tt", CultureInfo.InvariantCulture);
    }

    private static readonly string[] DayNames = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    public static string FmtDay(long unixMs) => DayNames[(int)DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime().DayOfWeek];

    public static string RelAge(long unixMs)
    {
        if (unixMs <= 0) return "";
        var seconds = JsRound((DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - unixMs) / 1000.0);
        if (seconds < 90) return "just now";
        if (seconds < 5400) return $"{JsRound(seconds / 60.0)} min ago";
        if (seconds < 172800) return $"{JsRound(seconds / 3600.0)} h ago";
        return $"{JsRound(seconds / 86400.0)} d ago";
    }

    public static double? NumOrNull(double? value) => value is null || double.IsNaN(value.Value) ? null : value;
}

public sealed record UvInfo(string Label, string Color, int Rank);
public sealed record AqiInfo(string Label, string Color, int Rank);
