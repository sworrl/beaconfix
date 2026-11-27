namespace BeaconFix.Core;

/// <summary>Every path the Windows apps share. All state is JSON on disk so the desktop app,
/// the tray and the Widgets-board provider stay decoupled.</summary>
public static class BeaconPaths
{
    public const string AppFolderName = "BeaconFix";

    public static string LocalAppData =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppFolderName);

    public static string SnapshotPath =>
        Environment.GetEnvironmentVariable("BEACONFIX_SNAPSHOT") is { Length: > 0 } custom
            ? custom
            : Path.Combine(LocalAppData, "widget.json");
    public static string SnapshotStampPath => SnapshotPath + ".stamp";
    public static string SettingsPath =>
        Environment.GetEnvironmentVariable("BEACONFIX_SETTINGS") is { Length: > 0 } custom
            ? custom
            : Path.Combine(LocalAppData, "settings.json");
    public static string CommandPath => Path.Combine(LocalAppData, "cmd.txt");
    public static string LiveStatePath => Path.Combine(LocalAppData, "live-state.json");
    public static string ApCachePath => Path.Combine(LocalAppData, "ap-cache.json");
    public static string SiteAnchorsPath => Path.Combine(LocalAppData, "site-anchors.json");
    public static string GeocodeCachePath => Path.Combine(LocalAppData, "geocode-cache.json");
    public static string OsLocationStatusPath => Path.Combine(LocalAppData, "os-location.json");
    public static string CacheDirectory => Path.Combine(LocalAppData, "cache");
    public static string LogPath => Path.Combine(LocalAppData, "desktop.log");

    public static IReadOnlyList<string> StateCandidates()
    {
        var candidates = new List<string>();
        void Add(string? path)
        {
            if (!string.IsNullOrWhiteSpace(path) && !candidates.Contains(path, StringComparer.OrdinalIgnoreCase))
                candidates.Add(path);
        }

        Add(Environment.GetEnvironmentVariable("BEACONFIX_STATE"));
        Add(LiveStatePath);
        Add(@"L:\tmp\beaconfix-live-state.json");
        Add(@"L:\home\reaver\.local\state\beaconfix\state.json");
        Add(Path.Combine(LocalAppData, "state.json"));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state", "beaconfix", "state.json"));
        Add(Path.Combine(AppContext.BaseDirectory, "state.json"));
        Add(Path.Combine(Directory.GetCurrentDirectory(), "state.json"));
        return candidates;
    }

    public static IReadOnlyList<string> CommandCandidates()
    {
        var candidates = new List<string>();
        void Add(string? path)
        {
            if (!string.IsNullOrWhiteSpace(path) && !candidates.Contains(path, StringComparer.OrdinalIgnoreCase))
                candidates.Add(path);
        }
        Add(Environment.GetEnvironmentVariable("BEACONFIX_CMD"));
        Add(@"L:\tmp\beaconfix-cmd.txt");
        Add(CommandPath);
        return candidates;
    }

    public static string EnsureLocalAppData()
    {
        Directory.CreateDirectory(LocalAppData);
        return LocalAppData;
    }
}
