using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using BeaconFix.Core;
using BeaconFix.Desktop.Controls;
using Microsoft.Web.WebView2.Core;
using Forms = System.Windows.Forms;

namespace BeaconFix.Desktop;

public partial class MainWindow : Window
{
    private readonly DesktopSettings _settings;
    private readonly WeatherService _service;
    private readonly AtlasLocalRelay _atlasRelay;
    private readonly WindowsLocationProvider _windowsLocation = new();
    private readonly TaskbarWeatherWidget _taskbarWidget;
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _wifiTimer = new() { Interval = TimeSpan.FromSeconds(35) };
    private readonly DispatcherTimer _movementTimer = new() { Interval = TimeSpan.FromSeconds(60) };
    private FileSystemWatcher? _cmdWatcher;
    private Forms.NotifyIcon? _tray;
    private WidgetSnapshot? _snapshot;
    private List<WindyWebcam> _webcams = [];
    private Task<CoreWebView2Environment>? _webViewEnvTask;
    private bool _windyMapReady;
    private bool _windyMapInitializing;
    private bool _windyRadarReady;
    private bool _windyRadarInitializing;
    private string _lastWindyMapUrl = "";
    private string _lastWindyRadarUrl = "";
    private bool _reallyQuit;
    private bool _scanning;
    private int _radarFrameCount;
    private string _lastRainLevel = "";
    private string _lastBssid = "";
    private List<AccessPoint> _lastScannedAps = [];
    private DateTime _lastEventScanUtc = DateTime.MinValue;
    private readonly object _scanGate = new();
    private System.Windows.Interop.HwndSource? _hwndSource;
    private bool _servicesStarted;
    private bool _initialized;

