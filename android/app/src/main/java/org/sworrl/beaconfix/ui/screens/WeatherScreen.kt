package org.sworrl.beaconfix.ui.screens

import android.annotation.SuppressLint
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.compose.foundation.background
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.adaptive.currentWindowAdaptiveInfo
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.window.core.layout.WindowWidthSizeClass
import org.sworrl.beaconfix.ui.Chip
import org.sworrl.beaconfix.ui.EmptyState
import org.sworrl.beaconfix.ui.InfoCard
import org.sworrl.beaconfix.ui.Units
import org.sworrl.beaconfix.ui.ago
import org.sworrl.beaconfix.ui.theme.Cyan
import org.sworrl.beaconfix.ui.theme.Gold
import org.sworrl.beaconfix.ui.theme.Green
import org.sworrl.beaconfix.ui.theme.Orange
import org.sworrl.beaconfix.ui.theme.Red
import org.sworrl.beaconfix.ui.theme.Slate
import org.sworrl.beaconfix.weather.PressureTrend
import org.sworrl.beaconfix.weather.SunMoonInfo
import org.sworrl.beaconfix.weather.WeatherMath
import org.sworrl.beaconfix.weather.WeatherReport
import org.sworrl.beaconfix.weather.WeatherViewModel
import kotlin.math.abs

private val RADAR_LAYERS = listOf(
    "radar" to "Radar",
    "satellite" to "Satellite",
    "wind" to "Wind",
    "gust" to "Gusts",
    "temp" to "Temp",
    "rain" to "Rain",
    "snowAccu" to "Snow",
    "clouds" to "Clouds",
    "pressure" to "Pressure"
)

@Composable
fun WeatherScreen(vm: WeatherViewModel = hiltViewModel()) {
    val ui by vm.ui.collectAsStateWithLifecycle()
    val imperial by Units.state.collectAsStateWithLifecycle()
    val wide = currentWindowAdaptiveInfo().windowSizeClass.windowWidthSizeClass != WindowWidthSizeClass.COMPACT
    var phoneTab by remember { mutableIntStateOf(0) } // 0 = Forecast, 1 = Live Radar

    val report = ui.report
    if (report == null) {
        Column(Modifier.fillMaxSize().padding(16.dp)) {
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                Text("Weather & Radar", style = MaterialTheme.typography.headlineMedium)
                TextButton(onClick = { vm.refresh(true) }) { Text(if (ui.loading) "…" else "↻") }
            }
            EmptyState(
                icon = "⛅",
                title = if (ui.loading) "Loading forecast…" else "Waiting for a location fix",
                body = ui.error.ifBlank { "Turn the collector on or link a PC so BeaconFix knows where to fetch weather and radar." },
                action = "Retry",
                onAction = { vm.refresh(true) }
            )
        }
        return
    }

    if (wide) {
        // Desktop / Tablet / Split-screen adaptive two-pane view: Forecast left, Live Windy Radar right
        Row(Modifier.fillMaxSize()) {
            Column(
                Modifier
                    .weight(1f)
                    .fillMaxHeight()
                    .verticalScroll(rememberScrollState())
                    .padding(vertical = 8.dp)
            ) {
                WeatherForecastPane(report, ui.loading, ui.error, imperial, ui.clock24) { vm.refresh(true) }
            }
            Column(
                Modifier
                    .weight(1.15f)
                    .fillMaxHeight()
                    .padding(top = 8.dp, end = 12.dp, bottom = 12.dp)
            ) {
                WindyRadarPane(
                    lat = report.lat,
                    lon = report.lon,
                    imperial = imperial,
                    selectedOverlay = ui.radarOverlay,
                    onSelectOverlay = vm::selectRadarOverlay,
                    modifier = Modifier.fillMaxSize()
                )
            }
        }
    } else {
        Column(Modifier.fillMaxSize()) {
            Row(
                Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 6.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text("Weather", style = MaterialTheme.typography.headlineMedium, modifier = Modifier.weight(1f))
                FilterChip(selected = phoneTab == 0, onClick = { phoneTab = 0 }, label = { Text("Forecast") })
                FilterChip(selected = phoneTab == 1, onClick = { phoneTab = 1 }, label = { Text("Live Radar") })
            }
            if (phoneTab == 0) {
                Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(bottom = 12.dp)) {
                    WeatherForecastPane(report, ui.loading, ui.error, imperial, ui.clock24) { vm.refresh(true) }
                }
            } else {
                WindyRadarPane(
                    lat = report.lat,
                    lon = report.lon,
                    imperial = imperial,
                    selectedOverlay = ui.radarOverlay,
                    onSelectOverlay = vm::selectRadarOverlay,
                    modifier = Modifier.fillMaxSize().padding(horizontal = 12.dp, vertical = 6.dp)
                )
            }
        }
    }
}

