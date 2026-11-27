using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BeaconFix.Core;

namespace BeaconFix.Desktop.Controls;

/// <summary>
/// Resolution-independent vector weather icon control for taskbar pills, flyouts, and PNG export.
/// Uses Conditions.AssetIconFile so daytime clear/clouds always render a sun and night clear/clouds
/// render a crescent moon, crisp at any HiDPI scale factor (including 250%).
/// </summary>
public sealed class WeatherIconControl : FrameworkElement
{
    private string _asset = "Sunny.png";

    public WeatherIconControl(double size = 28)
    {
        Width = size;
        Height = size;
        IsHitTestVisible = false;
        SnapsToDevicePixels = false;
    }

    public string AssetName => _asset;

    public void Update(string? iconName, string? conditionText, bool isDay)
    {
        var next = Conditions.AssetIconFile(iconName, conditionText, isDay);
        if (string.Equals(_asset, next, StringComparison.Ordinal)) return;
        _asset = next;
        InvalidateVisual();
    }

    public void SetAsset(string assetFileName)
    {
        _asset = string.IsNullOrWhiteSpace(assetFileName) ? "Sunny.png" : assetFileName;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var s = Math.Min(ActualWidth > 0 ? ActualWidth : Width, ActualHeight > 0 ? ActualHeight : Height);
        if (double.IsNaN(s) || s < 8) return;
        DrawAsset(dc, _asset, s);
    }

