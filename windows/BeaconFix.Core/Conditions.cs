namespace BeaconFix.Core;

/// <summary>WMO weather code (Open-Meteo) → icon / text / precipitation type.</summary>
public sealed record WmoInfo(string Icon, string Text, int PType, int Rank, string Glyph);

public static class Conditions
{
    public static WmoInfo? WmoInfo(int? code, bool isDay = true)
    {
        if (code is null) return null;
        var n = isDay ? "" : "-night";
        var dn = isDay ? "-day" : "-night";
        return code switch
        {
            0 => new("weather-clear" + n, "Clear", 0, 0, isDay ? "☀️" : "🌙"),
            1 => new("weather-few-clouds" + n, "Mostly clear", 0, 1, isDay ? "🌤️" : "🌙"),
            2 => new("weather-clouds" + n, "Partly cloudy", 0, 2, isDay ? "⛅" : "☁️"),
            3 => new("weather-many-clouds", "Overcast", 0, 3, "☁️"),
            45 or 48 => new("weather-fog", "Fog", 0, 4, "🌫️"),
            51 or 53 or 55 => new("weather-showers-scattered" + dn, "Drizzle", 1, 5, "🌦️"),
            56 or 57 => new("weather-freezing-rain", "Freezing drizzle", 3, 9, "🌧️❄️"),
            61 => new("weather-showers-scattered" + dn, "Light rain", 1, 6, "🌦️"),
            63 => new("weather-showers" + dn, "Rain", 1, 7, "🌧️"),
            65 => new("weather-showers" + dn, "Heavy rain", 1, 8, "🌧️"),
            66 or 67 => new("weather-freezing-rain", "Freezing rain", 3, 10, "🌧️❄️"),
            71 => new("weather-snow-scattered" + n, "Light snow", 5, 7, "🌨️"),
            73 => new("weather-snow", "Snow", 5, 8, "❄️"),
            75 => new("weather-snow", "Heavy snow", 5, 9, "❄️"),
            77 => new("weather-snow-scattered" + n, "Snow grains", 5, 6, "🌨️"),
            80 => new("weather-showers-scattered" + dn, "Showers", 1, 6, "🌦️"),
            81 => new("weather-showers" + dn, "Heavy showers", 1, 7, "🌧️"),
            82 => new("weather-showers" + dn, "Violent showers", 1, 9, "⛈️"),
            85 => new("weather-snow-scattered" + n, "Snow showers", 5, 7, "🌨️"),
            86 => new("weather-snow", "Heavy snow showers", 5, 8, "❄️"),
            95 => new("weather-storm" + n, "Thunderstorms", 1, 11, "⛈️"),
            96 or 99 => new("weather-storm" + n, "Thunderstorms, hail", 8, 12, "⛈️"),
            _ => null,
        };
    }

    /// <summary>
    /// KDE weather icon for a step. A WMO code wins; otherwise use cloud, precipitation,
    /// snow and CAPE heuristics so Windy/GFS data still renders.
    /// </summary>
    public static string ConditionIcon(ForecastStep p, bool isDay)
    {
        var w = WmoInfo(p.Code, isDay);
        if (w is not null) return w.Icon;
        var precipMm = (p.PrecipM ?? 0) * 1000;
        var snowMm = (p.SnowM ?? 0) * 1000;
        var cloud = Math.Max(p.LClouds ?? 0, Math.Max(p.MClouds ?? 0, (p.HClouds ?? 0) * 0.6));
        var suffix = isDay ? "" : "-night";
        var wet = precipMm >= 0.2 || snowMm >= 0.2 || (p.PType != 0 && precipMm >= 0.05);

        if (wet && (p.Cape ?? 0) >= 800) return "weather-storm" + suffix;
        if (wet)
        {
            if (p.PType == 5 || (snowMm >= 0.2 && snowMm >= precipMm * 0.5))
                return precipMm >= 2 ? "weather-snow" : "weather-snow-scattered" + suffix;
            if (p.PType == 3) return "weather-freezing-rain";
            if (p.PType is 7 or 8) return "weather-hail";
            return precipMm >= 2.5 ? "weather-showers" + (isDay ? "-day" : "-night") : "weather-showers-scattered" + (isDay ? "-day" : "-night");
        }
        if (p.Rh >= 97 && cloud < 60 && (p.TempK ?? 300) < 295) return "weather-fog";
        if (cloud >= 85) return "weather-many-clouds";
        if (cloud >= 55) return "weather-clouds" + suffix;
        if (cloud >= 20) return "weather-few-clouds" + suffix;
        return "weather-clear" + suffix;
    }

