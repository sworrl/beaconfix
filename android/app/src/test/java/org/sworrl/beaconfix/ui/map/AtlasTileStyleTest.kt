package org.sworrl.beaconfix.ui.map

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.osmdroid.tileprovider.tilesource.TileSourceFactory

class AtlasTileStyleTest {
    @Test
    fun blankAtlasUrlKeepsPublicTileSources() {
        assertEquals(TileSourceFactory.MAPNIK.name(), TileStyles.source(TileStyles.STREETS, "").name())
        assertEquals(TileStyles.ESRI_IMAGERY.name(), TileStyles.source(TileStyles.SATELLITE, "   ").name())
        assertEquals(2, TileStyles.hybridOverlays("").size)
    }

    @Test
    fun configuredAtlasBuildsExpectedXyzUrlsAndKey() {
        val sat = TileStyles.source(TileStyles.SATELLITE, "https://atlas.example.invalid/", "atk test+1")
        assertTrue(sat is TileStyles.AtlasSource)
        val url = (sat as TileStyles.AtlasSource).tileUrl(14, 4820, 6160)
        assertEquals("https://atlas.example.invalid/tiles/esri-imagery/14/4820/6160.jpg?key=atk+test%2B1", url)

        val viirs = TileStyles.source(TileStyles.SAT_VIIRS, "http://192.0.2.10:8080", "k1") as TileStyles.AtlasSource
        val viirsUrl = viirs.tileUrl(5, 8, 12, viirsDay = "2026-11-26")
        assertEquals("http://192.0.2.10:8080/tiles/gibs-viirs-truecolor/5/8/12.jpg?t=2026-11-26&key=k1", viirsUrl)

        val overlays = TileStyles.hybridOverlays("http://192.0.2.10:8080", "")
        assertEquals(2, overlays.size)
        val roadsUrl = (overlays[0] as TileStyles.AtlasSource).tileUrl(10, 1, 2)
        assertEquals("http://192.0.2.10:8080/tiles/esri-transportation/10/1/2.png", roadsUrl)
        assertFalse(roadsUrl.contains("key="))
    }
}
