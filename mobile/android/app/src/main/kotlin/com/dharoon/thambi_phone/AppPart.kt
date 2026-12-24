package com.dharoon.thambi_phone

import android.Manifest
import android.content.ActivityNotFoundException
import android.content.Intent
import android.content.pm.PackageInfo
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.provider.Settings
import io.flutter.plugin.common.MethodCall
import io.flutter.plugin.common.MethodChannel

/** What Android knows about Thambi itself: its version, whether the camera is allowed, and its page in Android's settings. */
class AppPart(activity: MainActivity) : PhonePart(activity, "thambi/app") {
    override fun onMethodCall(call: MethodCall, result: MethodChannel.Result) {
        when (call.method) {
            "versions" -> result.success(mapOf("app" to appVersion(), "android" to Build.VERSION.RELEASE))
            "cameraAllowed" -> result.success(activity.checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED)
            "openSettings" -> result.success(openSettings())
            else -> result.notImplemented()
        }
    }

    /** As in pubspec.yaml: "0.1.0+1". */
    private fun appVersion(): String? = try {
        val info = activity.packageManager.getPackageInfo(activity.packageName, 0)
        "${info.versionName}+${numberOf(info)}"
    } catch (ignored: PackageManager.NameNotFoundException) {
        null
    }

    @Suppress("DEPRECATION") // Android 8 and older know only the short number.
    private fun numberOf(info: PackageInfo): Long =
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) info.longVersionCode else info.versionCode.toLong()

    private fun openSettings(): Boolean = try {
        activity.startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", activity.packageName, null)))
        true
    } catch (ignored: ActivityNotFoundException) {
        false
    }
}
