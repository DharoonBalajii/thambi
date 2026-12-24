package com.dharoon.thambi_phone

import android.appwidget.AppWidgetManager
import android.content.ComponentName
import android.content.Context
import android.os.Build
import io.flutter.plugin.common.MethodCall
import io.flutter.plugin.common.MethodChannel

/** Keeps the home screen widget's few numbers up to date. They stay on the phone. */
class WidgetPart(activity: MainActivity) : PhonePart(activity, "thambi/widget") {
    override fun onMethodCall(call: MethodCall, result: MethodChannel.Result) {
        when (call.method) {
            "update" -> {
                val due = call.argument<List<Number>>("due") ?: emptyList()
                activity.getSharedPreferences(ThambiWidget.STORE, Context.MODE_PRIVATE).edit()
                    .putString(ThambiWidget.EXAM, call.argument<String>("exam"))
                    .putString(ThambiWidget.EXAM_DAY, call.argument<String>("examDay"))
                    .putString(ThambiWidget.DUE, due.take(500).joinToString(",") { it.toLong().toString() })
                    .apply()
                ThambiWidget.redrawAll(activity)
                result.success(null)
            }
            "clear" -> {
                activity.getSharedPreferences(ThambiWidget.STORE, Context.MODE_PRIVATE).edit().clear().apply()
                ThambiWidget.redrawAll(activity)
                result.success(null)
            }
            "canAdd" -> result.success(canAdd())
            "add" -> {
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && canAdd()) {
                    val widget = ComponentName(activity, ThambiWidget::class.java)
                    result.success(AppWidgetManager.getInstance(activity).requestPinAppWidget(widget, null, null))
                } else {
                    result.success(false)
                }
            }
            else -> result.notImplemented()
        }
    }

    private fun canAdd(): Boolean =
        Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && AppWidgetManager.getInstance(activity).isRequestPinAppWidgetSupported
}
