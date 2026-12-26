namespace BeaconFix.Core;

public enum WidgetLayoutTier
{
    Full = 0,
    CompactFull = 1,
    NoEvent = 2,
    CompactNoEvent = 3,
    CoreOnly = 4,
    TempOnly = 5,
    Hidden = 6,
}

public readonly record struct TaskbarSlotResult(
    int SlotLeftPhys,
    int SlotRightPhys,
    double AvailableDipWidth,
    bool AnchoredRight,
    bool UsedBarrierProbe);

/// <summary>
/// Pure horizontal slot computation and responsive tier selection for the Windows 11 taskbar widget.
/// Prevents the pill from overlapping the centered Start button or left-aligned taskbar buttons.
/// </summary>
public static class TaskbarWidgetLayout
{
    public static TaskbarSlotResult ComputeHorizontalSlot(
        int tbLeft,
        int tbRight,
        double scale,
        bool isCentered,
        int? startButtonLeftPhys,
        int? trayLeftPhys,
        int? rightmostTaskButtonRightPhys,
        double maxPillDipWidth)
    {
        var safeScale = scale > 0.1 ? scale : 1.0;
        var tbWidth = Math.Max(0, tbRight - tbLeft);

        if (isCentered)
        {
            var leftMarginPhys = (int)Math.Round(10 * safeScale);
            var slotLeftPhys = tbLeft + leftMarginPhys;
            var gapBeforeStartPhys = (int)Math.Round(8 * safeScale);

            var usedProbe = false;
            int slotRightPhys;
            if (startButtonLeftPhys is { } s &&
                s > tbLeft + (int)Math.Round(40 * safeScale) &&
                s < tbRight)
            {
                slotRightPhys = s - gapBeforeStartPhys;
                usedProbe = true;
            }
            else
            {
                slotRightPhys = Math.Min(
                    slotLeftPhys + (int)Math.Round(maxPillDipWidth * safeScale),
                    tbLeft + (int)Math.Round(tbWidth * 0.42));
            }

            if (slotRightPhys < slotLeftPhys)
                slotRightPhys = slotLeftPhys;

            var availDip = Math.Max(0.0, (slotRightPhys - slotLeftPhys) / safeScale);
            return new TaskbarSlotResult(slotLeftPhys, slotRightPhys, availDip, AnchoredRight: false, usedProbe);
        }
        else
        {
            var gapBeforeTrayPhys = (int)Math.Round(6 * safeScale);
            var slotRightPhys = (trayLeftPhys is { } t &&
                                 t > tbLeft + (int)Math.Round(60 * safeScale) &&
                                 t < tbRight)
                ? t - gapBeforeTrayPhys
                : tbRight - (int)Math.Round(150 * safeScale);

            var gapAfterTasksPhys = (int)Math.Round(8 * safeScale);
            var usedProbe = false;
            int slotLeftPhys;
            if (rightmostTaskButtonRightPhys is { } r &&
                r > tbLeft &&
                r < slotRightPhys)
            {
                slotLeftPhys = r + gapAfterTasksPhys;
                usedProbe = true;
            }
            else
            {
                slotLeftPhys = tbLeft + (int)Math.Round(40 * safeScale);
            }

            if (slotLeftPhys > slotRightPhys)
                slotLeftPhys = slotRightPhys;

            var availDip = Math.Max(0.0, (slotRightPhys - slotLeftPhys) / safeScale);
            return new TaskbarSlotResult(slotLeftPhys, slotRightPhys, availDip, AnchoredRight: true, usedProbe);
        }
    }