    public MainWindow()
    {
        InitializeComponent();
        WindyMap.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 11, 19, 34);
        WindyRadar.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 11, 19, 34);
        WindyRadar.IsVisibleChanged += (_, _) => { if (WindyRadar.IsVisible) _ = EnsureWindyRadarAsync(); };
        WindyMap.IsVisibleChanged += (_, _) => { if (WindyMap.IsVisible) _ = EnsureWindyMapAsync(); };
        // The animated backdrop is 20 fps; stop it whenever the window isn't actually on screen.
        IsVisibleChanged += (_, _) => { if (IsVisible) WeatherBackdrop.Resume(); else WeatherBackdrop.Pause(); };
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized) WeatherBackdrop.Pause();
            else if (IsVisible) WeatherBackdrop.Resume();
        };
        _settings = DesktopSettings.Load();
        if (!File.Exists(BeaconPaths.SettingsPath) || new FileInfo(BeaconPaths.SettingsPath).Length == 0)
        {
            try { _settings.Save(); } catch { /* read-only profile */ }
        }
        _service = new WeatherService(_settings, new WpfRadarImageDecoder(), WindowsLocationAsync, ResolveBeaconStateAsync);
        _service.Updated += Service_Updated;
        _atlasRelay = new AtlasLocalRelay(() => _settings.AtlasUrl, apiKeyProvider: () => _settings.AtlasKey);
        _taskbarWidget = new TaskbarWeatherWidget(
            _settings,
            OpenMainTab,
            async () =>
            {
                WifiScanner.SendCommand("refresh");
                await _service.ForceRefreshAsync();
            },
            OpenSettingsDialog);
        Map.Layer = _settings.MapLayer;
        Map.AtlasBase = _settings.AtlasUrl;
        Map.AtlasKeyValue = _settings.AtlasKey;
        SetupTray();
        _clockTimer.Tick += (_, _) =>
        {
            var now = DateTime.Now;
            ClockText.Text = now.ToString("ddd HH:mm:ss");
            DrainCommandFile();
            if (_servicesStarted && now.Second == 0)
                _service.EnsureRunning();
        };
        _clockTimer.Start();
        _wifiTimer.Tick += async (_, _) => await WifiTickAsync();
        _movementTimer.Tick += async (_, _) => await MovementTickAsync();
    }

    public static bool IsTrayArg(string arg) =>
        arg.Equals("--tray", StringComparison.OrdinalIgnoreCase) ||
        arg.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
        arg.Equals("--background", StringComparison.OrdinalIgnoreCase) ||
        arg.Equals("beaconfix:tray", StringComparison.OrdinalIgnoreCase) ||
        arg.Equals("beaconfix://tray", StringComparison.OrdinalIgnoreCase);

    public static bool IsFlyoutArg(IReadOnlyList<string> args) =>
        args.Any(a =>
            a.Equals("--flyout", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("beaconfix:flyout", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("beaconfix://flyout", StringComparison.OrdinalIgnoreCase));

    public bool ShouldShowMainWindowOnStartup(string[] args)
    {
        if (args.Any(IsTrayArg) || IsFlyoutArg(args)) return false;
        if (args.Length == 0 && _settings.StartMinimizedToTray) return false;
        return true;
    }

    public void StartBackgroundServices(string[] args)
    {
        if (_servicesStarted) return;
        _servicesStarted = true;

        if (WidgetSnapshot.Read(BeaconPaths.SnapshotPath) is { } cached)
        {
            _snapshot = cached;
            _taskbarWidget.UpdateSnapshot(cached);
        }

        StatusText.Text = "Starting weather and radar…";
        _service.Start();

        var isScreenshot = args.Any(a => a.Equals("--screenshot", StringComparison.OrdinalIgnoreCase));
        if (!isScreenshot)
        {
            _taskbarWidget.Start();
            _atlasRelay.Start();
            StartCommandWatcher();
            if (_settings.WardrivingEnabled)
            {
                _wifiTimer.Interval = TimeSpan.FromSeconds(Math.Max(10, _settings.WardrivingSeconds));
                _wifiTimer.Start();
            }
            _movementTimer.Interval = TimeSpan.FromSeconds(_settings.MovementCheckSeconds > 0 ? Math.Max(30, _settings.MovementCheckSeconds) : 45);
            _movementTimer.Start();
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += NetworkChanged;
            System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += NetworkChanged;
            _ = WifiTickAsync();
        }
    }

    public void ShowAndSelectFromArgs(IReadOnlyList<string> args)
    {
        if (args.Any(a => a.Equals("--radar", StringComparison.OrdinalIgnoreCase) ||
                          a.Equals("beaconfix:radar", StringComparison.OrdinalIgnoreCase) ||
                          a.Equals("beaconfix://radar", StringComparison.OrdinalIgnoreCase)))
        {
            Tabs.SelectedIndex = 1;
        }
        else if (args.Any(a => a.Equals("--map", StringComparison.OrdinalIgnoreCase) ||
                               a.Equals("beaconfix:map", StringComparison.OrdinalIgnoreCase) ||
                               a.Equals("beaconfix://map", StringComparison.OrdinalIgnoreCase)))
        {
            Tabs.SelectedIndex = 0;
        }
        else if (args.Any(a => a.Equals("--weather", StringComparison.OrdinalIgnoreCase) ||
                               a.StartsWith("beaconfix:", StringComparison.OrdinalIgnoreCase) ||
                               a.StartsWith("weather:", StringComparison.OrdinalIgnoreCase) ||
                               a.StartsWith("msnweather:", StringComparison.OrdinalIgnoreCase)))
        {
            Tabs.SelectedIndex = 3;
        }
        ShowFromTray();
    }

    public void ShowWeatherFlyout() => _taskbarWidget.ShowFlyoutExplicit();

    public void HandleExternalArgs(IReadOnlyList<string> args)
    {
        if (args.Any(a => a.Equals("--quit", StringComparison.OrdinalIgnoreCase)))
        {
            _reallyQuit = true;
            if (IsVisible) Close();
            else ShutdownEverything();
            return;
        }

        if (args.Any(a => a.Equals("--restart", StringComparison.OrdinalIgnoreCase)))
        {
            RestartSelf();
            return;
        }

        if (args.Any(a => a.Equals("--refresh", StringComparison.OrdinalIgnoreCase) ||
                          a.Equals("beaconfix:refresh", StringComparison.OrdinalIgnoreCase)))
        {
            WifiScanner.SendCommand("refresh");
            _ = _service.ForceRefreshAsync();
            if (args.Count == 1) return;
        }

        if (IsFlyoutArg(args))
        {
            _settings.ShowTaskbarWidget = true;
            _settings.Save();
            _taskbarWidget.SetEnabled(true);
            _taskbarWidget.ToggleFlyout();
            return;
        }

        if (args.Any(IsTrayArg))
        {
            _taskbarWidget.Start();
            return;
        }

        ShowAndSelectFromArgs(args.Count == 0 ? ["--weather"] : args);
    }

    private void OpenMainTab(int tabIndex)
    {
        Tabs.SelectedIndex = Math.Clamp(tabIndex, 0, Tabs.Items.Count - 1);
        ShowFromTray();
    }

    private void StartCommandWatcher()
    {
        try
        {
            Directory.CreateDirectory(BeaconPaths.LocalAppData);
            DrainCommandFile();
            _cmdWatcher = new FileSystemWatcher(BeaconPaths.LocalAppData, Path.GetFileName(BeaconPaths.CommandPath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime,
                EnableRaisingEvents = true,
            };
            _cmdWatcher.Changed += (_, _) => Dispatcher.BeginInvoke(DrainCommandFile, DispatcherPriority.Background);
            _cmdWatcher.Created += (_, _) => Dispatcher.BeginInvoke(DrainCommandFile, DispatcherPriority.Background);
        }
        catch { /* timer fallback still drains cmd.txt */ }
    }

    private DateTime _lastDrainUtc;

    private void DrainCommandFile()
    {
        try
        {
            // The FileSystemWatcher can fire several events for one write, and older builds
            // re-wrote cmd.txt from the "refresh" handler (infinite drain loop). Debounce.
            if ((DateTime.UtcNow - _lastDrainUtc).TotalMilliseconds < 250) return;
            _lastDrainUtc = DateTime.UtcNow;

            var path = BeaconPaths.CommandPath;
            if (!File.Exists(path)) return;
            var cmd = File.ReadAllText(path).Trim().ToLowerInvariant();
            try { File.Delete(path); } catch { File.WriteAllText(path, ""); }
            if (cmd.Length == 0) return;

            switch (cmd)
            {
                case "refresh":
                    // Do NOT call WifiScanner.SendCommand("refresh") here: it writes cmd.txt,
                    // the watcher fires again, and the UI thread spins forever.
                    _ = _service.ForceRefreshAsync();
                    break;
                case "flyout":
                    _settings.ShowTaskbarWidget = true;
                    _settings.Save();
                    _taskbarWidget.SetEnabled(true);
                    _taskbarWidget.ToggleFlyout();
                    break;
                case "tray":
                    _settings.ShowTaskbarWidget = true;
                    _settings.Save();
                    _taskbarWidget.SetEnabled(true);
                    break;
                case "radar":
                    OpenMainTab(1);
                    break;
                case "open":
                case "weather":
                    OpenMainTab(3);
                    break;
                case "quit":
                    _reallyQuit = true;
                    if (IsVisible) Close();
                    else ShutdownEverything();
                    break;
                case "restart":
                    RestartSelf();
                    break;
                case "enable-os-location":
                    WindowsOsLocationSync.AuthorizeAndSyncInteractive(_service.State);
                    break;
            }
        }
        catch { /* ignore transient file lock */ }
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        StartBackgroundServices(args);
        var shotIndex = Array.IndexOf(args, "--screenshot");
        if (shotIndex < 0)
        {
            await EnsureVisibleWebviewsAsync();
        }
        else
        {
            await Task.Delay(3000);
            var path = shotIndex + 1 < args.Length ? args[shotIndex + 1] : "beaconfix-shot.png";
            SaveScreenshot(path);
            _reallyQuit = true;
            Close();
        }
    }

    private void ApplyWeatherTheme(WidgetSnapshot snapshot)
    {
        try
        {
            var theme = WeatherThemes.For(snapshot);
            var current = snapshot.Weather.Current;
            WeatherBackdrop.Update(theme, current.Condition, snapshot.Weather.IsDay,
                current.TempValue ?? 70, snapshot.Weather.Rain.Level, snapshot.Weather.Alerts.Count > 0);
        }
        catch
        {
            // A custom/edited theme must never break the data refresh.
        }
    }

    private void UpdateTaskbarBadge(string glyph, string description)
    {
        try
        {
            TaskbarItemInfo ??= new TaskbarItemInfo();
            TaskbarItemInfo.Description = description;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var text = new FormattedText(glyph, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI Emoji"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                    22, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(text, new Point(1, -2));
            }
            var bitmap = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            TaskbarItemInfo.Overlay = bitmap;
        }
        catch
        {
            // The taskbar overlay is cosmetic; never fail a weather refresh because of it.
        }
    }

    private static string TrimTooltip(string text) => text.Length <= 63 ? text : text[..63];

    private void SaveScreenshot(string path)
    {
        try
        {
            UpdateLayout();
            var width = Math.Max(1, (int)ActualWidth);
            var height = Math.Max(1, (int)ActualHeight);
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(this);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var stream = File.Create(path);
            encoder.Save(stream);
            StatusText.Text = "Screenshot written to " + path;
        }
        catch (Exception ex)
        {
            StatusText.Text = "Screenshot failed: " + ex.Message;
        }
    }

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_reallyQuit)
        {
            e.Cancel = true;
            Hide();
            _tray?.ShowBalloonTip(2500, "BeaconFix is still running", "The taskbar weather widget, tray icon and Windows widget keep updating.", Forms.ToolTipIcon.Info);
            return;
        }
        ShutdownEverything();
    }

    private void RestartSelf()
    {
        var canonicalExe = Path.Combine(AppContext.BaseDirectory, "BeaconFix.Desktop.exe");
        var exe = File.Exists(canonicalExe) ? canonicalExe : Environment.ProcessPath;
        _reallyQuit = true;
        if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
        {
            try
            {
                if (Application.Current is App app) app.ReleaseSingleInstanceMutex();
                Process.Start(new ProcessStartInfo(exe, "--tray")
                {
                    WorkingDirectory = Path.GetDirectoryName(exe) ?? BeaconPaths.LocalAppData,
                    UseShellExecute = false,
                });
            }
            catch { /* best effort */ }
        }
        if (IsVisible) Close();
        else ShutdownEverything();
    }

    private void ShutdownEverything()
    {
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= NetworkChanged;
        System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged -= NetworkChanged;
        _clockTimer.Stop();
        _wifiTimer.Stop();
        _movementTimer.Stop();
        try { _cmdWatcher?.Dispose(); } catch { }
        try { _hwndSource?.RemoveHook(PowerWndProc); } catch { /* best effort */ }
        try { _atlasRelay.Dispose(); } catch { }
        try { _taskbarWidget.Dispose(); } catch { }
        _service.Dispose();
        _tray?.Dispose();
        Application.Current.Shutdown(0);
    }

    private async Task<BeaconState?> ResolveBeaconStateAsync(BeaconState? currentState, bool forceHardwareScan, CancellationToken ct)
    {
        var aps = await Task.Run(() =>
            WifiScanner.ScanAccessPoints(triggerHardwareScan: forceHardwareScan || _lastScannedAps.Count == 0), ct).ConfigureAwait(false);
        if (aps.Count > 0)
            _lastScannedAps = aps;
        else
            aps = _lastScannedAps;

        var resolved = await WifiLocator.LocateAsync(aps, _settings, currentState, RawWindowsLocationAsync, ct).ConfigureAwait(false);
        if (resolved is { HasFix: true })
            _ = WindowsOsLocationSync.SyncAsync(resolved, _settings);
        return resolved;
    }

    private async Task<(double Lat, double Lon, double Accuracy, string Source)?> RawWindowsLocationAsync(CancellationToken ct)
    {
        var win = await _windowsLocation.GetAsync(ct).ConfigureAwait(false);
        return win is null ? null : (win.Lat, win.Lon, win.AccuracyM, win.Source);
    }

    private async Task<(double Lat, double Lon, double Accuracy, string Source)?> WindowsLocationAsync(CancellationToken ct)
    {
        var resolved = await ResolveBeaconStateAsync(_service.State, forceHardwareScan: false, ct).ConfigureAwait(false);
        return resolved is { HasFix: true } s ? (s.Lat, s.Lon, s.Accuracy, s.Source) : null;
    }

    private static void LogLocation(string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"),
                $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch { /* diagnostics */ }
    }

    private void Service_Updated()
    {
        Dispatcher.BeginInvoke(new Action(UpdateUi), DispatcherPriority.Background);
    }

    private void UpdateUi()
    {
        var snapshot = _service.BuildSnapshot();
        _snapshot = snapshot;
        _taskbarWidget.UpdateSnapshot(snapshot);
        ApplyWeatherTheme(snapshot);
        var location = snapshot.Location;
        var current = snapshot.Weather.Current;

        var fullPlace = string.IsNullOrWhiteSpace(location.Place) ? "Unknown Fix" : location.Place.Trim();
        PlaceText.Text = fullPlace;
        PlaceText.ToolTip = fullPlace;
        PlaceText.FontSize = fullPlace.Length <= 24 ? 22 : fullPlace.Length <= 38 ? 18 : 15.5;
        CoordsText.Text = $"{location.Coords}  ·  ±{WeatherUnits.JsRound(location.Accuracy)} m  ·  {snapshot.Fix.ApUsed}/{snapshot.Fix.ApCount} APs";
        TempText.Text = current.Temp;
        ConditionText.Text = current.Condition;
        FeelsText.Text = $"feels {current.Feels}" + (current.Gusts.Length > 0 ? $" · gusts {current.Gusts}" : "");
        SourcePill.Text = $"{location.Source.ToUpperInvariant()} · {snapshot.Fix.ApCount} BSSIDs" +
                          (!location.Fresh ? $" · LAST KNOWN {location.FixAge}" : "");
        HomePill.Text = snapshot.Fix.AtHome ? "⌂ AT HOME" : $"◎ {snapshot.Fix.AwayText.ToUpperInvariant()}";
        ApPill.Text = $"{snapshot.Fix.ApUsed}/{snapshot.Fix.ApCount} APs · {snapshot.Fix.DistanceTodayKm:0.0} km today";
        SecurityPill.Text = $"RF {snapshot.Fix.Total} APs ({snapshot.Fix.Wpa3} WPA3, {snapshot.Fix.Open} open)";
        WeatherPill.Text = snapshot.Weather.Fetched == 0
            ? "Weather —"
            : $"{snapshot.Weather.Provider.Split('(')[0].Trim()} · {snapshot.Weather.Updated}" + (snapshot.Weather.Stale ? " · stale" : "");
        if (IsVisible)
            UpdateTaskbarBadge(current.Glyph, $"{current.Temp} {current.Condition} — {location.Place}");
        if (_tray is not null)
            _tray.Text = TrimTooltip($"BeaconFix — {current.Temp} {current.Condition} · {location.Place} (±{WeatherUnits.JsRound(location.Accuracy)} m)");

        if (_service.State is { } state)
        {
            Map.SetFix(state.Lat, state.Lon, state.Accuracy, state.Aps);
            _ = AtlasPublisher.PublishAsync(state, _settings.AtlasUrl, _settings.AtlasKey);
            _ = WindowsOsLocationSync.SyncAsync(state, _settings);
        }

        ForecastGlyph.Text = current.Glyph;
        ForecastTemp.Text = current.Temp;
        ForecastCondition.Text = current.Condition;
        ForecastFeels.Text = $"feels like {current.Feels}";
        ForecastCloud.Text = current.Cloud > 0 ? $"Cloud cover {current.Cloud}%" : "";
        DetailWind.Text = current.Wind + (current.Gusts.Length > 0 ? $", gusts {current.Gusts}" : "");
        DetailHumidity.Text = $"{current.Humidity}% · dew {current.DewPoint}";
        DetailPressure.Text = current.Pressure;
        DetailPrecip.Text = $"{current.Precip} now · {current.Precip24} / 24 h" + (current.Pop is { } pop ? $" · {WeatherUnits.JsRound(pop)}%" : "");
        DetailUv.Text = current.Uv is { } uv ? $"{WeatherUnits.JsRound(uv)} · {current.UvLabel}" : "—";
        DetailVisibility.Text = current.Visibility.Length > 0 ? current.Visibility : "10+ mi";
        DetailAqi.Text = current.Aqi is { } aqi ? $"AQI {WeatherUnits.JsRound(aqi)} · {current.AqiLabel}" : "—";
        DetailPollen.Text = current.Pollen.Length > 0 ? current.Pollen : "—";

        HourlyItems.ItemsSource = snapshot.Weather.Hourly;
        DailyItems.ItemsSource = snapshot.Weather.Daily;
        AlertItems.ItemsSource = snapshot.Weather.Alerts;
        AlertsCard.Visibility = snapshot.Weather.Alerts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SourceItems.ItemsSource = snapshot.Weather.Sources;
        var radio = snapshot.Weather.Radio;
        RadioCard.Visibility = radio is not null ? Visibility.Visible : Visibility.Collapsed;
        RadioStationText.Text = radio is null ? "" : $"{radio.Station} {radio.Frequency} · heard {radio.Heard}";
        RadioSummaryText.Text = radio?.Current ?? "";
        RadioSynopsisText.Text = radio?.Synopsis ?? "";
        RadioPeriodItems.ItemsSource = radio?.Periods;
        RadioAlertItems.ItemsSource = radio?.Alerts;
        SunMoonText.Text = snapshot.Weather.Sun.Polar switch
        {
            "day" => $"Sun up all day · {snapshot.Weather.Sun.MoonGlyph} {snapshot.Weather.Sun.Moon}",
            "night" => $"Polar night · {snapshot.Weather.Sun.MoonGlyph} {snapshot.Weather.Sun.Moon}",
            _ => $"☀ {snapshot.Weather.Sun.Rise} – {snapshot.Weather.Sun.Set} · {snapshot.Weather.Sun.DayLength}   ·   " +
                 $"{snapshot.Weather.Sun.MoonGlyph} {snapshot.Weather.Sun.Moon} ({snapshot.Weather.Sun.MoonIllumination}% lit)",
        };
        FrostText.Text = snapshot.Weather.Frost.Text.Length > 0
            ? $"❄ {snapshot.Weather.Frost.Text} · low {snapshot.Weather.Frost.Low}"
            : "No frost or freeze expected tonight";
        ForecastFooter.Text = $"{(snapshot.Weather.Provider.Length > 0 ? snapshot.Weather.Provider : "Forecast unavailable")} · " +
                              $"updated {(snapshot.Weather.Fetched > 0 ? snapshot.Weather.Updated : "never")}" +
                              (snapshot.Weather.Error.Length > 0 ? $" · last error: {snapshot.Weather.Error}" : "") +
                              (_service.AlertsError.Length > 0 ? $" · alerts: {_service.AlertsError}" : "");

        NowcastSummary.Text = snapshot.Weather.Rain.Text.Length > 0 ? snapshot.Weather.Rain.Text : "Nowcast unavailable";
        NowcastDetail.Text = (snapshot.Weather.Rain.Detail.Length > 0 ? snapshot.Weather.Rain.Detail + " · " : "") +
                             (_service.Arrival is { } arrival
                                 ? $"{Nowcast.Compass(arrival.SpeedKmh is > 0 ? arrival.HeadingDeg ?? 0 : 0)} " +
                                   (arrival.SpeedKmh is > 0 ? $"{WeatherUnits.JsRound(arrival.SpeedKmh.Value)} km/h · " : "") +
                                   $"radar grid {_service.Mosaic?.Size ?? 0}px"
                                 : _service.NowcastError);

        var frames = _service.RadarFrames;
        if (frames.Count != _radarFrameCount)
        {
            _radarFrameCount = frames.Count;
            FrameSlider.Maximum = Math.Max(0, frames.Count - 1);
            FrameSlider.Value = Math.Max(0, frames.Count - 1);
        }
        var frameIndex = (int)Math.Round(FrameSlider.Value);
        RadarMap.SetData(_service.Mosaic, _service.RadarCatalog, frames, frameIndex, _service.Field, _service.Motion, _settings.Units);
        FrameLabel.Text = frames.Count == 0
            ? "no frames"
            : $"{frameIndex + 1}/{frames.Count} · {(frames[frameIndex].Kind == "nowcast" ? "forecast" : "past")} " +
              $"{DateTimeOffset.FromUnixTimeSeconds(frames[frameIndex].Time).ToLocalTime():h:mm tt}";

        var errors = new List<string>();
        if (location.Source == "beaconfix-last-known")
            errors.Add("Windows location disagreed with the last known BeaconFix fix; using the last known. Set a fixed location in Settings if this is wrong.");
        if (location.Source == "spectranode-lan")
            errors.Add("Location is the fixed SpectraNode station anchor, not a live laptop fix. Press Set fixed on the map if you are away.");
        if (snapshot.Weather.Offline) errors.Add("offline weather from NOAA Weather Radio / SpectraNode");
        if (!location.Fresh) errors.Add($"location is last known ({location.FixAge}) — enable Windows location or set a fixed location in Settings");
        if (_service.ForecastError.Length > 0) errors.Add("forecast: " + _service.ForecastError);
        if (_service.NowcastError.Length > 0) errors.Add("radar: " + _service.NowcastError);
        if (snapshot.Weather.Stale) errors.Add("weather data is stale");
        StatusText.Text = (errors.Count > 0 ? string.Join(" · ", errors) : "Live · Wi-Fi scan every 35 s · weather every " + _settings.RefreshMinutes + " min") +
                          $" · snapshot {snapshot.Generated}";
        if (_windyRadarReady && string.IsNullOrEmpty(_lastWindyRadarUrl))
            NavigateWindyRadar();
        if (_windyMapReady && WindyMap.IsVisible && string.IsNullOrEmpty(_lastWindyMapUrl))
            NavigateWindyMap();
        CheckNotifications(snapshot);
    }

    private async Task<CoreWebView2Environment> GetWebViewEnvironmentAsync()
    {
        if (_webViewEnvTask is { IsFaulted: true } or { IsCanceled: true })
            _webViewEnvTask = null;
        _webViewEnvTask ??= CoreWebView2Environment.CreateAsync(
            userDataFolder: Path.Combine(BeaconPaths.LocalAppData, "WebView2"));
        try
        {
            return await _webViewEnvTask;
        }
        catch
        {
            _webViewEnvTask = null;
            throw;
        }
    }

    private async Task EnsureVisibleWebviewsAsync()
    {
        if (Tabs.SelectedIndex == 1 || WindyRadar.IsVisible)
            await EnsureWindyRadarAsync();
        if ((Tabs.SelectedIndex == 0 && WindyToggle.IsChecked == true) || WindyMap.IsVisible)
            await EnsureWindyMapAsync();
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, Tabs))
            _ = EnsureVisibleWebviewsAsync();
    }

    private async Task EnsureWindyRadarAsync()
    {
        if (_windyRadarReady)
        {
            if (string.IsNullOrEmpty(_lastWindyRadarUrl))
                NavigateWindyRadar();
            return;
        }
        if (_windyRadarInitializing || !IsVisible || !WindyRadar.IsVisible)
            return;

        _windyRadarInitializing = true;
        RadarStatusText.Text = "Loading Windy radar…";
        try
        {
            var env = await GetWebViewEnvironmentAsync();
            var initTask = WindyRadar.EnsureCoreWebView2Async(env);
            if (await Task.WhenAny(initTask, Task.Delay(15_000)) != initTask)
                throw new TimeoutException("WebView2 radar initialization timed out");
            await initTask;

            WindyRadar.CoreWebView2.NavigationStarting += (_, _) =>
                Dispatcher.BeginInvoke(() => RadarStatusText.Text = "Loading Windy radar…");
            WindyRadar.CoreWebView2.NavigationCompleted += (_, args) => Dispatcher.BeginInvoke(() =>
            {
                if (args.IsSuccess)
                {
                    RadarStatusText.Text = "Live Windy embed. Storm-motion arrows are on the Nowcast tab.";
                    LogLocation($"WebView2 WindyRadar loaded: {_lastWindyRadarUrl}");
                }
                else
                {
                    RadarStatusText.Text = $"Windy radar error ({args.WebErrorStatus}) — click Reload or Windy.";
                    LogLocation($"WebView2 WindyRadar failed: {args.WebErrorStatus}");
                }
            });

            _windyRadarReady = true;
            LogLocation("WebView2 WindyRadar initialized");
            NavigateWindyRadar();
        }
        catch (Exception ex)
        {
            RadarStatusText.Text = "Windy radar unavailable: " + ex.Message;
            LogLocation($"WebView2 WindyRadar init error: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            _windyRadarInitializing = false;
        }
    }

    private async Task EnsureWindyMapAsync()
    {
        if (_windyMapReady)
        {
            if (string.IsNullOrEmpty(_lastWindyMapUrl))
                NavigateWindyMap();
            return;
        }
        if (_windyMapInitializing || !IsVisible || !WindyMap.IsVisible)
            return;

        _windyMapInitializing = true;
        MapStatusText.Text = "Loading Windy map…";
        try
        {
            var env = await GetWebViewEnvironmentAsync();
            var initTask = WindyMap.EnsureCoreWebView2Async(env);
            if (await Task.WhenAny(initTask, Task.Delay(15_000)) != initTask)
                throw new TimeoutException("WebView2 initialization timed out");
            await initTask;

            WindyMap.CoreWebView2.NavigationCompleted += (_, args) => Dispatcher.BeginInvoke(() =>
            {
                if (args.IsSuccess)
                    MapStatusText.Text = "Live Windy map embed active.";
                else
                    MapStatusText.Text = $"Windy map error ({args.WebErrorStatus}).";
            });

            _windyMapReady = true;
            LogLocation("WebView2 WindyMap initialized");
            NavigateWindyMap();
        }
        catch (Exception ex)
        {
            MapStatusText.Text = "Windy embeds unavailable: " + ex.Message + " (WebView2 runtime may be missing).";
            LogLocation($"WebView2 WindyMap init error: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            _windyMapInitializing = false;
        }
    }

    private bool TryGetWindyCoords(out double lat, out double lon)
    {
        if (_service.State is { HasFix: true } s)
        {
            lat = s.Lat;
            lon = s.Lon;
            return true;
        }
        if (_snapshot?.Location is { } loc && Locations.ValidCoords(loc.Lat, loc.Lon))
        {
            lat = loc.Lat;
            lon = loc.Lon;
            return true;
        }
        if (Locations.ValidCoords(Map.CenterLat, Map.CenterLon))
        {
            lat = Map.CenterLat;
            lon = Map.CenterLon;
            return true;
        }
        lat = 0;
        lon = 0;
        return false;
    }

    private void NavigateWindyMap(bool force = false)
    {
        if (!_windyMapReady || !TryGetWindyCoords(out var lat, out var lon)) return;
        var overlay = (OverlayCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "radar";
        var url = WeatherApi.WindyRainUrl(lat, lon, 9, _settings.Units, overlay);
        if (!force && url == _lastWindyMapUrl) return;
        _lastWindyMapUrl = url;
        WindyMap.Source = new Uri(url);
    }

    private void NavigateWindyRadar(bool force = false)
    {
        if (!_windyRadarReady || !TryGetWindyCoords(out var lat, out var lon)) return;
        var overlay = (RadarOverlayCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "radar";
        var url = WeatherApi.WindyRainUrl(lat, lon, 8, _settings.Units, overlay);
        if (!force && url == _lastWindyRadarUrl) return;
        _lastWindyRadarUrl = url;
        WindyRadar.Source = new Uri(url);
    }

    private async Task WifiTickAsync()
    {
        if (_scanning) return;
        _scanning = true;
        try
        {
            var aps = await Task.Run(() => WifiScanner.ScanAccessPoints(triggerHardwareScan: true));
            if (aps.Count > 0)
            {
                _lastScannedAps = aps;
                var cur = _service.State;
                var movedOrStale = cur is null || !cur.HasFix ||
                                   DateTimeOffset.UtcNow - cur.ReadAt > TimeSpan.FromMinutes(10) ||
                                   (cur.Aps.Count > 0 && !WifiLocator.HasBssidOverlap(aps, cur.Aps));
                StatusText.Text = $"Wi-Fi scan: {aps.Count} BSSIDs" + (movedOrStale ? " · updating fix…" : "");
                if (movedOrStale)
                {
                    _service.InvalidateLocation();
                    await _service.ForceRefreshAsync();
                }
            }
        }
        finally
        {
            _scanning = false;
        }
    }

    /// <summary>Network came up or changed — a reliable signal that we may have moved.</summary>
    private void NetworkChanged(object? sender, EventArgs e)
    {
        lock (_scanGate)
        {
            if ((DateTime.UtcNow - _lastEventScanUtc).TotalSeconds < 10) return;
            _lastEventScanUtc = DateTime.UtcNow;
        }
        Dispatcher.BeginInvoke(() =>
        {
            _ = WifiTickAsync();
            if (_service.Forecast is null || _service.ForecastError.Length > 0)
                _ = _service.ForceRefreshAsync();
        });
    }

    /// <summary>Cheap BSSID poll: when the associated AP changes we roamed/moved, so do a
    /// full scan. Reading the connected BSSID is a state query, not a scan, and does not
    /// light the location-in-use icon.</summary>
    private async Task MovementTickAsync()
    {
        var bssid = await Task.Run(WifiScanner.GetConnectedBssid);
        if (string.IsNullOrEmpty(bssid)) return;
        var previous = _lastBssid;
        _lastBssid = bssid;
        if (previous.Length > 0 && !string.Equals(previous, bssid, StringComparison.OrdinalIgnoreCase))
        {
            StatusText.Text = "Network changed — re-scanning Wi-Fi…";
            await WifiTickAsync();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            _hwndSource = (System.Windows.Interop.HwndSource)PresentationSource.FromVisual(this)!;
            _hwndSource.AddHook(PowerWndProc);
        }
        catch { /* power notifications are best effort */ }
    }

    private IntPtr PowerWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_POWERBROADCAST = 0x0218;
        const int PBT_APMRESUMEAUTOMATIC = 0x0012;
        const int PBT_APMRESUMESUSPEND = 0x0007;
        if (msg == WM_POWERBROADCAST)
        {
            var evt = wParam.ToInt32();
            if (evt == PBT_APMRESUMEAUTOMATIC || evt == PBT_APMRESUMESUSPEND)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _ = WifiTickAsync();
                    _ = _service.ForceRefreshAsync();
                });
            }
        }
        return IntPtr.Zero;
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshButton.IsEnabled = false;
        StatusText.Text = "Refreshing forecast, alerts and radar…";
        try
        {
            WifiScanner.SendCommand("refresh");
            await _service.ForceRefreshAsync();
        }
        finally
        {
            RefreshButton.IsEnabled = true;
        }
    }

    private void FixLocation_Click(object sender, RoutedEventArgs e)
    {
        Tabs.SelectedIndex = 0;
        MessageBox.Show(
            "Pan the map to your real location, then press 📍 Set fixed.\n\n" +
            "Windows location reports a Wi-Fi/IP position that can be a thousand miles off, and the " +
            "SpectraNode anchor is the fixed home station — neither is necessarily this laptop.",
            "Fix BeaconFix location", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => OpenSettingsDialog();

    private void OpenSettingsDialog()
    {
        var window = new SettingsWindow(_settings, () =>
        {
            Map.Layer = _settings.MapLayer;
            Map.AtlasBase = _settings.AtlasUrl;
            Map.AtlasKeyValue = _settings.AtlasKey;
            _taskbarWidget.SetEnabled(_settings.ShowTaskbarWidget);
            _taskbarWidget.ApplySettings();
            _ = _service.ForceRefreshAsync();
            NavigateWindyMap();
            NavigateWindyRadar();
        });
        if (IsVisible)
            window.Owner = this;
        else
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        window.ShowDialog();
    }

    private void WidgetsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", "ms-settings:widgets") { UseShellExecute = true });
        }
        catch
        {
            MessageBox.Show("Press Win+W to open the Windows Widgets board and add BeaconFix.", "BeaconFix",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OpenWindy_Click(object sender, RoutedEventArgs e)
    {
        var url = _service.State is { HasFix: true } s ? WeatherApi.WindyRainUrl(s.Lat, s.Lon, 9, _settings.Units) : "https://www.windy.com/";
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await RunSearchAsync();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (SearchHint is not null)
            SearchHint.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void SearchButton_Click(object sender, RoutedEventArgs e) => await RunSearchAsync();

    private async Task RunSearchAsync()
    {
        var query = SearchBox.Text.Trim();
        if (query.Length == 0) return;
        MapStatusText.Text = "Searching Atlas…";
        try
        {
            var lat = _service.State?.Lat ?? Map.CenterLat;
            var lon = _service.State?.Lon ?? Map.CenterLon;
            var hits = await AtlasSearch.SearchAsync(query, lat, lon, _settings.AtlasUrl, _settings.AtlasKey);
            if (hits.Count == 0)
            {
                MapStatusText.Text = "No match in Atlas.";
                return;
            }
            if (hits.Count == 1)
            {
                Map.JumpTo(hits[0].Lat, hits[0].Lon, hits[0].Label, hits[0].Zoom);
                MapStatusText.Text = hits[0].Label;
                return;
            }
            var menu = new ContextMenu { PlacementTarget = SearchBox, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var hit in hits.Take(10))
            {
                var item = new MenuItem { Header = hit.Label };
                item.Click += (_, _) =>
                {
                    Map.JumpTo(hit.Lat, hit.Lon, hit.Label, hit.Zoom);
                    MapStatusText.Text = hit.Label;
                };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }
        catch (Exception ex)
        {
            MapStatusText.Text = "Search failed: " + ex.Message;
        }
    }

    private void LayerCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Map is null) return;
        if ((LayerCombo.SelectedItem as ComboBoxItem)?.Tag is string layer)
        {
            Map.Layer = layer;
            _settings.MapLayer = layer;
            _settings.Save();
        }
    }

    private void Recenter_Click(object sender, RoutedEventArgs e) => Map.Recenter();
    private void Fit_Click(object sender, RoutedEventArgs e) => Map.FitToAps();

    private async void SetFixed_Click(object sender, RoutedEventArgs e)
    {
        var lat = Map.CenterLat;
        var lon = Map.CenterLon;
        var aps = _lastScannedAps.Count > 0 ? _lastScannedAps : WifiScanner.ScanAccessPoints(triggerHardwareScan: false);
        if (aps.Count > 0)
        {
            var choice = MessageBox.Show(
                $"Pin {lat:0.00000}, {lon:0.00000} to the {aps.Count} Wi-Fi networks heard here?\n\n" +
                "Yes = Site Anchor (locks to this exact spot while these Wi-Fi APs are nearby, and auto-detects again when you travel elsewhere).\n" +
                "No = Global Fixed Override (stays pinned here until unchecked in Settings).",
                "Pin BeaconFix location", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (choice == MessageBoxResult.Cancel) return;

            if (choice == MessageBoxResult.Yes)
            {
                WifiLocator.SaveSiteAnchor(lat, lon, 15, _settings.PlaceLabel, aps);
                _settings.UseManualLocation = false;
                _settings.Save();
                StatusText.Text = $"Pinned Wi-Fi site anchor at {lat:0.00000}, {lon:0.00000} ({aps.Count} APs).";
                await _service.ForceRefreshAsync();
                return;
            }
        }
        else
        {
            var result = MessageBox.Show(
                $"Use {lat:0.00000}, {lon:0.00000} (the map center) as the fixed location?",
                "BeaconFix fixed location", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes) return;
        }

        _settings.UseManualLocation = true;
        _settings.ManualLat = lat;
        _settings.ManualLon = lon;
        _settings.ManualAccuracyM = 25;
        _settings.Save();
        StatusText.Text = $"Fixed location set to {lat:0.00000}, {lon:0.00000}.";
        await _service.ForceRefreshAsync();
    }

    private void WindyToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (WindyMap is null || Map is null) return;
        var showWindy = WindyToggle.IsChecked == true;
        WindyMap.Visibility = showWindy ? Visibility.Visible : Visibility.Collapsed;
        Map.Visibility = showWindy ? Visibility.Collapsed : Visibility.Visible;
        if (showWindy)
        {
            _ = EnsureWindyMapAsync();
        }
    }

    private void OverlayCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_windyMapReady) NavigateWindyMap(force: true);
    }

    private void RadarOverlay_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_windyRadarReady) NavigateWindyRadar(force: true);
    }

    private async void ReloadRadar_Click(object sender, RoutedEventArgs e)
    {
        if (!_windyRadarReady)
        {
            await EnsureWindyRadarAsync();
            return;
        }
        NavigateWindyRadar(force: true);
    }

    private async void RefreshNowcast_Click(object sender, RoutedEventArgs e)
    {
        StatusText.Text = "Re-analysing RainViewer radar…";
        await _service.ForceRefreshAsync();
    }

    private void OpenRainViewer_Click(object sender, RoutedEventArgs e)
    {
        var url = _service.State is { HasFix: true } s ? WeatherApi.RainViewerUrl(s.Lat, s.Lon, _settings.NowcastZoom) : "https://www.rainviewer.com/";
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void FrameSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        var index = (int)Math.Round(e.NewValue);
        RadarMap.SetFrame(index);
        if (_service.RadarFrames.Count > 0 && index >= 0 && index < _service.RadarFrames.Count)
        {
            var frame = _service.RadarFrames[index];
            FrameLabel.Text = $"{index + 1}/{_service.RadarFrames.Count} · " +
                              $"{(frame.Kind == "nowcast" ? "forecast" : "past")} " +
                              $"{DateTimeOffset.FromUnixTimeSeconds(frame.Time).ToLocalTime():h:mm tt}";
        }
    }

    private async void RefreshWebcams_Click(object sender, RoutedEventArgs e)
    {
        if (_service.State is not { HasFix: true } state)
        {
            WebcamStatus.Text = "Waiting for a location fix.";
            return;
        }
        if (string.IsNullOrWhiteSpace(_settings.WindyApiKey))
        {
            WebcamStatus.Text = "Add a Windy API key in Settings to load webcams.";
            return;
        }
        WebcamStatus.Text = "Loading webcams near " + state.Place + "…";
        try
        {
            _webcams = await WeatherApi.GetWebcamsAsync(state.Lat, state.Lon, _settings.WindyApiKey);
            WebcamList.ItemsSource = _webcams.Select(c => $"{c.Title} — {c.City}").ToList();
            WebcamStatus.Text = _webcams.Count == 0 ? "No webcams found nearby." : $"{_webcams.Count} webcams from Windy.";
            if (_webcams.Count > 0) WebcamList.SelectedIndex = 0;
        }
        catch (Exception ex)
        {
            WebcamStatus.Text = "Webcams failed: " + ex.Message;
        }
    }

    private void WebcamList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var index = WebcamList.SelectedIndex;
        if (index < 0 || index >= _webcams.Count) return;
        var cam = _webcams[index];
        WebcamTitle.Text = $"{cam.Title} · {cam.City}, {cam.Country}";
        if (cam.Image.Length == 0)
        {
            WebcamImage.Source = null;
            return;
        }
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(cam.Image);
            image.EndInit();
            WebcamImage.Source = image;
        }
        catch
        {
            WebcamImage.Source = null;
            WebcamStatus.Text = "That webcam image is unavailable.";
        }
    }

    private void CheckNotifications(WidgetSnapshot snapshot)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (_settings.NotifyAlerts && snapshot.Weather.Alerts.Count > 0)
        {
            var fresh = snapshot.Weather.Alerts.Where(a => !_settings.NotifiedAlerts.ContainsKey(a.Event)).Take(2).ToList();
            foreach (var alert in fresh)
            {
                _settings.NotifiedAlerts[alert.Event] = now;
                _tray?.ShowBalloonTip(6000, alert.Event, alert.Headline, Forms.ToolTipIcon.Warning);
            }
            _settings.NotifiedAlerts = Alerts.PruneSeen(_settings.NotifiedAlerts, now);
            if (fresh.Count > 0) _settings.Save();
        }

        var level = snapshot.Weather.Rain.Level;
        if (_settings.NotifyRain && (_settings.LastRainNotify == 0 || now - _settings.LastRainNotify > 3_600_000) &&
            (level == "now" || level == "soon") && level != _lastRainLevel)
        {
            _settings.LastRainNotify = now;
            _settings.Save();
            _tray?.ShowBalloonTip(6000, level == "now" ? "Raining at " + snapshot.Location.Place : snapshot.Weather.Rain.Short,
                snapshot.Weather.Rain.Text, Forms.ToolTipIcon.Info);
        }
        _lastRainLevel = level;

        var today = DateTime.Now.ToString("yyyy-MM-dd");
        if (_settings.NotifyFrost && snapshot.Weather.Frost.Level.Length > 0 &&
            DateTime.Now.Hour >= 12 && _settings.LastFrostNotify != today)
        {
            _settings.LastFrostNotify = today;
            _settings.Save();
            _tray?.ShowBalloonTip(6000, snapshot.Weather.Frost.Text,
                $"Low of {snapshot.Weather.Frost.Low}. Cover plants and bring pets in.", Forms.ToolTipIcon.Info);
        }
    }

    private void SetupTray()
    {
        System.Drawing.Icon? icon = null;
        try
        {
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/beaconfix.ico"));
            if (resource is not null) icon = new System.Drawing.Icon(resource.Stream, new System.Drawing.Size(16, 16));
        }
        catch { /* fall back to the executable icon */ }
        icon ??= Environment.ProcessPath is { } exe ? System.Drawing.Icon.ExtractAssociatedIcon(exe) : null;
        _tray = new Forms.NotifyIcon
        {
            Icon = icon ?? System.Drawing.SystemIcons.Application,
            Text = "BeaconFix — Wi-Fi positioning, map and weather",
            Visible = true,
        };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Weather flyout", null, (_, _) =>
        {
            _settings.ShowTaskbarWidget = true;
            _settings.Save();
            _taskbarWidget.SetEnabled(true);
            _taskbarWidget.ShowFlyoutExplicit();
        });
        var toggleWidgetItem = new Forms.ToolStripMenuItem("Show taskbar weather widget")
        {
            Checked = _settings.ShowTaskbarWidget,
        };
        toggleWidgetItem.Click += (_, _) =>
        {
            var next = !_settings.ShowTaskbarWidget;
            _settings.ShowTaskbarWidget = next;
            _settings.Save();
            _taskbarWidget.SetEnabled(next);
            toggleWidgetItem.Checked = next;
        };
        menu.Opening += (_, _) => toggleWidgetItem.Checked = _settings.ShowTaskbarWidget;
        menu.Items.Add(toggleWidgetItem);
        menu.Items.Add("Open BeaconFix", null, (_, _) => ShowFromTray());
        menu.Items.Add("Refresh now", null, (_, _) => { WifiScanner.SendCommand("refresh"); _ = _service.ForceRefreshAsync(); });
        menu.Items.Add("Sync location to Windows (UAC)", null, (_, _) =>
        {
            _settings.SyncToWindowsLocation = true;
            _settings.Save();
            WindowsOsLocationSync.AuthorizeAndSyncInteractive(_service.State);
        });
        menu.Items.Add("Open Windy", null, (_, _) => OpenWindy_Click(this, new RoutedEventArgs()));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Settings…", null, (_, _) => OpenSettingsDialog());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit BeaconFix", null, (_, _) =>
        {
            _reallyQuit = true;
            if (IsVisible) Close();
            else ShutdownEverything();
        });
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ShowFromTray();
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Topmost = true;
        Topmost = false;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
            SetForegroundWindowNative(hwnd);
        Activate();
        Focus();
        _ = EnsureVisibleWebviewsAsync();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetForegroundWindow")]
    private static extern bool SetForegroundWindowNative(IntPtr hWnd);
}


