using System.Text.Json;

namespace BeaconFix.Core;

public sealed class DesktopSettings
{
    public int Units { get; set; } = WeatherUnits.Imperial;
    public int WindUnit { get; set; }
    public bool Clock24 { get; set; }
    public int ForecastProvider { get; set; }
    public string WindyApiKey { get; set; } = "";
    public string WindyPointKey { get; set; } = "";
    public bool AirQualityEnabled { get; set; } = true;
    public bool AlertsEnabled { get; set; } = true;
    public int AlertsMinSeverity { get; set; }
    public bool NotifyAlerts { get; set; } = true;
    public bool NotifyRain { get; set; } = true;
    public bool NotifyFrost { get; set; } = true;
    public bool NowcastEnabled { get; set; } = true;
    public int NowcastMinutes { get; set; } = 5;
    public int NowcastZoom { get; set; } = 7;
    public int RainThreshold { get; set; } = 20;
    public int ArrowDensity { get; set; } = 1;
    public int RefreshMinutes { get; set; } = 20;
    public string PlaceLabel { get; set; } = "";
    public string MapLayer { get; set; } = "2";
    public string AtlasUrl { get; set; } = "";
    public string AtlasKey { get; set; } = "";
    public string SpectraNodeUrl { get; set; } = "";
    public List<string> HomeSsids { get; set; } = [];
    public int WeatherSource { get; set; } // 0 auto, 1 online only, 2 NOAA Weather Radio only
    public bool UseManualLocation { get; set; }
    public double ManualLat { get; set; }
    public double ManualLon { get; set; }
    public double ManualAccuracyM { get; set; } = 10;
    public bool UseWindowsLocation { get; set; } = true;
    public bool SyncToWindowsLocation { get; set; } = true;
    public string WigleToken { get; set; } = "";
    public string GoogleGeolocationKey { get; set; } = "";
    public bool UseSpectraNodeAnchor { get; set; } = true;
    public bool AutoLocate { get; set; } = true;
    public int AutoLocateMinutes { get; set; } = 5;
    // Wi-Fi scanning is event-driven by default: startup, network change, power resume, or
    // roaming (connected BSSID change). Wardriving is the only fixed-rate mode.
    public bool WardrivingEnabled { get; set; }
    public int WardrivingSeconds { get; set; } = 30;
    // How often to cheaply read the *connected* BSSID (no scan) to detect roaming to a
    // different AP. 0 (default) disables it; movement is otherwise detected by network-change
    // events and power resume.
    public int MovementCheckSeconds { get; set; }
    public bool ShowTaskbarWidget { get; set; } = true;
    public bool StartMinimizedToTray { get; set; }
    public bool WidgetScrollWheelCycle { get; set; } = true;
    public bool WidgetAutoCycleEnabled { get; set; }
    public int WidgetAutoCycleSeconds { get; set; } = 8;
    // Bitmask of views in the taskbar widget right-column deck:
    // 1 = Hi/Lo & Sun, 2 = 8h Sparkline, 4 = Wind & Pressure, 8 = Location & Fix
    public int WidgetCycleViewsMask { get; set; } = WidgetViewCycle.AllMask;
    public bool WidgetShowEventColumn { get; set; } = true;
    public bool WidgetShowHoverSummary { get; set; } = true;
    public Dictionary<string, long> NotifiedAlerts { get; set; } = [];
    public long LastRainNotify { get; set; }
    public string LastFrostNotify { get; set; } = "";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static DesktopSettings Load(string? path = null)
    {
        path ??= BeaconPaths.SettingsPath;
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<DesktopSettings>(File.ReadAllText(path), Options) ?? new DesktopSettings();
        }
        catch
        {
            // Fall back to defaults; a corrupt settings file must never stop the app.
        }
        return new DesktopSettings();
    }

    public void Save(string? path = null)
    {
        path ??= BeaconPaths.SettingsPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
        File.Move(temp, path, true);
    }
}

/// <summary>View index and bitmask helper for the taskbar widget right-column cycle deck.</summary>
public static class WidgetViewCycle
{
    public const int SunHiLo = 0;
    public const int Sparkline = 1;
    public const int WindPressure = 2;
    public const int Location = 3;
    public const int ViewCount = 4;
    public const int AllMask = (1 << ViewCount) - 1;

    public static int NormalizeMask(int mask)
    {
        var masked = mask & AllMask;
        return masked == 0 ? 1 : masked;
    }

    public static int CountEnabled(int mask)
    {
        var norm = NormalizeMask(mask);
        var count = 0;
        for (var i = 0; i < ViewCount; i++)
        {
            if ((norm & (1 << i)) != 0) count++;
        }
        return count;
    }

    public static int EnsureEnabled(int currentView, int mask)
    {
        var norm = NormalizeMask(mask);
        if (currentView is >= 0 and < ViewCount && (norm & (1 << currentView)) != 0)
            return currentView;
        for (var i = 0; i < ViewCount; i++)
        {
            if ((norm & (1 << i)) != 0) return i;
        }
        return SunHiLo;
    }

    public static int Step(int currentView, int mask, int delta)
    {
        var norm = NormalizeMask(mask);
        var validCur = EnsureEnabled(currentView, norm);
        if (CountEnabled(norm) <= 1) return validCur;

        var dir = delta < 0 ? -1 : 1;
        for (var offset = 1; offset <= ViewCount; offset++)
        {
            var candidate = ((validCur + dir * offset) % ViewCount + ViewCount) % ViewCount;
            if ((norm & (1 << candidate)) != 0)
                return candidate;
        }
        return validCur;
    }
}

