package org.sworrl.beaconfix.ui.map

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Rect
import android.graphics.RectF
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.osmdroid.util.BoundingBox
import org.osmdroid.views.MapView
import org.osmdroid.views.overlay.Overlay
import org.sworrl.beaconfix.core.BeaconFixNative
import kotlin.math.ceil
import kotlin.math.floor
import kotlin.math.ln
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sqrt
import kotlin.math.tan

enum class HeatmapMode(val id: Int, val label: String) {
    ROUTE_DENSITY(0, "Route"),
    RF_BEACONS(1, "RF Density"),
    ALPR_EXPOSURE(2, "ALPR Heat");

    companion object {
        fun fromId(id: Int): HeatmapMode = entries.firstOrNull { it.id == id } ?: ROUTE_DENSITY
    }
}

/**
 * Real continuous density accumulation heatmap overlay for osmdroid.
 * Calls the native Rust rasterizer ([BeaconFixNative.renderHeatmapBitmap]) on a background
 * dispatcher with an exact Kotlin fallback when running without native libs.
 * Renders an overscanned bitmap off-thread and blits with matrix scaling for smooth 60 fps panning.
 */
class HeatmapOverlay : Overlay() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var renderJob: Job? = null
    private val paint = Paint(Paint.FILTER_BITMAP_FLAG)

    @Volatile private var bitmap: Bitmap? = null
    @Volatile private var bitmapBox: BoundingBox? = null
    @Volatile private var lastKey: String = ""

    var heatmapEnabled: Boolean = true
    var mode: HeatmapMode = HeatmapMode.ROUTE_DENSITY
    var opacity: Float = 0.55f
    var radiusPx: Float = 16f

    private var pointsFlat: DoubleArray = DoubleArray(0)
    private var weights: FloatArray = FloatArray(0)
    private var dataVersion: Int = 0

    fun setData(flatLatLon: DoubleArray, pointWeights: FloatArray, newMode: HeatmapMode) {
        pointsFlat = flatLatLon
        weights = pointWeights
        mode = newMode
        dataVersion++
        lastKey = ""
    }

    fun requestRender(mapView: MapView, force: Boolean = false) {
        if (!heatmapEnabled || pointsFlat.size < 2 || mapView.width <= 0 || mapView.height <= 0) {
            if (!heatmapEnabled) {
                bitmap = null
                mapView.invalidate()
            }
            return
        }
        val bb = mapView.boundingBox ?: return
        val z = mapView.zoomLevelDouble
        val key = "$dataVersion|${mode.id}|${radiusPx.toInt()}|${"%.2f".format(z)}|${"%.4f".format(bb.latNorth)}|${"%.4f".format(bb.lonWest)}"
        if (!force && key == lastKey) return
        lastKey = key

        val overBox = bb.increaseByScale(1.30f)
        val outW = (mapView.width * 0.65).toInt().coerceIn(256, 768)
        val outH = (mapView.height * 0.65).toInt().coerceIn(256, 768)
        val pts = pointsFlat
        val wts = weights
        val m = mode.id
        val r = radiusPx * (outW.toFloat() / mapView.width.coerceAtLeast(1))

        renderJob?.cancel()
        renderJob = scope.launch {
            delay(65L) // coalesce rapid pan/zoom frames
            val pixels = withContext(Dispatchers.Default) {
                if (BeaconFixNative.isLoaded) {
                    BeaconFixNative.renderHeatmapBitmap(
                        pts, wts, m,
                        overBox.latSouth, overBox.latNorth,
                        overBox.lonWest, overBox.lonEast,
                        outW, outH, r,
                    )
                } else {
                    kotlinFallbackRender(
                        pts, wts, m,
                        overBox.latSouth, overBox.latNorth,
                        overBox.lonWest, overBox.lonEast,
                        outW, outH, r,
                    )
                }
            }
            if (pixels != null && pixels.size == outW * outH) {
                val bmp = Bitmap.createBitmap(pixels, outW, outH, Bitmap.Config.ARGB_8888)
                bitmap?.recycle()
                bitmap = bmp
                bitmapBox = overBox
                mapView.invalidate()
            }
        }
    }

    override fun draw(canvas: Canvas, mapView: MapView, shadow: Boolean) {
        if (shadow || !heatmapEnabled) return
        val bmp = bitmap ?: return
        val box = bitmapBox ?: return
        val proj = mapView.projection ?: return

        val nw = proj.toPixels(org.osmdroid.util.GeoPoint(box.latNorth, box.lonWest), null)
        val se = proj.toPixels(org.osmdroid.util.GeoPoint(box.latSouth, box.lonEast), null)
        val dst = RectF(nw.x.toFloat(), nw.y.toFloat(), se.x.toFloat(), se.y.toFloat())
        paint.alpha = (opacity.coerceIn(0.05f, 1f) * 255).toInt()
        canvas.drawBitmap(bmp, Rect(0, 0, bmp.width, bmp.height), dst, paint)
    }

    fun release() {
        renderJob?.cancel()
        bitmap?.recycle()
        bitmap = null
    }

    private fun mercY(lat: Double): Double {
        val rad = Math.toRadians(lat.coerceIn(-85.0511, 85.0511))
        return (1.0 - ln(tan(rad) + 1.0 / kotlin.math.cos(rad)) / Math.PI) * 0.5
    }

    private fun kotlinFallbackRender(
        pts: DoubleArray,
        wts: FloatArray,
        modeId: Int,
        minLat: Double,
        maxLat: Double,
        minLon: Double,
        maxLon: Double,
        w: Int,
        h: Int,
        radius: Float,
    ): IntArray {
        val alpha = IntArray(w * h)
        val minX = (minLon + 180.0) / 360.0
        val spanX = (((maxLon + 180.0) / 360.0) - minX).coerceAtLeast(1e-9)
        val minY = mercY(maxLat)
        val spanY = (mercY(minLat) - minY).coerceAtLeast(1e-9)
        val r = radius.coerceIn(3f, 48f)
        val invR2 = 1f / (r * r)
        val count = pts.size / 2
        for (i in 0 until count) {
            val lat = pts[i * 2]
            val lon = pts[i * 2 + 1]
            if (lat == 0.0 && lon == 0.0) continue
            val wt = if (i < wts.size) wts[i].coerceIn(0.2f, 6f) else 1f
            val px = (((lon + 180.0) / 360.0 - minX) / spanX * w).toFloat()
            val py = (((mercY(lat) - minY) / spanY) * h).toFloat()
            if (px < -r || px > w + r || py < -r || py > h + r) continue
            val x0 = max(0, floor(px - r).toInt())
            val x1 = min(w - 1, ceil(px + r).toInt())
            val y0 = max(0, floor(py - r).toInt())
            val y1 = min(h - 1, ceil(py + r).toInt())
            for (y in y0..y1) {
                val dy = y + 0.5f - py
                val row = y * w
                for (x in x0..x1) {
                    val dx = x + 0.5f - px
                    val d2 = (dx * dx + dy * dy) * invR2
                    if (d2 < 1f) {
                        val f = (1f - d2) * (1f - d2)
                        alpha[row + x] = min(255, alpha[row + x] + (72f * wt * f).toInt())
                    }
                }
            }
        }
        val out = IntArray(w * h)
        for (i in alpha.indices) {
            val v = alpha[i]
            if (v == 0) continue
            val t = v / 255f
            val (rr, gg, bb) = when (modeId) {
                2 -> Triple(255, (180 * (1f - t)).toInt(), (40 * t).toInt())
                1 -> Triple((255 * t).toInt(), (240 * (1f - t * 0.5f)).toInt(), 220)
                else -> Triple((255 * t).toInt(), (220 * (1f - kotlin.math.abs(t - 0.5f) * 1.4f)).toInt().coerceIn(0, 255), (255 * (1f - t)).toInt())
            }
            val aa = (120 + (135 * sqrt(t))).toInt().coerceIn(0, 255)
            out[i] = (aa shl 24) or (rr shl 16) or (gg shl 8) or bb
        }
        return out
    }
}
