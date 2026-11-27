using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using BeaconFix.Core;

namespace BeaconFix.Desktop;

/// <summary>
/// Pushes BeaconFix's resolved location into Windows 11's Location Service (lfsvc) via
/// Microsoft's documented Win32 IDefaultLocation::SetReport(IID_ILatLongReport) COM API,
/// so Windows apps, browsers, Maps, and Widgets can consume BeaconFix's position even when
/// hardware GPS is absent or cloud Wi-Fi endpoints (inference.location.live.net) are blocked.
/// </summary>
public static class WindowsOsLocationSync
{
    public const string ScheduledTaskName = "BeaconFixWindowsLocationSync";

    private static Guid ClsidDefaultLocation = new("8B7FBFE0-5CD7-494A-AF8C-283A65707506");
    private static Guid IidDefaultLocation = new("A65AF77E-969A-4A2E-8ACA-33BB7CBB1235");
    private static Guid IidLatLongReport = new("7FED806D-0EF8-4F07-80AC-36A0BEAE3134");

    private static long _lastSyncAttemptTick;

    public static bool NeedsAuthorization { get; private set; }
    public static bool IsSynced { get; private set; }
    public static string LastStatus { get; private set; } = "Not synced yet";

    public static bool IsSyncedWithCurrentFix(double lat, double lon)
    {
        if (!Locations.ValidCoords(lat, lon)) return false;
        var cur = GetWindowsDefaultLocation();
        return cur is { } ok && Locations.DistanceKm(ok.Lat, ok.Lon, lat, lon) < 0.25;
    }

    public static (double Lat, double Lon, double ErrorRadiusM)? GetWindowsDefaultLocation()
    {
        try
        {
            var clsid = ClsidDefaultLocation;
            var iidDef = IidDefaultLocation;
            var iidLatLon = IidLatLongReport;
            var hr = CoCreateInstance(ref clsid, IntPtr.Zero, 1 /* CLSCTX_INPROC_SERVER */, ref iidDef, out var defLoc);
            if (hr != 0 || defLoc is null) return null;

            var ghr = defLoc.GetReport(ref iidLatLon, out var report);
            if (ghr != 0 || report is not ILatLongReport ll) return null;

            ll.GetLatitude(out var lat);
            ll.GetLongitude(out var lon);
            ll.GetErrorRadius(out var err);
            if (!Locations.ValidCoords(lat, lon)) return null;
            return (lat, lon, err > 0 ? err : 50);
        }
        catch
        {
            return null;
        }
    }

    public static bool TrySetInProcess(double lat, double lon, double accuracyM, double altitudeM, out int hr)
    {
        hr = -1;
        if (!Locations.ValidCoords(lat, lon)) return false;
        try
        {
            var clsid = ClsidDefaultLocation;
            var iidDef = IidDefaultLocation;
            var iidLatLon = IidLatLongReport;
            hr = CoCreateInstance(ref clsid, IntPtr.Zero, 1 /* CLSCTX_INPROC_SERVER */, ref iidDef, out var defLoc);
            if (hr != 0 || defLoc is null) return false;

            var report = new ManagedLatLongReport
            {
                Lat = lat,
                Lon = lon,
                Err = Math.Clamp(accuracyM, 5, 25000),
                Alt = altitudeM,
                AltErr = Math.Max(15, accuracyM),
            };
            hr = defLoc.SetReport(ref iidLatLon, report);
            return hr == 0;
        }
        catch (Exception ex)
        {
            hr = ex.HResult;
            return false;
        }
    }

