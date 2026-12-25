// "Try it with a sample": one note and one exam for a student who has nothing in the app yet. They
// stay on this phone (the store never sends them), and one press removes both.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/app_controller.dart';
import '../../core/local_store.dart';
import '../../core/sync_engine.dart';
import '../../design/tokens.dart';
import '../../rules/ask_sample.dart';

void addSample(LocalStore store) {
  store.putHere('document', sampleNoteId, sampleNote);
  store.putExamHere(sampleExam(DateTime.now()));
}

void removeSample(LocalStore store) {
  store.together(() {
    store.remove('exam', sampleExamId);
    store.remove('reading_pos', sampleNoteId);
    store.remove('document', sampleNoteId);
    // The flashcards made from a quiz on it.
    store.removeAll('card', [for (final (id, _) in store.bodies('card')) if (isSample(id)) id]);
  });
}

/// On the Today page, only when there is no exam and no note at all.
class SampleOffer extends ConsumerWidget {
  const SampleOffer({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final store = ref.watch(storeProvider), sync = ref.watch(appProvider).sync;
    if (store.exams().isNotEmpty || store.documents().isNotEmpty) return const SizedBox.shrink();
    if (sync == null) return _offer(context, store);
    // Right after signing in the student's own notes may still be on their way.
    return ListenableBuilder(
      listenable: sync,
      builder: (context, _) => sync.lastSynced == null && sync.state == SyncState.syncing ? const SizedBox.shrink() : _offer(context, store),
    );
  }

  Widget _offer(BuildContext context, LocalStore store) => Padding(
        padding: const EdgeInsets.only(top: Space.lg),
        child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          OutlinedButton(onPressed: () => addSample(store), child: const Text('Try it with a sample')),
          const SizedBox(height: Space.xs),
          Text('One note and one exam. They stay on this phone.', style: context.text.bodyMedium, textAlign: TextAlign.center),
        ]),
      );
}

/// On the sample note and the sample exam: what they are, and the way to remove both. Nothing on
/// any other page.
class SampleNotice extends ConsumerWidget {
  const SampleNotice({super.key, required this.id, required this.goAfter});
  final String id;

  /// Where to go when there is nothing behind the page to go back to.
  final String goAfter;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    if (!isSample(id)) return const SizedBox.shrink();
    return Padding(
      padding: const EdgeInsets.only(top: Space.sm, bottom: Space.sm),
      child: Wrap(crossAxisAlignment: WrapCrossAlignment.center, spacing: Space.sm, children: [
        Text('This is a sample. It stays on this phone.', style: context.text.bodyMedium),
        TextButton(
          style: TextButton.styleFrom(minimumSize: const Size(48, 48)),
          onPressed: () {
            final store = ref.read(storeProvider);
            context.canPop() ? context.pop() : context.go(goAfter);
            removeSample(store);
          },
          child: const Text('Remove the sample'),
        ),
      ]),
    );
  }
}
