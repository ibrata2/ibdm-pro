package com.ibrata2.ibradm

import android.annotation.SuppressLint
import android.app.Activity
import android.graphics.Color
import android.net.Uri
import android.view.View
import android.view.ViewGroup
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.FrameLayout
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature

/** YouTube inside the app: browse and watch, download the video you are on, and keep it playing (the sound) when you
 * leave the app or lock the phone. */
@SuppressLint("SetJavaScriptEnabled")
class YouTubePage(private val activity: Activity, private val onUrl: (String?) -> Unit) {
    val web = WebView(activity)
    private var fullscreen: View? = null
    private var fullscreenDone: WebChromeClient.CustomViewCallback? = null

    /** YouTube stops its video when the page is hidden: the page is told it is always visible. */
    private val keepPlaying = """
        (function () {
          try {
            Object.defineProperty(document, 'hidden', { configurable: true, get: function () { return false; } });
            Object.defineProperty(document, 'visibilityState', { configurable: true, get: function () { return 'visible'; } });
            Object.defineProperty(document, 'webkitHidden', { configurable: true, get: function () { return false; } });
            Object.defineProperty(document, 'webkitVisibilityState', { configurable: true, get: function () { return 'visible'; } });
          } catch (e) {}
          var stop = function (e) { e.stopImmediatePropagation(); };
          ['visibilitychange', 'webkitvisibilitychange'].forEach(function (n) { document.addEventListener(n, stop, true); window.addEventListener(n, stop, true); });
          window.addEventListener('pagehide', stop, true);
          window.addEventListener('blur', stop, true);
        })();
    """.trimIndent()

    init {
        web.setBackgroundColor(Color.BLACK)
        web.settings.apply {
            javaScriptEnabled = true
            domStorageEnabled = true
            mediaPlaybackRequiresUserGesture = false
            loadWithOverviewMode = true
            useWideViewPort = true
            cacheMode = WebSettings.LOAD_DEFAULT
        }
        if (WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT)) {
            WebViewCompat.addDocumentStartJavaScript(web, keepPlaying, setOf("*"))
        }
        web.webViewClient = object : WebViewClient() {
            override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
                val u = request.url
                // YouTube pages stay here; app links (intent://, vnd.youtube://) are not opened
                return !(u.scheme == "http" || u.scheme == "https")
            }
            override fun onPageStarted(view: WebView, url: String?, favicon: android.graphics.Bitmap?) {
                if (!WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT)) view.evaluateJavascript(keepPlaying, null)
                onUrl(url)
            }
            override fun doUpdateVisitedHistory(view: WebView, url: String?, isReload: Boolean) { onUrl(url) }
        }
        web.webChromeClient = object : WebChromeClient() {
            // the video's full-screen button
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
        web.loadUrl(Prefs.youtubeHome)
    }

    fun home() = web.loadUrl(Prefs.youtubeHome)

    /** Back inside the site (or out of full screen); false when there is nowhere to go back to. */
    fun back(): Boolean {
        if (fullscreen != null) { web.webChromeClient?.onHideCustomView(); return true }
        if (web.canGoBack()) { web.goBack(); return true }
        return false
    }

    /** Asks the page whether its video is playing. */
    fun isPlaying(result: (Boolean) -> Unit) =
        web.evaluateJavascript("(function(){var v=document.querySelector('video');return !!(v&&!v.paused);})()") { result(it == "true") }

    fun play() = web.evaluateJavascript("(function(){var v=document.querySelector('video');if(v&&v.paused)v.play();})()", null)
    fun pause() = web.evaluateJavascript("(function(){var v=document.querySelector('video');if(v)v.pause();})()", null)

    companion object {
        /** The video page you are on (a watch page or a Short), as a link the downloader understands. */
        fun videoLink(url: String?): String? {
            val u = Uri.parse(url ?: return null)
            if (u.host?.endsWith("youtube.com") != true) return null
            val parts = u.pathSegments
            if (parts.firstOrNull() == "shorts" && parts.size > 1) return "https://www.youtube.com/watch?v=${parts[1]}"
            if (parts.firstOrNull() == "watch") u.getQueryParameter("v")?.let { return "https://www.youtube.com/watch?v=$it" }
            return null
        }
    }
}
