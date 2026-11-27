using Windows.Devices.Geolocation;

namespace BeaconFix.Desktop;

public sealed record DeviceFix(double Lat, double Lon, double AccuracyM, string Source);

public interface ILocationProvider
{
    Task<DeviceFix?> GetAsync(CancellationToken ct);
}

/// <summary>
/// Native Windows location (Wi-Fi/cell/GPS as the OS sees them). This is the locator for a
/// Windows-only laptop: BeaconFix's daemon is not running, so without this the UI would fall
/// back to an old state file and claim a position it no longer has.
/// </summary>
public sealed class WindowsLocationProvider : ILocationProvider
{
    private static GeolocationAccessStatus _access = GeolocationAccessStatus.Unspecified;

    public async Task<DeviceFix?> GetAsync(CancellationToken ct)
    {
        try
        {
            if (_access == GeolocationAccessStatus.Unspecified)
            {
                using var accessCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                accessCts.CancelAfter(TimeSpan.FromSeconds(4));
                try { _access = await Geolocator.RequestAccessAsync().AsTask(accessCts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { Log("access prompt timed out"); return null; }
                Log($"access={_access}");
            }
            if (_access != GeolocationAccessStatus.Allowed) return null;

            var locator = new Geolocator
            {
                DesiredAccuracy = PositionAccuracy.High,
                DesiredAccuracyInMeters = 25,
                ReportInterval = 0,
            };
            using var fixCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            fixCts.CancelAfter(TimeSpan.FromSeconds(12));
            var position = await locator.GetGeopositionAsync(TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(10)).AsTask(fixCts.Token).ConfigureAwait(false);
            var coordinate = position.Coordinate;
            // Ignore PositionSource.Default and PositionSource.Obfuscated so BeaconFix never reads back
            // its own IDefaultLocation system override as an upstream input!
            if (coordinate.PositionSource is PositionSource.Default or PositionSource.Obfuscated)
            {
                Log($"ignored PositionSource={coordinate.PositionSource} (system default/obfuscated)");
                return null;
            }
            var point = coordinate.Point.Position;
            var accuracy = coordinate.Accuracy;
            if (double.IsNaN(point.Latitude) || double.IsNaN(point.Longitude)) return null;
            if (Math.Abs(point.Latitude) < 0.01 && Math.Abs(point.Longitude) < 0.01) return null;
            var srcLabel = coordinate.PositionSource switch
            {
                PositionSource.Satellite => "windows-gps",
                PositionSource.WiFi => "windows-wifi",
                PositionSource.Cellular => "windows-cell",
                PositionSource.IPAddress => "ip",
                _ => "windows-location",
            };
            Log($"fix {point.Latitude:0.00000},{point.Longitude:0.00000} ±{accuracy:0} m ({coordinate.PositionSource})");
            return new DeviceFix(point.Latitude, point.Longitude, accuracy > 0 ? accuracy : 50, srcLabel);
        }
        catch (UnauthorizedAccessException)
        {
            _access = GeolocationAccessStatus.Denied;
            Log("access denied");
            return null;
        }
        catch (Exception ex)
        {
            Log("location failed: " + ex.Message);
            return null;
        }
    }

    private static void Log(string message)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BeaconFix");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "location.log"), $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch
        {
            // Location diagnostics must never break startup.
        }
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"), $"{DateTimeOffset.Now:O} location: {message}{Environment.NewLine}");
        }
        catch { /* diagnostics */ }
    }
}

/// <summary>Location provider for tests and for machines where Windows location is disabled.</summary>
public sealed class FixedLocationProvider : ILocationProvider
{
    private readonly DeviceFix? _fix;
    public FixedLocationProvider(DeviceFix? fix) => _fix = fix;
    public Task<DeviceFix?> GetAsync(CancellationToken ct) => Task.FromResult(_fix);
}