    public static (WidgetLayoutTier Tier, double WidthDip) SelectTier(
        double availableDipWidth,
        bool hasEventColumn,
        WidgetLayoutTier currentTier,
        Func<WidgetLayoutTier, double> measureTierDipWidth,
        double minVisibleDipWidth = 64.0,
        double upgradeHysteresisDip = 4.0)
    {
        if (availableDipWidth < minVisibleDipWidth)
            return (WidgetLayoutTier.Hidden, 0.0);

        ReadOnlySpan<WidgetLayoutTier> candidates = hasEventColumn
            ? [
                WidgetLayoutTier.Full,
                WidgetLayoutTier.CompactFull,
                WidgetLayoutTier.NoEvent,
                WidgetLayoutTier.CompactNoEvent,
                WidgetLayoutTier.CoreOnly,
                WidgetLayoutTier.TempOnly,
            ]
            : [
                WidgetLayoutTier.NoEvent,
                WidgetLayoutTier.CompactNoEvent,
                WidgetLayoutTier.CoreOnly,
                WidgetLayoutTier.TempOnly,
            ];

        foreach (var candidate in candidates)
        {
            var measured = measureTierDipWidth(candidate);
            var isUpgrade = currentTier != WidgetLayoutTier.Hidden && candidate < currentTier;
            var required = isUpgrade ? measured + upgradeHysteresisDip : measured;
            if (required <= availableDipWidth)
                return (candidate, Math.Min(measured, availableDipWidth));
        }

        return availableDipWidth >= minVisibleDipWidth
            ? (WidgetLayoutTier.TempOnly, availableDipWidth)
            : (WidgetLayoutTier.Hidden, 0.0);
    }

    public static (int LeftPhys, int RightPhys)? NormalizeUiaHorizontalBounds(
        double rectLeft,
        double rectTop,
        double rectRight,
        double rectBottom,
        int tbLeft,
        int tbTop,
        int tbRight,
        int tbBottom,
        double scale)
    {
        if (double.IsNaN(rectLeft) || double.IsInfinity(rectLeft) ||
            double.IsNaN(rectTop) || double.IsInfinity(rectTop) ||
            double.IsNaN(rectRight) || double.IsInfinity(rectRight) ||
            double.IsNaN(rectBottom) || double.IsInfinity(rectBottom))
            return null;

        var rectWidth = rectRight - rectLeft;
        var rectHeight = rectBottom - rectTop;
        if (rectWidth <= 0.5 || rectHeight <= 0.5)
            return null;

        var safeScale = scale > 0.1 ? scale : 1.0;
        var tbHeight = tbBottom - tbTop;
        var tbMidY = (tbTop + tbBottom) * 0.5;
        var rawMidY = (rectTop + rectBottom) * 0.5;

        var useScaled = safeScale > 1.05 &&
                        rectHeight * safeScale <= tbHeight + 20.0 &&
                        Math.Abs(rawMidY * safeScale - tbMidY) + 2.0 < Math.Abs(rawMidY - tbMidY);

        var leftPhys = (int)Math.Round(useScaled ? rectLeft * safeScale : rectLeft);
        var topPhys = (int)Math.Round(useScaled ? rectTop * safeScale : rectTop);
        var rightPhys = (int)Math.Round(useScaled ? rectRight * safeScale : rectRight);
        var bottomPhys = (int)Math.Round(useScaled ? rectBottom * safeScale : rectBottom);

        if (bottomPhys < tbTop - 16 || topPhys > tbBottom + 16)
            return null;

        if (rightPhys <= tbLeft || leftPhys >= tbRight)
            return null;

        leftPhys = Math.Clamp(leftPhys, tbLeft, tbRight);
        rightPhys = Math.Clamp(rightPhys, tbLeft, tbRight);
        if (rightPhys <= leftPhys)
            return null;

        return (leftPhys, rightPhys);
    }

    public static bool IsWindowCoveringMonitor(
        int winLeft,
        int winTop,
        int winRight,
        int winBottom,
        int monLeft,
        int monTop,
        int monRight,
        int monBottom,
        int tolerancePx = 2)
    {
        if (winRight <= winLeft || winBottom <= winTop)
            return false;

        return winLeft <= monLeft + tolerancePx &&
               winTop <= monTop + tolerancePx &&
               winRight >= monRight - tolerancePx &&
               winBottom >= monBottom - tolerancePx;
    }

