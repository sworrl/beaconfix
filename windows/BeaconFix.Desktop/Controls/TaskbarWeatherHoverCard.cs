using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using BeaconFix.Core;

namespace BeaconFix.Desktop.Controls;

/// <summary>
/// Non-activating, click-through minimalist floating hover card anchored above the taskbar weather pill.
/// Shows secondary details on hover so the taskbar bar itself never contracts or shifts its layout.
/// </summary>
public sealed class TaskbarWeatherHoverCard : Window
{
    private const double CardDipWidth = 340;
    private const double OuterMarginDip = 10;

    private readonly Border _outerShell;
    private readonly TextBlock _placeText;
    private readonly TextBlock _fixText;
    private readonly TextBlock _tempConditionText;
    private readonly TextBlock _windText;
    private readonly TextBlock _humidityText;
    private readonly TextBlock _pressureText;
    private readonly TextBlock _sunAirText;
    private readonly Border _statusBorder;
    private readonly TextBlock _statusText;
    private readonly TextBlock _footerText;

    private WidgetSnapshot? _snapshot;

    public TaskbarWeatherHoverCard()
    {
        var uiFont = new FontFamily("Segoe UI Variable Text, Segoe UI");

        Title = "BeaconFix Weather Preview";
        Width = CardDipWidth;
        MinWidth = CardDipWidth;
        MaxWidth = CardDipWidth;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        Topmost = true;

        var outerShell = new Border
        {
            Width = CardDipWidth - OuterMarginDip * 2,
            Margin = new Thickness(OuterMarginDip),
            CornerRadius = new CornerRadius(11),
            Background = BrushHex("#EE0B1322"),
            BorderBrush = BrushHex("#34FFFFFF"),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 16,
                ShadowDepth = 4,
                Opacity = 0.5,
            },
        };

        var stack = new StackPanel { Margin = new Thickness(12, 10, 12, 9) };