    public static string ConditionText(ForecastStep p)
    {
        var w = WmoInfo(p.Code, true);
        if (w is not null) return w.Text;
        var precipMm = (p.PrecipM ?? 0) * 1000;
        var snowMm = (p.SnowM ?? 0) * 1000;
        var cloud = Math.Max(p.LClouds ?? 0, Math.Max(p.MClouds ?? 0, (p.HClouds ?? 0) * 0.6));
        var wet = precipMm >= 0.2 || snowMm >= 0.2;
        if (wet && (p.Cape ?? 0) >= 800) return "Thunderstorms";
        if (wet)
        {
            if (p.PType == 5 || snowMm >= precipMm * 0.5) return precipMm >= 2 ? "Snow" : "Light snow";
            if (p.PType == 3) return "Freezing rain";
            if (p.PType is 7 or 8) return "Sleet";
            return precipMm >= 2.5 ? "Rain" : "Showers";
        }
        if (p.Rh >= 97 && cloud < 60) return "Fog";
        if (cloud >= 85) return "Overcast";
        if (cloud >= 55) return "Cloudy";
        if (cloud >= 20) return "Partly cloudy";
        return "Clear";
    }

    public static string Glyph(ForecastStep p, bool isDay)
    {
        var w = WmoInfo(p.Code, isDay);
        if (w is not null) return w.Glyph;
        var icon = ConditionIcon(p, isDay);
        return icon switch
        {
            "weather-storm" or "weather-storm-night" => "⛈️",
            "weather-snow" or "weather-snow-scattered" or "weather-snow-scattered-night" => "❄️",
            "weather-freezing-rain" => "🌧️❄️",
            "weather-hail" => "🌨️",
            "weather-fog" => "🌫️",
            "weather-showers" or "weather-showers-day" or "weather-showers-night" => "🌧️",
            "weather-showers-scattered" or "weather-showers-scattered-day" or "weather-showers-scattered-night" => "🌦️",
            "weather-many-clouds" => "☁️",
            "weather-clouds" or "weather-clouds-night" => "⛅",
            "weather-few-clouds" or "weather-few-clouds-night" => "🌤️",
            _ => isDay ? "☀️" : "🌙",
        };
    }

    /// <summary>
    /// Maps a KDE/BeaconFix condition icon token + condition text + day/night flag to the exact
    /// weather PNG filename used by taskbar/widget surfaces.
    /// </summary>
    public static string AssetIconFile(string? iconName, string? conditionText, bool? isDay = null)
    {
        var icon = (iconName ?? "").Trim().ToLowerInvariant();
        var text = (conditionText ?? "").Trim().ToLowerInvariant();
        var night = icon.EndsWith("-night", StringComparison.Ordinal) || (isDay == false && !icon.EndsWith("-day", StringComparison.Ordinal));

        if (icon.Contains("storm") || icon.Contains("thunder") || text.Contains("thunder") || text.Contains("storm"))
            return "Thunderstorm.png";
        if (icon.Contains("freezing") || icon.Contains("hail") || icon.Contains("sleet") ||
            text.Contains("freezing") || text.Contains("sleet") || text.Contains("hail"))
            return "Freezing-Rain.png";
        if (icon.Contains("snow") || text.Contains("snow") || text.Contains("blizzard") || text.Contains("flurr"))
            return text.Contains("heavy") || text.Contains("blizzard") || icon == "weather-snow" && text == "heavy snow"
                ? "Heavy-Snow.png"
                : "Light-Snow.png";
        if (icon.Contains("showers-scattered") || icon.Contains("drizzle") || text.Contains("drizzle") || text.Contains("light rain") || text.Contains("shower"))
            return "Shower.png";
        if (icon.Contains("showers") || icon.Contains("rain") || text.Contains("rain"))
            return "Rain.png";
        if (text.Contains("smoke"))
            return "Smoke.png";
        if (icon.Contains("fog") || icon.Contains("haze") || icon.Contains("mist") ||
            text.Contains("fog") || text.Contains("haze") || text.Contains("mist"))
            return "Fog.png";
        if (icon.Contains("many-clouds") || text.Contains("overcast"))
            return "Cloudy.png";
        if (icon.Contains("few-clouds") || text.Contains("mostly clear"))
            return night ? "Mostly-Clear.png" : "Partly-Cloudy.png";
        if (icon.Contains("clouds") || text.Contains("partly") || text.Contains("mostly cloudy") || text.Contains("cloudy"))
            return night ? "Mostly-Clear.png" : (text.Contains("mostly cloudy") ? "Mostly-Cloudy.png" : "Partly-Cloudy.png");
        if (icon.Contains("wind") || text.Contains("wind"))
            return "Windy.png";

        return night ? "Clear.png" : "Sunny.png";
    }
}
