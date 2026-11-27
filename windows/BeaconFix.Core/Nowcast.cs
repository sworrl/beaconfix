using System.Globalization;
using System.Text.Json;

namespace BeaconFix.Core;

public sealed class RadarGrid
{
    public int W { get; init; }
    public int H { get; init; }
    public double[] V { get; init; } = [];
    public int Cover { get; set; }
    public int Tiles { get; set; }
}

public sealed class MosaicTile
{
    public int X { get; init; }
    public int Y { get; init; }
    public int Col { get; init; }
    public int Row { get; init; }
    public bool Valid { get; init; }
}

public sealed class RadarMosaic
{
    public int Z { get; init; }
    public int N { get; init; }
    public int X0 { get; init; }
    public int Y0 { get; init; }
    public List<MosaicTile> Tiles { get; init; } = [];
    public int Size { get; init; }
    public double Px { get; init; }
    public double Py { get; init; }
    public double Mpp { get; init; }
    public double Lat { get; init; }
    public double Lon { get; init; }
}

public sealed class Motion
{
    public double Dx { get; init; }
    public double Dy { get; init; }
    public double Quality { get; init; }
    public double Sad { get; init; }
    public double Sad0 { get; init; }
    public int Pixels { get; init; }
}

public sealed class RadarFrame
{
    public long Time { get; init; }
    public string Path { get; init; } = "";
    public string Kind { get; init; } = "past";
    public RadarGrid? Grid { get; set; }
    public int Tiles => Grid?.Tiles ?? 0;
}

public sealed class ApproachingRain
{
    public double DistKm { get; init; }
    public int Minutes { get; init; }
    public string From { get; init; } = "";
    public double FromDeg { get; init; }
}

public sealed class ArrivalResult
{
    public string Status { get; set; } = "nodata";
    public double Thr { get; set; }
    public double? SpeedKmh { get; set; }
    public double? HeadingDeg { get; set; }
    public string Heading { get; set; } = "";
    public double Quality { get; set; }
    public int AgeMin { get; set; }
    public double HereDbz { get; set; }
    public double? ClearKm { get; set; }
    public int? ClearMin { get; set; }
    public int? Minutes { get; set; }
    public long FrameTime { get; set; }
    public double? DistKm { get; set; }
    public double? FromDeg { get; set; }
    public string From { get; set; } = "";
    public double? NearestKm { get; set; }
    public double? NearestDeg { get; set; }
    public string Nearest { get; set; } = "";
    public ApproachingRain? Approaching { get; set; }
    public bool MovingAway { get; set; }
    public bool Stationary { get; set; }
    public int? HorizonMin { get; set; }
    public string Source { get; set; } = "";
    public int Covered { get; set; }
}

public sealed class MinutelyOutlook
{
    public long Fetched { get; init; }
    public long? FirstAtMs { get; set; }
    public double FirstMm { get; set; }
    public int FirstCode { get; set; }
    public int WetSlots { get; set; }
}

public sealed class RainSummary
{
    public string Text { get; set; } = "";
    public string Short { get; set; } = "";
    public string Color { get; set; } = Nowcast.Colors.None;
    public string Level { get; set; } = "unknown";
    public int? Minutes { get; set; }
    public string Detail { get; set; } = "";
}

/// <summary>RainViewer precipitation nowcast maths: tiles → dBZ grids → block motion → arrival.</summary>
public static class Nowcast
{
    public const int Tile = 256;
    public const double EarthM = 40075016.686;
    public const double NoEcho = -99;
    public const int FrameSecDefault = 600;

    public static class Colors
    {
        public const string Now = "#4aa3df";
        public const string Soon = "#f2a900";
        public const string Later = "#5b8def";
        public const string Dry = "#5fb760";
        public const string None = "#8a8f98";
    }

    public static double LonToTileX(double lon, int z) => (lon + 180) / 360 * Math.Pow(2, z);

    public static double LatToTileY(double lat, int z)
    {
        var r = lat * Math.PI / 180;
        return (1 - Math.Log(Math.Tan(r) + 1 / Math.Cos(r)) / Math.PI) / 2 * Math.Pow(2, z);
    }

    public static double TileXToLon(double x, int z) => x / Math.Pow(2, z) * 360 - 180;

    public static double TileYToLat(double y, int z)
    {
        var n = Math.PI - 2 * Math.PI * y / Math.Pow(2, z);
        return 180 / Math.PI * Math.Atan(0.5 * (Math.Exp(n) - Math.Exp(-n)));
    }

