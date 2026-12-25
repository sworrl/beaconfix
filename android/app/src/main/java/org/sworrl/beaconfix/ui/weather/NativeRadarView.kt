package org.sworrl.beaconfix.ui.weather

import android.graphics.Color as AColor
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.MyLocation
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.longOrNull
import okhttp3.OkHttpClient
import okhttp3.Request
import org.osmdroid.tileprovider.MapTileProviderBasic
import org.osmdroid.tileprovider.tilesource.OnlineTileSourceBase
import org.osmdroid.tileprovider.tilesource.TileSourceFactory
import org.osmdroid.util.GeoPoint
import org.osmdroid.util.MapTileIndex
import org.osmdroid.views.MapView
import org.osmdroid.views.overlay.TilesOverlay
import org.sworrl.beaconfix.ui.theme.Slate
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

data class RadarFrame(val timeSec: Long, val path: String, val isSatellite: Boolean)

private val radarHttp = OkHttpClient()
private val radarJson = Json { ignoreUnknownKeys = true }

private suspend fun fetchRainViewerFrames(): Pair<List<RadarFrame>, List<RadarFrame>> = withContext(Dispatchers.IO) {
    runCatching {
        val req = Request.Builder().url("https://api.rainviewer.com/public/weather-maps.json").build()
        radarHttp.newCall(req).execute().use { resp ->
            val body = resp.body?.string().orEmpty()
            val root = radarJson.parseToJsonElement(body).jsonObject
            val host = root["host"]?.jsonPrimitive?.content ?: "https://tilecache.rainviewer.com"
            val radarPast = root["radar"]?.jsonObject?.get("past")?.jsonArray.orEmpty()
            val radarNow = root["radar"]?.jsonObject?.get("nowcast")?.jsonArray.orEmpty()
            val satArr = root["satellite"]?.jsonObject?.get("infrared")?.jsonArray.orEmpty()
            val precip = (radarPast + radarNow).mapNotNull { el ->
                val o = el.jsonObject
                val t = o["time"]?.jsonPrimitive?.longOrNull ?: return@mapNotNull null
                val p = o["path"]?.jsonPrimitive?.content ?: return@mapNotNull null
                RadarFrame(t, "$host$p/256/{z}/{x}/{y}/2/1_1.png", false)
            }
            val sat = satArr.mapNotNull { el ->
                val o = el.jsonObject
                val t = o["time"]?.jsonPrimitive?.longOrNull ?: return@mapNotNull null
                val p = o["path"]?.jsonPrimitive?.content ?: return@mapNotNull null
                RadarFrame(t, "$host$p/256/{z}/{x}/{y}/0/0_0.png", true)
            }
            precip to sat
        }
    }.getOrDefault(emptyList<RadarFrame>() to emptyList())
}

/**
 * 100% native osmdroid weather radar pane (zero WebView).
 * Streams live animated RainViewer precipitation radar and satellite IR frames.
 */
