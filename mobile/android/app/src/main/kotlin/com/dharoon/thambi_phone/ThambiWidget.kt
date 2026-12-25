package com.dharoon.thambi_phone

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.view.View
import android.widget.RemoteViews
import java.time.LocalDate
import java.time.format.DateTimeParseException
import java.time.temporal.ChronoUnit

/**
 * The home screen widget: days to the next exam and how many flashcards are due. It counts from
 * dates and due times saved by the app, so the numbers stay right without opening it.
 */
class ThambiWidget : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        for (id in ids) manager.updateAppWidget(id, draw(context))
    }

    companion object {
        const val STORE = "widget"
        const val EXAM = "exam"
        const val EXAM_DAY = "examDay"
        const val DUE = "due"

        fun redrawAll(context: Context) {
            val manager = AppWidgetManager.getInstance(context) ?: return
            val ids = manager.getAppWidgetIds(ComponentName(context, ThambiWidget::class.java))
            for (id in ids) manager.updateAppWidget(id, draw(context))
        }

        private fun draw(context: Context): RemoteViews {
            val saved = context.getSharedPreferences(STORE, Context.MODE_PRIVATE)
            val views = RemoteViews(context.packageName, R.layout.thambi_widget)
            val days = daysTo(saved.getString(EXAM_DAY, null))
            val exam = saved.getString(EXAM, null)
            if (days == null || days < 0 || exam.isNullOrBlank()) {
                views.setTextViewText(R.id.widget_number, "")
                views.setViewVisibility(R.id.widget_number, View.GONE)
                views.setTextViewText(R.id.widget_unit, "")
                views.setTextViewText(R.id.widget_exam, context.getString(R.string.widget_no_exam))
            } else {
                views.setViewVisibility(R.id.widget_number, View.VISIBLE)
                // On the day itself "0 days to go" would say it badly.
                val isToday = days == 0L
                views.setTextViewText(R.id.widget_number, if (isToday) context.getString(R.string.widget_today) else days.toString())
                views.setTextViewText(R.id.widget_unit, if (isToday) "" else context.resources.getQuantityString(R.plurals.widget_days, days.toInt()))
                views.setTextViewText(R.id.widget_exam, exam)
            }
            val now = System.currentTimeMillis()
            val due = (saved.getString(DUE, null) ?: "").split(',').count { (it.toLongOrNull() ?: Long.MAX_VALUE) <= now }
            views.setTextViewText(
                R.id.widget_cards,
                if (due == 0) context.getString(R.string.widget_no_cards) else context.resources.getQuantityString(R.plurals.widget_cards, due, due),
            )
            val open = Intent(context, MainActivity::class.java).setAction(Intent.ACTION_MAIN).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            views.setOnClickPendingIntent(
                R.id.widget_root,
                PendingIntent.getActivity(context, 0, open, PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE),
            )
            return views
        }

        private fun daysTo(day: String?): Long? = try {
            if (day == null) null else ChronoUnit.DAYS.between(LocalDate.now(), LocalDate.parse(day))
        } catch (ignored: DateTimeParseException) {
            null
        }
    }
}
