// The daily study reminder: planned on this phone for the next seven days from what is on it. What
// it says is in rules/reminder_plan.dart. It is off until the student turns it on.
import '../rules/reminder_plan.dart';
import 'notices.dart';
import 'study_focus.dart' show focusNotice;
import 'study_store.dart';

/// The numbers of the seven reminders.
const reminderNotices = [900, 901, 902, 903, 904, 905, 906];

/// Every notification that studying plans on this phone.
const studyNotices = [...reminderNotices, focusNotice];

/// The reminders for the coming days at [time] ("19:00"). None when it is off.
List<PlannedNotice> plannedReminders(StudyStore study, {required String time}) {
  final at = StudyReminderPlan.time(time);
  if (at == null) return const [];
  final reminders = StudyReminderPlan.upcoming(
    due: [for (final card in study.cards) DateTime.fromMillisecondsSinceEpoch(card.due)],
    openTasks: StudyReminderPlan.openTasks(study.plans, study.isDone),
    hour: at.hour,
    minute: at.minute,
    now: study.now(),
  );
  return [
    for (final (i, reminder) in reminders.indexed) PlannedNotice(id: reminderNotices[i], at: reminder.at, title: StudyReminderPlan.title, body: reminder.body, location: '/practice'),
  ];
}
