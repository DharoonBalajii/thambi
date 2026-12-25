// What the home screen widget is told: the next exam, and when each flashcard is due.
import '../rules/exam.dart';
import 'local_store.dart';
import 'study_store.dart';

typedef WidgetFacts = ({String? exam, String? examDay, List<DateTime> due});

/// With the app lock on ([hideSubject]) the widget counts the days to "Next exam" and names no
/// subject: the home screen can be read by whoever holds the phone.
WidgetFacts widgetFacts(LocalStore store, StudyStore study, {required bool hideSubject}) {
  final today = dateKey(study.now());
  Exam? next;
  for (final exam in store.exams()) {
    final date = exam.date;
    if (next == null && date != null && date.compareTo(today) >= 0) next = exam;
  }
  final due = [for (final card in study.cards) DateTime.fromMillisecondsSinceEpoch(card.due)]..sort();
  return (exam: next == null || !hideSubject ? next?.subject : 'Next exam', examDay: next?.date, due: due);
}