    public static double MetersPerPixel(double lat, int z) =>
        EarthM * Math.Cos(lat * Math.PI / 180) / (Tile * Math.Pow(2, z));

    public static RadarMosaic MosaicFor(double lat, double lon, int z, int n = 3)
    {
        var fx = LonToTileX(lon, z);
        var fy = LatToTileY(lat, z);
        var tx = (int)Math.Floor(fx);
        var ty = (int)Math.Floor(fy);
        var half = n / 2;
        var max = (int)Math.Pow(2, z);
        var x0 = tx - half;
        var y0 = ty - half;
        var tiles = new List<MosaicTile>();
        for (var j = 0; j < n; j++)
        for (var i = 0; i < n; i++)
        {
            var x = ((x0 + i) % max + max) % max;
            var y = y0 + j;
            tiles.Add(new MosaicTile { X = x, Y = y, Col = i, Row = j, Valid = y >= 0 && y < max });
        }
        return new RadarMosaic
        {
            Z = z, N = n, X0 = x0, Y0 = y0, Tiles = tiles, Size = n * Tile,
            Px = (fx - x0) * Tile, Py = (fy - y0) * Tile, Mpp = MetersPerPixel(lat, z), Lat = lat, Lon = lon,
        };
    }

    public static (double Lon, double Lat) MosaicPixelToLonLat(RadarMosaic m, double px, double py) =>
        (TileXToLon(m.X0 + px / Tile, m.Z), TileYToLat(m.Y0 + py / Tile, m.Z));

    public static string RainViewerTileUrl(string host, string path, int z, int x, int y, bool smooth) =>
        $"{host}{path}/256/{z}/{x}/{y}/2/{(smooth ? "1_1" : "0_0")}.png";

    /// <summary>Map the observed RainViewer "universal blue" palette back to dBZ.</summary>
    public static double DbzFromRgba(byte r, byte g, byte b, byte a)
    {
        if (a == 0) return NoEcho;
        if (a < 255)
        {
            if (r >= g && g >= b && r - b < 90) return -8 + 16 * Math.Clamp((a - 20) / 170.0, 0, 1);
            var v = DbzFromRgba(r, g, b, 255);
            return v == NoEcho ? NoEcho : v * (a / 255.0);
        }
        if (r == 255 && g == 255 && b == 255) return 75;
        if (r == 255 && b == 255) return 62 + (170 - g) / 92.0 * 9.5;
        if (r == 255 && b == 0) return g >= 129 ? 35 + (238 - g) / 109.0 * 10 : 45 + (129 - g) / 61.0 * 4;
        if (b == 0 && g <= 60) return 51 + (242 - r) / 149.0 * 10;
        if (b >= 200 && r <= 140 && g >= 160) return 10 + (136 - r) / 136.0 * 6.25;
        if (r == 0 && b < 230) return 16.25 + (163 - g) / 92.0 * 17.5;
        if (b > r && b > g) return 10 + (255 - b) / 255.0 * 20;
        if (r > b && r >= g) return 35 + (255 - g) / 255.0 * 20;
        return NoEcho;
    }

    public static RadarGrid GridFromImageData(byte[] rgba, int w, int h, int f = 1)
    {
        f = Math.Max(1, f);
        var gw = w / f;
        var gh = h / f;
        var values = new double[gw * gh];
        var cover = 0;
        for (var gy = 0; gy < gh; gy++)
        {
            for (var gx = 0; gx < gw; gx++)
            {
                var best = NoEcho;
                for (var yy = 0; yy < f; yy++)
                {
                    var row = ((gy * f + yy) * w + gx * f) * 4;
                    for (var xx = 0; xx < f; xx++)
                    {
                        var i = row + xx * 4;
                        var a = rgba[i + 3];
                        if (a == 0) continue;
                        var d = DbzFromRgba(rgba[i], rgba[i + 1], rgba[i + 2], a);
                        if (d > best) best = d;
                    }
                }
                values[gy * gw + gx] = best;
                if (best > NoEcho) cover++;
            }
        }
        return new RadarGrid { W = gw, H = gh, V = values, Cover = cover };
    }

    public static double GridAt(RadarGrid g, double x, double y)
    {
        var ix = (int)Math.Round(x);
        var iy = (int)Math.Round(y);
        if (ix < 0 || iy < 0 || ix >= g.W || iy >= g.H) return NoEcho;
        return g.V[iy * g.W + ix];
    }

