package org.sworrl.beaconfix.collector

import android.app.Notification
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.PowerManager
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import androidx.lifecycle.LifecycleService
import androidx.lifecycle.lifecycleScope
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import org.sworrl.beaconfix.data.DoomBatteryMode
import org.sworrl.beaconfix.data.Prefs
import org.sworrl.beaconfix.estimate.ScanSample
import javax.inject.Inject
import javax.inject.Singleton

data class CollectorState(
    /** the presence service is alive (its notification is in the shade) */
    val presence: Boolean = false,
    /** the collection loop is running */
    val running: Boolean = false,
    val survey: Boolean = false,
    val lastScanAt: Long = 0,
    val lastFixAt: Long = 0,
    val lastFixAcc: Double = -1.0,
    val lastFixSource: String = "",
    val apsInScan: Int = 0,
    val recordedTotal: Long = 0,
    val skippedNoFix: Long = 0,
    val throttled: Boolean = false,
    val scan: List<ScanSample> = emptyList(),
    val history: Map<String, List<Int>> = emptyMap(),   // bssid → last RSSI values for sparklines
    val error: String = "",
    val motionMode: MotionMode = MotionMode.STATIONARY,
    val isCharging: Boolean = false,
    val samplingIntervalMs: Long = 45_000L,
    /** Wi-Fi RTT to ordinary APs (ranging.ApRttRanger): responders in the last scan (802.11mc, of them 802.11az), how many of them answered in the last 2 min, why not ("" / ok / cooldown / doze / …) */
    val rttHeard: Int = 0,
    val rttHeardAz: Int = 0,
    val rttAnswered: Int = 0,
    val rttState: String = "",
    /** bssid → its newest range this session */
    val rttRanges: Map<String, org.sworrl.beaconfix.ranging.ApRange> = emptyMap(),
)

/** Live status shared between the service and the UI. */
@Singleton
class CollectorStatus @Inject constructor() {
    private val _state = MutableStateFlow(CollectorState())
    val state: StateFlow<CollectorState> = _state
    fun update(f: (CollectorState) -> CollectorState) = _state.update(f)
}

/**
 * BeaconFix's presence on the phone: a foreground service that owns the permanent status notification and, while the
 * collector is switched on, scans Wi-Fi and records one observation per BSSID per scan at the phone's position.
 * It runs whenever the status notification is enabled (the default): started by the app, the widgets, the notification's
 * buttons, and after boot / update by [BootReceiver]; START_STICKY brings it back after process death.
 * Two collection cadences: background (every ~60 s, honours scan throttling) and survey mode (as fast as the OS allows
 * while the app shows the Survey tab). Device ranging (Wi-Fi RTT / BLE) also runs under this service while it is up.
 */
@AndroidEntryPoint
class CollectorService : LifecycleService() {
    @Inject lateinit var recorder: ObservationRecorder
    @Inject lateinit var status: CollectorStatus
    @Inject lateinit var scanner: WifiScanner
    @Inject lateinit var location: LocationSource
    @Inject lateinit var motion: MotionDetector
    @Inject lateinit var livePasses: org.sworrl.beaconfix.sightings.LivePassTracker
    @Inject lateinit var prefs: Prefs
    @Inject lateinit var widgets: org.sworrl.beaconfix.widget.WidgetUpdater
    @Inject lateinit var notifier: org.sworrl.beaconfix.widget.StatusNotifier
    @Inject lateinit var ranging: org.sworrl.beaconfix.ranging.RangingRepository
    @Inject lateinit var hubPresence: org.sworrl.beaconfix.net.HubPresence
    @Inject lateinit var espNodeManager: org.sworrl.beaconfix.node.EspNodeManager
    @Inject lateinit var db: org.sworrl.beaconfix.data.db.AppDatabase
    @Inject lateinit var battery: org.sworrl.beaconfix.battery.BatteryTelemetryEngine
    private var wakeAcquiredAtMs = 0L
    private var loop: Job? = null
    private var locationJob: Job? = null
    private var motionStatusJob: Job? = null
    private var collectorWake: PowerManager.WakeLock? = null
    private var doomModeJob: Job? = null

