package io.github.samyogkarki.tandem

import android.Manifest
import android.app.PendingIntent
import android.app.job.JobInfo
import android.app.job.JobParameters
import android.app.job.JobScheduler
import android.app.job.JobService
import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.ConnectivityManager
import android.net.LinkProperties
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.net.wifi.WifiInfo
import android.os.Handler
import android.os.Looper
import android.os.PowerManager
import android.provider.Settings
import android.util.Log
import java.net.Inet4Address
import java.security.MessageDigest

/**
 * Turns Wireless debugging back on by itself, so the PC reconnects after the phone restarts
 * or drops off Wi-Fi. Android switches Wireless debugging off at every boot and whenever
 * Wi-Fi disconnects; without this, the user would have to dig through Developer options again.
 *
 * Only on Wi-Fi networks where the PC has actually connected before (we can't read the
 * network's name without location access, so we recognise it by its router, DHCP server,
 * subnet and DNS). Android adds its own check on top: on a network the user never allowed
 * Wireless debugging on, it asks instead of switching on.
 *
 * How we notice, without keeping a process running:
 *  - after a restart: [BootReceiver], or the notification listener starting;
 *  - Wireless debugging switched off: [AdbWifiJob], a job Android runs when the setting changes.
 *    [OffReason] tells a Wi-Fi drop from the user switching it off. If the user did, it stays
 *    off on this network until they switch it on again;
 *  - Wi-Fi back: a one-shot network request that wakes [WifiReceiver]. (Android fires these
 *    once and then drops them, which is why they're only armed while Wi-Fi is down.)
 *  - and a check every 15 minutes, in case any of the above was missed.
 *
 * Needs WRITE_SECURE_SETTINGS, which the Tandem PC app grants over adb at setup.
 */
object WirelessDebugging {
    const val TAG = "TandemWifiAdb"
    private const val PREFS = "tandem"
    private const val KEY_NETWORKS = "trusted_networks"
    private const val KEY_ENABLED = "auto_reconnect"
    private const val KEY_USER_OFF = "user_off_network"
    /** The Wi-Fi connection Wireless debugging was last on with ([WifiLink]). */
    private const val KEY_LAST_ON = "last_on_link"
    /** The Wi-Fi connection where Android wouldn't let us switch it on, so we don't keep asking. */
    private const val KEY_REFUSED = "refused_link"
    private const val MAX_NETWORKS = 10
    const val CHANGE_JOB = 1
    const val CHECK_JOB = 2
    private const val ADB_WIFI_ENABLED = "adb_wifi_enabled" // Settings.Global.ADB_WIFI_ENABLED (hidden)

    /** Switching back on takes a few seconds; one attempt at a time. (Only touched on the main thread.) */
    private var restoring = false

    /** Whether the PC granted the permission this needs. */
    fun canWrite(context: Context): Boolean =
        context.checkSelfPermission(Manifest.permission.WRITE_SECURE_SETTINGS) == PackageManager.PERMISSION_GRANTED

    /** The user's switch on the status screen (on by default). */
    fun isEnabled(context: Context): Boolean = prefs(context).getBoolean(KEY_ENABLED, true)

    fun setEnabled(context: Context, enabled: Boolean) {
        prefs(context).edit().putBoolean(KEY_ENABLED, enabled).apply()
        if (enabled) arm(context)
    }

    /** True when this phone will turn Wireless debugging back on by itself. */
    fun isActive(context: Context): Boolean = canWrite(context) && isEnabled(context)

    fun isOn(context: Context): Boolean =
        Settings.Global.getInt(context.contentResolver, ADB_WIFI_ENABLED, 0) == 1

    fun trustedNetworkCount(context: Context): Int = trusted(context).size

    /** The user switched Wireless debugging off on the Wi-Fi we're on, so we're leaving it off. */
    fun isPausedHere(context: Context): Boolean {
        val paused = prefs(context).getString(KEY_USER_OFF, null) ?: return false
        return !isOn(context) && paused == currentWifiId(context)
    }

