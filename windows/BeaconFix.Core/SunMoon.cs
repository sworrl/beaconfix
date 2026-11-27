namespace BeaconFix.Core;

public sealed record SunTimes(DateTimeOffset? Rise, DateTimeOffset? Set, string Polar);

public sealed record MoonPhase(double Age, double Fraction, double Illumination, string Name, string Glyph, int Index);

/// <summary>Sun and moon maths (NOAA solar equations, synodic moon phase).</summary>
public static class SunMoon
{
    private const double Rad = Math.PI / 180.0;
    private static readonly string[] MoonNames =
    [
        "New moon", "Waxing crescent", "First quarter", "Waxing gibbous",
        "Full moon", "Waning gibbous", "Last quarter", "Waning crescent",
    ];
    private static readonly string[] MoonGlyphs = ["🌑", "🌒", "🌓", "🌔", "🌕", "🌖", "🌗", "🌘"];

    public static SunTimes SunTimes(DateTimeOffset date, double lat, double lon)
    {
        var local = date.ToLocalTime();
        var d0 = new DateTimeOffset(local.Year, local.Month, local.Day, 12, 0, 0, local.Offset);
        var jd = d0.ToUnixTimeMilliseconds() / 86400000.0 + 2440587.5;
        var n = jd - 2451545.0;
        var m = (357.5291 + 0.98560028 * n) % 360;
        var c = 1.9148 * Math.Sin(m * Rad) + 0.02 * Math.Sin(2 * m * Rad) + 0.0003 * Math.Sin(3 * m * Rad);
        var l = (m + c + 180 + 102.9372) % 360;
        var decl = Math.Asin(Math.Sin(l * Rad) * Math.Sin(23.4397 * Rad));
        var cosH = (Math.Cos(90.833 * Rad) - Math.Sin(lat * Rad) * Math.Sin(decl)) / (Math.Cos(lat * Rad) * Math.Cos(decl));
        if (cosH > 1) return new SunTimes(null, null, "night");
        if (cosH < -1) return new SunTimes(null, null, "day");
        var h = Math.Acos(cosH) / Rad;

        var jan0 = new DateTimeOffset(local.Year, 1, 1, 0, 0, 0, local.Offset).AddDays(-1);
        var doy = Math.Floor((d0 - jan0).TotalDays);
        var b = 2 * Math.PI * (doy - 81) / 364;
        var eot = 9.87 * Math.Sin(2 * b) - 7.53 * Math.Cos(b) - 1.5 * Math.Sin(b);
        var transitUtc = 12 - lon / 15 - eot / 60;
        var riseUtc = transitUtc - h / 15;
        var setUtc = transitUtc + h / 15;
        var baseUtc = new DateTimeOffset(local.Year, local.Month, local.Day, 0, 0, 0, TimeSpan.Zero);
        return new SunTimes(
            baseUtc.AddHours(riseUtc),
            baseUtc.AddHours(setUtc),
            "");
    }

    public static bool IsDaytime(DateTimeOffset date, double lat, double lon)
    {
        var s = SunTimes(date, lat, lon);
        if (s.Polar == "day") return true;
        if (s.Polar == "night") return false;
        return s.Rise is not null && s.Set is not null && date >= s.Rise && date <= s.Set;
    }

    public static string DayLength(SunTimes? s)
    {
        if (s is null || s.Rise is null || s.Set is null) return s?.Polar == "day" ? "24h" : "0h";
        var minutes = WeatherUnits.JsRound((s.Set.Value - s.Rise.Value).TotalMinutes);
        return $"{minutes / 60}h {minutes % 60:00}m";
    }

    /// <summary>Parses 24-hour ("07:18", "16:58") or 12-hour ("7:18 AM", "4:58 PM") clock strings into minutes since midnight.</summary>
    public static int? ParseClockMinutes(string? clock)
    {
        if (string.IsNullOrWhiteSpace(clock)) return null;
        var s = clock.Trim();
        var am = s.EndsWith("AM", StringComparison.OrdinalIgnoreCase);
        var pm = s.EndsWith("PM", StringComparison.OrdinalIgnoreCase);
        if (am || pm)
            s = s[..^2].Trim();

        var parts = s.Split(':');
        if (parts.Length < 2) return null;
        if (!int.TryParse(parts[0], out var h) || !int.TryParse(parts[1], out var m))
            return null;
        if (h < 0 || h > 23 || m < 0 || m > 59)
            return null;

        if (am)
        {
            if (h == 12) h = 0;
            else if (h > 12) return null;
        }
        else if (pm)
        {
            if (h < 12) h += 12;
            else if (h > 12) return null;
        }
        return h * 60 + m;
    }

    public static MoonPhase MoonPhaseAt(DateTimeOffset date)
    {
        const double synodic = 29.530588853;
        var reference = new DateTimeOffset(2000, 1, 6, 18, 14, 0, TimeSpan.Zero);
        var days = (date - reference).TotalDays;
        var age = ((days % synodic) + synodic) % synodic;
        var fraction = age / synodic;
        var illumination = (1 - Math.Cos(fraction * 2 * Math.PI)) / 2;
        var index = (int)(WeatherUnits.JsRound(fraction * 8) % 8);
        return new MoonPhase(age, fraction, illumination, MoonNames[index], MoonGlyphs[index], index);
    }
}
