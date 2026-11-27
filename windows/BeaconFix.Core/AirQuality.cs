using System.Globalization;
using System.Text.Json;

namespace BeaconFix.Core;

public sealed record PollenInfo(string Kind, double Value, string Level);

public sealed class AirQuality
{
    public long Fetched { get; set; }
    public double? Aqi { get; set; }
    public double? Pm25 { get; set; }
    public double? Pm10 { get; set; }
    public double? Ozone { get; set; }
    public PollenInfo? Pollen { get; set; }
}

public static class AirQualityApi
{
    public const string CurrentVariables =
        "us_aqi,pm2_5,pm10,ozone,alder_pollen,birch_pollen,grass_pollen,mugwort_pollen,olive_pollen,ragweed_pollen";

    public static string Url(double lat, double lon) =>
        "https://air-quality-api.open-meteo.com/v1/air-quality?latitude=" +
        lat.ToString("0.0000", CultureInfo.InvariantCulture) + "&longitude=" +
        lon.ToString("0.0000", CultureInfo.InvariantCulture) +
        "&current=" + CurrentVariables + "&timezone=auto";

    public static AirQuality Shape(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("current", out var current) || current.ValueKind != JsonValueKind.Object)
            return new AirQuality { Fetched = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };

        double? N(string key) => current.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

        var kinds = new (string Key, string Label)[]
        {
            ("alder_pollen", "Alder"), ("birch_pollen", "Birch"), ("grass_pollen", "Grass"),
            ("mugwort_pollen", "Mugwort"), ("olive_pollen", "Olive"), ("ragweed_pollen", "Ragweed"),
        };
        PollenInfo? pollen = null;
        foreach (var (key, label) in kinds)
        {
            var value = N(key);
            if (value is not null && (pollen is null || value > pollen.Value))
                pollen = new PollenInfo(label, value.Value, "low");
        }
        if (pollen is not null)
        {
            var level = pollen.Value >= 200 ? "very high" : pollen.Value >= 50 ? "high" : pollen.Value >= 10 ? "moderate" : "low";
            pollen = pollen with { Level = level };
        }
        return new AirQuality
        {
            Fetched = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Aqi = N("us_aqi"),
            Pm25 = N("pm2_5"),
            Pm10 = N("pm10"),
            Ozone = N("ozone"),
            Pollen = pollen,
        };
    }
}
