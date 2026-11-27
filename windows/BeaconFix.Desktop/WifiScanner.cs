using System.Diagnostics;
using System.Runtime.InteropServices;
using BeaconFix.Core;

namespace BeaconFix.Desktop;

/// <summary>Triggers a real Windows 802.11 scan through wlanapi, then asks netsh for the BSSID
/// table so a WSL/daemon BeaconFix can ingest it. The desktop never guesses a position itself.</summary>
public static class WifiScanner
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Guid
    {
        public uint Data1;
        public ushort Data2;
        public ushort Data3;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public byte[] Data4;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanInterfaceInfo
    {
        public Guid InterfaceGuid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
        public uint State;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanInterfaceInfoList
    {
        public uint NumberOfItems;
        public uint Index;
        public WlanInterfaceInfo InterfaceInfo;
    }

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr handle);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr interfaceList);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanScan(IntPtr handle, ref Guid interfaceGuid, IntPtr ssid, IntPtr ieData, IntPtr reserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanFreeMemory(IntPtr memory);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr handle, IntPtr reserved);

    public static int TriggerScan()
        => ScanAccessPoints(triggerHardwareScan: true).Count;

    public static List<AccessPoint> ScanAccessPoints(bool triggerHardwareScan = true)
    {
        if (triggerHardwareScan)
        {
            try
            {
                if (WlanOpenHandle(2, IntPtr.Zero, out _, out var handle) == 0)
                {
                    try
                    {
                        if (WlanEnumInterfaces(handle, IntPtr.Zero, out var listPtr) == 0 && listPtr != IntPtr.Zero)
                        {
                            try
                            {
                                var list = Marshal.PtrToStructure<WlanInterfaceInfoList>(listPtr);
                                if (list.NumberOfItems > 0)
                                {
                                    var guid = list.InterfaceInfo.InterfaceGuid;
                                    _ = WlanScan(handle, ref guid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                                }
                            }
                            finally
                            {
                                WlanFreeMemory(listPtr);
                            }
                        }
                    }
                    finally
                    {
                        WlanCloseHandle(handle, IntPtr.Zero);
                    }
                }
            }
            catch
            {
                // wlanapi is optional (Wi-Fi may be disabled); netsh below still runs.
            }

            Thread.Sleep(1800);
        }

        try
        {
            var start = new ProcessStartInfo("netsh.exe", "wlan show networks mode=bssid")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using var process = Process.Start(start);
            if (process is not null)
            {
                var output = process.StandardOutput.ReadToEnd();
                process.WaitForExit(5000);
                if (output.Contains("BSSID", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var path in NetshCandidates())
                    {
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                            File.WriteAllText(path, output);
                            break;
                        }
                        catch
                        {
                            // Try the next writable location.
                        }
                    }
                    return WifiLocator.ParseNetshBssids(output);
                }
            }
        }
        catch
        {
            // Fall back to any recent cached netsh dump below.
        }

        try
        {
            var cachedPath = Path.Combine(BeaconPaths.LocalAppData, "netsh-bssid.txt");
            if (File.Exists(cachedPath) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cachedPath) < TimeSpan.FromMinutes(15))
                return WifiLocator.ParseNetshBssids(File.ReadAllText(cachedPath));
        }
        catch { }

        return [];
    }

    /// <summary>Read the currently associated BSSID without triggering a scan. This is a cheap
    /// state query (not a Wi-Fi scan), so it does not raise the location-in-use icon. Used to
    /// notice that we roamed to another AP / moved.</summary>
    public static string GetConnectedBssid()
    {
        try
        {
            var start = new ProcessStartInfo("netsh.exe", "wlan show interfaces")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using var process = Process.Start(start);
            if (process is null) return "";
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(3000);

            var state = "";
            var bssid = "";
            foreach (var raw in output.Split('\n'))
            {
                var line = raw.Trim();
                var idx = line.IndexOf(':');
                if (idx < 0) continue;
                var key = line[..idx].Trim();
                var value = line[(idx + 1)..].Trim();
                if (key.Equals("State", StringComparison.OrdinalIgnoreCase)) state = value;
                else if (key.Equals("BSSID", StringComparison.OrdinalIgnoreCase)) bssid = value;
            }

            if (bssid.Length == 0) return "";
            if (state.Length > 0 && !state.Equals("connected", StringComparison.OrdinalIgnoreCase)) return "";
            return bssid;
        }
        catch
        {
            return "";
        }
    }

    private static IEnumerable<string> NetshCandidates()
    {
        var env = Environment.GetEnvironmentVariable("BEACONFIX_NETSH");
        if (!string.IsNullOrWhiteSpace(env)) yield return env;
        yield return @"L:\tmp\wsl-netsh-bssid.txt";
        yield return Path.Combine(BeaconPaths.LocalAppData, "netsh-bssid.txt");
    }

    public static void SendCommand(string command)
    {
        foreach (var path in BeaconPaths.CommandCandidates())
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, command);
                return;
            }
            catch
            {
                // Try the next command channel.
            }
        }
    }
}

