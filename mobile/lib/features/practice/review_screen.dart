// Reviewing flashcards one after another: think, look at the answer, say how well it was remembered.
// Every answer is saved at once, so leaving in the middle loses nothing. Works without a connection.
import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/app_controller.dart';
import '../../core/local_store.dart';
import '../../core/study_store.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/ask_sample.dart';
import '../../rules/fsrs.dart';
import '../../rules/study_queue.dart';
import '../../rules/study_timer.dart';
import '../../rules/sync_format.dart';
import 'practice_parts.dart';

class ReviewScreen extends ConsumerStatefulWidget {
  const ReviewScreen({super.key, this.subject});

  /// Only the cards of this one. Empty: only those without a subject.
  final String? subject;

  @override
  ConsumerState<ReviewScreen> createState() => _ReviewScreenState();
}

class _ReviewScreenState extends ConsumerState<ReviewScreen> {
  late final LocalStore _store;
  late final StudyStore _study;
  late final ReviewQueue _queue;
  final _time = Stopwatch()..start();
  bool _isAnswerShown = false;
  int _reviewed = 0;

  /// The answer given last, while it can be taken back.
  RatedCard? _last;

  @override
  void initState() {
    super.initState();
    final app = ref.read(appProvider), now = app.study.now();
    _store = app.store;
    _study = app.study;
    _queue = ReviewQueue(dueCards(_study.cards, now, subject: widget.subject), now)..settle(_study.card, now);
    // Also when a sync brings a change: a card may be gone, or was just reviewed on the computer.
    _store.addListener(_look);
  }

  @override
  void dispose() {
    _store.removeListener(_look);
    super.dispose();
  }

  void _look() {
    final before = _queue.current;
    _queue.settle(_study.card, _study.now());
    if (_queue.current != before) _isAnswerShown = false;
    if (_queue.current == null) _time.stop();
    setState(() {});
  }

  void _rate(String id, StudyRating rating) {
    // First the queue: saving tells the store's listeners, and this page is one of them.
    _queue.rated(rating);
    _isAnswerShown = false;
    final rated = _study.rate(id, rating);
    if (rated != null) {
      _last = rated;
      _reviewed++;
    }
    unawaited(HapticFeedback.selectionClick());
    _look();
  }

  void _undo() {
    final last = _last;
    if (last == null) return;
    _last = null;
    _queue.undo();
    final isBack = _study.takeBack(last);
    if (isBack) _reviewed--;
    _time.start();
    _look();
    // The answer was already seen.
    if (isBack && _queue.current == last.before.id) setState(() => _isAnswerShown = true);
  }

