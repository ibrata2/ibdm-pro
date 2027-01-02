package com.ibrata2.ibradm

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.content.ClipboardManager
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.graphics.Bitmap
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.text.InputType
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.inputmethod.EditorInfo
import android.widget.Button
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.HorizontalScrollView
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast
import android.webkit.CookieManager
import android.webkit.WebStorage
import com.yausername.youtubedl_android.YoutubeDL
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import kotlin.concurrent.thread

/** Five pages: YouTube (browse, watch, download, keeps playing in the background), the browser (any site, blocked
 * sites through a proxy), the downloader (paste or share a link), my files (play, share, gallery, MP3, delete) and
 * settings. */
class MainActivity : Activity() {
    private companion object { const val WEB = 1; const val DL = 2; const val FILES = 3; const val SET = 4 }
    private val bg = Color.parseColor("#0E0E11")
    private val card = Color.parseColor("#1A1A1F")
    private val line = Color.parseColor("#2C2C33")
    private val ink = Color.parseColor("#F2F2F4")
    private val muted = Color.parseColor("#A0A0AA")
    private val red = Color.parseColor("#D7141F")
    private val green = Color.parseColor("#4CC26B")

    private lateinit var link: EditText
    private lateinit var active: LinearLayout
    private lateinit var list: LinearLayout
    private lateinit var updateBar: TextView
    private lateinit var youtube: YouTubePage
    private lateinit var ytDownload: TextView
    private lateinit var browser: BrowserPage
    private lateinit var address: EditText
    private lateinit var shield: TextView
    private lateinit var loading: ProgressBar
    private val pages = mutableListOf<View>()
    private val tabs = mutableListOf<TextView>()
    private var tab = 0
    private var mode = "best"
    private val modeButtons = mutableListOf<Pair<String, TextView>>()
    private val thumbs = HashMap<String, Bitmap?>()
    private val refresh = { render() }
    /** The car app: a wide head-unit screen — menu down the side, the pages laid out side by side, bigger to tap. */
    private val car = BuildConfig.CAR
    private lateinit var listRight: LinearLayout

