package org.sworrl.beaconfix.ui.theme

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

val Cyan = Color(0xFF35D6FF)
val Gold = Color(0xFFFFD166)
val Magenta = Color(0xFFFF4FD8)
val Green = Color(0xFF4ADE80)
val Orange = Color(0xFFFF9F43)
val Red = Color(0xFFFF4D4D)
val Ink = Color(0xFF070B12)
val Panel = Color(0xFF101827)
val PanelBorder = Color(0xFF1E2B3E)
val PanelElevated = Color(0xFF162133)
val Slate = Color(0xFF9FB0C8)

private val Dark = darkColorScheme(
    primary = Cyan,
    onPrimary = Color(0xFF04141B),
    secondary = Gold,
    onSecondary = Color(0xFF1E1400),
    tertiary = Magenta,
    background = Ink,
    onBackground = Color(0xFFE6EDF7),
    surface = Panel,
    onSurface = Color(0xFFE6EDF7),
    surfaceVariant = PanelElevated,
    onSurfaceVariant = Slate,
    outline = PanelBorder,
    error = Red,
)

private val Light = lightColorScheme(
    primary = Color(0xFF0E7C9B),
    secondary = Color(0xFF9A6A00),
    tertiary = Color(0xFFA0138E),
    background = Color(0xFFF3F6FA),
    surface = Color(0xFFFFFFFF),
    surfaceVariant = Color(0xFFE6ECF4),
    outline = Color(0xFFCBD5E1),
    error = Color(0xFFC92A2A),
)

@Composable
fun BeaconFixTheme(content: @Composable () -> Unit) {
    val scheme = if (isSystemInDarkTheme()) Dark else Light
    MaterialTheme(colorScheme = scheme, content = content)
}
