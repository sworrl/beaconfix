using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BeaconFix.Core;

public sealed class CachedApEntry
{
    public string Bssid { get; set; } = "";
    public string Ssid { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }
    public double AccuracyM { get; set; } = 60;
    public string Source { get; set; } = "";
    public long UpdatedUnixMs { get; set; }
}

public sealed class SiteAnchorEntry
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }
    public double AccuracyM { get; set; } = 15;
    public List<string> Bssids { get; set; } = [];
    public long CreatedUnixMs { get; set; }
}

public sealed class GeocodeCacheEntry
{
    public string Place { get; set; } = "";
    public string City { get; set; } = "";
    public string Region { get; set; } = "";
    public string Country { get; set; } = "";
    public long UpdatedUnixMs { get; set; }
}

/// <summary>
/// Native Windows C# port of BeaconFix's multi-tier Wi-Fi + site-anchor + IP positioning
/// pipeline (src/locator.cpp), so a Windows laptop locates itself directly from live 802.11
/// BSSID scans without requiring a Linux/WSL daemon or a home LAN mount.
/// </summary>
public static class WifiLocator
{
    private const string UserAgent = "BeaconFix/3.13 (Windows 11; +https://github.com/sworrl/beaconfix)";
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly SemaphoreSlim GeocodeGate = new(1, 1);
    private static long _lastNominatimMs;
    private static DateTimeOffset _wigleCoolUntil = DateTimeOffset.MinValue;

