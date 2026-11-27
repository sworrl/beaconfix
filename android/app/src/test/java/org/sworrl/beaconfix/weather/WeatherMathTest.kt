package org.sworrl.beaconfix.weather

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class WeatherMathTest {
    @Test
    fun frostLevelMatchesFreezeThreshold() {
        assertEquals("", WeatherMath.frostLevel(5.0))
        assertEquals("frost", WeatherMath.frostLevel(1.5))
        assertEquals("freeze", WeatherMath.frostLevel(0.15))
        assertEquals("freeze", WeatherMath.frostLevel(0.0))
        assertEquals("hard freeze", WeatherMath.frostLevel(-2.5))
    }

    @Test
    fun analyzeFreezeDetectsWindowDurationAndThaw() {
        val hour = 3_600_000L
        val t0 = 1_764_250_000_000L
        val ts = List(24) { t0 + it * hour }
        val temps = List(24) { i ->
            when {
                i in 4..9 -> if (i == 7) -3.0 else -0.5
                else -> 5.0
            }
        }
        val fw = WeatherMath.analyzeFreeze(ts, temps, nowMs = t0, lookaheadHours = 36, stepHours = 1)
        assertTrue(fw.hasFreeze)
        assertFalse(fw.activeNow)
        assertTrue(fw.hardFreeze)
        assertFalse(fw.openEnded)
        assertEquals(4, fw.hoursUntil)
        assertEquals(6, fw.durationHours)
    }

    @Test
    fun pressureTrendThresholdsWork() {
        assertEquals(PressureTrend.RISING, WeatherMath.pressureTrend(1015.0, 1013.5))
        assertEquals(PressureTrend.FALLING, WeatherMath.pressureTrend(1010.0, 1012.0))
        assertEquals(PressureTrend.STEADY, WeatherMath.pressureTrend(1013.0, 1012.5))
    }

    @Test
    fun sunMoonCalculatesReasonableDayLengthAtMidLatitude() {
        val sm = WeatherMath.computeSunMoon(1_764_250_000_000L, 40.7128, -74.0060)
        assertTrue(sm.dayLengthMinutes in 500..700)
        assertTrue(sm.moonIlluminationPct in 0..100)
    }
}