    public static double MaxAround(RadarGrid g, double x, double y, int r)
    {
        var best = NoEcho;
        var cx = (int)Math.Round(x);
        var cy = (int)Math.Round(y);
        for (var j = -r; j <= r; j++)
        for (var i = -r; i <= r; i++)
        {
            var v = GridAt(g, cx + i, cy + j);
            if (v > best) best = v;
        }
        return best;
    }

    public static RadarGrid PoolGrid(RadarGrid g, int f)
    {
        var gw = g.W / f;
        var gh = g.H / f;
        var v = new double[gw * gh];
        for (var y = 0; y < gh; y++)
        for (var x = 0; x < gw; x++)
        {
            var best = NoEcho;
            for (var j = 0; j < f; j++)
            for (var i = 0; i < f; i++)
            {
                var s = g.V[(y * f + j) * g.W + x * f + i];
                if (s > best) best = s;
            }
            v[y * gw + x] = best;
        }
        return new RadarGrid { W = gw, H = gh, V = v };
    }

    public sealed record Box(int X0, int Y0, int X1, int Y1, int N);

    public static Box? RainBox(RadarGrid g, double thr)
    {
        var x0 = g.W;
        var y0 = g.H;
        var x1 = -1;
        var y1 = -1;
        var n = 0;
        for (var y = 0; y < g.H; y++)
        for (var x = 0; x < g.W; x++)
        {
            if (g.V[y * g.W + x] < thr) continue;
            n++;
            if (x < x0) x0 = x;
            if (x > x1) x1 = x;
            if (y < y0) y0 = y;
            if (y > y1) y1 = y;
        }
        return n == 0 ? null : new Box(x0, y0, x1, y1, n);
    }

    private static double Intensity(double v, double floor) => v > floor ? v - floor : 0;

    private static double Sad(RadarGrid prev, RadarGrid cur, Box box, int dx, int dy, double floor, int step)
    {
        double sum = 0;
        var n = 0;
        for (var y = box.Y0; y <= box.Y1; y += step)
        {
            var py = y - dy;
            if (py < 0 || py >= cur.H) continue;
            for (var x = box.X0; x <= box.X1; x += step)
            {
                var px = x - dx;
                if (px < 0 || px >= cur.W) continue;
                var a = Intensity(cur.V[y * cur.W + x], floor);
                var b = Intensity(prev.V[py * prev.W + px], floor);
                if (a == 0 && b == 0) continue;
                sum += Math.Abs(a - b);
                n++;
            }
        }
        return n > 0 ? sum / n : double.PositiveInfinity;
    }

    private static Motion SearchShift(RadarGrid prev, RadarGrid cur, Box box, int cx, int cy, int radius, double floor, int step)
    {
        var best = new Motion { Dx = cx, Dy = cy, Quality = 0, Sad = double.PositiveInfinity };
        for (var dy = cy - radius; dy <= cy + radius; dy++)
        for (var dx = cx - radius; dx <= cx + radius; dx++)
        {
            var s = Sad(prev, cur, box, dx, dy, floor, step);
            if (s < best.Sad) best = new Motion { Dx = dx, Dy = dy, Quality = 0, Sad = s };
        }
        return best;
    }

    public static Motion EstimateMotion(RadarGrid prev, RadarGrid cur, double thr = 10, double floor = 5, int maxShift = 12, int minPixels = 25)
    {
        var boxC = RainBox(cur, thr);
        var boxP = RainBox(prev, thr);
        if (boxC is null || boxP is null || boxC.N < minPixels || boxP.N < minPixels)
            return new Motion { Quality = 0, Pixels = boxC?.N ?? 0 };
        var pad = maxShift;
        var box = new Box(
            Math.Max(0, Math.Min(boxC.X0, boxP.X0) - pad),
            Math.Max(0, Math.Min(boxC.Y0, boxP.Y0) - pad),
            Math.Min(cur.W - 1, Math.Max(boxC.X1, boxP.X1) + pad),
            Math.Min(cur.H - 1, Math.Max(boxC.Y1, boxP.Y1) + pad),
            boxC.N);
        const int f = 4;
        var pc = PoolGrid(prev, f);
        var cc = PoolGrid(cur, f);
        var boxc = new Box((int)Math.Floor(box.X0 / (double)f), (int)Math.Floor(box.Y0 / (double)f),
            (int)Math.Floor(box.X1 / (double)f), (int)Math.Floor(box.Y1 / (double)f), box.N);
        var coarse = SearchShift(pc, cc, boxc, 0, 0, (int)Math.Ceiling(maxShift / (double)f), floor, 1);
        var fine = SearchShift(prev, cur, box, (int)Math.Round(coarse.Dx * f), (int)Math.Round(coarse.Dy * f), 3, floor, 1);
        var zero = Sad(prev, cur, box, 0, 0, floor, 1);
        var quality = zero > 0 && double.IsFinite(fine.Sad) ? Math.Max(0, (zero - fine.Sad) / zero) : 0;
        return new Motion { Dx = fine.Dx, Dy = fine.Dy, Quality = quality, Pixels = boxC.N, Sad = fine.Sad, Sad0 = zero };
    }

