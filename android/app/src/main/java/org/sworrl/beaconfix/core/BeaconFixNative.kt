package org.sworrl.beaconfix.core

/**
 * Native Rust JNI bridge (`libbeaconfix_core.so`).
 * Provides post-quantum BFS4 cryptography (ML-KEM-1024 + X25519, ML-DSA-87 + Ed25519,
 * XChaCha20-Poly1305 + AES-256-GCM cascade), ScutePack v3 vault containers, and the
 * multi-mode continuous density heatmap rasterizer.
 *
 * When running under host JVM unit tests without Android `.so` libs, [isLoaded] stays
 * false and callers fall back cleanly.
 */
object BeaconFixNative {
    val isLoaded: Boolean = try {
        System.loadLibrary("beaconfix_native")
        true
    } catch (_: UnsatisfiedLinkError) {
        false
    }

    @JvmStatic external fun nativeVersion(): String
    @JvmStatic external fun bfs4ParseInvite(invite: String): String
    @JvmStatic external fun bfs4EnrollInit(inviteJson: String, name: String, kind: String, ts: Long): String
    @JvmStatic external fun bfs4EnrollVerify(stateJson: String, respJson: String): Boolean
    @JvmStatic external fun bfs4SealRequest(
        rootKeyB64: String,
        deviceId: String,
        method: String,
        target: String,
        counter: Long,
        ts: Long,
        plaintext: ByteArray,
    ): ByteArray
    @JvmStatic external fun bfs4OpenResponse(
        rootKeyB64: String,
        deviceId: String,
        counter: Long,
        status: Int,
        sealed: ByteArray,
    ): ByteArray
    @JvmStatic external fun bfs4OpenEvent(
        rootKeyB64: String,
        deviceId: String,
        counter: Long,
        seq: Long,
        lineB64: String,
    ): ByteArray
    @JvmStatic external fun scutepackSeal(
        masterKeyB64: String,
        ctxJson: String,
        payloadJson: String,
    ): String
    @JvmStatic external fun scutepackOpen(
        masterKeyB64: String,
        ctxJson: String,
        packed: String,
    ): String
    @JvmStatic external fun renderHeatmapBitmap(
        pointsFlat: DoubleArray,
        weights: FloatArray,
        mode: Int,
        minLat: Double,
        maxLat: Double,
        minLon: Double,
        maxLon: Double,
        width: Int,
        height: Int,
        radiusPx: Float,
    ): IntArray?

    fun versionOrFallback(): String = if (isLoaded) runCatching { nativeVersion() }.getOrDefault("beaconfix-core-rs") else "jvm-fallback"
}
