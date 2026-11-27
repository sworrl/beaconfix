package org.sworrl.beaconfix.weather

import android.content.Context
import android.text.format.DateFormat
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import dagger.hilt.android.lifecycle.HiltViewModel
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.launch
import org.sworrl.beaconfix.data.DesktopLive
import org.sworrl.beaconfix.data.db.AppDatabase
import org.sworrl.beaconfix.estimate.Geo
import javax.inject.Inject

data class WeatherUiState(
    val report: WeatherReport? = null,
    val loading: Boolean = false,
    val error: String = "",
    val radarOverlay: String = "radar",
    val clock24: Boolean = false
)

@HiltViewModel
class WeatherViewModel @Inject constructor(
    private val repo: WeatherRepository,
    db: AppDatabase,
    live: DesktopLive,
    @ApplicationContext ctx: Context
) : ViewModel() {

    private data class Coords(
        val lat: Double,
        val lon: Double,
        val place: String,
        val source: String,
        val accM: Double
    )

    private val _ui = MutableStateFlow(
        WeatherUiState(
            report = repo.readCached(),
            clock24 = DateFormat.is24HourFormat(ctx)
        )
    )
    val ui: StateFlow<WeatherUiState> = _ui.asStateFlow()

    private var activeCoords: Coords? = null
    private var lastFetchAtMs: Long = 0L

    init {

        viewModelScope.launch {
            combine(db.fixes().latest(), live.views) { phoneFix, desktopViews ->
                if (phoneFix != null && phoneFix.lat != 0.0 && phoneFix.lon != 0.0) {
                    Coords(
                        lat = phoneFix.lat,
                        lon = phoneFix.lon,
                        place = phoneFix.place.ifBlank { "%.4f, %.4f".format(phoneFix.lat, phoneFix.lon) },
                        source = phoneFix.source,
                        accM = phoneFix.acc
                    )
                } else {
                    val deskLoc = desktopViews.values.firstOrNull { it.location?.valid == true }?.location
                    if (deskLoc != null) {
                        Coords(
                            lat = deskLoc.lat,
                            lon = deskLoc.lon,
                            place = deskLoc.place.ifBlank { "%.4f, %.4f".format(deskLoc.lat, deskLoc.lon) },
                            source = deskLoc.source,
                            accM = deskLoc.accuracy
                        )
                    } else null
                }
            }.collect { coords ->
                if (coords == null) return@collect
                val prev = activeCoords
                val movedKm = if (prev != null) Geo.distanceM(prev.lat, prev.lon, coords.lat, coords.lon) / 1000.0 else Double.MAX_VALUE
                activeCoords = coords
                val stale = System.currentTimeMillis() - lastFetchAtMs > 15 * 60_000L
                if (_ui.value.report == null || movedKm > 1.5 || stale) {
                    refresh(force = false)
                }
            }
        }
    }

    fun selectRadarOverlay(overlay: String) {
        _ui.value = _ui.value.copy(radarOverlay = overlay)
    }

    fun refresh(force: Boolean = true) {
        val c = activeCoords ?: _ui.value.report?.let {
            Coords(it.lat, it.lon, it.place, it.sourceLabel, it.accuracyM)
        } ?: return

        if (_ui.value.loading && !force) return

        viewModelScope.launch {
            _ui.value = _ui.value.copy(loading = true, error = "")
            try {
                val fresh = repo.fetch(c.lat, c.lon, c.place, c.source, c.accM)
                lastFetchAtMs = System.currentTimeMillis()
                _ui.value = _ui.value.copy(report = fresh, loading = false, error = "")
            } catch (e: Exception) {
                _ui.value = _ui.value.copy(
                    loading = false,
                    error = e.message ?: "Weather refresh failed"
                )
            }
        }
    }
}