    override fun onCreate() {
        super.onCreate()
        val pm = getSystemService(PowerManager::class.java)
        collectorWake = pm?.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "beaconfix:doom_collector")?.apply { setReferenceCounted(false) }
        doomModeJob = lifecycleScope.launch {
            // sitting still (MotionDetector.idle) nothing needs the CPU held awake; only Nightmare keeps it regardless
            combine(prefs.doomBatteryMode, prefs.collectorOn, motion.idle) { mode, on, idle -> mode to (on && (!idle || mode == DoomBatteryMode.NIGHTMARE)) }
                .distinctUntilChanged()
                .collect { (mode, on) ->
                    if (mode.holdWakeLock && on) {
                        if (collectorWake?.isHeld == false) {
                            collectorWake?.acquire()
                            wakeAcquiredAtMs = System.currentTimeMillis()
                        }
                    } else {
                        if (collectorWake?.isHeld == true) {
                            collectorWake?.release()
                            if (wakeAcquiredAtMs > 0L) {
                                battery.recordWakeLockMs(System.currentTimeMillis() - wakeAcquiredAtMs)
                                wakeAcquiredAtMs = 0L
                            }
                        }
                    }
                }
        }
        // the pref drives the loop; the notification (and the service) stay either way
        lifecycleScope.launch { prefs.collectorOn.distinctUntilChanged().collect { on -> if (on) startLoop() else stopLoop() } }
        lifecycleScope.launch { prefs.statusNotification.distinctUntilChanged().collect { show -> if (!show && !status.state.value.survey) stopSelf() } }
        lifecycleScope.launch { ranging.presence(true) }
        espNodeManager.startAutoConnect()
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        super.onStartCommand(intent, flags, startId)
        when (intent?.action) {
            ACTION_STOP -> { stopSelf(); return START_NOT_STICKY }
            ACTION_SURVEY_ON -> status.update { it.copy(survey = true) }
            ACTION_SURVEY_OFF -> { status.update { it.copy(survey = false) }; lifecycleScope.launch { if (!prefs.statusNotification.first()) stopSelf() else if (!prefs.collectorOn.first()) stopLoop() } }
        }
        if (!goForeground()) { stopSelf(); return START_NOT_STICKY }
        status.update { it.copy(presence = true, throttled = scanner.throttlingOn()) }
        if (intent?.action == ACTION_SURVEY_ON) lifecycleScope.launch { if (!prefs.collectorOn.first()) startLoop() }   // a survey scans even with background collection off
        widgets.touch("collector")
        return START_STICKY
    }

    /** Foreground with the types Android 14+ checks: location when we may use it, connectedDevice (Wi-Fi/BLE ranging) always. */
    private fun goForeground(): Boolean {
        if (Build.VERSION.SDK_INT < 29) return runCatching { ServiceCompat.startForeground(this, NOTIF_ID, notification(), 0) }.isSuccess
        val loc = ContextCompat.checkSelfPermission(this, android.Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED ||
            ContextCompat.checkSelfPermission(this, android.Manifest.permission.ACCESS_COARSE_LOCATION) == PackageManager.PERMISSION_GRANTED
        val types = listOfNotNull(if (loc) ServiceInfo.FOREGROUND_SERVICE_TYPE_LOCATION or ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE else null, ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE)
        for (t in types) {
            try { ServiceCompat.startForeground(this, NOTIF_ID, notification(), t); return true }
            catch (e: Exception) { status.update { it.copy(error = "foreground refused: ${e.message}") } }     // e.g. location from the background without while-in-use access
        }
        return false
    }

    private fun startLoop() {
        if (loop == null) loop = lifecycleScope.launch(Dispatchers.Default) { run() }
        if (locationJob == null) {
            locationJob = lifecycleScope.launch(Dispatchers.Default) {
                // Sitting still: no GPS of our own, just the fixes other requests produce (Nightmare and a survey excepted)
                combine(prefs.doomBatteryMode, motion.idle, status.state.map { it.survey }) { m, idle, survey -> m to (idle && !survey && m != DoomBatteryMode.NIGHTMARE) }
                    .distinctUntilChanged().collectLatest { (doomMode, still) ->
                    runCatching {
                        (if (still) location.updates(60_000L, 10f, com.google.android.gms.location.Priority.PRIORITY_PASSIVE)
                         else location.updates(intervalMs = doomMode.gpsIntervalMs, minDistanceM = doomMode.gpsMinDistanceM)).collect { loc ->
                            motion.onLocationUpdate(loc)
                            battery.recordGpsFix(highPower = !still)
                            hubPresence.offer(loc.latitude, loc.longitude, loc.accuracy.toDouble(), loc.time, "gps", if (loc.hasSpeed()) loc.speed else null)
                            livePasses.onLocation(loc)      // docs/SIGHTINGS.md §2: phone-live camera passes

                            // Persist live GPS fixes into Room database so phone position and track update in real time while driving
                            if (loc.latitude != 0.0 && loc.longitude != 0.0 && (!loc.hasAccuracy() || loc.accuracy <= 150f)) {
                                val now = System.currentTimeMillis()
                                val fixTime = loc.time.takeIf { it > 0 } ?: now
                                val fix = org.sworrl.beaconfix.data.db.FixEntity(
                                    time = fixTime,
                                    lat = loc.latitude,
                                    lon = loc.longitude,
                                    acc = if (loc.hasAccuracy()) loc.accuracy.toDouble() else 10.0,
                                    source = "phone-gps",
                                    provider = loc.provider ?: "fused"
                                )
                                db.fixes().insert(fix)
                            }
                        }
                    }
                }
            }
        }
        if (motionStatusJob == null) {
            motionStatusJob = lifecycleScope.launch {
                motion.status.collect { ms ->
                    status.update {
                        it.copy(
                            motionMode = ms.mode,
                            isCharging = ms.isCharging,
                            samplingIntervalMs = ms.suggestedIntervalMs
                        )
                    }
                    refreshNotification()
                }
            }
        }
    }

    private fun stopLoop() {
        loop?.cancel(); loop = null
        locationJob?.cancel(); locationJob = null
        motionStatusJob?.cancel(); motionStatusJob = null
        if (collectorWake?.isHeld == true) collectorWake?.release()
        status.update { it.copy(running = false, survey = false) }
        refreshNotification()
    }

    private suspend fun run() {
        status.update { it.copy(running = true, throttled = scanner.throttlingOn()) }
        while (currentCoroutineContext().isActive) {
            val survey = status.state.value.survey
            val motionStatus = motion.status.value
            val doomMode = prefs.doomBatteryMode.first()
            val interval = if (survey) {
                if (scanner.throttlingOn()) 30_000L else 4_000L
            } else {
                val moving = motionStatus.mode != MotionMode.STATIONARY
                if (doomMode == DoomBatteryMode.NIGHTMARE) {
                    if (scanner.throttlingOn()) 10_000L else doomMode.wifiMovingIntervalMs
                } else {
                    if (moving) doomMode.wifiMovingIntervalMs else doomMode.wifiStationaryIntervalMs
                }
            }
            try {
                battery.recordWifiScan()
                recorder.scanAndRecord(fresh = true)
            } catch (e: Exception) {
                status.update { it.copy(error = e.message ?: e.toString()) }
            }
            delay(1000)
            refreshNotification()

            // Sitting still the same APs answer every scan: once a minute is plenty (survey and Nightmare excepted).
            // Wait the interval; a long still wait ends the moment we start moving.
            val stillInterval = if (!survey && doomMode != DoomBatteryMode.NIGHTMARE && motion.idle.value) maxOf(interval, 60_000L) else interval
            val remaining = (stillInterval - 1000).coerceAtLeast(500)
            kotlinx.coroutines.withTimeoutOrNull(remaining) { motion.idle.first { !it && stillInterval > interval } }
        }
    }

    private var lastState = org.sworrl.beaconfix.widget.WidgetState()
    private fun notification(): Notification = notifier.build(lastState, ongoing = true, collectorState = widgets.collectorText(), events = widgets.recent)
    private fun refreshNotification() { lifecycleScope.launch(Dispatchers.IO) { runCatching { lastState = widgets.current(); notifier.post(lastState, true, widgets.collectorText(), widgets.recent) } } }

    override fun onDestroy() {
        loop?.cancel(); loop = null
        locationJob?.cancel(); locationJob = null
        motionStatusJob?.cancel(); motionStatusJob = null
        doomModeJob?.cancel(); doomModeJob = null
        if (collectorWake?.isHeld == true) collectorWake?.release()
        status.update { it.copy(presence = false, running = false, survey = false) }
        runCatching { ranging.presence(false) }
        runCatching { espNodeManager.stopAutoConnect() }
        widgets.touch("collector")
        super.onDestroy()
    }

    companion object {
        const val NOTIF_ID = 42
        const val ACTION_STOP = "org.sworrl.beaconfix.STOP"
        const val ACTION_SURVEY_ON = "org.sworrl.beaconfix.SURVEY_ON"
        const val ACTION_SURVEY_OFF = "org.sworrl.beaconfix.SURVEY_OFF"
        /** Start the presence (idempotent; may throw ForegroundServiceStartNotAllowedException from the background — callers catch). */
        fun start(ctx: Context, action: String? = null) = ContextCompat.startForegroundService(ctx, Intent(ctx, CollectorService::class.java).apply { if (action != null) setAction(action) })
        /** Bring the presence up unless the user hid the status notification; never throws. */
        suspend fun ensure(ctx: Context, prefs: Prefs) { if (prefs.statusNotification.first()) runCatching { start(ctx) } }
        /** Only when the user hides the status notification: the presence goes away (and with it reliable background collection). */
        fun stop(ctx: Context) { runCatching { ctx.startService(Intent(ctx, CollectorService::class.java).setAction(ACTION_STOP)) } }
    }
}