    public static bool IsFullscreenAppWindow(
        FullscreenWindowInfo win,
        int monLeft,
        int monTop,
        int monRight,
        int monBottom,
        bool taskbarIsAutoHide)
    {
        if (!win.IsVisible || win.IsMinimized || win.IsCloaked || win.IsOwnOrShell || win.IsClickThroughOverlay)
            return false;

        if (!IsWindowCoveringMonitor(win.Left, win.Top, win.Right, win.Bottom, monLeft, monTop, monRight, monBottom, tolerancePx: 2))
            return false;

        // With an auto-hidden taskbar, a normal maximized desktop window spans the entire monitor too.
        if (taskbarIsAutoHide && win.IsMaximized && win.HasCaptionAndThickFrame)
            return false;

        return true;
    }

    public static bool ShouldHideForFullscreen(
        bool foregroundIsShellOrOwn,
        bool foregroundOnThisMonitor,
        int qunsState,
        bool foregroundMatchesFullscreen,
        bool occludedByBackgroundFullscreen)
    {
        if (foregroundIsShellOrOwn)
            return false;

        if (foregroundOnThisMonitor &&
            qunsState is (int)UserNotificationState.RunningD3dFullScreen or (int)UserNotificationState.PresentationMode)
            return true;

        if (qunsState == (int)UserNotificationState.Busy &&
            (foregroundMatchesFullscreen || occludedByBackgroundFullscreen))
            return true;

        return foregroundMatchesFullscreen || occludedByBackgroundFullscreen;
    }
}

public enum UserNotificationState
{
    NotPresent = 1,
    Busy = 2,
    RunningD3dFullScreen = 3,
    PresentationMode = 4,
    AcceptsNotifications = 5,
    QuietTime = 6,
    App = 7,
}

public readonly record struct FullscreenWindowInfo(
    bool IsVisible,
    bool IsMinimized,
    bool IsCloaked,
    bool IsOwnOrShell,
    bool IsClickThroughOverlay,
    bool IsMaximized,
    bool HasCaptionAndThickFrame,
    int Left,
    int Top,
    int Right,
    int Bottom);

