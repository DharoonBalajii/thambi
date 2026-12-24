package com.dharoon.thambi_phone

import android.app.Activity
import android.app.KeyguardManager
import android.content.ActivityNotFoundException
import android.content.Context
import android.os.Build
import android.view.WindowManager
import io.flutter.plugin.common.MethodCall
import io.flutter.plugin.common.MethodChannel

/**
 * App lock: asks for the phone's own fingerprint, face, PIN or pattern through Android's screen, so
 * Thambi never sees or stores any of them, and hides the app's contents in the recent-apps view.
 */
class LockPart(activity: MainActivity) : PhonePart(activity, "thambi/lock") {
    private var waiting: MethodChannel.Result? = null

    private val keyguard: KeyguardManager
        get() = activity.getSystemService(Context.KEYGUARD_SERVICE) as KeyguardManager

    override fun onMethodCall(call: MethodCall, result: MethodChannel.Result) {
        when (call.method) {
            "canConfirm" -> result.success(keyguard.isDeviceSecure)
            "confirm" -> confirm(call.argument<String>("title"), call.argument<String>("text"), result)
            "hideInRecents" -> {
                hideInRecents(call.argument<Boolean>("on") == true)
                result.success(null)
            }
            "goAway" -> {
                // Back on the locked page leaves Thambi: the pages under it must not move.
                activity.moveTaskToBack(true)
                result.success(null)
            }
            else -> result.notImplemented()
        }
    }

    @Suppress("DEPRECATION") // The replacement needs an extra library; this one still shows fingerprint, face and PIN.
    private fun confirm(title: String?, text: String?, result: MethodChannel.Result) {
        if (waiting != null) {
            result.success(false)
            return
        }
        val ask = keyguard.createConfirmDeviceCredentialIntent(title, text)
        if (ask == null) {
            // No screen lock on this phone: there is nothing to ask for.
            result.success(false)
            return
        }
        waiting = result
        try {
            activity.startActivityForResult(ask, REQUEST)
        } catch (ignored: ActivityNotFoundException) {
            waiting = null
            result.success(false)
        }
    }

    override fun onActivityResult(requestCode: Int, resultCode: Int) {
        if (requestCode != REQUEST) return
        waiting?.success(resultCode == Activity.RESULT_OK)
        waiting = null
    }

    private fun hideInRecents(on: Boolean) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            // Only the small picture in recent apps is hidden; the student can still take screenshots.
            activity.setRecentsScreenshotEnabled(!on)
        } else if (on) {
            activity.window.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        } else {
            activity.window.clearFlags(WindowManager.LayoutParams.FLAG_SECURE)
        }
    }

    override fun detach() {
        waiting = null
        super.detach()
    }

    private companion object {
        const val REQUEST = 7101
    }
}
