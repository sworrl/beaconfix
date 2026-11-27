using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BeaconFix.Core;

namespace BeaconFix.Desktop.Controls;

/// <summary>Interactive slippy map: streaming tiles, live Wi-Fi fix, AP markers and search pin.</summary>
public sealed class MapView : FrameworkElement
{
    private const string TileServer = "http://127.0.0.1:47821";

    private readonly ConcurrentDictionary<string, BitmapSource> _tiles = new();
    private readonly HashSet<string> _inflight = [];
    private readonly object _gate = new();

    private Point? _dragLast;
    private double _zoom = 7;
    private double _centerLat = 39.8283;
    private double _centerLon = -98.5795;
    private double _fixLat = 39.8283;
    private double _fixLon = -98.5795;
    private double _fixAcc = 25;
    private bool _userPanned;
    private bool _firstFix = true;
    private List<AccessPoint> _aps = [];
    private (double Lat, double Lon, string Label)? _searchPin;
    private string _layer = "2";
    private readonly Brush _background;
    private string _atlasBase = "";
    private string _atlasKey = "";

    /// <summary>Optional Atlas (or Atlas edge) base URL. Empty falls back to public tile sources.</summary>
    public string AtlasBase
    {
        get => _atlasBase;
        set => _atlasBase = string.IsNullOrWhiteSpace(value) ? "" : value.Trim().TrimEnd('/');
    }

    public string AtlasKeyValue
    {
        get => _atlasKey;
        set => _atlasKey = (value ?? "").Trim();
    }

    public string Layer
    {
        get => _layer;
        set { _layer = value; InvalidateVisual(); }
    }

    public double Zoom => _zoom;
    public double CenterLat => _centerLat;
    public double CenterLon => _centerLon;

    public MapView()
    {
        ClipToBounds = true;
        Focusable = true;
        _background = new SolidColorBrush(Color.FromRgb(0x0B, 0x11, 0x1E));
        Cursor = System.Windows.Input.Cursors.Hand;
    }

    private static readonly Dictionary<string, LayerInfo> Layers = new()
    {
        ["2"] = new("2", "esri-imagery", "jpg", true),
        ["0"] = new("0", "esri-dark-gray", "jpg", false),
        ["1"] = new("1", "esri-streets", "jpg", false),
        ["3"] = new("3", "opentopomap", "png", false),
    };

    public void SetFix(double lat, double lon, double accuracy, List<AccessPoint>? aps)
    {
        if (Math.Abs(lat) < 0.01 && Math.Abs(lon) < 0.01) return;
        _fixLat = lat;
        _fixLon = lon;
        _fixAcc = accuracy > 0 ? accuracy : 25;
        _aps = aps ?? [];
        if (!_userPanned)
        {
            _centerLat = lat;
            _centerLon = lon;
            if (_firstFix && _zoom < 14) _zoom = 15;
        }
        _firstFix = false;
        InvalidateVisual();
    }

    public void Recenter()
    {
        _userPanned = false;
        _centerLat = _fixLat;
        _centerLon = _fixLon;
        _searchPin = null;
        InvalidateVisual();
    }

    public void JumpTo(double lat, double lon, string label = "", double zoom = 16)
    {
        _userPanned = true;
        _centerLat = lat;
        _centerLon = lon;
        _zoom = Math.Clamp(zoom, 3, 19);
        _searchPin = (lat, lon, label);
        InvalidateVisual();
    }

