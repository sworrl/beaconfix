package org.sworrl.beaconfix.battery

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.sworrl.beaconfix.data.DoomBatteryMode

class BatteryTelemetryMathTest {
    @Test
    fun normalizesOemCurrentSignAndMicroamps() {
        assertEquals(-320.0, BatteryTelemetryMath.normalizeCurrentMa(320_000L, isCharging = false), 0.1)
        assertEquals(-320.0, BatteryTelemetryMath.normalizeCurrentMa(-320_000L, isCharging = false), 0.1)
        assertEquals(1800.0, BatteryTelemetryMath.normalizeCurrentMa(1800L, isCharging = true), 0.1)
        assertEquals(0.0, BatteryTelemetryMath.normalizeCurrentMa(Long.MIN_VALUE, isCharging = false), 0.0)
    }

    @Test
    fun computesPowerMwAndCapacity() {
        val mw = BatteryTelemetryMath.computePowerMw(-500.0, 3900)
        assertEquals(1950.0, mw, 0.5)
        val cap = BatteryTelemetryMath.estimateFullCapacityMah(2_500_000L, 50, 4500.0)
        assertTrue(cap > 4500.0 && cap < 5000.0)
    }

    @Test
    fun projectsRemainingAndChargeTime() {
        val hrs = BatteryTelemetryMath.computeRemainingHours(2500.0, 250.0, 50, 5000.0)
        assertNotNull(hrs)
        assertEquals(10.0, hrs!!, 0.01)
        assertNull(BatteryTelemetryMath.computeRemainingHours(2500.0, 0.0, 50, 5000.0))

        val toFull = BatteryTelemetryMath.computeHoursToFull(2500.0, 5000.0, 2500.0)
        assertNotNull(toFull)
        assertEquals(1.0, toFull!!, 0.01)
    }

    @Test
    fun baselineMwIncreasesMonotonicallyWithDoomRank() {
        val vals = DoomBatteryMode.entries.sortedBy { it.doomRank }.map { BatteryTelemetryMath.baselineMwForTier(it) }
        for (i in 1 until vals.size) {
            assertTrue(vals[i] > vals[i - 1])
        }
    }
}
