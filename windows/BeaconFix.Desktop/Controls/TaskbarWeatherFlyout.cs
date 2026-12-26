using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using BeaconFix.Core;

namespace BeaconFix.Desktop.Controls;

/// <summary>
/// Rich native Windows 11 taskbar weather flyout anchored above the taskbar weather pill.
/// Dismisses cleanly on click-outside (Deactivated or outside mouse press), Escape, or clicking the taskbar pill again.
/// </summary>
public sealed class TaskbarWeatherFlyout : Window
{
    private const double FlyoutDipWidth = 556;
    private const double OuterMarginDip = 12;

    private readonly Action<int> _openMainTab;
    private readonly Func<Task> _refreshAsync;
    private readonly Action _openSettings;
    private readonly DispatcherTimer _outsideClickTimer = new() { Interval = TimeSpan.FromMilliseconds(75) };

    private readonly Border _outerShell;
    private readonly WeatherBackdrop _backdrop = new();
    private readonly WeatherIconControl _heroIcon = new(62);
    private readonly TextBlock _placeText;
    private readonly TextBlock _fixBadgeText;
    private readonly TextBlock _providerText;
    private readonly Border _alertBanner;
    private readonly TextBlock _alertTitleText;
    private readonly TextBlock _alertBodyText;
    private readonly TextBlock _tempText;
    private readonly TextBlock _conditionText;
    private readonly TextBlock _feelsHiLoText;
    private readonly Border _nowcastCard;
    private readonly Border _nowcastDot;
    private readonly TextBlock _nowcastTitleText;
    private readonly TextBlock _nowcastDetailText;
    private readonly Grid _hourlyGrid;
    private readonly Grid _dailyGrid;
    private readonly TextBlock _windValue;
    private readonly TextBlock _humidityValue;
    private readonly TextBlock _pressureValue;
    private readonly TextBlock _uvValue;
    private readonly Border _freezeTile;
    private readonly TextBlock _freezeHeader;
    private readonly TextBlock _aqiValue;
    private readonly TextBlock _sunValue;
    private readonly Border _radioBar;
    private readonly TextBlock _radioText;
    private readonly Button _syncWinBtn;
    private readonly Button _refreshButton;

    private WidgetSnapshot? _snapshot;
    private RECT _pillPhysRect;
    private bool _mouseWasDownOnOpen;
    private long _openedTick;

    public long LastClosedTick { get; private set; }

    public TaskbarWeatherFlyout(Action<int> openMainTab, Func<Task> refreshAsync, Action openSettings)
    {
        _openMainTab = openMainTab;
        _refreshAsync = refreshAsync;
        _openSettings = openSettings;

        Title = "BeaconFix Weather";
        Width = FlyoutDipWidth;
        MinWidth = FlyoutDipWidth;
        MaxWidth = FlyoutDipWidth;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        _backdrop.Pause();

        var outerShell = new Border
        {
            Width = FlyoutDipWidth - OuterMarginDip * 2,
            Margin = new Thickness(OuterMarginDip),
            CornerRadius = new CornerRadius(14),
            BorderBrush = BrushHex("#38FFFFFF"),
            BorderThickness = new Thickness(1),
            Background = BrushHex("#F20B1322"),
            ClipToBounds = true,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 22,
                ShadowDepth = 6,
                Opacity = 0.55,
            },
        };

        var rootOverlay = new Grid();
        rootOverlay.Children.Add(_backdrop);
        rootOverlay.Children.Add(new Border
        {
            IsHitTestVisible = false,
            Background = new LinearGradientBrush(
                Color.FromArgb(172, 8, 15, 28),
                Color.FromArgb(232, 10, 18, 32),
                new Point(0.5, 0), new Point(0.5, 1)),
        });

