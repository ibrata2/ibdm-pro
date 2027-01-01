package com.ibrata2.ibradm

import android.content.Context
import android.content.SharedPreferences

/** The app's settings (the Settings page changes them). */
object Prefs {
    private lateinit var p: SharedPreferences
    fun init(ctx: Context) { p = ctx.getSharedPreferences("settings", Context.MODE_PRIVATE) }

    /** "best", "1080", "720", "480" or "mp3" — chosen first on the downloader page. */
    var defaultMode: String
        get() = p.getString("mode", "best") ?: "best"
        set(v) = p.edit().putString("mode", v).apply()
    /** MP3 quality for yt-dlp/FFmpeg: "0" best (VBR ~245k), "320K", "192K", "128K". */
    var mp3Quality: String
        get() = p.getString("mp3", "192K") ?: "192K"
        set(v) = p.edit().putString("mp3", v).apply()
    /** Pieces downloaded at once (for sites that send a video in pieces). */
    var connections: Int
        get() = p.getInt("connections", 4)
        set(v) = p.edit().putInt("connections", v).apply()
    var notify: Boolean
        get() = p.getBoolean("notify", true)
        set(v) = p.edit().putBoolean("notify", v).apply()
    var autoPaste: Boolean
        get() = p.getBoolean("autoPaste", true)
        set(v) = p.edit().putBoolean("autoPaste", v).apply()
    var backgroundPlay: Boolean
        get() = p.getBoolean("background", true)
        set(v) = p.edit().putBoolean("background", v).apply()
    /** Also put each downloaded video in the gallery (Movies/IBRA). */
    var autoGallery: Boolean
        get() = p.getBoolean("gallery", false)
        set(v) = p.edit().putBoolean("gallery", v).apply()
    /** The YouTube tab's start page: YouTube or YouTube Music. */
    var youtubeHome: String
        get() = p.getString("ytHome", "https://m.youtube.com/") ?: "https://m.youtube.com/"
        set(v) = p.edit().putString("ytHome", v).apply()
    /** The browser tab's start page. */
    var browserHome: String
        get() = p.getString("webHome", "https://www.google.com/") ?: "https://www.google.com/"
        set(v) = p.edit().putString("webHome", v).apply()
}
