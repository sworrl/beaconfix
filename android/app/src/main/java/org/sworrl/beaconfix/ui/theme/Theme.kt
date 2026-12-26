package org.sworrl.beaconfix.ui.theme

import android.app.Activity
import android.content.ContextWrapper
import android.os.Build
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.ColorScheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.dynamicDarkColorScheme
import androidx.compose.material3.dynamicLightColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.core.view.WindowCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import org.sworrl.beaconfix.data.DoomBatteryMode
import java.util.Calendar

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

enum class AppTheme(
    val id: String,
    val title: String,
    val subtitle: String,
    val dynamic: Boolean,
    val isLight: Boolean = false,
    val previewBg: Color,
    val previewSurface: Color,
    val previewPrimary: Color,
    val previewSecondary: Color,
    val previewTertiary: Color,
) {
    DYNAMIC_YOU_DARK(
        id = "dynamic_you_dark",
        title = "Material You Dark",
        subtitle = "Adapts live to your wallpaper, always dark",
        dynamic = true,
        previewBg = Color(0xFF070B12),
        previewSurface = Color(0xFF111824),
        previewPrimary = Color(0xFF7CD4FD),
        previewSecondary = Color(0xFFC4B5FD),
        previewTertiary = Color(0xFFF9A8D4),
    ),
    DYNAMIC_SOLAR(
        id = "dynamic_solar",
        title = "Solar Shift",
        subtitle = "Shifts automatically across dawn, day, dusk, and OLED night",
        dynamic = true,
        previewBg = Color(0xFF090D18),
        previewSurface = Color(0xFF161D30),
        previewPrimary = Color(0xFFFFB86C),
        previewSecondary = Color(0xFF60A5FA),
        previewTertiary = Color(0xFFC084FC),
    ),
    DYNAMIC_DOOM(
        id = "dynamic_doom",
        title = "DOOM Reactive",
        subtitle = "Morphs colors live to match your DOOM power tier",
        dynamic = true,
        previewBg = Color(0xFF120707),
        previewSurface = Color(0xFF210E0E),
        previewPrimary = Color(0xFFFF4D3D),
        previewSecondary = Color(0xFFFFB703),
        previewTertiary = Color(0xFFFF7B00),
    ),
    BEACON_DARK(
        id = "beacon_dark",
        title = "Cyber Telemetry",
        subtitle = "Signature deep navy, electric cyan, gold and magenta",
        dynamic = false,
        previewBg = Ink,
        previewSurface = Panel,
        previewPrimary = Cyan,
        previewSecondary = Gold,
        previewTertiary = Magenta,
    ),
    OLED_STEALTH(
        id = "oled_stealth",
        title = "OLED Stealth",
        subtitle = "True #000000 black background for max OLED efficiency",
        dynamic = false,
        previewBg = Color(0xFF000000),
        previewSurface = Color(0xFF0B0E14),
        previewPrimary = Color(0xFF22D3EE),
        previewSecondary = Color(0xFFA3E635),
        previewTertiary = Color(0xFF818CF8),
    ),
    NVG_TACTICAL(
        id = "nvg_tactical",
        title = "NVG Tactical",
        subtitle = "Night-vision phosphor green on radar black",
        dynamic = false,
        previewBg = Color(0xFF040905),
        previewSurface = Color(0xFF0B170D),
        previewPrimary = Color(0xFF4ADE80),
        previewSecondary = Color(0xFFBEF264),
        previewTertiary = Color(0xFF2DD4BF),
    ),
    HELLFIRE_DOOM(
        id = "hellfire_doom",
        title = "UAC Hellfire",
        subtitle = "Volcanic charcoal, crimson red, and molten brass",
        dynamic = false,
        previewBg = Color(0xFF0E0606),
        previewSurface = Color(0xFF1C0C0C),
        previewPrimary = Color(0xFFFF3B30),
        previewSecondary = Color(0xFFFFB703),
        previewTertiary = Color(0xFFFF7043),
    ),
    SYNTHWAVE(
        id = "synthwave",
        title = "Synthwave Neon",
        subtitle = "Ultraviolet midnight with hot magenta and laser cyan",
        dynamic = false,
        previewBg = Color(0xFF0E071B),
        previewSurface = Color(0xFF1B0F30),
        previewPrimary = Color(0xFFFF4FD8),
        previewSecondary = Color(0xFF22E1FF),
        previewTertiary = Color(0xFFFFD166),
    ),
    AMBER_CRT(
        id = "amber_crt",
        title = "Amber CRT",
        subtitle = "Zero-blue-light retro phosphor amber for night driving",
        dynamic = false,
        previewBg = Color(0xFF0B0702),
        previewSurface = Color(0xFF181006),
        previewPrimary = Color(0xFFFFB000),
        previewSecondary = Color(0xFFFF7F11),
        previewTertiary = Color(0xFFE9D8A6),
    ),
    NORDIC_SLATE(
        id = "nordic_slate",
        title = "Nordic Graphite",
        subtitle = "Cool matte graphite, frost blue, and glacier teal",
        dynamic = false,
        previewBg = Color(0xFF11151B),
        previewSurface = Color(0xFF1A2029),
        previewPrimary = Color(0xFF88C0D0),
        previewSecondary = Color(0xFFA3BE8C),
        previewTertiary = Color(0xFFB48EAD),
    ),
    DYNAMIC_SYSTEM(
        id = "dynamic_system",
        title = "Follow System You",
        subtitle = "Wallpaper Material You following system light/dark",
        dynamic = true,
        previewBg = Color(0xFF10131A),
        previewSurface = Color(0xFF1E2430),
        previewPrimary = Color(0xFF93C5FD),
        previewSecondary = Color(0xFFA7F3D0),
        previewTertiary = Color(0xFFFDE68A),
    );

    companion object {
        fun fromId(id: String?): AppTheme = entries.firstOrNull { it.id == id } ?: DYNAMIC_YOU_DARK
    }
}

