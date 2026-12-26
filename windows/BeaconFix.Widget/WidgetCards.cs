using System.Text.Json.Nodes;
using BeaconFix.Core;

namespace BeaconFix.Widget;

/// <summary>Adaptive Card payloads for the three Widgets-board sizes.</summary>
public static class WidgetCards
{
    private const string Schema = "http://adaptivecards.io/schemas/adaptive-card.json";

    public static string Build(WidgetSnapshot? snapshot, string? size)
    {
        var s = (size ?? "medium").ToLowerInvariant();
        return s switch
        {
            "small" => Small(snapshot),
            "large" => Large(snapshot),
            _ => Medium(snapshot),
        };
    }

    private static string Small(WidgetSnapshot? snapshot)
    {
        if (snapshot is null) return Placeholder();
        var weather = snapshot.Weather;
        var current = weather.Current;
        var body = new JsonArray();
        body.Add(ColumnSet(
            Column([Text(current.Glyph, size: "large")], "auto"),
            Column([
                Text(current.Temp, size: "extraLarge", weight: "bolder", spacing: "none"),
                Text(current.Condition, size: "small", subtle: true, spacing: "none"),
            ], "stretch"),
            Column([
                Text(Trim(PlaceNameFormatter.FormatShortPlace(snapshot.Location, compact: true), 24), weight: "bolder", spacing: "none", align: "right"),
                Text($"±{WeatherUnits.JsRound(snapshot.Location.Accuracy)} m · {snapshot.Fix.ApCount} APs", size: "small", subtle: true, spacing: "none", align: "right"),
            ], "auto")));
        if (weather.Rain.Short.Length > 0)
            body.Add(Text(weather.Rain.Short, size: "small", weight: "bolder", color: RainColor(weather.Rain.Level), spacing: "small"));
        if (weather.Sources.Count >= 2)
            body.Add(Text(string.Join(" · ", weather.Sources.Take(2).Select(s => $"{s.Name} {s.Temp}")),
                size: "small", subtle: true, spacing: "small"));
        if (weather.Alerts.Count > 0)
            body.Add(Text("⚠ " + Trim(weather.Alerts[0].Event, 40), size: "small", weight: "bolder", color: "attention", spacing: "small"));

        return Card(body, [
            Execute("Refresh", "refresh"),
            Execute("Open", "open"),
        ], snapshot);
    }

    private static string Medium(WidgetSnapshot? snapshot)
    {
        if (snapshot is null) return Placeholder();
        var weather = snapshot.Weather;
        var current = weather.Current;
        var fix = snapshot.Fix;
        var body = new JsonArray();

        body.Add(ColumnSet(
            Column([Text(current.Glyph, size: "large")], "auto"),
            Column([
                Text(Trim(snapshot.Location.Place, 56), size: "medium", weight: "bolder", spacing: "none"),
                Text($"{current.Condition} · feels {current.Feels}", size: "small", subtle: true, spacing: "none"),
            ], "stretch"),
            Column([
                Text(current.Temp, size: "extraLarge", weight: "bolder", align: "right", spacing: "none"),
                Text($"±{WeatherUnits.JsRound(snapshot.Location.Accuracy)} m", size: "small", subtle: true, align: "right", spacing: "none"),
            ], "auto")));

        var facts = new JsonArray
        {
            Fact("Fix", $"{fix.ApUsed}/{fix.ApCount} APs · {(fix.AtHome ? "at home" : fix.AwayText)}"),
            Fact("Wind", current.Wind + (current.Gusts.Length > 0 ? $" (gusts {current.Gusts})" : "")),
            Fact("Rain", weather.Rain.Text.Length > 0 ? weather.Rain.Text : "—"),
        };
        foreach (var source in weather.Sources.Take(2))
            facts.Add(Fact(source.Kind == "radio" ? "NWR" : "Internet", $"{source.Temp} {source.Condition}"));
        if (current.Aqi is { } aqi) facts.Add(Fact("Air", $"AQI {WeatherUnits.JsRound(aqi)} · {current.AqiLabel}"));
        if (weather.Alerts.Count > 0)
            facts.Add(Fact("Alert", weather.Alerts[0].Event + (weather.Alerts[0].Severity.Length > 0 ? $" ({weather.Alerts[0].Severity})" : "")));
        body.Add(new JsonObject { ["type"] = "FactSet", ["facts"] = facts, ["spacing"] = "small" });

        if (weather.Hourly.Count > 0)
        {
            var columns = new JsonArray();
            foreach (var hour in weather.Hourly.Take(4))
            {
                columns.Add(Column([
                    Text(hour.Label, size: "small", subtle: true, align: "center", spacing: "none"),
                    Text(hour.Glyph, size: "medium", align: "center", spacing: "none"),
                    Text(hour.Temp, weight: "bolder", align: "center", spacing: "none"),
                    Text(hour.Pop is { } pop && pop >= 10 ? $"{WeatherUnits.JsRound(pop)}%" : "", size: "small", subtle: true, align: "center", spacing: "none"),
                ], "stretch"));
            }
            body.Add(new JsonObject { ["type"] = "ColumnSet", ["columns"] = columns, ["spacing"] = "small" });
        }

        body.Add(Text(
            $"{weather.Provider} · updated {weather.Updated}" + (weather.Offline ? " · offline" : "") + (weather.Stale ? " · stale" : "") + (weather.Error.Length > 0 ? $" · {weather.Error}" : ""),
            size: "small", subtle: true, spacing: "small"));

        return Card(body, [Execute("Refresh", "refresh"), Execute("Open BeaconFix", "open"), OpenUrl("Windy", "windy")], snapshot);
    }

