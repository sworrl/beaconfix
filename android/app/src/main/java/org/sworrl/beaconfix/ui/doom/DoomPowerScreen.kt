package org.sworrl.beaconfix.ui.doom

import android.graphics.BitmapFactory
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.FilterQuality
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import org.sworrl.beaconfix.R
import org.sworrl.beaconfix.battery.BatteryTelemetryMath
import org.sworrl.beaconfix.battery.BatteryTelemetryState
import org.sworrl.beaconfix.data.DoomBatteryMode
import kotlin.math.abs

private val DoomBlood = Color(0xFFD61F26)
private val DoomGold = Color(0xFFFFC845)
private val DoomSteelDark = Color(0xFF171A1D)
private val DoomSteelBorder = Color(0xFF4B525A)
private val DoomTextMuted = Color(0xFFAEB5BC)

@Composable
fun DoomPowerScreen(
    onBack: () -> Unit,
    vm: DoomViewModel = hiltViewModel(),
) {
    val ctx = LocalContext.current
    val mode by vm.mode.collectAsStateWithLifecycle()
    val bgmOn by vm.bgmEnabled.collectAsStateWithLifecycle()
    val sfxOn by vm.sfxEnabled.collectAsStateWithLifecycle()
    val bt by vm.telemetry.collectAsStateWithLifecycle()
    val packMsg by vm.packMessage.collectAsStateWithLifecycle()
    val hasCustomPack by vm.hasCustomPack.collectAsStateWithLifecycle()

    val customBg = remember(hasCustomPack) {
        vm.packLoader.customBgFile()?.let { runCatching { BitmapFactory.decodeFile(it.absolutePath)?.asImageBitmap() }.getOrNull() }
    }
    val marbleBmp = remember {
        BitmapFactory.decodeResource(ctx.resources, R.drawable.doom_bg_marble).asImageBitmap()
    }
    val stbarBmp = remember {
        BitmapFactory.decodeResource(ctx.resources, R.drawable.doom_stbar_bg).asImageBitmap()
    }

    val packPicker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) vm.importPack(uri)
    }

    LaunchedEffect(bgmOn) { vm.audio.startBgm(bgmOn) }
    DisposableEffect(Unit) {
        onDispose { vm.audio.stopBgm() }
    }

    val pulse = rememberInfiniteTransition(label = "doomSkull")
    val skullBob by pulse.animateFloat(
        initialValue = -3f,
        targetValue = 3f,
        animationSpec = infiniteRepeatable(tween(420), RepeatMode.Reverse),
        label = "skullBob",
    )

    Box(Modifier.fillMaxSize().background(Color(0xFF0B0D0B))) {
        // Tiled marble/iron Doom background
        Canvas(Modifier.fillMaxSize()) {
            val img = customBg ?: marbleBmp
            val tileW = if (customBg != null) size.width.toInt() else (img.width * 2)
            val tileH = if (customBg != null) size.height.toInt() else (img.height * 2)
            var y = 0
            while (y < size.height.toInt()) {
                var x = 0
                while (x < size.width.toInt()) {
                    drawImage(
                        image = img,
                        dstOffset = IntOffset(x, y),
                        dstSize = IntSize(tileW, tileH),
                        filterQuality = FilterQuality.None,
                    )
                    x += tileW
                }
                y += tileH
            }
            // Dark atmospheric vignette + subtle CRT scanlines
            drawRect(
                brush = Brush.verticalGradient(
                    listOf(Color(0xAA000000), Color(0x55000000), Color(0xCC000000))
                )
            )
            var sy = 0f
            while (sy < size.height) {
                drawLine(Color(0x18000000), Offset(0f, sy), Offset(size.width, sy), strokeWidth = 1f)
                sy += 4f
            }
        }

        Column(Modifier.fillMaxSize()) {
            // Scrollable Doom Menu + Live Hardware Telemetry
            Column(
                modifier = Modifier
                    .weight(1f)
                    .verticalScroll(rememberScrollState())
                    .padding(horizontal = 14.dp, vertical = 10.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                // Header bar
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween,
                ) {
                    TextButton(onClick = onBack) {
                        Text(
                            "< BACK",
                            color = DoomGold,
                            fontFamily = FontFamily.Monospace,
                            fontWeight = FontWeight.Black,
                        )
                    }
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        DoomSmallBtn(if (bgmOn) "BGM: ON" else "BGM: OFF", if (bgmOn) Color(0xFF69F0AE) else DoomTextMuted) { vm.toggleBgm() }
                        DoomSmallBtn(if (sfxOn) "SFX: ON" else "SFX: OFF", if (sfxOn) Color(0xFF69F0AE) else DoomTextMuted) { vm.toggleSfx() }
                    }
                }

                // Title Plate
                Box(
                    modifier = Modifier
                        .fillMaxWidth()
                        .background(Color(0xDD180A0B), RoundedCornerShape(4.dp))
                        .border(2.dp, DoomBlood, RoundedCornerShape(4.dp))
                        .padding(horizontal = 14.dp, vertical = 10.dp),
                ) {
                    Column {
                        Text(
                            "CHOOSE POWER LEVEL",
                            color = DoomBlood,
                            fontFamily = FontFamily.Monospace,
                            fontWeight = FontWeight.Black,
                            fontSize = 22.sp,
                            letterSpacing = 2.sp,
                        )
                        Text(
                            "HARDWARE FUEL-GAUGE GOVERNOR | ALL SENSORS BOUND TO TIER",
                            color = DoomGold,
                            fontFamily = FontFamily.Monospace,
                            fontSize = 10.sp,
                            fontWeight = FontWeight.Bold,
                        )
                    }
                }

                // 5-tier classic Doom selector
                for (tier in DoomBatteryMode.entries) {
                    val selected = (tier == mode)
                    val tierColor = runCatching { Color(android.graphics.Color.parseColor(tier.colorHex)) }.getOrDefault(DoomGold)
                    val measured = bt.tierDrains[tier.id]?.measuredMahPerHr
                    val estMahHr = measured ?: (BatteryTelemetryMath.baselineMwForTier(tier) / 3.85)
                    val projHrs = if (bt.chargeCounterMah > 0) (bt.chargeCounterMah / estMahHr.coerceAtLeast(5.0)) else (bt.learnedCapacityMah * 0.8 / estMahHr)

                    Surface(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clip(RoundedCornerShape(4.dp))
                            .clickable { vm.selectMode(tier) },
                        color = if (selected) Color(0xEE221112) else Color(0xDD131618),
                        border = BorderStroke(if (selected) 2.5.dp else 1.2.dp, if (selected) tierColor else DoomSteelBorder),
                        shape = RoundedCornerShape(4.dp),
                    ) {
                        Row(
                            modifier = Modifier.padding(10.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Box(Modifier.width(26.dp), contentAlignment = Alignment.Center) {
                                if (selected) {
                                    Image(
                                        painter = painterResource(R.drawable.doom_cursor_skull),
                                        contentDescription = "Selected",
                                        modifier = Modifier.size(22.dp).offset(x = skullBob.dp),
                                        contentScale = ContentScale.Fit,
                                    )
                                }
                            }
                            Image(
                                painter = painterResource(tier.iconRes),
                                contentDescription = tier.title,
                                modifier = Modifier.size(40.dp).padding(end = 10.dp),
                                contentScale = ContentScale.Fit,
                            )
                            Column(Modifier.weight(1f)) {
                                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                    Text(
                                        tier.title.uppercase(),
                                        color = if (selected) tierColor else Color(0xFFE5E8EC),
                                        fontFamily = FontFamily.Monospace,
                                        fontWeight = FontWeight.Black,
                                        fontSize = 13.5.sp,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                    Text(
                                        "[${tier.doomRank}]",
                                        color = tierColor.copy(alpha = 0.85f),
                                        fontFamily = FontFamily.Monospace,
                                        fontSize = 10.sp,
                                        fontWeight = FontWeight.Bold,
                                    )
                                }
                                Text(
                                    tier.subtitle,
                                    color = DoomTextMuted,
                                    fontFamily = FontFamily.Monospace,
                                    fontSize = 10.sp,
                                )
                                Text(
                                    if (measured != null) "MEASURED: %.0f mAh/h | ~%.1f h left".format(measured, projHrs)
                                    else "EST: ~%.0f mW | ~%.0f mAh/h | ~%.1f h left".format(BatteryTelemetryMath.baselineMwForTier(tier), estMahHr, projHrs),
                                    color = if (measured != null) Color(0xFF69F0AE) else DoomGold.copy(alpha = 0.9f),
                                    fontFamily = FontFamily.Monospace,
                                    fontSize = 10.sp,
                                    fontWeight = FontWeight.Bold,
                                )
                            }
                        }
                    }
                }

                // Hardware Battery Telemetry Panel + Oscilloscope
                DoomTelemetryPanel(bt)

                // Optional User WAD / Audio Pack Loader
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .background(DoomSteelDark.copy(alpha = 0.92f), RoundedCornerShape(4.dp))
                        .border(1.dp, DoomSteelBorder, RoundedCornerShape(4.dp))
                        .padding(10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween,
                ) {
                    Column(Modifier.weight(1f)) {
                        Text("CUSTOM WAD / AUDIO PACK", color = DoomGold, fontFamily = FontFamily.Monospace, fontWeight = FontWeight.Bold, fontSize = 11.sp)
                        Text(
                            packMsg.ifBlank { if (hasCustomPack) "Custom pack active" else "Optional: load IWAD/PWAD, WAV/MP3 BGM, or PNG bg" },
                            color = DoomTextMuted,
                            fontFamily = FontFamily.Monospace,
                            fontSize = 9.5.sp,
                        )
                    }
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        OutlinedButton(
                            onClick = { packPicker.launch(arrayOf("*/*")) },
                            border = BorderStroke(1.dp, DoomGold),
                            colors = ButtonDefaults.outlinedButtonColors(contentColor = DoomGold),
                        ) { Text("LOAD", fontFamily = FontFamily.Monospace, fontSize = 10.sp, fontWeight = FontWeight.Bold) }
                        if (hasCustomPack) {
                            OutlinedButton(
                                onClick = { vm.resetPack() },
                                border = BorderStroke(1.dp, DoomBlood),
                                colors = ButtonDefaults.outlinedButtonColors(contentColor = DoomBlood),
                            ) { Text("RESET", fontFamily = FontFamily.Monospace, fontSize = 10.sp, fontWeight = FontWeight.Bold) }
                        }
                    }
                }

                Spacer(Modifier.height(6.dp))
            }

            // Classic riveted steel Doom STBAR HUD footer
            DoomStatusBar(bt = bt, mode = mode, stbarBmp = stbarBmp)
        }
    }
}

