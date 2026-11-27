namespace BeaconFix.Core;

public sealed record LocationFix(double Lat, double Lon, double Accuracy);

public sealed record LocationDecision(string Action, double DistanceKm, string Reason);

public sealed record NearestPlace(string Name, string Place, double Km, string State);

public static class Locations
{
    public const long TrustWindowMs = 6 * 3_600_000L;

    public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double radius = 6371;
        const double d2r = Math.PI / 180.0;
        var dLat = (lat2 - lat1) * d2r;
        var dLon = (lon2 - lon1) * d2r;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * d2r) * Math.Cos(lat2 * d2r) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * radius * Math.Asin(Math.Sqrt(a));
    }

    /// <summary>
    /// A coarse fix (for example IP geolocation) must never replace a precise fix that is
    /// still fresh. Returns apply, refresh (same place) or keep.
    /// </summary>
    public static LocationDecision Decision(double currentLat, double currentLon, double currentAccuracy, long currentTimeMs, LocationFix fix, long? nowMs = null)
    {
        var now = nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var distance = DistanceKm(currentLat, currentLon, fix.Lat, fix.Lon);
        var fixAccuracy = fix.Accuracy > 0 ? fix.Accuracy : 5000;
        var currentAcc = currentAccuracy;
        var fresh = currentAcc > 0 && currentTimeMs > 0 && now - currentTimeMs < TrustWindowMs;
        var muchWorse = currentAcc > 0 && fixAccuracy > Math.Max(currentAcc * 10, 2000);
        if (fresh && muchWorse)
        {
            return new LocationDecision("keep", distance,
                $"ignored a ±{(fixAccuracy < 1000 ? WeatherUnits.JsRound(fixAccuracy) + " m" : WeatherUnits.JsRound(fixAccuracy / 1000) + " km")} fix " +
                $"{WeatherUnits.JsRound(distance)} km away; keeping the ±" +
                $"{(currentAcc < 1000 ? WeatherUnits.JsRound(currentAcc) + " m" : WeatherUnits.JsRound(currentAcc / 1000) + " km")} fix");
        }
        if (distance < 1.0) return new LocationDecision("refresh", distance, "");
        return new LocationDecision("apply", distance, "");
    }

    /// <summary>A city counts as 1.5× closer than a town, so a big neighbour beats a nearer small town.</summary>
    public static NearestPlace? PickNearestPlace(IEnumerable<OsmPlace> elements, double lat, double lon)
    {
        NearestPlace? best = null;
        var bestScore = double.MaxValue;
        foreach (var element in elements)
        {
            if (string.IsNullOrEmpty(element.Name) || element.Lat is null || element.Lon is null) continue;
            var distance = DistanceKm(lat, lon, element.Lat.Value, element.Lon.Value);
            var score = element.Place == "city" ? distance / 1.5 : distance;
            if (score < bestScore)
            {
                bestScore = score;
                best = new NearestPlace(element.Name, element.Place ?? "", distance, element.State ?? "");
            }
        }
        return best;
    }

    public static string RegionOf(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var index = name.LastIndexOf(", ", StringComparison.Ordinal);
        return index >= 0 ? name[(index + 2)..] : "";
    }

    public static bool ValidCoords(double lat, double lon) =>
        !double.IsNaN(lat) && !double.IsNaN(lon) && !double.IsInfinity(lat) && !double.IsInfinity(lon) &&
        Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180 && !(Math.Abs(lat) < 1e-9 && Math.Abs(lon) < 1e-9);
}

public sealed class OsmPlace
{
    public string Name { get; set; } = "";
    public string? Place { get; set; }
    public double? Lat { get; set; }
    public double? Lon { get; set; }
    public string? State { get; set; }
}
