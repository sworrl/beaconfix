package org.sworrl.beaconfix.battery

import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.BatteryManager
import android.os.Build
import android.os.PowerManager
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import org.sworrl.beaconfix.data.DoomBatteryMode
import org.sworrl.beaconfix.data.Prefs
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.math.abs

data class PowerSample(val timestampMs: Long, val powerMw: Double, val currentMa: Double, val levelPct: Int)

data class SubsystemPower(
    val id: String,
    val label: String,
    val estimatedMw: Double,
    val sharePct: Double,
    val eventCount: Long,
)

data class TierDrainStat(
    val samples: Int = 0,
    val totalMah: Double = 0.0,
    val totalHours: Double = 0.0,
    val totalPct: Double = 0.0,
) {
    val measuredMahPerHr: Double? get() = if (totalHours >= 0.08) totalMah / totalHours else null
    val measuredPctPerHr: Double? get() = if (totalHours >= 0.08) totalPct / totalHours else null
}

data class BatteryTelemetryState(
    val levelPct: Int = -1,
    val isCharging: Boolean = false,
    val chargeSource: String = "Battery",
    val currentNowMa: Double = 0.0,
    val currentAvgMa: Double = 0.0,
    val voltageMv: Int = 0,
    val powerMw: Double = 0.0,
    val tempC: Double = 0.0,
    val healthLabel: String = "Unknown",
    val thermalStatus: String = "Nominal",
    val chargeCounterMah: Double = 0.0,
    val energyCounterMwh: Double? = null,
    val learnedCapacityMah: Double = 4500.0,
    val drainMahPerHr: Double = 0.0,
    val drainPctPerHr: Double = 0.0,
    val estimatedHoursRemaining: Double? = null,
    val hoursToFull: Double? = null,
    val activeTier: DoomBatteryMode = DoomBatteryMode.DEFAULT,
    val history: List<PowerSample> = emptyList(),
    val subsystems: List<SubsystemPower> = emptyList(),
    val tierDrains: Map<String, TierDrainStat> = emptyMap(),
    val lastUpdatedMs: Long = 0L,
)

/**
 * Pure math helpers for hardware fuel-gauge normalization and runtime projections.
 * Covered by host unit tests in BatteryTelemetryMathTest.
 */
object BatteryTelemetryMath {
    /**
     * Normalizes raw `BATTERY_PROPERTY_CURRENT_NOW` across Android OEM quirks:
     * - Some devices report milliamps instead of microamps.
     * - Some devices invert sign (positive when discharging, negative when charging).
     * Convention returned: **negative = discharging**, **positive = charging**, in **mA**.
     */
    fun normalizeCurrentMa(rawValue: Long, isCharging: Boolean): Double {
        if (rawValue == Long.MIN_VALUE || rawValue == 0L) return 0.0
        val mag = abs(rawValue.toDouble())
        val ma = if (mag > 12_000.0) mag / 1000.0 else mag
        return if (isCharging) ma else -ma
    }

    fun computePowerMw(currentMa: Double, voltageMv: Int): Double {
        if (voltageMv <= 0) return 0.0
        return (abs(currentMa) * voltageMv.toDouble()) / 1000.0
    }

    fun estimateFullCapacityMah(chargeCounterUah: Long, levelPct: Int, priorMah: Double): Double {
        if (chargeCounterUah <= 0L || levelPct !in 15..100) return priorMah
        val observed = (chargeCounterUah / 1000.0) / (levelPct / 100.0)
        if (observed !in 1000.0..12000.0) return priorMah
        return priorMah * 0.85 + observed * 0.15
    }

    fun computeRemainingHours(chargeCounterMah: Double, drainMahPerHr: Double, fallbackPct: Int, fullCapMah: Double): Double? {
        if (drainMahPerHr <= 5.0) return null
        val usableMah = if (chargeCounterMah > 10.0) chargeCounterMah else fullCapMah * (fallbackPct.coerceIn(0, 100) / 100.0)
        return (usableMah / drainMahPerHr).coerceIn(0.05, 240.0)
    }

    fun computeHoursToFull(chargeCounterMah: Double, fullCapMah: Double, chargeCurrentMa: Double): Double? {
        if (chargeCurrentMa <= 50.0) return null
        val needed = (fullCapMah - chargeCounterMah).coerceAtLeast(0.0)
        if (needed <= 5.0) return 0.0
        return (needed / chargeCurrentMa).coerceIn(0.02, 48.0)
    }