/// <summary>
/// Shared municipality and region shortening helpers for Windows taskbar, flyout, hover, and widget surfaces.
/// </summary>
public static class PlaceNameFormatter
{
    private static readonly Dictionary<string, string> RegionCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Alabama"] = "AL", ["Alaska"] = "AK", ["Arizona"] = "AZ", ["Arkansas"] = "AR",
        ["California"] = "CA", ["Colorado"] = "CO", ["Connecticut"] = "CT", ["Delaware"] = "DE",
        ["District of Columbia"] = "DC", ["Florida"] = "FL", ["Georgia"] = "GA", ["Hawaii"] = "HI",
        ["Idaho"] = "ID", ["Illinois"] = "IL", ["Indiana"] = "IN", ["Iowa"] = "IA",
        ["Kansas"] = "KS", ["Kentucky"] = "KY", ["Louisiana"] = "LA", ["Maine"] = "ME",
        ["Maryland"] = "MD", ["Massachusetts"] = "MA", ["Michigan"] = "MI", ["Minnesota"] = "MN",
        ["Mississippi"] = "MS", ["Missouri"] = "MO", ["Montana"] = "MT", ["Nebraska"] = "NE",
        ["Nevada"] = "NV", ["New Hampshire"] = "NH", ["New Jersey"] = "NJ", ["New Mexico"] = "NM",
        ["New York"] = "NY", ["North Carolina"] = "NC", ["North Dakota"] = "ND", ["Ohio"] = "OH",
        ["Oklahoma"] = "OK", ["Oregon"] = "OR", ["Pennsylvania"] = "PA", ["Rhode Island"] = "RI",
        ["South Carolina"] = "SC", ["South Dakota"] = "SD", ["Tennessee"] = "TN", ["Texas"] = "TX",
        ["Utah"] = "UT", ["Vermont"] = "VT", ["Virginia"] = "VA", ["Washington"] = "WA",
        ["West Virginia"] = "WV", ["Wisconsin"] = "WI", ["Wyoming"] = "WY",
        ["Alberta"] = "AB", ["British Columbia"] = "BC", ["Manitoba"] = "MB", ["New Brunswick"] = "NB",
        ["Newfoundland and Labrador"] = "NL", ["Nova Scotia"] = "NS", ["Ontario"] = "ON",
        ["Prince Edward Island"] = "PE", ["Quebec"] = "QC", ["Saskatchewan"] = "SK",
    };

    private static readonly (string Prefix, int TrimLen)[] LeadingPrefixes =
    [
        ("Township of ", 12),
        ("Borough of ", 11),
        ("Village of ", 11),
        ("Town of ", 8),
        ("City of ", 8),
    ];

    private static readonly (string Suffix, string Replacement)[] TrailingSuffixes =
    [
        (" Charter Township", " Twp"),
        (" Township", " Twp"),
        (" Borough", " Boro"),
        (" Unincorporated", ""),
        (" CDP", ""),
    ];

    public static string FormatRegionShort(string? region)
    {
        var trimmed = region?.Trim() ?? "";
        if (trimmed.Length == 0) return "";
        if (RegionCodes.TryGetValue(trimmed, out var code))
            return code;
        if (trimmed.Length <= 3)
            return trimmed.ToUpperInvariant();
        if (trimmed.Contains(' '))
        {
            var initials = string.Concat(trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => char.ToUpperInvariant(p[0])));
            if (initials.Length is >= 2 and <= 3)
                return initials;
        }
        return trimmed;
    }

    public static string AbbreviateMunicipality(string? name)
    {
        var s = name?.Trim() ?? "";
        if (s.Length == 0) return "";

        foreach (var (prefix, trimLen) in LeadingPrefixes)
        {
            if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && s.Length > trimLen)
            {
                s = s[trimLen..].Trim();
                break;
            }
        }

        foreach (var (suffix, replacement) in TrailingSuffixes)
        {
            if (s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && s.Length > suffix.Length)
            {
                s = (s[..^suffix.Length] + replacement).Trim();
                break;
            }
        }

        if (s.Length > 14)
        {
            if (s.StartsWith("Saint ", StringComparison.OrdinalIgnoreCase))
                s = "St. " + s[6..];
            else if (s.StartsWith("Mount ", StringComparison.OrdinalIgnoreCase))
                s = "Mt. " + s[6..];
            else if (s.StartsWith("Fort ", StringComparison.OrdinalIgnoreCase))
                s = "Ft. " + s[5..];
        }

        return s;
    }

    public static string FormatShortPlace(LocationSnapshot loc, string? overrideLabel = null, bool compact = false)
    {
        if (!string.IsNullOrWhiteSpace(overrideLabel))
            return overrideLabel.Trim();

        var city = loc.City?.Trim() ?? "";
        if (compact && city.Length > 0)
            city = AbbreviateMunicipality(city);

        var regionShort = FormatRegionShort(loc.Region);
        if (city.Length > 0 && regionShort.Length > 0)
            return $"{city}, {regionShort}";
        if (city.Length > 0)
            return city;

        var place = loc.Place?.Trim() ?? "";
        if (place.Length == 0)
            return "BeaconFix";

        var lastComma = place.LastIndexOf(',');
        if (lastComma > 0 && lastComma < place.Length - 1)
        {
            var head = place[..lastComma].Trim();
            var tail = place[(lastComma + 1)..].Trim();
            var tailShort = RegionCodes.TryGetValue(tail, out var mapped) ? mapped : tail;
            if (compact)
                head = AbbreviateMunicipality(head);
            return $"{head}, {tailShort}";
        }

        return compact ? AbbreviateMunicipality(place) : place;
    }

    public static string FormatTravelConditionLine(
        string condition,
        string? city,
        string? feelsShort,
        double feelsDiffF,
        bool compact)
    {
        var cond = string.IsNullOrWhiteSpace(condition) ? "Updating..." : condition.Trim();
        var rawCity = city?.Trim() ?? "";
        var shortCity = rawCity.Length > 0 ? AbbreviateMunicipality(rawCity) : "";
        var hasFeels = feelsDiffF >= 5.0 && !string.IsNullOrWhiteSpace(feelsShort);

        if (hasFeels && shortCity.Length > 0)
            return compact ? $"Feels {feelsShort} · {shortCity}" : $"Feels {feelsShort} · {shortCity}";
        if (hasFeels)
            return $"{cond} · Feels {feelsShort}";
        if (shortCity.Length > 0)
            return $"{cond} · {shortCity}";
        return cond;
    }
}