    /**
     * The PC just connected: remember the Wi-Fi we're on as one where Wireless debugging is
     * wanted, and forget an earlier "switched off by the user" (they've switched it back on).
     */
    fun onPcConnected(context: Context) {
        if (!isOn(context)) return // connected over USB only; nothing to learn
        noteOn(context)
        val id = currentWifiId(context) ?: return
        val list = trusted(context)
        if (list.firstOrNull() != id) {
            list.remove(id)
            list.add(0, id)
            prefs(context).edit().putString(KEY_NETWORKS, list.take(MAX_NETWORKS).joinToString(",")).apply()
            Log.i(TAG, "remembered this Wi-Fi ($id; ${list.size.coerceAtMost(MAX_NETWORKS)} known)")
        }
        arm(context)
    }

    /**
     * Wireless debugging is on: remember which Wi-Fi connection that's with, so that when it goes
     * off we can tell why. Cheap; called on every ping from the PC, as the phone may change bands.
     */
    fun noteOn(context: Context) {
        val link = currentLink(context)?.toString()
        val prefs = prefs(context)
        val unchanged = prefs.getString(KEY_LAST_ON, null) == link
        if (unchanged && !prefs.contains(KEY_USER_OFF) && !prefs.contains(KEY_REFUSED)) return
        prefs.edit().putString(KEY_LAST_ON, link).remove(KEY_USER_OFF).remove(KEY_REFUSED).apply()
    }

    /**
     * Asks Android to run [AdbWifiJob] the next time Wireless debugging is switched on or off,
     * and every 15 minutes. Content-triggered jobs run once, so the job re-arms itself; they don't
     * survive a restart, so [BootReceiver] and the listener arm it too. Scheduling again just
     * replaces it (but would restart the 15 minutes, so that one is left alone).
     */
    fun arm(context: Context) {
        if (!isActive(context)) return
        val scheduler = context.getSystemService(JobScheduler::class.java)
        val job = ComponentName(context, AdbWifiJob::class.java)
        val onChange = JobInfo.Builder(CHANGE_JOB, job)
            .addTriggerContentUri(JobInfo.TriggerContentUri(Settings.Global.getUriFor(ADB_WIFI_ENABLED), 0))
            .setTriggerContentUpdateDelay(500)
            .setTriggerContentMaxDelay(2_000)
            .build()
        if (scheduler.schedule(onChange) != JobScheduler.RESULT_SUCCESS) Log.w(TAG, "Couldn't watch Wireless debugging")
        if (scheduler.getPendingJob(CHECK_JOB) == null) {
            scheduler.schedule(
                JobInfo.Builder(CHECK_JOB, job).setPeriodic(JobInfo.getMinPeriodMillis()).setPersisted(true).build()
            )
        }
    }

    /**
     * The one place that decides: if Wireless debugging is off and it wasn't the user's doing,
     * switch it back on (or wait for Wi-Fi first). Safe to call any time; calls [done] when finished,
     * which can take a few seconds.
     */
    fun restoreIfNeeded(context: Context, why: String, done: () -> Unit = {}) {
        if (!isActive(context) || restoring) return done()
        if (isOn(context)) {
            noteOn(context)
            return done()
        }
        val link = currentLink(context)
        if (link == null) {
            Log.i(TAG, "$why: Wireless debugging is off and so is Wi-Fi; waiting for Wi-Fi")
            waitForWifi(context)
            return done()
        }
        val prefs = prefs(context)
        val id = currentWifiId(context) ?: return done()
        if (prefs.getString(KEY_USER_OFF, null) == id || prefs.getString(KEY_REFUSED, null) == link.network) return done()
        val lastOn = WifiLink.parse(prefs.getString(KEY_LAST_ON, null))
        val screenOn = context.getSystemService(PowerManager::class.java).isInteractive
        if (OffReason.isUser(lastOn, link, screenOn)) {
            Log.i(TAG, "$why: Wireless debugging was switched off on this Wi-Fi; leaving it off here")
            prefs.edit().putString(KEY_USER_OFF, id).apply()
            return done()
        }
        Log.i(TAG, "$why: Android switched Wireless debugging off (was on with $lastOn, now $link, screen ${if (screenOn) "on" else "off"})")

        // Android switches it straight back off if Wi-Fi isn't fully up yet, so wait a moment
        // first, check that it stuck, and try once more.
        restoring = true
        val main = Handler(Looper.getMainLooper())
        main.postDelayed({
            enableIfTrusted(context, why)
            main.postDelayed({
                if (!isOn(context)) enableIfTrusted(context, "$why, retry")
                main.postDelayed({
                    if (isOn(context)) noteOn(context)
                    else giveUpHere(context)
                    restoring = false
                    done()
                }, 1_000)
            }, 4_000)
        }, 1_500)
    }

