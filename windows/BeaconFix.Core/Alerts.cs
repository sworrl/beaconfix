using System.Text.Json;

namespace BeaconFix.Core;

public sealed class WeatherAlert
{
    public string Id { get; set; } = "";
    public string Event { get; set; } = "Alert";
    public string Severity { get; set; } = "Unknown";
    public string Urgency { get; set; } = "";
    public string Certainty { get; set; } = "";
    public string Headline { get; set; } = "";
    public string Description { get; set; } = "";
    public string Instruction { get; set; } = "";
    public string Area { get; set; } = "";
    public string Sender { get; set; } = "";
    public string Onset { get; set; } = "";
    public string Ends { get; set; } = "";
    public string Uri { get; set; } = "";
    public string Color => WeatherUnits.SeverityColor(Severity);
}

public static class Alerts
{
    public static bool InNwsArea(double lat, double lon)
    {
        if (lat is >= 24 and <= 50 && lon is >= -125 and <= -66) return true;
        if (lat is >= 51 and <= 72 && lon is >= -180 and <= -129) return true;
        if (lat is >= 18 and <= 23 && lon is >= -161 and <= -154) return true;
        if (lat is >= 17 and <= 19 && lon is >= -68 and <= -64) return true;
        if (lat is >= 13 and <= 21 && lon is >= 144 and <= 146) return true;
        if (lat is >= -15 and <= -13 && lon is >= -171 and <= -169) return true;
        return false;
    }

    public static List<WeatherAlert> ShapeAlerts(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var output = new List<WeatherAlert>();
        if (!doc.RootElement.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
            return output;
        foreach (var feature in features.EnumerateArray())
        {
            if (!feature.TryGetProperty("properties", out var p) || p.ValueKind != JsonValueKind.Object) continue;
            var status = Str(p, "status");
            if (status.Length > 0 && status != "Actual") continue;
            output.Add(new WeatherAlert
            {
                Id = Str(p, "id") is { Length: > 0 } id ? id : feature.TryGetProperty("id", out var fid) ? fid.GetString() ?? "" : "",
                Event = Str(p, "event") is { Length: > 0 } ev ? ev : "Alert",
                Severity = Str(p, "severity") is { Length: > 0 } sev ? sev : "Unknown",
                Urgency = Str(p, "urgency"),
                Certainty = Str(p, "certainty"),
                Headline = Str(p, "headline"),
                Description = Str(p, "description"),
                Instruction = Str(p, "instruction"),
                Area = Str(p, "areaDesc"),
                Sender = Str(p, "senderName"),
                Onset = Str(p, "onset") is { Length: > 0 } onset ? onset : Str(p, "effective"),
                Ends = Str(p, "ends") is { Length: > 0 } ends ? ends : Str(p, "expires"),
                Uri = Str(p, "@id"),
            });
        }
        output.Sort((a, b) => WeatherUnits.SeverityRank(b.Severity).CompareTo(WeatherUnits.SeverityRank(a.Severity)));
        return output;
    }

    public static List<WeatherAlert> AlertsToNotify(IEnumerable<WeatherAlert> alerts, IReadOnlyDictionary<string, long> seen, int minSeverity)
    {
        var output = new List<WeatherAlert>();
        foreach (var alert in alerts)
        {
            if (WeatherUnits.SeverityRank(alert.Severity) >= minSeverity && !seen.ContainsKey(alert.Id))
                output.Add(alert);
        }
        return output;
    }

    public static Dictionary<string, long> PruneSeen(IReadOnlyDictionary<string, long> seen, long nowMs, long maxAgeMs = 3 * 86_400_000L)
    {
        var output = new Dictionary<string, long>();
        foreach (var (key, value) in seen)
            if (nowMs - value < maxAgeMs) output[key] = value;
        return output;
    }

    private static string Str(JsonElement parent, string name)
        => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}
