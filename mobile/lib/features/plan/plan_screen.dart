// The exam plans made on the computer: what is on for today, what is left from earlier days, and the
// days to come. A task ticked here is ticked on the computer too, and the other way round.
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/app_controller.dart';
import '../../core/study_store.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/exam.dart' show daysUntil;
import '../../rules/study_plan.dart';
import '../../rules/sync_format.dart';
import '../practice/practice_parts.dart';

class PlanScreen extends ConsumerStatefulWidget {
  const PlanScreen({super.key});

  @override
  ConsumerState<PlanScreen> createState() => _PlanScreenState();
}

class _PlanScreenState extends ConsumerState<PlanScreen> {
  /// Parts the student unfolded, as "<plan>.days" and "<plan>.questions".
  final _open = <String>{};

  /// Tasks of earlier days ticked on this page. They stay where they are until it is left, so a
  /// wrong tick can be taken back.
  final _tickedHere = <String>{};

  @override
  Widget build(BuildContext context) {
    ref.watch(storeProvider);
    final study = ref.watch(appProvider).study;
    return Scaffold(
      appBar: AppBar(title: const Text('Exam plan')),
      body: EveryMinute(
        builder: (context, now) {
          final plans = [
            for (final plan in study.plans) PlanToday(plan, (task) => study.isDone(plan.id, task), now, keep: _tickedHere),
          ];
          if (plans.isEmpty) return _none();
          return CustomScrollView(slivers: [
            // Exams that are over go last.
            for (final plan in [...plans.where((plan) => !plan.isOver), ...plans.where((plan) => plan.isOver)]) ..._plan(context, study, plan, now),
            const SliverToBoxAdapter(child: SizedBox(height: Space.xxl)),
          ]);
        },
      ),
    );
  }

  Widget _none() => const Center(
        child: SingleChildScrollView(
          child: EmptyState(
            icon: Icons.checklist_outlined,
            title: 'No exam plan yet',
            body: 'Plans are made on your computer, on the Plan page. They show up here when Send to my phone is on there.',
          ),
        ),
      );

  List<Widget> _plan(BuildContext context, StudyStore study, PlanToday plan, DateTime now) {
    final id = plan.plan.id, questions = plan.plan.questions, small = context.text.bodyMedium;
    Widget box(Widget child) => SliverPadding(padding: const EdgeInsets.symmetric(horizontal: Space.xl), sliver: SliverToBoxAdapter(child: child));
    Widget rows(int count, Widget Function(int index) row) =>
        SliverPadding(padding: const EdgeInsets.symmetric(horizontal: Space.xl), sliver: SliverGroup(count: count, row: (_, i) => row(i)));
    return [
      box(_PlanHead(plan)),
      if (!plan.isOver) ...[
        box(const SectionLabel('Today')),
        if (plan.today.isEmpty) box(Text('A free day.', style: small)) else rows(plan.today.length, (i) => _task(context, study, plan.today[i])),
        if (plan.earlier.isNotEmpty) ...[
          box(const SectionLabel('Left from earlier days')),
          rows(plan.earlier.length, (i) => _task(context, study, plan.earlier[i], day: shortDate(plan.earlier[i].day))),
        ],
      ],
      if (plan.coming.isNotEmpty) ...[
        box(_fold('$id.days', 'Coming days', plan.coming.length)),
        if (_open.contains('$id.days'))
          rows(plan.coming.length, (i) {
            final day = plan.coming[i], inDays = daysUntil(day.day, now);
            return ListTile(
              title: Text(inDays == 1 ? 'Tomorrow' : shortDate(day.day)),
              subtitle: Text(day.tasks.isEmpty ? 'A free day' : day.tasks.map((task) => task.title).join(', '), style: small),
            );
          }),
      ],
      if (questions.isNotEmpty) ...[
        box(_fold('$id.questions', 'Likely questions', questions.length)),
        if (_open.contains('$id.questions')) rows(questions.length, (i) => _question(context, questions[i])),
      ],
    ];
  }

  Widget _task(BuildContext context, StudyStore study, PlannedTask task, {String? day}) => CheckboxListTile(
        controlAffinity: ListTileControlAffinity.leading,
        title: Text(task.task.title, style: task.isDone ? TextStyle(color: context.colors.textTertiary) : null),
        subtitle: day == null ? null : Text(day, style: context.text.bodyMedium),
        value: task.isDone,
        onChanged: (on) {
          if (day != null) _tickedHere.add(task.key);
          HapticFeedback.selectionClick();
          study.setDone(task.plan.id, task.key, done: on == true);
        },
      );

  Widget _fold(String key, String title, int count) {
    final isOpen = _open.contains(key), c = context.colors;
    return Padding(
      padding: const EdgeInsets.only(top: Space.sm),
      child: Semantics(
        expanded: isOpen,
        child: ListTile(
          contentPadding: const EdgeInsets.symmetric(horizontal: Space.xs),
          title: Text(title),
          trailing: Row(mainAxisSize: MainAxisSize.min, children: [
            Text('$count', style: TextStyle(fontFamily: monoFamily, fontSize: 14, color: c.textTertiary)),
            Icon(isOpen ? Icons.expand_less : Icons.expand_more, color: c.textTertiary),
          ]),
          onTap: () => setState(() => isOpen ? _open.remove(key) : _open.add(key)),
        ),
      ),
    );
  }

  Widget _question(BuildContext context, PlanQuestion question) => ListTile(
        title: Text(question.text),
        subtitle: Text(askedText(question), style: context.text.bodyMedium),
        trailing: IconButton(
          icon: const Icon(Icons.copy_outlined),
          color: context.colors.textSecondary,
          tooltip: 'Copy',
          onPressed: () async {
            final messenger = ScaffoldMessenger.of(context);
            await Clipboard.setData(ClipboardData(text: question.text));
            messenger.showSnackBar(const SnackBar(content: Text('Copied')));
          },
        ),
      );
}

/// The subject, how far the exam is, and how much is done.
class _PlanHead extends StatelessWidget {
  const _PlanHead(this.plan);
  final PlanToday plan;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return Padding(
      padding: const EdgeInsets.only(top: Space.lg),
      child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text(plan.plan.subject, style: context.text.titleLarge),
        const SizedBox(height: Space.xs),
        Text('${examIn(plan.daysLeft)}, ${shortDate(plan.plan.examDate)}', style: context.text.bodyMedium),
        if (plan.total > 0) ...[
          const SizedBox(height: Space.md),
          ClipRRect(
            borderRadius: BorderRadius.circular(3),
            // The words under it say the same.
            child: ExcludeSemantics(child: LinearProgressIndicator(value: plan.done / plan.total, minHeight: 6, color: c.accent, backgroundColor: c.surface3)),
          ),
          const SizedBox(height: Space.sm),
          Text.rich(TextSpan(style: context.text.bodyMedium, children: [
            TextSpan(text: '${plan.done} of ${plan.total}', style: const TextStyle(fontFamily: monoFamily)),
            const TextSpan(text: ' tasks done'),
          ])),
        ],
      ]),
    );
  }
}
