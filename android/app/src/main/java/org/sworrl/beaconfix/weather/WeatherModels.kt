package org.sworrl.beaconfix.weather

import java.text.SimpleDateFormat
import java.util.Calendar
import java.util.Date
import java.util.Locale
import java.util.TimeZone
import kotlin.math.PI
import kotlin.math.acos
import kotlin.math.asin
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.floor
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt
import kotlin.math.sin

enum class PressureTrend { STEADY, RISING, FALLING }

data class FreezeInfo(
    val hasFreeze: Boolean = false,
    val activeNow: Boolean = false,
    val hardFreeze: Boolean = false,
    val openEnded: Boolean = false,
    val startMs: Long = 0L,
    val thawMs: Long = 0L,
    val hoursUntil: Int = 0,
    val durationHours: Int = 0,
    val minC: Double? = null,
    val frostLevel: String = ""
)

data class SunMoonInfo(
    val riseMs: Long? = null,
    val setMs: Long? = null,
    val polar: String = "", // "", "day", "night"
    val dayLengthMinutes: Int = 0,
    val isDaytime: Boolean = true,
    val solarProgress: Double = 0.5, // 0..1 across day when isDaytime, 0..1 across night otherwise
    val moonName: String = "",
    val moonIlluminationPct: Int = 0
)

data class CurrentWeatherData(
    val tempC: Double,
    val feelsC: Double,
    val dewC: Double?,
    val wmoCode: Int?,
    val condition: String,
    val windKmh: Double,
    val windDeg: Double?,
    val gustKmh: Double?,
    val rh: Int,
    val pressureHpa: Double?,
    val pressureTrend: PressureTrend,
    val uv: Double?,
    val visibilityM: Double?,
    val cloudPct: Int,
    val precipMm: Double,
    val snowCm: Double,
    val popPct: Int?
)

data class HourWeather(
    val tsMs: Long,
    val tempC: Double,
    val popPct: Int,
    val precipMm: Double,
    val snowCm: Double,
    val windKmh: Double,
    val wmoCode: Int?,
    val condition: String,
    val isDay: Boolean,
    val isNow: Boolean
)

data class DayWeather(
    val tsMs: Long,
    val label: String,
    val hiC: Double,
    val loC: Double,
    val popMaxPct: Int,
    val precipMm: Double,
    val snowCm: Double,
    val wmoCode: Int?,
    val condition: String,
    val frostLevel: String
)

data class WeatherAlertItem(
    val event: String,
    val severity: String,
    val headline: String,
    val ends: String
)

data class WeatherReport(
    val lat: Double,
    val lon: Double,
    val place: String,
    val sourceLabel: String,
    val accuracyM: Double,
    val fetchedAtMs: Long,
    val provider: String,
    val current: CurrentWeatherData,
    val hourly: List<HourWeather>,
    val daily: List<DayWeather>,
    val freeze: FreezeInfo,
    val sunMoon: SunMoonInfo,
    val alerts: List<WeatherAlertItem>
)

object WeatherMath {
    const val FREEZE_THRESHOLD_C = 0.25       // <= 32.4 F (anything displaying as <= 32 F / 0 C)
    const val HARD_FREEZE_THRESHOLD_C = -2.2  // <= 28 F
    const val FROST_THRESHOLD_C = 2.0

    private val compass16 = arrayOf(
        "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE",
        "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW"
    )

    private val moonNames = arrayOf(
        "New moon", "Waxing crescent", "First quarter", "Waxing gibbous",
        "Full moon", "Waning gibbous", "Last quarter", "Waning crescent"
    )

    fun cToF(c: Double): Double = c * 9.0 / 5.0 + 32.0

    fun formatTemp(c: Double, imperial: Boolean, withUnit: Boolean = true): String {
        val v = (if (imperial) cToF(c) else c).roundToInt()
        return if (withUnit) if (imperial) "$v°F" else "$v°C" else "$v°"
    }

