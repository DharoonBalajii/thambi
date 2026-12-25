// Five questions on one note. The student answers in their head and marks it themselves; what was
// not right becomes a flashcard at once. The AI is asked only when a button is pressed: it costs one
// of the day's questions.
import 'dart:async';
import 'dart:math';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/api.dart';
import '../../core/app_controller.dart';
import '../../core/local_store.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/answer_language.dart';
import '../../rules/ask_allowance.dart';
import '../../rules/ask_sample.dart';
import '../../rules/quiz.dart';
import '../../rules/sync_format.dart';
import 'practice_parts.dart';

class QuizScreen extends ConsumerStatefulWidget {
  const QuizScreen({super.key, required this.noteId});
  final String noteId;

  @override
  ConsumerState<QuizScreen> createState() => _QuizScreenState();
}

class _QuizScreenState extends ConsumerState<QuizScreen> {
  List<QuizQuestion> _questions = const [];

  /// One for each question answered so far.
  final _marks = <QuizMark>[];
  int _added = 0;
  bool _isAnswerShown = false;
  bool _isAsking = false;
  String? _problem;

  Future<void> _ask(StoredDocument note) async {
    final app = ref.read(appProvider), api = app.api;
    // Another number each time: "New questions" asks about other parts of a long note.
    final passages = quizPassages(note.markdown, title: note.title, seed: Random().nextInt(1 << 30));
    if (_isAsking || api == null || passages.isEmpty) return;
    setState(() {
      _isAsking = true;
      _problem = null;
    });
    var questions = const <QuizQuestion>[];
    String? problem;
    try {
      final reply = await api.ask(
        system: quizSystem(AnswerLanguage.fromSaved(app.settings.answerLanguage)),
        content: [
          {'type': 'text', 'text': '${sourcesBlock(passages)}\n\n${quizPrompt(questionsInQuiz)}'},
        ],
        maxTokens: quizMaxTokens,
        kind: 'quiz',
      );
      questions = parseQuiz(reply, passages: passages.length);
      if (questions.isEmpty) problem = 'Thambi could not make questions from this note. Try again, or try another note.';
    } on ApiError catch (e) {
      problem = e.message;
    } on TimeoutException {
      problem = 'Thambi Cloud did not answer. Try again.';
    } catch (_) {
      problem = 'No connection to Thambi Cloud. The cards you already have work without one.';
    }
    if (!mounted) return;
    setState(() {
      _isAsking = false;
      _problem = problem;
      // When it did not work, the last quiz and its score stay on the page.
      if (questions.isEmpty) return;
      _questions = questions;
      _marks.clear();
      _added = 0;
      _isAnswerShown = false;
    });
  }

  void _mark(StoredDocument note, QuizQuestion question, QuizMark mark) {
    final app = ref.read(appProvider), title = note.title;
    var isNew = false;
    app.store.together(() {
      app.study.countReview();
      if (mark != QuizMark.right) {
        isNew = app.study.addCard(
          front: question.question,
          back: question.answer,
          subject: _subject(app, title),
          source: SyncText.cut(title, SyncCard.sourceLength),
          origin: CardOrigin.quiz,
          fromSample: isSample(note.id),
        );
      }
    });
    unawaited(HapticFeedback.selectionClick());
    setState(() {
      _marks.add(mark);
      _isAnswerShown = false;
      if (isNew) _added++;
    });
  }

  String _subject(AppController app, String title) => subjectOfNote(title, [
        for (final exam in app.store.exams()) if (!isSample(exam.id)) exam.subject,
        for (final plan in app.study.plans) plan.subject,
        for (final card in app.study.cards) if (!isSample(card.id)) card.subject,
      ]);

  void _leave() => context.canPop() ? context.pop() : context.go('/practice');

  @override
  Widget build(BuildContext context) {
    final note = ref.watch(storeProvider).document(widget.noteId), at = _marks.length;
    final question = at < _questions.length ? _questions[at] : null;
    return Scaffold(
      appBar: AppBar(
        title: note == null || question == null
            ? const Text('Quick quiz')
            : Semantics(
                label: 'Question ${at + 1} of ${_questions.length}',
                excludeSemantics: true,
                child: Text('${at + 1} of ${_questions.length}', style: const TextStyle(fontFamily: monoFamily)),
              ),
      ),
      // The note may be deleted on another device while this page is open.
      body: note == null
          ? _message(icon: Icons.description_outlined, title: 'Note not found', body: 'It may have been deleted on another device.')
          : question != null
              ? _question(context, note, question)
              : _questions.isEmpty
                  ? _start(context, note)
                  : _end(context, note),
    );
  }