        var stack = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };

        // ── Header ──
        var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var locStack = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        _placeText = new TextBlock
        {
            Text = "Locating…",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 3),
        };
        var metaRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var fixPill = new Border
        {
            Background = BrushHex("#331E3A5F"),
            BorderBrush = BrushHex("#4458A6FF"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(7, 1.5, 7, 1.5),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
            Cursor = Cursors.Hand,
            ToolTip = "Click to view or pin exact location on map",
        };
        fixPill.MouseLeftButtonUp += (_, e) => { e.Handled = true; Dismiss(); _openMainTab(0); };
        _fixBadgeText = new TextBlock
        {
            Text = "WIFI",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushHex("#93C5FD"),
        };
        fixPill.Child = _fixBadgeText;

        _providerText = new TextBlock
        {
            Text = "Updating forecast…",
            FontSize = 11.5,
            Foreground = BrushHex("#A5B8D0"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        metaRow.Children.Add(fixPill);
        metaRow.Children.Add(_providerText);
        locStack.Children.Add(_placeText);
        locStack.Children.Add(metaRow);
        headerGrid.Children.Add(locStack);

        var headerActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        _refreshButton = MakeIconButton("⟳", "Refresh weather & radar");
        _refreshButton.Click += async (_, _) =>
        {
            _refreshButton.IsEnabled = false;
            _providerText.Text = "Refreshing live weather & radar…";
            try { await _refreshAsync(); }
            finally { _refreshButton.IsEnabled = true; }
        };
        var settingsBtn = MakeIconButton("⚙", "BeaconFix settings");
        settingsBtn.Margin = new Thickness(6, 0, 0, 0);
        settingsBtn.Click += (_, _) => { Dismiss(); _openSettings(); };
        var closeBtn = MakeIconButton("✕", "Close flyout (Esc)");
        closeBtn.Margin = new Thickness(6, 0, 0, 0);
        closeBtn.Click += (_, _) => Dismiss();
        headerActions.Children.Add(_refreshButton);
        headerActions.Children.Add(settingsBtn);
        headerActions.Children.Add(closeBtn);
        Grid.SetColumn(headerActions, 1);
        headerGrid.Children.Add(headerActions);
        stack.Children.Add(headerGrid);

        // ── Alert Banner ──
        _alertBanner = new Border
        {
            Visibility = Visibility.Collapsed,
            Background = BrushHex("#3DF59E0B"),
            BorderBrush = BrushHex("#99F59E0B"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 10),
            Cursor = Cursors.Hand,
        };
        _alertBanner.MouseLeftButtonUp += (_, _) => { Dismiss(); _openMainTab(3); };
        var alertStack = new StackPanel();
        _alertTitleText = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeights.Bold,
            Foreground = BrushHex("#FEF08A"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _alertBodyText = new TextBlock
        {
            FontSize = 11,
            Foreground = BrushHex("#FDE68A"),
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 34,
            Margin = new Thickness(0, 1, 0, 0),
        };
        alertStack.Children.Add(_alertTitleText);
        alertStack.Children.Add(_alertBodyText);
        _alertBanner.Child = alertStack;
        stack.Children.Add(_alertBanner);

        // ── Hero Row: Current Weather + Clickable Radar/Nowcast Card ──
        var heroGrid = new Grid { Margin = new Thickness(0, 0, 0, 11) };
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.18, GridUnitType.Star) });
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

        var currentRow = new Grid { VerticalAlignment = VerticalAlignment.Center };
        currentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        currentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _heroIcon.Margin = new Thickness(0, 2, 12, 0);
        _heroIcon.VerticalAlignment = VerticalAlignment.Center;
        currentRow.Children.Add(_heroIcon);

        var tempStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _tempText = new TextBlock
        {
            Text = "—°",
            FontSize = 40,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            Margin = new Thickness(0, -4, 0, -2),
        };
        _conditionText = new TextBlock
        {
            Text = "Loading weather…",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushHex("#F1F5F9"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _feelsHiLoText = new TextBlock
        {
            Text = "",
            FontSize = 11.5,
            Foreground = BrushHex("#B6C6DC"),
            Margin = new Thickness(0, 1, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        tempStack.Children.Add(_tempText);
        tempStack.Children.Add(_conditionText);
        tempStack.Children.Add(_feelsHiLoText);
        Grid.SetColumn(tempStack, 1);
        currentRow.Children.Add(tempStack);
        heroGrid.Children.Add(currentRow);

        _nowcastCard = MakeGlassCard(new Thickness(11, 9, 11, 9));
        _nowcastCard.Margin = new Thickness(10, 0, 0, 0);
        _nowcastCard.Cursor = Cursors.Hand;
        _nowcastCard.ToolTip = "Click to open live RainViewer radar & motion vectors";
        _nowcastCard.MouseEnter += (_, _) => _nowcastCard.BorderBrush = BrushHex("#8838BDF8");
        _nowcastCard.MouseLeave += (_, _) => _nowcastCard.BorderBrush = BrushHex("#28FFFFFF");
        _nowcastCard.MouseLeftButtonUp += (_, _) => { Dismiss(); _openMainTab(1); };

        var ncStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var ncTop = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        _nowcastDot = new Border
        {
            Width = 8,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            Background = BrushHex("#38BDF8"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
        };
        ncTop.Children.Add(_nowcastDot);
        ncTop.Children.Add(new TextBlock
        {
            Text = "PRECIP RADAR",
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = BrushHex("#93C5FD"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        _nowcastTitleText = new TextBlock
        {
            Text = "Checking RainViewer radar…",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 36,
        };
        _nowcastDetailText = new TextBlock
        {
            Text = "Click for live radar",
            FontSize = 10.5,
            Foreground = BrushHex("#9DB2CC"),
            Margin = new Thickness(0, 3, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ncStack.Children.Add(ncTop);
        ncStack.Children.Add(_nowcastTitleText);
        ncStack.Children.Add(_nowcastDetailText);
        _nowcastCard.Child = ncStack;
        Grid.SetColumn(_nowcastCard, 1);
        heroGrid.Children.Add(_nowcastCard);
        stack.Children.Add(heroGrid);

        // ── 8-Hour Forecast Strip ──
        var hourlyCard = MakeGlassCard(new Thickness(8, 8, 8, 8));
        hourlyCard.Margin = new Thickness(0, 0, 0, 9);
        _hourlyGrid = new Grid();
        for (var i = 0; i < 8; i++)
            _hourlyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hourlyCard.Child = _hourlyGrid;
        stack.Children.Add(hourlyCard);

        // ── 5-Day Forecast Strip ──
        var dailyCard = MakeGlassCard(new Thickness(8, 8, 8, 8));
        dailyCard.Margin = new Thickness(0, 0, 0, 9);
        _dailyGrid = new Grid();
        for (var i = 0; i < 5; i++)
            _dailyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        dailyCard.Child = _dailyGrid;
        stack.Children.Add(dailyCard);

        // ── 6-Cell Detail Grid (3 x 2) ──
        var detailsGrid = new Grid { Margin = new Thickness(0, 0, 0, 9) };
        for (var c = 0; c < 3; c++)
            detailsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        detailsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        detailsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        detailsGrid.Children.Add(MakeDetailTile(0, 0, "WIND", out _windValue, new Thickness(0, 0, 6, 6)));
        detailsGrid.Children.Add(MakeDetailTile(1, 0, "HUMIDITY & DEW", out _humidityValue, new Thickness(0, 0, 6, 6)));
        detailsGrid.Children.Add(MakeDetailTile(2, 0, "PRESSURE", out _pressureValue, new Thickness(0, 0, 0, 6)));
        detailsGrid.Children.Add(MakeDetailTile(0, 1, "UV & CLOUDS", out _uvValue, new Thickness(0, 0, 6, 0)));
        _freezeTile = MakeDetailTileWithHeader(1, 1, "FREEZE & AIR", out _freezeHeader, out _aqiValue, new Thickness(0, 0, 6, 0));
        detailsGrid.Children.Add(_freezeTile);
        detailsGrid.Children.Add(MakeDetailTile(2, 1, "SUN & MOON", out _sunValue, new Thickness(0, 0, 0, 0)));
        stack.Children.Add(detailsGrid);

        // ── Optional NOAA Weather Radio Bar ──
        _radioBar = new Border
        {
            Visibility = Visibility.Collapsed,
            Background = BrushHex("#2E14324A"),
            BorderBrush = BrushHex("#3858A6FF"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 0, 9),
        };
        _radioText = new TextBlock
        {
            FontSize = 11,
            Foreground = BrushHex("#BFDBFE"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _radioBar.Child = _radioText;
        stack.Children.Add(_radioBar);

        // ── Footer Action Buttons ──
        var footerGrid = new Grid();
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var openForecastBtn = MakeActionButton("Open BeaconFix", true);
        openForecastBtn.Click += (_, _) => { Dismiss(); _openMainTab(3); };
        footerGrid.Children.Add(openForecastBtn);

        var openRadarBtn = MakeActionButton("Live Radar", false);
        openRadarBtn.Margin = new Thickness(6, 0, 0, 0);
        openRadarBtn.Click += (_, _) => { Dismiss(); _openMainTab(1); };
        Grid.SetColumn(openRadarBtn, 1);
        footerGrid.Children.Add(openRadarBtn);

        var openMapBtn = MakeActionButton("Map", false);
        openMapBtn.Margin = new Thickness(6, 0, 0, 0);
        openMapBtn.Click += (_, _) => { Dismiss(); _openMainTab(0); };
        Grid.SetColumn(openMapBtn, 2);
        footerGrid.Children.Add(openMapBtn);

        _syncWinBtn = MakeActionButton("Sync to Win", false);
        _syncWinBtn.Margin = new Thickness(6, 0, 0, 0);
        _syncWinBtn.ToolTip = "Authorize Windows Location Service (one-time UAC) so Windows apps use BeaconFix's position";
        _syncWinBtn.Visibility = Visibility.Collapsed;
        _syncWinBtn.Click += (_, _) =>
        {
            Dismiss();
            WindowsOsLocationSync.AuthorizeAndSyncInteractive(BeaconState.ReadBest(out _));
        };
        Grid.SetColumn(_syncWinBtn, 3);
        footerGrid.Children.Add(_syncWinBtn);

        var rvBtn = MakeActionButton("RainViewer ↗", false);
        rvBtn.Click += (_, _) =>
        {
            var url = !string.IsNullOrWhiteSpace(_snapshot?.Links.RainViewer) ? _snapshot!.Links.RainViewer : "https://www.rainviewer.com/";
            Dismiss();
            OpenUrl(url);
        };
        Grid.SetColumn(rvBtn, 5);
        footerGrid.Children.Add(rvBtn);

        var windyBtn = MakeActionButton("Windy ↗", false);
        windyBtn.Margin = new Thickness(6, 0, 0, 0);
        windyBtn.Click += (_, _) =>
        {
            var url = !string.IsNullOrWhiteSpace(_snapshot?.Links.Windy) ? _snapshot!.Links.Windy : "https://www.windy.com/";
            Dismiss();
            OpenUrl(url);
        };
        Grid.SetColumn(windyBtn, 6);
        footerGrid.Children.Add(windyBtn);

        stack.Children.Add(footerGrid);

        rootOverlay.Children.Add(stack);
        outerShell.Child = rootOverlay;
        _outerShell = outerShell;
        Content = outerShell;

        Deactivated += (_, _) =>
        {
            // Guard against spurious WM_ACTIVATE(WA_INACTIVE) bounce during initial Show()/SetForegroundWindow();
            // _outsideClickTimer still catches all real clicks outside the flyout at 75ms resolution.
            if (Environment.TickCount64 - _openedTick < 400) return;
            Dismiss();
        };
        Closed += (_, _) =>
        {
            _outsideClickTimer.Stop();
            _backdrop.Pause();
        };
        _outsideClickTimer.Tick += (_, _) => CheckOutsideClick();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Dismiss();
            }
        };
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _outerShell.InvalidateMeasure();
        InvalidateMeasure();
    }

    public void Dismiss()
    {
        _outsideClickTimer.Stop();
        _backdrop.Pause();
        if (!IsVisible) return;
        LastClosedTick = Environment.TickCount64;
        Hide();
    }

    public void ShowAnchored(
        Rect pillDipRect,
        Rect workAreaDip,
        int pillPhysLeft = 0,
        int pillPhysTop = 0,
        int pillPhysRight = 0,
        int pillPhysBottom = 0,
        uint monitorDpi = 0,
        int workPhysLeft = 0,
        int workPhysTop = 0,
        int workPhysRight = 0,
        int workPhysBottom = 0)
    {
        if (_snapshot is not null)
        {
            _syncWinBtn.Visibility = WindowsOsLocationSync.IsSyncedWithCurrentFix(_snapshot.Location.Lat, _snapshot.Location.Lon)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
        _pillPhysRect = new RECT { Left = pillPhysLeft, Top = pillPhysTop, Right = pillPhysRight, Bottom = pillPhysBottom };

        var targetScale = monitorDpi >= 72 ? monitorDpi / 96.0 : 0.0;

        // Measure the child Border (NEVER this Window before Show(), which triggers WPF's PerMonitorV2
        // AllowsTransparency + SizeToContent 1px width collapse).
        _outerShell.InvalidateMeasure();
        _outerShell.Measure(new Size(FlyoutDipWidth - OuterMarginDip * 2, double.PositiveInfinity));
        var desiredH = Math.Max(420, _outerShell.DesiredSize.Height + OuterMarginDip * 2);
        var desiredW = FlyoutDipWidth;

        double left;
        if (pillDipRect.Left < workAreaDip.Left + workAreaDip.Width * 0.35)
        {
            // Left-aligned taskbar weather slot: align card's visual left edge (12 DIP shadow margin) with pill.
            left = pillDipRect.Left - 10;
        }
        else
        {
            left = pillDipRect.Left + (pillDipRect.Width - desiredW) * 0.5;
        }
        left = Math.Max(workAreaDip.Left - 4, Math.Min(left, workAreaDip.Right - desiredW + 4));

        double top;
        if (pillDipRect.Top < workAreaDip.Top + 60)
        {
            top = Math.Max(workAreaDip.Top - 4, pillDipRect.Bottom - 4);
        }
        else
        {
            top = pillDipRect.Top - desiredH + 6;
            top = Math.Max(workAreaDip.Top + 4, Math.Min(top, workAreaDip.Bottom - desiredH + 8));
        }

        Width = FlyoutDipWidth;
        MinWidth = FlyoutDipWidth;
        MaxWidth = FlyoutDipWidth;
        Left = left;
        Top = top;
        _openedTick = Environment.TickCount64;
        _mouseWasDownOnOpen = IsAnyMouseDown();
        _backdrop.Resume();
        Show();

        var hwnd = new WindowInteropHelper(this).Handle;
        var fgOk = false;
        RECT winRect = default;
        if (hwnd != IntPtr.Zero)
        {
            var winDpi = GetDpiForWindow(hwnd);
            var scale = targetScale > 0 ? targetScale : (winDpi >= 72 ? winDpi / 96.0 : 1.0);
            const uint SWP_SHOWWINDOW = 0x0040;
            const uint SWP_NOACTIVATE = 0x0010;

            // Move onto target monitor first so PerMonitorV2 updates HWND DPI before final height measurement.
            var initPhysLeft = ComputePhysLeft(scale, pillPhysLeft, pillPhysRight, workPhysLeft, workPhysRight, left);
            var initPhysTop = ComputePhysTop(scale, desiredH, pillPhysTop, pillPhysBottom, workPhysTop, workPhysBottom, top);
            SetWindowPos(hwnd, new IntPtr(-1), initPhysLeft, initPhysTop,
                (int)Math.Round(FlyoutDipWidth * scale), (int)Math.Round(desiredH * scale),
                SWP_SHOWWINDOW | SWP_NOACTIVATE);

            winDpi = GetDpiForWindow(hwnd);
            if (winDpi >= 72)
                scale = winDpi / 96.0;
        }

        InvalidateMeasure();
        UpdateLayout();

        var finalDipH = ActualHeight > 200 ? ActualHeight : desiredH;
        if (pillDipRect.Top >= workAreaDip.Top + 60)
        {
            top = Math.Max(workAreaDip.Top + 4, Math.Min(pillDipRect.Top - finalDipH + 6, workAreaDip.Bottom - finalDipH + 8));
            Top = top;
        }
        Left = left;

        if (hwnd != IntPtr.Zero)
        {
            var dpi = monitorDpi >= 72 ? monitorDpi : GetDpiForWindow(hwnd);
            var scale = dpi >= 72 ? dpi / 96.0 : 1.0;
            var physLeft = ComputePhysLeft(scale, pillPhysLeft, pillPhysRight, workPhysLeft, workPhysRight, left);
            var physTop = ComputePhysTop(scale, finalDipH, pillPhysTop, pillPhysBottom, workPhysTop, workPhysBottom, top);
            var physW = (int)Math.Round(FlyoutDipWidth * scale);
            var physH = (int)Math.Round(finalDipH * scale);
            const uint SWP_SHOWWINDOW = 0x0040;
            SetWindowPos(hwnd, new IntPtr(-1), physLeft, physTop, physW, physH, SWP_SHOWWINDOW);
            fgOk = SetForegroundWindow(hwnd);
            GetWindowRect(hwnd, out winRect);
        }
        Activate();
        Focus();

        _openedTick = Environment.TickCount64;
        _outsideClickTimer.Start();
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"),
                $"{DateTimeOffset.Now:O} TaskbarWeatherFlyout opened: dip=({Left:0},{Top:0},{ActualWidth:0}x{ActualHeight:0}) phys=({winRect.Left},{winRect.Top},{winRect.Right - winRect.Left}x{winRect.Bottom - winRect.Top}) fg={fgOk} vis={IsVisible}{Environment.NewLine}");
        }
        catch { /* diagnostics */ }
    }

    private static int ComputePhysLeft(double scale, int pillL, int pillR, int workL, int workR, double fallbackDipLeft)
    {
        if (workR <= workL || pillR <= pillL)
            return (int)Math.Round(fallbackDipLeft * scale);

        var workW = workR - workL;
        var desiredPhysW = (int)Math.Round(FlyoutDipWidth * scale);
        int physLeft;
        if (pillL < workL + workW * 0.35)
            physLeft = pillL - (int)Math.Round(10 * scale);
        else
            physLeft = pillL + ((pillR - pillL) - desiredPhysW) / 2;

        var margin = (int)Math.Round(4 * scale);
        return Math.Max(workL - margin, Math.Min(physLeft, workR - desiredPhysW + margin));
    }

    private static int ComputePhysTop(double scale, double dipH, int pillT, int pillB, int workT, int workB, double fallbackDipTop)
    {
        if (workB <= workT || pillB <= pillT)
            return (int)Math.Round(fallbackDipTop * scale);

        var desiredPhysH = (int)Math.Round(dipH * scale);
        if (pillT < workT + (int)Math.Round(60 * scale))
            return Math.Max(workT - (int)Math.Round(4 * scale), pillB - (int)Math.Round(4 * scale));

        var physTop = pillT - desiredPhysH + (int)Math.Round(6 * scale);
        return Math.Max(workT + (int)Math.Round(4 * scale),
            Math.Min(physTop, workB - desiredPhysH + (int)Math.Round(8 * scale)));
    }

    private void CheckOutsideClick()
    {
        if (!IsVisible)
        {
            _outsideClickTimer.Stop();
            return;
        }
        if (Environment.TickCount64 - _openedTick < 160)
            return;

        var down = IsAnyMouseDown();
        if (!down)
        {
            _mouseWasDownOnOpen = false;
            return;
        }
        if (_mouseWasDownOnOpen)
            return;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetCursorPos(out var pt) || !GetWindowRect(hwnd, out var flyRect))
            return;

        var insideFlyout = pt.X >= flyRect.Left && pt.X <= flyRect.Right && pt.Y >= flyRect.Top && pt.Y <= flyRect.Bottom;
        if (!insideFlyout)
        {
            // If the user clicked the taskbar pill itself while the flyout was open, Dismiss() sets LastClosedTick
            // so the pill's MouseLeftButtonUp sees LastClosedTick within 260ms and keeps it closed cleanly.
            Dismiss();
        }
    }

    private static bool IsAnyMouseDown() =>
        (GetAsyncKeyState(0x01) & 0x8000) != 0 ||
        (GetAsyncKeyState(0x02) & 0x8000) != 0 ||
        (GetAsyncKeyState(0x04) & 0x8000) != 0;

    public void UpdateSnapshot(WidgetSnapshot snapshot)
    {
        _snapshot = snapshot;
        var loc = snapshot.Location;
        var w = snapshot.Weather;
        var cur = w.Current;

        var theme = WeatherThemes.For(snapshot);
        _backdrop.Update(theme, cur.Condition, w.IsDay, cur.TempValue ?? 70, w.Rain.Level, w.Alerts.Count > 0);
        _heroIcon.Update(cur.Icon, cur.Condition, w.IsDay);

        var placeText = string.IsNullOrWhiteSpace(loc.Place) ? "Unknown Fix" : loc.Place.Trim();
        _placeText.Text = placeText;
        _placeText.FontSize = placeText.Length > 28 ? 14 : 16;
        _fixBadgeText.Text = loc.Source == "spectranode-lan"
            ? "STATION ANCHOR"
            : loc.Source == "ip"
                ? $"IP FIX · ~{Math.Max(1, (int)Math.Round(loc.Accuracy / 1000.0))}km"
                : loc.Accuracy > 0
                    ? $"±{WeatherUnits.JsRound(loc.Accuracy)}m · {loc.Source.ToUpperInvariant()}"
                    : loc.Source.ToUpperInvariant();
        _syncWinBtn.Visibility = WindowsOsLocationSync.IsSyncedWithCurrentFix(loc.Lat, loc.Lon)
            ? Visibility.Collapsed
            : Visibility.Visible;

        var prov = string.IsNullOrWhiteSpace(w.Provider) ? "Waiting for weather feed" : w.Provider;
        _providerText.Text = w.Fetched > 0
            ? $"{prov} · updated {w.Updated}" + (w.Stale ? " · stale" : "")
            : prov;

        if (w.Alerts.Count > 0)
        {
            var topAlert = w.Alerts[0];
            _alertBanner.Visibility = Visibility.Visible;
            _alertTitleText.Text = $"⚠ {topAlert.Event}" + (w.Alerts.Count > 1 ? $" (+{w.Alerts.Count - 1} more)" : "") +
                                   (topAlert.Ends.Length > 0 ? $" · until {topAlert.Ends}" : "");
            _alertBodyText.Text = topAlert.Headline;
        }
        else
        {
            _alertBanner.Visibility = Visibility.Collapsed;
        }

        _tempText.Text = string.IsNullOrWhiteSpace(cur.Temp) ? "—" : cur.Temp;
        _conditionText.Text = string.IsNullOrWhiteSpace(cur.Condition) ? "Updating…" : cur.Condition;
        var hiLo = w.Daily.Count > 0 ? $"  ·  H {FormatDeg(w.Daily[0].Hi)}  L {FormatDeg(w.Daily[0].Lo)}" : "";
        _feelsHiLoText.Text = $"Feels like {cur.Feels}{hiLo}";

        _nowcastDot.Background = BrushHex(string.IsNullOrWhiteSpace(w.Rain.Color) ? "#38BDF8" : w.Rain.Color);
        _nowcastTitleText.Text = string.IsNullOrWhiteSpace(w.Rain.Text)
            ? "No precipitation expected soon"
            : w.Rain.Text;
        _nowcastDetailText.Text = !string.IsNullOrWhiteSpace(w.Rain.Detail)
            ? w.Rain.Detail
            : cur.Precip24 is not ("" or "—") ? $"24h total: {cur.Precip24} · click for radar" : "Click for live RainViewer radar";

        PopulateHourly(w);
        PopulateDaily(w);

        _windValue.Text = cur.Wind + (cur.Gusts.Length > 0 ? $" (gusts {cur.Gusts})" : "");
        _humidityValue.Text = $"{cur.Humidity}% · Dew {cur.DewPoint}";
        _pressureValue.Text = cur.Pressure;
        var uvPart = cur.Uv is { } uv ? $"UV {WeatherUnits.JsRound(uv)} ({cur.UvLabel})" : "UV —";
        _uvValue.Text = cur.Cloud > 0 ? $"{uvPart} · {cur.Cloud}% cloud" : uvPart;
        if (w.Frost.HasFreeze && w.Frost.FreezeSummary.Length > 0)
        {
            _freezeHeader.Text = w.Frost.HardFreeze ? "HARD FREEZE WINDOW" : "FREEZE WINDOW";
            _freezeHeader.Foreground = BrushHex(w.Frost.HardFreeze ? "#A5B4FC" : "#7DD3FC");
            _freezeTile.BorderBrush = BrushHex(w.Frost.HardFreeze ? "#66818CF8" : "#5538BDF8");
            _aqiValue.Foreground = BrushHex("#E0F2FE");
            _aqiValue.Text = $"❄ {w.Frost.FreezeSummary}";
        }
        else if (w.Frost.Text.Length > 0)
        {
            _freezeHeader.Text = "FROST & FREEZE";
            _freezeHeader.Foreground = BrushHex("#8EA4C0");
            _freezeTile.BorderBrush = BrushHex("#28FFFFFF");
            _aqiValue.Foreground = BrushHex("#F1F5F9");
            var thresh = w.Units == WeatherUnits.Imperial ? "32°F" : "0°C";
            _aqiValue.Text = $"Above {thresh} · {w.Frost.Text} ({w.Frost.Low})";
        }
        else if (cur.Aqi is { } aqi)
        {
            _freezeHeader.Text = "AIR & FREEZE (36H)";
            _freezeHeader.Foreground = BrushHex("#8EA4C0");
            _freezeTile.BorderBrush = BrushHex("#28FFFFFF");
            _aqiValue.Foreground = BrushHex("#F1F5F9");
            var thresh = w.Units == WeatherUnits.Imperial ? "32°F" : "0°C";
            _aqiValue.Text = $"Above {thresh} · AQI {WeatherUnits.JsRound(aqi)} ({cur.AqiLabel})";
        }
        else
        {
            _freezeHeader.Text = "AIR & FREEZE (36H)";
            _freezeHeader.Foreground = BrushHex("#8EA4C0");
            _freezeTile.BorderBrush = BrushHex("#28FFFFFF");
            _aqiValue.Foreground = BrushHex("#F1F5F9");
            var thresh = w.Units == WeatherUnits.Imperial ? "32°F" : "0°C";
            _aqiValue.Text = cur.Pollen.Length > 0 ? $"Above {thresh} · {cur.Pollen}" : $"Above {thresh} · no freeze in 36h";
        }
        _sunValue.Text = $"☀ {w.Sun.Rise}–{w.Sun.Set} · {w.Sun.MoonGlyph} {w.Sun.MoonIllumination}%";

        if (w.Radio is { } radio && (radio.Station.Length > 0 || radio.Current.Length > 0))
        {
            _radioBar.Visibility = Visibility.Visible;
            var body = radio.Current.Length > 0 ? radio.Current : radio.Synopsis;
            _radioText.Text = $"📻 {radio.Station} {radio.Frequency}" +
                              (radio.Heard.Length > 0 ? $" ({radio.Heard})" : "") +
                              (body.Length > 0 ? $" — {body}" : "");
        }
        else
        {
            _radioBar.Visibility = Visibility.Collapsed;
        }
    }

    private void PopulateHourly(WeatherSnapshot w)
    {
        _hourlyGrid.Children.Clear();
        var count = Math.Min(8, w.Hourly.Count);
        if (count == 0)
        {
            var empty = new TextBlock
            {
                Text = "Hourly forecast loading…",
                FontSize = 11.5,
                Foreground = BrushHex("#94A3B8"),
                Margin = new Thickness(4, 4, 4, 4),
            };
            Grid.SetColumnSpan(empty, 8);
            _hourlyGrid.Children.Add(empty);
            return;
        }

        for (var i = 0; i < count; i++)
        {
            var h = w.Hourly[i];
            var cell = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(2, 1, 2, 1),
            };
            cell.Children.Add(new TextBlock
            {
                Text = h.IsNow ? "Now" : h.Time,
                FontSize = 10.5,
                FontWeight = h.IsNow ? FontWeights.Bold : FontWeights.Normal,
                Foreground = h.IsNow ? BrushHex("#38BDF8") : BrushHex("#AFC2DA"),
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            var icon = new WeatherIconControl(24) { Margin = new Thickness(0, 4, 0, 4), HorizontalAlignment = HorizontalAlignment.Center };
            icon.Update(h.Icon, "", h.IsDay);
            cell.Children.Add(icon);
            cell.Children.Add(new TextBlock
            {
                Text = h.Temp.EndsWith('°') ? h.Temp : h.Temp + "°",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            var popVal = h.Pop is { } p ? (int)WeatherUnits.JsRound(p) : 0;
            cell.Children.Add(new TextBlock
            {
                Text = popVal >= 10 ? $"{popVal}%" : " ",
                FontSize = 10,
                Foreground = BrushHex("#38BDF8"),
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            Grid.SetColumn(cell, i);
            _hourlyGrid.Children.Add(cell);
        }
    }

    private void PopulateDaily(WeatherSnapshot w)
    {
        _dailyGrid.Children.Clear();
        var count = Math.Min(5, w.Daily.Count);
        if (count == 0)
        {
            var empty = new TextBlock
            {
                Text = "5-day outlook loading…",
                FontSize = 11.5,
                Foreground = BrushHex("#94A3B8"),
                Margin = new Thickness(4, 4, 4, 4),
            };
            Grid.SetColumnSpan(empty, 5);
            _dailyGrid.Children.Add(empty);
            return;
        }

        for (var i = 0; i < count; i++)
        {
            var d = w.Daily[i];
            var cell = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(3, 1, 3, 1),
                ToolTip = $"{d.Day}: {d.Text} · High {d.Hi}°, Low {d.Lo}°",
            };
            cell.Children.Add(new TextBlock
            {
                Text = d.Day,
                FontSize = 11,
                FontWeight = i == 0 ? FontWeights.Bold : FontWeights.SemiBold,
                Foreground = i == 0 ? Brushes.White : BrushHex("#CBD5E1"),
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            var icon = new WeatherIconControl(25) { Margin = new Thickness(0, 4, 0, 4), HorizontalAlignment = HorizontalAlignment.Center };
            icon.Update(d.Icon, d.Text, true);
            cell.Children.Add(icon);

            var hiLoRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            hiLoRow.Children.Add(new TextBlock
            {
                Text = FormatDeg(d.Hi),
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
            });
            hiLoRow.Children.Add(new TextBlock
            {
                Text = $" / {FormatDeg(d.Lo)}",
                FontSize = 11.5,
                Foreground = BrushHex("#94A3B8"),
            });
            cell.Children.Add(hiLoRow);

            var sub = d.Frost.Length > 0
                ? $"❄ {d.Frost}"
                : d.Pop is >= 15 ? $"💧 {WeatherUnits.JsRound(d.Pop.Value)}%" : d.Text;
            cell.Children.Add(new TextBlock
            {
                Text = sub,
                FontSize = 10,
                Foreground = d.Frost.Length > 0 ? BrushHex("#7DD3FC") : d.Pop is >= 15 ? BrushHex("#38BDF8") : BrushHex("#94A3B8"),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 92,
            });

            Grid.SetColumn(cell, i);
            _dailyGrid.Children.Add(cell);
        }
    }

    private static Border MakeGlassCard(Thickness padding) => new()
    {
        Background = BrushHex("#520D1829"),
        BorderBrush = BrushHex("#28FFFFFF"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        Padding = padding,
    };

    private static Border MakeDetailTile(int col, int row, string label, out TextBlock valueBlock, Thickness margin)
        => MakeDetailTileWithHeader(col, row, label, out _, out valueBlock, margin);

    private static Border MakeDetailTileWithHeader(int col, int row, string label, out TextBlock headerBlock, out TextBlock valueBlock, Thickness margin)
    {
        var tile = MakeGlassCard(new Thickness(9, 6, 9, 6));
        tile.Margin = margin;
        var sp = new StackPanel();
        headerBlock = new TextBlock
        {
            Text = label,
            FontSize = 9.5,
            FontWeight = FontWeights.Bold,
            Foreground = BrushHex("#8EA4C0"),
        };
        sp.Children.Add(headerBlock);
        valueBlock = new TextBlock
        {
            Text = "—",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushHex("#F1F5F9"),
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        sp.Children.Add(valueBlock);
        tile.Child = sp;
        Grid.SetColumn(tile, col);
        Grid.SetRow(tile, row);
        return tile;
    }

    private static Button MakeIconButton(string glyph, string tooltip)
    {
        var btn = new Button
        {
            Content = glyph,
            ToolTip = tooltip,
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            FontSize = 13,
            Foreground = BrushHex("#E2E8F0"),
            Background = BrushHex("#381E293B"),
            BorderBrush = BrushHex("#30FFFFFF"),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
        };
        return btn;
    }

    private static Button MakeActionButton(string label, bool primary)
    {
        return new Button
        {
            Content = label,
            Padding = new Thickness(11, 5, 11, 5),
            FontSize = 11.5,
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = primary ? Brushes.White : BrushHex("#E2E8F0"),
            Background = primary ? BrushHex("#CC0284C7") : BrushHex("#441E293B"),
            BorderBrush = primary ? BrushHex("#8838BDF8") : BrushHex("#30FFFFFF"),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
        };
    }

    private static SolidColorBrush BrushHex(string hex)
    {
        try
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
        catch
        {
            return Brushes.Transparent;
        }
    }

    private static string FormatDeg(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "—°";
        return value.EndsWith('°') ? value : value + "°";
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* ignore */ }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
}