@Composable
private fun WeatherForecastPane(
    report: WeatherReport,
    loading: Boolean,
    error: String,
    imperial: Boolean,
    clock24: Boolean,
    onRefresh: () -> Unit
) {
    val cur = report.current
    val today = report.daily.firstOrNull()
    val loC = today?.loC ?: (cur.tempC - 4.0)
    val hiC = today?.hiC ?: (cur.tempC + 4.0)
    val tempF = WeatherMath.cToF(cur.tempC)
    val feelsDiffF = abs(WeatherMath.cToF(cur.feelsC) - tempF)

    // Hero card
    InfoCard(report.place.ifBlank { "%.4f, %.4f".format(report.lat, report.lon) }) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            Text(
                text = WeatherMath.formatTemp(cur.tempC, imperial),
                style = MaterialTheme.typography.displaySmall,
                fontWeight = FontWeight.Bold,
                color = tempColor(tempF)
            )
            Column(Modifier.weight(1f)) {
                Text(cur.condition, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
                val feelsNote = if (feelsDiffF >= 3.0) {
                    "Feels like ${WeatherMath.formatTemp(cur.feelsC, imperial)} · "
                } else ""
                Text(
                    text = "${feelsNote}H ${WeatherMath.formatTemp(hiC, imperial, false)}  L ${WeatherMath.formatTemp(loC, imperial, false)}",
                    color = Slate,
                    style = MaterialTheme.typography.bodySmall
                )
            }
            TextButton(onClick = onRefresh) { Text(if (loading) "…" else "↻") }
        }

        // Daily Hi/Lo thermal bar with current dot + 32F freeze tick
        ThermalRangeBar(curC = cur.tempC, loC = loC, hiC = hiC, imperial = imperial)

        Spacer(Modifier.height(4.dp))

        // Day-to-Night solar progress bar
        SolarProgressBar(sunMoon = report.sunMoon, clock24 = clock24)

        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            Text("${report.provider} · ${ago(report.fetchedAtMs)}", color = Slate, style = MaterialTheme.typography.labelSmall)
            Text(
                text = if (report.accuracyM > 0) "${report.sourceLabel.uppercase()} · ±${report.accuracyM.toInt()} m" else report.sourceLabel.uppercase(),
                color = Slate,
                style = MaterialTheme.typography.labelSmall
            )
        }
        if (error.isNotBlank()) {
            Text(error, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
        }
    }

    // Alerts
    for (alert in report.alerts) {
        val critical = alert.severity.equals("Extreme", true) || alert.severity.equals("Severe", true)
        val tint = if (critical) Red else Orange
        Card(
            modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 4.dp),
            colors = CardDefaults.cardColors(containerColor = tint.copy(alpha = 0.14f))
        ) {
            Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                    Chip(alert.severity.uppercase(), tint)
                    Text(alert.event + if (alert.ends.isNotBlank()) " · until ${alert.ends}" else "", fontWeight = FontWeight.Bold)
                }
                if (alert.headline.isNotBlank()) {
                    Text(alert.headline, style = MaterialTheme.typography.bodySmall, color = Slate)
                }
            }
        }
    }

    // Freeze window banner
    if (report.freeze.hasFreeze) {
        val tint = if (report.freeze.hardFreeze) Red else Cyan
        Card(
            modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 4.dp),
            colors = CardDefaults.cardColors(containerColor = tint.copy(alpha = 0.14f))
        ) {
            Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                    Chip(if (report.freeze.hardFreeze) "HARD FREEZE" else "FREEZE WINDOW", tint)
                    Text(
                        text = WeatherMath.formatFreezeSummary(report.freeze, imperial, clock24),
                        fontWeight = FontWeight.SemiBold,
                        style = MaterialTheme.typography.bodyMedium
                    )
                }
            }
        }
    }

    // 8-hour strip
    InfoCard("Hourly forecast") {
        Row(
            Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),
            horizontalArrangement = Arrangement.spacedBy(12.dp)
        ) {
            for (h in report.hourly.take(12)) {
                Column(horizontalAlignment = Alignment.CenterHorizontally, modifier = Modifier.width(52.dp)) {
                    Text(
                        text = if (h.isNow) "Now" else WeatherMath.formatHour(h.tsMs, clock24),
                        style = MaterialTheme.typography.labelSmall,
                        color = if (h.isNow) Cyan else Slate,
                        fontWeight = if (h.isNow) FontWeight.Bold else FontWeight.Normal
                    )
                    Spacer(Modifier.height(4.dp))
                    Text(
                        text = WeatherMath.formatTemp(h.tempC, imperial, false),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.Bold,
                        color = tempColor(WeatherMath.cToF(h.tempC))
                    )
                    Text(
                        text = if (h.popPct >= 10) "${h.popPct}%" else " ",
                        style = MaterialTheme.typography.labelSmall,
                        color = Cyan
                    )
                }
            }
        }
    }

    // Metrics grid
    InfoCard("Conditions") {
        val dir = WeatherMath.windCompass(cur.windDeg)
        val gustTxt = cur.gustKmh?.takeIf { it > cur.windKmh + 5 }?.let { " (gusts ${WeatherMath.formatWind(it, imperial)})" } ?: ""
        val pText = cur.pressureHpa?.let {
            val arrow = when (cur.pressureTrend) {
                PressureTrend.RISING -> " ↑ rising"
                PressureTrend.FALLING -> " ↓ falling"
                PressureTrend.STEADY -> " → steady"
            }
            WeatherMath.formatPressure(it, imperial) + arrow
        } ?: "—"

        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            MetricBox("WIND", "$dir ${WeatherMath.formatWind(cur.windKmh, imperial)}$gustTxt", Modifier.weight(1f))
            MetricBox(
                "HUMIDITY / DEW",
                "${cur.rh}% · Dew ${cur.dewC?.let { WeatherMath.formatTemp(it, imperial, false) } ?: "—"}",
                Modifier.weight(1f)
            )
        }
        Spacer(Modifier.height(6.dp))
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            MetricBox("PRESSURE", pText, Modifier.weight(1f))
            val uvTxt = cur.uv?.let { "UV ${it.toInt()}" } ?: "UV —"
            MetricBox("UV & CLOUDS", "$uvTxt · ${cur.cloudPct}% cloud", Modifier.weight(1f))
        }
    }

    // 5-day forecast
    if (report.daily.isNotEmpty()) {
        InfoCard("5-day outlook") {
            for (d in report.daily) {
                Row(
                    Modifier.fillMaxWidth().padding(vertical = 4.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Text(d.label, modifier = Modifier.width(52.dp), fontWeight = FontWeight.SemiBold)
                    Text(d.condition, modifier = Modifier.weight(1f), color = Slate, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    if (d.frostLevel == "freeze" || d.frostLevel == "hard freeze") {
                        Chip("❄", Cyan)
                    } else if (d.popMaxPct >= 20) {
                        Text("${d.popMaxPct}%", color = Cyan, style = MaterialTheme.typography.labelSmall)
                    }
                    Text(
                        text = WeatherMath.formatTemp(d.loC, imperial, false),
                        color = tempColor(WeatherMath.cToF(d.loC)),
                        fontWeight = FontWeight.Medium,
                        modifier = Modifier.width(34.dp)
                    )
                    Text(
                        text = WeatherMath.formatTemp(d.hiC, imperial, false),
                        color = tempColor(WeatherMath.cToF(d.hiC)),
                        fontWeight = FontWeight.Bold,
                        modifier = Modifier.width(34.dp)
                    )
                }
            }
        }
    }
}

@Composable
private fun MetricBox(label: String, value: String, modifier: Modifier = Modifier) {
    Surface(
        modifier = modifier,
        shape = RoundedCornerShape(8.dp),
        color = MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.4f)
    ) {
        Column(Modifier.padding(10.dp)) {
            Text(label, style = MaterialTheme.typography.labelSmall, color = Slate, fontWeight = FontWeight.Bold)
            Spacer(Modifier.height(2.dp))
            Text(value, style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}

@Composable
fun ThermalRangeBar(curC: Double, loC: Double, hiC: Double, imperial: Boolean) {
    val curF = WeatherMath.cToF(curC)
    val loF = minOf(WeatherMath.cToF(loC), WeatherMath.cToF(hiC))
    val hiF = maxOf(WeatherMath.cToF(loC), WeatherMath.cToF(hiC))
    val span = maxOf(1.0, hiF - loF)
    val ratio = ((curF - loF) / span).toFloat().coerceIn(0f, 1f)
    val crossesFreeze = loF <= 32.0 && hiF > 32.0
    val freezeRatio = ((32.0 - loF) / span).toFloat().coerceIn(0f, 1f)

    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        Text(WeatherMath.formatTemp(loC, imperial, false), color = tempColor(loF), style = MaterialTheme.typography.labelMedium, fontWeight = FontWeight.Bold)
        BoxWithConstraints(Modifier.weight(1f).height(10.dp), contentAlignment = Alignment.CenterStart) {
            val w = maxWidth
            Box(
                Modifier
                    .fillMaxWidth()
                    .height(5.dp)
                    .clip(RoundedCornerShape(3.dp))
                    .background(Brush.horizontalGradient(listOf(tempColor(loF), tempColor(hiF))))
            )
            if (crossesFreeze) {
                Box(
                    Modifier
                        .offset(x = w * freezeRatio - 1.dp)
                        .width(2.dp)
                        .height(9.dp)
                        .background(Color(0xFF67E8F9), RoundedCornerShape(1.dp))
                )
            }
            val dotOffset = with(LocalDensity.current) { w * ratio - 4.5.dp }
            Box(
                Modifier
                    .offset(x = dotOffset)
                    .size(9.dp)
                    .clip(CircleShape)
                    .background(Color.White)
            )
        }
        Text(WeatherMath.formatTemp(hiC, imperial, false), color = tempColor(hiF), style = MaterialTheme.typography.labelMedium, fontWeight = FontWeight.Bold)
    }
}

@Composable
fun SolarProgressBar(sunMoon: SunMoonInfo, clock24: Boolean) {
    val riseText = when {
        sunMoon.polar == "day" -> "24h"
        sunMoon.polar == "night" -> "Polar"
        sunMoon.riseMs != null -> WeatherMath.formatClock(sunMoon.riseMs, clock24)
        else -> "--:--"
    }
    val setText = when {
        sunMoon.polar == "day" -> "day"
        sunMoon.polar == "night" -> "night"
        sunMoon.setMs != null -> WeatherMath.formatClock(sunMoon.setMs, clock24)
        else -> "--:--"
    }
    val ratio = sunMoon.solarProgress.toFloat().coerceIn(0f, 1f)
    val gradient = if (sunMoon.isDaytime) {
        listOf(Color(0xFFFDE047), Color(0xFF38BDF8), Color(0xFFFB923C), Color(0xFF818CF8))
    } else {
        listOf(Color(0xFF818CF8), Color(0xFF312E81), Color(0xFFFBBF24))
    }

    Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Text("↑ $riseText", color = Gold, style = MaterialTheme.typography.labelSmall, fontWeight = FontWeight.Medium)
            BoxWithConstraints(Modifier.weight(1f).height(10.dp), contentAlignment = Alignment.CenterStart) {
                val w = maxWidth
                Box(
                    Modifier
                        .fillMaxWidth()
                        .height(5.dp)
                        .clip(RoundedCornerShape(3.dp))
                        .background(Brush.horizontalGradient(gradient))
                )
                Box(
                    Modifier
                        .offset(x = w * ratio - 4.5.dp)
                        .size(9.dp)
                        .clip(CircleShape)
                        .background(if (sunMoon.isDaytime) Color(0xFFFEF08A) else Color(0xFFE0E7FF))
                )
            }
            Text("↓ $setText", color = Orange, style = MaterialTheme.typography.labelSmall, fontWeight = FontWeight.Medium)
        }
        val dayLen = if (sunMoon.dayLengthMinutes > 0) "${sunMoon.dayLengthMinutes / 60}h ${sunMoon.dayLengthMinutes % 60}m daylight" else sunMoon.polar
        Text("$dayLen · ${sunMoon.moonName} (${sunMoon.moonIlluminationPct}% lit)", color = Slate, style = MaterialTheme.typography.labelSmall)
    }
}

