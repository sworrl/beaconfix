using System.IO.Compression;
using System.Text;
using BeaconFix.Core;

namespace BeaconFix.Widget;

/// <summary>Draws a small weather scene (sky, sun/moon, clouds, rain, snow, lightning) as a
/// PNG data URI for the Adaptive Card background. The card therefore carries the same
/// visual weather story as the desktop app, without a local HTTP server.</summary>
public static class BackgroundArt
{
    private const int W = 600;
    private const int H = 300;

    public static string ForSnapshot(WidgetSnapshot? snapshot)
    {
        var theme = snapshot is null
            ? new WeatherTheme("#FF08101C", "#FF12263A", "#00E5FF", "#9AA9BF", "◎")
            : WeatherThemes.For(snapshot);
        var condition = snapshot?.Weather.Current.Condition?.ToLowerInvariant() ?? "";
        var rain = snapshot?.Weather.Rain.Level ?? "";
        var isDay = snapshot?.Weather.IsDay ?? true;
        var temp = snapshot?.Weather.Current.TempValue ?? 70;
        var alert = snapshot?.Weather.Alerts.Count > 0;
        return SceneDataUri(theme, condition, rain, isDay, temp, alert);
    }

    private static string SceneDataUri(WeatherTheme theme, string condition, string rain, bool isDay, double temp, bool alert)
    {
        var px = new byte[W * H * 3];
        var start = Parse(theme.Start);
        var end = Parse(theme.End);
        for (var y = 0; y < H; y++)
        {
            var t = y / (double)(H - 1);
            var r = (byte)Math.Round(start.R + (end.R - start.R) * t);
            var g = (byte)Math.Round(start.G + (end.G - start.G) * t);
            var b = (byte)Math.Round(start.B + (end.B - start.B) * t);
            for (var x = 0; x < W; x++) Set(px, x, y, r, g, b);
        }

        var raining = rain is "now" or "soon" || condition.Contains("rain") || condition.Contains("shower") || condition.Contains("drizzle");
        var storm = condition.Contains("thunder") || condition.Contains("storm");
        var snow = condition.Contains("snow") || condition.Contains("sleet");
        var cloudy = condition.Contains("cloud") || condition.Contains("overcast") || raining || storm;

        if (!isDay)
        {
            for (var i = 0; i < 90; i++)
            {
                var x = (int)(Rand(i * 3 + 1) * W);
                var y = (int)(Rand(i * 3 + 2) * H * 0.68);
                var a = 0.25 + Rand(i * 3 + 3) * 0.65;
                Dot(px, x, y, 1, 235, 240, 255, a);
            }
            Circle(px, (int)(W * 0.82), (int)(H * 0.18), 34, 240, 244, 255, 0.92);
            Circle(px, (int)(W * 0.855), (int)(H * 0.155), 30, (byte)(start.R / 2), (byte)(start.G / 2), (byte)(start.B / 2), 1.0);
        }
        else if (!cloudy || snow)
        {
            Sun(px, (int)(W * 0.82), (int)(H * 0.18), 70, temp >= 90, cloudy ? 0.45 : 0.95);
        }

        if (cloudy)
        {
            var cloud = storm ? ((byte)40, (byte)38, (byte)58) : snow ? ((byte)205, (byte)222, (byte)238) : ((byte)120, (byte)145, (byte)175);
            for (var i = 0; i < 5; i++)
            {
                var cx = (int)((0.1 + i * 0.22) * W + Rand(i + 20) * 70);
                var cy = (int)((0.10 + Rand(i + 30) * 0.20) * H);
                Cloud(px, cx, cy, 70 + (int)(Rand(i + 40) * 40), cloud.Item1, cloud.Item2, cloud.Item3, storm ? 0.55 : 0.38);
            }
        }

        if (raining)
        {
            for (var i = 0; i < 110; i++)
            {
                var x = (int)(Rand(i + 100) * W);
                var y = (int)(Rand(i + 300) * H);
                Line(px, x, y, x - 7, Math.Min(H - 1, y + 22), 150, 205, 240, storm ? 0.55 : 0.38);
            }
        }

        if (snow)
        {
            for (var i = 0; i < 100; i++)
            {
                var x = (int)(Rand(i + 600) * W);
                var y = (int)(Rand(i + 800) * H);
                Circle(px, x, y, 1 + (i % 3), 235, 245, 255, 0.55);
            }
        }

        if (storm)
        {
            Line(px, 170, 20, 145, 105, 255, 245, 180, 0.85);
            Line(px, 145, 105, 165, 105, 255, 245, 180, 0.85);
            Line(px, 165, 105, 140, 190, 255, 245, 180, 0.85);
            Line(px, 140, 190, 190, 92, 255, 245, 180, 0.7);
            Line(px, 190, 92, 172, 92, 255, 245, 180, 0.7);
        }

        if (alert)
        {
            for (var y = 0; y < H; y++)
            {
                var a = 0.22 * (1 - y / (double)H);
                for (var x = 0; x < W; x++) Blend(px, x, y, 255, 50, 60, a);
            }
        }

        // Slight dark vignette keeps white text readable over the scene.
        for (var y = 0; y < H; y++)
        {
            var a = 0.38 * (y / (double)H);
            for (var x = 0; x < W; x++) Blend(px, x, y, 4, 8, 15, a);
        }

        return Encode(px, W, H);
    }

