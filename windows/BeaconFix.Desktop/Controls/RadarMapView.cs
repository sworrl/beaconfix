using System.Globalization;
using System.Windows;
using System.Windows.Media;
using BeaconFix.Core;

namespace BeaconFix.Desktop.Controls;

/// <summary>RainViewer radar mosaic with storm-motion arrows and the live fix crosshair.</summary>
public sealed class RadarMapView : FrameworkElement
{
    private readonly Brush _background = new SolidColorBrush(Color.FromRgb(0x05, 0x08, 0x0F));
    private RadarMosaic? _mosaic;
    private RainViewerCatalog? _catalog;
    private IReadOnlyList<RadarFrame> _frames = [];
    private IReadOnlyList<Nowcast.MotionVector> _field = [];
    private Motion _motion = new();
    private int _frameIndex;
    private int _units;

    public RadarMapView()
    {
        ClipToBounds = true;
    }

    public void SetData(RadarMosaic? mosaic, RainViewerCatalog? catalog, IReadOnlyList<RadarFrame> frames, int frameIndex,
        IReadOnlyList<Nowcast.MotionVector> field, Motion motion, int units)
    {
        _mosaic = mosaic;
        _catalog = catalog;
        _frames = frames;
        _frameIndex = Math.Clamp(frameIndex, 0, Math.Max(0, frames.Count - 1));
        _field = field;
        _motion = motion;
        _units = units;
        InvalidateVisual();
    }

    public void SetFrame(int index)
    {
        _frameIndex = Math.Clamp(index, 0, Math.Max(0, _frames.Count - 1));
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        dc.DrawRectangle(_background, null, new Rect(0, 0, w, h));
        if (_mosaic is null || _catalog is null || _frames.Count == 0)
        {
            DrawCentered(dc, "No radar data yet — the app fetches RainViewer every few minutes.", w, h);
            return;
        }
        var frame = _frames[Math.Clamp(_frameIndex, 0, _frames.Count - 1)];
        var size = Math.Min(w, h) - 12;
        if (size < 40) return;
        var left = (w - size) / 2;
        var top = (h - size) / 2;
        var rect = new Rect(left, top, size, size);

        foreach (var tile in _mosaic.Tiles)
        {
            if (!tile.Valid) continue;
            var tileRect = new Rect(left + tile.Col * size / _mosaic.N, top + tile.Row * size / _mosaic.N, size / _mosaic.N + 0.5, size / _mosaic.N + 0.5);
            var url = Nowcast.RainViewerTileUrl(_catalog.Host, frame.Path, _mosaic.Z, tile.X, tile.Y, true);
            var key = $"rain/{frame.Path}/{tile.X}/{tile.Y}";
            if (TileCache.TryGet(key, out var bitmap))
            {
                dc.DrawImage(bitmap, tileRect);
            }
            else
            {
                TileCache.Request(key, [url], "", bmp => Dispatcher.BeginInvoke(InvalidateVisual));
            }
        }

        // Storm-motion arrows, in mosaic pixels (the analysis grid is downsampled 2×).
        var scale = size / _mosaic.Size;
        foreach (var f in _field)
        {
            if (f.Cover < 0.04) continue;
            var len = Math.Sqrt(f.Dx * f.Dx + f.Dy * f.Dy);
            if (len < 0.01) continue;
            var x = left + f.Cx * 2 * scale;
            var y = top + f.Cy * 2 * scale;
            if (x < left + 8 || y < top + 8 || x > left + size - 8 || y > top + size - 8) continue;
            var ux = f.Dx / len;
            var uy = f.Dy / len;
            var length = 9 + Math.Min(26, (_motion.Dx * _motion.Dx + _motion.Dy * _motion.Dy > 0 ? 8 : 5));
            var tip = new Point(x + ux * length, y + uy * length);
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(245, 255, 255, 255)), 1.8);
            var halo = new Pen(new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), 3.6);
            DrawArrow(dc, halo, new Point(x, y), tip, ux, uy);
            DrawArrow(dc, pen, new Point(x, y), tip, ux, uy);
        }

        // Fix crosshair.
        var fx = left + _mosaic.Px * scale;
        var fy = top + _mosaic.Py * scale;
        dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(220, 0, 229, 255)), 1.4), new Point(fx - 8, fy), new Point(fx + 8, fy));
        dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(220, 0, 229, 255)), 1.4), new Point(fx, fy - 8), new Point(fx, fy + 8));
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(220, 0, 229, 255)), 1.2), new Point(fx, fy), 11, 11);

        // Frame age and motion caption.
        var age = frame.Kind == "nowcast" ? "forecast" : $"observed {DateTimeOffset.FromUnixTimeSeconds(frame.Time).ToLocalTime():h:mm tt}";
        var speed = Math.Sqrt(_motion.Dx * _motion.Dx + _motion.Dy * _motion.Dy);
        var caption = $"RainViewer · {age}";
        if (speed > 0.1)
        {
            var kmh = Nowcast.SpeedKmh(_motion.Dx, _motion.Dy, _mosaic.Mpp * 2, 600);
            caption += $" · storm motion {Nowcast.Compass(Nowcast.BearingOf(_motion.Dx, _motion.Dy))} " +
                       (_units == WeatherUnits.Metric ? $"{WeatherUnits.JsRound(kmh)} km/h" : $"{WeatherUnits.JsRound(kmh * 0.621371)} mph");
        }
        var text = new FormattedText(caption, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 10.5, new SolidColorBrush(Color.FromRgb(0xE6, 0xED, 0xF7)), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var capRect = new Rect(left + 9, top + size - 27, text.Width + 14, 19);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)), null, capRect, 4, 4);
        dc.DrawText(text, new Point(capRect.X + 7, capRect.Y + 2));
    }

    private static void DrawArrow(DrawingContext dc, Pen pen, Point start, Point tip, double ux, double uy)
    {
        var angle = Math.Atan2(uy, ux);
        var p1 = new Point(tip.X - 7 * Math.Cos(angle - 0.5), tip.Y - 7 * Math.Sin(angle - 0.5));
        var p2 = new Point(tip.X - 7 * Math.Cos(angle + 0.5), tip.Y - 7 * Math.Sin(angle + 0.5));
        dc.DrawLine(pen, start, tip);
        dc.DrawLine(pen, tip, p1);
        dc.DrawLine(pen, tip, p2);
    }

    private void DrawCentered(DrawingContext dc, string message, double w, double h)
    {
        var text = new FormattedText(message, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 13, new SolidColorBrush(Color.FromRgb(0x91, 0xA0, 0xB8)), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point((w - text.Width) / 2, (h - text.Height) / 2));
    }
}

