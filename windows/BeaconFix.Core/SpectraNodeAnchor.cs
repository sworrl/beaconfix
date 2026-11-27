using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace BeaconFix.Core;

public static class SpectraNodeAnchor
{
    /// <summary>
    /// The laptop has no local BeaconFix daemon and Windows location can be denied. The
    /// SpectraNode hub still knows where its located sensors are; when several were heard
    /// recently, their median is a credible local anchor (the station is on the same LAN).
    /// </summary>
    public static async Task<(double Lat, double Lon, double Accuracy, int Count)?> GetAsync(string baseUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(baseUrl)) return null;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            Log("anchor start");
            var url = LanHttp.NormalizeBase(baseUrl, "") + "/api/sensors";
            using var client = LanHttp.Create(TimeSpan.FromSeconds(4), new Uri(url).Host);
            using var response = await client.GetAsync(url, timeout.Token).ConfigureAwait(false);
            Log("anchor response " + (int)response.StatusCode);
            if (!response.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            var points = new List<(double Lat, double Lon)>();
            foreach (var sensor in doc.RootElement.EnumerateArray())
            {
                if (sensor.ValueKind != JsonValueKind.Object) continue;
                if (!sensor.TryGetProperty("lat", out var lat) || lat.ValueKind != JsonValueKind.Number) continue;
                if (!sensor.TryGetProperty("lon", out var lon) || lon.ValueKind != JsonValueKind.Number) continue;
                var la = lat.GetDouble();
                var lo = lon.GetDouble();
                if (Math.Abs(la) < 0.01 && Math.Abs(lo) < 0.01) continue;
                if (sensor.TryGetProperty("last_seen", out var seen) && seen.ValueKind == JsonValueKind.String &&
                    DateTimeOffset.TryParse(seen.GetString(), out var heard) && DateTimeOffset.UtcNow - heard > TimeSpan.FromDays(7))
                    continue;
                points.Add((la, lo));
            }
            if (points.Count < 3) return null;
            points.Sort((a, b) => a.Lat.CompareTo(b.Lat));
            var medLat = points[points.Count / 2].Lat;
            points.Sort((a, b) => a.Lon.CompareTo(b.Lon));
            var medLon = points[points.Count / 2].Lon;
            Log($"anchor {medLat:0.00000},{medLon:0.00000} n={points.Count}");
            return (medLat, medLon, 150, points.Count);
        }
        catch (Exception ex)
        {
            Log("anchor failed: " + ex);
            return null;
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
}