    fun formatWind(kmh: Double, imperial: Boolean): String =
        if (imperial) "${(kmh * 0.621371).roundToInt()} mph" else "${kmh.roundToInt()} km/h"

    fun formatPressure(hpa: Double, imperial: Boolean): String =
        if (imperial) String.format(Locale.US, "%.2f inHg", hpa * 0.02953) else "${hpa.roundToInt()} hPa"

    fun windCompass(deg: Double?): String {
        if (deg == null || deg.isNaN()) return ""
        val norm = ((deg % 360.0) + 360.0) % 360.0
        return compass16[((norm / 22.5).roundToInt()) % 16]
    }

    fun frostLevel(tempC: Double?): String {
        if (tempC == null || tempC.isNaN()) return ""
        return when {
            tempC <= HARD_FREEZE_THRESHOLD_C -> "hard freeze"
            tempC <= FREEZE_THRESHOLD_C -> "freeze"
            tempC <= FROST_THRESHOLD_C -> "frost"
            else -> ""
        }
    }

    fun pressureTrend(currentHpa: Double?, baselineHpa: Double?): PressureTrend {
        if (currentHpa == null || baselineHpa == null || currentHpa.isNaN() || baselineHpa.isNaN()) {
            return PressureTrend.STEADY
        }
        val delta = currentHpa - baselineHpa
        return when {
            delta >= 1.0 -> PressureTrend.RISING
            delta <= -1.0 -> PressureTrend.FALLING
            else -> PressureTrend.STEADY
        }
    }

    fun nowIndex(tsMs: List<Long>, nowMs: Long = System.currentTimeMillis(), stepHours: Int = 1): Int {
        if (tsMs.isEmpty()) return -1
        val half = max(1, stepHours) * 1_800_000.0
        var best = 0
        for (i in tsMs.indices) {
            if (tsMs[i] <= nowMs + half) best = i else break
        }
        return best
    }

    fun analyzeFreeze(
        tsMs: List<Long>,
        tempsC: List<Double?>,
        nowMs: Long = System.currentTimeMillis(),
        lookaheadHours: Int = 36,
        stepHours: Int = 1
    ): FreezeInfo {
        val i0 = nowIndex(tsMs, nowMs, stepHours)
        if (i0 < 0 || tsMs.size != tempsC.size) return FreezeInfo()

        val horizonMs = nowMs + max(6, lookaheadHours) * 3_600_000L
        var startIdx = -1
        for (i in i0 until tsMs.size) {
            if (tsMs[i] > horizonMs) break
            val t = tempsC[i]
            if (t != null && !t.isNaN() && t <= FREEZE_THRESHOLD_C) {
                startIdx = i
                break
            }
        }
        if (startIdx < 0) return FreezeInfo()

        val activeNow = startIdx == i0
        var minC = Double.MAX_VALUE
        var lastFreezeIdx = startIdx
        var thawIdx = tsMs.size
        var nulls = 0

        for (j in startIdx until tsMs.size) {
            val t = tempsC[j]
            if (t != null && !t.isNaN()) {
                nulls = 0
                if (t <= FREEZE_THRESHOLD_C) {
                    if (t < minC) minC = t
                    lastFreezeIdx = j
                } else {
                    thawIdx = j
                    break
                }
            } else if (++nulls >= 2) {
                thawIdx = j
                break
            }
        }

        val stepMs = max(1, stepHours) * 3_600_000L
        val startTs = tsMs[startIdx]
        val thawTs = if (thawIdx < tsMs.size) tsMs[thawIdx] else tsMs[lastFreezeIdx] + stepMs
        val effectiveStartMs = if (activeNow) min(thawTs - 1_800_000L, max(startTs, nowMs)) else startTs
        val durationHours = max(max(1, stepHours), ((thawTs - effectiveStartMs) / 3_600_000.0).roundToInt())
        val hoursUntil = if (activeNow) 0 else max(1, ((startTs - nowMs) / 3_600_000.0).roundToInt())
        val hardFreeze = minC <= HARD_FREEZE_THRESHOLD_C
        val openEnded = thawIdx >= tsMs.size

        return FreezeInfo(
            hasFreeze = true,
            activeNow = activeNow,
            hardFreeze = hardFreeze,
            openEnded = openEnded,
            startMs = startTs,
            thawMs = thawTs,
            hoursUntil = hoursUntil,
            durationHours = durationHours,
            minC = if (minC == Double.MAX_VALUE) null else minC,
            frostLevel = frostLevel(if (minC == Double.MAX_VALUE) null else minC)
        )
    }