private fun makeDarkScheme(
    bg: Color,
    surface: Color,
    surfaceLow: Color,
    surfaceHigh: Color,
    surfaceHighest: Color,
    outline: Color,
    onBg: Color,
    onSurfaceVar: Color,
    primary: Color,
    secondary: Color,
    tertiary: Color,
    error: Color = Red,
): ColorScheme {
    val onPrimary = if (primary.luminance() > 0.45f) Color(0xFF061018) else Color(0xFFF8FAFC)
    val onSecondary = if (secondary.luminance() > 0.45f) Color(0xFF141100) else Color(0xFFF8FAFC)
    val onTertiary = if (tertiary.luminance() > 0.45f) Color(0xFF14081A) else Color(0xFFF8FAFC)
    return darkColorScheme(
        primary = primary,
        onPrimary = onPrimary,
        primaryContainer = lerp(bg, primary, 0.24f),
        onPrimaryContainer = lerp(primary, Color.White, 0.45f),
        secondary = secondary,
        onSecondary = onSecondary,
        secondaryContainer = lerp(bg, secondary, 0.22f),
        onSecondaryContainer = lerp(secondary, Color.White, 0.45f),
        tertiary = tertiary,
        onTertiary = onTertiary,
        tertiaryContainer = lerp(bg, tertiary, 0.22f),
        onTertiaryContainer = lerp(tertiary, Color.White, 0.45f),
        background = bg,
        onBackground = onBg,
        surface = surface,
        onSurface = onBg,
        surfaceVariant = surfaceHigh,
        onSurfaceVariant = onSurfaceVar,
        surfaceContainerLowest = lerp(bg, Color.Black, 0.25f),
        surfaceContainerLow = surfaceLow,
        surfaceContainer = surface,
        surfaceContainerHigh = surfaceHigh,
        surfaceContainerHighest = surfaceHighest,
        outline = outline,
        outlineVariant = lerp(surface, outline, 0.55f),
        error = error,
        onError = Color(0xFF200000),
        errorContainer = lerp(bg, error, 0.26f),
        onErrorContainer = lerp(error, Color.White, 0.55f),
    )
}

private val BeaconDarkScheme = makeDarkScheme(
    bg = Ink,
    surface = Panel,
    surfaceLow = Color(0xFF0B111C),
    surfaceHigh = PanelElevated,
    surfaceHighest = Color(0xFF1C2940),
    outline = PanelBorder,
    onBg = Color(0xFFE6EDF7),
    onSurfaceVar = Slate,
    primary = Cyan,
    secondary = Gold,
    tertiary = Magenta,
)

private val OledStealthScheme = makeDarkScheme(
    bg = Color(0xFF000000),
    surface = Color(0xFF0A0D12),
    surfaceLow = Color(0xFF05070A),
    surfaceHigh = Color(0xFF121721),
    surfaceHighest = Color(0xFF1A2230),
    outline = Color(0xFF222C3D),
    onBg = Color(0xFFE8EEF7),
    onSurfaceVar = Color(0xFF94A3B8),
    primary = Color(0xFF22D3EE),
    secondary = Color(0xFFA3E635),
    tertiary = Color(0xFF818CF8),
)