    /**
     * Android said no twice: most likely it's asking the user "Allow wireless debugging on this
     * network?" (it asks per access point). Trying again would only pop that question up again.
     */
    private fun giveUpHere(context: Context) {
        val link = currentLink(context) ?: return waitForWifi(context)
        Log.i(TAG, "Android didn't keep Wireless debugging on with $link; not trying again on this connection")
        prefs(context).edit().putString(KEY_REFUSED, link.network).apply()
    }

    private fun enableIfTrusted(context: Context, why: String) {
        if (!isActive(context) || isOn(context)) return
        val cm = context.getSystemService(ConnectivityManager::class.java)
        val lp = wifiNetwork(cm)?.let(cm::getLinkProperties) ?: return
        val id = fingerprint(lp) ?: return
        if (id !in trusted(context)) {
            Log.i(TAG, "$why: this Wi-Fi ($id: ${describe(lp)}) isn't one the PC has used; leaving Wireless debugging off")
            return
        }
        try {
            Settings.Global.putInt(context.contentResolver, ADB_WIFI_ENABLED, 1)
            Log.i(TAG, "$why: turned Wireless debugging on")
        } catch (e: SecurityException) {
            Log.w(TAG, "$why: not allowed to change Wireless debugging: ${e.message}")
        }
    }

