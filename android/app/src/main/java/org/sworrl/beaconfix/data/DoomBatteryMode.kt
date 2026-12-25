package org.sworrl.beaconfix.data

import androidx.annotation.DrawableRes
import org.sworrl.beaconfix.R

/**
 * Doom-themed battery usage profiles for BeaconFix.
 * Controls GPS polling cadence, Wi-Fi scanning intervals, ALPR camera framerate,
 * and CPU wakelock behavior across the app.
 */
enum class DoomBatteryMode(
    val id: String,
    val doomRank: Int,
    val title: String,
    val subtitle: String,
    val tag: String,
    val description: String,
    val flavorText: String,
    val gpsIntervalMs: Long,
    val gpsMinDistanceM: Float,
    val wifiMovingIntervalMs: Long,
    val wifiStationaryIntervalMs: Long,
    val alprFps: Int,
    val holdWakeLock: Boolean,
    val estimatedMw: Int,
    @DrawableRes val iconRes: Int,
    val colorHex: String,
) {
    IM_TOO_YOUNG_TO_DIE(
        id = "young_to_die",
        doomRank = 1,
        title = "I'm Too Young to Die",
        subtitle = "Ultra saver | 30s GPS | 60s Wi-Fi",
        tag = "Ultra Saver",
        description = "Minimal battery draw. Infrequent GPS polling, relaxed Wi-Fi scans, and 1 fps ALPR.",
        flavorText = "Half damage received, double ammo. Minimal GPS wakeups and relaxed scans.",
        gpsIntervalMs = 30_000L,
        gpsMinDistanceM = 25f,
        wifiMovingIntervalMs = 60_000L,
        wifiStationaryIntervalMs = 180_000L,
        alprFps = 1,
        holdWakeLock = false,
        estimatedMw = 18,
        iconRes = R.drawable.doom_icon_young,
        colorHex = "#4CAF50",
    ),

    HEY_NOT_TOO_ROUGH(
        id = "not_too_rough",
        doomRank = 2,
        title = "Hey, Not Too Rough",
        subtitle = "Balanced | 10s GPS | 20s Wi-Fi",
        tag = "Balanced",
        description = "Balanced for daily commuting. 10-second GPS fixes, moderate Wi-Fi cadence, and 2 fps ALPR.",
        flavorText = "Standard patrol speed. Steady tracking cadence for long commutes and road trips.",
        gpsIntervalMs = 10_000L,
        gpsMinDistanceM = 10f,
        wifiMovingIntervalMs = 20_000L,
        wifiStationaryIntervalMs = 60_000L,
        alprFps = 2,
        holdWakeLock = false,
        estimatedMw = 42,
        iconRes = R.drawable.doom_icon_rough,
        colorHex = "#35D6FF",
    ),

    HURT_ME_PLENTY(
        id = "hurt_me_plenty",
        doomRank = 3,
        title = "Hurt Me Plenty",
        subtitle = "Standard | 4s GPS | 7s Wi-Fi",
        tag = "Standard",
        description = "Standard BeaconFix profile. Responsive 4s GPS updates, 7s moving Wi-Fi scans, and 3 fps ALPR.",
        flavorText = "The original cadence. Rapid fix updates, responsive motion sensing, balanced drain.",
        gpsIntervalMs = 4_000L,
        gpsMinDistanceM = 3f,
        wifiMovingIntervalMs = 7_000L,
        wifiStationaryIntervalMs = 45_000L,
        alprFps = 3,
        holdWakeLock = false,
        estimatedMw = 95,
        iconRes = R.drawable.doom_icon_plenty,
        colorHex = "#FFD166",
    ),

    ULTRA_VIOLENCE(
        id = "ultra_violence",
        doomRank = 4,
        title = "Ultra-Violence",
        subtitle = "High cadence | 1s GPS | 2s Wi-Fi",
        tag = "High Perf",
        description = "Fast observation logging. 1-second GPS fixes, 2-second Wi-Fi scans, 4 fps ALPR, active wakelock.",
        flavorText = "More targets, faster reflexes. High-rate GPS tracking and aggressive Wi-Fi scanning.",
        gpsIntervalMs = 1_000L,
        gpsMinDistanceM = 1f,
        wifiMovingIntervalMs = 2_000L,
        wifiStationaryIntervalMs = 15_000L,
        alprFps = 4,
        holdWakeLock = true,
        estimatedMw = 220,
        iconRes = R.drawable.doom_icon_violence,
        colorHex = "#FF7043",
    ),

    NIGHTMARE(
        id = "nightmare",
        doomRank = 5,
        title = "Nightmare!",
        subtitle = "Max draw | 500ms GPS | Continuous scan",
        tag = "Crusher",
        description = "Zero throttling. Raw 500ms GPS stream, continuous Wi-Fi/BLE sniffer, persistent CPU wakelock.",
        flavorText = "Respawning speed. Zero throttling, raw GPS stream, continuous sniffer. Heavy battery drain and heat.",
        gpsIntervalMs = 500L,
        gpsMinDistanceM = 0f,
        wifiMovingIntervalMs = 1_500L,
        wifiStationaryIntervalMs = 4_000L,
        alprFps = 4,
        holdWakeLock = true,
        estimatedMw = 480,
        iconRes = R.drawable.doom_icon_nightmare,
        colorHex = "#FF1744",
    );

    companion object {
        val DEFAULT = HURT_ME_PLENTY
        fun fromId(id: String?): DoomBatteryMode =
            entries.firstOrNull { it.id == id || it.name.equals(id, ignoreCase = true) } ?: DEFAULT
    }
}
