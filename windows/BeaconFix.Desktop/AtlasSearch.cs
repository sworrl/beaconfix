using System.Globalization;
using System.Text.Json;
using BeaconFix.Core;

namespace BeaconFix.Desktop;

public sealed record SearchHit(string Label, double Lat, double Lon, double Zoom);

public static class AtlasSearch
{
    private static readonly HttpClient NominatimHttp = new() { Timeout = TimeSpan.FromSeconds(6) };

    public static async Task<List<SearchHit>> SearchAsync(string query, double lat, double lon, string? baseUrl = null, string? key = null, CancellationToken ct = default)
    {
        var hits = new List<SearchHit>();
        if (string.IsNullOrWhiteSpace(query)) return hits;

        if (!string.IsNullOrWhiteSpace(baseUrl) && Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var atlasUri))
        {
            try
            {
                var atlasBase = baseUrl.Trim().TrimEnd('/');
                var atlasKey = (key ?? "").Trim();
                var url = $"{atlasBase}/api/search?q={Uri.EscapeDataString(query)}&lat={lat:0.0000}&lon={lon:0.0000}";
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (atlasKey.Length > 0) request.Headers.Add("X-Atlas-Key", atlasKey);
                using var client = LanHttp.Create(TimeSpan.FromSeconds(2.5), atlasUri.Host);
                using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                    var root = doc.RootElement;
                    void AddArray(string name, double defaultZoom, Func<JsonElement, string> label)
                    {
                        if (!root.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array) return;
                        foreach (var item in array.EnumerateArray())
                        {
                            if (BeaconState.Double(item, "lat") is not { } la || BeaconState.Double(item, "lon") is not { } lo) continue;
                            var text = label(item);
                            if (text.Length > 0) hits.Add(new SearchHit(text, la, lo, defaultZoom));
                        }
                    }
                    AddArray("addresses", 17, e => BeaconState.Str(e, "label") ?? BeaconState.Str(e, "name") ?? "");
                    AddArray("places", 12, e => $"{BeaconState.Str(e, "name")} ({BeaconState.Str(e, "state")})");
                    AddArray("poi", 15, e => BeaconState.Str(e, "name") ?? BeaconState.Str(e, "id") ?? "");
                    if (hits.Count > 0) return hits;
                }
            }
            catch
            {
                // Off-LAN: fall through to OpenStreetMap Nominatim search below.
            }
        }

        try
        {
            var nomUrl = $"https://nominatim.openstreetmap.org/search?format=jsonv2&addressdetails=1&limit=8&q={Uri.EscapeDataString(query)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, nomUrl);
            req.Headers.UserAgent.ParseAdd("BeaconFix/3.13 (Windows 11; +https://github.com/sworrl/beaconfix)");
            using var resp = await NominatimHttp.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return hits;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return hits;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var la = BeaconState.Double(item, "lat");
                var lo = BeaconState.Double(item, "lon");
                var disp = BeaconState.Str(item, "display_name") ?? "";
                if (la is null || lo is null || disp.Length == 0 || !Locations.ValidCoords(la.Value, lo.Value))
                    continue;
                var type = BeaconState.Str(item, "type") ?? "";
                var zoom = type is "house" or "building" or "residential" ? 17.0 : 13.0;
                hits.Add(new SearchHit(disp, la.Value, lo.Value, zoom));
            }
        }
        catch { }

        return hits;
    }
}