    fun formatFreezeSummary(freeze: FreezeInfo, imperial: Boolean, clock24: Boolean): String {
        if (!freeze.hasFreeze) return ""
        val threshold = if (imperial) "32°F" else "0°C"
        val dur = if (freeze.openEnded) "${freeze.durationHours}h+" else "${freeze.durationHours}h"
        val low = freeze.minC?.let { formatTemp(it, imperial) } ?: ""
        return if (freeze.activeNow) {
            if (freeze.openEnded) "Freezing now · $dur (low $low)"
            else "Freezing now · $dur left (thaw ${formatClock(freeze.thawMs, clock24)})"
        } else {
            val start = formatClock(freeze.startMs, clock24)
            if (freeze.openEnded) "≤$threshold at $start for $dur (low $low)"
            else "≤$threshold $start–${formatClock(freeze.thawMs, clock24)} ($dur · low $low)"
        }
    }

    fun formatClock(ms: Long, clock24: Boolean): String {
        val pattern = if (clock24) "HH:mm" else "h:mm a"
        return SimpleDateFormat(pattern, Locale.US).format(Date(ms))
    }

    fun formatHour(ms: Long, clock24: Boolean): String {
        val pattern = if (clock24) "HH:00" else "ha"
        return SimpleDateFormat(pattern, Locale.US).format(Date(ms)).lowercase(Locale.US)
    }