    private fun dp(v: Int) = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v.toFloat(), resources.displayMetrics).toInt()
    private fun round(color: Int, radius: Int = 14, stroke: Int? = null) = GradientDrawable().apply {
        setColor(color); cornerRadius = dp(radius).toFloat(); if (stroke != null) setStroke(dp(1), stroke)
    }
    private fun text(s: String, size: Float = 14f, color: Int = ink, bold: Boolean = false) = TextView(this).apply {
        text = s; setTextColor(color); textSize = size; if (bold) typeface = Typeface.DEFAULT_BOLD
    }
    private fun button(s: String, color: Int = card, fg: Int = ink, click: () -> Unit) = TextView(this).apply {
        text = s; setTextColor(fg); textSize = 14f; typeface = Typeface.DEFAULT_BOLD; gravity = Gravity.CENTER
        setPadding(dp(14), dp(10), dp(14), dp(10)); background = round(color, 12, if (color == card) line else null)
        isClickable = true; setOnClickListener { click() }
    }
    private fun toast(s: String) = Toast.makeText(this, s, Toast.LENGTH_SHORT).show()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.decorView.layoutDirection = if (L.ar) View.LAYOUT_DIRECTION_RTL else View.LAYOUT_DIRECTION_LTR
        mode = Prefs.defaultMode
        val root = LinearLayout(this).apply { orientation = if (car) LinearLayout.HORIZONTAL else LinearLayout.VERTICAL; setBackgroundColor(bg) }
        val content = FrameLayout(this)
        pages += youtubePage()
        pages += browserPage()
        pages += downloaderPage()
        pages += filesPage()
        pages += settingsPage()
        pages.forEach { content.addView(it, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT)) }

        // the menu: a bar at the bottom on the phone, a column down the side in the car
        val nav = LinearLayout(this).apply {
            orientation = if (car) LinearLayout.VERTICAL else LinearLayout.HORIZONTAL; setBackgroundColor(Color.parseColor("#141418"))
            if (car) { gravity = Gravity.CENTER_HORIZONTAL; setPadding(dp(6), dp(10), dp(6), dp(10)) } else setPadding(0, dp(4), 0, dp(4))
        }
        if (car) nav.addView(ImageView(this).apply { setImageResource(R.drawable.logo) }, LinearLayout.LayoutParams(dp(46), dp(46)).apply { bottomMargin = dp(8) })
        listOf("▶" to "YouTube", "🌐" to L.t("المتصفح", "Browser"), "⬇" to L.t("المحمّل", "Downloader"), "📁" to L.t("ملفاتي", "My files"), "⚙" to L.t("الإعدادات", "Settings")).forEachIndexed { i, (icon, name) ->
            val b = TextView(this).apply {
                text = "$icon\n$name"; gravity = Gravity.CENTER; textSize = if (car) 15f else 12f
                setPadding(0, dp(if (car) 12 else 6), 0, dp(if (car) 12 else 6))
                isClickable = true; setOnClickListener { show(i) }
            }
            tabs += b
            nav.addView(b, if (car) LinearLayout.LayoutParams(dp(104), 0, 1f) else LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        }
        if (car) {
            root.addView(nav, LinearLayout.LayoutParams(WRAP_CONTENT, MATCH_PARENT))
            root.addView(content, LinearLayout.LayoutParams(0, MATCH_PARENT, 1f))
        } else {
            root.addView(content, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
            root.addView(nav)
        }
        setContentView(root)

        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED)
            requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1)
        PlaybackService.onStop = { runOnUiThread { youtube.pause() } }
        show(0)
        handle(intent)
        if (Downloads.jobs.any { it.status == Job.WAITING }) DownloadService.start(this)
        checkUpdate()
    }

    private fun show(i: Int) {
        tab = i
        pages.forEachIndexed { k, p -> p.visibility = if (k == i) View.VISIBLE else View.GONE }
        tabs.forEachIndexed { k, t ->
            t.setTextColor(if (k == i) red else muted); t.typeface = if (k == i) Typeface.DEFAULT_BOLD else Typeface.DEFAULT
            if (car) t.background = if (k == i) round(Color.parseColor("#2A1416"), 14) else null
        }
        if (i == FILES) render()
        if (i == WEB) { browser.start(); paintShield() }
    }

    // ---------- YouTube ----------

    private fun youtubePage(): View {
        val v = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        val bar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; setBackgroundColor(Color.parseColor("#141418"))
            setPadding(dp(8), dp(6), dp(8), dp(6)); layoutDirection = View.LAYOUT_DIRECTION_LTR
        }
        fun icon(s: String, c: () -> Unit) = bar.addView(text(s, 20f, ink).apply {
            setPadding(dp(12), dp(4), dp(12), dp(4)); isClickable = true; setOnClickListener { c() } })
        youtube = YouTubePage(this) { url -> runOnUiThread { ytDownload.visibility = if (YouTubePage.videoLink(url) != null) View.VISIBLE else View.GONE } }
        icon("‹") { youtube.back() }
        icon("›") { if (youtube.web.canGoForward()) youtube.web.goForward() }
        icon("⟳") { youtube.web.reload() }
        icon("⌂") { youtube.home() }
        bar.addView(View(this), LinearLayout.LayoutParams(0, 1, 1f))
        ytDownload = button(L.t("⬇ تحميل", "⬇ Download"), red, Color.WHITE) { downloadFromYouTube() }.apply { visibility = View.GONE; setPadding(dp(14), dp(6), dp(14), dp(6)) }
        bar.addView(ytDownload)
        v.addView(bar)
        v.addView(youtube.web, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        return v
    }

    private fun downloadFromYouTube() { askQuality(YouTubePage.videoLink(youtube.web.url) ?: return) }

    /** A file the browser page wants to download (any type): straight to the downloader. */
    private fun downloadFile(url: String) {
        val name = Uri.parse(url).lastPathSegment?.takeIf { it.isNotBlank() } ?: url
        AlertDialog.Builder(this, android.R.style.Theme_DeviceDefault_Dialog_Alert)
            .setTitle(L.t("تحميل الملف", "Download the file")).setMessage(name)
            .setPositiveButton(L.t("⬇ تحميل", "⬇ Download")) { _, _ ->
                Downloads.add(this, Job(url = url, mode = "best", proxy = Proxies.pageProxied))
                DownloadService.start(this)
                toast(L.t("بدأ التحميل — شوفه بـ «ملفاتي»", "Download started — see “My files”"))
            }.setNegativeButton(L.t("إلغاء", "Cancel"), null).show()
    }

    private fun askQuality(url: String, title: String = L.t("تحميل هذا الفيديو", "Download this video")) {
        val keys = arrayOf("best", "1080", "720", "480", "mp3")
        val names = arrayOf(L.t("فيديو — أفضل جودة", "Video — best"), "1080p", "720p", "480p", L.t("صوت MP3", "Audio MP3"))
        AlertDialog.Builder(this, android.R.style.Theme_DeviceDefault_Dialog_Alert)
            .setTitle(title)
            .setItems(names) { _, w ->
                Downloads.add(this, Job(url = url, mode = keys[w], proxy = tab == WEB && Proxies.pageProxied))
                DownloadService.start(this)
                toast(L.t("بدأ التحميل — شوفه بـ «ملفاتي»", "Download started — see “My files”"))
            }.show()
    }

    override fun onBackPressed() {
        if (tab == 0 && youtube.back()) return
        if (tab == WEB && browser.back()) return
        if (tab != 0) { show(0); return }
        @Suppress("DEPRECATION") super.onBackPressed()
    }

    override fun onStop() {
        super.onStop()
        // leaving the app: a YouTube video that plays keeps going (the page is never paused here); nothing playing → no notification
        youtube.isPlaying { playing ->
            if (playing && Prefs.backgroundPlay) {
                youtube.web.postDelayed({ youtube.play() }, 400)
                youtube.web.postDelayed({ youtube.play() }, 1500)
            } else {
                if (!Prefs.backgroundPlay) youtube.pause()
                PlaybackService.stop(this)
            }
        }
    }

    override fun onPause() {
        super.onPause()
        Downloads.unwatch(refresh)
        // started while the app is still on screen (Android does not allow it later); stopped again if nothing plays
        if (Prefs.backgroundPlay && youtube.web.url != null) try { PlaybackService.start(this) } catch (_: Throwable) { }
    }

    override fun onStart() {
        super.onStart()
        PlaybackService.stop(this)
    }

    // ---------- the browser ----------

    private fun browserPage(): View {
        val v = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        val bar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; setBackgroundColor(Color.parseColor("#141418"))
            setPadding(dp(4), dp(6), dp(6), dp(6)); layoutDirection = View.LAYOUT_DIRECTION_LTR
        }
        fun icon(s: String, c: () -> Unit) = text(s, if (car) 22f else 19f, ink).apply {
            setPadding(dp(if (car) 12 else 8), dp(4), dp(if (car) 12 else 8), dp(4)); isClickable = true; setOnClickListener { c() } }
        browser = BrowserPage(this,
            onUrl = { url -> runOnUiThread { if (!address.hasFocus()) address.setText(url ?: ""); paintShield() } },
            onProgress = { p -> runOnUiThread { loading.progress = p; loading.visibility = if (p in 1..99) View.VISIBLE else View.INVISIBLE } },
            onDownload = { url -> runOnUiThread { downloadFile(url) } },
            onNote = { s -> runOnUiThread { toast(s); paintShield() } })
        bar.addView(icon("‹") { browser.back() })
        bar.addView(icon("›") { if (browser.web.canGoForward()) browser.web.goForward() })
        bar.addView(icon("⟳") { browser.reload() })
        address = EditText(this).apply {
            hint = L.t("ابحث أو اكتب رابط", "Search or type a link"); setHintTextColor(muted); setTextColor(ink); textSize = 14f; isSingleLine = true
            inputType = InputType.TYPE_TEXT_VARIATION_URI; imeOptions = EditorInfo.IME_ACTION_GO; textDirection = View.TEXT_DIRECTION_FIRST_STRONG
            background = round(bg, 18, line); setPadding(dp(12), dp(8), dp(12), dp(8)); setSelectAllOnFocus(true)
            setOnEditorActionListener { t, _, _ ->
                browser.go(t.text.toString()); t.clearFocus()
                (getSystemService(INPUT_METHOD_SERVICE) as android.view.inputmethod.InputMethodManager).hideSoftInputFromWindow(t.windowToken, 0)
                true
            }
        }
        bar.addView(address, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginStart = dp(4); marginEnd = dp(4) })
        shield = icon("🛡") { proxyDialog() }
        bar.addView(shield)
        bar.addView(icon("⬇") { browser.web.url?.let { askQuality(it, L.t("تحميل من هذه الصفحة", "Download from this page")) } })
        bar.addView(icon("⌂") { browser.home() })
        v.addView(bar)
        loading = ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal).apply {
            max = 100; visibility = View.INVISIBLE; progressTintList = android.content.res.ColorStateList.valueOf(red)
        }
        v.addView(loading, LinearLayout.LayoutParams(MATCH_PARENT, dp(3)))
        v.addView(browser.web, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        return v
    }

    /** The 🛡 button: red when this page goes through the proxy. */
    private fun paintShield() {
        if (!::shield.isInitialized) return
        val url = browser.web.url
        val on = Proxies.current != null && (Proxies.mode == Proxies.ALWAYS || (Proxies.mode == Proxies.AUTO && Proxies.isBlocked(url)))
        shield.background = if (on) round(red, 10) else null
    }

    private fun modeName(m: String) = when (m) {
        Proxies.ALWAYS -> L.t("دائماً — كل المواقع عبر البروكسي", "Always — every site through the proxy")
        Proxies.OFF -> L.t("مطفّأ", "Off")
        else -> L.t("تلقائي — بس المواقع المحجوبة", "Automatic — blocked sites only")
    }

    /** The proxy window: how it is used, this site, the list fastest first (pick one), get new ones, test again, add yours. */
    private fun proxyDialog() {
        val col = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(18), dp(8), dp(18), dp(8)) }
        val dialog = AlertDialog.Builder(this, android.R.style.Theme_DeviceDefault_Dialog_Alert)
            .setTitle(L.t("🛡 بروكسي المتصفح", "🛡 Browser proxy"))
            .setView(ScrollView(this).apply { addView(col) })
            .setNegativeButton(L.t("إغلاق", "Close"), null).create()
        fun reopen() { dialog.dismiss(); proxyDialog() }
        fun row(title: String, value: String, color: Int = ink, click: (() -> Unit)?) = col.addView(LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; background = round(card, 12, line); setPadding(dp(12), dp(10), dp(12), dp(10))
            addView(text(title, 14f, ink), LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            addView(text(value, 13f, color, true), LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { marginStart = dp(10) })
            if (click != null) { isClickable = true; setOnClickListener { click() } }
        }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(6) })

        row(L.t("الوضع", "Mode"), modeName(Proxies.mode), red) {
            val keys = arrayOf(Proxies.AUTO, Proxies.ALWAYS, Proxies.OFF)
            AlertDialog.Builder(this, android.R.style.Theme_DeviceDefault_Dialog_Alert).setTitle(L.t("الوضع", "Mode"))
                .setSingleChoiceItems(keys.map { modeName(it) }.toTypedArray(), keys.indexOf(Proxies.mode)) { d, w ->
                    Proxies.mode = keys[w]; d.dismiss(); reopen(); paintShield(); browser.web.postDelayed({ browser.reload() }, 500)
                }.show()
        }
        val url = browser.web.url
        val host = Uri.parse(url ?: "").host?.removePrefix("www.")
        if (host != null && Proxies.mode == Proxies.AUTO) {
            val b = Proxies.isBlocked(url)
            row(host, if (b) L.t("عبر البروكسي ✓", "Through proxy ✓") else L.t("مباشر", "Direct"), if (b) red else muted) {
                if (b) Proxies.unmark(url) else Proxies.markBlocked(url)
                reopen(); paintShield(); browser.web.postDelayed({ browser.reload() }, 500)
            }
        }

        val status = text("", 12.5f, muted).apply { setPadding(dp(2), dp(8), dp(2), dp(6)) }
        col.addView(status)
        val btns = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        fun run(fetch: Boolean) {
            if (Proxies.checking) return
            status.text = L.t("أجيب وأفحص البروكسيات…", "Getting and testing proxies…")
            Proxies.refresh(fetch, { n, total, found ->
                status.text = L.t("فحصت $n من $total — شغّالة: $found", "Tested $n of $total — working: $found")
            }) { found ->
                toast(if (found > 0) L.t("لقيت $found بروكسي شغّال، مرتّبات حسب السرعة", "Found $found working proxies, fastest first")
                      else L.t("ما لقيت بروكسي شغّال هسه، جرّب بعد شوية", "No working proxy found now, try again later"))
                if (dialog.isShowing) reopen()
                paintShield()
            }
        }
        btns.addView(button(L.t("⟳ جلب بروكسيات جديدة", "⟳ Get new proxies"), red, Color.WHITE) { run(true) }.apply { textSize = 13f },
            LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginEnd = dp(6) })
        btns.addView(button(L.t("⏱ فحص السرعة", "⏱ Test speed")) { run(false) }.apply { textSize = 13f },
            LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        col.addView(btns)
        col.addView(button(L.t("＋ إضافة بروكسي خاص بيك", "＋ Add your own proxy")) {
            val input = EditText(this).apply { hint = "1.2.3.4:8080"; textDirection = View.TEXT_DIRECTION_LTR; inputType = InputType.TYPE_TEXT_VARIATION_URI }
            AlertDialog.Builder(this, android.R.style.Theme_DeviceDefault_Dialog_Alert).setTitle(L.t("بروكسي HTTP (العنوان:المنفذ)", "HTTP proxy (host:port)"))
                .setView(input).setPositiveButton(L.t("إضافة", "Add")) { _, _ ->
                    if (Proxies.addOwn(input.text.toString())) { reopen(); paintShield() } else toast(L.t("اكتبه هيج: 1.2.3.4:8080", "Write it like 1.2.3.4:8080"))
                }.setNegativeButton(L.t("إلغاء", "Cancel"), null).show()
        }.apply { textSize = 13f }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(6); bottomMargin = dp(8) })

        val list = synchronized(Proxies.items) { Proxies.items.toList() }
        col.addView(text(if (list.isEmpty()) L.t("ماكو بروكسيات بعد — اضغط «جلب بروكسيات جديدة».", "No proxies yet — tap “Get new proxies”.")
                         else L.t("الأسرع بالأول — اضغط على واحد حتى تستعمله", "Fastest first — tap one to use it"), 12.5f, muted).apply { setPadding(dp(2), dp(4), dp(2), dp(6)) })
        val cur = Proxies.current
        list.take(40).forEach { item ->
            val ms = if (item.ms >= 9999) "—" else "${item.ms} ms"
            val speedColor = when { item.ms < 800 -> green; item.ms < 2000 -> Color.parseColor("#E0B040"); else -> red }
            col.addView(LinearLayout(this).apply {
                orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; layoutDirection = View.LAYOUT_DIRECTION_LTR
                background = round(if (item.address == cur) Color.parseColor("#2A1416") else card, 10, if (item.address == cur) red else line)
                setPadding(dp(12), dp(8), dp(12), dp(8))
                addView(text((if (item.address == cur) "● " else "") + item.address + (if (item.own) "  ★" else ""), 13.5f, ink), LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                addView(text(ms, 13f, speedColor, true))
                isClickable = true
                setOnClickListener { Proxies.current = item.address; reopen(); paintShield(); browser.web.postDelayed({ browser.reload() }, 500) }
                setOnLongClickListener { Proxies.remove(item.address); reopen(); true }
            }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(4) })
        }
        col.addView(text(L.t("البروكسيات مجانية وعامة: لا تسجّل دخول أو تدفع من خلالها. ضغطة طويلة على بروكسي تحذفه. التحميل من موقع محجوب يمر هم عبر البروكسي.",
            "These are free public proxies: don't sign in or pay through them. Long-press a proxy to remove it. Downloads from a blocked site also go through the proxy."), 11.5f, muted).apply { setPadding(dp(2), dp(8), dp(2), 0) })
        dialog.show()
        if (list.isEmpty() && !Proxies.checking) run(true)
    }

    // ---------- the downloader ----------

    private fun downloaderPage(): View {
        val page = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; setPadding(dp(8), 0, dp(8), 0) }
        val root = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(14), dp(16), 0) }

        // header: logo, name, "about"
        val head = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
        head.addView(ImageView(this).apply { setImageResource(R.drawable.logo) }, LinearLayout.LayoutParams(dp(42), dp(42)))
        val names = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(10), 0, dp(10), 0) }
        names.addView(text("IBRA Download Manager", 18f, ink, true))
        names.addView(text(L.t("برمجة و تطوير ابراهيم الخزرجي", "Programmed and developed by Ibrahim Al-Khazraji"), 11.5f, muted))
        head.addView(names, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        head.addView(button("ⓘ") { about() })
        root.addView(head)

        updateBar = button("", red, Color.WHITE) {}.apply { visibility = View.GONE }
        root.addView(updateBar, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(10) })

        // the link
        val box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; background = round(card, 16, line); setPadding(dp(14), dp(12), dp(14), dp(14)) }
        box.addView(text(L.t("الصق الرابط", "Paste the link"), 13f, muted))
        val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
        link = EditText(this).apply {
            hint = "https://…"; setHintTextColor(muted); setTextColor(ink); textSize = 14f; isSingleLine = true
            inputType = InputType.TYPE_TEXT_VARIATION_URI; imeOptions = EditorInfo.IME_ACTION_GO; textDirection = View.TEXT_DIRECTION_LTR
            background = round(bg, 10, line); setPadding(dp(10), dp(10), dp(10), dp(10))
            setOnEditorActionListener { _, _, _ -> download(); true }
        }
        row.addView(link, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        row.addView(button(L.t("لصق", "Paste")) { paste(true) }, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { marginStart = dp(8) })
        box.addView(row, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(6) })

        // the quality
        box.addView(text(L.t("الجودة", "Quality"), 13f, muted).apply { setPadding(0, dp(12), 0, dp(6)) })
        val modes = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        listOf("best" to L.t("أفضل جودة", "Best"), "1080" to "1080p", "720" to "720p", "480" to "480p", "mp3" to L.t("صوت MP3", "Audio MP3")).forEach { (key, label) ->
            val b = button(label) { mode = key; paintModes() }
            modeButtons.add(key to b)
            modes.addView(b, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { marginEnd = dp(6) })
        }
        box.addView(HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false; addView(modes) })
        paintModes()
        box.addView(button(L.t("⬇  تحميل", "⬇  Download"), red, Color.WHITE) { download() }.apply { textSize = 16f },
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(14) })
        box.addView(text(L.t("يوتيوب، انستغرام، تيك توك، فيسبوك، X وأي ملف مباشر. تقدر كذلك من أي تطبيق: مشاركة ← IBRA DM. يوصلك إشعار من يكمل التحميل.",
            "YouTube, Instagram, TikTok, Facebook, X and any direct file. Or from any app: Share → IBRA DM. You get a notification when it's done."), 11.5f, muted).apply { setPadding(0, dp(10), 0, 0) })
        root.addView(box, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(12) })

        // what is downloading now: under the link on the phone, beside it in the car
        val now = if (car) LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(8), dp(14), dp(16), 0) } else root
        now.addView(text(L.t("جاري التحميل", "Downloading now"), 16f, ink, true).apply { setPadding(0, if (car) 0 else dp(16), 0, dp(8)) })
        active = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(0, 0, 0, dp(24)) }
        now.addView(ScrollView(this).apply { addView(active) }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        if (!car) return root
        page.addView(ScrollView(this).apply { addView(root) }, LinearLayout.LayoutParams(0, MATCH_PARENT, 1.1f))
        page.addView(now, LinearLayout.LayoutParams(0, MATCH_PARENT, 1f))
        return page
    }

    // ---------- my files ----------

    private fun filesPage(): View {
        val root = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(14), dp(16), 0) }
        val head = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; setPadding(0, 0, 0, dp(10)) }
        head.addView(text(L.t("ملفاتي", "My files"), 20f, ink, true), LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        head.addView(button(L.t("حذف المكتملة من القائمة", "Clear finished")) { clearFinished() }.apply { textSize = 12f; setPadding(dp(10), dp(6), dp(10), dp(6)) })
        root.addView(head)
        list = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(0, 0, 0, dp(24)) }
        if (car) {
            // two columns of files on the wide screen
            val cols = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
            listRight = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(0, 0, 0, dp(24)) }
            cols.addView(list, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginEnd = dp(8) })
            cols.addView(listRight, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginStart = dp(8) })
            root.addView(ScrollView(this).apply { addView(cols) }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        } else root.addView(ScrollView(this).apply { addView(list) }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        return root
    }

    // ---------- settings ----------

    private fun settingsPage(): View {
        val col = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(14), dp(16), dp(24)) }
        col.addView(text(L.t("الإعدادات", "Settings"), 20f, ink, true).apply { setPadding(0, 0, 0, dp(10)) })
        fun section(s: String) = col.addView(text(s, 13f, muted, true).apply { setPadding(dp(4), dp(14), dp(4), dp(6)) })
        fun item(title: String, value: () -> String, click: (TextView) -> Unit) {
            val r = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; background = round(card, 12, line); setPadding(dp(14), dp(12), dp(14), dp(12)) }
            r.addView(text(title, 14f, ink), LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            val v = text(value(), 13f, red, true)
            r.addView(v)
            r.setOnClickListener { click(v) }
            col.addView(r, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(6) })
        }
        fun choice(title: String, keys: Array<String>, names: Array<String>, get: () -> String, set: (String) -> Unit) =
            item(title, { names[keys.indexOf(get()).coerceAtLeast(0)] }) { v ->
                AlertDialog.Builder(this, android.R.style.Theme_DeviceDefault_Dialog_Alert).setTitle(title)
                    .setSingleChoiceItems(names, keys.indexOf(get())) { d, w -> set(keys[w]); v.text = names[w]; d.dismiss() }.show()
            }
        fun toggle(title: String, get: () -> Boolean, set: (Boolean) -> Unit) =
            item(title, { if (get()) L.t("مفعّل", "On") else L.t("مطفّأ", "Off") }) { v -> set(!get()); v.text = if (get()) L.t("مفعّل", "On") else L.t("مطفّأ", "Off") }

        section(L.t("التحميل", "Downloading"))
        choice(L.t("الجودة الافتراضية", "Default quality"), arrayOf("best", "1080", "720", "480", "mp3"),
            arrayOf(L.t("أفضل جودة", "Best"), "1080p", "720p", "480p", "MP3"), { Prefs.defaultMode }) { Prefs.defaultMode = it; mode = it; paintModes() }
        choice(L.t("جودة MP3", "MP3 quality"), arrayOf("0", "320K", "192K", "128K"),
            arrayOf(L.t("أعلى جودة", "Highest"), "320 kbps", "192 kbps", "128 kbps"), { Prefs.mp3Quality }) { Prefs.mp3Quality = it }
        choice(L.t("أجزاء بنفس الوقت", "Pieces at once"), arrayOf("2", "4", "8", "16"), arrayOf("2", "4", "8", "16"),
            { Prefs.connections.toString() }) { Prefs.connections = it.toInt() }
        toggle(L.t("حفظ الفيديو بالاستوديو تلقائياً", "Save videos to the gallery automatically"), { Prefs.autoGallery }) { Prefs.autoGallery = it }
        toggle(L.t("لصق الرابط من الحافظة تلقائياً", "Paste the link from the clipboard automatically"), { Prefs.autoPaste }) { Prefs.autoPaste = it }
        item(L.t("مكان الملفات", "Where files go"), { "Download/IBRA Download Manager" }) { }

        section(L.t("الإشعارات والتشغيل", "Notifications and playback"))
        toggle(L.t("إشعار من يكمل التحميل", "Notify when a download is done"), { Prefs.notify }) { Prefs.notify = it }
        toggle(L.t("يوتيوب يكمل بالخلفية", "YouTube keeps playing in the background"), { Prefs.backgroundPlay }) { Prefs.backgroundPlay = it }

        section("YouTube")
        choice(L.t("صفحة البداية", "Start page"), arrayOf("https://m.youtube.com/", "https://music.youtube.com/"), arrayOf("YouTube", "YouTube Music"),
            { Prefs.youtubeHome }) { Prefs.youtubeHome = it; youtube.home() }
        item(L.t("مسح بيانات يوتيوب (تسجيل الخروج)", "Clear YouTube data (sign out)"), { "" }) {
            CookieManager.getInstance().removeAllCookies(null)
            WebStorage.getInstance().deleteAllData()
            youtube.web.clearCache(true)
            youtube.home()
            toast(L.t("تم المسح", "Cleared"))
        }

        section(L.t("المتصفح", "Browser"))
        choice(L.t("صفحة البداية", "Start page"), arrayOf("https://www.google.com/", "https://duckduckgo.com/", "https://www.bing.com/"),
            arrayOf("Google", "DuckDuckGo", "Bing"), { Prefs.browserHome }) { Prefs.browserHome = it }
        item(L.t("🛡 البروكسي (فتح المواقع المحجوبة)", "🛡 Proxy (open blocked sites)"), { modeName(Proxies.mode).substringBefore(" —") }) { proxyDialog() }

        section(L.t("المحرّك", "Engine"))
        item(L.t("تحديث محرّك التحميل", "Update the download engine"), { "yt-dlp" }) { v ->
            v.text = "…"
            thread {
                val r = try { Engine.await(); YoutubeDL.getInstance().updateYoutubeDL(this, YoutubeDL.UpdateChannel.STABLE); L.t("تم ✓", "Done ✓") }
                        catch (e: Throwable) { L.t("تعذّر", "Failed") }
                runOnUiThread { v.text = r }
            }
        }
        section(L.t("حول", "About"))
        item(L.t("حول التطبيق", "About"), { BuildConfig.VERSION_NAME }) { about() }
        if (car) {
            // the wide screen: settings in a centred column, not stretched across
            val frame = FrameLayout(this)
            frame.addView(col, FrameLayout.LayoutParams(dp(720), WRAP_CONTENT, Gravity.CENTER_HORIZONTAL))
            return ScrollView(this).apply { addView(frame) }
        }
        return ScrollView(this).apply { addView(col) }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handle(intent)
    }

    override fun onResume() {
        super.onResume()
        Downloads.watch(refresh)
        render()
        if (link.text.isEmpty() && Prefs.autoPaste) paste(false)
    }

    /** A link shared from another app (YouTube "Share", the browser…) or opened from the test tools. */
    private fun handle(intent: Intent?) {
        if (intent == null) return
        when (intent.getStringExtra("tab")) { "youtube" -> show(0); "browser" -> show(WEB); "downloader" -> show(DL); "files" -> show(FILES); "settings" -> show(SET) }
        intent.getStringExtra("proxyMode")?.let { Proxies.mode = it } // the build's test: "always"
        intent.getStringExtra("open")?.let { show(WEB); browser.start(); browser.go(it) }
        if (intent.getBooleanExtra("proxies", false)) { show(WEB); proxyDialog() }
        val shared = intent.getStringExtra(Intent.EXTRA_TEXT) ?: intent.dataString ?: return
        val url = Regex("https?://\\S+").find(shared)?.value ?: return
        link.setText(url)
        show(DL)
        intent.getStringExtra("mode")?.let { mode = it; paintModes() }
        if (intent.getBooleanExtra("start", false)) download()
    }

    private fun paste(always: Boolean) {
        val clip = (getSystemService(CLIPBOARD_SERVICE) as ClipboardManager).primaryClip
        val t = clip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(this)?.toString() ?: ""
        val url = Regex("https?://\\S+").find(t)?.value
        if (url != null) link.setText(url) else if (always) Toast.makeText(this, L.t("لا يوجد رابط بالحافظة", "No link on the clipboard"), Toast.LENGTH_SHORT).show()
    }

    private fun paintModes() {
        modeButtons.forEach { (key, b) ->
            val on = key == mode
            b.background = round(if (on) red else card, 12, if (on) null else line)
            b.setTextColor(if (on) Color.WHITE else ink)
        }
    }

    private fun download() {
        val url = Regex("https?://\\S+").find(link.text.toString())?.value
        if (url == null) { Toast.makeText(this, L.t("الصق رابطاً صحيحاً", "Paste a valid link"), Toast.LENGTH_SHORT).show(); return }
        Downloads.add(this, Job(url = url, mode = mode))
        link.setText("")
        DownloadService.start(this)
        Toast.makeText(this, L.t("بدأ التحميل", "Download started"), Toast.LENGTH_SHORT).show()
    }

    private fun clearFinished() {
        synchronized(Downloads.jobs) { Downloads.jobs.removeAll { !it.active } }
        Downloads.save(this)
        render()
    }

    private fun render() {
        val jobs = synchronized(Downloads.jobs) { Downloads.jobs.toList() }
        active.removeAllViews()
        val now = jobs.filter { it.active }
        if (now.isEmpty()) active.addView(text(L.t("لا يوجد تحميل الآن. الملفات المكتملة بـ «ملفاتي».", "Nothing downloading. Finished files are in “My files”."), 13f, muted))
        for (j in now) active.addView(row(j), LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(8) })
        list.removeAllViews()
        if (car) listRight.removeAllViews()
        if (jobs.isEmpty()) {
            list.addView(text(L.t("لا توجد ملفات بعد.", "No files yet."), 13f, muted).apply { setPadding(0, dp(8), 0, 0) })
            return
        }
        jobs.forEachIndexed { n, j ->
            val col = if (car && n % 2 == 1) listRight else list
            col.addView(row(j), LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(8) })
        }
    }

    private fun row(j: Job): View {
        val outer = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; background = round(card, 14, line); setPadding(dp(10), dp(10), dp(12), dp(10)) }
        // small picture: a frame of the video, the picture itself, or an icon
        val pic = ImageView(this).apply { scaleType = ImageView.ScaleType.CENTER_CROP; clipToOutline = true; background = round(Color.TRANSPARENT, 10) }
        val icon = text(when { j.status != Job.DONE -> "⬇"; Media.isAudio(j.mime) -> "♪"; Media.isVideo(j.mime) -> "▶"; else -> "📄" }, 22f, muted).apply { gravity = Gravity.CENTER }
        val frame = FrameLayout(this).apply { background = round(Color.parseColor("#26262C"), 10) }
        frame.addView(icon, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
        frame.addView(pic, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
        outer.addView(frame, LinearLayout.LayoutParams(dp(70), dp(70)).apply { marginEnd = dp(10) })
        val uri = j.uri
        if (j.status == Job.DONE && uri != null && (Media.isVideo(j.mime) || j.mime?.startsWith("image/") == true)) {
            if (thumbs.containsKey(uri)) pic.setImageBitmap(thumbs[uri])
            else thread { val b = Media.thumbnail(this, Uri.parse(uri)); thumbs[uri] = b; runOnUiThread { pic.setImageBitmap(b) } }
            frame.setOnClickListener { open(j) }
        }

        val v = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        outer.addView(v, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        val name = j.title.ifEmpty { j.url }
        v.addView(text(name, 14f, ink, true).apply { maxLines = 2; textDirection = View.TEXT_DIRECTION_FIRST_STRONG })
        val modeName = when (j.mode) { "mp3" -> "MP3"; "best" -> L.t("أفضل جودة", "Best"); else -> j.mode + "p" }
        val status = when (j.status) {
            Job.WAITING -> L.t("بالانتظار", "Waiting") to muted
            Job.RUNNING -> (j.detail.ifEmpty { L.t("جاري التحميل", "Downloading") }) to red
            Job.DONE -> j.detail to green
            Job.CANCELLED -> L.t("أُلغي", "Cancelled") to muted
            else -> (L.t("فشل: ", "Failed: ") + (j.error ?: "")) to red
        }
        v.addView(text("$modeName · ${status.first}", 12f, status.second).apply { setPadding(0, dp(4), 0, 0); maxLines = 3; textDirection = View.TEXT_DIRECTION_FIRST_STRONG })
        if (j.status == Job.RUNNING) {
            val bar = ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal).apply {
                max = 1000; progress = (j.progress * 10).toInt(); isIndeterminate = j.progress <= 0f
                progressTintList = android.content.res.ColorStateList.valueOf(red)
            }
            v.addView(bar, LinearLayout.LayoutParams(MATCH_PARENT, dp(10)).apply { topMargin = dp(6) })
        }
        val actions = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; setPadding(0, dp(8), 0, 0) }
        fun act(s: String, c: () -> Unit) = actions.addView(button(s) { c() }.apply { textSize = 12f; setPadding(dp(12), dp(6), dp(12), dp(6)) },
            LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { marginEnd = dp(6) })
        when (j.status) {
            Job.DONE -> {
                act(if (Media.isVideo(j.mime) || Media.isAudio(j.mime)) L.t("▶ تشغيل", "▶ Play") else L.t("فتح", "Open")) { open(j) }
                act(L.t("مشاركة", "Share")) { share(j) }
                act("⋯") { more(j) }
            }
            Job.WAITING, Job.RUNNING -> act(L.t("إلغاء", "Cancel")) { DownloadService.cancel(this, j) }
            else -> {
                act(L.t("إعادة المحاولة", "Retry")) { j.status = Job.WAITING; j.error = null; Downloads.save(this); DownloadService.start(this); render() }
                act(L.t("إزالة", "Remove")) { Downloads.remove(this, j) }
            }
        }
        v.addView(HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false; addView(actions) })
        return outer
    }

    /** Plays videos and sounds in the app; other files open in the app that handles them. */
    private fun open(j: Job) {
        if (Media.isVideo(j.mime) || Media.isAudio(j.mime)) {
            startActivity(Intent(this, PlayerActivity::class.java).putExtra("uri", j.uri).putExtra("title", j.title))
            return
        }
        openWith(j)
    }

    private fun openWith(j: Job) {
        try {
            startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(Uri.parse(j.uri), j.mime).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION))
        } catch (e: Exception) {
            toast(L.t("لا يوجد تطبيق يفتح هذا الملف", "No app can open this file"))
        }
    }

    /** Instagram, WhatsApp, Telegram, Bluetooth, Nearby Share… */
    private fun share(j: Job) {
        val i = Intent(Intent.ACTION_SEND).setType(j.mime ?: "*/*").putExtra(Intent.EXTRA_STREAM, Uri.parse(j.uri)).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        startActivity(Intent.createChooser(i, L.t("مشاركة", "Share")))
    }

    private fun more(j: Job) {
        val items = mutableListOf<Pair<String, () -> Unit>>()
        items += L.t("فتح بتطبيق آخر", "Open with another app") to { openWith(j) }
        if (Media.isVideo(j.mime)) items += L.t("حفظ بالاستوديو", "Save to the gallery") to {
            thread {
                val ok = try { Media.toGallery(this, Uri.parse(j.uri), j.detail.substringBefore(" — ").ifEmpty { j.title + ".mp4" }, j.mime ?: "video/mp4"); true } catch (_: Throwable) { false }
                runOnUiThread { toast(if (ok) L.t("تم الحفظ بالاستوديو ✓", "Saved to the gallery ✓") else L.t("تعذّر الحفظ", "Couldn't save")) }
            }
        }
        if ((Media.isVideo(j.mime) || Media.isAudio(j.mime)) && j.mime != "audio/mpeg") items += L.t("تحويل إلى MP3", "Convert to MP3") to { toMp3(j) }
        items += L.t("حذف الملف", "Delete the file") to {
            try { contentResolver.delete(Uri.parse(j.uri), null, null) } catch (_: Throwable) { }
            Downloads.remove(this, j)
        }
        items += L.t("إزالة من القائمة فقط", "Remove from the list only") to { Downloads.remove(this, j) }
        AlertDialog.Builder(this, android.R.style.Theme_DeviceDefault_Dialog_Alert)
            .setTitle(j.title).setItems(items.map { it.first }.toTypedArray()) { _, w -> items[w].second() }.show()
    }

    /** A new MP3 next to the video (shown at the top of the list). */
    private fun toMp3(j: Job) {
        val job = Job(url = j.url, mode = "mp3", title = j.title, status = Job.RUNNING, detail = L.t("جاري التحويل إلى MP3…", "Converting to MP3…"))
        Downloads.add(this, job)
        thread {
            try {
                val name = j.detail.substringBefore(" — ").ifEmpty { j.title }
                val mp3 = Media.toMp3(this, Uri.parse(j.uri), name)
                val uri = publishFile(this, mp3, "audio/mpeg")
                job.uri = uri.toString(); job.mime = "audio/mpeg"; job.title = mp3.nameWithoutExtension
                job.status = Job.DONE; job.progress = 100f; job.detail = mp3.name + " — " + size(mp3.length())
                mp3.delete()
            } catch (e: Throwable) {
                job.status = Job.FAILED; job.error = L.t("تعذّر التحويل: ", "Couldn't convert: ") + (e.message ?: ""); job.detail = ""
            }
            Downloads.save(this)
            Downloads.changed()
        }
    }

    private fun about() {
        val msg = L.t(
            "IBRA Download Manager ${BuildConfig.VERSION_NAME}\n\nبرمجة و تطوير ابراهيم الخزرجي\n\nالملفات تُحفظ في: التنزيلات / IBRA Download Manager\n\nموقع البرامج: ibraprogram.netlify.app\nتيليجرام: t.me/ibraprogram\nتيك توك: ibraprogram",
            "IBRA Download Manager ${BuildConfig.VERSION_NAME}\n\nProgrammed and developed by Ibrahim Al-Khazraji\n\nFiles are saved in: Downloads / IBRA Download Manager\n\nApps website: ibraprogram.netlify.app\nTelegram: t.me/ibraprogram\nTikTok: ibraprogram")
        AlertDialog.Builder(this, android.R.style.Theme_DeviceDefault_Dialog_Alert)
            .setTitle(L.t("حول", "About")).setMessage(msg)
            .setPositiveButton(L.t("موقع البرامج", "Website")) { _, _ -> startActivity(Intent(Intent.ACTION_VIEW, Uri.parse("https://ibraprogram.netlify.app/"))) }
            .setNeutralButton(L.t("تيليجرام", "Telegram")) { _, _ -> startActivity(Intent(Intent.ACTION_VIEW, Uri.parse("https://t.me/ibraprogram"))) }
            .setNegativeButton(L.t("تيك توك", "TikTok")) { _, _ -> startActivity(Intent(Intent.ACTION_VIEW, Uri.parse("https://www.tiktok.com/@ibraprogram"))) }
            .show()
    }

    /** A newer version on GitHub: a red bar at the top opens the APK for this phone. */
    private fun checkUpdate() {
        thread {
            try {
                val c = URL("https://api.github.com/repos/ibrata2/ibdm-pro/releases/latest").openConnection() as HttpURLConnection
                c.setRequestProperty("Accept", "application/vnd.github+json")
                c.connectTimeout = 15000; c.readTimeout = 15000
                val json = JSONObject(c.inputStream.bufferedReader().readText())
                val latest = json.getString("tag_name").trimStart('v')
                if (!newer(latest, BuildConfig.VERSION_NAME)) return@thread
                val abi = if (Build.SUPPORTED_ABIS.firstOrNull() == "armeabi-v7a") "armv7" else "arm64"
                val assets = json.getJSONArray("assets")
                var apk: String? = null
                for (i in 0 until assets.length()) {
                    val a = assets.getJSONObject(i)
                    // the phone app and the car app each take their own APK
                    val want = if (car) "IBRA-Download-Manager-Android-Car-$abi.apk" else "IBRA-Download-Manager-Android-$abi.apk"
                    if (a.getString("name") == want) apk = a.getString("browser_download_url")
                }
                val target = apk ?: json.getString("html_url")
                runOnUiThread {
                    updateBar.text = L.t("⬆  يتوفر إصدار جديد $latest — اضغط للتحميل", "⬆  Version $latest is available — tap to download")
                    updateBar.setOnClickListener { startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(target))) }
                    updateBar.visibility = View.VISIBLE
                }
            } catch (_: Exception) { }
        }
    }

    private fun newer(a: String, b: String): Boolean {
        val x = a.split('.').map { it.toIntOrNull() ?: 0 }
        val y = b.split('.').map { it.toIntOrNull() ?: 0 }
        for (i in 0 until maxOf(x.size, y.size)) {
            val p = x.getOrElse(i) { 0 }; val q = y.getOrElse(i) { 0 }
            if (p != q) return p > q
        }
        return false
    }
}
