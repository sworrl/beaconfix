package org.sworrl.beaconfix.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import org.sworrl.beaconfix.core.BeaconFixNative
import org.sworrl.beaconfix.net.Bfs3
import org.sworrl.beaconfix.net.HubErrors
import org.sworrl.beaconfix.net.HubStatus
import org.sworrl.beaconfix.ui.Chip
import org.sworrl.beaconfix.ui.InfoCard
import org.sworrl.beaconfix.ui.KeyValue
import org.sworrl.beaconfix.ui.ago
import org.sworrl.beaconfix.ui.theme.Cyan
import org.sworrl.beaconfix.ui.theme.Gold
import org.sworrl.beaconfix.ui.theme.Green
import org.sworrl.beaconfix.ui.theme.Slate
import org.sworrl.beaconfix.ui.vm.HubViewModel

@Composable
fun HubScreen(onBack: () -> Unit, onLink: () -> Unit = {}, vm: HubViewModel = hiltViewModel()) {
    val st by vm.status.collectAsStateWithLifecycle()
    val busy by vm.busy.collectAsStateWithLifecycle()
    val msg by vm.message.collectAsStateWithLifecycle()
    val cfg = st.config
    DisposableEffect(cfg != null) { vm.live(cfg != null); onDispose { vm.live(false) } }
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(vertical = 8.dp)) {
        Row(Modifier.fillMaxWidth().padding(horizontal = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            TextButton(onClick = onBack) { Text("< Back") }
            Text("Hub", style = MaterialTheme.typography.headlineSmall)
            if (busy) CircularProgressIndicator(Modifier.padding(start = 12.dp).size(20.dp), strokeWidth = 2.dp)
        }
        if (msg.isNotEmpty()) Text(msg, Modifier.padding(horizontal = 20.dp, vertical = 4.dp), style = MaterialTheme.typography.bodyMedium)
        if (cfg == null) NotEnrolled(vm, onLink) else Enrolled(st, vm, onLink)
    }
}

@Composable
private fun NotEnrolled(vm: HubViewModel, onLink: () -> Unit) {
    var pasteText by remember { mutableStateOf("") }
    var deviceName by remember { mutableStateOf(vm.deviceName) }
    val invV4 by vm.inviteV4.collectAsStateWithLifecycle()
    val invV3 by vm.invite.collectAsStateWithLifecycle()

    InfoCard("Post-Quantum Hub (No VPN Required)") {
        Text(
            "Enroll directly over public HTTPS using a bfs4: invite (ML-KEM-1024 + X25519 key exchange, ML-DSA-87 + Ed25519 signatures, XChaCha20-Poly1305 + AES-256-GCM cascade). Legacy bfs3: invites are still accepted.",
            color = Slate,
            style = MaterialTheme.typography.bodySmall,
        )
        KeyValue("Native Rust PQ Engine", if (BeaconFixNative.isLoaded) BeaconFixNative.versionOrFallback() else "unavailable")
        OutlinedTextField(
            value = pasteText,
            onValueChange = { pasteText = it },
            modifier = Modifier.fillMaxWidth(),
            label = { Text("Paste bfs4: or bfs3: invite") },
            minLines = 2,
            maxLines = 4,
        )
        OutlinedTextField(
            value = deviceName,
            onValueChange = { deviceName = it },
            modifier = Modifier.fillMaxWidth(),
            label = { Text("Device name") },
            singleLine = true,
        )
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button(
                onClick = { vm.enrollDirectText(pasteText, "", deviceName) },
                enabled = pasteText.trim().startsWith("bfs4:") || pasteText.trim().startsWith("bfs3:"),
            ) { Text("Enroll") }
            OutlinedButton(onClick = onLink) { Text("Link a PC / QR") }
        }
        if (invV4 != null) {
            KeyValue("Parsed PQ URL", invV4!!.url)
            KeyValue("Server FP", Bfs3.groupedFingerprint(invV4!!.fingerprint))
        } else if (invV3 != null) {
            KeyValue("Parsed BFS3 URL", invV3!!.url)
            KeyValue("Server FP", Bfs3.groupedFingerprint(invV3!!.fingerprint))
        }
    }
}