    fun baselineMwForTier(mode: DoomBatteryMode): Double = when (mode) {
        DoomBatteryMode.IM_TOO_YOUNG_TO_DIE -> 18.0
        DoomBatteryMode.HEY_NOT_TOO_ROUGH -> 42.0
        DoomBatteryMode.HURT_ME_PLENTY -> 95.0
        DoomBatteryMode.ULTRA_VIOLENCE -> 220.0
        DoomBatteryMode.NIGHTMARE -> 480.0
    }
}

/**
 * Hardware fuel-gauge sampler and per-subsystem power attribution engine.
 * Reads real `BatteryManager` Coulomb counter, current, voltage, temperature,
 * and `PowerManager` thermal state on a 2-second foreground cadence (15s idle).
 */
@Singleton
class BatteryTelemetryEngine @Inject constructor(
    @ApplicationContext private val ctx: Context,
    private val prefs: Prefs,
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val bm = ctx.getSystemService(BatteryManager::class.java)
    private val pm = ctx.getSystemService(PowerManager::class.java)

    private val _state = MutableStateFlow(BatteryTelemetryState())
    val state: StateFlow<BatteryTelemetryState> = _state.asStateFlow()

    @Volatile private var learnedCapMah = 4500.0
    private val historyBuf = ArrayDeque<PowerSample>()
    private val chargeWindow = ArrayDeque<Pair<Long, Double>>() // (timeMs, remainingMah)
    private val tierStats = HashMap<String, TierDrainStat>()

    // Per-subsystem energy counters (micro-watt-hours accumulated since app start)
    private val counterLock = Any()
    private var gpsFixes = 0L; private var gpsUwh = 0.0
    private var wifiScans = 0L; private var wifiUwh = 0.0
    private var rttBursts = 0L; private var rttUwh = 0.0
    private var bleActiveMs = 0L; private var bleUwh = 0.0
    private var alprFrames = 0L; private var alprUwh = 0.0
    private var wakeLockMs = 0L; private var wakeUwh = 0.0
    private var syncBytes = 0L; private var syncUwh = 0.0
    private val startedAtMs = System.currentTimeMillis()
    private var lastSampleAtMs = 0L
    private var lastChargeMah = -1.0

    init {
        scope.launch {
            while (isActive) {
                runCatching { sampleNow() }
                delay(if (pm?.isInteractive == true) 2_000L else 30_000L)
            }
        }
    }

    fun recordGpsFix(highPower: Boolean = true) = synchronized(counterLock) {
        gpsFixes++
        gpsUwh += if (highPower) 85.0 else 18.0
    }

    fun recordWifiScan() = synchronized(counterLock) {
        wifiScans++
        wifiUwh += 110.0
    }

    fun recordRttBurst() = synchronized(counterLock) {
        rttBursts++
        rttUwh += 45.0
    }

    fun recordBleActiveMs(ms: Long) {
        if (ms <= 0L) return
        synchronized(counterLock) {
            bleActiveMs += ms
            bleUwh += (ms / 1000.0) * 14.0
        }
    }

    fun recordAlprFrame() = synchronized(counterLock) {
        alprFrames++
        alprUwh += 340.0
    }

    fun recordWakeLockMs(ms: Long) {
        if (ms <= 0L) return
        synchronized(counterLock) {
            wakeLockMs += ms
            wakeUwh += (ms / 1000.0) * 42.0
        }
    }

    fun recordHubSyncBytes(bytes: Long) {
        if (bytes <= 0L) return
        synchronized(counterLock) {
            syncBytes += bytes
            syncUwh += (bytes / 1024.0) * 6.5
        }
    }

    suspend fun sampleNow(): BatteryTelemetryState {
        val now = System.currentTimeMillis()
        val intent = runCatching { ctx.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED)) }.getOrNull()
        val level = intent?.getIntExtra(BatteryManager.EXTRA_LEVEL, -1) ?: -1
        val scale = intent?.getIntExtra(BatteryManager.EXTRA_SCALE, 100) ?: 100
        val pct = if (level >= 0 && scale > 0) (level * 100 / scale).coerceIn(0, 100) else -1
        val status = intent?.getIntExtra(BatteryManager.EXTRA_STATUS, -1) ?: -1
        val plugged = intent?.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) ?: 0
        val isCharging = status == BatteryManager.BATTERY_STATUS_CHARGING || status == BatteryManager.BATTERY_STATUS_FULL || plugged != 0
        val chargeSrc = when (plugged) {
            BatteryManager.BATTERY_PLUGGED_AC -> "AC Fast"
            BatteryManager.BATTERY_PLUGGED_USB -> "USB"
            BatteryManager.BATTERY_PLUGGED_WIRELESS -> "Wireless"
            else -> if (isCharging) "External" else "Battery"
        }
        val voltageMv = intent?.getIntExtra(BatteryManager.EXTRA_VOLTAGE, 0) ?: 0
        val tempTenths = intent?.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, 0) ?: 0
        val tempC = tempTenths / 10.0
        val healthCode = intent?.getIntExtra(BatteryManager.EXTRA_HEALTH, -1) ?: -1
        val healthLabel = when (healthCode) {
            BatteryManager.BATTERY_HEALTH_GOOD -> "Good"
            BatteryManager.BATTERY_HEALTH_OVERHEAT -> "Overheat"
            BatteryManager.BATTERY_HEALTH_DEAD -> "Degraded"
            BatteryManager.BATTERY_HEALTH_OVER_VOLTAGE -> "Over-Voltage"
            BatteryManager.BATTERY_HEALTH_COLD -> "Cold"
            else -> "Unknown"
        }
        val thermal = if (Build.VERSION.SDK_INT >= 29) {
            when (pm?.currentThermalStatus ?: PowerManager.THERMAL_STATUS_NONE) {
                PowerManager.THERMAL_STATUS_NONE -> "Nominal"
                PowerManager.THERMAL_STATUS_LIGHT -> "Warm"
                PowerManager.THERMAL_STATUS_MODERATE -> "Moderate"
                PowerManager.THERMAL_STATUS_SEVERE -> "Hot"
                PowerManager.THERMAL_STATUS_CRITICAL -> "Critical"
                PowerManager.THERMAL_STATUS_EMERGENCY -> "Emergency"
                else -> "Nominal"
            }
        } else "Nominal"

        val rawNow = bm?.getLongProperty(BatteryManager.BATTERY_PROPERTY_CURRENT_NOW) ?: 0L
        val rawAvg = bm?.getLongProperty(BatteryManager.BATTERY_PROPERTY_CURRENT_AVERAGE) ?: 0L
        val chargeUah = bm?.getLongProperty(BatteryManager.BATTERY_PROPERTY_CHARGE_COUNTER) ?: 0L
        val energyNwh = bm?.getLongProperty(BatteryManager.BATTERY_PROPERTY_ENERGY_COUNTER)?.takeIf { it > 0L && it != Long.MIN_VALUE }

        val curNowMa = BatteryTelemetryMath.normalizeCurrentMa(rawNow, isCharging)
        val curAvgMa = BatteryTelemetryMath.normalizeCurrentMa(rawAvg, isCharging)
        val powerMw = BatteryTelemetryMath.computePowerMw(if (curNowMa != 0.0) curNowMa else curAvgMa, voltageMv)

        if (chargeUah > 0L && pct >= 15) {
            learnedCapMah = BatteryTelemetryMath.estimateFullCapacityMah(chargeUah, pct, learnedCapMah)
        }
        val chargeMah = if (chargeUah > 0L) chargeUah / 1000.0 else (learnedCapMah * (pct.coerceAtLeast(0) / 100.0))

        // Track sliding Coulomb window (up to 15 min) for smooth drain mAh/hr
        if (!isCharging && chargeMah > 0.0) {
            chargeWindow.addLast(now to chargeMah)
            while (chargeWindow.size > 450 || (chargeWindow.isNotEmpty() && now - chargeWindow.first().first > 15 * 60_000L)) {
                chargeWindow.removeFirst()
            }
        } else {
            chargeWindow.clear()
        }

        val activeTier = runCatching { prefs.doomBatteryMode.first() }.getOrDefault(DoomBatteryMode.DEFAULT)
        val drainMahPerHr = if (!isCharging && chargeWindow.size >= 3) {
            val (t0, c0) = chargeWindow.first()
            val dtH = (now - t0) / 3_600_000.0
            val dc = c0 - chargeMah
            if (dtH > 0.01 && dc > 0.5) dc / dtH else abs(curAvgMa).takeIf { it > 5.0 } ?: abs(curNowMa)
        } else if (!isCharging) {
            abs(curAvgMa).takeIf { it > 5.0 } ?: abs(curNowMa)
        } else 0.0

        val drainPctPerHr = if (learnedCapMah > 100.0) (drainMahPerHr / learnedCapMah) * 100.0 else 0.0

        // Record real measured drain per Doom tier
        if (!isCharging && lastSampleAtMs > 0L && lastChargeMah > 0.0 && chargeMah < lastChargeMah) {
            val dtH = (now - lastSampleAtMs) / 3_600_000.0
            val dc = lastChargeMah - chargeMah
            if (dtH in 0.0001..0.1 && dc in 0.01..500.0) {
                val prev = tierStats[activeTier.id] ?: TierDrainStat()
                val dp = (dc / learnedCapMah) * 100.0
                tierStats[activeTier.id] = TierDrainStat(
                    samples = prev.samples + 1,
                    totalMah = prev.totalMah + dc,
                    totalHours = prev.totalHours + dtH,
                    totalPct = prev.totalPct + dp,
                )
            }
        }
        lastSampleAtMs = now
        lastChargeMah = chargeMah

        historyBuf.addLast(PowerSample(now, powerMw, curNowMa, pct))
        while (historyBuf.size > 60) historyBuf.removeFirst()

        val uptimeHrs = ((now - startedAtMs).coerceAtLeast(1000L)) / 3_600_000.0
        fun mwOf(uwh: Double): Double = (uwh / 1000.0) / uptimeHrs
        val rawSubs = synchronized(counterLock) {
            listOf(
                Triple("gps", "GPS / Location", mwOf(gpsUwh) to gpsFixes),
                Triple("wifi", "Wi-Fi Scans & RTT", mwOf(wifiUwh + rttUwh) to (wifiScans + rttBursts)),
                Triple("ble", "BLE / Mesh Nodes", mwOf(bleUwh) to (bleActiveMs / 1000L)),
                Triple("alpr", "ALPR Camera / ONNX", mwOf(alprUwh) to alprFrames),
                Triple("wake", "CPU Wakelock", mwOf(wakeUwh) to (wakeLockMs / 1000L)),
                Triple("sync", "Hub PQ / LAN Sync", mwOf(syncUwh) to (syncBytes / 1024L)),
            )
        }
        val totalSubMw = rawSubs.sumOf { it.third.first }.coerceAtLeast(0.01)
        val subsystems = rawSubs.map { (id, lbl, pair) ->
            SubsystemPower(
                id = id,
                label = lbl,
                estimatedMw = pair.first,
                sharePct = (pair.first / totalSubMw) * 100.0,
                eventCount = pair.second,
            )
        }

        val remHours = if (!isCharging) {
            BatteryTelemetryMath.computeRemainingHours(chargeMah, drainMahPerHr, pct, learnedCapMah)
        } else null
        val toFull = if (isCharging) {
            BatteryTelemetryMath.computeHoursToFull(chargeMah, learnedCapMah, curAvgMa.coerceAtLeast(curNowMa))
        } else null

        val snap = BatteryTelemetryState(
            levelPct = pct,
            isCharging = isCharging,
            chargeSource = chargeSrc,
            currentNowMa = curNowMa,
            currentAvgMa = curAvgMa,
            voltageMv = voltageMv,
            powerMw = powerMw,
            tempC = tempC,
            healthLabel = healthLabel,
            thermalStatus = thermal,
            chargeCounterMah = chargeMah,
            energyCounterMwh = energyNwh?.let { it / 1_000_000.0 },
            learnedCapacityMah = learnedCapMah,
            drainMahPerHr = drainMahPerHr,
            drainPctPerHr = drainPctPerHr,
            estimatedHoursRemaining = remHours,
            hoursToFull = toFull,
            activeTier = activeTier,
            history = historyBuf.toList(),
            subsystems = subsystems,
            tierDrains = tierStats.toMap(),
            lastUpdatedMs = now,
        )
        _state.value = snap
        return snap
    }
}