        // Header row: place + fix badge
        var hdr = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _placeText = new TextBlock
        {
            Text = "Locating…",
            FontFamily = uiFont,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 38,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        _fixText = new TextBlock
        {
            Text = "WIFI",
            FontFamily = uiFont,
            FontSize = 9.8,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushHex("#93C5FD"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(_fixText, 1);
        hdr.Children.Add(_placeText);
        hdr.Children.Add(_fixText);
        stack.Children.Add(hdr);

        // Primary weather summary line
        _tempConditionText = new TextBlock
        {
            Text = "—",
            FontFamily = uiFont,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushHex("#F1F5F9"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 0, 7),
        };
        stack.Children.Add(_tempConditionText);

        // Compact 2x2 metrics card
        var metricsCard = new Border
        {
            Background = BrushHex("#3D0F1D32"),
            BorderBrush = BrushHex("#24FFFFFF"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 6, 8, 6),
        };
        var metricsGrid = new Grid();
        metricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metricsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        metricsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        metricsGrid.Children.Add(MakeCell(0, 0, "WIND", out _windText, new Thickness(0, 0, 8, 5)));
        metricsGrid.Children.Add(MakeCell(1, 0, "HUMIDITY / DEW", out _humidityText, new Thickness(0, 0, 0, 5)));
        metricsGrid.Children.Add(MakeCell(0, 1, "PRESSURE", out _pressureText, new Thickness(0, 0, 8, 0)));
        metricsGrid.Children.Add(MakeCell(1, 1, "SUN / AIR", out _sunAirText, new Thickness(0)));
        metricsCard.Child = metricsGrid;
        stack.Children.Add(metricsCard);

        // Optional status strip (Alert / Freeze / Rain nowcast)
        _statusBorder = new Border
        {
            Visibility = Visibility.Collapsed,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 4.5, 8, 4.5),
            Margin = new Thickness(0, 6, 0, 0),
        };
        _statusText = new TextBlock
        {
            FontFamily = uiFont,
            FontSize = 10.5,
            FontWeight = FontWeights.Medium,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _statusBorder.Child = _statusText;
        stack.Children.Add(_statusBorder);

        // Subtle footer hint
        _footerText = new TextBlock
        {
            Text = "Scroll to cycle views · Click for full forecast",
            FontFamily = uiFont,
            FontSize = 9.6,
            Foreground = BrushHex("#7C93B0"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 6, 0, 0),
        };
        stack.Children.Add(_footerText);

        outerShell.Child = stack;
        _outerShell = outerShell;
        Content = outerShell;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        const int GWL_EXSTYLE = -20;
        const int WS_EX_TOPMOST = 0x00000008;
        const int WS_EX_TRANSPARENT = 0x00000020;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_NOACTIVATE = 0x08000000;
        var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_TOPMOST);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _outerShell.InvalidateMeasure();
        InvalidateMeasure();
    }

    public void UpdateSnapshot(WidgetSnapshot snapshot)
    {
        _snapshot = snapshot;
        var loc = snapshot.Location;
        var w = snapshot.Weather;
        var cur = w.Current;

        _placeText.Text = !string.IsNullOrWhiteSpace(loc.Place)
            ? loc.Place.Trim()
            : PlaceNameFormatter.FormatShortPlace(loc);
        _fixText.Text = loc.Source == "spectranode-lan"
            ? "STATION"
            : loc.Source == "ip"
                ? $"IP · ~{Math.Max(1, (int)Math.Round(loc.Accuracy / 1000.0))}km"
                : loc.Accuracy > 0
                    ? $"{loc.Source.ToUpperInvariant()} · ±{WeatherUnits.JsRound(loc.Accuracy)}m"
                    : loc.Source.ToUpperInvariant();

        var cond = string.IsNullOrWhiteSpace(cur.Condition) ? "Updating…" : cur.Condition.Trim();
        var temp = string.IsNullOrWhiteSpace(cur.Temp) || cur.Temp == "—" ? "—°" : cur.Temp;
        var feelsPart = !string.IsNullOrWhiteSpace(cur.Feels) && cur.Feels != "—" && cur.Feels != cur.Temp
            ? $" · Feels {cur.Feels}"
            : "";
        _tempConditionText.Text = $"{temp} · {cond}{feelsPart}";

        var wind = string.IsNullOrWhiteSpace(cur.Wind) || cur.Wind == "—" ? "Calm" : cur.Wind;
        if (!string.IsNullOrWhiteSpace(cur.Gusts))
        {
            var gShort = cur.Gusts.Replace(" mph", "").Replace(" km/h", "");
            _windText.Text = $"{wind} (G {gShort})";
        }
        else
        {
            _windText.Text = wind;
        }

        _humidityText.Text = !string.IsNullOrWhiteSpace(cur.DewPoint) && cur.DewPoint != "—"
            ? $"{cur.Humidity}% · Dew {cur.DewPoint}"
            : $"{cur.Humidity}% RH";

        var pressure = string.IsNullOrWhiteSpace(cur.Pressure) ? "—" : cur.Pressure;
        _pressureText.Text = !string.IsNullOrWhiteSpace(cur.PressureTrend)
            ? $"{pressure} · {cur.PressureTrend}"
            : pressure;

        var sunLen = !string.IsNullOrWhiteSpace(w.Sun.DayLength) ? $"Day {w.Sun.DayLength}" : $"{w.Sun.Rise}–{w.Sun.Set}";
        if (cur.Aqi is { } aqi)
            _sunAirText.Text = $"{sunLen} · AQI {WeatherUnits.JsRound(aqi)}";
        else if (cur.Uv is { } uv && w.IsDay)
            _sunAirText.Text = $"UV {WeatherUnits.JsRound(uv)} ({cur.UvLabel}) · {sunLen}";
        else
            _sunAirText.Text = sunLen;

        if (w.Alerts.Count > 0)
        {
            var alert = w.Alerts[0];
            var critical = WeatherUnits.SeverityRank(alert.Severity) >= 3;
            _statusBorder.Visibility = Visibility.Visible;
            _statusBorder.Background = BrushHex(critical ? "#3CF87171" : "#35F59E0B");
            _statusBorder.BorderBrush = BrushHex(critical ? "#88F87171" : "#88F59E0B");
            _statusText.Foreground = BrushHex(critical ? "#FEE2E2" : "#FEF3C7");
            _statusText.Text = alert.Headline.Length > 0 ? $"{alert.Event}: {alert.Headline}" : alert.Event;
        }
        else if (w.Frost.HasFreeze && w.Frost.FreezeSummary.Length > 0)
        {
            _statusBorder.Visibility = Visibility.Visible;
            _statusBorder.Background = BrushHex("#3238BDF8");
            _statusBorder.BorderBrush = BrushHex("#7738BDF8");
            _statusText.Foreground = BrushHex("#E0F2FE");
            _statusText.Text = w.Frost.FreezeSummary;
        }
        else if (w.Rain.Level is "now" or "soon" && w.Rain.Text.Length > 0)
        {
            _statusBorder.Visibility = Visibility.Visible;
            _statusBorder.Background = BrushHex("#320284C7");
            _statusBorder.BorderBrush = BrushHex("#7738BDF8");
            _statusText.Foreground = BrushHex("#E0F2FE");
            _statusText.Text = w.Rain.Text;
        }
        else
        {
            _statusBorder.Visibility = Visibility.Collapsed;
        }

        var updated = string.IsNullOrWhiteSpace(w.Updated) ? "just now" : w.Updated;
        _footerText.Text = $"Updated {updated} · Scroll to cycle · Click for forecast";
    }

    public void ShowAnchored(
        Rect pillDipRect,
        Rect workAreaDip,
        int pillPhysLeft,
        int pillPhysTop,
        int pillPhysRight,
        int pillPhysBottom,
        uint monitorDpi,
        int workPhysLeft,
        int workPhysTop,
        int workPhysRight,
        int workPhysBottom)
    {
        if (_snapshot is null) return;

        _outerShell.InvalidateMeasure();
        _outerShell.Measure(new Size(CardDipWidth - OuterMarginDip * 2, double.PositiveInfinity));
        var desiredH = Math.Max(110, _outerShell.DesiredSize.Height + OuterMarginDip * 2);

        double left;
        if (pillDipRect.Left < workAreaDip.Left + workAreaDip.Width * 0.35)
            left = pillDipRect.Left - 8;
        else
            left = pillDipRect.Left + (pillDipRect.Width - CardDipWidth) * 0.5;
        left = Math.Max(workAreaDip.Left - 4, Math.Min(left, workAreaDip.Right - CardDipWidth + 4));

        var isTopBar = pillDipRect.Top < workAreaDip.Top + 60;
        var top = isTopBar
            ? Math.Max(workAreaDip.Top - 2, pillDipRect.Bottom + 4)
            : Math.Max(workAreaDip.Top + 4, Math.Min(pillDipRect.Top - desiredH - 4, workAreaDip.Bottom - desiredH + 4));

        Width = CardDipWidth;
        MinWidth = CardDipWidth;
        MaxWidth = CardDipWidth;
        Left = left;
        Top = top;
        if (!IsVisible) Show();

        var hwnd = new WindowInteropHelper(this).Handle;
        const uint SWP_NOACTIVATE = 0x0010;
        const uint SWP_SHOWWINDOW = 0x0040;
        if (hwnd != IntPtr.Zero)
        {
            var winDpi = GetDpiForWindow(hwnd);
            var initScale = monitorDpi >= 72 ? monitorDpi / 96.0 : (winDpi >= 72 ? winDpi / 96.0 : 1.0);
            var initPhysL = ComputePhysLeft(initScale, pillPhysLeft, pillPhysRight, workPhysLeft, workPhysRight, left);
            var initPhysT = ComputePhysTop(initScale, desiredH, pillPhysTop, pillPhysBottom, workPhysTop, workPhysBottom, top);
            SetWindowPos(hwnd, new IntPtr(-1), initPhysL, initPhysT,
                (int)Math.Round(CardDipWidth * initScale), (int)Math.Round(desiredH * initScale),
                SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        InvalidateMeasure();
        UpdateLayout();

        var finalDipH = ActualHeight > 80 ? ActualHeight : desiredH;
        if (!isTopBar)
        {
            top = Math.Max(workAreaDip.Top + 4, Math.Min(pillDipRect.Top - finalDipH - 4, workAreaDip.Bottom - finalDipH + 4));
            Top = top;
        }
        Left = left;

        if (hwnd != IntPtr.Zero)
        {
            var dpi = monitorDpi >= 72 ? monitorDpi : GetDpiForWindow(hwnd);
            var scale = dpi >= 72 ? dpi / 96.0 : 1.0;
            var physLeft = ComputePhysLeft(scale, pillPhysLeft, pillPhysRight, workPhysLeft, workPhysRight, left);
            var physTop = ComputePhysTop(scale, finalDipH, pillPhysTop, pillPhysBottom, workPhysTop, workPhysBottom, top);
            var physW = (int)Math.Round(CardDipWidth * scale);
            var physH = (int)Math.Round(finalDipH * scale);
            SetWindowPos(hwnd, new IntPtr(-1), physLeft, physTop, physW, physH, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
    }

    public void Dismiss()
    {
        if (IsVisible) Hide();
    }

    private static int ComputePhysLeft(double scale, int pillL, int pillR, int workL, int workR, double fallbackDipLeft)
    {
        if (workR <= workL || pillR <= pillL)
            return (int)Math.Round(fallbackDipLeft * scale);

        var workW = workR - workL;
        var desiredPhysW = (int)Math.Round(CardDipWidth * scale);
        var physLeft = pillL < workL + workW * 0.35
            ? pillL - (int)Math.Round(8 * scale)
            : pillL + ((pillR - pillL) - desiredPhysW) / 2;

        var margin = (int)Math.Round(4 * scale);
        return Math.Max(workL - margin, Math.Min(physLeft, workR - desiredPhysW + margin));
    }

    private static int ComputePhysTop(double scale, double dipH, int pillT, int pillB, int workT, int workB, double fallbackDipTop)
    {
        if (workB <= workT || pillB <= pillT)
            return (int)Math.Round(fallbackDipTop * scale);

        var desiredPhysH = (int)Math.Round(dipH * scale);
        var gap = (int)Math.Round(4 * scale);
        if (pillT < workT + (int)Math.Round(60 * scale))
            return Math.Max(workT - (int)Math.Round(2 * scale), pillB + gap);

        var physTop = pillT - desiredPhysH - gap;
        return Math.Max(workT + gap, Math.Min(physTop, workB - desiredPhysH + gap));
    }

    private static StackPanel MakeCell(int col, int row, string label, out TextBlock valueBlock, Thickness margin)
    {
        var sp = new StackPanel { Margin = margin };
        sp.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 8.8,
            FontWeight = FontWeights.Bold,
            Foreground = BrushHex("#8EA4C0"),
        });
        valueBlock = new TextBlock
        {
            Text = "—",
            FontSize = 10.8,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushHex("#F1F5F9"),
            Margin = new Thickness(0, 1, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        sp.Children.Add(valueBlock);
        Grid.SetColumn(sp, col);
        Grid.SetRow(sp, row);
        return sp;
    }

    private static SolidColorBrush BrushHex(string hex)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
}