    public static Motion CombineMotion(IReadOnlyList<Motion> motions)
    {
        double sx = 0, sy = 0, sw = 0, best = 0;
        for (var i = 0; i < motions.Count; i++)
        {
            var m = motions[i];
            if (m.Quality < 0.05) continue;
            var w = m.Quality * (1 + i);
            sx += m.Dx * w;
            sy += m.Dy * w;
            sw += w;
            if (m.Quality > best) best = m.Quality;
        }
        if (sw == 0) return new Motion { Quality = 0 };
        return new Motion { Dx = sx / sw, Dy = sy / sw, Quality = best };
    }

    public sealed record MotionVector(int Cx, int Cy, double Dx, double Dy, bool Local, double Cover, double Mean);

    public static List<MotionVector> MotionField(RadarGrid prev, RadarGrid cur, Motion global, int blockSize, double thr = 10, double floor = 5)
    {
        var output = new List<MotionVector>();
        var minPx = Math.Max(6, (int)Math.Floor(blockSize * blockSize * 0.04));
        for (var by = 0; by < cur.H; by += blockSize)
        for (var bx = 0; bx < cur.W; bx += blockSize)
        {
            var box = new Box(bx, by, Math.Min(cur.W - 1, bx + blockSize - 1), Math.Min(cur.H - 1, by + blockSize - 1), 0);
            var n = 0;
            double sum = 0;
            for (var y = box.Y0; y <= box.Y1; y++)
            for (var x = box.X0; x <= box.X1; x++)
            {
                var v = cur.V[y * cur.W + x];
                if (v >= thr) { n++; sum += v; }
            }
            if (n < minPx) continue;
            var vec = (Dx: global.Dx, Dy: global.Dy, Local: false);
            if (global.Quality >= 0.05 && n >= minPx * 3)
            {
                var r = SearchShift(prev, cur, box, (int)Math.Round(global.Dx), (int)Math.Round(global.Dy), 3, floor, 1);
                var zero = Sad(prev, cur, box, (int)Math.Round(global.Dx), (int)Math.Round(global.Dy), floor, 1);
                if (double.IsFinite(r.Sad) && zero > 0 && (zero - r.Sad) / zero > 0.08)
                    vec = (r.Dx, r.Dy, true);
            }
            output.Add(new MotionVector(bx + blockSize / 2, by + blockSize / 2, vec.Dx, vec.Dy, vec.Local, n / (double)(blockSize * blockSize), sum / n));
        }
        return output;
    }

    public static readonly string[] Compass16 =
    [
        "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE",
        "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW",
    ];

    public static string Compass(double deg) => Compass16[(int)(WeatherUnits.JsRound(((deg % 360) + 360) % 360 / 22.5) % 16)];

    public static double BearingOf(double dx, double dy) => (Math.Atan2(dx, -dy) * 180 / Math.PI + 360) % 360;

    public static double SpeedKmh(double dx, double dy, double mppGrid, double dtSec)
    {
        var px = Math.Sqrt(dx * dx + dy * dy);
        return dtSec > 0 ? px * mppGrid / 1000 / dtSec * 3600 : 0;
    }

    public sealed record MarchHit(int Steps, double X, double Y, double Dbz);