  Future<void> _delete(String id) async {
    final isSure = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Delete this card?'),
        content: Text(isSample(id) ? 'It is only on this phone.' : 'It is deleted on your computer too.'),
        actions: [
          TextButton(onPressed: () => Navigator.of(context).pop(false), child: const Text('Cancel')),
          TextButton(onPressed: () => Navigator.of(context).pop(true), style: TextButton.styleFrom(foregroundColor: context.colors.danger), child: const Text('Delete')),
        ],
      ),
    );
    if (isSure != true || !mounted) return;
    if (_queue.current == id) _queue.leaveOut();
    _isAnswerShown = false;
    _study.deleteCard(id);
    _look();
  }

  Future<void> _copy(SyncCard card) async {
    final messenger = ScaffoldMessenger.of(context);
    await Clipboard.setData(ClipboardData(text: '${card.front}\n\n${card.back}'));
    messenger.showSnackBar(const SnackBar(content: Text('Copied')));
  }

  void _leave() => context.canPop() ? context.pop() : context.go('/practice');

  @override
  Widget build(BuildContext context) {
    final id = _queue.current, card = id == null ? null : _study.card(id);
    return Scaffold(
      appBar: AppBar(
        title: card == null
            ? const Text('Review')
            : Semantics(
                label: 'Card ${_queue.position} of ${_queue.total}',
                excludeSemantics: true,
                child: Text('${_queue.position} of ${_queue.total}', style: const TextStyle(fontFamily: monoFamily)),
              ),
      ),
      body: card != null ? _card(context, card) : (_reviewed == 0 && _last == null ? _nothing(context) : _end(context)),
    );
  }

  Widget _card(BuildContext context, SyncCard card) {
    final now = _study.now();
    return Column(children: [
      Expanded(
        child: TurningCard(
          id: card.id,
          question: card.front,
          answer: card.back,
          isAnswerShown: _isAnswerShown,
          label: widget.subject == null ? card.subject : '',
          source: card.source,
          onShow: () => setState(() => _isAnswerShown = true),
        ),
      ),
      BottomActions(children: [
        Row(children: [
          if (_last != null) TextButton.icon(onPressed: _undo, icon: const Icon(Icons.undo, size: 20), label: const Text('Undo'), style: TextButton.styleFrom(minimumSize: const Size(48, 48))),
          const Spacer(),
          PopupMenuButton<String>(
            icon: Icon(Icons.more_vert, color: context.colors.textSecondary),
            tooltip: 'More',
            onSelected: (choice) => unawaited(choice == 'copy' ? _copy(card) : _delete(card.id)),
            itemBuilder: (_) => const [
              PopupMenuItem(value: 'copy', child: Text('Copy the text')),
              PopupMenuItem(value: 'delete', child: Text('Delete this card')),
            ],
          ),
        ]),
        if (_isAnswerShown) ...[
          Text('How well did you remember?', style: context.text.bodyMedium, textAlign: TextAlign.center),
          const SizedBox(height: Space.sm),
          AnswerRow(choices: [
            for (final rating in StudyRating.values) AnswerChoice(rating.title, () => _rate(card.id, rating), interval: Fsrs.label(card, rating, now)),
          ]),
        ] else ...[
          Text('Answer in your head first', style: context.text.bodyMedium, textAlign: TextAlign.center),
          const SizedBox(height: Space.sm),
          FilledButton(onPressed: () => setState(() => _isAnswerShown = true), child: const Text('Show answer')),
        ],
      ]),
    ]);
  }

  Widget _nothing(BuildContext context) {
    final now = _study.now(), subject = widget.subject;
    final next = nextDue(_study.cards.where((card) => subject == null || card.subject == subject), now);
    return Center(
      child: SingleChildScrollView(
        child: EmptyState(
          icon: Icons.style_outlined,
          title: 'Nothing is due right now',
          body: next == null ? 'New cards show up here as soon as they are made.' : 'The next ${next.cards == 1 ? 'card comes' : '${next.cards} cards come'} ${dueText(next.at, now)}.',
          action: FilledButton(onPressed: _leave, child: const Text('Back to Practice')),
        ),
      ),
    );
  }

  Widget _end(BuildContext context) {
    final minutes = _time.elapsed.inMinutes, streak = streakText(_study.totals().streak), waiting = _queue.waiting;
    final cards = '$_reviewed ${_reviewed == 1 ? 'card' : 'cards'} reviewed';
    return Column(children: [
      Expanded(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(Space.xxl),
            child: Column(mainAxisSize: MainAxisSize.min, children: [
              const SuccessTick(),
              const SizedBox(height: Space.lg),
              Text('Done. $cards.', style: context.text.titleLarge, textAlign: TextAlign.center),
              const SizedBox(height: Space.sm),
              Text(minutes == 0 ? 'In less than a minute.' : 'In ${durationLabel(minutes)}.', style: context.text.bodyLarge, textAlign: TextAlign.center),
              if (streak != null) Text('$streak.', style: context.text.bodyLarge, textAlign: TextAlign.center),
              if (waiting > 0) ...[
                const SizedBox(height: Space.sm),
                Text('${waiting == 1 ? '1 card comes' : '$waiting cards come'} back in about ${Fsrs.relearnDelay.inMinutes} minutes.', style: context.text.bodyMedium, textAlign: TextAlign.center),
              ],
            ]),
          ),
        ),
      ),
      BottomActions(children: [
        if (_last != null) Align(alignment: Alignment.centerLeft, child: TextButton.icon(onPressed: _undo, icon: const Icon(Icons.undo, size: 20), label: const Text('Undo'), style: TextButton.styleFrom(minimumSize: const Size(48, 48)))),
        FilledButton(onPressed: _leave, child: const Text('Done')),
      ]),
    ]);
  }
}
