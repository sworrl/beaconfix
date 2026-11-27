using System.Net;
using System.Net.Http;
using System.Text;

namespace BeaconFix.Core;

/// <summary>
/// Built-in windowless HTTP relay on http://127.0.0.1:8641/ for BeamNG / EarthNG
/// (replaces the old standalone atlas-relay.ps1 PowerShell script so no console or
/// Windows Terminal window ever spawns at login or during gameplay).
/// </summary>
public sealed class AtlasLocalRelay : IDisposable
{
    private static readonly string[] OverpassMirrors =
    [
        "https://overpass-api.de/api/interpreter",
        "https://overpass.kumi.systems/api/interpreter",
        "https://overpass.private.coffee/api/interpreter",
    ];

    private readonly Func<string> _upstreamProvider;
    private readonly Func<string>? _apiKeyProvider;
    private readonly int _port;
    private readonly HttpClient _http = LanHttp.Create(TimeSpan.FromSeconds(40));
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;

    public AtlasLocalRelay(Func<string> upstreamProvider, int port = 8641, Func<string>? apiKeyProvider = null)
    {
        _upstreamProvider = upstreamProvider;
        _port = port;
        _apiKeyProvider = apiKeyProvider;
    }

    public void Start()
    {
        if (_listener is not null) return;
        try
        {
            var prefix = $"http://127.0.0.1:{_port}/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            listener.Start();
            _listener = listener;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            Log($"listening {prefix}");
            _ = Task.Run(() => AcceptLoopAsync(listener, ct), ct);
        }
        catch (Exception ex)
        {
            Log($"start skipped (port {_port}): {ex.Message}");
            _listener = null;
        }
    }

    private async Task AcceptLoopAsync(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch
            {
                if (ct.IsCancellationRequested || !listener.IsListening) break;
                continue;
            }
            _ = Task.Run(() => HandleRequestAsync(ctx, ct), ct);
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        try
        {
            res.Headers["Access-Control-Allow-Origin"] = "*";
            res.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
            res.Headers["Access-Control-Allow-Headers"] = "*";

            if (string.Equals(req.HttpMethod, "OPTIONS", StringComparison.OrdinalIgnoreCase))
            {
                res.StatusCode = 204;
                res.Close();
                return;
            }

            var path = req.Url?.AbsolutePath ?? "/";
            var query = req.Url?.Query ?? "";
            if (!(path == "/api/elevation" || path == "/overpass" || path.StartsWith("/tiles/", StringComparison.Ordinal)))
            {
                res.StatusCode = 404;
                res.Close();
                return;
            }

            string? body = null;
            var contentType = "text/plain";
            if (string.Equals(req.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
            {
                using var reader = new StreamReader(req.InputStream, Encoding.UTF8);
                body = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(req.ContentType))
                    contentType = req.ContentType;
            }

            var upstream = _upstreamProvider()?.TrimEnd('/');
            if (string.IsNullOrEmpty(upstream) && path != "/overpass")
            {
                res.StatusCode = 503;
                res.Close();
                return;
            }
            var targets = path == "/overpass"
                ? OverpassMirrors
                : [$"{upstream}{path}"];

            var method = new HttpMethod(req.HttpMethod);
            HttpResponseMessage? upstreamResp = null;
            byte[]? respBytes = null;

            foreach (var t in targets)
            {
                try
                {
                    using var msg = new HttpRequestMessage(method, t + query);
                    msg.Headers.TryAddWithoutValidation("User-Agent", "BeaconFix-AtlasRelay/2.0");
                    var apiKey = _apiKeyProvider?.Invoke()?.Trim();
                    if (!string.IsNullOrEmpty(apiKey) && path != "/overpass")
                        msg.Headers.TryAddWithoutValidation("X-Atlas-Key", apiKey);
                    if (body is not null)
                        msg.Content = new StringContent(body, Encoding.UTF8, contentType);

                    var r = await _http.SendAsync(msg, ct).ConfigureAwait(false);
                    var b = await r.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                    upstreamResp?.Dispose();
                    upstreamResp = r;
                    respBytes = b;
                    if ((int)r.StatusCode == 200) break;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    Log($"upstream ERR {ex.Message} from {t}");
                }
            }

            if (upstreamResp is null || respBytes is null)
                throw new IOException("all upstream mirrors failed");

            using (upstreamResp)
            {
                res.StatusCode = (int)upstreamResp.StatusCode;
                if (upstreamResp.Content.Headers.ContentType is { } ctHeader)
                    res.ContentType = ctHeader.ToString();
                res.ContentLength64 = respBytes.Length;
                await res.OutputStream.WriteAsync(respBytes, ct).ConfigureAwait(false);
                res.Close();
            }
        }
        catch
        {
            try
            {
                res.StatusCode = 502;
                var err = "{\"ok\":false,\"error\":\"relay\"}"u8.ToArray();
                res.ContentType = "application/json";
                res.ContentLength64 = err.Length;
                await res.OutputStream.WriteAsync(err, CancellationToken.None).ConfigureAwait(false);
                res.Close();
            }
            catch { /* client disconnected */ }
        }
    }

    private static void Log(string msg)
    {
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-atlas-relay.log"),
                $"{DateTimeOffset.Now:O} {msg}{Environment.NewLine}");
        }
        catch { /* diagnostics only */ }
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); _listener?.Close(); } catch { }
        try { _http.Dispose(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _listener = null;
    }
}
