package com.dharoon.thambi_phone

import android.content.Intent
import io.flutter.embedding.android.FlutterActivity
import io.flutter.embedding.engine.FlutterEngine

/**
 * The app's one screen host. What Flutter cannot do by itself lives in small parts, each with its
 * own file and its own channel: the app lock, the phone's voice and hearing, things shared into
 * Thambi, the home screen widget, the calendar, and what Android knows about Thambi itself. All of
 * them use only what Android itself offers.
 */
class MainActivity : FlutterActivity() {
    private val parts: List<PhonePart> by lazy {
        listOf(LockPart(this), VoicePart(this), SharePart(this), WidgetPart(this), CalendarPart(this), AppPart(this))
    }

    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)
        parts.forEach { it.attach(flutterEngine.dartExecutor.binaryMessenger) }
    }

    override fun cleanUpFlutterEngine(flutterEngine: FlutterEngine) {
        parts.forEach { it.detach() }
        super.cleanUpFlutterEngine(flutterEngine)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        parts.forEach { it.onNewIntent(intent) }
    }

    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        parts.forEach { it.onActivityResult(requestCode, resultCode) }
    }

    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        parts.forEach { it.onPermissionResult(requestCode, grantResults) }
    }
}