    /** Wakes [WifiReceiver] once, when a Wi-Fi network connects (straight away if one already is). */
    private fun waitForWifi(context: Context) {
        val cm = context.getSystemService(ConnectivityManager::class.java)
        val request = NetworkRequest.Builder()
            .addTransportType(NetworkCapabilities.TRANSPORT_WIFI)
            .removeCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET) // home Wi-Fi without internet still counts
            .build()
        try {
            cm.registerNetworkCallback(request, wifiIntent(context))
        } catch (e: Exception) {
            Log.w(TAG, "Couldn't wait for Wi-Fi: ${e.message}")
        }
    }

    /**
     * The Wi-Fi connection we're on right now. Android numbers connections from the start again at
     * every restart, so the boot count is part of it. The band is all we may know about the access
     * point without location access.
     */
    private fun currentLink(context: Context): WifiLink? {
        val cm = context.getSystemService(ConnectivityManager::class.java)
        val wifi = wifiNetwork(cm) ?: return null
        val frequency = (cm.getNetworkCapabilities(wifi)?.transportInfo as? WifiInfo)?.frequency ?: 0
        val boot = Settings.Global.getInt(context.contentResolver, Settings.Global.BOOT_COUNT, 0)
        return WifiLink("$boot:${wifi.networkHandle}", frequency)
    }

    private fun currentWifiId(context: Context): String? {
        val cm = context.getSystemService(ConnectivityManager::class.java)
        return wifiNetwork(cm)?.let(cm::getLinkProperties)?.let(::fingerprint)
    }

    private fun wifiNetwork(cm: ConnectivityManager): Network? {
        val active = cm.activeNetwork
        if (active != null && cm.getNetworkCapabilities(active)?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true)
            return active
        // e.g. a VPN is the active network; the Wi-Fi underneath is what matters.
        @Suppress("DEPRECATION")
        return cm.allNetworks.firstOrNull {
            val caps = cm.getNetworkCapabilities(it) ?: return@firstOrNull false
            caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) && !caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)
        }
    }

    /** A stable, private id for "this Wi-Fi": a hash of its router, DHCP server, subnet, DNS and domain. */
    private fun fingerprint(lp: LinkProperties): String? {
        val raw = describe(lp) ?: return null
        val digest = MessageDigest.getInstance("SHA-256").digest(raw.toByteArray(Charsets.UTF_8))
        return digest.take(12).joinToString("") { "%02x".format(it.toInt() and 0xff) }
    }

    /** What the fingerprint is made of (local addresses only; safe to log). */
    private fun describe(lp: LinkProperties): String? {
        val v4 = lp.linkAddresses.firstOrNull { it.address is Inet4Address } ?: return null
        val prefix = v4.prefixLength
        val bytes = v4.address.address.clone()
        for (i in bytes.indices) {
            val keep = (prefix - i * 8).coerceIn(0, 8)
            bytes[i] = (bytes[i].toInt() and (0xff shl (8 - keep))).toByte()
        }
        val subnet = bytes.joinToString(".") { (it.toInt() and 0xff).toString() } + "/$prefix"
        val gateway = lp.routes.firstOrNull { it.isDefaultRoute && it.gateway is Inet4Address }?.gateway?.hostAddress
        val dhcp = lp.dhcpServerAddress?.hostAddress
        val dns = lp.dnsServers.filterIsInstance<Inet4Address>().mapNotNull { it.hostAddress }.sorted().joinToString("+")
        return "net=$subnet;gw=$gateway;dhcp=$dhcp;dns=$dns;dom=${lp.domains.orEmpty()}"
    }

    private fun trusted(context: Context): MutableList<String> =
        prefs(context).getString(KEY_NETWORKS, null)?.split(',')?.filter { it.isNotBlank() }?.toMutableList()
            ?: mutableListOf()

    private fun prefs(context: Context) = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)

    private fun wifiIntent(context: Context): PendingIntent = PendingIntent.getBroadcast(
        context, 0, Intent(context, WifiReceiver::class.java),
        // Mutable: Android attaches the network to it. Explicit intent, so nobody else can use it.
        PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_MUTABLE,
    )
}

/** Wireless debugging was switched on or off, or 15 minutes went by (see [WirelessDebugging.arm]). */
class AdbWifiJob : JobService() {
    override fun onStartJob(params: JobParameters): Boolean {
        val check = params.jobId == WirelessDebugging.CHECK_JOB
        // Stay a running job until it's done: HyperOS freezes idle apps, delayed work included.
        WirelessDebugging.restoreIfNeeded(this, if (check) "check" else "switched") {
            // Before finishing, so a change in the meantime isn't missed.
            if (!check) WirelessDebugging.arm(this)
            jobFinished(params, false)
        }
        return true
    }

    override fun onStopJob(params: JobParameters): Boolean {
        WirelessDebugging.arm(this)
        return false
    }
}

/** Wi-Fi connected while we were waiting for it. */
class WifiReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val pending = goAsync()
        WirelessDebugging.restoreIfNeeded(context, "Wi-Fi connected") { pending.finish() }
    }
}

/** After a restart (Android always starts with Wireless debugging off) or an update. */
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        when (intent.action) {
            Intent.ACTION_BOOT_COMPLETED -> {
                WirelessDebugging.arm(context)
                val pending = goAsync()
                WirelessDebugging.restoreIfNeeded(context, "after restart") { pending.finish() }
            }
            Intent.ACTION_MY_PACKAGE_REPLACED -> WirelessDebugging.arm(context)
        }
    }
}
