package org.sworrl.beaconfix.ui

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.RadioButton
import androidx.compose.material3.RadioButtonDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import org.sworrl.beaconfix.data.DoomBatteryMode
import org.sworrl.beaconfix.ui.theme.Slate

/**
 * Doom-styled battery difficulty profile chip using crisp pixel-art icons (no emojis).
 */
@Composable
fun DoomBatteryChip(
    mode: DoomBatteryMode,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    powerMw: Double? = null,
) {
    val tierColor = runCatching { Color(android.graphics.Color.parseColor(mode.colorHex)) }.getOrDefault(Color(0xFFFFD166))
    Surface(
        modifier = modifier
            .clip(RoundedCornerShape(6.dp))
            .clickable(onClick = onClick),
        shape = RoundedCornerShape(6.dp),
        color = Color(0xEE14171A),
        border = BorderStroke(1.2.dp, tierColor.copy(alpha = 0.85f)),
    ) {
        Row(
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 5.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(5.dp),
        ) {
            Image(
                painter = painterResource(mode.iconRes),
                contentDescription = mode.title,
                modifier = Modifier.size(16.dp),
                contentScale = ContentScale.Fit,
            )
            Text(
                text = if (powerMw != null && powerMw > 0) "${mode.tag} | %.0f mW".format(powerMw) else mode.title,
                color = tierColor,
                fontFamily = FontFamily.Monospace,
                fontWeight = FontWeight.Bold,
                fontSize = 11.sp,
            )
        }
    }
}

/**
 * Doom-style difficulty modal selector with pixel-art icons and a button to open the full Doom HUD.
 */
@Composable
fun DoomBatteryDialog(
    currentMode: DoomBatteryMode,
    onSelectMode: (DoomBatteryMode) -> Unit,
    onDismiss: () -> Unit,
    onOpenFullHud: (() -> Unit)? = null,
) {
    AlertDialog(
        containerColor = Color(0xFF141619),
        onDismissRequest = onDismiss,
        title = {
            Column {
                Text(
                    "DOOM POWER LEVELS",
                    fontWeight = FontWeight.Black,
                    fontFamily = FontFamily.Monospace,
                    fontSize = 16.sp,
                    color = Color(0xFFD61F26),
                )
                Text(
                    "Controls GPS, Wi-Fi scans, ALPR fps, and wakelocks",
                    style = MaterialTheme.typography.bodySmall,
                    color = Slate,
                    modifier = Modifier.padding(top = 2.dp),
                )
            }
        },
        text = {
            Column(
                modifier = Modifier.fillMaxWidth().verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                for (mode in DoomBatteryMode.entries) {
                    val isSelected = (mode == currentMode)
                    val tierColor = runCatching { Color(android.graphics.Color.parseColor(mode.colorHex)) }.getOrDefault(Color.White)
                    Card(
                        modifier = Modifier.fillMaxWidth().clip(RoundedCornerShape(6.dp)).clickable { onSelectMode(mode) },
                        shape = RoundedCornerShape(6.dp),
                        colors = CardDefaults.cardColors(containerColor = if (isSelected) Color(0xFF231314) else Color(0xFF1B1F24)),
                        border = BorderStroke(if (isSelected) 2.dp else 0.9.dp, if (isSelected) tierColor else Color(0xFF3E454D)),
                    ) {
                        Column(Modifier.padding(10.dp)) {
                            Row(modifier = Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                                Image(
                                    painter = painterResource(mode.iconRes),
                                    contentDescription = mode.title,
                                    modifier = Modifier.size(28.dp).padding(end = 8.dp),
                                    contentScale = ContentScale.Fit,
                                )
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(
                                        text = mode.title.uppercase(),
                                        fontWeight = FontWeight.Black,
                                        fontFamily = FontFamily.Monospace,
                                        fontSize = 12.5.sp,
                                        color = if (isSelected) tierColor else Color(0xFFE6EAF0),
                                    )
                                    Text(text = mode.subtitle, style = MaterialTheme.typography.bodySmall, color = Slate, fontSize = 10.5.sp)
                                }
                                RadioButton(
                                    selected = isSelected,
                                    onClick = { onSelectMode(mode) },
                                    colors = RadioButtonDefaults.colors(selectedColor = tierColor, unselectedColor = Slate),
                                )
                            }
                            Text(
                                text = mode.flavorText,
                                fontStyle = FontStyle.Italic,
                                color = Color(0xFFCBD2DA),
                                fontSize = 11.sp,
                                modifier = Modifier.padding(top = 4.dp, bottom = 6.dp),
                            )
                            Row(
                                modifier = Modifier.fillMaxWidth().background(Color(0xFF0E1013), RoundedCornerShape(4.dp)).padding(horizontal = 8.dp, vertical = 4.dp),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                MetricSpec("GPS", if (mode.gpsIntervalMs >= 1000) "${mode.gpsIntervalMs / 1000}s" else "${mode.gpsIntervalMs}ms")
                                MetricSpec("Wi-Fi", "${mode.wifiMovingIntervalMs / 1000}s/${mode.wifiStationaryIntervalMs / 1000}s")
                                MetricSpec("ALPR", "${mode.alprFps} fps")
                                MetricSpec("Wake", if (mode.holdWakeLock) "ON" else "OFF", color = if (mode.holdWakeLock) Color(0xFFFF5252) else Color(0xFF69F0AE))
                            }
                        }
                    }
                }
            }
        },
        dismissButton = if (onOpenFullHud != null) {
            {
                OutlinedButton(
                    onClick = { onDismiss(); onOpenFullHud() },
                    border = BorderStroke(1.dp, Color(0xFFD61F26)),
                    colors = ButtonDefaults.outlinedButtonColors(contentColor = Color(0xFFFFC845)),
                ) {
                    Text("FULL DOOM HUD", fontFamily = FontFamily.Monospace, fontWeight = FontWeight.Black, fontSize = 11.sp)
                }
            }
        } else null,
        confirmButton = {
            TextButton(onClick = onDismiss) {
                Text("CLOSE", fontFamily = FontFamily.Monospace, fontWeight = FontWeight.Bold)
            }
        },
    )
}