    public static void DrawAsset(DrawingContext dc, string asset, double s)
    {
        switch (asset)
        {
            case "Sunny.png":
                DrawSun(dc, s * 0.50, s * 0.50, s * 0.24, s * 0.41, 1.0);
                break;

            case "Clear.png":
                DrawStars(dc, s, [(0.24, 0.25, 0.055), (0.76, 0.24, 0.045), (0.78, 0.70, 0.040)]);
                DrawCrescentMoon(dc, s * 0.50, s * 0.52, s * 0.29);
                break;

            case "Partly-Cloudy.png":
            case "Mostly-Sunny.png":
                DrawSun(dc, s * 0.35, s * 0.35, s * 0.18, s * 0.30, 0.95);
                DrawCloud(dc, s * 0.55, s * 0.63, s * 0.72, Color.FromRgb(244, 248, 253), Color.FromRgb(198, 212, 229));
                break;

            case "Mostly-Cloudy.png":
                DrawSun(dc, s * 0.30, s * 0.31, s * 0.14, s * 0.24, 0.85);
                DrawCloud(dc, s * 0.44, s * 0.50, s * 0.62, Color.FromRgb(158, 177, 199), Color.FromRgb(118, 138, 163));
                DrawCloud(dc, s * 0.56, s * 0.65, s * 0.74, Color.FromRgb(236, 243, 251), Color.FromRgb(186, 202, 222));
                break;

            case "Mostly-Clear.png":
                DrawStars(dc, s, [(0.20, 0.24, 0.048), (0.76, 0.22, 0.042)]);
                DrawCrescentMoon(dc, s * 0.37, s * 0.36, s * 0.22);
                DrawCloud(dc, s * 0.56, s * 0.66, s * 0.72, Color.FromRgb(210, 224, 242), Color.FromRgb(149, 169, 196));
                break;

            case "Cloudy.png":
                DrawCloud(dc, s * 0.42, s * 0.45, s * 0.66, Color.FromRgb(148, 167, 190), Color.FromRgb(108, 127, 152));
                DrawCloud(dc, s * 0.55, s * 0.62, s * 0.76, Color.FromRgb(226, 235, 246), Color.FromRgb(173, 190, 212));
                break;

            case "Shower.png":
                DrawSun(dc, s * 0.31, s * 0.28, s * 0.14, s * 0.23, 0.9);
                DrawCloud(dc, s * 0.54, s * 0.50, s * 0.72, Color.FromRgb(214, 226, 241), Color.FromRgb(154, 174, 199));
                DrawRainDrops(dc, s, [(0.36, 0.69), (0.52, 0.72), (0.68, 0.69)], s * 0.15, Color.FromRgb(56, 189, 248));
                break;

            case "Rain.png":
                DrawCloud(dc, s * 0.44, s * 0.39, s * 0.60, Color.FromRgb(126, 146, 172), Color.FromRgb(92, 111, 136));
                DrawCloud(dc, s * 0.54, s * 0.50, s * 0.76, Color.FromRgb(186, 203, 224), Color.FromRgb(132, 153, 179));
                DrawRainDrops(dc, s, [(0.30, 0.68), (0.45, 0.71), (0.60, 0.68), (0.74, 0.71)], s * 0.18, Color.FromRgb(14, 165, 233));
                break;

            case "Freezing-Rain.png":
            case "Sleet.png":
                DrawCloud(dc, s * 0.52, s * 0.48, s * 0.76, Color.FromRgb(184, 204, 226), Color.FromRgb(130, 154, 182));
                DrawRainDrops(dc, s, [(0.33, 0.68), (0.63, 0.68)], s * 0.17, Color.FromRgb(56, 189, 248));
                DrawSnowflake(dc, s * 0.48, s * 0.79, s * 0.085, Color.FromRgb(224, 242, 254));
                DrawSnowflake(dc, s * 0.74, s * 0.78, s * 0.075, Color.FromRgb(186, 230, 253));
                break;

            case "Light-Snow.png":
                DrawCloud(dc, s * 0.52, s * 0.48, s * 0.74, Color.FromRgb(224, 235, 248), Color.FromRgb(169, 190, 214));
                DrawSnowflake(dc, s * 0.35, s * 0.76, s * 0.080, Color.FromRgb(224, 247, 250));
                DrawSnowflake(dc, s * 0.53, s * 0.82, s * 0.088, Color.FromRgb(186, 230, 253));
                DrawSnowflake(dc, s * 0.70, s * 0.75, s * 0.078, Color.FromRgb(224, 247, 250));
                break;

            case "Heavy-Snow.png":
                DrawCloud(dc, s * 0.43, s * 0.38, s * 0.60, Color.FromRgb(138, 158, 184), Color.FromRgb(102, 122, 148));
                DrawCloud(dc, s * 0.54, s * 0.49, s * 0.76, Color.FromRgb(208, 223, 240), Color.FromRgb(152, 174, 200));
                DrawSnowflake(dc, s * 0.28, s * 0.73, s * 0.082, Color.FromRgb(240, 249, 255));
                DrawSnowflake(dc, s * 0.45, s * 0.82, s * 0.095, Color.FromRgb(186, 230, 253));
                DrawSnowflake(dc, s * 0.62, s * 0.73, s * 0.085, Color.FromRgb(240, 249, 255));
                DrawSnowflake(dc, s * 0.76, s * 0.82, s * 0.080, Color.FromRgb(186, 230, 253));
                break;

            case "Thunderstorm.png":
                DrawCloud(dc, s * 0.44, s * 0.38, s * 0.60, Color.FromRgb(90, 105, 128), Color.FromRgb(61, 74, 94));
                DrawCloud(dc, s * 0.54, s * 0.49, s * 0.77, Color.FromRgb(124, 141, 166), Color.FromRgb(82, 97, 120));
                DrawRainDrops(dc, s, [(0.29, 0.69), (0.73, 0.69)], s * 0.16, Color.FromRgb(56, 189, 248));
                DrawLightning(dc, s * 0.51, s * 0.55, s * 0.24, s * 0.37);
                break;

            case "Smoke.png":
                DrawCloud(dc, s * 0.52, s * 0.42, s * 0.70, Color.FromRgb(194, 184, 172), Color.FromRgb(148, 136, 124));
                DrawMistBars(dc, s, Color.FromArgb(215, 214, 190, 162));
                break;

            case "Fog.png":
                DrawCloud(dc, s * 0.52, s * 0.42, s * 0.70, Color.FromRgb(203, 216, 230), Color.FromRgb(156, 173, 192));
                DrawMistBars(dc, s, Color.FromArgb(220, 196, 214, 232));
                break;

            case "Windy.png":
                DrawWindRibbons(dc, s);
                break;

            default:
                DrawSun(dc, s * 0.50, s * 0.50, s * 0.24, s * 0.41, 1.0);
                break;
        }
    }

