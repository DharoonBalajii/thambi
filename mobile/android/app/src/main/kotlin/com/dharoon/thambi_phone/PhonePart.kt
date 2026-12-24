package com.dharoon.thambi_phone

import android.content.Intent
import io.flutter.plugin.common.BinaryMessenger
import io.flutter.plugin.common.MethodChannel

/** One thing Android does for the app, reached from Dart through its own channel. */
abstract class PhonePart(protected val activity: MainActivity, private val name: String) : MethodChannel.MethodCallHandler {
    protected var channel: MethodChannel? = null
        private set

    fun attach(messenger: BinaryMessenger) {
        channel = MethodChannel(messenger, name).also { it.setMethodCallHandler(this) }
    }

    open fun detach() {
        channel?.setMethodCallHandler(null)
        channel = null
    }

    open fun onNewIntent(intent: Intent) {}
    open fun onActivityResult(requestCode: Int, resultCode: Int) {}
    open fun onPermissionResult(requestCode: Int, grantResults: IntArray) {}
}
