using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BeaconFix.Core;

namespace BeaconFix.Desktop;

/// <summary>Publishes the live fix to the Atlas POI layer (the same layer the browser map reads).</summary>
public static class AtlasPublisher
{
    private static readonly HttpClient Client = LanHttp.Create(TimeSpan.FromSeconds(6));
    private static long _lastPush;
    private static double _lastLat;
    private static double _lastLon;
    private static bool _layerReady;

    public static async Task PublishAsync(BeaconState state, string? baseUrl = null, string? key = null)
    {
        if (!state.HasFix || string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(key)) return;
        var atlasBase = baseUrl.Trim().TrimEnd('/');
        var atlasKey = key.Trim();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var moved = Math.Abs(state.Lat - _lastLat) > 0.0001 || Math.Abs(state.Lon - _lastLon) > 0.0001;
        if (!moved && now - _lastPush < 60_000) return;
        _lastPush = now;
        _lastLat = state.Lat;
        _lastLon = state.Lon;

        using var layerRequest = new HttpRequestMessage(HttpMethod.Put, $"{atlasBase}/api/poi/layers/spectranode.position");
        layerRequest.Headers.Add("X-Atlas-Key", atlasKey);
        layerRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        layerRequest.Content = new StringContent(JsonSerializer.Serialize(new
        {
            name = "BeaconFix / RV Position",
            project = "spectranode",
            kind = "live",
            ttl_s = 86400,
            visibility = "lan",
            style = new { color = "#00e5ff", radius = 7, label = "{name}" },
            description = "Live high-accuracy position from BeaconFix",
        }), Encoding.UTF8, "application/json");
        if (!_layerReady)
        {
            try
            {
                using var layerResponse = await Client.SendAsync(layerRequest).ConfigureAwait(false);
                _layerReady = layerResponse.IsSuccessStatusCode;
            }
            catch
            {
                // The feature push below may still work.
            }
        }

        var feature = new
        {
            type = "FeatureCollection",
            features = new[]
            {
                new
                {
                    type = "Feature",
                    id = "beaconfix-pc",
                    geometry = new { type = "Point", coordinates = new[] { state.Lon, state.Lat } },
                    properties = new
                    {
                        name = $"BeaconFix ({state.Place})",
                        place = state.Place,
                        accuracy_m = Math.Round(state.Accuracy, 1),
                        source = state.Source,
                        elevation_m = state.Elevation,
                        ap_count = state.ApCount,
                        updated = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    },
                },
            },
        };
        using var featureRequest = new HttpRequestMessage(HttpMethod.Put, $"{atlasBase}/api/poi/layers/spectranode.position/features?replace=1");
        featureRequest.Headers.Add("X-Atlas-Key", atlasKey);
        featureRequest.Content = new StringContent(JsonSerializer.Serialize(feature), Encoding.UTF8, "application/json");
        try
        {
            using var response = await Client.SendAsync(featureRequest).ConfigureAwait(false);
        }
        catch
        {
            // Atlas is an enhancement, never a dependency.
        }
    }
}



