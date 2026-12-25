// Today: the next exam with a day countdown, today's study, the exams after it, where you stopped
// reading, and recent notes. Drawn from the phone's own copy, so it never waits for the network.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/app_controller.dart';
import '../../core/sync_engine.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/exam.dart';
import '../exams/exam_widgets.dart';
import 'today_ask.dart';
import 'today_study.dart';

String greeting(DateTime now) => now.hour < 12 ? 'Good morning' : (now.hour < 17 ? 'Good afternoon' : 'Good evening');

class TodayScreen extends ConsumerWidget {
  const TodayScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final store = ref.watch(storeProvider);
    final app = ref.watch(appProvider);
    final c = context.colors;
    final now = DateTime.now();
    final upcoming = store.exams().where((e) => e.date != null && daysUntil(e.date!, now) >= 0).toList();
    final next = upcoming.isEmpty ? null : upcoming.first;
    final later = upcoming.skip(1).take(4).toList();
    final reading = store.lastReading();
    final readingDoc = reading == null ? null : store.document(reading.documentId);
    final recent = store.documents().where((d) => d.id != reading?.documentId).take(3).toList();

    return Scaffold(
      body: RefreshIndicator(
        color: c.accent,
        onRefresh: () => app.sync?.run() ?? Future.value(),
        child: CustomScrollView(slivers: [
          SliverSafeArea(
            sliver: SliverPadding(
              padding: const EdgeInsets.fromLTRB(Space.xl, Space.xl, Space.xl, Space.xxl),
              sliver: SliverList.list(children: [
                Row(children: [
                  Expanded(child: Text(longDate(dateKey(now)), style: context.text.labelMedium)),
                  _SyncDot(),
                  IconButton(icon: Icon(Icons.settings_outlined, color: c.textSecondary), onPressed: () => context.push('/settings'), tooltip: 'Settings'),
                ]),
                Text(greeting(now), style: context.text.headlineMedium),
                const SizedBox(height: Space.xl),
                if (next == null)
                  _NoExams()
                else
                  Reveal(child: _NextExamCard(exam: next, today: now)),
                const TodayAsk(),
                const TodayStudy(),
                if (later.isNotEmpty) ...[
                  SectionLabel('Coming up', trailing: TextButton(onPressed: () => context.go('/exams'), child: const Text('All exams'))),
                  Group(children: [for (final e in later) ExamRow(exam: e, today: now, onTap: () => context.push('/exams/${e.id}'))]),
                ],
                if (readingDoc != null) ...[
                  const SectionLabel('Continue reading'),
                  Group(children: [
                    ListTile(
                      contentPadding: const EdgeInsets.symmetric(horizontal: Space.lg, vertical: Space.xs),
                      leading: Icon(Icons.menu_book_outlined, color: c.cool),
                      title: Text(readingDoc.title, maxLines: 1, overflow: TextOverflow.ellipsis, style: context.text.titleMedium),
                      subtitle: Text('${readingDoc.minutesToRead} min read', style: context.text.bodyMedium),
                      trailing: Icon(Icons.chevron_right, color: c.textTertiary),
                      onTap: () => context.push('/notes/${readingDoc.id}'),
                    ),
                  ]),
                ],
                if (recent.isNotEmpty) ...[
                  SectionLabel('Recent notes', trailing: TextButton(onPressed: () => context.go('/notes'), child: const Text('All notes'))),
                  Group(children: [
                    for (final d in recent)
                      ListTile(
                        contentPadding: const EdgeInsets.symmetric(horizontal: Space.lg),
                        title: Text(d.title, maxLines: 1, overflow: TextOverflow.ellipsis),
                        subtitle: Text('${d.minutesToRead} min read', style: context.text.bodyMedium),
                        onTap: () => context.push('/notes/${d.id}'),
                      ),
                  ]),
                ],
              ]),
            ),
          ),
        ]),
      ),
    );
  }
}

class _NextExamCard extends StatelessWidget {
  const _NextExamCard({required this.exam, required this.today});
  final Exam exam;
  final DateTime today;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final days = daysUntil(exam.date!, today);
    final soon = days <= 3;
    return Material(
      color: soon ? c.accentSubtle : c.surface1,
      borderRadius: BorderRadius.circular(Radii.lg),
      child: InkWell(
        borderRadius: BorderRadius.circular(Radii.lg),
        onTap: () => context.push('/exams/${exam.id}'),
        child: Padding(
          padding: const EdgeInsets.all(Space.xl),
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text('Next exam', style: context.text.labelMedium),
            const SizedBox(height: Space.sm),
            Text(exam.subject, style: context.text.titleLarge, maxLines: 2, overflow: TextOverflow.ellipsis),
            const SizedBox(height: Space.xs),
            Text([longDate(exam.date!), ?exam.start, ?exam.venue].join(' · '), style: context.text.bodyMedium),
            const SizedBox(height: Space.lg),
            if (days == 0)
              Text('Today', style: TextStyle(fontFamily: monoFamily, fontSize: 40, fontWeight: FontWeight.w600, color: c.accentText, height: 1))
            else
              Row(crossAxisAlignment: CrossAxisAlignment.baseline, textBaseline: TextBaseline.alphabetic, children: [
                RollingNumber(days, style: TextStyle(fontFamily: monoFamily, fontSize: 44, fontWeight: FontWeight.w600, color: soon ? c.accentText : c.textPrimary, height: 1)),
                const SizedBox(width: Space.sm),
                Flexible(child: Text(days == 1 ? 'day to go' : 'days to go', style: context.text.bodyLarge?.copyWith(color: c.textSecondary))),
              ]),
          ]),
        ),
      ),
    );
  }
}

class _NoExams extends StatelessWidget {
  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return Container(
      padding: const EdgeInsets.all(Space.xl),
      decoration: BoxDecoration(color: c.surface1, borderRadius: BorderRadius.circular(Radii.lg)),
      child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text('No exams yet', style: context.text.titleMedium),
        const SizedBox(height: Space.xs),
        Text('Add screenshots of your exam schedule. Thambi reads them and reminds you as each exam gets close.', style: context.text.bodyMedium),
        const SizedBox(height: Space.lg),
        FilledButton.icon(onPressed: () => context.push('/exams/add'), icon: const Icon(Icons.add_photo_alternate_outlined), label: const Text('Add exam schedule')),
      ]),
    );
  }
}

class _SyncDot extends ConsumerWidget {
  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final sync = ref.watch(appProvider).sync;
    if (sync == null) return const SizedBox.shrink();
    return ListenableBuilder(
      listenable: sync,
      builder: (context, _) {
        final c = context.colors;
        return switch (sync.state) {
          SyncState.syncing => Padding(padding: const EdgeInsets.all(8), child: SizedBox(width: 14, height: 14, child: CircularProgressIndicator(strokeWidth: 1.6, color: c.cool))),
          SyncState.offline => Tooltip(message: sync.lastError ?? 'Offline', child: Icon(Icons.cloud_off_outlined, size: 18, color: c.textTertiary)),
          _ => const SizedBox.shrink(),
        };
      },
    );
  }
}