  Widget _message({required IconData icon, required String title, required String body}) => Center(
        child: SingleChildScrollView(child: EmptyState(icon: icon, title: title, body: body, action: FilledButton(onPressed: _leave, child: const Text('Back')))),
      );

  Widget _start(BuildContext context, StoredDocument note) {
    if (quizPassages(note.markdown, title: note.title, seed: 0).isEmpty) {
      return _message(icon: Icons.quiz_outlined, title: 'This note is too short', body: 'A quiz needs a few sentences to ask about. Nothing was sent.');
    }
    return Column(children: [
      Expanded(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(Space.xxl),
            child: Column(mainAxisSize: MainAxisSize.min, children: [
              Text(note.title, style: context.text.titleLarge, textAlign: TextAlign.center),
              const SizedBox(height: Space.md),
              Text('Five questions from this note. Uses one of today\'s questions.', style: context.text.bodyLarge, textAlign: TextAlign.center),
              const SizedBox(height: Space.sm),
              Text('What you miss becomes a flashcard.', style: context.text.bodyMedium, textAlign: TextAlign.center),
            ]),
          ),
        ),
      ),
      BottomActions(children: [
        _status(context),
        FilledButton(onPressed: _isAsking ? null : () => _ask(note), child: const Text('Start')),
      ]),
    ]);
  }

  /// What Thambi is doing, what went wrong, or how many questions are left today.
  Widget _status(BuildContext context) {
    final problem = _problem, now = DateTime.now(), left = ref.read(appProvider).api?.allowance.value?.questionsOn(now);
    final text = _isAsking ? 'Thambi is writing questions…' : (problem ?? (left == null ? null : questionsLeftText(left, now: now)));
    if (text == null) return const SizedBox.shrink();
    return Padding(
      padding: const EdgeInsets.only(bottom: Space.md),
      child: Semantics(liveRegion: true, child: Text(text, style: context.text.bodyMedium?.copyWith(color: _isAsking ? context.colors.cool : null), textAlign: TextAlign.center)),
    );
  }

  Widget _question(BuildContext context, StoredDocument note, QuizQuestion question) => Column(children: [
        Expanded(
          child: TurningCard(
            id: '${_marks.length} ${question.question}',
            question: question.question,
            answer: question.answer,
            isAnswerShown: _isAnswerShown,
            label: '',
            onShow: () => setState(() => _isAnswerShown = true),
          ),
        ),
        BottomActions(children: [
          Text(_isAnswerShown ? 'How did you do?' : 'Answer in your head first', style: context.text.bodyMedium, textAlign: TextAlign.center),
          const SizedBox(height: Space.sm),
          if (_isAnswerShown)
            AnswerRow(choices: [for (final mark in QuizMark.values) AnswerChoice(mark.title, () => _mark(note, question, mark))])
          else
            FilledButton(onPressed: () => setState(() => _isAnswerShown = true), child: const Text('Show answer')),
        ]),
      ]);

  Widget _end(BuildContext context, StoredDocument note) {
    final (:score, :partly) = quizScore(_marks);
    final missed = _marks.where((mark) => mark != QuizMark.right).length;
    return Column(children: [
      Expanded(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(Space.xxl),
            child: Column(mainAxisSize: MainAxisSize.min, children: [
              Text(score, style: TextStyle(fontFamily: monoFamily, fontSize: 44, fontWeight: FontWeight.w600, color: context.colors.textPrimary), textAlign: TextAlign.center),
              const SizedBox(height: Space.sm),
              Text(partly == null ? 'right' : 'right, and $partly', style: context.text.bodyLarge, textAlign: TextAlign.center),
              const SizedBox(height: Space.md),
              Text(
                missed == 0
                    ? 'You knew all of them.'
                    : _added == 0
                        ? 'What you missed is already among your cards.'
                        : '$_added ${_added == 1 ? 'card was' : 'cards were'} added to Practice.',
                style: context.text.bodyMedium,
                textAlign: TextAlign.center,
              ),
            ]),
          ),
        ),
      ),
      BottomActions(children: [
        _status(context),
        FilledButton(onPressed: _leave, child: const Text('Done')),
        const SizedBox(height: Space.sm),
        OutlinedButton(onPressed: _isAsking ? null : () => _ask(note), child: const Text('New questions')),
        const SizedBox(height: Space.xs),
        Text('New questions use one more of today\'s questions.', style: context.text.bodyMedium, textAlign: TextAlign.center),
      ]),
    ]);
  }
}
