// Practice: how many flashcards are due, the way to review them all or one subject, and a quick quiz
// on a note. Everything here is the phone's own copy, so it works offline.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/app_controller.dart';
import '../../core/local_store.dart';
import '../../core/study_store.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/study_plan.dart';
import '../../rules/study_queue.dart';
import '../../rules/study_timer.dart';
import '../../rules/sync_format.dart';
import 'practice_parts.dart';

class PracticeScreen extends ConsumerWidget {
  const PracticeScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final store = ref.watch(storeProvider), study = ref.watch(appProvider).study;
    return Scaffold(
      appBar: AppBar(title: const Text('Practice')),
      body: EveryMinute(builder: (context, now) => _page(context, store, study, now)),
    );
  }

  Widget _page(BuildContext context, LocalStore store, StudyStore study, DateTime now) {
    final cards = study.cards, subjects = cardsBySubject(cards, now);
    final hasNotes = store.documents().isNotEmpty;
    return CustomScrollView(slivers: [
      SliverPadding(
        padding: const EdgeInsets.fromLTRB(Space.xl, Space.sm, Space.xl, 0),
        sliver: SliverToBoxAdapter(child: cards.isEmpty ? _noCards(context, store, hasNotes: hasNotes) : _due(context, cards, now)),
      ),
      if (cards.isNotEmpty) ...[
        const SliverPadding(padding: EdgeInsets.symmetric(horizontal: Space.xl), sliver: SliverToBoxAdapter(child: SectionLabel('Subjects'))),
        SliverPadding(
          padding: const EdgeInsets.symmetric(horizontal: Space.xl),
          sliver: SliverGroup(count: subjects.length, row: (context, i) => _SubjectRow(subjects[i])),
        ),
      ],
      SliverPadding(
        padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xxl),
        sliver: SliverToBoxAdapter(child: _more(context, store, study, now, hasNotes: hasNotes)),
      ),
    ]);
  }

  Widget _noCards(BuildContext context, LocalStore store, {required bool hasNotes}) => EmptyState(
        icon: Icons.style_outlined,
        title: 'No flashcards yet',
        body: 'Cards you make on your computer show up here when Send to my phone is on there. What you miss in a quick quiz on a note becomes a card too.',
        action: hasNotes ? FilledButton(onPressed: () => _chooseNote(context, store), child: const Text('Quiz me on a note')) : null,
      );

  Widget _due(BuildContext context, List<SyncCard> cards, DateTime now) {
    final due = dueCards(cards, now).length, next = due == 0 ? nextDue(cards, now) : null;
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      BigNumber(due, due == 1 ? 'card due' : 'cards due'),
      const SizedBox(height: Space.lg),
      if (due > 0)
        FilledButton(onPressed: () => context.push('/practice/review'), child: const Text('Review'))
      else if (next != null)
        Text('The next ${next.cards == 1 ? 'one comes' : '${next.cards} come'} ${dueText(next.at, now)}.', style: context.text.bodyLarge),
    ]);
  }

  Widget _more(BuildContext context, LocalStore store, StudyStore study, DateTime now, {required bool hasNotes}) {
    final small = context.text.bodyMedium;
    final tasks = tasksToday(study.plans, study.isDone, now).where((task) => !task.isDone).length;
    final minutes = study.totals(now).minutesToday;
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      const SectionLabel('More ways to study'),
      Group(children: [
        if (hasNotes)
          ListTile(
            leading: const Icon(Icons.quiz_outlined),
            title: const Text('Quick quiz'),
            subtitle: Text('Five questions on one of your notes', style: small),
            onTap: () => _chooseNote(context, store),
          ),
        ListTile(
          leading: const Icon(Icons.checklist_outlined),
          title: const Text('Exam plan'),
          subtitle: Text(study.plans.isEmpty ? 'Made on your computer' : (tasks == 0 ? 'Nothing left for today' : '$tasks ${tasks == 1 ? 'task' : 'tasks'} left for today'), style: small),
          onTap: () => context.push('/plan'),
        ),
        ListTile(
          leading: const Icon(Icons.timer_outlined),
          title: const Text('Focus timer'),
          subtitle: Text(minutes == 0 ? 'A quiet stretch of study' : '${durationLabel(minutes)} today', style: small),
          onTap: () => context.push('/focus'),
        ),
      ]),
    ]);
  }

  Future<void> _chooseNote(BuildContext context, LocalStore store) async {
    final id = await showModalBottomSheet<String>(
      context: context,
      useSafeArea: true,
      isScrollControlled: true,
      // The page stays visible above it: that is where a tap closes the sheet.
      constraints: BoxConstraints(maxHeight: MediaQuery.sizeOf(context).height * 0.85),
      builder: (context) => _NoteChooser(store.documents()),
    );
    if (id != null && context.mounted) await context.push('/practice/quiz/$id');
  }
}

class _SubjectRow extends StatelessWidget {
  const _SubjectRow(this.subject);
  final SubjectCards subject;

  @override
  Widget build(BuildContext context) {
    final c = context.colors, due = subject.due;
    return ListTile(
      title: Text(subject.subject.isEmpty ? 'No subject' : subject.subject, maxLines: 2, overflow: TextOverflow.ellipsis),
      subtitle: Text('${subject.total} ${subject.total == 1 ? 'card' : 'cards'}', style: context.text.bodyMedium),
      trailing: Text('$due due', style: TextStyle(fontFamily: monoFamily, fontSize: 14, color: due > 0 ? c.accentText : c.textTertiary)),
      onTap: due == 0 ? null : () => context.push(Uri(path: '/practice/review', queryParameters: {'subject': subject.subject}).toString()),
    );
  }
}

class _NoteChooser extends StatelessWidget {
  const _NoteChooser(this.notes);
  final List<StoredDocument> notes;

  @override
  Widget build(BuildContext context) => CustomScrollView(shrinkWrap: true, slivers: [
        SliverPadding(
          padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.md),
          sliver: SliverToBoxAdapter(child: Text('Which note?', style: context.text.titleLarge)),
        ),
        SliverPadding(
          padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl),
          sliver: SliverGroup(
            count: notes.length,
            row: (context, i) => ListTile(
              title: Text(notes[i].title, maxLines: 2, overflow: TextOverflow.ellipsis),
              onTap: () => Navigator.of(context).pop(notes[i].id),
            ),
          ),
        ),
      ]);
}
