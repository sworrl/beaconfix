package org.sworrl.beaconfix.ui.doom

import android.net.Uri
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import org.sworrl.beaconfix.battery.BatteryTelemetryEngine
import org.sworrl.beaconfix.battery.BatteryTelemetryState
import org.sworrl.beaconfix.data.DoomBatteryMode
import org.sworrl.beaconfix.data.Prefs
import org.sworrl.beaconfix.doom.DoomAssetPackLoader
import org.sworrl.beaconfix.doom.DoomAudioEngine
import javax.inject.Inject

@HiltViewModel
class DoomViewModel @Inject constructor(
    private val prefs: Prefs,
    val battery: BatteryTelemetryEngine,
    val audio: DoomAudioEngine,
    val packLoader: DoomAssetPackLoader,
) : ViewModel() {
    val mode: StateFlow<DoomBatteryMode> = prefs.doomBatteryMode.stateIn(
        viewModelScope, SharingStarted.Eagerly, DoomBatteryMode.DEFAULT
    )
    val bgmEnabled: StateFlow<Boolean> = prefs.doomBgmEnabled.stateIn(
        viewModelScope, SharingStarted.Eagerly, true
    )
    val sfxEnabled: StateFlow<Boolean> = prefs.doomSfxEnabled.stateIn(
        viewModelScope, SharingStarted.Eagerly, true
    )
    val telemetry: StateFlow<BatteryTelemetryState> = battery.state
    val packMessage = MutableStateFlow("")
    val hasCustomPack = MutableStateFlow(packLoader.hasCustomPack())

    fun selectMode(m: DoomBatteryMode) {
        viewModelScope.launch {
            prefs.setDoomBatteryMode(m)
            audio.playConfirm(sfxEnabled.value, m == DoomBatteryMode.NIGHTMARE)
        }
    }

    fun playHoverTick() {
        audio.playSelect(sfxEnabled.value)
    }

    fun toggleBgm() {
        viewModelScope.launch {
            val next = !bgmEnabled.value
            prefs.setDoomBgmEnabled(next)
            audio.startBgm(next)
        }
    }

    fun toggleSfx() {
        viewModelScope.launch {
            prefs.setDoomSfxEnabled(!sfxEnabled.value)
        }
    }

    fun importPack(uri: Uri) {
        viewModelScope.launch {
            val res = packLoader.importFromUri(uri)
            packMessage.value = res.getOrElse { "Import failed: ${it.message}" }
            hasCustomPack.value = packLoader.hasCustomPack()
            audio.reloadPack()
            if (bgmEnabled.value) audio.startBgm(true)
        }
    }

    fun resetPack() {
        packLoader.resetToBuiltin()
        hasCustomPack.value = false
        packMessage.value = "Reset to built-in Doom assets"
        audio.reloadPack()
        if (bgmEnabled.value) audio.startBgm(true)
    }
}