    private static void Sun(byte[] px, int cx, int cy, int radius, bool hot, double opacity)
    {
        for (var y = -radius * 3; y <= radius * 3; y++)
        for (var x = -radius * 3; x <= radius * 3; x++)
        {
            var d = Math.Sqrt(x * x + y * y);
            if (d > radius * 3) continue;
            var a = Math.Max(0, 1 - d / (radius * 3.0)) * 0.35 * opacity;
            Blend(px, cx + x, cy + y, 255, (byte)(hot ? 170 : 215), 60, a);
        }
        Circle(px, cx, cy, (int)(radius * 0.55), 255, (byte)(hot ? 180 : 230), (byte)(hot ? 80 : 150), opacity);
    }

    private static void Cloud(byte[] px, int cx, int cy, int r, byte red, byte green, byte blue, double alpha)
    {
        Ellipse(px, cx, cy, r, (int)(r * 0.62), red, green, blue, alpha);
        Ellipse(px, cx + (int)(r * 0.8), cy + 4, (int)(r * 0.74), (int)(r * 0.52), red, green, blue, alpha);
        Ellipse(px, cx - (int)(r * 0.8), cy + 5, (int)(r * 0.66), (int)(r * 0.44), red, green, blue, alpha);
        Ellipse(px, cx, cy - (int)(r * 0.3), (int)(r * 0.62), (int)(r * 0.48), red, green, blue, alpha);
        for (var x = cx - (int)(r * 1.3); x < cx + (int)(r * 1.3); x++)
        for (var y = cy; y < cy + (int)(r * 0.5); y++)
            Blend(px, x, y, red, green, blue, alpha);
    }

    private static void Ellipse(byte[] px, int cx, int cy, int rx, int ry, byte red, byte green, byte blue, double alpha)
    {
        for (var y = -ry; y <= ry; y++)
        for (var x = -rx; x <= rx; x++)
        {
            var d = (x * x) / (double)(rx * rx) + (y * y) / (double)(ry * ry);
            if (d <= 1) Blend(px, cx + x, cy + y, red, green, blue, alpha * (1 - d * 0.25));
        }
    }

    private static void Circle(byte[] px, int cx, int cy, int r, byte red, byte green, byte blue, double alpha)
    {
        for (var y = -r; y <= r; y++)
        for (var x = -r; x <= r; x++)
            if (x * x + y * y <= r * r) Blend(px, cx + x, cy + y, red, green, blue, alpha);
    }