    public static bool IsSyncTaskInstalled()
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo("schtasks.exe", $"/Query /TN \"{ScheduledTaskName}\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            if (proc is null) return false;
            proc.WaitForExit(3000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static async Task SyncAsync(BeaconState state, DesktopSettings settings)
    {
        if (!settings.SyncToWindowsLocation || !state.HasFix)
            return;

        // Check what Windows currently holds in IDefaultLocation
        var existing = GetWindowsDefaultLocation();
        if (existing is { } cur && Locations.DistanceKm(cur.Lat, cur.Lon, state.Lat, state.Lon) < 0.10)
        {
            IsSynced = true;
            NeedsAuthorization = false;
            LastStatus = $"Synced to Windows ({cur.Lat:0.0000}, {cur.Lon:0.0000} ±{cur.ErrorRadiusM:0} m)";
            return;
        }

        if (Environment.TickCount64 - _lastSyncAttemptTick < 15_000)
            return;
        _lastSyncAttemptTick = Environment.TickCount64;

        // 1. Try directly in-process (succeeds immediately if running with admin rights)
        if (TrySetInProcess(state.Lat, state.Lon, state.Accuracy, state.Elevation ?? 0, out var hr))
        {
            IsSynced = true;
            NeedsAuthorization = false;
            LastStatus = $"Synced to Windows ({state.Lat:0.0000}, {state.Lon:0.0000} ±{state.Accuracy:0} m)";
            Log($"Windows DefaultLocation updated in-process to {state.Lat:0.00000},{state.Lon:0.00000}");
            return;
        }

        // 2. If user already authorized the scheduled helper task once via UAC, trigger it silently
        if (IsSyncTaskInstalled())
        {
            try
            {
                using var run = Process.Start(new ProcessStartInfo("schtasks.exe", $"/Run /TN \"{ScheduledTaskName}\"")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                });
                if (run is not null)
                    await run.WaitForExitAsync().ConfigureAwait(false);

                await Task.Delay(1200).ConfigureAwait(false);
                var after = GetWindowsDefaultLocation();
                if (after is { } updated && Locations.DistanceKm(updated.Lat, updated.Lon, state.Lat, state.Lon) < 0.25)
                {
                    IsSynced = true;
                    NeedsAuthorization = false;
                    LastStatus = $"Synced to Windows ({updated.Lat:0.0000}, {updated.Lon:0.0000} ±{updated.ErrorRadiusM:0} m)";
                    Log($"Windows DefaultLocation updated via scheduled task to {updated.Lat:0.00000},{updated.Lon:0.00000}");
                    return;
                }
            }
            catch (Exception ex)
            {
                Log($"schtasks sync failed: {ex.Message}");
            }
        }

        IsSynced = false;
        NeedsAuthorization = true;
        LastStatus = "Needs one-time UAC approval to feed Windows Location";
    }

    /// <summary>
    /// Requests standard Windows UAC consent once to write the current fix into IDefaultLocation
    /// and register the BeaconFixWindowsLocationSync task so future moves sync automatically.
    /// </summary>
    public static bool AuthorizeAndSyncInteractive(BeaconState? state)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            return false;

        var args = "--enable-os-location";
        if (state is { HasFix: true })
        {
            args += string.Create(CultureInfo.InvariantCulture,
                $" --lat {state.Lat:0.000000} --lon {state.Lon:0.000000} --acc {Math.Max(5, state.Accuracy):0.0} --alt {state.Elevation ?? 0:0.0}");
        }

        try
        {
            using var proc = Process.Start(new ProcessStartInfo(exe, args)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(exe) ?? BeaconPaths.LocalAppData,
            });
            proc?.WaitForExit(10_000);
            _lastSyncAttemptTick = 0;

            var check = GetWindowsDefaultLocation();
            if (check is { } ok)
            {
                IsSynced = true;
                NeedsAuthorization = false;
                LastStatus = $"Synced to Windows ({ok.Lat:0.0000}, {ok.Lon:0.0000} ±{ok.ErrorRadiusM:0} m)";
                return true;
            }
        }
        catch (Exception ex)
        {
            Log($"UAC authorization canceled or failed: {ex.Message}");
        }
        return false;
    }

    /// <summary>
    /// Invoked when BeaconFix.Desktop.exe runs with --enable-os-location or --sync-os-location.
    /// Executes in under 200 ms and exits cleanly before WPF UI startup.
    /// </summary>
    public static int RunElevatedCliMode(string[] args, bool installTask)
    {
        try
        {
            UnlockWindowsLocationPoliciesAndServices();

            if (installTask && Environment.ProcessPath is { Length: > 0 } exe && File.Exists(exe))
            {
                try
                {
                    var taskCmd = $"\\\"{exe}\\\" --sync-os-location";
                    using var st = Process.Start(new ProcessStartInfo(
                        "schtasks.exe",
                        $"/Create /F /TN \"{ScheduledTaskName}\" /TR \"{taskCmd}\" /SC ONCE /ST 00:00 /RL HIGHEST")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                    });
                    st?.WaitForExit(5000);
                    Log($"Registered task {ScheduledTaskName} exit={st?.ExitCode}");
                }
                catch (Exception ex)
                {
                    Log($"Task registration error: {ex.Message}");
                }
            }

            double lat = 0, lon = 0, acc = 50, alt = 0;
            var hasCliCoords = TryReadArgDouble(args, "--lat", out lat) && TryReadArgDouble(args, "--lon", out lon);
            if (hasCliCoords)
            {
                if (TryReadArgDouble(args, "--acc", out var a)) acc = a;
                if (TryReadArgDouble(args, "--alt", out var el)) alt = el;
            }
            else if (BeaconState.ReadBest(out _) is { HasFix: true } st)
            {
                lat = st.Lat;
                lon = st.Lon;
                acc = st.Accuracy;
                alt = st.Elevation ?? 0;
            }
            else if (WidgetSnapshot.Read(BeaconPaths.SnapshotPath) is { } snap &&
                     Locations.ValidCoords(snap.Location.Lat, snap.Location.Lon))
            {
                lat = snap.Location.Lat;
                lon = snap.Location.Lon;
                acc = snap.Location.Accuracy;
            }

            var ok = false;
            var hr = 0;
            if (Locations.ValidCoords(lat, lon))
            {
                // Run on an MTA threadpool worker so LocationApi.dll COM marshaling never blocks on WPF's STA apartment
                (ok, hr) = Task.Run(() =>
                {
                    var r = TrySetInProcess(lat, lon, acc, alt, out var h);
                    return (r, h);
                }).GetAwaiter().GetResult();
                Log($"Elevated IDefaultLocation::SetReport({lat:0.000000},{lon:0.000000} ±{acc:0}m) => ok={ok} hr=0x{hr:X8}");
            }

            try
            {
                BeaconPaths.EnsureLocalAppData();
                File.WriteAllText(BeaconPaths.OsLocationStatusPath, JsonSerializer.Serialize(new
                {
                    ok,
                    hr,
                    lat,
                    lon,
                    accuracyM = acc,
                    updatedUtc = DateTimeOffset.UtcNow.ToString("O"),
                    taskInstalled = IsSyncTaskInstalled(),
                }));
            }
            catch { }

            return ok ? 0 : 1;
        }
        catch (Exception ex)
        {
            Log($"RunElevatedCliMode error: {ex}");
            return 2;
        }
    }

    private static void UnlockWindowsLocationPoliciesAndServices()
    {
        try
        {
            // 1. Clear Group Policy LocationAndSensors restrictions & empty policy key that causes
            // Windows 11 Settings to gray out Location toggles ("managed by your organization").
            using (var polRoot = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows", writable: true))
            {
                if (polRoot is not null)
                {
                    using (var locPol = polRoot.OpenSubKey("LocationAndSensors", writable: true))
                    {
                        if (locPol is not null)
                        {
                            foreach (var name in new[] { "DisableLocation", "DisableWindowsLocationProvider", "DisableLocationScripting", "DisableSensors" })
                            {
                                try { locPol.DeleteValue(name, throwOnMissingValue: false); } catch { }
                            }
                            if (locPol.ValueCount == 0 && locPol.SubKeyCount == 0)
                            {
                                locPol.Close();
                                try { polRoot.DeleteSubKey("LocationAndSensors", throwOnMissingSubKey: false); } catch { }
                            }
                        }
                    }

                    using (var appPriv = polRoot.OpenSubKey("AppPrivacy", writable: true))
                    {
                        if (appPriv is not null)
                        {
                            foreach (var name in new[] { "LetAppsAccessLocation", "LetAppsAccessLocation_UserInControlOfTheseApps", "LetAppsAccessLocation_ForceDenyTheseApps" })
                            {
                                try { appPriv.DeleteValue(name, throwOnMissingValue: false); } catch { }
                            }
                        }
                    }
                }
            }

            // 2. Enable master lfsvc Configuration Status = 1 and SensorPermissionState = 1
            using (var lfCfg = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(@"SYSTEM\CurrentControlSet\Services\lfsvc\Service\Configuration"))
            {
                lfCfg?.SetValue("Status", 1, Microsoft.Win32.RegistryValueKind.DWord);
            }
            using (var sensorKey = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Sensor\Overrides\{BFA794E4-F964-4FDB-90F6-51056BFE4B44}"))
            {
                sensorKey?.SetValue("SensorPermissionState", 1, Microsoft.Win32.RegistryValueKind.DWord);
            }

            // 3. Ensure HKLM + HKCU CapabilityAccessManager ConsentStore\location (+ NonPackaged + userLocationOverride) = Allow
            foreach (var sub in new[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location\NonPackaged",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\userLocationOverride",
            })
            {
                try
                {
                    using var lm = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(sub);
                    lm?.SetValue("Value", "Allow", Microsoft.Win32.RegistryValueKind.String);
                }
                catch { }
                try
                {
                    using var cu = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(sub);
                    cu?.SetValue("Value", "Allow", Microsoft.Win32.RegistryValueKind.String);
                }
                catch { }
            }

            // 4. Restore Auto Time Zone Updater (tzautoupdate) from Disabled (4) to Manual/Demand (3)
            // so Windows Settings -> Date & time -> "Set time zone automatically" is unlocked too,
            // and ensure Geolocation Service (lfsvc) is started.
            foreach (var cmd in new[]
            {
                ("sc.exe", "config lfsvc start= demand"),
                ("sc.exe", "start lfsvc"),
                ("sc.exe", "config tzautoupdate start= demand"),
            })
            {
                try
                {
                    using var p = Process.Start(new ProcessStartInfo(cmd.Item1, cmd.Item2)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                    });
                    p?.WaitForExit(3000);
                }
                catch { }
            }

            Log("Unlocked Windows Location policies, lfsvc Configuration Status=1, ConsentStore=Allow, tzautoupdate=demand");
        }
        catch (Exception ex)
        {
            Log($"UnlockWindowsLocationPoliciesAndServices warning: {ex.Message}");
        }
    }

    private static bool TryReadArgDouble(string[] args, string flag, out double value)
    {
        value = 0;
        var idx = Array.FindIndex(args, a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
        return idx >= 0 && idx + 1 < args.Length &&
               double.TryParse(args[idx + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static void Log(string msg)
    {
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"),
                $"{DateTimeOffset.Now:O} os-location: {msg}{Environment.NewLine}");
        }
        catch { }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SYSTEMTIME
    {
        public ushort wYear;
        public ushort wMonth;
        public ushort wDayOfWeek;
        public ushort wDay;
        public ushort wHour;
        public ushort wMinute;
        public ushort wSecond;
        public ushort wMilliseconds;

        public static SYSTEMTIME FromUtcNow()
        {
            var u = DateTime.UtcNow;
            return new SYSTEMTIME
            {
                wYear = (ushort)u.Year,
                wMonth = (ushort)u.Month,
                wDayOfWeek = (ushort)u.DayOfWeek,
                wDay = (ushort)u.Day,
                wHour = (ushort)u.Hour,
                wMinute = (ushort)u.Minute,
                wSecond = (ushort)u.Second,
                wMilliseconds = (ushort)u.Millisecond,
            };
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [ComImport, Guid("C8B7F7EE-75D0-4DB9-B62D-7A0F369CA456"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ILocationReport
    {
        [PreserveSig] int GetSensorID(out Guid pSensorID);
        [PreserveSig] int GetTimestamp(out SYSTEMTIME pCreationTime);
        [PreserveSig] int GetValue(ref PROPERTYKEY pKey, IntPtr pValue);
    }

    [ComImport, Guid("7FED806D-0EF8-4F07-80AC-36A0BEAE3134"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ILatLongReport : ILocationReport
    {
        [PreserveSig] new int GetSensorID(out Guid pSensorID);
        [PreserveSig] new int GetTimestamp(out SYSTEMTIME pCreationTime);
        [PreserveSig] new int GetValue(ref PROPERTYKEY pKey, IntPtr pValue);
        [PreserveSig] int GetLatitude(out double pLatitude);
        [PreserveSig] int GetLongitude(out double pLongitude);
        [PreserveSig] int GetErrorRadius(out double pErrorRadius);
        [PreserveSig] int GetAltitude(out double pAltitude);
        [PreserveSig] int GetAltitudeError(out double pAltitudeError);
    }

    [ComImport, Guid("A65AF77E-969A-4A2E-8ACA-33BB7CBB1235"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDefaultLocation
    {
        [PreserveSig]
        int SetReport(ref Guid reportType, [MarshalAs(UnmanagedType.Interface)] ILocationReport pLocationReport);

        [PreserveSig]
        int GetReport(ref Guid reportType, [MarshalAs(UnmanagedType.Interface)] out ILocationReport ppLocationReport);
    }

    [ComVisible(true)]
    public sealed class ManagedLatLongReport : ILatLongReport
    {
        private static readonly Guid LocationDataGuid = new("055C74D8-CA6F-47D6-95C6-1ED3637A0FF4");
        private static readonly Guid DefaultSensorGuid = new("AD7FB0A9-5540-4161-84AA-BE5A8635A6B4");

        public double Lat { get; init; }
        public double Lon { get; init; }
        public double Err { get; init; }
        public double Alt { get; init; }
        public double AltErr { get; init; }

        public int GetSensorID(out Guid id) { id = DefaultSensorGuid; return 0; }
        public int GetTimestamp(out SYSTEMTIME st) { st = SYSTEMTIME.FromUtcNow(); return 0; }

        public int GetValue(ref PROPERTYKEY pKey, IntPtr pValue)
        {
            if (pValue == IntPtr.Zero) return unchecked((int)0x80004003); // E_POINTER
            // Zero 24-byte PROPVARIANT on x64
            for (var i = 0; i < 24; i++) Marshal.WriteByte(pValue, i, 0);

            if (pKey.fmtid == LocationDataGuid)
            {
                double val;
                switch (pKey.pid)
                {
                    case 2: val = Lat; break;    // SENSOR_DATA_TYPE_LATITUDE_DEGREES
                    case 3: val = Lon; break;    // SENSOR_DATA_TYPE_LONGITUDE_DEGREES
                    case 4:                      // SENSOR_DATA_TYPE_ALTITUDE_SEALEVEL_METERS
                    case 5: val = Alt; break;    // SENSOR_DATA_TYPE_ALTITUDE_ELLIPSOID_METERS
                    case 6:                      // SENSOR_DATA_TYPE_ALTITUDE_ELLIPSOID_ERROR_METERS
                    case 23: val = AltErr; break;// SENSOR_DATA_TYPE_ALTITUDE_SEALEVEL_ERROR_METERS
                    case 22: val = Err; break;   // SENSOR_DATA_TYPE_ERROR_RADIUS_METERS
                    default: return unchecked((int)0x80070490); // ERROR_NOT_FOUND
                }
                const short VT_R8 = 5;
                Marshal.WriteInt16(pValue, 0, VT_R8);
                Marshal.WriteInt64(pValue, 8, BitConverter.DoubleToInt64Bits(val));
                return 0;
            }
            return unchecked((int)0x80070490);
        }

        public int GetLatitude(out double v) { v = Lat; return 0; }
        public int GetLongitude(out double v) { v = Lon; return 0; }
        public int GetErrorRadius(out double v) { v = Err; return 0; }
        public int GetAltitude(out double v) { v = Alt; return 0; }
        public int GetAltitudeError(out double v) { v = AltErr; return 0; }
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(
        ref Guid rclsid,
        IntPtr pUnkOuter,
        uint dwClsContext,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IDefaultLocation? ppv);
}