    private static string Large(WidgetSnapshot? snapshot)
    {
        if (snapshot is null) return Placeholder();
        var weather = snapshot.Weather;
        var current = weather.Current;
        var fix = snapshot.Fix;
        var body = new JsonArray();

        body.Add(ColumnSet(
            Column([Text(current.Glyph, size: "extraLarge")], "auto"),
            Column([
                Text(Trim(snapshot.Location.Place, 56), size: "large", weight: "bolder", spacing: "none"),
                Text($"{current.Condition} · feels {current.Feels} · {current.Cloud}% cloud", size: "small", subtle: true, spacing: "none"),
                Text($"{snapshot.Location.Coords} · ±{WeatherUnits.JsRound(snapshot.Location.Accuracy)} m · {fix.ApUsed}/{fix.ApCount} APs", size: "small", color: "accent", spacing: "none"),
            ], "stretch"),
            Column([
                Text(current.Temp, size: "extraLarge", weight: "bolder", align: "right", spacing: "none"),
                Text(fix.AtHome ? "⌂ at home" : fix.AwayText, size: "small", subtle: true, align: "right", spacing: "none"),
            ], "auto")));

        var facts = new JsonArray
        {
            Fact("Wind", current.Wind + (current.Gusts.Length > 0 ? $" · gusts {current.Gusts}" : "")),
            Fact("Humidity", $"{current.Humidity}% · dew {current.DewPoint}"),
            Fact("Pressure", current.Pressure),
            Fact("Precip", $"{current.Precip} now · {current.Precip24} / 24 h" + (current.Pop is { } pop ? $" · {WeatherUnits.JsRound(pop)}%" : "")),
        };
        foreach (var source in weather.Sources.Take(2))
            facts.Add(Fact(source.Kind == "radio" ? "NWR" : "Internet", $"{source.Temp} {source.Condition}"));
        if (current.Uv is { } uv) facts.Add(Fact("UV", $"{WeatherUnits.JsRound(uv)} · {current.UvLabel}"));
        if (current.Visibility.Length > 0) facts.Add(Fact("Visibility", current.Visibility));
        if (current.Aqi is { } aqi) facts.Add(Fact("Air quality", $"AQI {WeatherUnits.JsRound(aqi)} · {current.AqiLabel}"));
        if (current.Pollen.Length > 0) facts.Add(Fact("Pollen", current.Pollen));
        facts.Add(Fact("Rain", weather.Rain.Text.Length > 0 ? weather.Rain.Text : "—"));
        body.Add(new JsonObject { ["type"] = "FactSet", ["facts"] = facts, ["spacing"] = "small" });

        if (weather.Alerts.Count > 0)
        {
            var items = new JsonArray { Text("Weather alerts", weight: "bolder", color: "attention", spacing: "none") };
            foreach (var alert in weather.Alerts.Take(2))
            {
                items.Add(Text($"{alert.Event} · {alert.Severity}" + (alert.Ends.Length > 0 ? $" · until {alert.Ends}" : ""),
                    size: "small", weight: "bolder", color: "attention", spacing: "small"));
                if (alert.Headline.Length > 0)
                    items.Add(Text(Trim(alert.Headline, 160), size: "small", subtle: true, spacing: "none"));
            }
            body.Add(new JsonObject { ["type"] = "Container", ["style"] = "attention", ["items"] = items, ["spacing"] = "small" });
        }

        if (weather.Hourly.Count > 0)
        {
            body.Add(Text("Next hours", weight: "bolder", size: "small", spacing: "medium"));
            var columns = new JsonArray();
            foreach (var hour in weather.Hourly.Take(8))
            {
                columns.Add(Column([
                    Text(hour.Label, size: "small", subtle: true, align: "center", spacing: "none"),
                    Text(hour.Glyph, size: "small", align: "center", spacing: "none"),
                    Text(hour.Temp, size: "small", weight: "bolder", align: "center", spacing: "none"),
                    Text(hour.Pop is { } p && p >= 10 ? $"{WeatherUnits.JsRound(p)}%" : " ", size: "small", subtle: true, align: "center", spacing: "none"),
                ], "stretch"));
            }
            body.Add(new JsonObject { ["type"] = "ColumnSet", ["columns"] = columns, ["spacing"] = "small" });
        }

        if (weather.Daily.Count > 0)
        {
            body.Add(Text("Next 5 days", weight: "bolder", size: "small", spacing: "medium"));
            var columns = new JsonArray();
            foreach (var day in weather.Daily.Take(5))
            {
                columns.Add(Column([
                    Text(day.Day, size: "small", subtle: true, align: "center", spacing: "none"),
                    Text(day.Glyph, size: "small", align: "center", spacing: "none"),
                    Text($"{day.Hi} / {day.Lo}", size: "small", align: "center", spacing: "none"),
                    Text(day.Precip, size: "small", subtle: true, align: "center", spacing: "none"),
                ], "stretch"));
            }
            body.Add(new JsonObject { ["type"] = "ColumnSet", ["columns"] = columns, ["spacing"] = "small" });
        }

        var sun = weather.Sun;
        var footer = sun.Polar switch
        {
            "day" => $"Sun up all day · {sun.MoonGlyph} {sun.Moon}",
            "night" => $"Polar night · {sun.MoonGlyph} {sun.Moon}",
            _ => $"☀ {sun.Rise} – {sun.Set} · {sun.DayLength} · {sun.MoonGlyph} {sun.Moon} {sun.MoonIllumination}%",
        };
        if (weather.Frost.Text.Length > 0) footer += $" · ❄ {weather.Frost.Text} (low {weather.Frost.Low})";
        body.Add(Text(footer, size: "small", subtle: true, spacing: "small"));
        body.Add(Text(
            $"{weather.Provider} · updated {weather.Updated}" + (weather.Offline ? " · offline" : "") + (weather.Stale ? " · stale" : "") + (weather.Error.Length > 0 ? $" · {weather.Error}" : ""),
            size: "small", subtle: true, spacing: "none"));

        return Card(body, [Execute("Refresh", "refresh"), OpenUrl("Windy", "windy"), Execute("Open BeaconFix", "open")], snapshot);
    }