    private static readonly Regex SsidRegex = new(@"^SSID\s+\d+\s*:\s*(.*)$", RegexOptions.Compiled);
    private static readonly Regex AuthRegex = new(@"^\s+Authentication\s*:\s*(.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex BssidRegex = new(@"^\s+BSSID\s+\d+\s*:\s*([0-9a-fA-F:]{17})\b", RegexOptions.Compiled);
    private static readonly Regex SignalRegex = new(@"^\s+Signal\s*:\s*(\d+)%", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex BandRegex = new(@"^\s+Band\s*:\s*(.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ChannelRegex = new(@"^\s+Channel\s*:\s*(\d+)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            ConnectTimeout = TimeSpan.FromSeconds(4),
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
    }

    public static int ChannelToFrequencyMHz(int ch, string? bandText = null)
    {
        if (ch <= 0) return 0;
        if (!string.IsNullOrEmpty(bandText))
        {
            if (bandText.Contains("6 GHz", StringComparison.OrdinalIgnoreCase))
                return 5950 + ch * 5;
            if (bandText.Contains("5 GHz", StringComparison.OrdinalIgnoreCase))
                return 5000 + ch * 5;
            if (bandText.Contains("2.4 GHz", StringComparison.OrdinalIgnoreCase))
                return ch == 14 ? 2484 : 2407 + ch * 5;
        }
        if (ch == 14) return 2484;
        if (ch is >= 1 and <= 13) return 2407 + ch * 5;
        if (ch is >= 32 and <= 177) return 5000 + ch * 5;
        if (ch > 177) return 5950 + ch * 5;
        return 0;
    }

    public static List<AccessPoint> ParseNetshBssids(string netshOutput)
    {
        var byBssid = new Dictionary<string, (AccessPoint Ap, int Freq)>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(netshOutput)) return [];

        var curSsid = "";
        var curAuth = "";
        AccessPoint? curAp = null;
        var curBand = "";
        var curFreq = 0;

        void Flush()
        {
            if (curAp is null || string.IsNullOrEmpty(curAp.Bssid)) return;
            if (curFreq == 0 && curAp.Ch > 0)
                curFreq = ChannelToFrequencyMHz(curAp.Ch, curBand);
            if (!byBssid.TryGetValue(curAp.Bssid, out var existing) || curAp.Dbm > existing.Ap.Dbm)
                byBssid[curAp.Bssid] = (curAp, curFreq);
            curAp = null;
            curBand = "";
            curFreq = 0;
        }

        foreach (var raw in netshOutput.Replace("\r", "").Split('\n'))
        {
            var mSsid = SsidRegex.Match(raw);
            if (mSsid.Success)
            {
                Flush();
                curSsid = mSsid.Groups[1].Value.Trim();
                curAuth = "";
                continue;
            }

            var mAuth = AuthRegex.Match(raw);
            if (mAuth.Success)
            {
                curAuth = mAuth.Groups[1].Value.Trim().ToLowerInvariant();
                continue;
            }

            var mBssid = BssidRegex.Match(raw);
            if (mBssid.Success)
            {
                Flush();
                var sec = (curAuth.Contains("wpa3") || curAuth.Contains("owe")) ? "wpa3"
                    : curAuth.Contains("open") ? "open"
                    : "wpa2";
                curAp = new AccessPoint
                {
                    Bssid = NormalizeMacUpper(mBssid.Groups[1].Value),
                    Ssid = curSsid,
                    Security = sec,
                    Dbm = -75,
                };
                continue;
            }

            if (curAp is null) continue;

            var mSig = SignalRegex.Match(raw);
            if (mSig.Success && int.TryParse(mSig.Groups[1].Value, out var pct))
            {
                pct = Math.Clamp(pct, 0, 100);
                curAp.Dbm = Math.Round(-40.0 - (100 - pct) * 60.0 / 100.0, 1);
                continue;
            }

            var mBand = BandRegex.Match(raw);
            if (mBand.Success)
            {
                curBand = mBand.Groups[1].Value.Trim();
                if (curAp.Ch > 0)
                    curFreq = ChannelToFrequencyMHz(curAp.Ch, curBand);
                continue;
            }

            var mCh = ChannelRegex.Match(raw);
            if (mCh.Success && int.TryParse(mCh.Groups[1].Value, out var ch))
            {
                curAp.Ch = ch;
                curFreq = ChannelToFrequencyMHz(ch, curBand);
            }
        }
        Flush();

        return byBssid.Values
            .OrderByDescending(v => v.Ap.Dbm)
            .Select(v => v.Ap)
            .ToList();
    }

    public static bool IsMobileOrOptOut(AccessPoint ap, IReadOnlyCollection<string>? homeSsids = null)
    {
        if (ap.Home) return true;
        var ssid = ap.Ssid ?? "";
        if (ssid.Length == 0) return false;
        if (homeSsids is { Count: > 0 } &&
            homeSsids.Any(h => !string.IsNullOrWhiteSpace(h) && ssid.Equals(h.Trim(), StringComparison.OrdinalIgnoreCase)))
            return true;
        if (ssid.EndsWith("_nomap", StringComparison.OrdinalIgnoreCase) ||
            ssid.Contains("_optout", StringComparison.OrdinalIgnoreCase))
            return true;

        return ssid.Contains("iPhone", StringComparison.OrdinalIgnoreCase) ||
               ssid.Contains("AndroidAP", StringComparison.OrdinalIgnoreCase) ||
               ssid.Contains("Galaxy ", StringComparison.OrdinalIgnoreCase) ||
               ssid.Contains("Pixel ", StringComparison.OrdinalIgnoreCase) ||
               ssid.StartsWith("Starlink", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsLocallyAdministeredMac(string bssid)
    {
        if (bssid.Length < 2) return false;
        return byte.TryParse(bssid.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b0) &&
               (b0 & 0x02) != 0;
    }

    /// <summary>
    /// Checks whether two AP scans share at least one stationary BSSID (or 5-octet radio base MAC).
    /// When liveAps is non-empty and HasBssidOverlap is false, the laptop has physically moved away
    /// from the site where cachedAps was recorded.
    /// </summary>
    public static bool HasBssidOverlap(IReadOnlyList<AccessPoint> liveAps, IReadOnlyList<AccessPoint> cachedAps)
    {
        if (liveAps.Count == 0 || cachedAps.Count == 0) return false;

        var cachedExact = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cachedPrefix5 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var ap in cachedAps)
        {
            if (IsMobileOrOptOut(ap) || string.IsNullOrWhiteSpace(ap.Bssid)) continue;
            var mac = NormalizeMacUpper(ap.Bssid);
            cachedExact.Add(mac);
            if (mac.Length >= 14) cachedPrefix5.Add(mac[..14]);
        }

        foreach (var ap in liveAps)
        {
            if (IsMobileOrOptOut(ap) || string.IsNullOrWhiteSpace(ap.Bssid)) continue;
            var mac = NormalizeMacUpper(ap.Bssid);
            if (cachedExact.Contains(mac)) return true;
            if (mac.Length >= 14 && cachedPrefix5.Contains(mac[..14])) return true;
        }
        return false;
    }

    public static void SaveSiteAnchor(double lat, double lon, double accuracyM, string label, IReadOnlyList<AccessPoint> liveAps)
    {
        if (!Locations.ValidCoords(lat, lon)) return;
        var bssids = liveAps
            .Where(a => !IsMobileOrOptOut(a) && !string.IsNullOrWhiteSpace(a.Bssid))
            .Select(a => NormalizeMacUpper(a.Bssid))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (bssids.Count == 0) return;

        var anchors = LoadSiteAnchors();
        // Replace any existing anchor within 150 m
        anchors.RemoveAll(a => Locations.DistanceKm(lat, lon, a.Lat, a.Lon) < 0.15);
        anchors.Add(new SiteAnchorEntry
        {
            Id = Guid.NewGuid().ToString("N")[..12],
            Label = label,
            Lat = lat,
            Lon = lon,
            AccuracyM = Math.Clamp(accuracyM, 5, 250),
            Bssids = bssids,
            CreatedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        });
        SaveSiteAnchors(anchors);

        // Also seed ap-cache so each heard BSSID has a local reference
        var cache = LoadApCache();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (var ap in liveAps.Where(a => !IsMobileOrOptOut(a)))
        {
            var mac = NormalizeMacUpper(ap.Bssid);
            cache[mac] = new CachedApEntry
            {
                Bssid = mac,
                Ssid = ap.Ssid,
                Lat = lat,
                Lon = lon,
                AccuracyM = Math.Max(25, accuracyM),
                Source = "site-anchor",
                UpdatedUnixMs = now,
            };
        }
        SaveApCache(cache);
    }

    public static async Task<BeaconState?> LocateAsync(
        IReadOnlyList<AccessPoint> liveAps,
        DesktopSettings settings,
        BeaconState? previousState,
        Func<CancellationToken, Task<(double Lat, double Lon, double Accuracy, string Source)?>>? windowsLocationFallback,
        CancellationToken ct = default)
    {
        // 0a. Explicit global manual fixed coordinate
        if (settings.UseManualLocation && Locations.ValidCoords(settings.ManualLat, settings.ManualLon))
        {
            var manualState = await BuildAndPersistStateAsync(
                settings.ManualLat, settings.ManualLon, Math.Max(1, settings.ManualAccuracyM),
                "manual", "manual", liveAps, liveAps.Count, previousState, settings.PlaceLabel, ct).ConfigureAwait(false);
            return manualState;
        }

        var usableAps = liveAps.Where(a => !IsMobileOrOptOut(a, settings.HomeSsids)).OrderByDescending(a => a.Dbm).ToList();

        // 0b. Surveyed Wi-Fi site anchor (recognizes a pinned home/hotel/site by its heard BSSIDs)
        if (TryMatchSiteAnchor(usableAps) is { } siteHit)
        {
            Log($"locate: matched site anchor '{siteHit.Label}' ({siteHit.Lat:0.00000},{siteHit.Lon:0.00000})");
            return await BuildAndPersistStateAsync(
                siteHit.Lat, siteHit.Lon, siteHit.AccuracyM,
                "anchor", "site-anchor", liveAps, siteHit.MatchedCount, previousState,
                siteHit.Label.Length > 0 ? siteHit.Label : settings.PlaceLabel, ct).ConfigureAwait(false);
        }

        // 1. Local BSSID map cache (ap-cache.json) when >= 2 heard BSSIDs are already positioned
        var apCache = LoadApCache();
        if (TryCentroidFromCache(usableAps, apCache, minMatched: 2) is { } localFix)
        {
            Log($"locate: local AP cache fix ({localFix.Lat:0.00000},{localFix.Lon:0.00000} ±{localFix.AccuracyM:0}m from {localFix.Used} APs)");
            return await BuildAndPersistStateAsync(
                localFix.Lat, localFix.Lon, localFix.AccuracyM,
                "wifi", "local-map", liveAps, localFix.Used, previousState, settings.PlaceLabel, ct).ConfigureAwait(false);
        }

        // 2. BeaconDB (open MLS Wi-Fi BSSID database)
        if (usableAps.Count >= 2)
        {
            var bdb = await TryBeaconDbAsync(usableAps, ct).ConfigureAwait(false);
            if (bdb is not null)
            {
                Log($"locate: BeaconDB Wi-Fi fix ({bdb.Value.Lat:0.00000},{bdb.Value.Lon:0.00000} ±{bdb.Value.Acc:0}m)");
                return await BuildAndPersistStateAsync(
                    bdb.Value.Lat, bdb.Value.Lon, bdb.Value.Acc,
                    "wifi", "beacondb", liveAps, usableAps.Count, previousState, settings.PlaceLabel, ct).ConfigureAwait(false);
            }
        }

        // 3. Optional Google Geolocation API (if user configured a key)
        if (!string.IsNullOrWhiteSpace(settings.GoogleGeolocationKey) && usableAps.Count >= 2)
        {
            var ggl = await TryGoogleGeolocationAsync(usableAps, settings.GoogleGeolocationKey, ct).ConfigureAwait(false);
            if (ggl is not null)
            {
                Log($"locate: Google Wi-Fi fix ({ggl.Value.Lat:0.00000},{ggl.Value.Lon:0.00000} ±{ggl.Value.Acc:0}m)");
                return await BuildAndPersistStateAsync(
                    ggl.Value.Lat, ggl.Value.Lon, ggl.Value.Acc,
                    "wifi", "google", liveAps, usableAps.Count, previousState, settings.PlaceLabel, ct).ConfigureAwait(false);
            }
        }

        // 4. Optional WiGLE BSSID lookup (if user configured a token; caches per BSSID for 30 days)
        if (!string.IsNullOrWhiteSpace(settings.WigleToken) && usableAps.Count >= 1)
        {
            var wigle = await TryWigleAsync(usableAps, settings.WigleToken, apCache, ct).ConfigureAwait(false);
            if (wigle is not null)
            {
                Log($"locate: WiGLE fix ({wigle.Value.Lat:0.00000},{wigle.Value.Lon:0.00000} ±{wigle.Value.AccuracyM:0}m from {wigle.Value.Used} APs)");
                return await BuildAndPersistStateAsync(
                    wigle.Value.Lat, wigle.Value.Lon, wigle.Value.AccuracyM,
                    "wifi", "wigle", liveAps, wigle.Value.Used, previousState, settings.PlaceLabel, ct).ConfigureAwait(false);
            }
        }

        // 5. Apple keyless Wi-Fi positioning (gs-loc.apple.com/clls/wloc — same protobuf protocol as src/locator.cpp)
        if (usableAps.Count >= 1)
        {
            var apple = await TryAppleWlocAsync(usableAps, apCache, ct).ConfigureAwait(false);
            if (apple is not null)
            {
                Log($"locate: Apple Wi-Fi fix ({apple.Value.Lat:0.00000},{apple.Value.Lon:0.00000} ±{apple.Value.AccuracyM:0}m from {apple.Value.Used} APs)");
                return await BuildAndPersistStateAsync(
                    apple.Value.Lat, apple.Value.Lon, apple.Value.AccuracyM,
                    "wifi", "apple", liveAps, apple.Value.Used, previousState, settings.PlaceLabel, ct).ConfigureAwait(false);
            }
        }

        // 6. SpectraNode LAN sensor anchor — ONLY when physically attached to the configured home LAN (never over VPN!)
        if (settings.UseSpectraNodeAnchor && LanHttp.IsDirectlyOnHomeLan())
        {
            var anchor = await SpectraNodeAnchor.GetAsync(settings.SpectraNodeUrl, ct).ConfigureAwait(false);
            if (anchor is { Count: >= 3 } a)
            {
                Log($"locate: home LAN SpectraNode anchor ({a.Lat:0.00000},{a.Lon:0.00000} n={a.Count})");
                return await BuildAndPersistStateAsync(
                    a.Lat, a.Lon, a.Accuracy,
                    "spectranode-lan", "spectranode", liveAps, a.Count, previousState, settings.PlaceLabel, ct).ConfigureAwait(false);
            }
        }

        // 7. Native Windows location (Wi-Fi/GNSS/Cellular only — never PositionSource.Default so we don't loop on ourselves)
        var ipHint = await TryIpGeolocationAsync(ct).ConfigureAwait(false);
        if (settings.UseWindowsLocation && windowsLocationFallback is not null)
        {
            var win = await windowsLocationFallback(ct).ConfigureAwait(false);
            if (win is not null && Locations.ValidCoords(win.Value.Lat, win.Value.Lon))
            {
                // Guard against Starlink / stale Wi-Fi database putting the laptop 1000+ km from IP country/region
                var plausible = ipHint is null || Locations.DistanceKm(win.Value.Lat, win.Value.Lon, ipHint.Value.Lat, ipHint.Value.Lon) < 350;
                if (plausible)
                {
                    Log($"locate: Windows OS location ({win.Value.Lat:0.00000},{win.Value.Lon:0.00000} ±{win.Value.Accuracy:0}m src={win.Value.Source})");
                    return await BuildAndPersistStateAsync(
                        win.Value.Lat, win.Value.Lon, win.Value.Accuracy,
                        win.Value.Source, "windows", liveAps, usableAps.Count, previousState, settings.PlaceLabel, ct).ConfigureAwait(false);
                }
                Log($"locate: rejected implausible Windows fix ({win.Value.Lat:0.000},{win.Value.Lon:0.000}) vs IP ({ipHint!.Value.Lat:0.000},{ipHint.Value.Lon:0.000})");
            }
        }

        // 8. If we are STILL hearing the same Wi-Fi BSSIDs as our previous precise fix, keep that precise fix!
        if (previousState is { HasFix: true } prev &&
            prev.Source is not "ip" and not "beaconfix-last-known" &&
            (liveAps.Count == 0 || HasBssidOverlap(liveAps, prev.Aps)) &&
            DateTimeOffset.UtcNow - prev.ReadAt < TimeSpan.FromHours(24))
        {
            Log($"locate: keeping precise {prev.Source} fix ({prev.Lat:0.00000},{prev.Lon:0.00000}) because BSSIDs still match");
            return await BuildAndPersistStateAsync(
                prev.Lat, prev.Lon, prev.Accuracy,
                prev.Source, prev.Provider, liveAps.Count > 0 ? liveAps : prev.Aps, prev.ApUsed, prev, settings.PlaceLabel, ct).ConfigureAwait(false);
        }

        // 9. IP Geolocation fallback (essential when traveling to a new suburb where BeaconDB misses and NextDNS blocks Apple/MS)
        if (ipHint is { } ip)
        {
            Log($"locate: IP geolocation fix ({ip.Lat:0.00000},{ip.Lon:0.00000} '{ip.Place}' via {ip.Isp})");
            return await BuildAndPersistStateAsync(
                ip.Lat, ip.Lon, 4500,
                "ip", ip.Isp, liveAps, 0, previousState,
                settings.PlaceLabel.Length > 0 ? settings.PlaceLabel : "", ct,
                fallbackCity: ip.City, fallbackRegion: ip.Region, fallbackCountry: ip.Country).ConfigureAwait(false);
        }

        return previousState;
    }

    private static (double Lat, double Lon, double AccuracyM, string Label, int MatchedCount)? TryMatchSiteAnchor(IReadOnlyList<AccessPoint> usableAps)
    {
        if (usableAps.Count == 0) return null;
        var anchors = LoadSiteAnchors();
        if (anchors.Count == 0) return null;

        var liveExact = usableAps.Select(a => NormalizeMacUpper(a.Bssid)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var livePrefix5 = liveExact.Where(m => m.Length >= 14).Select(m => m[..14]).ToHashSet(StringComparer.OrdinalIgnoreCase);

        SiteAnchorEntry? best = null;
        var bestHits = 0;
        foreach (var a in anchors)
        {
            var hits = 0;
            foreach (var b in a.Bssids)
            {
                var mac = NormalizeMacUpper(b);
                if (liveExact.Contains(mac) || (mac.Length >= 14 && livePrefix5.Contains(mac[..14])))
                    hits++;
            }
            if (hits > bestHits)
            {
                bestHits = hits;
                best = a;
            }
        }

        return best is not null && bestHits >= 1
            ? (best.Lat, best.Lon, best.AccuracyM, best.Label, bestHits)
            : null;
    }

    private static (double Lat, double Lon, double AccuracyM, int Used)? TryCentroidFromCache(
        IReadOnlyList<AccessPoint> usableAps,
        Dictionary<string, CachedApEntry> cache,
        int minMatched)
    {
        if (usableAps.Count == 0 || cache.Count == 0) return null;
        var hits = new List<(AccessPoint Ap, CachedApEntry Entry)>();
        foreach (var ap in usableAps)
        {
            var mac = NormalizeMacUpper(ap.Bssid);
            if (cache.TryGetValue(mac, out var e) && Locations.ValidCoords(e.Lat, e.Lon))
                hits.Add((ap, e));
        }
        if (hits.Count < minMatched) return null;

        // Reject outliers > 3 km from strongest hit
        var anchor = hits[0].Entry;
        hits = hits.Where(h => Locations.DistanceKm(anchor.Lat, anchor.Lon, h.Entry.Lat, h.Entry.Lon) < 3.0).ToList();
        if (hits.Count < minMatched) return null;

        double sw = 0, slat = 0, slon = 0;
        var accs = new List<double>();
        foreach (var (ap, entry) in hits)
        {
            var w = Math.Pow(10.0, ap.Dbm / 20.0);
            sw += w;
            slat += w * entry.Lat;
            slon += w * entry.Lon;
            if (entry.AccuracyM > 0) accs.Add(entry.AccuracyM);
        }
        if (sw <= 0) return null;

        var lat = slat / sw;
        var lon = slon / sw;
        double spread = 0;
        foreach (var (ap, entry) in hits)
        {
            var w = Math.Pow(10.0, ap.Dbm / 20.0);
            var dM = Locations.DistanceKm(lat, lon, entry.Lat, entry.Lon) * 1000.0;
            spread += w * dM * dM;
        }
        spread = Math.Sqrt(spread / sw);
        accs.Sort();
        var medAcc = accs.Count == 0 ? 65.0 : accs[accs.Count / 2];
        var finalAcc = Math.Clamp(Math.Max(spread, medAcc) + (hits.Count < 3 ? 35.0 : 0.0), 25.0, 1200.0);
        return (lat, lon, finalAcc, hits.Count);
    }

    private static async Task<(double Lat, double Lon, double Acc)?> TryBeaconDbAsync(IReadOnlyList<AccessPoint> usableAps, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));

            var payload = new
            {
                considerIp = false,
                wifiAccessPoints = usableAps.Take(32).Select(ap => new
                {
                    macAddress = NormalizeMacUpper(ap.Bssid).ToLowerInvariant(),
                    signalStrength = (int)Math.Round(ap.Dbm),
                }).ToArray(),
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.beacondb.net/v1/geolocate")
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
            };
            req.Headers.UserAgent.ParseAdd(UserAgent);

            using var resp = await Http.SendAsync(req, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false));
            var root = doc.RootElement;
            if (!root.TryGetProperty("location", out var loc)) return null;
            var lat = BeaconState.Double(loc, "lat");
            var lon = BeaconState.Double(loc, "lng");
            var acc = BeaconState.Double(root, "accuracy") ?? 100;
            if (lat is null || lon is null || !Locations.ValidCoords(lat.Value, lon.Value)) return null;
            if (acc > 5000) return null; // Reject city-wide GeoIP guesses
            return (lat.Value, lon.Value, Math.Clamp(acc, 25, 2500));
        }
        catch
        {
            return null;
        }
    }

    private static async Task<(double Lat, double Lon, double Acc)?> TryGoogleGeolocationAsync(IReadOnlyList<AccessPoint> usableAps, string apiKey, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));

            var payload = new
            {
                considerIp = false,
                wifiAccessPoints = usableAps.Take(32).Select(ap => new
                {
                    macAddress = NormalizeMacUpper(ap.Bssid),
                    signalStrength = (int)Math.Round(ap.Dbm),
                }).ToArray(),
            };

            var url = $"https://www.googleapis.com/geolocation/v1/geolocate?key={Uri.EscapeDataString(apiKey.Trim())}";
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
            };
            using var resp = await Http.SendAsync(req, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false));
            var root = doc.RootElement;
            if (!root.TryGetProperty("location", out var loc)) return null;
            var lat = BeaconState.Double(loc, "lat");
            var lon = BeaconState.Double(loc, "lng");
            var acc = BeaconState.Double(root, "accuracy") ?? 75;
            if (lat is null || lon is null || !Locations.ValidCoords(lat.Value, lon.Value) || acc > 5000)
                return null;
            return (lat.Value, lon.Value, Math.Clamp(acc, 20, 2500));
        }
        catch
        {
            return null;
        }
    }

    private static async Task<(double Lat, double Lon, double AccuracyM, int Used)?> TryWigleAsync(
        IReadOnlyList<AccessPoint> usableAps,
        string wigleToken,
        Dictionary<string, CachedApEntry> apCache,
        CancellationToken ct)
    {
        if (DateTimeOffset.UtcNow < _wigleCoolUntil) return null;

        // Prioritize globally unique hardware OUI BSSIDs first, then virtual BSSIDs
        var candidates = usableAps
            .OrderBy(a => IsLocallyAdministeredMac(a.Bssid) ? 1 : 0)
            .ThenByDescending(a => a.Dbm)
            .Take(6)
            .ToList();

        var tokenTrim = wigleToken.Trim();
        var authBasic = tokenTrim.Contains(':', StringComparison.Ordinal)
            ? Convert.ToBase64String(Encoding.UTF8.GetBytes(tokenTrim))
            : tokenTrim;

        var cacheDirty = false;
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        foreach (var ap in candidates)
        {
            var mac = NormalizeMacUpper(ap.Bssid);
            if (apCache.TryGetValue(mac, out var existing) && nowMs - existing.UpdatedUnixMs < 30L * 86_400_000L)
                continue;

            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(5));
                var url = $"https://api.wigle.net/api/v2/network/search?netid={Uri.EscapeDataString(mac)}";
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Authorization = new AuthenticationHeaderValue("Basic", authBasic);
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                req.Headers.UserAgent.ParseAdd(UserAgent);

                using var resp = await Http.SendAsync(req, cts.Token).ConfigureAwait(false);
                var code = (int)resp.StatusCode;
                if (code is 401 or 403 or 429)
                {
                    _wigleCoolUntil = DateTimeOffset.UtcNow.AddHours(code == 429 ? 2 : 6);
                    break;
                }
                if (!resp.IsSuccessStatusCode) continue;

                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false));
                var root = doc.RootElement;
                if (BeaconState.Bool(root, "success") != true) continue;
                if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array && results.GetArrayLength() > 0)
                {
                    var first = results[0];
                    var lat = BeaconState.Double(first, "trilat");
                    var lon = BeaconState.Double(first, "trilong");
                    if (lat is not null && lon is not null && Locations.ValidCoords(lat.Value, lon.Value))
                    {
                        apCache[mac] = new CachedApEntry
                        {
                            Bssid = mac,
                            Ssid = ap.Ssid,
                            Lat = lat.Value,
                            Lon = lon.Value,
                            AccuracyM = 45,
                            Source = "wigle",
                            UpdatedUnixMs = nowMs,
                        };
                        cacheDirty = true;
                    }
                }
            }
            catch
            {
                break;
            }
        }

        if (cacheDirty) SaveApCache(apCache);
        return TryCentroidFromCache(usableAps, apCache, minMatched: 1);
    }

    /// <summary>
    /// Keyless Apple Wi-Fi positioning (gs-loc.apple.com/clls/wloc), ported directly from src/locator.cpp.
    /// </summary>
    private static async Task<(double Lat, double Lon, double AccuracyM, int Used)?> TryAppleWlocAsync(
        IReadOnlyList<AccessPoint> usableAps,
        Dictionary<string, CachedApEntry> apCache,
        CancellationToken ct)
    {
        try
        {
            var top = usableAps.Take(10).ToList();
            var body = new List<byte>();
            foreach (var ap in top)
            {
                var appleMac = string.Join(':', ap.Bssid.Split(':').Select(o =>
                    int.TryParse(o, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b) ? b.ToString("x", CultureInfo.InvariantCulture) : o));
                var inner = PbBytes(1, Encoding.ASCII.GetBytes(appleMac));
                body.AddRange(PbBytes(2, inner));
            }
            body.AddRange(PbVarint(3 << 3)); body.AddRange(PbVarint(0));
            body.AddRange(PbVarint(4 << 3)); body.AddRange(PbVarint(100));

            var framing = new List<byte>();
            framing.AddRange([0x00, 0x01, 0x00, 0x05]); framing.AddRange("en_US"u8.ToArray());
            framing.AddRange([0x00, 0x13]); framing.AddRange("com.apple.locationd"u8.ToArray());
            framing.AddRange([0x00, 0x0A]); framing.AddRange("8.1.12B411"u8.ToArray());
            framing.AddRange([0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00]);
            framing.Add((byte)body.Count);
            framing.AddRange(body);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(4));

            using var req = new HttpRequestMessage(HttpMethod.Post, "https://gs-loc.apple.com/clls/wloc")
            {
                Content = new ByteArrayContent(framing.ToArray()),
            };
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");
            req.Headers.TryAddWithoutValidation("User-Agent", "locationd/1753.17 CFNetwork/711.1.12 Darwin/14.0.0");

            using var resp = await Http.SendAsync(req, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var all = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
            if (all.Length <= 10) return null;

            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var cacheDirty = false;
            foreach (var dev in PbParse(all.AsSpan(10)))
            {
                if (dev.Tag != 2 || dev.WireType != 2 || dev.Data is null) continue;
                string mac = "";
                double lat = -180, lon = -180, hacc = 65;
                foreach (var f in PbParse(dev.Data))
                {
                    if (f.Tag == 1 && f.WireType == 2 && f.Data is not null)
                        mac = Encoding.ASCII.GetString(f.Data);
                    else if (f.Tag == 2 && f.WireType == 2 && f.Data is not null)
                    {
                        foreach (var l in PbParse(f.Data))
                        {
                            if (l.Tag == 1) lat = unchecked((long)l.Varint) / 1e8;
                            else if (l.Tag == 2) lon = unchecked((long)l.Varint) / 1e8;
                            else if (l.Tag == 3) hacc = unchecked((long)l.Varint);
                        }
                    }
                }
                if (mac.Length == 0 || !Locations.ValidCoords(lat, lon) || lat <= -179.9 || lon <= -179.9)
                    continue;

                var norm = NormalizeMacUpper(mac);
                apCache[norm] = new CachedApEntry
                {
                    Bssid = norm,
                    Lat = lat,
                    Lon = lon,
                    AccuracyM = hacc > 0 ? hacc : 65,
                    Source = "apple",
                    UpdatedUnixMs = nowMs,
                };
                cacheDirty = true;
            }

            if (cacheDirty) SaveApCache(apCache);
            return TryCentroidFromCache(usableAps, apCache, minMatched: 1);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<(double Lat, double Lon, string City, string Region, string Country, string Place, string Isp)?> TryIpGeolocationAsync(CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(4));

            using var req = new HttpRequestMessage(HttpMethod.Get, "http://ip-api.com/json/?fields=status,lat,lon,city,regionName,country,isp");
            req.Headers.UserAgent.ParseAdd(UserAgent);
            using var resp = await Http.SendAsync(req, cts.Token).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false));
                var r = doc.RootElement;
                if (BeaconState.Str(r, "status") == "success" &&
                    BeaconState.Double(r, "lat") is { } lat &&
                    BeaconState.Double(r, "lon") is { } lon &&
                    Locations.ValidCoords(lat, lon))
                {
                    var city = BeaconState.Str(r, "city") ?? "";
                    var region = BeaconState.Str(r, "regionName") ?? "";
                    var country = BeaconState.Str(r, "country") ?? "";
                    var isp = BeaconState.Str(r, "isp") ?? "ip-api";
                    var place = city.Length > 0 && region.Length > 0 ? $"{city}, {region}" : city;
                    return (lat, lon, city, region, country, place, isp);
                }
            }
        }
        catch { /* try HTTPS fallback */ }

        try
        {
            using var cts2 = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts2.CancelAfter(TimeSpan.FromSeconds(4));
            using var req2 = new HttpRequestMessage(HttpMethod.Get, "https://freeipapi.com/api/json");
            req2.Headers.UserAgent.ParseAdd(UserAgent);
            using var resp2 = await Http.SendAsync(req2, cts2.Token).ConfigureAwait(false);
            if (resp2.IsSuccessStatusCode)
            {
                using var doc2 = JsonDocument.Parse(await resp2.Content.ReadAsStringAsync(cts2.Token).ConfigureAwait(false));
                var r2 = doc2.RootElement;
                if (BeaconState.Double(r2, "latitude") is { } lat &&
                    BeaconState.Double(r2, "longitude") is { } lon &&
                    Locations.ValidCoords(lat, lon))
                {
                    var city = BeaconState.Str(r2, "cityName") ?? "";
                    var region = BeaconState.Str(r2, "regionName") ?? "";
                    var country = BeaconState.Str(r2, "countryName") ?? "";
                    var place = city.Length > 0 && region.Length > 0 ? $"{city}, {region}" : city;
                    return (lat, lon, city, region, country, place, "freeipapi");
                }
            }
        }
        catch { }

        return null;
    }

    public static async Task<GeocodeCacheEntry?> ReverseGeocodeAsync(double lat, double lon, double accuracyM = 100, CancellationToken ct = default)
    {
        var precise = accuracyM <= 75;
        var key = precise
            ? $"p:{Math.Round(lat, 5).ToString("0.00000", CultureInfo.InvariantCulture)},{Math.Round(lon, 5).ToString("0.00000", CultureInfo.InvariantCulture)}"
            : $"c:{Math.Round(lat, 3).ToString("0.000", CultureInfo.InvariantCulture)},{Math.Round(lon, 3).ToString("0.000", CultureInfo.InvariantCulture)}";
        var cache = LoadGeocodeCache();
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (cache.TryGetValue(key, out var hit) && nowMs - hit.UpdatedUnixMs < 14L * 86_400_000L && hit.Place.Length > 0)
            return hit;

        await GeocodeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var elapsed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - _lastNominatimMs;
            if (elapsed < 1100)
                await Task.Delay((int)(1100 - elapsed), ct).ConfigureAwait(false);
            _lastNominatimMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            var zoom = precise ? 18 : 14;
            var url = $"https://nominatim.openstreetmap.org/reverse?format=jsonv2&zoom={zoom}&lat={lat.ToString("0.000000", CultureInfo.InvariantCulture)}&lon={lon.ToString("0.000000", CultureInfo.InvariantCulture)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd(UserAgent);

            using var resp = await Http.SendAsync(req, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false));
            var root = doc.RootElement;
            if (!root.TryGetProperty("address", out var addr)) return null;

            string PickFirst(params string[] names)
            {
                foreach (var n in names)
                {
                    if (BeaconState.Str(addr, n) is { Length: > 0 } v) return v;
                }
                return "";
            }

            var houseNumber = BeaconState.Str(addr, "house_number") ?? "";
            var road = PickFirst("road", "pedestrian", "residential");
            var local = PickFirst("neighbourhood", "suburb", "hamlet", "village", "town", "borough", "municipality");
            var city = PickFirst("city", "town", "village", "municipality", "hamlet", "county");
            var region = PickFirst("state", "province");
            var isoState = BeaconState.Str(addr, "ISO3166-2-lvl4") ?? "";
            var stateShort = isoState.StartsWith("US-", StringComparison.OrdinalIgnoreCase) && isoState.Length == 5
                ? isoState[3..].ToUpperInvariant()
                : region;
            var country = BeaconState.Str(addr, "country") ?? "";

            string place;
            if (precise && houseNumber.Length > 0 && road.Length > 0 && city.Length > 0)
                place = stateShort.Length > 0 ? $"{houseNumber} {road}, {city}, {stateShort}" : $"{houseNumber} {road}, {city}";
            else if (precise && road.Length > 0 && city.Length > 0)
                place = stateShort.Length > 0 ? $"{road}, {city}, {stateShort}" : $"{road}, {city}";
            else if (local.Length > 0 && city.Length > 0 && !local.Equals(city, StringComparison.OrdinalIgnoreCase))
                place = region.Length > 0 ? $"{local}, {region}" : $"{local}, {city}";
            else if (city.Length > 0)
                place = region.Length > 0 ? $"{city}, {region}" : city;
            else
                place = BeaconState.Str(root, "name") ?? $"{lat:0.0000}, {lon:0.0000}";

            var entry = new GeocodeCacheEntry
            {
                Place = place,
                City = city.Length > 0 ? city : local,
                Region = region,
                Country = country,
                UpdatedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            };
            cache[key] = entry;
            SaveGeocodeCache(cache);
            return entry;
        }
        catch
        {
            return null;
        }
        finally
        {
            GeocodeGate.Release();
        }
    }

    private static async Task<BeaconState> BuildAndPersistStateAsync(
        double lat,
        double lon,
        double accuracyM,
        string source,
        string provider,
        IReadOnlyList<AccessPoint> liveAps,
        int apUsed,
        BeaconState? previous,
        string placeOverride,
        CancellationToken ct,
        string fallbackCity = "",
        string fallbackRegion = "",
        string fallbackCountry = "")
    {
        var apCache = LoadApCache();
        var enrichedAps = new List<AccessPoint>(liveAps.Count);
        int wpa3 = 0, open = 0;
        foreach (var ap in liveAps)
        {
            if (ap.Security.Equals("wpa3", StringComparison.OrdinalIgnoreCase)) wpa3++;
            else if (ap.Security.Equals("open", StringComparison.OrdinalIgnoreCase)) open++;

            var mac = NormalizeMacUpper(ap.Bssid);
            apCache.TryGetValue(mac, out var cached);
            enrichedAps.Add(new AccessPoint
            {
                Ssid = ap.Ssid,
                Bssid = mac,
                Dbm = ap.Dbm,
                Security = ap.Security,
                Ch = ap.Ch,
                Lat = cached?.Lat ?? ap.Lat,
                Lon = cached?.Lon ?? ap.Lon,
                Home = ap.Home,
                Bearing = ap.Bearing,
            });
        }

        string place = placeOverride;
        string city = fallbackCity;
        string region = fallbackRegion;
        string country = fallbackCountry;

        if (previous is { HasFix: true } &&
            Locations.DistanceKm(lat, lon, previous.Lat, previous.Lon) < 0.35 &&
            previous.Place.Length > 0 &&
            !previous.Place.Equals("Current location", StringComparison.OrdinalIgnoreCase) &&
            !previous.Place.Equals("Unknown Fix", StringComparison.OrdinalIgnoreCase))
        {
            if (place.Length == 0) place = previous.Place;
            if (city.Length == 0) city = previous.City;
            if (region.Length == 0) region = previous.Region;
            if (country.Length == 0) country = previous.Country;
        }

        if (place.Length == 0 || city.Length == 0)
        {
            var geo = await ReverseGeocodeAsync(lat, lon, accuracyM, ct).ConfigureAwait(false);
            if (geo is not null)
            {
                if (place.Length == 0) place = geo.Place;
                if (city.Length == 0) city = geo.City;
                if (region.Length == 0) region = geo.Region;
                if (country.Length == 0) country = geo.Country;
            }
        }

        if (place.Length == 0)
            place = city.Length > 0 && region.Length > 0 ? $"{city}, {region}" : (city.Length > 0 ? city : $"{lat:0.0000}, {lon:0.0000}");

        var atHome = LanHttp.IsDirectlyOnHomeLan() || enrichedAps.Any(a => a.Home);
        var nowUtc = DateTimeOffset.UtcNow;

        var state = new BeaconState
        {
            SourcePath = BeaconPaths.LiveStatePath,
            ReadAt = nowUtc,
            Time = nowUtc.ToString("O"),
            Place = place,
            City = city,
            Region = region,
            Country = country,
            Lat = lat,
            Lon = lon,
            Accuracy = Math.Max(1, accuracyM),
            Elevation = previous is not null && Locations.DistanceKm(lat, lon, previous.Lat, previous.Lon) < 0.5 ? previous.Elevation : null,
            Source = source,
            Provider = provider,
            Valid = true,
            ApCount = enrichedAps.Count,
            ApUsed = apUsed,
            Aps = enrichedAps,
            Stats = new StateStats
            {
                AtHome = atHome,
                AwayText = atHome ? "AT HOME" : "AWAY",
                DistanceTodayKm = previous?.Stats.DistanceTodayKm ?? 0,
            },
            Security = new SecuritySummary
            {
                Wpa3 = wpa3,
                Open = open,
                Total = enrichedAps.Count,
            },
        };

        PersistLiveState(state);
        return state;
    }

    public static void PersistLiveState(BeaconState state)
    {
        try
        {
            BeaconPaths.EnsureLocalAppData();
            var obj = new
            {
                valid = state.Valid,
                lat = state.Lat,
                lon = state.Lon,
                accuracy = state.Accuracy,
                elev = state.Elevation,
                source = state.Source,
                provider = state.Provider,
                place = state.Place,
                city = state.City,
                region = state.Region,
                country = state.Country,
                time = state.Time,
                apCount = state.ApCount,
                apUsed = state.ApUsed,
                aps = state.Aps.Select(a => new
                {
                    ssid = a.Ssid,
                    bssid = a.Bssid,
                    dbm = a.Dbm,
                    security = a.Security,
                    ch = a.Ch,
                    lat = a.Lat,
                    lon = a.Lon,
                    home = a.Home,
                }).ToArray(),
                stats = new
                {
                    atHome = state.Stats.AtHome,
                    awayText = state.Stats.AwayText,
                    distanceTodayKm = state.Stats.DistanceTodayKm,
                },
                securitySummary = new
                {
                    wpa3 = state.Security.Wpa3,
                    open = state.Security.Open,
                    total = state.Security.Total,
                },
            };

            var tmp = BeaconPaths.LiveStatePath + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(obj, JsonOpts));
            File.Move(tmp, BeaconPaths.LiveStatePath, overwrite: true);
        }
        catch { /* best effort */ }
    }

    public static string NormalizeMacUpper(string raw)
    {
        var parts = raw.Trim().Split(':');
        if (parts.Length != 6) return raw.Trim().ToUpperInvariant();
        var outParts = new string[6];
        for (var i = 0; i < 6; i++)
        {
            if (int.TryParse(parts[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
                outParts[i] = b.ToString("X2", CultureInfo.InvariantCulture);
            else
                outParts[i] = parts[i].ToUpperInvariant();
        }
        return string.Join(':', outParts);
    }

    // ── Minimal Protobuf wire codec for Apple wloc ──
    private readonly record struct PbField(int Tag, int WireType, ulong Varint, byte[]? Data);

    private static byte[] PbVarint(ulong v)
    {
        var b = new List<byte>(10);
        do
        {
            var c = (byte)(v & 0x7F);
            v >>= 7;
            if (v != 0) c |= 0x80;
            b.Add(c);
        } while (v != 0);
        return [.. b];
    }

    private static byte[] PbBytes(int tag, byte[] data)
    {
        var prefix = PbVarint((ulong)((tag << 3) | 2));
        var len = PbVarint((ulong)data.Length);
        var res = new byte[prefix.Length + len.Length + data.Length];
        Buffer.BlockCopy(prefix, 0, res, 0, prefix.Length);
        Buffer.BlockCopy(len, 0, res, prefix.Length, len.Length);
        Buffer.BlockCopy(data, 0, res, prefix.Length + len.Length, data.Length);
        return res;
    }

    private static bool PbReadVarint(ReadOnlySpan<byte> b, ref int i, out ulong v)
    {
        v = 0;
        var shift = 0;
        while (i < b.Length && shift < 64)
        {
            var c = b[i++];
            v |= (ulong)(c & 0x7F) << shift;
            shift += 7;
            if ((c & 0x80) == 0) return true;
        }
        return false;
    }

    private static List<PbField> PbParse(ReadOnlySpan<byte> b)
    {
        var list = new List<PbField>();
        var i = 0;
        while (i < b.Length)
        {
            if (!PbReadVarint(b, ref i, out var key)) break;
            var tag = (int)(key >> 3);
            var wt = (int)(key & 7);
            if (wt == 0)
            {
                if (!PbReadVarint(b, ref i, out var val)) break;
                list.Add(new PbField(tag, wt, val, null));
            }
            else if (wt == 2)
            {
                if (!PbReadVarint(b, ref i, out var len) || i + (int)len > b.Length) break;
                var slice = b.Slice(i, (int)len).ToArray();
                i += (int)len;
                list.Add(new PbField(tag, wt, 0, slice));
            }
            else if (wt == 1)
            {
                if (i + 8 > b.Length) break;
                i += 8;
            }
            else if (wt == 5)
            {
                if (i + 4 > b.Length) break;
                i += 4;
            }
            else break;
        }
        return list;
    }

    // ── Local JSON caches ──
    private static Dictionary<string, CachedApEntry> LoadApCache()
    {
        try
        {
            if (File.Exists(BeaconPaths.ApCachePath))
            {
                var list = JsonSerializer.Deserialize<List<CachedApEntry>>(File.ReadAllText(BeaconPaths.ApCachePath), JsonOpts);
                if (list is not null)
                    return list.Where(e => !string.IsNullOrEmpty(e.Bssid)).ToDictionary(e => NormalizeMacUpper(e.Bssid), StringComparer.OrdinalIgnoreCase);
            }
        }
        catch { }
        return new Dictionary<string, CachedApEntry>(StringComparer.OrdinalIgnoreCase);
    }

    private static void SaveApCache(Dictionary<string, CachedApEntry> cache)
    {
        try
        {
            BeaconPaths.EnsureLocalAppData();
            var list = cache.Values.OrderByDescending(v => v.UpdatedUnixMs).Take(2500).ToList();
            var tmp = BeaconPaths.ApCachePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(list, JsonOpts));
            File.Move(tmp, BeaconPaths.ApCachePath, overwrite: true);
        }
        catch { }
    }

    public static List<SiteAnchorEntry> LoadSiteAnchors()
    {
        try
        {
            if (File.Exists(BeaconPaths.SiteAnchorsPath))
                return JsonSerializer.Deserialize<List<SiteAnchorEntry>>(File.ReadAllText(BeaconPaths.SiteAnchorsPath), JsonOpts) ?? [];
        }
        catch { }
        return [];
    }

    private static void SaveSiteAnchors(List<SiteAnchorEntry> anchors)
    {
        try
        {
            BeaconPaths.EnsureLocalAppData();
            var tmp = BeaconPaths.SiteAnchorsPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(anchors, JsonOpts));
            File.Move(tmp, BeaconPaths.SiteAnchorsPath, overwrite: true);
        }
        catch { }
    }

    private static Dictionary<string, GeocodeCacheEntry> LoadGeocodeCache()
    {
        try
        {
            if (File.Exists(BeaconPaths.GeocodeCachePath))
                return JsonSerializer.Deserialize<Dictionary<string, GeocodeCacheEntry>>(File.ReadAllText(BeaconPaths.GeocodeCachePath), JsonOpts) ?? [];
        }
        catch { }
        return [];
    }

    private static void SaveGeocodeCache(Dictionary<string, GeocodeCacheEntry> cache)
    {
        try
        {
            BeaconPaths.EnsureLocalAppData();
            var tmp = BeaconPaths.GeocodeCachePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(cache, JsonOpts));
            File.Move(tmp, BeaconPaths.GeocodeCachePath, overwrite: true);
        }
        catch { }
    }

    private static void Log(string msg)
    {
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"),
                $"{DateTimeOffset.Now:O} {msg}{Environment.NewLine}");
        }
        catch { }
    }
}
