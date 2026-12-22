package io.github.samyogkarki.tandem

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class OffReasonTest {
    private val fiveGhz = WifiLink("12:4330", 5745)

    @Test
    fun `a short Wi-Fi drop is not the user`() {
        // Xiaomi Pad 7, 22 Dec 2026: 4 s drop with the screen off, back on the 2.4 GHz band.
        assertFalse(OffReason.isUser(fiveGhz, WifiLink("12:4331", 2447), screenOn = false))
        // The same drop while someone is using the phone, back on the same band.
        assertFalse(OffReason.isUser(fiveGhz, WifiLink("12:4331", 5745), screenOn = true))
    }

    @Test
    fun `moving to the other band without a drop is not the user`() =
        assertFalse(OffReason.isUser(fiveGhz, fiveGhz.copy(frequency = 2447), screenOn = true))

    @Test
    fun `nothing changed and the screen is on means the user switched it off`() =
        assertTrue(OffReason.isUser(fiveGhz, fiveGhz, screenOn = true))

    @Test
    fun `nobody can tap a switch with the screen off`() =
        assertFalse(OffReason.isUser(fiveGhz, fiveGhz, screenOn = false))

    @Test
    fun `after a restart, a reused connection number is still a new connection`() =
        assertFalse(OffReason.isUser(fiveGhz, WifiLink("13:4330", 5745), screenOn = true))

    @Test
    fun `not knowing is not the user`() = assertFalse(OffReason.isUser(null, fiveGhz, screenOn = true))

    @Test
    fun `links survive being saved`() {
        assertEquals(fiveGhz, WifiLink.parse(fiveGhz.toString()))
        assertNull(WifiLink.parse(null))
        assertNull(WifiLink.parse("garbage"))
        assertNull(WifiLink.parse("12:4330@"))
    }
}