    private static string Placeholder()
    {
        var body = new JsonArray
        {
            Text("BeaconFix", size: "large", weight: "bolder"),
            Text("Start BeaconFix to see your live Wi-Fi position, RF scan and weather here.", wrap: true),
            Text("The widget reads the same snapshot as the desktop app; it does not need to rerun the Wi-Fi scan itself.", size: "small", subtle: true, wrap: true),
        };
        return Card(body, [Execute("Open BeaconFix", "open"), Execute("Refresh", "refresh")], null);
    }

    private static string Card(JsonArray body, JsonArray actions, WidgetSnapshot? snapshot)
    {
        // Do not put a generated data-URI backgroundImage on the card. The Windows Widgets
        // Adaptive Card host does not reliably render it and can corrupt its own context
        // menu; keep the card declarative and stable instead.
        _ = snapshot;
        var card = new JsonObject
        {
            ["$schema"] = Schema,
            ["type"] = "AdaptiveCard",
            ["version"] = "1.5",
            ["body"] = body,
            ["actions"] = actions,
        };
        return card.ToJsonString();
    }

    private static JsonObject Text(string text, string? size = null, bool bold = false, bool subtle = false,
        string? color = null, string? spacing = null, string? align = null, bool wrap = true, string? weight = null)
    {
        var block = new JsonObject { ["type"] = "TextBlock", ["text"] = text, ["wrap"] = wrap };
        if (size is not null) block["size"] = size;
        if (weight is not null) block["weight"] = weight;
        else if (bold) block["weight"] = "bolder";
        if (subtle) block["isSubtle"] = true;
        if (color is not null) block["color"] = color;
        if (spacing is not null) block["spacing"] = spacing;
        if (align is not null) block["horizontalAlignment"] = align;
        return block;
    }

    private static JsonObject Column(JsonArray items, string width)
        => new() { ["type"] = "Column", ["width"] = width, ["items"] = items };

    private static JsonObject ColumnSet(params JsonObject[] columns)
    {
        var array = new JsonArray();
        foreach (var column in columns) array.Add(column);
        return new JsonObject { ["type"] = "ColumnSet", ["columns"] = array };
    }

    private static JsonObject Fact(string title, string value)
        => new() { ["title"] = title, ["value"] = value };

    private static JsonObject Execute(string title, string verb)
        => new() { ["type"] = "Action.Execute", ["title"] = title, ["verb"] = verb };

    private static JsonObject OpenUrl(string title, string kind)
        => new()
        {
            ["type"] = "Action.OpenUrl",
            ["title"] = title,
            ["url"] = kind == "windy" ? "https://www.windy.com/" : "https://github.com/sworrl/beaconfix",
        };

    private static string RainColor(string level) => level switch
    {
        "now" => "attention",
        "soon" => "warning",
        "later" => "accent",
        "dry" => "good",
        _ => "default",
    };

    private static string Trim(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}





