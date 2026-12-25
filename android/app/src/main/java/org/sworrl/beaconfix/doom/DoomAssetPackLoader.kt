package org.sworrl.beaconfix.doom

import android.content.Context
import android.net.Uri
import dagger.hilt.android.qualifiers.ApplicationContext
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import javax.inject.Inject
import javax.inject.Singleton

data class WadSummary(
    val type: String,
    val lumpCount: Int,
    val extractedLumps: List<String>,
)

/**
 * Optional user-supplied Doom WAD / audio pack loader.
 * Supports reading classic `IWAD`/`PWAD` files (bounded <= 64 MB) to extract DMX SFX lumps
 * (`DSPISTOL`, `DSSGCOCK`, `DSBOSSIT`) into PCM WAV files under `filesDir/doom_pack/`,
 * or importing a custom `.wav`/`.mp3`/`.ogg` BGM track or `.png`/`.jpg` background image.
 */
@Singleton
class DoomAssetPackLoader @Inject constructor(
    @ApplicationContext private val ctx: Context,
) {
    private val packDir: File get() = File(ctx.filesDir, "doom_pack").apply { mkdirs() }

    fun customBgmFile(): File? = listOf("bgm.wav", "bgm.mp3", "bgm.ogg").map { File(packDir, it) }.firstOrNull { it.exists() }
    fun customBgFile(): File? = listOf("bg.png", "bg.jpg").map { File(packDir, it) }.firstOrNull { it.exists() }
    fun customSfxFile(slot: String): File? = File(packDir, "sfx_$slot.wav").takeIf { it.exists() }
    fun hasCustomPack(): Boolean = customBgmFile() != null || customBgFile() != null || customSfxFile("select") != null

    fun resetToBuiltin() {
        packDir.listFiles()?.forEach { it.delete() }
    }

    fun importFromUri(uri: Uri): Result<String> = runCatching {
        val resolver = ctx.contentResolver
        val bytes = resolver.openInputStream(uri)?.use { stream ->
            val max = 64 * 1024 * 1024
            val out = java.io.ByteArrayOutputStream()
            val buf = ByteArray(16384)
            var total = 0
            while (true) {
                val n = stream.read(buf)
                if (n <= 0) break
                total += n
                if (total > max) error("File exceeds 64 MB WAD/pack safety limit")
                out.write(buf, 0, n)
            }
            out.toByteArray()
        } ?: error("Could not read selected file")

        // Detect IWAD/PWAD magic
        if (bytes.size >= 12) {
            val magic = String(bytes, 0, 4, Charsets.US_ASCII)
            if (magic == "IWAD" || magic == "PWAD") {
                val summary = extractWadSounds(bytes)
                return@runCatching "Loaded ${summary.type} (${summary.lumpCount} lumps), extracted: ${summary.extractedLumps.joinToString().ifEmpty { "none matched" }}"
            }
        }
        // Detect audio / image by header bytes
        val name = uri.lastPathSegment?.lowercase().orEmpty()
        when {
            bytes.size >= 4 && String(bytes, 0, 4, Charsets.US_ASCII) == "RIFF" -> {
                File(packDir, "bgm.wav").writeBytes(bytes)
                "Imported custom WAV BGM"
            }
            name.endsWith(".ogg") || (bytes.size >= 4 && String(bytes, 0, 4, Charsets.US_ASCII) == "OggS") -> {
                File(packDir, "bgm.ogg").writeBytes(bytes)
                "Imported custom OGG BGM"
            }
            name.endsWith(".mp3") || (bytes.size >= 3 && String(bytes, 0, 3, Charsets.US_ASCII) == "ID3") -> {
                File(packDir, "bgm.mp3").writeBytes(bytes)
                "Imported custom MP3 BGM"
            }
            bytes.size >= 4 && bytes[0] == 0x89.toByte() && bytes[1] == 0x50.toByte() -> {
                File(packDir, "bg.png").writeBytes(bytes)
                "Imported custom PNG background"
            }
            bytes.size >= 3 && bytes[0] == 0xFF.toByte() && bytes[1] == 0xD8.toByte() -> {
                File(packDir, "bg.jpg").writeBytes(bytes)
                "Imported custom JPEG background"
            }
            else -> error("Unrecognized file format (expected WAD, WAV, OGG, MP3, PNG, or JPG)")
        }
    }

    private fun extractWadSounds(bytes: ByteArray): WadSummary {
        val bb = ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN)
        val type = String(bytes, 0, 4, Charsets.US_ASCII)
        val numLumps = bb.getInt(4).coerceIn(0, 16384)
        val dirOff = bb.getInt(8)
        val targets = mapOf(
            "DSPISTOL" to "select",
            "DSSGCOCK" to "confirm",
            "DSBOSSIT" to "nightmare",
        )
        val extracted = mutableListOf<String>()
        for (i in 0 until numLumps) {
            val off = dirOff + i * 16
            if (off < 0 || off + 16 > bytes.size) break
            val lumpOff = bb.getInt(off)
            val lumpSize = bb.getInt(off + 4)
            val nameRaw = String(bytes, off + 8, 8, Charsets.US_ASCII).trimEnd('\u0000', ' ')
            val slot = targets[nameRaw.uppercase()] ?: continue
            if (lumpOff >= 0 && lumpSize > 8 && lumpOff + lumpSize <= bytes.size) {
                val wav = dmxToWav(bytes, lumpOff, lumpSize)
                if (wav != null) {
                    File(packDir, "sfx_$slot.wav").writeBytes(wav)
                    extracted += nameRaw
                }
            }
        }
        return WadSummary(type, numLumps, extracted)
    }

    private fun dmxToWav(wad: ByteArray, off: Int, size: Int): ByteArray? {
        val bb = ByteBuffer.wrap(wad, off, size).order(ByteOrder.LITTLE_ENDIAN)
        val fmt = bb.short.toInt() and 0xFFFF
        if (fmt != 3) return null
        val sampleRate = (bb.short.toInt() and 0xFFFF).coerceIn(4000, 48000)
        val numSamples = bb.int.coerceIn(0, size - 8)
        if (numSamples <= 32) return null
        val dataStart = off + 8 + 16.coerceAtMost(size - 8)
        val pcmLen = (numSamples - 32).coerceAtLeast(0).coerceAtMost(off + size - dataStart)
        if (pcmLen <= 0) return null

        val out = ByteBuffer.allocate(44 + pcmLen).order(ByteOrder.LITTLE_ENDIAN)
        out.put("RIFF".toByteArray(Charsets.US_ASCII))
        out.putInt(36 + pcmLen)
        out.put("WAVE".toByteArray(Charsets.US_ASCII))
        out.put("fmt ".toByteArray(Charsets.US_ASCII))
        out.putInt(16)
        out.putShort(1) // PCM
        out.putShort(1) // Mono
        out.putInt(sampleRate)
        out.putInt(sampleRate)
        out.putShort(1)
        out.putShort(8)
        out.put("data".toByteArray(Charsets.US_ASCII))
        out.putInt(pcmLen)
        out.put(wad, dataStart, pcmLen)
        return out.array()
    }
}
