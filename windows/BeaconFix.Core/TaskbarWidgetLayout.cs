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
}