@Composable
private fun MetricSpec(label: String, value: String, color: Color = Color(0xFFE5E8EC)) {
    Column(horizontalAlignment = Alignment.CenterHorizontally) {
        Text(label, fontSize = 9.sp, color = Slate, fontFamily = FontFamily.Monospace)
        Text(value, fontSize = 10.sp, fontWeight = FontWeight.Bold, color = color, fontFamily = FontFamily.Monospace)
    }
}

/**
 * Riveted dark-steel Doom Power profile summary card for MoreScreen and SettingsScreen.
 */
@Composable
fun DoomBatteryCard(
    mode: DoomBatteryMode,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val tierColor = runCatching { Color(android.graphics.Color.parseColor(mode.colorHex)) }.getOrDefault(Color(0xFFFFD166))
    Card(
        modifier = modifier.fillMaxWidth().clip(RoundedCornerShape(8.dp)).clickable(onClick = onClick),
        shape = RoundedCornerShape(8.dp),
        colors = CardDefaults.cardColors(containerColor = Color(0xFF15181C)),
        border = BorderStroke(1.5.dp, tierColor.copy(alpha = 0.8f)),
    ) {
        Row(modifier = Modifier.padding(14.dp), verticalAlignment = Alignment.CenterVertically) {
            Box(
                modifier = Modifier
                    .size(46.dp)
                    .background(Color(0xFF0C0E10), RoundedCornerShape(6.dp))
                    .border(1.2.dp, tierColor, RoundedCornerShape(6.dp)),
                contentAlignment = Alignment.Center,
            ) {
                Image(
                    painter = painterResource(mode.iconRes),
                    contentDescription = mode.title,
                    modifier = Modifier.size(34.dp),
                    contentScale = ContentScale.Fit,
                )
            }
            Spacer(Modifier.width(12.dp))
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    "DOOM POWER ENGINE | TIER ${mode.doomRank}/5",
                    fontSize = 9.5.sp,
                    fontWeight = FontWeight.Black,
                    fontFamily = FontFamily.Monospace,
                    color = Color(0xFFD61F26),
                )
                Text(
                    text = mode.title.uppercase(),
                    fontWeight = FontWeight.Black,
                    fontFamily = FontFamily.Monospace,
                    fontSize = 14.sp,
                    color = tierColor,
                )
                Text(text = mode.subtitle, style = MaterialTheme.typography.bodySmall, color = Slate, fontSize = 11.sp)
            }
            OutlinedButton(
                onClick = onClick,
                colors = ButtonDefaults.outlinedButtonColors(contentColor = tierColor),
                border = BorderStroke(1.dp, tierColor.copy(alpha = 0.7f)),
                shape = RoundedCornerShape(4.dp),
            ) {
                Text("HUD", fontSize = 11.sp, fontFamily = FontFamily.Monospace, fontWeight = FontWeight.Black)
            }
        }
    }
}
