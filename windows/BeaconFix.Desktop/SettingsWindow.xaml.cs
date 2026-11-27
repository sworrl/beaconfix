using System.Windows;
using BeaconFix.Core;

namespace BeaconFix.Desktop;

public partial class SettingsWindow : Window
{
    private readonly DesktopSettings _settings;
    private readonly Action _saved;

    public SettingsWindow(DesktopSettings settings, Action saved)
    {
        InitializeComponent();
        _settings = settings;
        _saved = saved;

        TaskbarWidgetCheck.IsChecked = settings.ShowTaskbarWidget;
        StartMinimizedCheck.IsChecked = settings.StartMinimizedToTray;
        WidgetScrollWheelCheck.IsChecked = settings.WidgetScrollWheelCycle;
        WidgetAutoCycleCheck.IsChecked = settings.WidgetAutoCycleEnabled;
        WidgetAutoCycleSecondsBox.Text = Math.Clamp(settings.WidgetAutoCycleSeconds, 2, 120).ToString();
        WidgetAutoCycleSecondsBox.IsEnabled = settings.WidgetAutoCycleEnabled;
        WidgetAutoCycleCheck.Checked += (_, _) => WidgetAutoCycleSecondsBox.IsEnabled = true;
        WidgetAutoCycleCheck.Unchecked += (_, _) => WidgetAutoCycleSecondsBox.IsEnabled = false;
        var mask = WidgetViewCycle.NormalizeMask(settings.WidgetCycleViewsMask);
        ViewSunCheck.IsChecked = (mask & (1 << WidgetViewCycle.SunHiLo)) != 0;
        ViewSparklineCheck.IsChecked = (mask & (1 << WidgetViewCycle.Sparkline)) != 0;
        ViewWindCheck.IsChecked = (mask & (1 << WidgetViewCycle.WindPressure)) != 0;
        ViewLocationCheck.IsChecked = (mask & (1 << WidgetViewCycle.Location)) != 0;
        WidgetEventColCheck.IsChecked = settings.WidgetShowEventColumn;
        WidgetHoverSummaryCheck.IsChecked = settings.WidgetShowHoverSummary;
        UnitsCombo.SelectedIndex = settings.Units;
        Clock24Check.IsChecked = settings.Clock24;
        ProviderCombo.SelectedIndex = settings.ForecastProvider;
        SourceCombo.SelectedIndex = settings.WeatherSource;
        SpectraNodeBox.Text = settings.SpectraNodeUrl;
        AtlasUrlBox.Text = settings.AtlasUrl;
        AtlasKeyBox.Text = settings.AtlasKey;
        ManualLocationCheck.IsChecked = settings.UseManualLocation;
        AnchorCheck.IsChecked = settings.UseSpectraNodeAnchor;
        WindowsLocationCheck.IsChecked = settings.UseWindowsLocation;
        SyncToWindowsCheck.IsChecked = settings.SyncToWindowsLocation;
        WigleTokenBox.Text = settings.WigleToken;
        RefreshOsLocationStatusText();
        ManualLatBox.Text = settings.ManualLat == 0 ? "" : settings.ManualLat.ToString("0.00000");
        ManualLonBox.Text = settings.ManualLon == 0 ? "" : settings.ManualLon.ToString("0.00000");
        ManualAccBox.Text = settings.ManualAccuracyM.ToString("0");
        WindyKeyBox.Text = settings.WindyApiKey;
        WindyPointBox.Text = settings.WindyPointKey;
        RefreshBox.Text = settings.RefreshMinutes.ToString();
        AlertsCheck.IsChecked = settings.AlertsEnabled;
        AirQualityCheck.IsChecked = settings.AirQualityEnabled;
        NowcastCheck.IsChecked = settings.NowcastEnabled;
        NowcastMinutesBox.Text = settings.NowcastMinutes.ToString();
        ThresholdBox.Text = settings.RainThreshold.ToString();
        PlaceLabelBox.Text = settings.PlaceLabel;
        NotifyAlertsCheck.IsChecked = settings.NotifyAlerts;
        NotifyRainCheck.IsChecked = settings.NotifyRain;
        NotifyFrostCheck.IsChecked = settings.NotifyFrost;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowTaskbarWidget = TaskbarWidgetCheck.IsChecked == true;
        _settings.StartMinimizedToTray = StartMinimizedCheck.IsChecked == true;
        _settings.WidgetScrollWheelCycle = WidgetScrollWheelCheck.IsChecked == true;
        _settings.WidgetAutoCycleEnabled = WidgetAutoCycleCheck.IsChecked == true;
        if (int.TryParse(WidgetAutoCycleSecondsBox.Text, out var cycleSec))
            _settings.WidgetAutoCycleSeconds = Math.Clamp(cycleSec, 2, 120);
        var mask = 0;
        if (ViewSunCheck.IsChecked == true) mask |= 1 << WidgetViewCycle.SunHiLo;
        if (ViewSparklineCheck.IsChecked == true) mask |= 1 << WidgetViewCycle.Sparkline;
        if (ViewWindCheck.IsChecked == true) mask |= 1 << WidgetViewCycle.WindPressure;
        if (ViewLocationCheck.IsChecked == true) mask |= 1 << WidgetViewCycle.Location;
        _settings.WidgetCycleViewsMask = WidgetViewCycle.NormalizeMask(mask);
        _settings.WidgetShowEventColumn = WidgetEventColCheck.IsChecked == true;
        _settings.WidgetShowHoverSummary = WidgetHoverSummaryCheck.IsChecked == true;
        _settings.Units = UnitsCombo.SelectedIndex == 1 ? WeatherUnits.Metric : WeatherUnits.Imperial;
        _settings.Clock24 = Clock24Check.IsChecked == true;
        _settings.ForecastProvider = ProviderCombo.SelectedIndex;
        _settings.WeatherSource = Math.Clamp(SourceCombo.SelectedIndex, 0, 2);
        _settings.SpectraNodeUrl = SpectraNodeBox.Text.Trim();
        _settings.AtlasUrl = AtlasUrlBox.Text.Trim();
        _settings.AtlasKey = AtlasKeyBox.Text.Trim();
        _settings.UseManualLocation = ManualLocationCheck.IsChecked == true;
        _settings.UseSpectraNodeAnchor = AnchorCheck.IsChecked == true;
        _settings.UseWindowsLocation = WindowsLocationCheck.IsChecked == true;
        _settings.SyncToWindowsLocation = SyncToWindowsCheck.IsChecked == true;
        _settings.WigleToken = WigleTokenBox.Text.Trim();
        if (double.TryParse(ManualLatBox.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var manualLat))
            _settings.ManualLat = manualLat;
        if (double.TryParse(ManualLonBox.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var manualLon))
            _settings.ManualLon = manualLon;
        if (double.TryParse(ManualAccBox.Text, out var manualAcc))
            _settings.ManualAccuracyM = Math.Clamp(manualAcc, 1, 5000);
        _settings.WindyApiKey = WindyKeyBox.Text.Trim();
        _settings.WindyPointKey = WindyPointBox.Text.Trim();
        if (int.TryParse(RefreshBox.Text, out var refresh)) _settings.RefreshMinutes = Math.Clamp(refresh, 5, 180);
        _settings.AlertsEnabled = AlertsCheck.IsChecked == true;
        _settings.AirQualityEnabled = AirQualityCheck.IsChecked == true;
        _settings.NowcastEnabled = NowcastCheck.IsChecked == true;
        if (int.TryParse(NowcastMinutesBox.Text, out var nowcast)) _settings.NowcastMinutes = Math.Clamp(nowcast, 2, 30);
        if (int.TryParse(ThresholdBox.Text, out var threshold)) _settings.RainThreshold = Math.Clamp(threshold, 5, 45);
        _settings.PlaceLabel = PlaceLabelBox.Text.Trim();
        _settings.NotifyAlerts = NotifyAlertsCheck.IsChecked == true;
        _settings.NotifyRain = NotifyRainCheck.IsChecked == true;
        _settings.NotifyFrost = NotifyFrostCheck.IsChecked == true;
        _settings.Save();
        _saved();
        DialogResult = true;
        Close();
    }

    private void RefreshOsLocationStatusText()
    {
        var cur = WindowsOsLocationSync.GetWindowsDefaultLocation();
        if (cur is { } loc)
            OsLocStatusText.Text = $"Windows Default Location active: {loc.Lat:0.0000}, {loc.Lon:0.0000} (±{loc.ErrorRadiusM:0} m)";
        else if (WindowsOsLocationSync.IsSyncTaskInstalled())
            OsLocStatusText.Text = "Authorized — will push on next location fix.";
        else
            OsLocStatusText.Text = "Not set yet — click 'Enable / Sync Now (UAC)' once so Windows apps can use BeaconFix.";
    }

    private void AuthorizeWindowsLoc_Click(object sender, RoutedEventArgs e)
    {
        _settings.SyncToWindowsLocation = true;
        SyncToWindowsCheck.IsChecked = true;
        var st = BeaconState.ReadBest(out _);
        WindowsOsLocationSync.AuthorizeAndSyncInteractive(st);
        RefreshOsLocationStatusText();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
