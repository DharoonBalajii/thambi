// What an exam plan says today: how far it is, what is on for today and what is left from earlier
// days (StudyPlanProgress in StudyPlanner.swift, the same words). Pure Dart, unit-tested.
import 'exam.dart';
import 'sync_format.dart';

/// One task on one day of one plan.
class PlannedTask {
  const PlannedTask({required this.plan, required this.day, required this.task, required this.isDone});
  final SyncPlan plan;
  final String day;
  final PlanTask task;
  final bool isDone;

  /// What a tick names.
  String get key => task.on(day);
}

class PlanToday {
  const PlanToday._({required this.plan, required this.daysLeft, required this.done, required this.total, required this.today, required this.earlier, required this.coming});

  /// [isDone] is asked with [PlanTask.on]. Tasks in [keep] stay among the earlier ones although they
  /// are ticked: the page just ticked them, and a wrong tick can be taken back.
  factory PlanToday(SyncPlan plan, bool Function(String task) isDone, DateTime now, {Set<String> keep = const {}}) {
    final todayKey = dateKey(now);
    final today = <PlannedTask>[], earlier = <PlannedTask>[], coming = <PlanDay>[];
    var done = 0, total = 0;
    for (final day in plan.days) {
      final comparison = day.day.compareTo(todayKey);
      if (comparison > 0) coming.add(day);
      for (final task in day.tasks) {
        final key = task.on(day.day), isTicked = isDone(key);
        total++;
        if (isTicked) done++;
        if (comparison == 0 || (comparison < 0 && (!isTicked || keep.contains(key)))) {
          (comparison == 0 ? today : earlier).add(PlannedTask(plan: plan, day: day.day, task: task, isDone: isTicked));
        }
      }
    }
    return PlanToday._(plan: plan, daysLeft: daysUntil(plan.examDate, now), done: done, total: total, today: today, earlier: earlier, coming: coming);
  }

  final SyncPlan plan;

  /// Below zero once the exam is over.
  final int daysLeft;
  final int done;
  final int total;
  final List<PlannedTask> today;

  /// From days that are over, and not ticked (or only just now).
  final List<PlannedTask> earlier;
  final List<PlanDay> coming;

  bool get isOver => daysLeft < 0;
}

/// "12 days to the exam"
String examIn(int days) => switch (days) {
      < 0 => 'The exam has passed',
      0 => 'The exam is today',
      1 => 'The exam is tomorrow',
      _ => '$days days to the exam',
    };

/// Today's tasks of all plans whose exam is still ahead, the nearest exam first.
List<PlannedTask> tasksToday(Iterable<SyncPlan> plans, bool Function(String plan, String task) isDone, DateTime now) {
  final today = dateKey(now);
  final ahead = plans.where((plan) => plan.examDate.compareTo(today) >= 0).toList()..sort((a, b) => a.examDate.compareTo(b.examDate));
  return [
    for (final plan in ahead)
      for (final day in plan.days)
        if (day.day == today)
          for (final task in day.tasks) PlannedTask(plan: plan, day: day.day, task: task, isDone: isDone(plan.id, task.on(day.day))),
  ];
}

/// "asked 4 times, 10 marks, 2022, 2023"
String askedText(PlanQuestion question) => [
      question.asked == 1 ? 'asked once' : 'asked ${question.asked} times',
      if (question.marks != null) question.marks == 1 ? '1 mark' : '${question.marks} marks',
      ...question.years,
    ].join(', ');