private val NvgTacticalScheme = makeDarkScheme(
    bg = Color(0xFF040905),
    surface = Color(0xFF0B160D),
    surfaceLow = Color(0xFF071009),
    surfaceHigh = Color(0xFF122316),
    surfaceHighest = Color(0xFF19301F),
    outline = Color(0xFF1F4227),
    onBg = Color(0xFFD8F5DE),
    onSurfaceVar = Color(0xFF86B893),
    primary = Color(0xFF4ADE80),
    secondary = Color(0xFFBEF264),
    tertiary = Color(0xFF2DD4BF),
)

private val HellfireDoomScheme = makeDarkScheme(
    bg = Color(0xFF0E0606),
    surface = Color(0xFF1B0C0C),
    surfaceLow = Color(0xFF140909),
    surfaceHigh = Color(0xFF281212),
    surfaceHighest = Color(0xFF341818),
    outline = Color(0xFF4A2020),
    onBg = Color(0xFFF6E4E1),
    onSurfaceVar = Color(0xFFC8A099),
    primary = Color(0xFFFF3B30),
    secondary = Color(0xFFFFB703),
    tertiary = Color(0xFFFF7043),
)

private val SynthwaveScheme = makeDarkScheme(
    bg = Color(0xFF0D071A),
    surface = Color(0xFF190F2E),
    surfaceLow = Color(0xFF120B22),
    surfaceHigh = Color(0xFF241642),
    surfaceHighest = Color(0xFF301E57),
    outline = Color(0xFF3D276B),
    onBg = Color(0xFFF3E8FF),
    onSurfaceVar = Color(0xFFBBA3D6),
    primary = Color(0xFFFF4FD8),
    secondary = Color(0xFF22E1FF),
    tertiary = Color(0xFFFFD166),
)

private val AmberCrtScheme = makeDarkScheme(
    bg = Color(0xFF0B0702),
    surface = Color(0xFF171006),
    surfaceLow = Color(0xFF110B04),
    surfaceHigh = Color(0xFF24190A),
    surfaceHighest = Color(0xFF30220E),
    outline = Color(0xFF473215),
    onBg = Color(0xFFFCE9C5),
    onSurfaceVar = Color(0xFFCBA872),
    primary = Color(0xFFFFB000),
    secondary = Color(0xFFFF7F11),
    tertiary = Color(0xFFE9D8A6),
    error = Color(0xFFFF595E),
)

private val NordicSlateScheme = makeDarkScheme(
    bg = Color(0xFF11151B),
    surface = Color(0xFF1A2029),
    surfaceLow = Color(0xFF151A22),
    surfaceHigh = Color(0xFF232B37),
    surfaceHighest = Color(0xFF2C3645),
    outline = Color(0xFF374354),
    onBg = Color(0xFFE5EBF3),
    onSurfaceVar = Color(0xFF9AA8BA),
    primary = Color(0xFF88C0D0),
    secondary = Color(0xFFA3BE8C),
    tertiary = Color(0xFFB48EAD),
    error = Color(0xFFBF616A),
)

private val LightFallback = lightColorScheme(
    primary = Color(0xFF0E7C9B),
    secondary = Color(0xFF9A6A00),
    tertiary = Color(0xFFA0138E),
    background = Color(0xFFF3F6FA),
    surface = Color(0xFFFFFFFF),
    surfaceVariant = Color(0xFFE6ECF4),
    outline = Color(0xFFCBD5E1),
    error = Color(0xFFC92A2A),
)

