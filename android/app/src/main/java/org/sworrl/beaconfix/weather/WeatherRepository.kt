package org.sworrl.beaconfix.weather

import android.content.Context
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.text.SimpleDateFormat
import java.util.Calendar
import java.util.Date
import java.util.Locale
import java.util.TimeZone
import java.util.concurrent.TimeUnit
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.math.max
import kotlin.math.roundToInt

@Singleton
class WeatherRepository @Inject constructor(
    @ApplicationContext private val ctx: Context
) {
    private val client = OkHttpClient.Builder()
        .connectTimeout(10, TimeUnit.SECONDS)
        .readTimeout(12, TimeUnit.SECONDS)
        .build()

    private val cacheFile = File(ctx.cacheDir, "weather_cache_v1.json")

    suspend fun fetch(
        lat: Double,
        lon: Double,
        place: String,
        sourceLabel: String,
        accuracyM: Double
    ): WeatherReport = withContext(Dispatchers.IO) {
        val omUrl = String.format(
            Locale.US,
            "https://api.open-meteo.com/v1/forecast?latitude=%.4f&longitude=%.4f" +
                "&hourly=temperature_2m,relative_humidity_2m,dew_point_2m,apparent_temperature," +
                "precipitation_probability,rain,showers,snowfall,weather_code,pressure_msl," +
                "cloud_cover,visibility,wind_speed_10m,wind_direction_10m,wind_gusts_10m,uv_index" +
                "&wind_speed_unit=kmh&timezone=auto&timeformat=unixtime&past_hours=24&forecast_hours=144",
            lat, lon
        )

        val omJson = getString(omUrl)
        runCatching {
            val envelope = JSONObject()
                .put("lat", lat)
                .put("lon", lon)
                .put("place", place)
                .put("ts", System.currentTimeMillis())
                .put("om", JSONObject(omJson))
            cacheFile.writeText(envelope.toString())
        }

        val alerts = if (inNwsArea(lat, lon)) {
            runCatching { fetchAlerts(lat, lon) }.getOrDefault(emptyList())
        } else {
            emptyList()
        }

        parseOpenMeteo(
            omJson = omJson,
            lat = lat,
            lon = lon,
            place = place,
            sourceLabel = sourceLabel,
            accuracyM = accuracyM,
            fetchedAtMs = System.currentTimeMillis(),
            alerts = alerts
        )
    }

    fun readCached(): WeatherReport? = runCatching {
        if (!cacheFile.exists()) return null
        val env = JSONObject(cacheFile.readText())
        val lat = env.optDouble("lat", Double.NaN)
        val lon = env.optDouble("lon", Double.NaN)
        if (lat.isNaN() || lon.isNaN()) return null
        val place = env.optString("place", "")
        val ts = env.optLong("ts", System.currentTimeMillis())
        val om = env.getJSONObject("om").toString()
        parseOpenMeteo(
            omJson = om,
            lat = lat,
            lon = lon,
            place = place,
            sourceLabel = "cached",
            accuracyM = 0.0,
            fetchedAtMs = ts,
            alerts = emptyList()
        )
    }.getOrNull()

    private fun fetchAlerts(lat: Double, lon: Double): List<WeatherAlertItem> {
        val url = String.format(Locale.US, "https://api.weather.gov/alerts/active?point=%.4f,%.4f", lat, lon)
        val req = Request.Builder()
            .url(url)
            .header("Accept", "application/geo+json")
            .header("User-Agent", "BeaconFix/3.13 (Android)")
            .build()
        val body = client.newCall(req).execute().use { resp ->
            if (!resp.isSuccessful) return emptyList()
            resp.body?.string().orEmpty()
        }
        val root = JSONObject(body)
        val features = root.optJSONArray("features") ?: return emptyList()
        val out = ArrayList<WeatherAlertItem>(features.length())
        for (i in 0 until minOf(5, features.length())) {
            val props = features.optJSONObject(i)?.optJSONObject("properties") ?: continue
            val event = props.optString("event", "Alert").ifBlank { "Alert" }
            val sev = props.optString("severity", "Moderate")
            val headline = props.optString("headline", "").ifBlank { props.optString("areaDesc", "") }
            val endsIso = props.optString("ends", "")
            out += WeatherAlertItem(
                event = event,
                severity = sev,
                headline = headline,
                ends = formatIsoShort(endsIso)
            )
        }
        return out
    }

    private fun getString(url: String): String {
        val req = Request.Builder()
            .url(url)
            .header("Accept", "application/json")
            .header("User-Agent", "BeaconFix/3.13 (Android)")
            .build()
        client.newCall(req).execute().use { resp ->
            if (!resp.isSuccessful) error("HTTP ${resp.code}")
            return resp.body?.string() ?: error("empty reply")
        }
    }

    private fun parseOpenMeteo(
        omJson: String,
        lat: Double,
        lon: Double,
        place: String,
        sourceLabel: String,
        accuracyM: Double,
        fetchedAtMs: Long,
        alerts: List<WeatherAlertItem>
    ): WeatherReport {
        val root = JSONObject(omJson)
        val h = root.getJSONObject("hourly")
        val timeArr = h.getJSONArray("time")
        val n = timeArr.length()
        val tsMs = ArrayList<Long>(n)
        for (i in 0 until n) tsMs += timeArr.getLong(i) * 1000L

        fun dblArr(key: String): List<Double?> {
            val arr = h.optJSONArray(key) ?: return List(n) { null }
            return List(n) { idx -> if (idx < arr.length() && !arr.isNull(idx)) arr.optDouble(idx) else null }
        }

        fun intArr(key: String): List<Int?> {
            val arr = h.optJSONArray(key) ?: return List(n) { null }
            return List(n) { idx -> if (idx < arr.length() && !arr.isNull(idx)) arr.optInt(idx) else null }
        }

        val temps = dblArr("temperature_2m")
        val rh = dblArr("relative_humidity_2m")
        val dew = dblArr("dew_point_2m")
        val feels = dblArr("apparent_temperature")
        val pop = dblArr("precipitation_probability")
        val rain = dblArr("rain")
        val showers = dblArr("showers")
        val snow = dblArr("snowfall")
        val wmo = intArr("weather_code")
        val pressure = dblArr("pressure_msl")
        val cloud = dblArr("cloud_cover")
        val vis = dblArr("visibility")
        val wind = dblArr("wind_speed_10m")
        val windDir = dblArr("wind_direction_10m")
        val gust = dblArr("wind_gusts_10m")
        val uv = dblArr("uv_index")

        val nowMs = System.currentTimeMillis()
        val i0 = WeatherMath.nowIndex(tsMs, nowMs, 1).coerceAtLeast(0)
        val baselineP = if (i0 >= 3) pressure[i0 - 3] else pressure.getOrNull(i0 + 3)
        val pTrend = if (i0 >= 3) {
            WeatherMath.pressureTrend(pressure[i0], baselineP)
        } else {
            // Forecast baseline lookahead flips sign for trend calculation
            WeatherMath.pressureTrend(pressure.getOrNull(i0 + 3), pressure[i0])
        }

        val curWmo = wmo[i0]
        val curPrecip = (rain[i0] ?: 0.0) + (showers[i0] ?: 0.0)
        val current = CurrentWeatherData(
            tempC = temps[i0] ?: 15.0,
            feelsC = feels[i0] ?: temps[i0] ?: 15.0,
            dewC = dew[i0],
            wmoCode = curWmo,
            condition = WeatherMath.wmoText(curWmo),
            windKmh = wind[i0] ?: 0.0,
            windDeg = windDir[i0],
            gustKmh = gust[i0],
            rh = (rh[i0] ?: 0.0).roundToInt(),
            pressureHpa = pressure[i0],
            pressureTrend = pTrend,
            uv = uv[i0],
            visibilityM = vis[i0],
            cloudPct = (cloud[i0] ?: 0.0).roundToInt(),
            precipMm = curPrecip,
            snowCm = snow[i0] ?: 0.0,
            popPct = pop[i0]?.roundToInt()
        )

        val hourlyList = ArrayList<HourWeather>(24)
        for (i in i0 until minOf(n, i0 + 24)) {
            val t = temps[i] ?: continue
            val sunAt = WeatherMath.computeSunMoon(tsMs[i], lat, lon)
            hourlyList += HourWeather(
                tsMs = tsMs[i],
                tempC = t,
                popPct = (pop[i] ?: 0.0).roundToInt(),
                precipMm = (rain[i] ?: 0.0) + (showers[i] ?: 0.0),
                snowCm = snow[i] ?: 0.0,
                windKmh = wind[i] ?: 0.0,
                wmoCode = wmo[i],
                condition = WeatherMath.wmoText(wmo[i]),
                isDay = sunAt.isDaytime,
                isNow = i == i0
            )
        }

        val dailyList = buildDaily(tsMs, temps, pop, rain, showers, snow, wmo, i0)
        val freeze = WeatherMath.analyzeFreeze(tsMs, temps, nowMs, 36, 1)
        val sunMoon = WeatherMath.computeSunMoon(nowMs, lat, lon)

        return WeatherReport(
            lat = lat,
            lon = lon,
            place = place,
            sourceLabel = sourceLabel,
            accuracyM = accuracyM,
            fetchedAtMs = fetchedAtMs,
            provider = "Open-Meteo",
            current = current,
            hourly = hourlyList,
            daily = dailyList,
            freeze = freeze,
            sunMoon = sunMoon,
            alerts = alerts
        )
    }

    private fun buildDaily(
        tsMs: List<Long>,
        temps: List<Double?>,
        pop: List<Double?>,
        rain: List<Double?>,
        showers: List<Double?>,
        snow: List<Double?>,
        wmo: List<Int?>,
        i0: Int
    ): List<DayWeather> {
        if (tsMs.isEmpty()) return emptyList()
        val cal = Calendar.getInstance()
        val dayFmt = SimpleDateFormat("yyyy-MM-dd", Locale.US)
        val labelFmt = SimpleDateFormat("EEE", Locale.US)

        val nowKey = dayFmt.format(Date(tsMs[i0]))
        var startIdx = i0
        while (startIdx > 0 && dayFmt.format(Date(tsMs[startIdx - 1])) == nowKey) {
            startIdx--
        }

        val buckets = LinkedHashMap<String, MutableList<Int>>()
        for (i in startIdx until tsMs.size) {
            val key = dayFmt.format(Date(tsMs[i]))
            buckets.getOrPut(key) { ArrayList(24) }.add(i)
        }

        val out = ArrayList<DayWeather>(5)
        for ((key, indices) in buckets) {
            if (out.size >= 5) break
            var hi = Double.NEGATIVE_INFINITY
            var lo = Double.POSITIVE_INFINITY
            var popMax = 0
            var precipSum = 0.0
            var snowSum = 0.0
            var worstCode: Int? = null
            var worstScore = -1.0

            for (idx in indices) {
                val t = temps[idx]
                if (t != null && !t.isNaN()) {
                    if (t > hi) hi = t
                    if (t < lo) lo = t
                }
                val p = (pop[idx] ?: 0.0).roundToInt()
                if (p > popMax) popMax = p
                val r = (rain[idx] ?: 0.0) + (showers[idx] ?: 0.0)
                val s = snow[idx] ?: 0.0
                precipSum += r
                snowSum += s

                val code = wmo[idx]
                cal.timeInMillis = tsMs[idx]
                val hr = cal.get(Calendar.HOUR_OF_DAY)
                val weight = if (hr in 9..18) 1.5 else 1.0
                val score = ((r + s * 2.0) * 10.0 + (code ?: 0) * 0.2) * weight
                if (score > worstScore) {
                    worstScore = score
                    worstCode = code
                }
            }

            if (key == nowKey && indices.size < 12) {
                val rollingEnd = tsMs[i0] + 86_400_000L
                for (i in i0 until tsMs.size) {
                    if (tsMs[i] > rollingEnd) break
                    val t = temps[i]
                    if (t != null && !t.isNaN()) {
                        if (t > hi) hi = t
                        if (t < lo) lo = t
                    }
                }
            }

            if (hi == Double.NEGATIVE_INFINITY) hi = 15.0
            if (lo == Double.POSITIVE_INFINITY) lo = hi
            val dayLabel = if (key == nowKey) "Today" else labelFmt.format(Date(tsMs[indices.first()]))

            out += DayWeather(
                tsMs = tsMs[indices.first()],
                label = dayLabel,
                hiC = hi,
                loC = lo,
                popMaxPct = popMax,
                precipMm = precipSum,
                snowCm = snowSum,
                wmoCode = worstCode,
                condition = WeatherMath.wmoText(worstCode),
                frostLevel = WeatherMath.frostLevel(lo)
            )
        }
        return out
    }

    private fun inNwsArea(lat: Double, lon: Double): Boolean =
        lat in 17.5..72.0 && lon in -179.9..-64.0

    private fun formatIsoShort(iso: String): String {
        if (iso.length < 16) return ""
        return runCatching {
            val tPart = iso.substring(11, 16)
            tPart
        }.getOrDefault("")
    }
}
