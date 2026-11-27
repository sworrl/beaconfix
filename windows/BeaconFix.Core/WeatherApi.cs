using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace BeaconFix.Core;

public sealed class RainViewerFrame
{
    public long Time { get; init; }
    public string Path { get; init; } = "";
}

public sealed class RainViewerCatalog
{
    public string Host { get; init; } = "";
    public List<RainViewerFrame> Past { get; init; } = [];
    public List<RainViewerFrame> Nowcast { get; init; } = [];
}

public sealed class WindyWebcam
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string City { get; init; } = "";
    public string Country { get; init; } = "";
    public string Image { get; init; } = "";
    public string Page { get; init; } = "";
}

/// <summary>All outbound weather HTTP. Kept in one place so the desktop and tray share caching,
/// user agents and timeouts.</summary>
public static class WeatherApi
{
    public const string UserAgent = "BeaconFix/3.13 (Windows 11 widget)";

    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = LanHttp.Create(TimeSpan.FromSeconds(8));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public static async Task<string> GetStringAsync(string url, CancellationToken ct = default, string? accept = null, string? userAgent = null)
    {
        using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        reqCts.CancelAfter(TimeSpan.FromSeconds(10));
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (accept is not null) request.Headers.Accept.ParseAdd(accept);
        if (userAgent is not null) request.Headers.UserAgent.ParseAdd(userAgent);
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, reqCts.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"{(int)response.StatusCode} {response.ReasonPhrase} from {new Uri(url).Host}", null, response.StatusCode);
        return await response.Content.ReadAsStringAsync(reqCts.Token).ConfigureAwait(false);
    }

    public static async Task<byte[]> GetBytesAsync(string url, CancellationToken ct = default)
    {
        using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        reqCts.CancelAfter(TimeSpan.FromSeconds(8));
        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, reqCts.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(reqCts.Token).ConfigureAwait(false);
    }

    public static async Task<Forecast> GetForecastAsync(double lat, double lon, DesktopSettings settings, CancellationToken ct = default)
    {
        if (settings.ForecastProvider == 1 && !string.IsNullOrWhiteSpace(settings.WindyPointKey))
        {
            var payload = JsonSerializer.Serialize(new
            {
                lat,
                lon,
                model = "gfs",
                parameters = new[] { "temp", "dewpoint", "wind", "windGust", "precip", "snowPrecip", "rh", "pressure", "ptype", "lclouds", "mclouds", "hclouds", "cape" },
                levels = new[] { "surface" },
                key = settings.WindyPointKey,
            });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await Client.PostAsync("https://api.windy.com/api/point-forecast/v2", content, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Windy {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
            return ForecastShaping.ShapeWindy(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false), 48);
        }
        var json = await GetStringAsync(ForecastShaping.OpenMeteoUrl(lat, lon), ct).ConfigureAwait(false);
        return ForecastShaping.ShapeOpenMeteo(json, 168);
    }

    public static async Task<AirQuality> GetAirQualityAsync(double lat, double lon, CancellationToken ct = default)
    {
        var json = await GetStringAsync(AirQualityApi.Url(lat, lon), ct).ConfigureAwait(false);
        return AirQualityApi.Shape(json);
    }

    public static async Task<List<WeatherAlert>> GetAlertsAsync(double lat, double lon, CancellationToken ct = default)
    {
        if (!Alerts.InNwsArea(lat, lon)) return [];
        var json = await GetStringAsync(
            $"https://api.weather.gov/alerts/active?point={lat:0.0000},{lon:0.0000}", ct,
            accept: "application/geo+json", userAgent: "BeaconFix/3.13 (windows widget)").ConfigureAwait(false);
        return Alerts.ShapeAlerts(json);
    }

    public static async Task<MinutelyOutlook?> GetMinutelyAsync(double lat, double lon, CancellationToken ct = default)
    {
        var json = await GetStringAsync(
            $"https://api.open-meteo.com/v1/forecast?latitude={lat:0.0000}&longitude={lon:0.0000}" +
            "&minutely_15=precipitation,weather_code&forecast_minutely_15=96&timezone=auto&timeformat=unixtime", ct).ConfigureAwait(false);
        return Nowcast.ShapeOpenMeteoMinutely(json, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public static async Task<RainViewerCatalog> GetRainViewerCatalogAsync(CancellationToken ct = default)
    {
        var json = await GetStringAsync("https://api.rainviewer.com/public/weather-maps.json", ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var host = root.TryGetProperty("host", out var hostElement) ? hostElement.GetString() ?? "" : "";
        var catalog = new RainViewerCatalog { Host = host };
        if (!root.TryGetProperty("radar", out var radar)) return catalog;
        if (radar.TryGetProperty("past", out var past) && past.ValueKind == JsonValueKind.Array)
            foreach (var f in past.EnumerateArray())
                catalog.Past.Add(new RainViewerFrame { Time = f.GetProperty("time").GetInt64(), Path = f.GetProperty("path").GetString() ?? "" });
        if (radar.TryGetProperty("nowcast", out var nowcast) && nowcast.ValueKind == JsonValueKind.Array)
            foreach (var f in nowcast.EnumerateArray())
                catalog.Nowcast.Add(new RainViewerFrame { Time = f.GetProperty("time").GetInt64(), Path = f.GetProperty("path").GetString() ?? "" });
        return catalog;
    }

    public static async Task<List<WindyWebcam>> GetWebcamsAsync(double lat, double lon, string apiKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) return [];
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://api.windy.com/webcams/api/v3/webcams?nearby={lat:0.0000},{lon:0.0000},80&limit=15&include=location,images,urls");
        request.Headers.Add("x-windy-api-key", apiKey);
        using var response = await Client.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"Windy webcams {(int)response.StatusCode}");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var output = new List<WindyWebcam>();
        if (!doc.RootElement.TryGetProperty("webcams", out var webcams) || webcams.ValueKind != JsonValueKind.Array)
            return output;
        foreach (var cam in webcams.EnumerateArray())
        {
            var location = cam.TryGetProperty("location", out var l) ? l : default;
            var images = cam.TryGetProperty("images", out var i) ? i : default;
            var current = images.ValueKind == JsonValueKind.Object && images.TryGetProperty("current", out var c) ? c : default;
            string Read(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            output.Add(new WindyWebcam
            {
                Id = Read(cam, "id"),
                Title = Read(cam, "title"),
                City = Read(location, "city"),
                Country = Read(location, "country"),
                Image = Read(current, "preview") is { Length: > 0 } preview ? preview : Read(current, "thumbnail"),
                Page = Read(cam, "url"),
            });
        }
        return output;
    }

    public static string WindyRainUrl(double lat, double lon, int zoom, int units, string overlay = "radar") =>
        "https://embed.windy.com/embed.html?type=map&location=coordinates" +
        $"&metricRain={(units == WeatherUnits.Metric ? "mm" : "in")}" +
        $"&metricTemp={(units == WeatherUnits.Metric ? "%C2%B0C" : "%C2%B0F")}" +
        $"&metricWind={(units == WeatherUnits.Metric ? "km%2Fh" : "mph")}" +
        $"&lat={lat:0.0000}&lon={lon:0.0000}&zoom={zoom}&overlay={overlay}&level=surface&calendar=now&detail=true&detailLat={lat:0.0000}&detailLon={lon:0.0000}&marker=true";

    public static string RainViewerUrl(double lat, double lon, int zoom) =>
        $"https://www.rainviewer.com/map.html?loc={lat:0.0000},{lon:0.0000},{zoom}&oCS=1&layer=radar&sm=1&sn=1";
}