    private static void Dot(byte[] px, int x, int y, int r, byte red, byte green, byte blue, double alpha)
        => Circle(px, x, y, r, red, green, blue, alpha);

    private static void Line(byte[] px, int x0, int y0, int x1, int y1, byte red, byte green, byte blue, double alpha)
    {
        var dx = Math.Abs(x1 - x0);
        var dy = Math.Abs(y1 - y0);
        var sx = x0 < x1 ? 1 : -1;
        var sy = y0 < y1 ? 1 : -1;
        var err = dx - dy;
        while (true)
        {
            Blend(px, x0, y0, red, green, blue, alpha);
            Blend(px, x0 + 1, y0, red, green, blue, alpha * 0.7);
            if (x0 == x1 && y0 == y1) break;
            var e2 = 2 * err;
            if (e2 > -dy) { err -= dy; x0 += sx; }
            if (e2 < dx) { err += dx; y0 += sy; }
        }
    }

    private static void Set(byte[] px, int x, int y, byte r, byte g, byte b)
    {
        if (x < 0 || y < 0 || x >= W || y >= H) return;
        var i = (y * W + x) * 3;
        px[i] = r; px[i + 1] = g; px[i + 2] = b;
    }

    private static void Blend(byte[] px, int x, int y, byte r, byte g, byte b, double a)
    {
        if (x < 0 || y < 0 || x >= W || y >= H || a <= 0) return;
        a = Math.Min(1, a);
        var i = (y * W + x) * 3;
        px[i] = (byte)(px[i] * (1 - a) + r * a);
        px[i + 1] = (byte)(px[i + 1] * (1 - a) + g * a);
        px[i + 2] = (byte)(px[i + 2] * (1 - a) + b * a);
    }

    private static double Rand(int seed)
    {
        unchecked
        {
            var x = (uint)(seed * 747796405 + 2891336453);
            x = ((x >> ((int)(x >> 28) + 4)) ^ x) * 277803737;
            x = (x >> 22) ^ x;
            return (x & 0xFFFFFF) / (double)0xFFFFFF;
        }
    }

    private static string Encode(byte[] pixels, int width, int height)
    {
        var raw = new byte[height * (1 + width * 3)];
        var o = 0;
        for (var y = 0; y < height; y++)
        {
            raw[o++] = 0;
            Buffer.BlockCopy(pixels, y * width * 3, raw, o, width * 3);
            o += width * 3;
        }
        byte[] compressed;
        using (var output = new MemoryStream())
        {
            using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(raw, 0, raw.Length);
            compressed = output.ToArray();
        }
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        WriteInt(ihdr, 0, width); WriteInt(ihdr, 4, height);
        ihdr[8] = 8; ihdr[9] = 2;
        WriteChunk(png, "IHDR", ihdr);
        WriteChunk(png, "IDAT", compressed);
        WriteChunk(png, "IEND", []);
        return "data:image/png;base64," + Convert.ToBase64String(png.ToArray());
    }

    private static (int R, int G, int B) Parse(string hex)
    {
        var value = hex.TrimStart('#');
        if (value.Length == 8) value = value[2..];
        if (value.Length != 6) value = "08101C";
        return (Convert.ToInt32(value[..2], 16), Convert.ToInt32(value.Substring(2, 2), 16), Convert.ToInt32(value.Substring(4, 2), 16));
    }

    private static void WriteInt(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        var length = new byte[4]; WriteInt(length, 0, data.Length); stream.Write(length);
        var typeBytes = Encoding.ASCII.GetBytes(type); stream.Write(typeBytes); stream.Write(data);
        var crcBytes = new byte[4]; WriteInt(crcBytes, 0, Crc32(typeBytes, data)); stream.Write(crcBytes);
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static int Crc32(byte[] first, byte[] second)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in first) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        foreach (var b in second) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return unchecked((int)(crc ^ 0xFFFFFFFFu));
    }
}