@Composable
fun NativeRadarPane(
    lat: Double,
    lon: Double,
    modifier: Modifier = Modifier,
) {
    var precipFrames by remember { mutableStateOf<List<RadarFrame>>(emptyList()) }
    var satFrames by remember { mutableStateOf<List<RadarFrame>>(emptyList()) }
    var showSat by remember { mutableStateOf(false) }
    var playing by remember { mutableStateOf(true) }
    var frameIdx by remember { mutableIntStateOf(0) }
    var opacity by remember { mutableFloatStateOf(0.72f) }
    var mapRef by remember { mutableStateOf<MapView?>(null) }
    var radarOverlay by remember { mutableStateOf<TilesOverlay?>(null) }
    val fmt = remember { SimpleDateFormat("HH:mm", Locale.getDefault()) }

    LaunchedEffect(Unit) {
        val (p, s) = fetchRainViewerFrames()
        precipFrames = p
        satFrames = s
        if (p.isNotEmpty()) frameIdx = (p.size - 1).coerceAtLeast(0)
    }

    val activeFrames = if (showSat) satFrames else precipFrames
    val safeIdx = if (activeFrames.isEmpty()) 0 else frameIdx.coerceIn(0, activeFrames.lastIndex)

    LaunchedEffect(playing, activeFrames.size, showSat) {
        if (!playing || activeFrames.size <= 1) return@LaunchedEffect
        while (true) {
            delay(650L)
            frameIdx = (frameIdx + 1) % activeFrames.size
        }
    }

    LaunchedEffect(mapRef, activeFrames, safeIdx, opacity) {
        val m = mapRef ?: return@LaunchedEffect
        val frame = activeFrames.getOrNull(safeIdx) ?: return@LaunchedEffect
        val src = object : OnlineTileSourceBase(
            "RainViewer_${frame.timeSec}_${if (frame.isSatellite) "s" else "r"}",
            0, 12, 256, ".png", arrayOf("https://tilecache.rainviewer.com/"),
            "Weather Radar: RainViewer",
        ) {
            override fun getTileURLString(pMapTileIndex: Long): String = frame.path
                .replace("{z}", MapTileIndex.getZoom(pMapTileIndex).toString())
                .replace("{x}", MapTileIndex.getX(pMapTileIndex).toString())
                .replace("{y}", MapTileIndex.getY(pMapTileIndex).toString())
        }
        val old = radarOverlay
        val next = TilesOverlay(MapTileProviderBasic(m.context, src), m.context).apply {
            loadingBackgroundColor = AColor.TRANSPARENT
            loadingLineColor = AColor.TRANSPARENT
            setColorFilter(
                android.graphics.ColorMatrixColorFilter(
                    android.graphics.ColorMatrix(
                        floatArrayOf(
                            1f, 0f, 0f, 0f, 0f,
                            0f, 1f, 0f, 0f, 0f,
                            0f, 0f, 1f, 0f, 0f,
                            0f, 0f, 0f, opacity.coerceIn(0.1f, 1f), 0f,
                        )
                    )
                )
            )
        }
        if (old != null) m.overlays.remove(old)
        m.overlays.add(next)
        radarOverlay = next
        m.invalidate()
    }

    DisposableEffect(Unit) {
        onDispose { mapRef?.onDetach() }
    }

    Column(modifier = modifier, verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            FilterChip(selected = !showSat, onClick = { showSat = false; frameIdx = 0 }, label = { Text("Precipitation") })
            FilterChip(selected = showSat, onClick = { showSat = true; frameIdx = 0 }, label = { Text("Satellite IR") })
            Box(Modifier.weight(1f))
            Text(
                activeFrames.getOrNull(safeIdx)?.let { fmt.format(Date(it.timeSec * 1000L)) } ?: "--:--",
                fontFamily = FontFamily.Monospace,
                style = MaterialTheme.typography.labelLarge,
            )
            IconButton(onClick = { mapRef?.controller?.animateTo(GeoPoint(lat, lon)) }) {
                Icon(Icons.Default.MyLocation, contentDescription = "Recenter")
            }
        }

        Surface(
            modifier = Modifier.weight(1f).fillMaxWidth().clip(RoundedCornerShape(12.dp)),
            color = Color(0xFF0B1322),
            shape = RoundedCornerShape(12.dp),
        ) {
            AndroidView(
                modifier = Modifier.fillMaxSize(),
                factory = { ctx ->
                    MapView(ctx).apply {
                        setTileSource(TileSourceFactory.MAPNIK)
                        overlayManager.tilesOverlay.setColorFilter(TilesOverlay.INVERT_COLORS)
                        setMultiTouchControls(true)
                        controller.setZoom(7.0)
                        controller.setCenter(GeoPoint(lat, lon))
                        mapRef = this
                    }
                },
            )
        }

        Surface(
            modifier = Modifier.fillMaxWidth(),
            color = Color(0xFF101827),
            shape = RoundedCornerShape(10.dp),
        ) {
            Column(Modifier.padding(horizontal = 10.dp, vertical = 6.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    IconButton(onClick = { playing = !playing }) {
                        Icon(if (playing) Icons.Default.Pause else Icons.Default.PlayArrow, contentDescription = "Play/Pause")
                    }
                    Slider(
                        value = if (activeFrames.size > 1) safeIdx.toFloat() else 0f,
                        onValueChange = { playing = false; frameIdx = it.toInt() },
                        valueRange = 0f..(activeFrames.lastIndex.coerceAtLeast(1)).toFloat(),
                        modifier = Modifier.weight(1f),
                    )
                }
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text("Opacity ${(opacity * 100).toInt()}%", color = Slate, style = MaterialTheme.typography.labelSmall)
                    Slider(value = opacity, onValueChange = { opacity = it }, valueRange = 0.2f..1.0f, modifier = Modifier.weight(1f))
                }
            }
        }
    }
}