@SuppressLint("SetJavaScriptEnabled")
@Composable
private fun WindyRadarPane(
    lat: Double,
    lon: Double,
    imperial: Boolean,
    selectedOverlay: String,
    onSelectOverlay: (String) -> Unit,
    modifier: Modifier = Modifier
) {
    var reloadNonce by remember { mutableIntStateOf(0) }
    var lastLoadedUrl by remember { mutableStateOf("") }
    val url = remember(lat, lon, imperial, selectedOverlay, reloadNonce) {
        WeatherMath.windyEmbedUrl(lat, lon, zoom = 8, imperial = imperial, overlay = selectedOverlay)
    }

    Column(modifier = modifier) {
        Row(
            Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(bottom = 6.dp),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            for ((key, label) in RADAR_LAYERS) {
                FilterChip(
                    selected = selectedOverlay == key,
                    onClick = { onSelectOverlay(key) },
                    label = { Text(label) }
                )
            }
            TextButton(onClick = { reloadNonce++ }) { Text("Reload") }
        }
        Surface(
            modifier = Modifier.fillMaxSize().clip(RoundedCornerShape(12.dp)),
            shape = RoundedCornerShape(12.dp),
            color = Color(0xFF0B1322)
        ) {
            AndroidView(
                modifier = Modifier.fillMaxSize(),
                factory = { ctx ->
                    WebView(ctx).apply {
                        settings.javaScriptEnabled = true
                        settings.domStorageEnabled = true
                        setBackgroundColor(android.graphics.Color.rgb(11, 19, 34))
                        webViewClient = WebViewClient()
                        lastLoadedUrl = url
                        loadUrl(url)
                    }
                },
                update = { web ->
                    if (lastLoadedUrl != url) {
                        lastLoadedUrl = url
                        web.loadUrl(url)
                    }
                }
            )
        }
    }
}

fun tempColor(tempF: Double): Color = when {
    tempF <= 20.0 -> Color(0xFF67E8F9)
    tempF <= 32.0 -> Color(0xFF7DD3FC)
    tempF <= 48.0 -> Color(0xFF99F6E4)
    tempF <= 62.0 -> Color(0xFFFEF08A)
    tempF <= 76.0 -> Color(0xFFFCD34D)
    tempF <= 88.0 -> Color(0xFFFB923C)
    else -> Color(0xFFF87171)
}
