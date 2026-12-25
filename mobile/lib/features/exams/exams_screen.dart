// All exams, upcoming first, past ones folded away. Each opens its details.
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:uuid/uuid.dart';

import '../../core/app_controller.dart';
import '../../core/phone_parts.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/calendar_event.dart';
import '../../rules/exam.dart';
import '../welcome/sample.dart';
import 'exam_widgets.dart';
import 'syllabus_list.dart';

class ExamsScreen extends ConsumerWidget {
  const ExamsScreen({super.key});

  Future<void> _add(BuildContext context, AppController app) async {
    final byHand = await showModalBottomSheet<bool>(
      context: context,
      useSafeArea: true,
      isScrollControlled: true,
      builder: (context) => SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl),
        child: Group(children: [
          ListTile(
            leading: const Icon(Icons.add_photo_alternate_outlined),
            title: const Text('From screenshots'),
            subtitle: const Text('Thambi reads your timetable and checks with you before saving.'),
            onTap: () => Navigator.pop(context, false),
          ),
          ListTile(leading: const Icon(Icons.edit_outlined), title: const Text('By hand'), subtitle: const Text('One exam at a time.'), onTap: () => Navigator.pop(context, true)),
        ]),
      ),
    );
    if (byHand == null || !context.mounted) return;
    if (byHand) {
      await _addByHand(context, app);
    } else {
      context.push('/exams/add');
    }
  }

  Future<void> _addByHand(BuildContext context, AppController app) async {
    final result = await showExamEditor(context, Exam(id: const Uuid().v4(), subject: '', date: null), isNew: true);
    final exam = result?.exam;
    if (exam == null) return;
    app.store.putExam(exam);
    HapticFeedback.lightImpact();
    if (context.mounted) await offerReminders(context, app);
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final store = ref.watch(storeProvider), app = ref.read(appProvider);
    final now = DateTime.now();
    final exams = store.exams();
    final upcoming = exams.where((e) => daysUntil(e.date!, now) >= 0).toList();
    final past = exams.where((e) => daysUntil(e.date!, now) < 0).toList().reversed.toList();
    return Scaffold(
      appBar: AppBar(title: const Text('Exams')),
      floatingActionButton: exams.isEmpty
          ? null
          : FloatingActionButton.extended(
              onPressed: () => _add(context, app),
              backgroundColor: context.colors.accent,
              foregroundColor: context.colors.onAccent,
              icon: const Icon(Icons.add),
              label: const Text('Add'),
            ),
      body: exams.isEmpty
          ? Center(
              child: SingleChildScrollView(
                child: EmptyState(
                  icon: Icons.event_note_outlined,
                  title: 'No exams yet',
                  body: 'Add 1 to 3 screenshots of your exam schedule. Thambi reads them and checks with you before saving.',
                  action: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                    FilledButton.icon(onPressed: () => context.push('/exams/add'), icon: const Icon(Icons.add_photo_alternate_outlined), label: const Text('Add exam schedule')),
                    const SizedBox(height: Space.sm),
                    TextButton(onPressed: () => _addByHand(context, app), child: const Text('Add one by hand')),
                  ]),
                ),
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
        // A topic may have been ticked on another device while the sheet was open.
        store.putExam(result.exam!.copyWith(topics: (store.exam(exam.id) ?? exam).topics));
      }
    }

    Future<void> addToCalendar() async {
      final messenger = ScaffoldMessenger.of(context);
      final event = calendarEventFor(exam);
      if (event == null || await PhoneCalendar.add(event)) return;
      messenger.showSnackBar(const SnackBar(content: Text('No calendar app on this phone could open the exam.')));
    }

    return Scaffold(
      appBar: AppBar(actions: [TextButton(onPressed: edit, child: const Text('Edit'))]),
      body: ListView(padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl), children: [
        SampleNotice(id: id, goAfter: '/exams'),
        Text(exam.subject, style: context.text.headlineMedium),
        if (exam.code != null) Text(exam.code!, style: TextStyle(fontFamily: monoFamily, color: c.textTertiary)),
        const SizedBox(height: Space.md),
        Text(relativeDays(days), style: context.text.titleMedium?.copyWith(color: days >= 0 && days <= 3 ? c.accentText : c.textSecondary)),
        const SizedBox(height: Space.xl),
        Group(children: [
          ListTile(leading: const Icon(Icons.event_outlined), title: Text(longDate(exam.date!))),
          if (exam.start != null) ListTile(leading: const Icon(Icons.schedule_outlined), title: Text(exam.end == null ? exam.start! : '${exam.start} – ${exam.end}', style: const TextStyle(fontFamily: monoFamily))),
          if (exam.venue != null) ListTile(leading: const Icon(Icons.place_outlined), title: Text(exam.venue!)),
          ListTile(leading: Icon(Icons.edit_calendar_outlined, color: c.accentText), title: const Text('Add to calendar'), onTap: addToCalendar),
        ]),
        SyllabusList(examId: exam.id, topics: exam.topics),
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