    fun computeSunMoon(nowMs: Long, lat: Double, lon: Double): SunMoonInfo {
        val rad = PI / 180.0
        val cal = Calendar.getInstance().apply { timeInMillis = nowMs }
        val offsetMs = cal.timeZone.getOffset(nowMs).toLong()
        val localMidnightMs = Calendar.getInstance(cal.timeZone).apply {
            set(cal.get(Calendar.YEAR), cal.get(Calendar.MONTH), cal.get(Calendar.DAY_OF_MONTH), 0, 0, 0)
            set(Calendar.MILLISECOND, 0)
        }.timeInMillis
        val noonUtcMs = localMidnightMs + 12 * 3_600_000L
        val jd = noonUtcMs / 86_400_000.0 + 2440587.5
        val n = jd - 2451545.0
        val m = (357.5291 + 0.98560028 * n) % 360.0
        val c = 1.9148 * sin(m * rad) + 0.02 * sin(2 * m * rad) + 0.0003 * sin(3 * m * rad)
        val l = (m + c + 180.0 + 102.9372) % 360.0
        val decl = asin(sin(l * rad) * sin(23.4397 * rad))
        val cosH = (cos(90.833 * rad) - sin(lat * rad) * sin(decl)) / (cos(lat * rad) * cos(decl))

        // Synodic moon phase
        val synodic = 29.530588853
        val moonRefMs = 947_182_440_000L // 2000-01-06T18:14:00Z
        val age = (((nowMs - moonRefMs) / 86_400_000.0) % synodic + synodic) % synodic
        val frac = age / synodic
        val illum = ((1.0 - cos(frac * 2.0 * PI)) / 2.0 * 100.0).roundToInt()
        val moonName = moonNames[((frac * 8.0).roundToInt()) % 8]

        if (cosH > 1.0) {
            return SunMoonInfo(polar = "night", isDaytime = false, solarProgress = 0.5, moonName = moonName, moonIlluminationPct = illum)
        }
        if (cosH < -1.0) {
            return SunMoonInfo(polar = "day", dayLengthMinutes = 24 * 60, isDaytime = true, solarProgress = 0.5, moonName = moonName, moonIlluminationPct = illum)
        }

        val hDeg = acos(cosH) / rad
        val doy = cal.get(Calendar.DAY_OF_YEAR).toDouble()
        val b = 2.0 * PI * (doy - 81.0) / 364.0
        val eot = 9.87 * sin(2 * b) - 7.53 * cos(b) - 1.5 * sin(b)
        val transitUtcHours = 12.0 - lon / 15.0 - eot / 60.0
        val riseUtcHours = transitUtcHours - hDeg / 15.0
        val setUtcHours = transitUtcHours + hDeg / 15.0

        val utcMidnightMs = Calendar.getInstance(TimeZone.getTimeZone("UTC")).apply {
            set(cal.get(Calendar.YEAR), cal.get(Calendar.MONTH), cal.get(Calendar.DAY_OF_MONTH), 0, 0, 0)
            set(Calendar.MILLISECOND, 0)
        }.timeInMillis
        val riseMs = utcMidnightMs + (riseUtcHours * 3_600_000.0).toLong()
        val setMs = utcMidnightMs + (setUtcHours * 3_600_000.0).toLong()
        val dayLenMin = max(0, ((setMs - riseMs) / 60_000.0).roundToInt())
        val isDay = nowMs in riseMs..setMs
        val progress = if (isDay) {
            ((nowMs - riseMs).toDouble() / max(1L, setMs - riseMs).toDouble()).coerceIn(0.0, 1.0)
        } else {
            val nightMs = max(1L, 86_400_000L - (setMs - riseMs))
            val elapsed = if (nowMs > setMs) nowMs - setMs else (86_400_000L - (setMs - localMidnightMs)) + (nowMs - localMidnightMs)
            (elapsed.toDouble() / nightMs.toDouble()).coerceIn(0.0, 1.0)
        }

        // Unused offsetMs suppress check
        @Suppress("UNUSED_VARIABLE") val _ignore = atan2(0.0, offsetMs.toDouble())

        return SunMoonInfo(
            riseMs = riseMs,
            setMs = setMs,
            dayLengthMinutes = dayLenMin,
            isDaytime = isDay,
            solarProgress = progress,
            moonName = moonName,
            moonIlluminationPct = illum
        )
    }

    fun wmoText(code: Int?): String = when (code) {
        0 -> "Clear"
        1 -> "Mostly clear"
        2 -> "Partly cloudy"
        3 -> "Overcast"
        45, 48 -> "Fog"
        51, 53, 55 -> "Drizzle"
        56, 57 -> "Freezing drizzle"
        61 -> "Light rain"
        63 -> "Rain"
        65 -> "Heavy rain"
        66, 67 -> "Freezing rain"
        71 -> "Light snow"
        73 -> "Snow"
        75 -> "Heavy snow"
        77 -> "Snow grains"
        80 -> "Showers"
        81 -> "Heavy showers"
        82 -> "Violent showers"
        85 -> "Snow showers"
        86 -> "Heavy snow showers"
        95 -> "Thunderstorms"
        96, 99 -> "Thunderstorms, hail"
        else -> "Fair"
    }

    fun windyEmbedUrl(lat: Double, lon: Double, zoom: Int, imperial: Boolean, overlay: String): String {
        val metricRain = if (imperial) "in" else "mm"
        val metricTemp = if (imperial) "%C2%B0F" else "%C2%B0C"
        val metricWind = if (imperial) "mph" else "km%2Fh"
        return String.format(
            Locale.US,
            "https://embed.windy.com/embed.html?type=map&location=coordinates&metricRain=%s&metricTemp=%s&metricWind=%s" +
                "&lat=%.4f&lon=%.4f&zoom=%d&overlay=%s&level=surface&calendar=now&detail=true&detailLat=%.4f&detailLon=%.4f&marker=true",
            metricRain, metricTemp, metricWind, lat, lon, zoom, overlay, lat, lon
        )
    }
}