private fun solarShiftScheme(hour: Int): ColorScheme = when (hour) {
    in 5..8 -> makeDarkScheme(
        bg = Color(0xFF0E0A19),
        surface = Color(0xFF19132B),
        surfaceLow = Color(0xFF130E22),
        surfaceHigh = Color(0xFF251D3D),
        surfaceHighest = Color(0xFF30264F),
        outline = Color(0xFF3E3163),
        onBg = Color(0xFFF2EAF8),
        onSurfaceVar = Color(0xFFB7A8C9),
        primary = Color(0xFFFFB088),
        secondary = Color(0xFFF472B6),
        tertiary = Color(0xFF818CF8),
    )
    in 9..16 -> makeDarkScheme(
        bg = Color(0xFF0D131C),
        surface = Color(0xFF161F2C),
        surfaceLow = Color(0xFF111823),
        surfaceHigh = Color(0xFF1F2B3D),
        surfaceHighest = Color(0xFF29384F),
        outline = Color(0xFF334661),
        onBg = Color(0xFFE6EEF7),
        onSurfaceVar = Color(0xFF9DB0C9),
        primary = Color(0xFF38BDF8),
        secondary = Color(0xFFFBBF24),
        tertiary = Color(0xFF34D399),
    )
    in 17..20 -> makeDarkScheme(
        bg = Color(0xFF140B14),
        surface = Color(0xFF211321),
        surfaceLow = Color(0xFF1A0F1A),
        surfaceHigh = Color(0xFF301C30),
        surfaceHighest = Color(0xFF3D243D),
        outline = Color(0xFF52304E),
        onBg = Color(0xFFF6E7F2),
        onSurfaceVar = Color(0xFFC4A0BD),
        primary = Color(0xFFFF9F43),
        secondary = Color(0xFFC084FC),
        tertiary = Color(0xFFFB7185),
    )
    else -> makeDarkScheme(
        bg = Color(0xFF000000),
        surface = Color(0xFF0A0F14),
        surfaceLow = Color(0xFF05080B),
        surfaceHigh = Color(0xFF121A22),
        surfaceHighest = Color(0xFF1A2530),
        outline = Color(0xFF233240),
        onBg = Color(0xFFE2ECF5),
        onSurfaceVar = Color(0xFF8AA3BA),
        primary = Color(0xFF2DD4BF),
        secondary = Color(0xFF60A5FA),
        tertiary = Color(0xFFA78BFA),
    )
}

private fun doomReactiveScheme(mode: DoomBatteryMode): ColorScheme = when (mode) {
    DoomBatteryMode.IM_TOO_YOUNG_TO_DIE -> NvgTacticalScheme
    DoomBatteryMode.HEY_NOT_TOO_ROUGH -> makeDarkScheme(
        bg = Color(0xFF060C12),
        surface = Color(0xFF0E1A26),
        surfaceLow = Color(0xFF0A131C),
        surfaceHigh = Color(0xFF162738),
        surfaceHighest = Color(0xFF1D334A),
        outline = Color(0xFF284666),
        onBg = Color(0xFFE3F0FC),
        onSurfaceVar = Color(0xFF93B3D1),
        primary = Color(0xFF38BDF8),
        secondary = Color(0xFF4ADE80),
        tertiary = Color(0xFFFFD166),
    )
    DoomBatteryMode.HURT_ME_PLENTY -> makeDarkScheme(
        bg = Color(0xFF0F0B04),
        surface = Color(0xFF1D1609),
        surfaceLow = Color(0xFF161006),
        surfaceHigh = Color(0xFF2B200E),
        surfaceHighest = Color(0xFF382A12),
        outline = Color(0xFF4F3B1A),
        onBg = Color(0xFFF7EEDB),
        onSurfaceVar = Color(0xFFCBB891),
        primary = Color(0xFFFFC107),
        secondary = Color(0xFF35D6FF),
        tertiary = Color(0xFFFF8F00),
    )
    DoomBatteryMode.ULTRA_VIOLENCE -> HellfireDoomScheme
    DoomBatteryMode.NIGHTMARE -> makeDarkScheme(
        bg = Color(0xFF0B0204),
        surface = Color(0xFF1A050A),
        surfaceLow = Color(0xFF120307),
        surfaceHigh = Color(0xFF290910),
        surfaceHighest = Color(0xFF380D16),
        outline = Color(0xFF5C1524),
        onBg = Color(0xFFFFE5E8),
        onSurfaceVar = Color(0xFFD995A0),
        primary = Color(0xFFFF2D55),
        secondary = Color(0xFFFF7A00),
        tertiary = Color(0xFFFFD60A),
        error = Color(0xFFFF453A),
    )
}

@Composable
private fun animateScheme(target: ColorScheme): ColorScheme {
    val spec = tween<Color>(durationMillis = 260)
    return target.copy(
        primary = animateColorAsState(target.primary, spec, label = "primary").value,
        onPrimary = animateColorAsState(target.onPrimary, spec, label = "onPrimary").value,
        primaryContainer = animateColorAsState(target.primaryContainer, spec, label = "primaryContainer").value,
        onPrimaryContainer = animateColorAsState(target.onPrimaryContainer, spec, label = "onPrimaryContainer").value,
        secondary = animateColorAsState(target.secondary, spec, label = "secondary").value,
        secondaryContainer = animateColorAsState(target.secondaryContainer, spec, label = "secondaryContainer").value,
        tertiary = animateColorAsState(target.tertiary, spec, label = "tertiary").value,
        background = animateColorAsState(target.background, spec, label = "background").value,
        onBackground = animateColorAsState(target.onBackground, spec, label = "onBackground").value,
        surface = animateColorAsState(target.surface, spec, label = "surface").value,
        onSurface = animateColorAsState(target.onSurface, spec, label = "onSurface").value,
        surfaceVariant = animateColorAsState(target.surfaceVariant, spec, label = "surfaceVariant").value,
        onSurfaceVariant = animateColorAsState(target.onSurfaceVariant, spec, label = "onSurfaceVariant").value,
        surfaceContainerLowest = animateColorAsState(target.surfaceContainerLowest, spec, label = "scLowest").value,
        surfaceContainerLow = animateColorAsState(target.surfaceContainerLow, spec, label = "scLow").value,
        surfaceContainer = animateColorAsState(target.surfaceContainer, spec, label = "sc").value,
        surfaceContainerHigh = animateColorAsState(target.surfaceContainerHigh, spec, label = "scHigh").value,
        surfaceContainerHighest = animateColorAsState(target.surfaceContainerHighest, spec, label = "scHighest").value,
        outline = animateColorAsState(target.outline, spec, label = "outline").value,
    )
}

