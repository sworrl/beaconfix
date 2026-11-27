using System.Text.Json;

namespace BeaconFix.Core;

public sealed class AccessPoint
{
    public string Ssid { get; set; } = "";
    public string Bssid { get; set; } = "";
    public double Dbm { get; set; } = -90;
    public string Security { get; set; } = "wpa2";
    public int Ch { get; set; }
    public double? Lat { get; set; }
    public double? Lon { get; set; }
    public bool Home { get; set; }
    public double? Bearing { get; set; }
}

public sealed class StateStats
{
    public bool AtHome { get; set; }
    public string AwayText { get; set; } = "AWAY";
    public double DistanceTodayKm { get; set; }
}

public sealed class SecuritySummary
{
    public int Wpa3 { get; set; }
    public int Open { get; set; }
    public int Total { get; set; }
}

public sealed class BeaconState
{
    public string SourcePath { get; set; } = "";
    public DateTimeOffset ReadAt { get; set; } = DateTimeOffset.Now;
    public string Place { get; set; } = "Unknown Fix";
    public string City { get; set; } = "";
    public string Region { get; set; } = "";
    public string Country { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }
    public double Accuracy { get; set; } = 25;
    public double? Elevation { get; set; }
    public string Source { get; set; } = "wifi";
    public string Provider { get; set; } = "";
    public bool Valid { get; set; }
    public int ApCount { get; set; }
    public int ApUsed { get; set; }
    public List<AccessPoint> Aps { get; set; } = [];
    public StateStats Stats { get; set; } = new();
    public SecuritySummary Security { get; set; } = new();
    public string Time { get; set; } = "";
    public string Error { get; set; } = "";
    public string Note { get; set; } = "";

    public bool HasFix => Locations.ValidCoords(Lat, Lon);

    /// <summary>A fix from Windows location or another native provider, optionally enriched
    /// with the AP list of a nearby BeaconFix state.</summary>
    public static BeaconState FromFix(double lat, double lon, double accuracy, string source, BeaconState? previous = null)
    {
        var nearby = previous is not null && previous.HasFix &&
                     Locations.DistanceKm(lat, lon, previous.Lat, previous.Lon) < 2.0;
        var state = new BeaconState
        {
            Lat = lat,
            Lon = lon,
            Accuracy = accuracy > 0 ? accuracy : 50,
            Source = source,
            Valid = true,
            ReadAt = source == "beaconfix-last-known" && previous is not null ? previous.ReadAt : DateTimeOffset.UtcNow,
            Time = source == "beaconfix-last-known" && previous is not null ? previous.Time : DateTimeOffset.UtcNow.ToString("O"),
            Place = nearby && previous!.Place.Length > 0 ? previous.Place : "Current location",
            City = nearby ? previous!.City : "",
            Region = nearby ? previous!.Region : "",
            Country = nearby ? previous!.Country : "",
            Elevation = nearby ? previous!.Elevation : null,
            Aps = nearby ? previous!.Aps : [],
            ApCount = nearby ? previous!.ApCount : 0,
            ApUsed = nearby ? previous!.ApUsed : 0,
            Stats = nearby ? previous!.Stats : new StateStats(),
            Security = nearby ? previous!.Security : new SecuritySummary(),
        };
        return state;
    }

    public static BeaconState? ReadBest(out string? error)
    {
        error = null;
        BeaconState? best = null;
        foreach (var path in BeaconPaths.StateCandidates())
        {
            try
            {
                if (!File.Exists(path)) continue;
                var json = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(json)) continue;
                var state = Parse(json, path);
                if (best is null || state.ReadAt > best.ReadAt) best = state;
            }
            catch (Exception ex)
            {
                error ??= $"{path}: {ex.Message}";
            }
        }
        return best;
    }

    public static BeaconState Parse(string json, string sourcePath = "")
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var state = new BeaconState
        {
            SourcePath = sourcePath,
            ReadAt = File.Exists(sourcePath) ? new DateTimeOffset(File.GetLastWriteTimeUtc(sourcePath), TimeSpan.Zero) : DateTimeOffset.UtcNow,
        };

        state.Place = Str(root, "place") ?? "";
        state.City = Str(root, "city") ?? "";
        state.Region = Str(root, "region") ?? "";
        state.Country = Str(root, "country") ?? "";
        state.Lat = Double(root, "lat") ?? 0;
        state.Lon = Double(root, "lon") ?? 0;
        state.Accuracy = Double(root, "accuracy") ?? 25;
        state.Elevation = Double(root, "elev") ?? Double(root, "elevation");
        state.Source = Str(root, "source") is { Length: > 0 } source ? source : "wifi";
        state.Provider = Str(root, "provider") ?? "";
        state.Valid = Bool(root, "valid") ?? false;
        state.ApCount = Int(root, "apCount") ?? 0;
        state.ApUsed = Int(root, "apUsed") ?? 0;
        state.Time = Str(root, "time") ?? "";
        if (DateTimeOffset.TryParse(state.Time, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeLocal, out var stateTime))
        {
            state.ReadAt = stateTime;
        }
        state.Error = Str(root, "error") ?? "";
        state.Note = Str(root, "note") ?? "";
        if (state.Place.Length == 0)
            state.Place = state.City.Length > 0 ? state.City : "Unknown Fix";

        if (root.TryGetProperty("aps", out var aps) && aps.ValueKind == JsonValueKind.Array)
        {
            foreach (var ap in aps.EnumerateArray())
            {
                state.Aps.Add(new AccessPoint
                {
                    Ssid = Str(ap, "ssid") ?? "",
                    Bssid = Str(ap, "bssid") ?? "",
                    Dbm = Double(ap, "dbm") ?? -90,
                    Security = Str(ap, "security") is { Length: > 0 } sec ? sec : "wpa2",
                    Ch = Int(ap, "ch") ?? 0,
                    Lat = Double(ap, "lat"),
                    Lon = Double(ap, "lon"),
                    Home = Bool(ap, "home") ?? false,
                    Bearing = Double(ap, "bearing"),
                });
            }
        }
        if (state.ApCount == 0) state.ApCount = state.Aps.Count;

        if (root.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Object)
        {
            state.Stats.AtHome = Bool(stats, "atHome") ?? state.Aps.Any(a => a.Home);
            state.Stats.AwayText = Str(stats, "awayText") is { Length: > 0 } away ? away : "AWAY";
            state.Stats.DistanceTodayKm = Double(stats, "distanceTodayKm") ?? 0;
        }
        else
        {
            state.Stats.AtHome = state.Aps.Any(a => a.Home);
        }

        if (root.TryGetProperty("securitySummary", out var security) && security.ValueKind == JsonValueKind.Object)
        {
            state.Security.Wpa3 = Int(security, "wpa3") ?? 0;
            state.Security.Open = Int(security, "open") ?? 0;
            state.Security.Total = Int(security, "total") ?? state.ApCount;
        }
        else state.Security.Total = state.ApCount;

        return state;
    }

    public static string? Str(JsonElement parent, string name)
        => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static double? Double(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.String when double.TryParse(value.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) => d,
            _ => null,
        };
    }

    public static int? Int(JsonElement parent, string name)
    {
        var value = Double(parent, name);
        return value is null ? null : (int)Math.Round(value.Value);
    }

    public static bool? Bool(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }
}

