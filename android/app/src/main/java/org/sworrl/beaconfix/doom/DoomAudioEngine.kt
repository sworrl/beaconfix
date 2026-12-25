package org.sworrl.beaconfix.doom

import android.content.Context
import android.media.AudioAttributes
import android.media.MediaPlayer
import android.media.SoundPool
import android.net.Uri
import android.util.Log
import dagger.hilt.android.qualifiers.ApplicationContext
import org.sworrl.beaconfix.R
import java.io.File
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Retro Doom audio engine: loops built-in E-Phrygian FM/metal BGM (or a user-loaded pack override)
 * and plays zero-latency SoundPool SFX on tier selection, confirmation, and Nightmare mode.
 */
@Singleton
class DoomAudioEngine @Inject constructor(
    @ApplicationContext private val ctx: Context,
    private val packLoader: DoomAssetPackLoader,
) {
    private var bgmPlayer: MediaPlayer? = null
    private var soundPool: SoundPool? = null
    private var sfxSelect = 0
    private var sfxConfirm = 0
    private var sfxNightmare = 0
    private var sfxReady = false

    fun startBgm(enabled: Boolean) {
        if (!enabled) {
            stopBgm()
            return
        }
        if (bgmPlayer?.isPlaying == true) return
        stopBgm()
        runCatching {
            val custom = packLoader.customBgmFile()
            val player = if (custom != null && custom.exists()) {
                MediaPlayer().apply {
                    setDataSource(ctx, Uri.fromFile(custom))
                    isLooping = true
                    setVolume(0.45f, 0.45f)
                    prepare()
                }
            } else {
                MediaPlayer.create(ctx, R.raw.doom_bgm_loop)?.apply {
                    isLooping = true
                    setVolume(0.45f, 0.45f)
                }
            }
            player?.start()
            bgmPlayer = player
        }.onFailure {
            Log.w("DoomAudio", "BGM start failed: ${it.message}")
        }
    }

    fun stopBgm() {
        runCatching {
            bgmPlayer?.let {
                if (it.isPlaying) it.stop()
                it.release()
            }
        }
        bgmPlayer = null
    }

    private fun ensureSfx() {
        if (sfxReady) return
        val attrs = AudioAttributes.Builder()
            .setUsage(AudioAttributes.USAGE_GAME)
            .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
            .build()
        val sp = SoundPool.Builder().setMaxStreams(4).setAudioAttributes(attrs).build()
        val cSel = packLoader.customSfxFile("select")
        val cConf = packLoader.customSfxFile("confirm")
        val cNm = packLoader.customSfxFile("nightmare")
        sfxSelect = if (cSel?.exists() == true) sp.load(cSel.absolutePath, 1) else sp.load(ctx, R.raw.doom_sfx_select, 1)
        sfxConfirm = if (cConf?.exists() == true) sp.load(cConf.absolutePath, 1) else sp.load(ctx, R.raw.doom_sfx_confirm, 1)
        sfxNightmare = if (cNm?.exists() == true) sp.load(cNm.absolutePath, 1) else sp.load(ctx, R.raw.doom_sfx_nightmare, 1)
        soundPool = sp
        sfxReady = true
    }

    fun playSelect(enabled: Boolean) {
        if (!enabled) return
        runCatching { ensureSfx(); soundPool?.play(sfxSelect, 0.65f, 0.65f, 1, 0, 1.0f) }
    }

    fun playConfirm(enabled: Boolean, nightmare: Boolean) {
        if (!enabled) return
        runCatching {
            ensureSfx()
            val id = if (nightmare) sfxNightmare else sfxConfirm
            soundPool?.play(id, 0.85f, 0.85f, 2, 0, 1.0f)
        }
    }

    fun reloadPack() {
        stopBgm()
        runCatching { soundPool?.release() }
        soundPool = null
        sfxReady = false
    }

    fun release() {
        stopBgm()
        runCatching { soundPool?.release() }
        soundPool = null
        sfxReady = false
    }
}