    private static void DrawSun(DrawingContext dc, double cx, double cy, double coreR, double rayOuterR, double opacity)
    {
        var glow = new RadialGradientBrush(
            Color.FromArgb((byte)(120 * opacity), 255, 214, 79),
            Color.FromArgb(0, 255, 179, 0));
        dc.DrawEllipse(glow, null, new Point(cx, cy), rayOuterR * 1.08, rayOuterR * 1.08);

        var rayPen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(240 * opacity), 255, 202, 40)), Math.Max(1.4, coreR * 0.24))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        var rayInnerR = coreR * 1.30;
        for (var i = 0; i < 8; i++)
        {
            var angle = i * Math.PI / 4.0;
            var cos = Math.Cos(angle);
            var sin = Math.Sin(angle);
            dc.DrawLine(rayPen,
                new Point(cx + cos * rayInnerR, cy + sin * rayInnerR),
                new Point(cx + cos * rayOuterR, cy + sin * rayOuterR));
        }

        var disc = new LinearGradientBrush(
            Color.FromArgb((byte)(255 * opacity), 255, 235, 122),
            Color.FromArgb((byte)(255 * opacity), 255, 159, 28),
            new Point(0.2, 0.1), new Point(0.85, 0.9));
        var rimPen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(180 * opacity), 255, 245, 180)), Math.Max(0.8, coreR * 0.08));
        dc.DrawEllipse(disc, rimPen, new Point(cx, cy), coreR, coreR);
    }

    private static void DrawCrescentMoon(DrawingContext dc, double cx, double cy, double r)
    {
        var glow = new RadialGradientBrush(
            Color.FromArgb(85, 199, 224, 255),
            Color.FromArgb(0, 148, 187, 255));
        dc.DrawEllipse(glow, null, new Point(cx, cy), r * 1.45, r * 1.45);

        var outer = new EllipseGeometry(new Point(cx, cy), r, r);
        var cutout = new EllipseGeometry(new Point(cx + r * 0.44, cy - r * 0.28), r * 0.86, r * 0.86);
        var crescent = new CombinedGeometry(GeometryCombineMode.Exclude, outer, cutout);

        var fill = new LinearGradientBrush(
            Color.FromRgb(254, 249, 214),
            Color.FromRgb(226, 206, 138),
            new Point(0.15, 0.1), new Point(0.85, 0.9));
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(160, 255, 252, 230)), Math.Max(0.7, r * 0.06));
        dc.DrawGeometry(fill, pen, crescent);
    }

    private static void DrawStars(DrawingContext dc, double s, ReadOnlySpan<(double X, double Y, double R)> stars)
    {
        var fill = new SolidColorBrush(Color.FromRgb(254, 249, 195));
        foreach (var (nx, ny, nr) in stars)
        {
            var cx = s * nx;
            var cy = s * ny;
            var r = s * nr;
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new Point(cx, cy - r), true, true);
                ctx.LineTo(new Point(cx + r * 0.32, cy - r * 0.32), true, false);
                ctx.LineTo(new Point(cx + r, cy), true, false);
                ctx.LineTo(new Point(cx + r * 0.32, cy + r * 0.32), true, false);
                ctx.LineTo(new Point(cx, cy + r), true, false);
                ctx.LineTo(new Point(cx - r * 0.32, cy + r * 0.32), true, false);
                ctx.LineTo(new Point(cx - r, cy), true, false);
                ctx.LineTo(new Point(cx - r * 0.32, cy - r * 0.32), true, false);
            }
            g.Freeze();
            dc.DrawGeometry(fill, null, g);
        }
    }

    private static void DrawCloud(DrawingContext dc, double cx, double cy, double width, Color topColor, Color bottomColor)
    {
        var h = width * 0.52;
        var left = cx - width * 0.50;
        var baseY = cy + h * 0.28;

        Geometry puff1 = new EllipseGeometry(new Point(left + width * 0.26, baseY - h * 0.30), width * 0.21, h * 0.34);
        Geometry puff2 = new EllipseGeometry(new Point(left + width * 0.50, baseY - h * 0.48), width * 0.26, h * 0.46);
        Geometry puff3 = new EllipseGeometry(new Point(left + width * 0.74, baseY - h * 0.28), width * 0.19, h * 0.32);
        Geometry body = new RectangleGeometry(
            new Rect(left + width * 0.08, baseY - h * 0.34, width * 0.84, h * 0.38),
            h * 0.19, h * 0.19);

        var merged = new CombinedGeometry(GeometryCombineMode.Union,
            new CombinedGeometry(GeometryCombineMode.Union, puff1, puff2),
            new CombinedGeometry(GeometryCombineMode.Union, puff3, body));

        var fill = new LinearGradientBrush(topColor, bottomColor, new Point(0.5, 0.0), new Point(0.5, 1.0));
        var rim = new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), Math.Max(0.7, width * 0.025));
        dc.DrawGeometry(fill, rim, merged);
    }

    private static void DrawRainDrops(DrawingContext dc, double s, ReadOnlySpan<(double X, double Y)> anchors, double len, Color color)
    {
        var pen = new Pen(new SolidColorBrush(color), Math.Max(1.5, s * 0.062))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        foreach (var (nx, ny) in anchors)
        {
            var x = s * nx;
            var y = s * ny;
            dc.DrawLine(pen, new Point(x, y), new Point(x - len * 0.36, y + len));
        }
    }

    private static void DrawSnowflake(DrawingContext dc, double cx, double cy, double r, Color color)
    {
        var pen = new Pen(new SolidColorBrush(color), Math.Max(1.2, r * 0.30))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        for (var i = 0; i < 3; i++)
        {
            var angle = i * Math.PI / 3.0;
            var dx = Math.Cos(angle) * r;
            var dy = Math.Sin(angle) * r;
            dc.DrawLine(pen, new Point(cx - dx, cy - dy), new Point(cx + dx, cy + dy));
        }
    }

    private static void DrawLightning(DrawingContext dc, double cx, double topY, double w, double h)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(cx + w * 0.12, topY), true, true);
            ctx.LineTo(new Point(cx - w * 0.38, topY + h * 0.52), true, false);
            ctx.LineTo(new Point(cx - w * 0.02, topY + h * 0.52), true, false);
            ctx.LineTo(new Point(cx - w * 0.22, topY + h), true, false);
            ctx.LineTo(new Point(cx + w * 0.42, topY + h * 0.40), true, false);
            ctx.LineTo(new Point(cx + w * 0.05, topY + h * 0.40), true, false);
        }
        g.Freeze();
        var fill = new LinearGradientBrush(Color.FromRgb(254, 240, 138), Color.FromRgb(245, 158, 11), new Point(0.3, 0), new Point(0.7, 1));
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 251, 235)), Math.Max(0.6, w * 0.05));
        dc.DrawGeometry(fill, pen, g);
    }

    private static void DrawMistBars(DrawingContext dc, double s, Color color)
    {
        var pen = new Pen(new SolidColorBrush(color), Math.Max(1.6, s * 0.065))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        dc.DrawLine(pen, new Point(s * 0.18, s * 0.64), new Point(s * 0.82, s * 0.64));
        dc.DrawLine(pen, new Point(s * 0.24, s * 0.76), new Point(s * 0.78, s * 0.76));
        dc.DrawLine(pen, new Point(s * 0.16, s * 0.88), new Point(s * 0.68, s * 0.88));
    }

    private static void DrawWindRibbons(DrawingContext dc, double s)
    {
        var pen1 = new Pen(new SolidColorBrush(Color.FromRgb(125, 211, 252)), Math.Max(1.6, s * 0.068))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        var pen2 = new Pen(new SolidColorBrush(Color.FromRgb(226, 232, 240)), Math.Max(1.5, s * 0.062))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };

        DrawCurlRibbon(dc, pen1, s * 0.14, s * 0.36, s * 0.74, s * 0.09, true);
        DrawCurlRibbon(dc, pen2, s * 0.10, s * 0.54, s * 0.86, s * 0.10, false);
        DrawCurlRibbon(dc, pen1, s * 0.20, s * 0.72, s * 0.64, s * 0.08, false);
    }

    private static void DrawCurlRibbon(DrawingContext dc, Pen pen, double x1, double y, double x2, double curlR, bool curlUp)
    {
        var dir = curlUp ? -1.0 : 1.0;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(x1, y), false, false);
            ctx.LineTo(new Point(x2 - curlR, y), true, true);
            ctx.ArcTo(
                new Point(x2 - curlR, y + dir * curlR * 1.8),
                new Size(curlR, curlR * 0.9),
                0,
                true,
                curlUp ? SweepDirection.Counterclockwise : SweepDirection.Clockwise,
                true,
                true);
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    public static void ExportAllPngs(string outputDirectory, int pixelSize = 128)
    {
        Directory.CreateDirectory(outputDirectory);
        string[] files =
        [
            "Sunny.png",
            "Clear.png",
            "Partly-Cloudy.png",
            "Mostly-Sunny.png",
            "Mostly-Cloudy.png",
            "Mostly-Clear.png",
            "Cloudy.png",
            "Shower.png",
            "Rain.png",
            "Freezing-Rain.png",
            "Sleet.png",
            "Light-Snow.png",
            "Heavy-Snow.png",
            "Thunderstorm.png",
            "Fog.png",
            "Smoke.png",
            "Windy.png",
        ];

        foreach (var file in files)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                DrawAsset(dc, file, pixelSize);
            }
            var bmp = new RenderTargetBitmap(pixelSize, pixelSize, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            bmp.Freeze();

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            var outPath = Path.Combine(outputDirectory, file);
            using var stream = File.Create(outPath);
            encoder.Save(stream);
        }
    }
}