@Composable
fun BeaconFixTheme(
    themeId: String = AppTheme.DYNAMIC_YOU_DARK.id,
    doomMode: DoomBatteryMode = DoomBatteryMode.DEFAULT,
    content: @Composable () -> Unit,
) {
    val ctx = LocalContext.current
    val view = LocalView.current
    val lifecycleOwner = LocalLifecycleOwner.current
    var currentHour by remember { mutableIntStateOf(Calendar.getInstance().get(Calendar.HOUR_OF_DAY)) }
    DisposableEffect(lifecycleOwner) {
        val obs = LifecycleEventObserver { _, event ->
            if (event == Lifecycle.Event.ON_RESUME) {
                currentHour = Calendar.getInstance().get(Calendar.HOUR_OF_DAY)
            }
        }
        lifecycleOwner.lifecycle.addObserver(obs)
        onDispose { lifecycleOwner.lifecycle.removeObserver(obs) }
    }

    val theme = AppTheme.fromId(themeId)
    val systemDark = isSystemInDarkTheme()
    val useDark = when (theme) {
        AppTheme.DYNAMIC_SYSTEM -> systemDark
        else -> !theme.isLight
    }

    val baseScheme = when (theme) {
        AppTheme.DYNAMIC_YOU_DARK -> {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                val dyn = dynamicDarkColorScheme(ctx)
                dyn.copy(
                    background = lerp(Color(0xFF06080D), dyn.background, 0.35f),
                    surface = lerp(Color(0xFF0D1119), dyn.surface, 0.45f),
                    surfaceContainerLowest = Color(0xFF04060A),
                    surfaceContainerLow = lerp(Color(0xFF0A0E16), dyn.surfaceContainerLow, 0.45f),
                    surfaceContainer = lerp(Color(0xFF101520), dyn.surfaceContainer, 0.50f),
                    surfaceContainerHigh = lerp(Color(0xFF161C29), dyn.surfaceContainerHigh, 0.55f),
                    surfaceContainerHighest = lerp(Color(0xFF1C2433), dyn.surfaceContainerHighest, 0.55f),
                )
            } else {
                BeaconDarkScheme
            }
        }
        AppTheme.DYNAMIC_SOLAR -> solarShiftScheme(currentHour)
        AppTheme.DYNAMIC_DOOM -> doomReactiveScheme(doomMode)
        AppTheme.BEACON_DARK -> BeaconDarkScheme
        AppTheme.OLED_STEALTH -> OledStealthScheme
        AppTheme.NVG_TACTICAL -> NvgTacticalScheme
        AppTheme.HELLFIRE_DOOM -> HellfireDoomScheme
        AppTheme.SYNTHWAVE -> SynthwaveScheme
        AppTheme.AMBER_CRT -> AmberCrtScheme
        AppTheme.NORDIC_SLATE -> NordicSlateScheme
        AppTheme.DYNAMIC_SYSTEM -> {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                if (systemDark) dynamicDarkColorScheme(ctx) else dynamicLightColorScheme(ctx)
            } else {
                if (systemDark) BeaconDarkScheme else LightFallback
            }
        }
    }

    val animatedScheme = animateScheme(baseScheme)

    if (!view.isInEditMode) {
        SideEffect {
            val activity = generateSequence(ctx) { (it as? ContextWrapper)?.baseContext }
                .filterIsInstance<Activity>().firstOrNull()
            activity?.window?.let { window ->
                val ctrl = WindowCompat.getInsetsController(window, view)
                ctrl.isAppearanceLightStatusBars = !useDark
                ctrl.isAppearanceLightNavigationBars = !useDark
            }
        }
    }

    MaterialTheme(colorScheme = animatedScheme, content = content)
}