@Composable
private fun DoomTelemetryPanel(bt: BatteryTelemetryState) {
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .background(Color(0xEE101316), RoundedCornerShape(4.dp))
            .border(1.5.dp, DoomSteelBorder, RoundedCornerShape(4.dp))
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
            Text("FUEL-GAUGE TELEMETRY", color = DoomBlood, fontFamily = FontFamily.Monospace, fontWeight = FontWeight.Black, fontSize = 12.sp)
            Text(
                "${bt.chargeSource.uppercase()} | ${bt.thermalStatus.uppercase()}",
                color = if (bt.thermalStatus in listOf("Hot", "Critical", "Emergency")) DoomBlood else Color(0xFF69F0AE),
                fontFamily = FontFamily.Monospace,
                fontSize = 10.sp,
                fontWeight = FontWeight.Bold,
            )
        }

        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            DoomStatCell("POWER", "%.0f mW".format(bt.powerMw), DoomGold)
            DoomStatCell("CURRENT", "%+.0f mA".format(bt.currentNowMa), if (bt.isCharging) Color(0xFF69F0AE) else Color(0xFFFF7043))
            DoomStatCell("PACK", "%.0f mAh".format(bt.chargeCounterMah), Color(0xFF35D6FF))
            DoomStatCell("VOLTS", "%.2f V".format(bt.voltageMv / 1000.0), Color(0xFFE5E8EC))
        }

        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            DoomStatCell("TEMP", "%.1f C".format(bt.tempC), if (bt.tempC >= 40.0) DoomBlood else Color(0xFFE5E8EC))
            DoomStatCell("CAP EST", "%.0f mAh".format(bt.learnedCapacityMah), DoomTextMuted)
            DoomStatCell("DRAIN", "%.1f%%/h".format(bt.drainPctPerHr), if (bt.drainPctPerHr > 15.0) DoomBlood else DoomGold)
            val eta = if (bt.isCharging) bt.hoursToFull?.let { "%.1fh FULL".format(it) } ?: "CHG"
            else bt.estimatedHoursRemaining?.let { "%.1fh LEFT".format(it) } ?: "--"
            DoomStatCell("ETA", eta, if (bt.isCharging) Color(0xFF69F0AE) else DoomGold)
        }

        // Live 60-sample power oscilloscope
        Box(
            modifier = Modifier
                .fillMaxWidth()
                .height(64.dp)
                .background(Color(0xFF070A0C), RoundedCornerShape(3.dp))
                .border(1.dp, Color(0xFF2B343B), RoundedCornerShape(3.dp))
                .padding(4.dp),
        ) {
            Canvas(Modifier.fillMaxSize()) {
                val samples = bt.history
                if (samples.size >= 2) {
                    val maxMw = (samples.maxOf { it.powerMw } * 1.15).coerceAtLeast(400.0)
                    // Grid lines
                    for (g in 1..3) {
                        val gy = size.height * (g / 4f)
                        drawLine(Color(0x2235D6FF), Offset(0f, gy), Offset(size.width, gy), 1f)
                    }
                    val path = Path()
                    val stepX = size.width / (samples.size - 1).coerceAtLeast(1)
                    samples.forEachIndexed { idx, s ->
                        val x = idx * stepX
                        val y = size.height - ((s.powerMw / maxMw).toFloat().coerceIn(0f, 1f) * size.height)
                        if (idx == 0) path.moveTo(x, y) else path.lineTo(x, y)
                    }
                    drawPath(path, color = Color(0xFFFF3B30), style = Stroke(width = 2.4f))
                }
            }
            Text("mW LIVE TRACE", color = Color(0x88AEB5BC), fontFamily = FontFamily.Monospace, fontSize = 8.sp, modifier = Modifier.align(Alignment.TopStart))
        }

        // Per-subsystem attribution bars
        Text("BEACONFIX SUBSYSTEM DRAW", color = DoomGold, fontFamily = FontFamily.Monospace, fontWeight = FontWeight.Bold, fontSize = 10.sp)
        for (sub in bt.subsystems) {
            val frac = (sub.sharePct / 100.0).toFloat().coerceIn(0f, 1f)
            Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                    Text("${sub.label} (${sub.eventCount})", color = Color(0xFFDDE2E8), fontFamily = FontFamily.Monospace, fontSize = 9.5.sp)
                    Text("%.1f mW (%.0f%%)".format(sub.estimatedMw, sub.sharePct), color = DoomTextMuted, fontFamily = FontFamily.Monospace, fontSize = 9.5.sp)
                }
                Box(Modifier.fillMaxWidth().height(5.dp).background(Color(0xFF222830))) {
                    Box(Modifier.fillMaxWidth(frac).height(5.dp).background(if (frac > 0.4f) DoomBlood else Color(0xFF35D6FF)))
                }
            }
        }
    }
}

