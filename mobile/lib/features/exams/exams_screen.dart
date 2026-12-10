// All exams, upcoming first, past ones folded away. Each opens its details.
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/app_controller.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/exam.dart';
import 'exam_widgets.dart';

class ExamsScreen extends ConsumerWidget {
  const ExamsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final store = ref.watch(storeProvider);
    final now = DateTime.now();
    final exams = store.exams();
    final upcoming = exams.where((e) => daysUntil(e.date!, now) >= 0).toList();
    final past = exams.where((e) => daysUntil(e.date!, now) < 0).toList().reversed.toList();
    return Scaffold(
      appBar: AppBar(title: const Text('Exams')),
      floatingActionButton: exams.isEmpty
          ? null
          : FloatingActionButton.extended(
              onPressed: () => context.push('/exams/add'),
              backgroundColor: context.colors.accent,
              foregroundColor: context.colors.onAccent,
              icon: const Icon(Icons.add_photo_alternate_outlined),
              label: const Text('Add schedule'),
            ),
      body: exams.isEmpty
          ? Center(
              child: EmptyState(
                icon: Icons.event_note_outlined,
                title: 'No exams yet',
                body: 'Add 1 to 3 screenshots of your exam schedule. Thambi reads them and checks with you before saving.',
                action: FilledButton.icon(onPressed: () => context.push('/exams/add'), icon: const Icon(Icons.add_photo_alternate_outlined), label: const Text('Add exam schedule')),
              ),
            )
          : ListView(
              padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, 100),
              children: [
                if (upcoming.isNotEmpty) ...[
                  const SectionLabel('Upcoming'),
                  Group(children: [for (final e in upcoming) ExamRow(exam: e, today: now, onTap: () => context.push('/exams/${e.id}'))]),
                ],
                if (past.isNotEmpty)
                  Theme(
                    data: Theme.of(context).copyWith(dividerColor: Colors.transparent),
                    child: ExpansionTile(
                      tilePadding: const EdgeInsets.symmetric(horizontal: Space.xs),
                      title: Text('Past (${past.length})', style: context.text.labelMedium),
                      children: [Group(children: [for (final e in past) ExamRow(exam: e, today: now, onTap: () => context.push('/exams/${e.id}'))])],
                    ),
                  ),
              ],
            ),
    );
  }
}

class ExamDetailScreen extends ConsumerWidget {
  const ExamDetailScreen({super.key, required this.id});
  final String id;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final store = ref.watch(storeProvider);
    final exam = store.exam(id);
    final c = context.colors;
    if (exam == null) {
      return Scaffold(appBar: AppBar(), body: const Center(child: EmptyState(icon: Icons.event_busy_outlined, title: 'Exam not found', body: 'It may have been removed on another device.')));
    }
    final days = daysUntil(exam.date!, DateTime.now());
    const labels = {'d7': '7 days before, 7 pm', 'd3': '3 days before, 7 pm', 'd1': 'The day before, 7 pm', 'day': 'The morning of', 'h1': '1 hour before'};
    Future<void> edit() async {
      final result = await showExamEditor(context, exam);
      if (result == null) return;
      if (result.deleted) {
        store.remove('exam', exam.id);
        HapticFeedback.lightImpact();
        // Opened from a link there is nothing behind it to go back to.
        if (context.mounted) context.canPop() ? context.pop() : context.go('/exams');
      } else if (result.exam != null) {
        store.putExam(result.exam!);
      }
    }

    return Scaffold(
      appBar: AppBar(actions: [TextButton(onPressed: edit, child: const Text('Edit'))]),
      body: ListView(padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl), children: [
        Text(exam.subject, style: context.text.headlineMedium),
        if (exam.code != null) Text(exam.code!, style: TextStyle(fontFamily: monoFamily, color: c.textTertiary)),
        const SizedBox(height: Space.md),
        Text(relativeDays(days), style: context.text.titleMedium?.copyWith(color: days >= 0 && days <= 3 ? c.accentText : c.textSecondary)),
        const SizedBox(height: Space.xl),
        Group(children: [
          ListTile(leading: const Icon(Icons.event_outlined), title: Text(longDate(exam.date!))),
          if (exam.start != null) ListTile(leading: const Icon(Icons.schedule_outlined), title: Text(exam.end == null ? exam.start! : '${exam.start} – ${exam.end}', style: const TextStyle(fontFamily: monoFamily))),
          if (exam.venue != null) ListTile(leading: const Icon(Icons.place_outlined), title: Text(exam.venue!)),
        ]),
        const SectionLabel('Reminders'),
        Group(children: [
          for (final kind in exam.reminders ?? defaultReminders)
            if (kind != 'h1' || exam.start != null) ListTile(dense: true, leading: Icon(Icons.notifications_none, color: c.textSecondary), title: Text(labels[kind]!)),
          if ((exam.reminders ?? defaultReminders).isEmpty) const ListTile(title: Text('None')),
        ]),
      ]),
    );
  }
}
