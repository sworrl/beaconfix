package org.sworrl.beaconfix.net

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.longOrNull
import org.sworrl.beaconfix.core.BeaconFixNative

/**
 * BFS4 post-quantum VPN-less Hub client wrapper over [BeaconFixNative].
 * Uses NIST Level 5 hybrid primitives:
 *   - KEM: ML-KEM-1024 (FIPS 203) + X25519
 *   - Signatures: ML-DSA-87 (FIPS 204) + Ed25519
 *   - AEAD Cascade: XChaCha20-Poly1305 + AES-256-GCM keyed via HKDF-SHA-512
 */
object Bfs4 {
    const val PREFIX = "bfs4:"
    const val SEALED_TYPE = "application/vnd.beaconfix.bfs4"
    const val TIME_WINDOW_S = 300L
    const val H_DEVICE = "X-BF4-Device"
    const val H_COUNTER = "X-BF4-Counter"
    const val H_TIME = "X-BF4-Time"
    const val H_SEALED = "X-BF4-Seal"
    const val H_SERVER_TIME = "X-BF-Time"

    private val json = Json { ignoreUnknownKeys = true }

    data class Invite(
        val url: String,
        val fingerprint: String,
        val inviteId: String,
        val expires: Long,
        val rawJson: String,
    )

    data class EnrollInit(
        val url: String,
        val deviceId: String,
        val fingerprint: String,
        val rootKeyB64: String,
        val deviceSigSkJson: String,
        val requestJson: String,
        val fullStateJson: String,
    )

    fun isBfs4Invite(text: String): Boolean = text.trim().startsWith(PREFIX)

    fun parseInvite(text: String): Invite {
        if (!BeaconFixNative.isLoaded) throw Bfs3Exception("Native PQ crypto library not loaded")
        val trimmed = text.trim()
        if (!trimmed.startsWith(PREFIX)) throw Bfs3Exception("Missing bfs4: prefix")
        val res = BeaconFixNative.bfs4ParseInvite(trimmed)
        if (res.isBlank()) throw Bfs3Exception("Invalid BFS4 post-quantum invite")
        val obj = json.parseToJsonElement(res).jsonObject
        return Invite(
            url = obj["url"]?.jsonPrimitive?.content.orEmpty(),
            fingerprint = obj["fingerprint"]?.jsonPrimitive?.content.orEmpty(),
            inviteId = obj["inviteId"]?.jsonPrimitive?.content.orEmpty(),
            expires = obj["expires"]?.jsonPrimitive?.longOrNull ?: 0L,
            rawJson = obj["raw"]?.toString().orEmpty(),
        )
    }

    fun enrollInit(invite: Invite, name: String, kind: String, ts: Long): EnrollInit {
        if (!BeaconFixNative.isLoaded) throw Bfs3Exception("Native PQ crypto library not loaded")
        val stateJson = BeaconFixNative.bfs4EnrollInit(invite.rawJson, name, kind, ts)
        if (stateJson.isBlank()) throw Bfs3Exception("BFS4 key encapsulation failed")
        val obj = json.parseToJsonElement(stateJson).jsonObject
        return EnrollInit(
            url = obj["url"]?.jsonPrimitive?.content.orEmpty(),
            deviceId = obj["device_id"]?.jsonPrimitive?.content.orEmpty(),
            fingerprint = obj["fingerprint"]?.jsonPrimitive?.content.orEmpty(),
            rootKeyB64 = obj["root_key_b64"]?.jsonPrimitive?.content.orEmpty(),
            deviceSigSkJson = obj["device_sig_sk"]?.toString().orEmpty(),
            requestJson = obj["request"]?.toString().orEmpty(),
            fullStateJson = stateJson,
        )
    }

    fun enrollVerify(init: EnrollInit, responseBody: String): Boolean {
        if (!BeaconFixNative.isLoaded) return false
        return BeaconFixNative.bfs4EnrollVerify(init.fullStateJson, responseBody)
    }

    fun sealRequest(
        rootKeyB64: String,
        deviceId: String,
        method: String,
        target: String,
        counter: Long,
        ts: Long,
        plaintext: ByteArray,
    ): ByteArray {
        val out = BeaconFixNative.bfs4SealRequest(rootKeyB64, deviceId, method, target, counter, ts, plaintext)
        if (out.isEmpty()) throw Bfs3Exception("BFS4 request sealing failed")
        return out
    }

    fun openResponse(
        rootKeyB64: String,
        deviceId: String,
        counter: Long,
        status: Int,
        sealed: ByteArray,
    ): ByteArray {
        val out = BeaconFixNative.bfs4OpenResponse(rootKeyB64, deviceId, counter, status, sealed)
        if (out.isEmpty()) throw Bfs3Exception("BFS4 response authentication failed")
        return out
    }

    fun openEvent(
        rootKeyB64: String,
        deviceId: String,
        counter: Long,
        seq: Long,
        lineB64: String,
    ): ByteArray {
        val out = BeaconFixNative.bfs4OpenEvent(rootKeyB64, deviceId, counter, seq, lineB64)
        if (out.isEmpty()) throw Bfs3Exception("BFS4 event authentication failed")
        return out
    }
}