@Composable
private fun DoomStatusBar(
    bt: BatteryTelemetryState,
    mode: DoomBatteryMode,
    stbarBmp: androidx.compose.ui.graphics.ImageBitmap,
) {
    val faceRes = when {
        bt.isCharging -> R.drawable.doom_face_god
        mode == DoomBatteryMode.NIGHTMARE -> R.drawable.doom_face_nightmare
        bt.levelPct >= 80 -> R.drawable.doom_face_100
        bt.levelPct >= 60 -> R.drawable.doom_face_80
        bt.levelPct >= 40 -> R.drawable.doom_face_60
        bt.levelPct >= 20 -> R.drawable.doom_face_40
        else -> R.drawable.doom_face_20
    }
    Box(
        modifier = Modifier
            .fillMaxWidth()
            .height(74.dp)
            .border(BorderStroke(2.dp, Color(0xFF2B2E32))),
    ) {
        Canvas(Modifier.fillMaxSize()) {
            var x = 0
            val tw = stbarBmp.width * 2
            while (x < size.width.toInt()) {
                drawImage(stbarBmp, dstOffset = IntOffset(x, 0), dstSize = IntSize(tw, size.height.toInt()), filterQuality = FilterQuality.None)
                x += tw
            }
        }
        Row(
            modifier = Modifier.fillMaxSize().padding(horizontal = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            StbarCounter("mW", "%.0f".format(abs(bt.powerMw)))
            StbarCounter("BATT", if (bt.levelPct >= 0) "${bt.levelPct}%" else "--")
            // Reactive Marine Mugshot
            Box(
                modifier = Modifier
                    .size(58.dp)
                    .background(Color(0xFF141618))
                    .border(2.dp, Color(0xFF7B8086)),
                contentAlignment = Alignment.Center,
            ) {
                Image(
                    painter = painterResource(faceRes),
                    contentDescription = "Marine status",
                    modifier = Modifier.size(54.dp),
                    contentScale = ContentScale.Fit,
                )
            }
            StbarCounter("HRS", bt.estimatedHoursRemaining?.let { "%.1f".format(it) } ?: if (bt.isCharging) "CHG" else "--")
            Column(horizontalAlignment = Alignment.CenterHorizontally) {
                Text("TIER", color = Color(0xFFD0D4D8), fontFamily = FontFamily.Monospace, fontSize = 9.sp, fontWeight = FontWeight.Black)
                Row(horizontalArrangement = Arrangement.spacedBy(2.dp)) {
                    for (r in 1..5) {
                        val active = r == mode.doomRank
                        Box(
                            modifier = Modifier
                                .size(13.dp)
                                .background(if (active) DoomBlood else Color(0xFF25282C))
                                .border(0.8.dp, Color(0xFF6B7076)),
                            contentAlignment = Alignment.Center,
                        ) {
                            Text("$r", color = if (active) Color(0xFFFFEE88) else Color(0xFF7A8086), fontSize = 8.sp, fontWeight = FontWeight.Black, fontFamily = FontFamily.Monospace)
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun StbarCounter(label: String, value: String) {
    Column(horizontalAlignment = Alignment.CenterHorizontally) {
        Text(
            value,
            color = Color(0xFFFF2424),
            fontFamily = FontFamily.Monospace,
            fontWeight = FontWeight.Black,
            fontSize = 20.sp,
        )
        Text(
            label,
            color = Color(0xFFDDE1E6),
            fontFamily = FontFamily.Monospace,
            fontWeight = FontWeight.Bold,
            fontSize = 9.sp,
        )
    }
}

@Composable
private fun DoomStatCell(label: String, value: String, color: Color) {
    Column(horizontalAlignment = Alignment.CenterHorizontally) {
        Text(label, color = DoomTextMuted, fontFamily = FontFamily.Monospace, fontSize = 8.5.sp)
        Text(value, color = color, fontFamily = FontFamily.Monospace, fontWeight = FontWeight.Black, fontSize = 12.sp)
    }
}

@Composable
private fun DoomSmallBtn(label: String, color: Color, onClick: () -> Unit) {
    Surface(
        modifier = Modifier.clip(RoundedCornerShape(4.dp)).clickable(onClick = onClick),
        color = Color(0xDD1A1D21),
        border = BorderStroke(1.dp, color.copy(alpha = 0.7f)),
        shape = RoundedCornerShape(4.dp),
    ) {
        Text(
            label,
            color = color,
            fontFamily = FontFamily.Monospace,
            fontWeight = FontWeight.Bold,
            fontSize = 10.sp,
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp),
        )
    }
}
