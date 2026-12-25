// Today's study: the streak, cards due, today's tasks of the exam plan and the focus timer. A row
// with nothing to say is left out, and with nothing at all the whole section is.
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/app_controller.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/study_plan.dart';
import '../../rules/study_queue.dart';
import '../../rules/study_timer.dart';
import '../practice/practice_parts.dart';

/// More of them are on the plan's own page.
const _tasksShown = 4;

class TodayStudy extends ConsumerWidget {
  const TodayStudy({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    ref.watch(storeProvider);
    final app = ref.watch(appProvider);
    return EveryMinute(builder: (context, now) => _section(context, app, now));
  }

  Widget _section(BuildContext context, AppController app, DateTime now) {
    final c = context.colors, small = context.text.bodyMedium, study = app.study;
    final totals = study.totals(now), streak = streakText(totals.streak), due = dueCards(study.cards, now).length;
    final tasks = tasksToday(study.plans, study.isDone, now), session = study.focus;
    final isFocusing = session != null && !session.isOver(now);
    if (streak == null && due == 0 && tasks.isEmpty && !isFocusing && totals.minutesToday == 0) return const SizedBox.shrink();
    final minutesLeft = isFocusing ? (session.secondsLeft(now) / 60).ceil() : 0;
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      const SectionLabel('Your study today'),
      Group(children: [
        if (streak != null)
          ListTile(leading: Icon(Icons.local_fire_department_outlined, color: c.accentText), title: Text(streak), onTap: () => context.go('/practice')),
        if (due > 0)
          ListTile(
            leading: const Icon(Icons.style_outlined),
            title: Text('$due ${due == 1 ? 'card' : 'cards'} due'),
            trailing: Icon(Icons.chevron_right, color: c.textTertiary),
            onTap: () => context.go('/practice'),
          ),
        for (final task in tasks.take(_tasksShown))
          ListTile(
            leading: Checkbox(
              value: task.isDone,
              semanticLabel: task.task.title,
              onChanged: (on) {
                HapticFeedback.selectionClick();
                study.setDone(task.plan.id, task.key, done: on == true);
              },
            ),
            title: Text(task.task.title, style: task.isDone ? TextStyle(color: c.textTertiary) : null),
            subtitle: Text(task.plan.subject, style: small, maxLines: 1, overflow: TextOverflow.ellipsis),
            onTap: () => context.push('/plan'),
          ),
        if (tasks.length > _tasksShown) ListTile(title: Text('${tasks.length - _tasksShown} more on the plan', style: small), onTap: () => context.push('/plan')),
        ListTile(
          leading: const Icon(Icons.timer_outlined),
          title: Text(isFocusing ? 'Focus, $minutesLeft min left' : 'Focus timer'),
          subtitle: totals.minutesToday == 0 ? null : Text('${durationLabel(totals.minutesToday)} today', style: small),
          trailing: Icon(Icons.chevron_right, color: c.textTertiary),
          onTap: () => context.push('/focus'),
        ),
      ]),
    ]);
  }
}
