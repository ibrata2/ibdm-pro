package com.ibrata2.ibradm

import android.app.Notification
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder

/** While a YouTube video plays with the app in the background, this keeps the app awake (a small notification
 * shows it, with a button to stop). */
class PlaybackService : Service() {
    companion object {
        const val STOP = "stop"
        var onStop: (() -> Unit)? = null
        fun start(ctx: Context) = ctx.startForegroundService(Intent(ctx, PlaybackService::class.java))
        fun stop(ctx: Context) = ctx.stopService(Intent(ctx, PlaybackService::class.java))
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == STOP) {
            onStop?.invoke()
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return START_NOT_STICKY
        }
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val stop = PendingIntent.getService(this, 1, Intent(this, PlaybackService::class.java).setAction(STOP), PendingIntent.FLAG_IMMUTABLE)
        val n = Notification.Builder(this, Engine.CHANNEL)
            .setSmallIcon(R.drawable.ic_notify)
            .setContentTitle(L.t("يشتغل بالخلفية", "Playing in the background"))
            .setContentText("YouTube — IBRA DM")
            .setContentIntent(open)
            .addAction(Notification.Action.Builder(null, L.t("إيقاف", "Stop"), stop).build())
            .setOngoing(true)
            .build()
        if (Build.VERSION.SDK_INT >= 29) startForeground(2, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK) else startForeground(2, n)
        return START_NOT_STICKY
    }
}
