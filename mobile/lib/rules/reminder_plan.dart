// The daily reminder: which ones are planned and what they say, the same rule and words as on the
// computer (StudyReminderPlan in StudyReminder.swift). It never names a subject: a notification can
// be read on a locked phone. Pure Dart, unit-tested.
import 'exam.dart' show dateKey;
import 'sync_format.dart';

/// One reminder: when it shows, and what it says under [StudyReminderPlan.title].
class StudyReminder {
  const StudyReminder(this.at, this.body);
  final DateTime at;
  final String body;
}

abstract final class StudyReminderPlan {
  static const title = 'Time to study';
  static const daysAhead = 7;

  /// The time until the student picks another one.
  static const usualTime = '19:00';

  /// The reminders for the next [days] days: one a day at [hour]:[minute], only when something is due
  /// by then, never in the past. [openTasks] holds the tasks still to do for each day.
  static List<StudyReminder> upcoming({required List<DateTime> due, required Map<String, int> openTasks, required int hour, required int minute, required DateTime now, int days = daysAhead}) {
    final reminders = <StudyReminder>[];
    for (var offset = 0; offset < days; offset++) {
      // Built from the date, never by adding 24 hours: a day has 23 or 25 of them when clocks change.
      final at = DateTime(now.year, now.month, now.day + offset, hour, minute);
      if (!at.isAfter(now)) continue;
      final cards = due.where((time) => !time.isAfter(at)).length, tasks = openTasks[dateKey(at)] ?? 0;
      final parts = [
        if (cards > 0) '$cards ${cards == 1 ? 'card' : 'cards'} to review',
        if (tasks > 0) "$tasks ${tasks == 1 ? 'task' : 'tasks'} on today's plan",
      ];
      if (parts.isNotEmpty) reminders.add(StudyReminder(at, '${parts.join(' and ')}.'));
    }
    return reminders;
  }

  /// Tasks not ticked yet for each day, over all [plans]. [isDone] is asked with the plan and
  /// [PlanTask.on].
  static Map<String, int> openTasks(Iterable<SyncPlan> plans, bool Function(String plan, String task) isDone) {
    final open = <String, int>{};
    for (final plan in plans) {
      for (final day in plan.days) {
        final left = day.tasks.where((task) => !isDone(plan.id, task.on(day.day))).length;
        if (left > 0) open[day.day] = (open[day.day] ?? 0) + left;
      }
    }
    return open;
  }

  static final _clock = RegExp(r'^([01]\d|2[0-3]):([0-5]\d)$');

  /// "19:00" as it is kept in the settings. Null when it is off, or not a time.
  static ({int hour, int minute})? time(String saved) {
    final match = _clock.firstMatch(saved);
    return match == null ? null : (hour: int.parse(match[1]!), minute: int.parse(match[2]!));
  }

  static String saved({required int hour, required int minute}) => '${hour.toString().padLeft(2, '0')}:${minute.toString().padLeft(2, '0')}';
}