@Composable
private fun Enrolled(st: HubStatus, vm: HubViewModel, onLink: () -> Unit) {
    val cfg = st.config ?: return
    val queued by vm.queued.collectAsStateWithLifecycle()
    val queuedNodes by vm.queuedNodes.collectAsStateWithLifecycle()
    val devices by vm.devices.collectAsStateWithLifecycle()
    val streaming by vm.streaming.collectAsStateWithLifecycle()
    var editUrl by remember { mutableStateOf(false) }
    var url by remember(cfg.url) { mutableStateOf(cfg.url) }
    var confirmForget by remember { mutableStateOf(false) }
    LaunchedEffect(cfg.deviceId) { if (st.reachable == null) vm.test() }

    InfoCard("Post-Quantum Security") {
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            Chip(
                if (cfg.isQuantumSafe) "BFS4 POST-QUANTUM" else "BFS3 LEGACY",
                if (cfg.isQuantumSafe) Green else Gold,
            )
            Chip(if (cfg.isQuantumSafe) "VPN REQUIRED: NO" else "VPN ADVISED", if (cfg.isQuantumSafe) Cyan else Gold)
        }
        if (cfg.isQuantumSafe) {
            KeyValue("Key Exchange", "ML-KEM-1024 + X25519")
            KeyValue("Signatures", "ML-DSA-87 + Ed25519")
            KeyValue("AEAD Cascade", "XChaCha20-Poly1305 + AES-256-GCM")
            KeyValue("Rust Engine", BeaconFixNative.versionOrFallback())
        } else {
            KeyValue("Crypto", "X25519 + ChaCha20-Poly1305")
        }
    }

    InfoCard("Enrolled as ${cfg.name}") {
        HubReachability(st)
        KeyValue("Hub", cfg.url.removeSuffix("/"))
        KeyValue("Device id", cfg.deviceId)
        Text("Fingerprint (pinned)", color = Slate, style = MaterialTheme.typography.bodyMedium)
        Text(Bfs3.groupedFingerprint(cfg.fingerprint), fontFamily = FontFamily.Monospace)
        KeyValue("Enrolled", ago(cfg.enrolledAt))
        KeyValue("Last sync", ago(st.lastSyncAt))
        if (st.lastSyncText.isNotEmpty()) Text(st.lastSyncText, color = Slate, style = MaterialTheme.typography.bodySmall)
        KeyValue("Queued observations", "$queued")
        KeyValue("Queued node detections", "$queuedNodes")
        KeyValue("Live position sent", ago(st.lastPublishAt))
        KeyValue("Event stream", if (streaming) "open" else "polling every 15 s")
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button(onClick = { vm.syncNow() }) { Text("Sync now") }
            OutlinedButton(onClick = { vm.test() }) { Text(if (cfg.isQuantumSafe) "Test PQ Link" else "Test") }
        }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            if (org.sworrl.beaconfix.BuildConfig.DEBUG) TextButton(onClick = { editUrl = !editUrl }) { Text("Change address") }
            TextButton(onClick = onLink) { Text("Enrol again") }
            TextButton(onClick = { confirmForget = true }) { Text("Forget hub") }
        }
        if (editUrl) {
            OutlinedTextField(url, { url = it }, Modifier.fillMaxWidth(), label = { Text("Hub address (https only)") }, singleLine = true)
            Button(onClick = { vm.setUrl(url); editUrl = false }) { Text("Save address") }
        }
    }

    InfoCard("Nodes (${devices.size})") {
        if (devices.isEmpty()) Text("No other node has reported a position yet.", color = Slate, style = MaterialTheme.typography.bodySmall)
        for (d in devices.sortedBy { it.ageS ?: Double.MAX_VALUE }) {
            val age = d.ageS?.let { a -> if (a < 90) "now" else if (a < 3600) "${(a / 60).toInt()} min" else if (a < 86400) "${(a / 3600).toInt()} h" else "${(a / 86400).toInt()} d" } ?: "?"
            KeyValue("${d.device} (${d.kind.ifEmpty { "device" }})", if (d.lat == 0.0 && d.lon == 0.0) "no position" else "±${d.acc.toInt()} m | $age${if (!d.online) " | offline" else ""}")
        }
    }

    if (confirmForget) AlertDialog(
        onDismissRequest = { confirmForget = false },
        title = { Text("Forget the hub?") },
        text = { Text("This phone's hub key is erased; queued data stays on the phone. Revoke ${cfg.deviceId} on the hub as well.") },
        confirmButton = { TextButton(onClick = { confirmForget = false; vm.forget() }) { Text("Forget") } },
        dismissButton = { TextButton(onClick = { confirmForget = false }) { Text("Keep") } },
    )
}

@Composable
fun HubReachability(st: HubStatus) {
    val proto = st.config?.protocol ?: "bfs4"
    val (text, bad) = when {
        st.reachable == false -> (st.lastError.ifEmpty { HubErrors.unreachableFor(proto) } + " | data is queued") to true
        st.lastError.isNotEmpty() -> st.lastError to true
        st.reachable == true -> "reachable | last contact ${ago(st.lastContactAt)}" to false
        else -> "not tried yet" to false
    }
    Text(text, color = if (bad) MaterialTheme.colorScheme.error else Slate, style = MaterialTheme.typography.bodyMedium)
}

@Composable
fun HubSyncCard(onOpen: () -> Unit, vm: HubViewModel = hiltViewModel()) {
    val st by vm.status.collectAsStateWithLifecycle()
    val cfg = st.config
    InfoCard(if (cfg != null) (if (cfg.isQuantumSafe) "Hub (BFS4 PQ Direct HTTPS)" else "Hub (BFS3)") else "Hub") {
        if (cfg == null) Text("No hub enrolled: syncing with paired desktops on the LAN.", color = Slate, style = MaterialTheme.typography.bodySmall)
        else {
            HubReachability(st)
            KeyValue("Hub", cfg.url.removeSuffix("/").removePrefix("https://"))
            KeyValue("Last sync", ago(st.lastSyncAt))
            if (st.lastSyncText.isNotEmpty()) Text(st.lastSyncText, color = Slate, style = MaterialTheme.typography.bodySmall)
        }
        TextButton(onClick = onOpen) { Text(if (cfg == null) "Enroll PQ Hub" else "Hub details") }
    }
}
