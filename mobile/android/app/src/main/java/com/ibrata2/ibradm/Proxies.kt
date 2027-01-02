package com.ibrata2.ibradm

import android.content.Context
import android.content.SharedPreferences
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.util.Log
import androidx.webkit.ProxyConfig
import androidx.webkit.ProxyController
import androidx.webkit.WebViewFeature
import org.json.JSONArray
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.InetSocketAddress
import java.net.Proxy
import java.net.URL
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import kotlin.concurrent.thread

/** The browser's proxy, to open sites that are blocked where you live.
 *
 *  - «تلقائي» (auto, the default): every site opens directly; a site that does not open (blocked) is remembered and
 *    only that site goes through the proxy from then on — open sites never get slower.
 *  - «دائماً» (always): every page of the browser goes through the proxy (YouTube's tab never does).
 *  - «مطفّأ» (off).
 *
 *  Free public proxies are fetched from public lists, each one is tested (a real secure page through it) and timed,
 *  and the list is kept fastest first. The fastest is used; when it stops working the next one is taken. */
object Proxies {
    class Item(val address: String, var ms: Long, var checked: Long, val own: Boolean = false)

    const val OFF = "off"
    const val AUTO = "auto"
    const val ALWAYS = "always"

    private lateinit var p: SharedPreferences
    private val main = Handler(Looper.getMainLooper())
    val items = mutableListOf<Item>()
    val blocked = mutableSetOf<String>()
    private val busy = AtomicBoolean(false)

    fun init(ctx: Context) {
        p = ctx.getSharedPreferences("proxies", Context.MODE_PRIVATE)
        try {
            val a = JSONArray(p.getString("items", "[]"))
            for (i in 0 until a.length()) a.getJSONObject(i).let {
                items += Item(it.getString("a"), it.optLong("ms", 9999), it.optLong("at"), it.optBoolean("own"))
            }
        } catch (_: Throwable) { }
        blocked += p.getStringSet("blocked", emptySet()) ?: emptySet()
    }

    var mode: String
        get() = p.getString("mode", AUTO) ?: AUTO
        set(v) { p.edit().putString("mode", v).apply(); apply() }

    /** The proxy in use ("host:port"): the one picked by hand, or the fastest that works. */
    var current: String?
        get() = p.getString("current", null)?.takeIf { c -> synchronized(items) { items.any { it.address == c } } }
            ?: synchronized(items) { items.firstOrNull()?.address }
        set(v) { p.edit().putString("current", v).apply(); apply() }

    val checking get() = busy.get()

    fun save() {
        val a = JSONArray()
        synchronized(items) {
            items.sortBy { it.ms } // fastest first
            items.forEach { a.put(JSONObject().put("a", it.address).put("ms", it.ms).put("at", it.checked).put("own", it.own)) }
        }
        p.edit().putString("items", a.toString()).putStringSet("blocked", HashSet(blocked)).apply()
    }

    private fun host(url: String?) = Uri.parse(url ?: "").host?.lowercase()?.removePrefix("www.")

    fun isBlocked(url: String?) = host(url)?.let { it in blocked } == true

    /** The browser is on a page that opens through the proxy: then ALL of that page goes through it — its videos
     *  and pictures often come from other sites (which are blocked too), not only the page itself. */
    @Volatile var pageProxied = false
        private set

    /** The browser tells which page it is opening (before it loads). */
    fun page(url: String?) {
        val on = mode == ALWAYS || (mode == AUTO && isBlocked(url))
        if (on != pageProxied) { pageProxied = on; apply() }
    }

    /** Sends this site (and its sub-sites) through the proxy from now on. */
    fun markBlocked(url: String?): Boolean {
        val h = host(url) ?: return false
        if (!blocked.add(h)) return false
        save(); page(url); apply(); return true
    }

    fun unmark(url: String?) { host(url)?.let { if (blocked.remove(it)) { save(); apply() } } }

    /** Does a download of this link go through the proxy? (the same rule as the browser) */
    fun forUrl(url: String): String? = when (mode) {
        ALWAYS -> current
        AUTO -> if (isBlocked(url)) current else null
        else -> null
    }

    /** The working proxy failed: the next fastest one takes its place. Returns false when there is no other. */
    fun next(): Boolean {
        val c = current ?: return false
        synchronized(items) {
            val i = items.indexOfFirst { it.address == c }
            if (i < 0 || items.size < 2) return false
            val bad = items.removeAt(i)
            if (bad.own) items += bad.also { it.ms = 9999 } // your own proxy is kept, at the end
        }
        p.edit().remove("current").apply()
        save(); apply(); return current != null
    }

    fun addOwn(address: String): Boolean {
        val a = address.trim().removePrefix("http://").removePrefix("https://").trimEnd('/')
        if (!Regex("^[A-Za-z0-9.\\-]+:\\d{2,5}$").matches(a)) return false
        synchronized(items) { items.removeAll { it.address == a }; items.add(0, Item(a, 1, System.currentTimeMillis(), own = true)) }
        p.edit().putString("current", a).apply()
        save(); apply(); return true
    }

    fun remove(address: String) {
        synchronized(items) { items.removeAll { it.address == address } }
        if (p.getString("current", null) == address) p.edit().remove("current").apply()
        save(); apply()
    }

