package org.sworrl.beaconfix.ui.screens

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Cloud
import androidx.compose.material.icons.filled.DirectionsCar
import androidx.compose.material.icons.filled.Explore
import androidx.compose.material.icons.filled.Fingerprint
import androidx.compose.material.icons.filled.GridView
import androidx.compose.material.icons.filled.Link
import androidx.compose.material.icons.filled.LocalHospital
import androidx.compose.material.icons.filled.MyLocation
import androidx.compose.material.icons.filled.Palette
import androidx.compose.material.icons.filled.PhotoCamera
import androidx.compose.material.icons.filled.Radar
import androidx.compose.material.icons.filled.Router
import androidx.compose.material.icons.filled.RssFeed
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.Sync
import androidx.compose.material.icons.filled.Videocam
import androidx.compose.material.icons.filled.Wifi
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import org.sworrl.beaconfix.ui.theme.Cyan
import org.sworrl.beaconfix.ui.theme.Gold
import org.sworrl.beaconfix.ui.theme.Green
import org.sworrl.beaconfix.ui.theme.Magenta
import org.sworrl.beaconfix.ui.theme.Orange
import org.sworrl.beaconfix.ui.theme.Red
import org.sworrl.beaconfix.ui.theme.Slate

data class MoreItem(val route: String, val icon: ImageVector, val tint: Color, val title: String, val body: String)
val MORE = listOf(
    MoreItem("weather", Icons.Default.Cloud, Cyan, "Weather & Radar", "Native animated RainViewer radar, satellite IR, freeze risk alerts, and solar arc"),
    MoreItem("beacons", Icons.Default.Wifi, Cyan, "Beacons", "Detected Wi-Fi APs, signal strength, BSSID list, and survey capture"),
    MoreItem("link", Icons.Default.Link, Gold, "Link a PC", "Scan the QR on your PC or pick it on this network to link and enroll"),
    MoreItem("help?focus=", Icons.Default.LocalHospital, Red, "Help & nearest ER", "Emergency number, dispatcher coordinates, nearest children's ER, urgent care, police and fire"),
    MoreItem("trip", Icons.Default.Explore, Green, "Trip", "Distances, stops, places visited, rank ladder and milestones"),
    MoreItem("events", Icons.Default.RssFeed, Magenta, "Events", "Live events from paired desktops"),
    MoreItem("sightings", Icons.Default.PhotoCamera, Orange, "Sightings", "ALPR cameras your routes passed and released Flock audit searches"),
    MoreItem("detector", Icons.Default.Radar, Red, "ALPR Detector", "Radar sweep, proximity alerts, and audio/haptic controls"),
    MoreItem("alpr", Icons.Default.Videocam, Orange, "ALPR Dash Cam", "Local plate reader using your phone camera with offline alert matching"),
    MoreItem("survey", Icons.Default.MyLocation, Cyan, "Survey", "Scan continuously and watch signal strengths"),
    MoreItem("sync", Icons.Default.Sync, Green, "Sync", "Push samples and pull the desktop or hub map"),
    MoreItem("hub", Icons.Default.Router, Cyan, "Hub (Post-Quantum)", "Direct HTTPS BFS4 hub sync without a VPN, master DB, and live node positions"),
    MoreItem("anchors", Icons.Default.DirectionsCar, Gold, "Anchors", "Surveyed antennas and fixed reference points for ranging"),
    MoreItem("esp_nodes", Icons.Default.RssFeed, Green, "Mesh & Hardware Nodes", "LoRa mesh topology, Heltec V3 & ESP32 monitor nodes, and battery telemetry"),
    MoreItem("identity", Icons.Default.Fingerprint, Magenta, "Identity", "Your key pair: export, link, devices"),
    MoreItem("widgets", Icons.Default.GridView, Gold, "Widgets", "Preview and pin home-screen widgets"),
    MoreItem("themes", Icons.Default.Palette, Magenta, "Themes & Appearance", "Dynamic Material You Dark, Solar Shift, DOOM Reactive, OLED Stealth, NVG, Synthwave & more"),
    MoreItem("settings", Icons.Default.Settings, Slate, "Settings", "Collector, home networks, desktops, privacy"),
)

@Composable
fun MoreScreen(
    onGo: (String) -> Unit,
    live: org.sworrl.beaconfix.ui.vm.LiveViewModel = androidx.hilt.navigation.compose.hiltViewModel()
) {
    val doomMode by live.doomBatteryMode.collectAsStateWithLifecycle()

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(vertical = 8.dp)) {
        Text("More", style = MaterialTheme.typography.headlineSmall, fontWeight = FontWeight.Bold, modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp))
        org.sworrl.beaconfix.ui.DoomBatteryCard(
            mode = doomMode,
            onClick = { onGo("doom_power") },
            modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp)
        )
        for (m in MORE) Card(
            modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 4.dp).clickable { onGo(m.route) },
            shape = RoundedCornerShape(12.dp),
            colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface),
            border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline.copy(alpha = 0.65f)),
        ) {
            Row(Modifier.padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                Box(
                    modifier = Modifier
                        .size(40.dp)
                        .clip(RoundedCornerShape(10.dp))
                        .background(m.tint.copy(alpha = 0.14f)),
                    contentAlignment = Alignment.Center,
                ) {
                    Icon(m.icon, contentDescription = m.title, tint = m.tint, modifier = Modifier.size(22.dp))
                }
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f)) {
                    Text(m.title, fontWeight = FontWeight.SemiBold)
                    Text(m.body, color = Slate, style = MaterialTheme.typography.bodySmall)
                }
            }
        }
    }
}
