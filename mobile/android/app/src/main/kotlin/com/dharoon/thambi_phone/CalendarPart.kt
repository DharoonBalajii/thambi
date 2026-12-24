package com.dharoon.thambi_phone

import android.content.ActivityNotFoundException
import android.content.Intent
import android.provider.CalendarContract
import io.flutter.plugin.common.MethodCall
import io.flutter.plugin.common.MethodChannel

/**
 * "Add to calendar": opens the calendar app's own "new event" page with an exam filled in. The
 * student saves it there, so Thambi needs no permission and never sees the calendar.
 */
class CalendarPart(activity: MainActivity) : PhonePart(activity, "thambi/calendar") {
    override fun onMethodCall(call: MethodCall, result: MethodChannel.Result) {
        when (call.method) {
            "add" -> result.success(add(call))
            else -> result.notImplemented()
        }
    }

    private fun add(call: MethodCall): Boolean {
        val title = call.argument<String>("title") ?: return false
        val begin = call.argument<Number>("begin")?.toLong() ?: return false
        val event = Intent(Intent.ACTION_INSERT, CalendarContract.Events.CONTENT_URI)
            .putExtra(CalendarContract.Events.TITLE, title)
            .putExtra(CalendarContract.EXTRA_EVENT_BEGIN_TIME, begin)
            .putExtra(CalendarContract.EXTRA_EVENT_ALL_DAY, call.argument<Boolean>("allDay") == true)
        call.argument<Number>("end")?.let { event.putExtra(CalendarContract.EXTRA_EVENT_END_TIME, it.toLong()) }
        call.argument<String>("place")?.let { event.putExtra(CalendarContract.Events.EVENT_LOCATION, it) }
        return try {
            activity.startActivity(event)
            true
        } catch (ignored: ActivityNotFoundException) {
            // No calendar app on this phone.
            false
        }
    }
}