    /** Tells the web pages of the app which proxy to use (YouTube's tab always stays direct). */
    fun apply() {
        if (!WebViewFeature.isFeatureSupported(WebViewFeature.PROXY_OVERRIDE)) return
        val ctl = ProxyController.getInstance()
        val proxy = current
        val reverse = WebViewFeature.isFeatureSupported(WebViewFeature.PROXY_OVERRIDE_REVERSE_BYPASS)
        val use = proxy != null && when (mode) { ALWAYS -> true; AUTO -> blocked.isNotEmpty() || pageProxied; else -> false }
        val done = Runnable { }
        val run = java.util.concurrent.Executor { it.run() }
        try {
            if (!use) { ctl.clearProxyOverride(run, done); return }
            val b = ProxyConfig.Builder().addProxyRule(proxy!!)
            if (mode == AUTO && reverse && !pageProxied) {
                // only the blocked sites go through the proxy
                b.setReverseBypassEnabled(true)
                blocked.forEach { b.addBypassRule(it); b.addBypassRule("*.$it") }
            } else {
                b.addBypassRule("<local>")
                listOf("youtube.com", "*.youtube.com", "*.googlevideo.com", "*.ytimg.com", "*.ggpht.com", "youtu.be").forEach { b.addBypassRule(it) }
            }
            ctl.setProxyOverride(b.build(), run, done)
        } catch (e: Throwable) { Log.w("IBRA", "proxy: ${e.message}") }
    }

    private val lists = listOf(
        "https://api.proxyscrape.com/v2/?request=displayproxies&protocol=http&timeout=6000&country=all&ssl=yes&anonymity=all",
        "https://raw.githubusercontent.com/TheSpeedX/PROXY-List/master/http.txt",
        "https://raw.githubusercontent.com/monosans/proxy-list/main/proxies/http.txt",
        "https://raw.githubusercontent.com/clarketm/proxy-list/master/proxy-list-raw.txt",
        "https://raw.githubusercontent.com/ShiftyTR/Proxy-List/master/https.txt",
    )

    private fun download(url: String): String {
        val c = URL(url).openConnection() as HttpURLConnection
        c.connectTimeout = 10000; c.readTimeout = 15000
        c.setRequestProperty("User-Agent", "Mozilla/5.0")
        return c.inputStream.use { it.readBytes().decodeToString() }.also { c.disconnect() }
    }

    /** How long a secure page takes through this proxy (ms), or null when it does not work. */
    fun test(address: String, timeout: Int = 7000): Long? = try {
        val (h, port) = address.substringBeforeLast(':') to address.substringAfterLast(':').toInt()
        val t0 = System.nanoTime()
        val c = URL("https://www.google.com/generate_204").openConnection(Proxy(Proxy.Type.HTTP, InetSocketAddress(h, port))) as HttpURLConnection
        c.connectTimeout = timeout; c.readTimeout = timeout; c.instanceFollowRedirects = false
        c.setRequestProperty("User-Agent", "Mozilla/5.0")
        val code = c.responseCode
        c.disconnect()
        if (code == 204) (System.nanoTime() - t0) / 1_000_000 else null
    } catch (_: Throwable) { null }

    /** Fetches new proxies (when [fetch]) and tests them all, fastest first. [progress] is told (tested, total, found)
     *  on the main thread; [done] gets how many work. */
    fun refresh(fetch: Boolean, progress: (Int, Int, Int) -> Unit, done: (Int) -> Unit) {
        if (!busy.compareAndSet(false, true)) return
        thread(name = "proxies") {
            try {
                val old = synchronized(items) { items.map { it.address } }
                val own = synchronized(items) { items.filter { it.own }.map { it.address } }
                val candidates = LinkedHashSet<String>(old)
                if (fetch) {
                    val pool = Executors.newFixedThreadPool(lists.size)
                    val texts = lists.map { u -> pool.submit<String> { try { download(u) } catch (e: Throwable) { Log.w("IBRA", "proxy list $u: ${e.message}"); "" } } }
                    val fresh = texts.flatMap { f ->
                        try { Regex("(\\d{1,3}(?:\\.\\d{1,3}){3}):(\\d{2,5})").findAll(f.get(30, TimeUnit.SECONDS)).map { "${it.groupValues[1]}:${it.groupValues[2]}" }.toList() }
                        catch (_: Throwable) { emptyList() }
                    }.distinct().shuffled().take(600)
                    pool.shutdownNow()
                    candidates += fresh
                }
                val all = candidates.toList()
                val tested = AtomicInteger(0)
                val good = java.util.Collections.synchronizedList(mutableListOf<Item>())
                val pool = Executors.newFixedThreadPool(64)
                val stop = AtomicBoolean(false)
                all.forEach { a ->
                    pool.execute {
                        if (!stop.get()) {
                            val ms = test(a)
                            if (ms != null) good += Item(a, ms, System.currentTimeMillis(), a in own)
                            if (good.size >= 40) stop.set(true) // enough to choose from
                        }
                        val n = tested.incrementAndGet()
                        if (n % 10 == 0 || n == all.size) main.post { progress(n, all.size, good.size) }
                    }
                }
                pool.shutdown()
                pool.awaitTermination(4, TimeUnit.MINUTES)
                synchronized(items) {
                    items.clear()
                    items += good.sortedBy { it.ms }
                    // your own proxy stays in the list even when it did not answer now
                    own.filter { o -> items.none { it.address == o } }.forEach { items += Item(it, 9999, System.currentTimeMillis(), true) }
                }
                if (p.getString("current", null)?.let { c -> good.none { it.address == c } } == true) p.edit().remove("current").apply()
                save()
                main.post { apply(); done(good.size) }
            } catch (e: Throwable) {
                Log.w("IBRA", "proxies: ${e.message}")
                main.post { done(0) }
            } finally { busy.set(false) }
        }
    }
}