    public static MarchHit? MarchTo(RadarGrid grid, double px, double py, double ux, double uy, double thr, int maxPx, bool wantRain, int gapPx = 3, double cone = 0)
    {
        var gap = 0;
        for (var s = 1; s <= maxPx; s++)
        {
            var x = px + ux * s;
            var y = py + uy * s;
            if (x < 1 || y < 1 || x >= grid.W - 1 || y >= grid.H - 1) return null;
            var r = cone > 0 ? Math.Min(12, Math.Max(1, (int)Math.Round(s * cone))) : 1;
            var v = MaxAround(grid, x, y, r);
            if (wantRain)
            {
                if (v >= thr) return new MarchHit(s, x, y, v);
            }
            else
            {
                if (v >= thr) gap = 0;
                else if (++gap >= gapPx) return new MarchHit(s - gap + 1, x, y, v);
            }
        }
        return null;
    }

    public sealed record NearestRain(double X, double Y, double D2, double Dist);

    public static NearestRain? NearestRainPixel(RadarGrid grid, double px, double py, double thr, int maxPx)
    {
        NearestRain? best = null;
        var r2 = maxPx * maxPx;
        var x0 = Math.Max(0, (int)Math.Floor(px - maxPx));
        var x1 = Math.Min(grid.W - 1, (int)Math.Ceiling(px + maxPx));
        var y0 = Math.Max(0, (int)Math.Floor(py - maxPx));
        var y1 = Math.Min(grid.H - 1, (int)Math.Ceiling(py + maxPx));
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            if (grid.V[y * grid.W + x] < thr) continue;
            var d2 = (x - px) * (x - px) + (y - py) * (y - py);
            if (d2 <= r2 && (best is null || d2 < best.D2)) best = new NearestRain(x, y, d2, 0);
        }
        return best is null ? null : best with { Dist = Math.Sqrt(best.D2) };
    }

    public static ArrivalResult Arrival(
        IReadOnlyList<RadarFrame> past,
        IReadOnlyList<RadarFrame> nowcastFrames,
        (double Px, double Py) loc,
        double mppGrid,
        Motion motion,
        double frameSec,
        double thr,
        double nowSec)
    {
        var output = new ArrivalResult { Status = "nodata", Thr = thr };
        var latest = past.Count > 0 ? past[^1] : null;
        if (latest?.Grid is null) return output;
        var g = latest.Grid;
        var px = loc.Px;
        var py = loc.Py;
        var kmPerPx = mppGrid / 1000;
        var speed = SpeedKmh(motion.Dx, motion.Dy, mppGrid, frameSec);
        var moving = motion.Quality >= 0.05 && speed >= 3;
        var len = Math.Sqrt(motion.Dx * motion.Dx + motion.Dy * motion.Dy);
        if (len == 0) len = 1;
        var ux = motion.Dx / len;
        var uy = motion.Dy / len;
        output.SpeedKmh = moving ? speed : 0;
        output.HeadingDeg = moving ? BearingOf(motion.Dx, motion.Dy) : null;
        output.Heading = moving ? Compass(output.HeadingDeg!.Value) : "";
        output.Quality = motion.Quality;
        output.AgeMin = latest.Time > 0 ? Math.Max(0, (int)Math.Round((nowSec - latest.Time) / 60)) : 0;
        output.HereDbz = MaxAround(g, px, py, 1);

        if (output.HereDbz >= thr)
        {
            output.Status = "now";
            if (moving)
            {
                var end = MarchTo(g, px, py, -ux, -uy, thr, (int)Math.Round(300 / kmPerPx), false, 3);
                if (end is not null)
                {
                    output.ClearKm = end.Steps * kmPerPx;
                    output.ClearMin = (int)Math.Round(output.ClearKm.Value / speed * 60);
                }
            }
            return output;
        }

        foreach (var frame in nowcastFrames)
        {
            if (frame.Grid is null || MaxAround(frame.Grid, px, py, 1) < thr) continue;
            output.Status = "eta";
            output.Source = "nowcast";
            output.Minutes = Math.Max(1, (int)Math.Round((frame.Time - nowSec) / 60));
            output.FrameTime = frame.Time;
            var nr = NearestRainPixel(g, px, py, thr, (int)Math.Round(150 / kmPerPx));
            if (nr is not null)
            {
                output.DistKm = nr.Dist * kmPerPx;
                output.FromDeg = BearingOf(nr.X - px, nr.Y - py);
                output.From = Compass(output.FromDeg.Value);
            }
            return output;
        }

        var near = NearestRainPixel(g, px, py, thr, (int)Math.Round(150 / kmPerPx));
        if (near is not null)
        {
            output.NearestKm = near.Dist * kmPerPx;
            output.NearestDeg = BearingOf(near.X - px, near.Y - py);
            output.Nearest = Compass(output.NearestDeg.Value);
        }
        if (moving)
        {
            var hit = MarchTo(g, px, py, -ux, -uy, thr, (int)Math.Round(150 / kmPerPx), true, 3, 0.27);
            if (hit is not null)
            {
                var distKm = hit.Steps * kmPerPx;
                var minutes = Math.Max(1, (int)Math.Round(distKm / speed * 60 - output.AgeMin));
                var fromDeg = BearingOf(hit.X - px, hit.Y - py);
                if (minutes <= 120)
                {
                    output.Status = "eta";
                    output.Source = "motion";
                    output.DistKm = distKm;
                    output.Minutes = minutes;
                    output.FromDeg = fromDeg;
                    output.From = Compass(fromDeg);
                    return output;
                }
                output.Approaching = new ApproachingRain { DistKm = distKm, Minutes = minutes, From = Compass(fromDeg), FromDeg = fromDeg };
            }
            if (near is not null)
            {
                var rel = (near.X - px) * ux + (near.Y - py) * uy;
                output.MovingAway = rel > 0;
            }
        }
        else if (near is not null && output.NearestKm <= 40)
        {
            output.Stationary = true;
        }
        output.Status = nowcastFrames.Count > 0 || past.Count > 0 ? "dry" : "nodata";
        output.HorizonMin = moving ? Math.Max(30, Math.Min(120, (int)Math.Round(150 / speed * 60))) : 60;
        return output;
    }

    public static MinutelyOutlook? ShapeOpenMeteoMinutely(string json, long nowMs)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("minutely_15", out var m) || m.ValueKind != JsonValueKind.Object)
            return null;
        if (!m.TryGetProperty("time", out var times) || times.ValueKind != JsonValueKind.Array) return null;
        var precip = m.TryGetProperty("precipitation", out var p) && p.ValueKind == JsonValueKind.Array ? p : default;
        var codes = m.TryGetProperty("weather_code", out var c) && c.ValueKind == JsonValueKind.Array ? c : default;
        var output = new MinutelyOutlook { Fetched = nowMs };
        var n = times.GetArrayLength();
        for (var i = 0; i < n; i++)
        {
            var t = (long)(times[i].GetDouble() * 1000);
            if (t + 15 * 60000 < nowMs) continue;
            var amount = i < precip.GetArrayLength() && precip[i].ValueKind == JsonValueKind.Number ? precip[i].GetDouble() : 0;
            var code = i < codes.GetArrayLength() && codes[i].ValueKind == JsonValueKind.Number ? codes[i].GetInt32() : 0;
            var wet = amount >= 0.1 || (code >= 51 && code <= 67) || (code >= 80 && code <= 82) || code >= 95;
            if (!wet) continue;
            output.WetSlots++;
            if (output.FirstAtMs is null)
            {
                output.FirstAtMs = t;
                output.FirstMm = amount;
                output.FirstCode = code;
            }
        }
        return output;
    }

    public static RainSummary Summarize(ArrivalResult? r, MinutelyOutlook? om, int units, bool clock24, long nowMs)
    {
        var s = new RainSummary();
        if (r is null || r.Status == "nodata")
        {
            if (om?.FirstAtMs is { } first)
            {
                var mins0 = (int)Math.Round((first - nowMs) / 60000.0);
                s.Level = mins0 <= 30 ? "soon" : "later";
                s.Minutes = mins0;
                s.Color = mins0 <= 30 ? Colors.Soon : Colors.Later;
                s.Text = $"☔ Rain likely at {Clock(first, clock24)} (in {FmtMin(Math.Max(1, mins0)).Replace("~", "")}) · no radar coverage here";
                s.Short = $"Rain {Clock(first, clock24)}";
            }
            else if (om is not null)
            {
                s.Level = "dry";
                s.Color = Colors.Dry;
                s.Text = "No rain expected in the next 24 h · no radar coverage here";
                s.Short = "Dry 24 h";
            }
            else
            {
                s.Text = "Nowcast unavailable";
            }
            return s;
        }

        if (r.Status == "now")
        {
            s.Level = "now";
            s.Color = Colors.Now;
            s.Minutes = 0;
            s.Text = "🌧 Rain now";
            if (r.ClearMin is { } clearMin)
            {
                s.Text += " · clearing in " + FmtMin(Math.Max(1, clearMin));
                s.Detail = "trailing edge " + WeatherUnits.JsRound(r.ClearKm ?? 0) + " km upstream";
            }
            else if (r.SpeedKmh is > 0)
            {
                s.Text += " · moving " + r.Heading + " at " + Spd(r.SpeedKmh.Value, units);
            }
            else s.Text += " · not moving much";
            s.Short = "Raining";
            return s;
        }

        if (r.Status == "eta")
        {
            s.Minutes = r.Minutes;
            s.Level = r.Minutes <= 30 ? "soon" : "later";
            s.Color = r.Minutes <= 30 ? Colors.Soon : Colors.Later;
            s.Text = "☔ Rain in " + FmtMin(r.Minutes ?? 1);
            if (r.From.Length > 0) s.Text += " · from the " + r.From;
            if (r.SpeedKmh is > 0) s.Text += " at " + Spd(r.SpeedKmh.Value, units);
            if (r.Source == "nowcast") s.Detail = "RainViewer nowcast frame " + Clock(r.FrameTime * 1000, clock24);
            else if (r.DistKm is { } distKm) s.Detail = "leading edge " + WeatherUnits.JsRound(distKm) + " km away, " + r.Heading + "-bound";
            s.Short = "Rain " + ((r.Minutes ?? 0) < 60 ? $"{r.Minutes} min" : FmtMin(r.Minutes ?? 0).Replace("~", ""));
            return s;
        }

        s.Level = "dry";
        s.Color = Colors.Dry;
        var horizon = r.HorizonMin is { } h ? (h >= 90 ? $"{WeatherUnits.JsRound(h / 60.0)} h" : $"{h} min") : "2 h";
        s.Text = "No rain in the next " + horizon;
        if (r.Approaching is { } approaching)
        {
            s.Text += " · rain " + WeatherUnits.JsRound(approaching.DistKm) + " km to the " + approaching.From +
                      " is heading this way (" + FmtMin(approaching.Minutes) + ")";
            s.Detail = "beyond the 2 h radar horizon";
        }
        else if (r.NearestKm is { } nearestKm)
        {
            var where = WeatherUnits.JsRound(nearestKm) + " km to the " + r.Nearest;
            if (r.MovingAway) s.Text += " · rain " + where + " is moving away";
            else if (r.Stationary) s.Text += " · rain " + where + ", not moving much";
            else s.Text += " · nearest rain " + where;
        }
        if (om?.FirstAtMs is { } firstAt)
        {
            var mins = (int)Math.Round((firstAt - nowMs) / 60000.0);
            if (mins > 0)
            {
                s.Text += " · likely at " + Clock(firstAt, clock24);
                s.Minutes = mins;
                s.Short = "Rain " + Clock(firstAt, clock24);
                s.Level = "later";
                s.Color = Colors.Later;
            }
        }
        else if (om is not null) s.Text += " · none expected in 24 h";
        if (s.Short.Length == 0) s.Short = "Dry " + horizon;
        return s;
    }

    public static List<(int Cx, int Cy, double Ux, double Uy, double Len, bool Local, double Mean)> Arrows(IEnumerable<MotionVector> field, double minCover = 0.04)
    {
        var output = new List<(int, int, double, double, double, bool, double)>();
        foreach (var f in field)
        {
            if (f.Cover < minCover) continue;
            var len = Math.Sqrt(f.Dx * f.Dx + f.Dy * f.Dy);
            output.Add((f.Cx, f.Cy, len > 0 ? f.Dx / len : 0, len > 0 ? f.Dy / len : 0, len, f.Local, f.Mean));
        }
        return output;
    }

    private static string FmtMin(int min)
    {
        if (min < 60) return "~" + min + " min";
        var h = min / 60;
        var m = min % 60;
        return "~" + h + " h" + (m >= 10 ? " " + m + " min" : "");
    }

    private static string Spd(double kmh, int units) => units == WeatherUnits.Metric
        ? $"{WeatherUnits.JsRound(kmh)} km/h"
        : $"{WeatherUnits.JsRound(kmh * 0.621371)} mph";

    private static string Clock(long ms, bool clock24)
    {
        var d = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();
        return clock24 ? d.ToString("HH:mm", CultureInfo.InvariantCulture) : d.ToString("h:mm tt", CultureInfo.InvariantCulture);
    }
}