    public void FitToAps()
    {
        var points = _aps.Where(a => a.Lat is > 0.01 && a.Lon is not null).ToList();
        if (points.Count == 0) { Recenter(); return; }
        var lat = points.Average(a => a.Lat!.Value);
        var lon = points.Average(a => a.Lon!.Value);
        var maxDelta = points.Max(a => Math.Max(Math.Abs(a.Lat!.Value - lat), Math.Abs(a.Lon!.Value - lon)));
        _zoom = Math.Clamp(13 - Math.Log2(Math.Max(0.0005, maxDelta) / 0.0025), 3, 18);
        _centerLat = lat;
        _centerLon = lon;
        _userPanned = true;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 10 || h < 10) return;
        dc.DrawRectangle(_background, null, new Rect(0, 0, w, h));
        DrawTiles(dc, w, h);
        DrawAccuracy(dc);
        DrawAccessPoints(dc);
        DrawSearchPin(dc);
        DrawAttribution(dc, w, h);
    }

    private void DrawTiles(DrawingContext dc, double w, double h)
    {
        if (!Layers.TryGetValue(_layer, out var layer)) layer = Layers["2"];
        var (cx, cy) = LatLonToTile(_centerLat, _centerLon, _zoom);
        var halfW = (int)Math.Ceiling(w / 512.0) + 1;
        var halfH = (int)Math.Ceiling(h / 512.0) + 1;
        var baseX = (int)Math.Floor(cx);
        var baseY = (int)Math.Floor(cy);
        for (var dx = -halfW; dx <= halfW; dx++)
        for (var dy = -halfH; dy <= halfH; dy++)
        {
            var tx = baseX + dx;
            var ty = baseY + dy;
            var sx = w / 2 + (tx - cx) * 256;
            var sy = h / 2 + (ty - cy) * 256;
            var rect = new Rect(Math.Floor(sx), Math.Floor(sy), 256.5, 256.5);
            var key = TileKey(layer.Code, (int)_zoom, tx, ty);
            if (_tiles.TryGetValue(key, out var bitmap))
            {
                dc.DrawImage(bitmap, rect);
            }
            else
            {
                RequestTile(key, layer, tx, ty);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x13, 0x1C, 0x2E)), null, rect);
            }
            if (layer.Hybrid)
            {
                DrawOverlayTile(dc, rect, "R", "esri-transportation", "png", tx, ty);
                DrawOverlayTile(dc, rect, "L", "esri-places", "png", tx, ty);
            }
        }
        if (layer.Hybrid)
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(38, 0, 0, 0)), null, new Rect(0, 0, w, h));
    }

    private void DrawOverlayTile(DrawingContext dc, Rect rect, string code, string atlas, string ext, int tx, int ty)
    {
        var key = TileKey(code, (int)_zoom, tx, ty);
        if (_tiles.TryGetValue(key, out var bitmap)) dc.DrawImage(bitmap, rect);
        else RequestTile(key, new LayerInfo(code, atlas, ext, false), tx, ty);
    }

    private void RequestTile(string key, LayerInfo layer, int tx, int ty)
    {
        lock (_gate)
        {
            if (!_inflight.Add(key)) return;
        }
        var n = 1 << (int)_zoom;
        var x = ((tx % n) + n) % n;
        if (ty < 0 || ty >= n)
        {
            lock (_gate) _inflight.Remove(key);
            return;
        }
        var z = (int)_zoom;
        var publicFallback = layer.Atlas switch
        {
            "esri-imagery" => $"https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{ty}/{x}",
            "esri-dark-gray" => $"https://server.arcgisonline.com/ArcGIS/rest/services/Canvas/World_Dark_Gray_Base/MapServer/tile/{z}/{ty}/{x}",
            "esri-streets" => $"https://server.arcgisonline.com/ArcGIS/rest/services/World_Street_Map/MapServer/tile/{z}/{ty}/{x}",
            _ => $"https://tile.opentopomap.org/{z}/{x}/{ty}.png",
        };
        var urlList = new List<string> { $"{TileServer}/t/{layer.Code}/{z}/{x}/{ty}.png" };
        if (_atlasBase.Length > 0) urlList.Add($"{_atlasBase}/tiles/{layer.Atlas}/{z}/{x}/{ty}.{layer.Ext}");
        urlList.Add(publicFallback);
        TileLoader.Request(key, [.. urlList], atlasKey: _atlasKey, bitmap =>
        {
            lock (_gate) _inflight.Remove(key);
            if (bitmap is null) return;
            if (_tiles.Count > 300) _tiles.Clear();
            _tiles[key] = bitmap;
            Dispatcher.BeginInvoke(InvalidateVisual);
        });
    }

    private static string TileKey(string code, int z, int x, int y) => $"{code}/{z}/{x}/{y}";

    private (double X, double Y) LatLonToTile(double lat, double lon, double z)
    {
        var latR = Math.Max(-85.0511, Math.Min(85.0511, lat)) * Math.PI / 180;
        var n = Math.Pow(2, z);
        return ((lon + 180) / 360 * n, (1 - Math.Log(Math.Tan(latR) + 1 / Math.Cos(latR)) / Math.PI) / 2 * n);
    }

    private (double Lat, double Lon) TileToLatLon(double x, double y, double z)
    {
        var n = Math.Pow(2, z);
        var lon = x / n * 360 - 180;
        var latR = Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y / n)));
        return (latR * 180 / Math.PI, lon);
    }

    private Point LatLonToScreen(double lat, double lon, double w, double h)
    {
        var (cx, cy) = LatLonToTile(_centerLat, _centerLon, _zoom);
        var (tx, ty) = LatLonToTile(lat, lon, _zoom);
        return new Point(w / 2 + (tx - cx) * 256, h / 2 + (ty - cy) * 256);
    }

    private void DrawAccuracy(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        var p = LatLonToScreen(_fixLat, _fixLon, w, h);
        var mpp = 156543.03392 * Math.Cos(_centerLat * Math.PI / 180) / Math.Pow(2, _zoom);
        var radius = Math.Clamp(_fixAcc / Math.Max(0.05, mpp), 12, 150);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(30, 0, 229, 255)), new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 229, 255)), 1.4), p, radius, radius);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(80, 0, 229, 255)), null, p, 9, 9);
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0, 229, 255)), new Pen(Brushes.White, 2), p, 4.5, 4.5);
    }

    private void DrawAccessPoints(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        var fixPoint = LatLonToScreen(_fixLat, _fixLon, w, h);
        var drawn = new List<Rect>();
        var placed = _aps.Where(a => a.Lat is > 0.01 && a.Lon is not null).OrderByDescending(a => a.Dbm).Take(60).ToList();
        foreach (var ap in placed)
        {
            var p = LatLonToScreen(ap.Lat!.Value, ap.Lon!.Value, w, h);
            if (p.X < -20 || p.Y < -20 || p.X > w + 20 || p.Y > h + 20) continue;
            var color = ApColor(ap);
            dc.DrawEllipse(new SolidColorBrush(color), new Pen(new SolidColorBrush(Color.FromRgb(0x0B, 0x11, 0x1E)), 1.2), p, 4.2, 4.2);
            DrawLabel(dc, ap.Ssid.Length > 0 ? ap.Ssid : "(hidden)", p, color, drawn);
        }

        var unplaced = _aps.Where(a => a.Lat is null or <= 0.01).OrderByDescending(a => a.Dbm).Take(18).ToList();
        foreach (var ap in unplaced)
        {
            var hash = ap.Bssid.Aggregate(0, (acc, c) => unchecked(acc * 31 + c));
            var angle = (hash & 0x7FFFFFFF) % 360 * Math.PI / 180;
            var distance = Math.Clamp((-35 - ap.Dbm) * 1.3, 18, 95);
            var p = new Point(fixPoint.X + Math.Cos(angle) * distance, fixPoint.Y + Math.Sin(angle) * distance);
            dc.DrawEllipse(new SolidColorBrush(ApColor(ap)), new Pen(new SolidColorBrush(Color.FromRgb(0x0B, 0x11, 0x1E)), 1.2), p, 3.4, 3.4);
        }
    }

    private static Color ApColor(AccessPoint ap)
    {
        var sec = ap.Security.ToLowerInvariant();
        return ap.Home ? Color.FromRgb(0xFB, 0xBF, 0x24)
            : sec.Contains("open") || sec.Contains("wep") ? Color.FromRgb(0xF8, 0x71, 0x71)
            : sec.Contains("wpa3") ? Color.FromRgb(0x00, 0xE5, 0xFF)
            : Color.FromRgb(0xFA, 0xCC, 0x15);
    }

    private void DrawLabel(DrawingContext dc, string text, Point point, Color color, List<Rect> drawn)
    {
        var label = text.Length > 16 ? text[..16] : text;
        var formatted = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 10.5, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var rect = new Rect(point.X + 7, point.Y - 9, formatted.Width + 12, 18);
        if (drawn.Any(r => r.IntersectsWith(rect))) return;
        drawn.Add(rect);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(220, 11, 17, 30)), new Pen(new SolidColorBrush(color), 1), rect, 5, 5);
        dc.DrawText(formatted, new Point(rect.X + 6, rect.Y + 2));
    }

    private void DrawSearchPin(DrawingContext dc)
    {
        if (_searchPin is not { } pin) return;
        var p = LatLonToScreen(pin.Lat, pin.Lon, ActualWidth, ActualHeight);
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)), new Pen(Brushes.White, 2), p, 6.5, 6.5);
        if (pin.Label.Length == 0) return;
        var text = pin.Label.Length > 34 ? pin.Label[..34] : pin.Label;
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var rect = new Rect(p.X - (formatted.Width + 16) / 2, p.Y - 32, formatted.Width + 16, 20);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(235, 15, 23, 42)), new Pen(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)), 1.2), rect, 5, 5);
        dc.DrawText(formatted, new Point(rect.X + 8, rect.Y + 3));
    }

    private void DrawAttribution(DrawingContext dc, double w, double h)
    {
        var name = Layers.TryGetValue(_layer, out var l) ? l.Atlas : "atlas";
        var text = $"atlas · {name} · z{(int)_zoom}";
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 9.5, new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var rect = new Rect(w - formatted.Width - 22, h - 22, formatted.Width + 12, 17);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(200, 10, 16, 28)), null, rect, 4, 4);
        dc.DrawText(formatted, new Point(rect.X + 6, rect.Y + 2));
    }

    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragLast = e.GetPosition(this);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        if (_dragLast is null || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
        var p = e.GetPosition(this);
        var delta = p - _dragLast.Value;
        _dragLast = p;
        _userPanned = true;
        var (cx, cy) = LatLonToTile(_centerLat, _centerLon, _zoom);
        cx -= delta.X / 256;
        cy -= delta.Y / 256;
        (_centerLat, _centerLon) = TileToLatLon(cx, cy, _zoom);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragLast = null;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnMouseWheel(System.Windows.Input.MouseWheelEventArgs e)
    {
        var step = e.Delta > 0 ? 1 : -1;
        _zoom = Math.Clamp(_zoom + step, 3, 19);
        InvalidateVisual();
        e.Handled = true;
    }

    private sealed record LayerInfo(string Code, string Atlas, string Ext, bool Hybrid);
}

internal static class TileLoader
{
    private static readonly HttpClient Client = Create();
    private static readonly ConcurrentDictionary<string, BitmapSource> Cache = new();
    private static readonly ConcurrentDictionary<string, bool> Inflight = new();

    private static HttpClient Create()
    {
        return LanHttp.Create(TimeSpan.FromSeconds(10), "atlas.falcontechnix.com");
    }

    public static void Request(string key, string[] urls, string atlasKey, Action<BitmapSource?> done)
    {
        if (Cache.TryGetValue(key, out var cached)) { done(cached); return; }
        if (!Inflight.TryAdd(key, true)) return;
        _ = Task.Run(async () =>
        {
            BitmapSource? result = null;
            foreach (var url in urls)
            {
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    if (atlasKey.Length > 0) request.Headers.Add("X-Atlas-Key", atlasKey);
                    using var response = await Client.SendAsync(request).ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode) continue;
                    var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    result = Decode(bytes);
                    if (result is not null) break;
                }
                catch
                {
                    // Try the next source.
                }
            }
            Inflight.TryRemove(key, out _);
            if (result is not null) Cache[key] = result;
            done(result);
        });
    }

    private static BitmapSource? Decode(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }
}