internal static class TileCache
{
    // Radar frame paths are timestamped, so every nowcast refresh produces new keys. Keep a
    // hard cap and evict oldest-first, otherwise the cache grows without bound for days.
    private const int MaxEntries = 384;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, System.Windows.Media.Imaging.BitmapSource> Cache = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Inflight = new();
    private static readonly System.Collections.Concurrent.ConcurrentQueue<string> Order = new();
    private static readonly HttpClient Client = Create();

    private static HttpClient Create()
    {
        return LanHttp.Create(TimeSpan.FromSeconds(10));
    }

    public static bool TryGet(string key, out System.Windows.Media.Imaging.BitmapSource bitmap) => Cache.TryGetValue(key, out bitmap!);

    public static void Request(string key, string[] urls, string atlasKey, Action<System.Windows.Media.Imaging.BitmapSource?> done)
    {
        if (!Inflight.TryAdd(key, true)) return;
        _ = Task.Run(async () =>
        {
            System.Windows.Media.Imaging.BitmapSource? result = null;
            foreach (var url in urls)
            {
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    if (atlasKey.Length > 0 && !url.StartsWith("http://127.0.0.1", StringComparison.Ordinal) && !url.Contains("rainviewer.com", StringComparison.Ordinal))
                        request.Headers.Add("X-Atlas-Key", atlasKey);
                    using var response = await Client.SendAsync(request).ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode) continue;
                    var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    using var stream = new MemoryStream(bytes);
                    var image = new System.Windows.Media.Imaging.BitmapImage();
                    image.BeginInit();
                    image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    result = image;
                    break;
                }
                catch
                {
                    // Try the next URL.
                }
            }
            Inflight.TryRemove(key, out _);
            if (result is not null)
            {
                Cache[key] = result;
                Order.Enqueue(key);
                while (Cache.Count > MaxEntries && Order.TryDequeue(out var stale))
                {
                    if (Cache.TryRemove(stale, out _)) { /* evicted oldest */ }
                }
            }
            done(result);
        });
    }
}


