namespace BeaconFix.Core;

/// <summary>Data-driven palette: the card/app background follows the weather that is actually
/// on screen (alert, rain nowcast, heat, cold, day/night, clear/cloud).</summary>
public sealed record WeatherTheme(string Start, string End, string Accent, string Muted, string Glyph);

public static class WeatherThemes
{
    public static WeatherTheme For(WidgetSnapshot snapshot)
    {
        var weather = snapshot.Weather;
        var current = weather.Current;
        var alert = weather.Alerts.FirstOrDefault();
        if (alert is not null && WeatherUnits.SeverityRank(alert.Severity) >= 2)
            return new WeatherTheme("#2A0B12", "#120A16", "#FF6B6B", "#E7B7BC", "⚠️");

        var rain = weather.Rain.Level;
        if (rain is "now" or "soon")
            return new WeatherTheme("#082033", "#0B3A4A", "#4AA3DF", "#B7D7E8", "🌧️");

        var temp = current.TempValue ?? 70;
        if (temp >= 90)
            return new WeatherTheme("#3A1608", "#2A1B08", "#FF9F43", "#F0D0B0", "🔥");
        if (temp <= 35)
            return new WeatherTheme("#071A2E", "#0E2A44", "#8FC9FF", "#C6DDF2", "❄️");

        var condition = current.Condition.ToLowerInvariant();
        if (condition.Contains("snow") || condition.Contains("sleet"))
            return new WeatherTheme("#0C1B2B", "#1B3B52", "#BFE6FF", "#D9ECF8", "❄️");
        if (condition.Contains("thunder") || condition.Contains("storm"))
            return new WeatherTheme("#140B24", "#1E1238", "#B28DFF", "#D8C8F5", "⛈️");
        if (condition.Contains("rain") || condition.Contains("shower") || condition.Contains("drizzle"))
            return new WeatherTheme("#081A27", "#103545", "#55B7E8", "#B9D9E9", "🌧️");
        if (condition.Contains("fog") || condition.Contains("haze"))
            return new WeatherTheme("#1A1E24", "#2A3038", "#B8C4D2", "#D4DBE4", "🌫️");
        if (condition.Contains("cloud") || condition.Contains("overcast"))
            return new WeatherTheme("#101A27", "#223247", "#9FB8D6", "#C8D5E5", "☁️");

        return weather.IsDay
            ? new WeatherTheme("#071E33", "#0B3550", "#FFD166", "#CFE9F7", "☀️")
            : new WeatherTheme("#070B1C", "#111A3A", "#9BB8FF", "#C6D2F0", "🌙");
    }
}
