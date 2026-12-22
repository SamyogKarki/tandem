package io.github.samyogkarki.tandem

/** A Wi-Fi connection: [network] is new every time Wi-Fi (re)connects, [frequency] changes when the phone hops between bands. */
internal data class WifiLink(val network: String, val frequency: Int) {
    override fun toString() = "$network@$frequency"

    companion object {
        fun parse(text: String?): WifiLink? {
            val at = text?.lastIndexOf('@') ?: return null
            if (at <= 0) return null
            return WifiLink(text.substring(0, at), text.substring(at + 1).toIntOrNull() ?: return null)
        }
    }
}

/**
 * Wireless debugging is off: did the user switch it off, or did Android? Android switches it off
 * whenever Wi-Fi drops or moves to another access point, and by the time we get to look, Wi-Fi is
 * often back (a 4 s drop is typical), so "Wi-Fi is up" alone says nothing.
 */
internal object OffReason {
    /**
     * @param lastOn the Wi-Fi connection Wireless debugging was last seen on with, if known
     * @param now the current Wi-Fi connection
     * @param screenOn whether someone could be using the phone right now
     */
    fun isUser(lastOn: WifiLink?, now: WifiLink, screenOn: Boolean): Boolean = when {
        !screenOn -> false // nobody can have tapped the switch
        lastOn == null -> false
        lastOn.network != now.network -> false // Wi-Fi dropped and came back
        lastOn.frequency != now.frequency -> false // moved to the router's other band
        else -> true
    }
}
