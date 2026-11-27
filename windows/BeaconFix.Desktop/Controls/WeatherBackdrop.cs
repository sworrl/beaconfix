using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using BeaconFix.Core;

namespace BeaconFix.Desktop.Controls;

/// <summary>Animated, data-driven weather scene behind the UI. It draws the sky implied by
/// the current conditions (sun, moon, stars, clouds, rain, snow, lightning) rather than a
/// flat tint, so the window and the Widgets-board card tell the same visual story.</summary>
public sealed class WeatherBackdrop : FrameworkElement
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private WeatherTheme _theme = new("#071E33", "#0B3550", "#FFD166", "#CFE9F7", "☀️");
    private string _condition = "";
    private string _rain = "";
    private bool _isDay = true;
    private bool _alert;
    private double _temp = 70;
    private double _time;
    private long _lastFrame;

    public WeatherBackdrop()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) => StartAnimation();
        Unloaded += (_, _) => _timer.Stop();
        // Closing to the tray hides the window but does not unload it. Stop the 20 fps
        // backdrop while hidden so it isn't burning CPU and allocating draw objects.
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) StartAnimation();
            else _timer.Stop();
        };
        _timer.Tick += (_, _) =>
        {
            if (!IsVisible) return;
            var now = Environment.TickCount64;
            var dt = Math.Min(0.1, (now - _lastFrame) / 1000.0);
            _lastFrame = now;
            _time += dt;
            InvalidateVisual();
        };
    }

    private void StartAnimation()
    {
        if (!IsVisible) return;
        if (Environment.GetEnvironmentVariable("BEACONFIX_NO_BACKDROP") == "1") { _timer.Stop(); return; }
        _lastFrame = Environment.TickCount64;
        _timer.Start();
    }

    /// <summary>Stop the 20 fps redraw while the window is hidden/minimized.</summary>
    public void Pause() => _timer.Stop();

    /// <summary>Resume the redraw when the window becomes visible again.</summary>
    public void Resume()
    {
        if (IsVisible) StartAnimation();
    }

    public void Update(WeatherTheme theme, string condition, bool isDay, double temp, string rain, bool alert)
    {
        _theme = theme;
        _condition = condition ?? "";
        _isDay = isDay;
        _temp = temp;
        _rain = rain ?? "";
        _alert = alert;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 10 || h < 10) return;

        var start = Parse(_theme.Start);
        var end = Parse(_theme.End);
        dc.DrawRectangle(new LinearGradientBrush(start, end, 90), null, new Rect(0, 0, w, h));

        var condition = _condition.ToLowerInvariant();
        var raining = _rain is "now" or "soon" || condition.Contains("rain") || condition.Contains("shower") || condition.Contains("drizzle");
        var storm = condition.Contains("thunder") || condition.Contains("storm");
        var snow = condition.Contains("snow") || condition.Contains("sleet");
        var cloudy = condition.Contains("cloud") || condition.Contains("overcast") || raining || storm;
        var clear = !cloudy && !snow;

        if (!_isDay)
        {
            DrawStars(dc, w, h);
            DrawMoon(dc, w * 0.82, h * 0.17, Math.Min(w, h) * 0.07);
        }
        else if (!cloudy)
        {
            DrawSun(dc, w * 0.83, h * 0.16, Math.Min(w, h) * 0.12, _temp >= 90);
        }
        else if (!raining && !snow)
        {
            DrawSun(dc, w * 0.84, h * 0.14, Math.Min(w, h) * 0.09, false, 0.55);
        }

        if (cloudy)
        {
            var cloudColor = storm ? Color.FromArgb(150, 40, 38, 58)
                : snow ? Color.FromArgb(160, 190, 215, 235)
                : Color.FromArgb(140, 120, 145, 175);
            for (var i = 0; i < 4; i++)
            {
                var x = ((i * 0.31 + _time * (0.008 + i * 0.002)) % 1.25 - 0.15) * w;
                var y = h * (0.12 + i * 0.09);
                DrawCloud(dc, x, y, Math.Min(w, h) * (0.16 + i * 0.015), cloudColor);
            }
        }

        if (raining)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(storm ? (byte)135 : (byte)95, 150, 205, 240)), storm ? 1.6 : 1.1);
            var count = (int)Math.Clamp(w / 14, 25, 90);
            for (var i = 0; i < count; i++)
            {
                var seed = Hash(i);
                var x = ((seed % 1000) / 1000.0) * w + _time * 55;
                var y = ((seed / 1000 % 1000) / 1000.0 * h + _time * (storm ? 520 : 360)) % (h + 40) - 20;
                dc.DrawLine(pen, new Point(x % w, y), new Point((x % w) - 7, y + 22));
            }
        }

        if (snow)
        {
            var brush = new SolidColorBrush(Color.FromArgb(185, 235, 245, 255));
            var count = (int)Math.Clamp(w / 16, 25, 80);
            for (var i = 0; i < count; i++)
            {
                var seed = Hash(i + 500);
                var x = ((seed % 997) / 997.0) * w + Math.Sin(_time * 0.8 + i) * 12;
                var y = (((seed / 997 % 991) / 991.0 * h) + _time * 55) % (h + 30) - 15;
                dc.DrawEllipse(brush, null, new Point(x % w, y), 1.4 + (i % 3), 1.4 + (i % 3));
            }
        }

        if (storm)
        {
            var phase = _time % 7.5;
            if (phase < 0.28)
            {
                var flash = new SolidColorBrush(Color.FromArgb((byte)(170 * (1 - phase / 0.28)), 235, 240, 255));
                dc.DrawRectangle(flash, null, new Rect(0, 0, w, h));
                var bolt = new StreamGeometry();
                using (var ctx = bolt.Open())
                {
                    ctx.BeginFigure(new Point(w * 0.28, h * 0.10), true, true);
                    ctx.LineTo(new Point(w * 0.23, h * 0.34), true, false);
                    ctx.LineTo(new Point(w * 0.28, h * 0.34), true, false);
                    ctx.LineTo(new Point(w * 0.24, h * 0.56), true, false);
                    ctx.LineTo(new Point(w * 0.34, h * 0.30), true, false);
                    ctx.LineTo(new Point(w * 0.29, h * 0.30), true, false);
                    ctx.LineTo(new Point(w * 0.33, h * 0.10), true, false);
                }
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(220, 255, 245, 180)), null, bolt);
            }
        }

        if (_alert)
        {
            var alertBrush = new LinearGradientBrush(Color.FromArgb(80, 255, 60, 70), Color.FromArgb(0, 255, 60, 70), 90);
            dc.DrawRectangle(alertBrush, null, new Rect(0, 0, w, h * 0.35));
        }
    }

    private void DrawSun(DrawingContext dc, double x, double y, double r, bool hot, double opacity = 0.9)
    {
        var glow = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.5, 0.5),
            Center = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5,
        };
        glow.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(90 * opacity), 255, 210, 120), 0));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 210, 120), 1));
        dc.DrawEllipse(glow, null, new Point(x, y), r * 2.6, r * 2.6);
        var core = hot ? Color.FromRgb(255, 175, 60) : Color.FromRgb(255, 225, 150);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(220 * opacity), core.R, core.G, core.B)), null, new Point(x, y), r, r);
    }

    private void DrawMoon(DrawingContext dc, double x, double y, double r)
    {
        var glow = new RadialGradientBrush(Color.FromArgb(70, 190, 210, 255), Color.FromArgb(0, 190, 210, 255));
        dc.DrawEllipse(glow, null, new Point(x, y), r * 2.3, r * 2.3);
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(235, 240, 255)), null, new Point(x, y), r, r);
        dc.DrawEllipse(new SolidColorBrush(Parse(_theme.End)), null, new Point(x + r * 0.48, y - r * 0.18), r * 0.9, r * 0.9);
    }

    private void DrawStars(DrawingContext dc, double w, double h)
    {
        var brush = new SolidColorBrush(Color.FromArgb(170, 225, 235, 255));
        for (var i = 0; i < 70; i++)
        {
            var seed = Hash(i + 900);
            var x = (seed % 1000) / 1000.0 * w;
            var y = ((seed / 1000) % 1000) / 1000.0 * h * 0.62;
            var twinkle = 0.45 + 0.55 * Math.Abs(Math.Sin(_time * 0.7 + i));
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(100 + 90 * twinkle), brush.Color.R, brush.Color.G, brush.Color.B)), null, new Point(x, y), 0.8 + (i % 3) * 0.55, 0.8 + (i % 3) * 0.55);
        }
    }

    private static void DrawCloud(DrawingContext dc, double x, double y, double r, Color color)
    {
        var brush = new SolidColorBrush(color);
        dc.DrawEllipse(brush, null, new Point(x, y), r, r * 0.62);
        dc.DrawEllipse(brush, null, new Point(x + r * 0.8, y + r * 0.08), r * 0.74, r * 0.52);
        dc.DrawEllipse(brush, null, new Point(x - r * 0.8, y + r * 0.1), r * 0.66, r * 0.44);
        dc.DrawEllipse(brush, null, new Point(x + r * 0.1, y - r * 0.28), r * 0.62, r * 0.48);
        dc.DrawRectangle(brush, null, new Rect(x - r * 1.3, y, r * 2.7, r * 0.52));
    }

    private static uint Hash(int n)
    {
        unchecked
        {
            var x = (uint)(n * 747796405 + 2891336453);
            x = ((x >> ((int)(x >> 28) + 4)) ^ x) * 277803737;
            return (x >> 22) ^ x;
        }
    }

    private static Color Parse(string hex)
    {
        try
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            return Color.FromRgb(c.R, c.G, c.B);
        }
        catch
        {
            return Color.FromRgb(8, 16, 28);
        }
    }
}
