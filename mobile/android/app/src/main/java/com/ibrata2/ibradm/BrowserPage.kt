package com.ibrata2.ibradm

import android.annotation.SuppressLint
import android.app.Activity
import android.graphics.Bitmap
import android.graphics.Color
import android.net.Uri
import android.view.View
import android.view.ViewGroup
import android.webkit.URLUtil
import android.webkit.WebChromeClient
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.FrameLayout

/** A web browser inside the app: any site, files it opens are downloaded by the app, and blocked sites open through
 *  the proxy (see [Proxies]). */
@SuppressLint("SetJavaScriptEnabled")
class BrowserPage(
    private val activity: Activity,
    private val onUrl: (String?) -> Unit,
    private val onProgress: (Int) -> Unit,
    private val onDownload: (String) -> Unit,
    private val onNote: (String) -> Unit,
) {
    val web = WebView(activity)
    private var fullscreen: View? = null
    private var fullscreenDone: WebChromeClient.CustomViewCallback? = null
    /** Tries of the page that is opening through a proxy (a dead proxy is swapped for the next one, a few times). */
    private var retries = 0
    private var lastFailed: String? = null

    init {
        web.setBackgroundColor(Color.WHITE)
        web.settings.apply {
            javaScriptEnabled = true
            domStorageEnabled = true
            loadWithOverviewMode = true
            useWideViewPort = true
            builtInZoomControls = true
            displayZoomControls = false
            setSupportMultipleWindows(false)
            mediaPlaybackRequiresUserGesture = true
            cacheMode = WebSettings.LOAD_DEFAULT
        }
        web.webViewClient = object : WebViewClient() {
            override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
                val u = request.url
                if (!(u.scheme == "http" || u.scheme == "https")) return true // app links (intent://, market://…) are not opened
                if (request.isForMainFrame && Proxies.mode == Proxies.AUTO) {
                    val was = Proxies.pageProxied
                    Proxies.page(u.toString())
                    // the way through changed (blocked site ↔ open site): load it again once the proxy is set
                    if (was != Proxies.pageProxied) { view.postDelayed({ view.loadUrl(u.toString()) }, 300); return true }
                }
                return false
            }
            override fun onPageStarted(view: WebView, url: String?, favicon: Bitmap?) { Proxies.page(url); onUrl(url) }
            override fun onPageFinished(view: WebView, url: String?) {
                if (url != null && url == lastFailed) return
                retries = 0; onUrl(url)
            }
            override fun doUpdateVisitedHistory(view: WebView, url: String?, isReload: Boolean) { onUrl(url) }
            override fun onReceivedError(view: WebView, request: WebResourceRequest, error: WebResourceError) {
                if (!request.isForMainFrame) return
                val url = request.url.toString()
                lastFailed = url
                val blockedLike = error.errorCode in setOf(WebViewClient.ERROR_HOST_LOOKUP, WebViewClient.ERROR_CONNECT, WebViewClient.ERROR_TIMEOUT, WebViewClient.ERROR_IO, WebViewClient.ERROR_FAILED_SSL_HANDSHAKE, WebViewClient.ERROR_UNKNOWN, WebViewClient.ERROR_PROXY_AUTHENTICATION)
                if (!blockedLike) return
                val viaProxy = Proxies.mode == Proxies.ALWAYS || (Proxies.mode == Proxies.AUTO && Proxies.isBlocked(url))
                when {
                    Proxies.mode == Proxies.OFF -> onNote(L.t("الموقع ما انفتح. إذا محجوب، شغّل البروكسي 🛡", "The site didn't open. If it's blocked, turn on the proxy 🛡"))
                    Proxies.current == null -> onNote(L.t("ماكو بروكسي شغّال بعد — اضغط 🛡 ثم «جلب بروكسيات جديدة»", "No working proxy yet — tap 🛡 then “Get new proxies”"))
                    !viaProxy -> {
                        // opened directly and failed: this site is blocked here, it goes through the proxy from now on
                        Proxies.markBlocked(url)
                        onNote(L.t("الموقع محجوب — ينفتح هسه عبر البروكسي", "Site blocked — opening it through the proxy"))
                        retries = 1; view.postDelayed({ view.loadUrl(url) }, 400)
                    }
                    retries < 4 && Proxies.next() -> {
                        retries++
                        onNote(L.t("البروكسي ما اشتغل — أجرّب اللي بعده ($retries)", "That proxy failed — trying the next one ($retries)"))
                        view.postDelayed({ view.loadUrl(url) }, 400)
                    }
                    else -> onNote(L.t("تعذّر فتح الموقع حتى بالبروكسي. جرّب «جلب بروكسيات جديدة»", "Couldn't open the site even through the proxy. Try “Get new proxies”"))
                }
            }
        }
        web.webChromeClient = object : WebChromeClient() {
            override fun onProgressChanged(view: WebView, newProgress: Int) = onProgress(newProgress)
            override fun onShowCustomView(view: View, callback: CustomViewCallback) {
                fullscreen = view; fullscreenDone = callback
                (activity.window.decorView as FrameLayout).addView(view, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
                activity.window.decorView.systemUiVisibility = View.SYSTEM_UI_FLAG_FULLSCREEN or View.SYSTEM_UI_FLAG_HIDE_NAVIGATION or View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
            }
            override fun onHideCustomView() {
                fullscreen?.let { (activity.window.decorView as FrameLayout).removeView(it) }
                fullscreen = null
                fullscreenDone?.onCustomViewHidden()
                activity.window.decorView.systemUiVisibility = 0
            }
        }
        // a file the page wants to download goes to the app's downloader (like IDM)
        web.setDownloadListener { url, _, _, _, _ -> if (URLUtil.isNetworkUrl(url)) onDownload(url) }
    }

    private var started = false
    /** The first page opens when the tab is first shown (not at the app's start). */
    fun start() { if (!started) { started = true; web.loadUrl(Prefs.browserHome) } }

    fun home() = web.loadUrl(Prefs.browserHome)

    /** Opens what was typed: a link, or a search. */
    fun go(input: String) {
        val t = input.trim()
        if (t.isEmpty()) return
        retries = 0
        val url = when {
            Regex("^[a-z]+://", RegexOption.IGNORE_CASE).containsMatchIn(t) -> t
            !t.contains(' ') && Regex("^[\\w\\-]+(\\.[\\w\\-]+)+(:\\d+)?(/.*)?$").matches(t) -> "https://$t"
            else -> "https://www.google.com/search?q=" + Uri.encode(t)
        }
        val was = Proxies.pageProxied
        Proxies.page(url)
        if (was != Proxies.pageProxied) web.postDelayed({ web.loadUrl(url) }, 300) else web.loadUrl(url)
    }

    fun reload() { retries = 0; web.reload() }

    fun back(): Boolean {
        if (fullscreen != null) { web.webChromeClient?.onHideCustomView(); return true }
        if (web.canGoBack()) { web.goBack(); return true }
        return false
    }
}
